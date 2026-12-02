using System.Buffers;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;

namespace TercerTiempo.Infrastructure.Videos;

// Los vídeos, en un bucket de Cloudflare R2 por su API compatible con S3. La subida por trozos es una subida por partes de
// R2 (cada trozo, una parte), el navegador ve y descarga el archivo con un enlace firmado directamente desde R2, y la
// compresión se baja el original a la carpeta de trabajo y sube el resultado. Todo va dentro de la carpeta del entorno
// (Videos:Storage:R2:Prefix): una clave de fuera no se lee, ni se lista, ni se borra.
internal sealed class R2VideoStorage : IVideoStorage, IDisposable
{
    private readonly R2StorageOptions _r2;
    private readonly IOptions<VideoOptions> _videos;
    private readonly ILogger<R2VideoStorage> _logger;
    private readonly AmazonS3Client _client;
    private readonly AmazonS3Client _signer;
    private readonly bool _https;
    private readonly string _prefix;

    public R2VideoStorage(IOptions<VideoStorageOptions> storage, IOptions<VideoOptions> videos, ILogger<R2VideoStorage> logger)
    {
        _r2 = storage.Value.R2;
        _videos = videos;
        _logger = logger;
        var credentials = new BasicAWSCredentials(_r2.AccessKeyId.Trim(), _r2.SecretAccessKey.Trim());
        var endpoint = _r2.Endpoint();
        _https = endpoint.Scheme == Uri.UriSchemeHttps;
        _prefix = _r2.KeyPrefix() ?? "";
        _client = new AmazonS3Client(credentials, Config(endpoint));
        // Firmar no hace ninguna petición: con otra dirección para el navegador (solo en pruebas) basta otro cliente.
        _signer = new AmazonS3Client(credentials, Config(_r2.PublicEndpoint()));
    }

    private string Bucket => _r2.Bucket.Trim();

    public VideoStorageInfo Info => new(VideoStorageOptions.R2Provider, _prefix.Length == 0 ? Bucket : $"{Bucket}/{_prefix.TrimEnd('/')}", DirectLinks: true);

    public async Task<string> SaveAsync(Stream content, long length, VideoObjectName name, string contentType, CancellationToken cancellationToken)
    {
        var key = NewKey(name);
        using var transfer = new TransferUtility(_client);
        await transfer.UploadAsync(new TransferUtilityUploadRequest
        {
            BucketName = Bucket,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            PartSize = PublishPartSize,
            DisablePayloadSigning = _https,
            AutoCloseStream = false,
        }, cancellationToken);
        return key;
    }

