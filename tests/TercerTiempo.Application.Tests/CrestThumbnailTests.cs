using Microsoft.Extensions.Logging.Abstractions;
using StbImageSharp;
using TercerTiempo.Application.Abstractions.Teams;
using TercerTiempo.Application.Teams;
using TercerTiempo.Infrastructure.Images;
using TercerTiempo.Infrastructure.Teams;

namespace TercerTiempo.Application.Tests;

public class CrestThumbnailTests
{
    [Theory]
    [InlineData(1, 64)]
    [InlineData(64, 64)]
    [InlineData(65, 128)]
    [InlineData(192, 192)]
    public void El_tamaño_pedido_sube_a_la_siguiente_miniatura(int requested, int expected) =>
        Assert.Equal(expected, CrestThumbnailSizes.Snap(requested));

    [Fact]
    public void Por_encima_de_la_mayor_se_sirve_el_original() => Assert.Null(CrestThumbnailSizes.Snap(193));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void El_png_se_lee_igual_que_se_escribio(bool transparent)
    {
        var (width, height) = (37, 23);
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            pixels[i * 4] = (byte)(i * 7);
            pixels[i * 4 + 1] = (byte)(i * 13 + 5);
            pixels[i * 4 + 2] = (byte)(255 - i);
            pixels[i * 4 + 3] = transparent ? (byte)(i * 3) : (byte)255;
        }

