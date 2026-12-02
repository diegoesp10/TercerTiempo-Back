using System.Buffers.Text;
using System.Net;
using System.Text.Json;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Push;
using TercerTiempo.Application.Push;
using TercerTiempo.Domain.Push;
using AppPushMessage = TercerTiempo.Application.Abstractions.Push.PushMessage;
using LibPushMessage = Lib.Net.Http.WebPush.PushMessage;

namespace TercerTiempo.Infrastructure.Push;

// Las claves VAPID del servidor, comprobadas una vez al arrancar: sin ellas (o con unas que no valen) no hay notificaciones
// push, pero la API arranca igual.
internal sealed class VapidKeys
{
    private readonly string _publicKey;
    private readonly string _privateKey;
    private readonly string? _subject;

    public VapidKeys(IOptions<PushOptions> options, ILogger<VapidKeys> logger)
    {
        var settings = options.Value;
        _publicKey = settings.PublicKey.Trim();
        _privateKey = settings.PrivateKey.Trim();
        IsConfigured = Check(_publicKey, _privateKey, logger);
        if (IsConfigured) _subject = CheckSubject(_publicKey, _privateKey, settings.Subject, logger);
    }

    public bool IsConfigured { get; }

    // Una por envío: así no se comparte entre hilos lo que firma.
    public VapidAuthentication Create()
    {
        var vapid = new VapidAuthentication(_publicKey, _privateKey);
        if (_subject is not null) vapid.Subject = _subject;
        return vapid;
    }

    private static bool Check(string publicKey, string privateKey, ILogger logger)
    {
        if (publicKey.Length == 0 && privateKey.Length == 0)
        {
            logger.LogInformation("Notificaciones push desactivadas: faltan las claves VAPID (WebPush:PublicKey y WebPush:PrivateKey)");
            return false;
        }

        if (!Base64Url.IsValid(publicKey, out var publicLength) || publicLength != 65
            || !Base64Url.IsValid(privateKey, out var privateLength) || privateLength != 32)
        {
            logger.LogError("Notificaciones push desactivadas: las claves VAPID no son claves P-256 en base64url (65 bytes la pública y 32 la privada)");
            return false;
        }

        try
        {
            using var vapid = new VapidAuthentication(publicKey, privateKey);
            return true;
        }
        catch (ArgumentException ex)
        {
            logger.LogError(ex, "Notificaciones push desactivadas: las claves VAPID no valen");
            return false;
        }
    }

    // El contacto del servidor (https: o mailto:) que se manda a los servicios push. Safari lo pide; con uno que no vale
    // (la dirección http de un entorno local) se manda sin él y los demás navegadores lo aceptan igual.
    private static string? CheckSubject(string publicKey, string privateKey, string? subject, ILogger logger)
    {
        var value = subject?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            logger.LogWarning("Notificaciones push sin contacto (WebPush:Subject): Safari las rechaza sin una dirección https: o mailto:");
            return null;
        }

        try
        {
            using var vapid = new VapidAuthentication(publicKey, privateKey) { Subject = value };
            return value;
        }
        catch (ArgumentException)
        {
            logger.LogWarning("Notificaciones push sin contacto: WebPush:Subject no es una dirección https: ni mailto:, y Safari las rechaza sin él");
            return null;
        }
    }
}

// Manda una notificación cifrada al servicio push del navegador (RFC 8030, 8291 y 8292). Solo a los servicios admitidos y
// a direcciones públicas: la dirección la da el navegador y no se sigue ninguna redirección.
internal sealed class WebPushSender(HttpClient http, VapidKeys keys, IOptions<PushOptions> options, ILogger<WebPushSender> logger) : IPushSender
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool IsConfigured => keys.IsConfigured;

    public async Task<PushDelivery> SendAsync(PushDevice device, AppPushMessage message, CancellationToken cancellationToken = default)
    {
        if (!keys.IsConfigured) return PushDelivery.Rejected;
        var settings = options.Value;
        // Un servicio que se ha dejado de admitir: la suscripción ya no vale.
        if (!settings.IsAllowedHost(device.Endpoint)) return PushDelivery.Gone;

        using var vapid = keys.Create();
        var client = new PushServiceClient(http)
        {
            DefaultAuthentication = vapid,
            DefaultAuthenticationScheme = VapidAuthenticationScheme.Vapid,
            AutoRetryAfter = false,
        };
        var subscription = new PushSubscription { Endpoint = device.Endpoint };
        subscription.SetKey(PushEncryptionKeyName.P256DH, device.P256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, device.Auth);

        var payload = JsonSerializer.Serialize(
            new { message.Title, message.Body, message.Url, message.Tag, message.Kind, message.AlertId }, Json);
        var push = new LibPushMessage(payload)
        {
            TimeToLive = Math.Clamp(settings.TimeToLiveHours, 0, 24 * 28) * 3600,
            Urgency = PushMessageUrgency.Normal,
        };

        try
        {
            await client.RequestPushMessageDeliveryAsync(subscription, push, cancellationToken);
            return PushDelivery.Delivered;
        }
        catch (PushServiceClientException ex)
        {
            var status = (int)ex.StatusCode;
            if (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return PushDelivery.Gone;
            if (ex.StatusCode == HttpStatusCode.TooManyRequests || status >= 500)
            {
                logger.LogWarning("El servicio push de {Host} no ha podido recibir la notificación ({Status})", HostOf(device.Endpoint), status);
                return PushDelivery.Retry;
            }

            logger.LogWarning("El servicio push de {Host} ha rechazado la notificación ({Status}): {Body}",
                HostOf(device.Endpoint), status, Shorten(ex.Body));
            return PushDelivery.Rejected;
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Sin respuesta del servicio push de {Host}", HostOf(device.Endpoint));
            return PushDelivery.Retry;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("El servicio push de {Host} no ha contestado a tiempo", HostOf(device.Endpoint));
            return PushDelivery.Retry;
        }
    }

    // En los registros, solo el servicio: la dirección entera identifica al navegador.
    private static string HostOf(string endpoint) => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ? uri.Host : "?";

    private static string Shorten(string? body) =>
        string.IsNullOrWhiteSpace(body) ? "" : body.Length > 300 ? body[..300] : body;
}