    public async Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _client.GetObjectAsync(Bucket, Checked(storageKey), cancellationToken);
            return new ResponseStream(response);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            throw new FileNotFoundException("El archivo del vídeo no está en el almacenamiento.", storageKey, ex);
        }
    }

    public async Task DeleteAsync(string storageKey, CancellationToken cancellationToken) =>
        await _client.DeleteObjectAsync(Bucket, Checked(storageKey), cancellationToken);

    // La clave de la subida es «clave final|id de la subida por partes de R2».
    public async Task<string> BeginUploadAsync(VideoObjectName name, string contentType, CancellationToken cancellationToken)
    {
        var key = NewKey(name);
        var response = await _client.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = Bucket,
            Key = key,
            ContentType = contentType,
        }, cancellationToken);
        return $"{key}|{response.UploadId}";
    }

    // El trozo se lee entero antes de mandarlo (como mucho Videos:ChunkSizeMb): si la petición del navegador se corta a
    // medias no llega nada a R2. Reenviar el mismo trozo sustituye la parte: los reintentos nunca corrompen el archivo.
    public async Task<long> AppendUploadAsync(string uploadKey, int chunkIndex, Stream chunk, long offset, long length, CancellationToken cancellationToken)
    {
        var (key, uploadId) = UploadOf(uploadKey);
        if (length <= 0 || length > int.MaxValue) return 0;

        var buffer = ArrayPool<byte>.Shared.Rent((int)length);
        try
        {
            var read = await chunk.ReadAtLeastAsync(buffer.AsMemory(0, (int)length), (int)length, throwOnEndOfStream: false, cancellationToken);
            // Más bytes de los anunciados: el trozo no es el que se esperaba.
            if (read != length || await chunk.ReadAsync(new byte[1], cancellationToken) > 0) return 0;

            await using var part = new MemoryStream(buffer, 0, (int)length, writable: false);
            await _client.UploadPartAsync(new UploadPartRequest
            {
                BucketName = Bucket,
                Key = key,
                UploadId = uploadId,
                PartNumber = chunkIndex + 1,
                PartSize = length,
                InputStream = part,
                MD5Digest = Convert.ToBase64String(MD5.HashData(buffer.AsSpan(0, (int)length))),
                DisablePayloadSigning = _https,
            }, cancellationToken);
            return length;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public async Task<string> CommitUploadAsync(string uploadKey, long expectedBytes, CancellationToken cancellationToken)
    {
        var (key, uploadId) = UploadOf(uploadKey);

        var parts = new List<PartETag>();
        int? marker = null;
        while (true)
        {
            var page = await _client.ListPartsAsync(new ListPartsRequest
            {
                BucketName = Bucket,
                Key = key,
                UploadId = uploadId,
                PartNumberMarker = marker?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }, cancellationToken);
            parts.AddRange((page.Parts ?? []).Select(p => new PartETag(p.PartNumber ?? 0, p.ETag)));
            if (page.IsTruncated != true || page.NextPartNumberMarker is null) break;
            marker = page.NextPartNumberMarker;
        }

        await _client.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = Bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = parts.OrderBy(p => p.PartNumber).ToList(),
        }, cancellationToken);

        var metadata = await _client.GetObjectMetadataAsync(Bucket, key, cancellationToken);
        if (metadata.ContentLength != expectedBytes)
        {
            await DeleteAsync(key, CancellationToken.None);
            throw new InvalidOperationException($"La subida mide {metadata.ContentLength} bytes y se esperaban {expectedBytes}.");
        }
        return key;
    }

    public async Task DiscardUploadAsync(string uploadKey, CancellationToken cancellationToken)
    {
        var (key, uploadId) = UploadOf(uploadKey);
        try
        {
            await _client.AbortMultipartUploadAsync(Bucket, key, uploadId, cancellationToken);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Ya no estaba (se completó o la borró la regla de caducidad del bucket).
        }
    }

    public async Task<Uri?> DirectLinkAsync(string storageKey, VideoLink link, CancellationToken cancellationToken)
    {
        // R2 no admite enlaces de más de 7 días.
        var expires = DateTime.UtcNow.AddMinutes(Math.Clamp(_r2.LinkMinutes, 5, 7 * 24 * 60 - 1));

        var request = new GetPreSignedUrlRequest
        {
            BucketName = Bucket,
            Key = Checked(storageKey),
            Verb = HttpVerb.GET,
            Expires = expires,
            Protocol = _r2.PublicEndpoint().Scheme == Uri.UriSchemeHttps ? Protocol.HTTPS : Protocol.HTTP,
        };
        request.ResponseHeaderOverrides.ContentType = link.ContentType;
        request.ResponseHeaderOverrides.ContentDisposition = link.DownloadFileName is { } fileName ? Attachment(fileName) : "inline";

        return new Uri(await _signer.GetPreSignedURLAsync(request));
    }

    // Para ffmpeg dentro del servicio: firmado con la dirección del propio servicio (no la del navegador) y sin cabeceras
    // de respuesta.
    public async Task<Uri?> ProcessingLinkAsync(string storageKey, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = Bucket,
            Key = Checked(storageKey),
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(lifetime < TimeSpan.FromMinutes(5) ? TimeSpan.FromMinutes(5) : lifetime > TimeSpan.FromDays(6) ? TimeSpan.FromDays(6) : lifetime),
            Protocol = _https ? Protocol.HTTPS : Protocol.HTTP,
        };
        return new Uri(await _client.GetPreSignedURLAsync(request));
    }

    public async Task<VideoLocalCopy> LocalCopyAsync(string storageKey, CancellationToken cancellationToken)
    {
        var path = NewWorkFile(Path.GetExtension(storageKey));
        try
        {
            using var response = await _client.GetObjectAsync(Bucket, Checked(storageKey), cancellationToken);
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
            await response.ResponseStream.CopyToAsync(file, 1 << 20, cancellationToken);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            TryDelete(path);
            throw new FileNotFoundException("El archivo del vídeo no está en el almacenamiento.", storageKey, ex);
        }
        catch
        {
            TryDelete(path);
            throw;
        }

        return new VideoLocalCopy(path, () =>
        {
            TryDelete(path);
            return ValueTask.CompletedTask;
        });
    }

    public string NewWorkFile(string extension) => VideoWorkFolder.NewFile(WorkRoot, extension);

    public async Task<string> PublishAsync(string workFile, VideoObjectName name, string contentType, CancellationToken cancellationToken)
    {
        // Subido o no, el archivo de trabajo sobra: si falla, el vídeo vuelve a comprimirse en el siguiente intento.
        var key = NewKey(name);
        try
        {
            using var transfer = new TransferUtility(_client);
            await transfer.UploadAsync(new TransferUtilityUploadRequest
            {
                BucketName = Bucket,
                Key = key,
                FilePath = workFile,
                ContentType = contentType,
                PartSize = PublishPartSize,
                DisablePayloadSigning = _https,
            }, cancellationToken);
            return key;
        }
        finally
        {
            TryDelete(workFile);
        }
    }

    public int CleanWork() => VideoWorkFolder.Clean(WorkRoot);

    public IAsyncEnumerable<StoredVideoObject> ListAsync(CancellationToken cancellationToken) =>
        ListUnderAsync(_prefix.Length == 0 ? null : _prefix, cancellationToken);

    // Solo dentro de la carpeta del entorno: una carpeta de fuera no se lista.
    public IAsyncEnumerable<StoredVideoObject> ListFolderAsync(string folder, CancellationToken cancellationToken)
    {
        var prefix = folder.TrimEnd('/') + "/";
        if (!VideoKeys.IsSafe(prefix.TrimEnd('/')) || !prefix.StartsWith(_prefix, StringComparison.Ordinal))
            throw new InvalidOperationException("Carpeta de almacenamiento no válida.");
        return ListUnderAsync(prefix, cancellationToken);
    }

    private async IAsyncEnumerable<StoredVideoObject> ListUnderAsync(string? prefix, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string? token = null;
        do
        {
            var page = await _client.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = Bucket,
                Prefix = prefix,
                ContinuationToken = token,
            }, cancellationToken);
            foreach (var item in page.S3Objects ?? [])
                yield return new StoredVideoObject(item.Key, item.Size ?? 0, new DateTimeOffset(DateTime.SpecifyKind(item.LastModified ?? DateTime.UtcNow, DateTimeKind.Utc)));
            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);
    }

    public void Dispose()
    {
        _client.Dispose();
        _signer.Dispose();
    }

    private string WorkRoot => Path.GetFullPath(_videos.Value.Directory);

    private long PublishPartSize => (long)Math.Clamp(_r2.PublishPartSizeMb, 5, 512) * 1024 * 1024;

    private static AmazonS3Config Config(Uri endpoint) => new()
    {
        ServiceURL = endpoint.ToString(),
        // R2 firma con la región «auto»; las direcciones con el bucket en la ruta valen en R2 y en cualquier servidor S3.
        AuthenticationRegion = "auto",
        ForcePathStyle = true,
        // Las sumas de comprobación que el SDK añade por defecto desde 2025 no las admiten todos los servidores S3: solo
        // cuando la operación las exige.
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        Timeout = TimeSpan.FromMinutes(5),
    };

    private string NewKey(VideoObjectName name) => _prefix + VideoKeys.New(name);

    private string Checked(string storageKey) =>
        VideoKeys.IsSafe(storageKey) && storageKey.StartsWith(_prefix, StringComparison.Ordinal)
            ? storageKey
            : throw new InvalidOperationException("Clave de almacenamiento no válida.");

    private (string Key, string UploadId) UploadOf(string uploadKey)
    {
        var separator = uploadKey.IndexOf('|');
        if (separator <= 0 || separator == uploadKey.Length - 1)
            throw new InvalidOperationException("Clave de subida no válida.");
        return (Checked(uploadKey[..separator]), uploadKey[(separator + 1)..]);
    }

    // RFC 6266: el nombre en ASCII para los navegadores antiguos y el de verdad (con tildes) en filename*.
    private static string Attachment(string fileName)
    {
        var ascii = new string(fileName.Normalize(NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            .Select(c => c is >= ' ' and < (char)127 && c is not '"' and not '\\' ? c : '_')
            .ToArray());
        return $"attachment; filename=\"{ascii}\"; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "No se pudo borrar el archivo de trabajo {Path}", path);
        }
    }

    // El cuerpo de la respuesta de R2 con la respuesta entera: al cerrarlo se suelta también la conexión.
    private sealed class ResponseStream(GetObjectResponse response) : Stream
    {
        private readonly Stream _inner = response.ResponseStream;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => response.ContentLength;
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => _inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => _inner.ReadAsync(buffer, cancellationToken);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) response.Dispose();
            base.Dispose(disposing);
        }
    }
}