        var decoded = ImageResult.FromMemory(PngEncoder.Encode(pixels, width, height), ColorComponents.RedGreenBlueAlpha);

        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        Assert.Equal(pixels, decoded.Data);
    }

    [Fact]
    public void Cada_pixel_nuevo_es_la_media_de_los_que_cubre_sin_oscurecer_los_bordes()
    {
        // 4×2 → 2×1: a la izquierda, rojo opaco con un píxel transparente (negro); a la derecha, blanco y negro opacos.
        byte[] pixels =
        [
            255, 0, 0, 255, 0, 0, 0, 0, 255, 255, 255, 255, 0, 0, 0, 255,
            255, 0, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255, 0, 0, 0, 255,
        ];

        var shrunk = ImageShrink.AreaAverage(pixels, 4, 2, 2, 1);

        // El transparente no aporta color: sigue siendo rojo puro, con tres cuartos de opacidad.
        Assert.Equal([255, 0, 0, 191], shrunk[..4]);
        Assert.Equal([128, 128, 128, 255], shrunk[4..]);
    }

    [Fact]
    public async Task Un_escudo_grande_se_sirve_reducido_y_uno_pequeño_tal_cual()
    {
        var thumbnails = new CrestThumbnails(NullLogger<CrestThumbnails>.Instance);
        var big = Png(500, 829);
        var small = Png(40, 40);

        var reduced = await thumbnails.GetAsync("big-1.png", 128, _ => Open(big), CancellationToken.None);
        var same = await thumbnails.GetAsync("small-1.png", 128, _ => Open(small), CancellationToken.None);

        var image = ImageResult.FromStream(reduced!.Content, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal((77, 128), (image.Width, image.Height));
        Assert.Equal(small, ToArray(same!.Content));
    }

    [Fact]
    public async Task Lo_que_no_se_puede_leer_se_sirve_tal_cual()
    {
        var thumbnails = new CrestThumbnails(NullLogger<CrestThumbnails>.Instance);
        byte[] svg = "<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray();
        byte[] broken = [137, 80, 78, 71, 1, 2, 3];

        var vector = await thumbnails.GetAsync("a-1.svg", 64, _ => Task.FromResult<CrestFile?>(new CrestFile(new MemoryStream(svg), "image/svg+xml")), CancellationToken.None);
        var bad = await thumbnails.GetAsync("b-1.png", 64, _ => Open(broken), CancellationToken.None);

        Assert.Equal("image/svg+xml", vector!.ContentType);
        Assert.Equal(broken, ToArray(bad!.Content));
    }

    [Fact]
    public void El_fondo_blanco_pintado_se_vuelve_transparente_y_lo_blanco_de_dentro_se_queda()
    {
        var pixels = Painted(40, 40);

        Assert.True(CrestBackground.Clear(pixels, 40, 40));

        Assert.Equal([0, 0, 0, 0], Pixel(pixels, 40, 0, 0));
        Assert.Equal([0, 0, 0, 0], Pixel(pixels, 40, 5, 20));
        // El contorno, opaco, y lo blanco que encierra, intacto (el contorno fino no deja pasar el filo).
        Assert.Equal([0, 0, 0, 255], Pixel(pixels, 40, 10, 20));
        Assert.Equal([255, 255, 255, 255], Pixel(pixels, 40, 11, 20));
        Assert.Equal([220, 30, 30, 255], Pixel(pixels, 40, 20, 20));
    }

    [Fact]
    public void El_gris_del_filo_pasa_a_ser_el_color_del_contorno_a_medias()
    {
        var pixels = Painted(40, 40);
        Paint(pixels, 40, 9, 20, [128, 128, 128, 255]);

        CrestBackground.Clear(pixels, 40, 40);

        Assert.Equal([0, 0, 0, 127], Pixel(pixels, 40, 9, 20));
    }

    [Fact]
    public void Un_escudo_que_llega_al_borde_no_se_toca()
    {
        var pixels = new byte[30 * 30 * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (30, 90, 200, 255);
        for (var x = 0; x < 10; x++) Paint(pixels, 30, x, 0, [255, 255, 255, 255]);
        var before = (byte[])pixels.Clone();

        Assert.False(CrestBackground.Clear(pixels, 30, 30));
        Assert.Equal(before, pixels);
    }

    [Fact]
    public async Task Un_escudo_pequeño_con_el_fondo_pintado_sale_en_png_sin_el_fondo()
    {
        var thumbnails = new CrestThumbnails(NullLogger<CrestThumbnails>.Instance);
        var painted = PngEncoder.Encode(Painted(40, 40), 40, 40);

        var served = await thumbnails.GetAsync("painted-1.png", 64, _ => Open(painted), CancellationToken.None);

        var image = ImageResult.FromStream(served!.Content, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal((40, 40), (image.Width, image.Height));
        Assert.Equal(0, image.Data[3]);
        Assert.Equal([220, 30, 30, 255], Pixel(image.Data, 40, 20, 20));
    }

    [Theory]
    [InlineData("2e0b8a4f9c1d4e6f8a2b3c4d5e6f7a8b-96cd2e94.png", "?v=96cd2e94&r=2")]
    [InlineData("2e0b8a4f9c1d4e6f8a2b3c4d5e6f7a8b.gif", "?r=2")]
    [InlineData(null, "?r=2")]
    public void La_url_del_escudo_lleva_su_version_y_la_revision_de_las_miniaturas(string? crestKey, string query)
    {
        var teamId = Guid.NewGuid();

        Assert.Equal($"/api/teams/{teamId}/crest{query}", TeamCrests.Route(teamId, crestKey));
    }

    // Un escudo de 40×40 con el fondo blanco pintado: un cuadrado de contorno negro (de 10 a 29), blanco por dentro y con
    // un centro rojo.
    private static byte[] Painted(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, (byte)255);
        for (var y = 10; y < 30; y++)
        {
            for (var x = 10; x < 30; x++)
            {
                var edge = x == 10 || x == 29 || y == 10 || y == 29;
                var center = x is >= 17 and <= 22 && y is >= 17 and <= 22;
                if (edge) Paint(pixels, width, x, y, [0, 0, 0, 255]);
                else if (center) Paint(pixels, width, x, y, [220, 30, 30, 255]);
            }
        }

        return pixels;
    }

    private static void Paint(byte[] pixels, int width, int x, int y, byte[] rgba) => rgba.CopyTo(pixels, (y * width + x) * 4);

    private static byte[] Pixel(byte[] pixels, int width, int x, int y) => pixels[((y * width + x) * 4)..((y * width + x) * 4 + 4)];

    private static byte[] Png(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)(i / 4 % width);
            pixels[i + 1] = (byte)(i / 4 / width);
            pixels[i + 2] = 90;
            pixels[i + 3] = 255;
        }

        return PngEncoder.Encode(pixels, width, height);
    }

    private static Task<CrestFile?> Open(byte[] bytes) => Task.FromResult<CrestFile?>(new CrestFile(new MemoryStream(bytes), "image/png"));

    private static byte[] ToArray(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
