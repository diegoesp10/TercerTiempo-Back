namespace TercerTiempo.Infrastructure.Images;

// Bastantes escudos llegan en JPG o GIF con el fondo blanco pintado: sobre el relleno de un partido del calendario, o en el
// tema oscuro, salía un recuadro blanco alrededor. Si casi todo el borde de la imagen es blanco opaco, el blanco que toca el
// borde, y el que se une a él, se vuelve transparente; el filo de lo que queda se desmezcla del blanco para que no deje un
// halo claro. Lo blanco de dentro del escudo, cerrado por su contorno, se queda.
internal static class CrestBackground
{
    // Blanco: los tres canales por encima de esto (el JPG deja ruido alrededor del dibujo) y casi opaco.
    private const int NearWhite = 226;
    private const int Opaque = 200;

    // Parte del borde que tiene que ser blanca: un escudo que llega al borde con su dibujo no se toca.
    private const double BorderShare = 0.8;

    // Píxeles del filo que se desmezclan del blanco. El segundo solo si el primero no es ya del dibujo: un contorno fino
    // y opaco protege lo blanco de dentro.
    private const int Fringe = 2;
    private const double SolidAlpha = 0.9;

    public static bool Clear(byte[] rgba, int width, int height)
    {
        if (width < 3 || height < 3) return false;

        var count = width * height;
        var white = new bool[count];
        for (var i = 0; i < count; i++)
        {
            var p = i * 4;
            white[i] = rgba[p + 3] >= Opaque && rgba[p] >= NearWhite && rgba[p + 1] >= NearWhite && rgba[p + 2] >= NearWhite;
        }

        var border = BorderOf(width, height);
        if (border.Count(i => white[i]) < BorderShare * border.Length) return false;

        // 0: dibujo; 1: fondo; 2 y siguientes: el filo, por anillos.
        var layer = new byte[count];
        var pending = new Stack<int>();
        foreach (var i in border)
        {
            if (!white[i] || layer[i] != 0) continue;
            layer[i] = 1;
            pending.Push(i);
        }

        // El fondo: el blanco del borde y todo el blanco unido a él a lo ancho o a lo alto.
        while (pending.Count > 0)
        {
            var i = pending.Pop();
            var (x, y) = (i % width, i / width);
            if (x > 0) Grow(i - 1);
            if (x < width - 1) Grow(i + 1);
            if (y > 0) Grow(i - width);
            if (y < height - 1) Grow(i + width);
        }

        void Grow(int j)
        {
            if (!white[j] || layer[j] != 0) return;
            layer[j] = 1;
            pending.Push(j);
        }

        for (var ring = 1; ring <= Fringe; ring++)
        {
            var next = (byte)(ring + 1);
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = y * width + x;
                    if (layer[i] == 0 && TouchesRing(layer, rgba, width, height, x, y, (byte)ring)) layer[i] = next;
                }
            }
        }

        for (var i = 0; i < count; i++)
        {
            var p = i * 4;
            if (layer[i] == 1) Array.Clear(rgba, p, 4);
            else if (layer[i] > 1) Unmix(rgba, p);
        }

        return true;
    }

    // Toca (también en diagonal) un píxel del anillo anterior por el que se puede pasar: el fondo o un filo aún claro.
    private static bool TouchesRing(byte[] layer, byte[] rgba, int width, int height, int x, int y, byte ring)
    {
        for (var dy = -1; dy <= 1; dy++)
        {
            var ny = y + dy;
            if (ny < 0 || ny >= height) continue;
            for (var dx = -1; dx <= 1; dx++)
            {
                var nx = x + dx;
                if (nx < 0 || nx >= width || (dx == 0 && dy == 0)) continue;
                var j = ny * width + nx;
                if (layer[j] == ring && (ring == 1 || AlphaOverWhite(rgba, j * 4) < SolidAlpha)) return true;
            }
        }

        return false;
    }

    // Cuánto del píxel no es blanco (0 el blanco puro, 1 un color sin nada de blanco).
    private static double AlphaOverWhite(byte[] rgba, int p) =>
        Math.Max(255 - rgba[p], Math.Max(255 - rgba[p + 1], 255 - rgba[p + 2])) / 255.0;

    // El píxel del filo se toma como su color mezclado con el blanco del fondo y se queda solo con su color: el blanco
    // desaparece y un gris del antialias pasa a ser el color del contorno, a medias de opacidad.
    private static void Unmix(byte[] rgba, int p)
    {
        var alpha = AlphaOverWhite(rgba, p);
        if (alpha <= 0)
        {
            Array.Clear(rgba, p, 4);
            return;
        }

        for (var c = 0; c < 3; c++) rgba[p + c] = (byte)Math.Clamp(Math.Round(255 - (255 - rgba[p + c]) / alpha), 0, 255);
        rgba[p + 3] = (byte)Math.Round(rgba[p + 3] * alpha);
    }

    private static int[] BorderOf(int width, int height)
    {
        var border = new List<int>(2 * (width + height));
        for (var x = 0; x < width; x++)
        {
            border.Add(x);
            border.Add((height - 1) * width + x);
        }

        for (var y = 1; y < height - 1; y++)
        {
            border.Add(y * width);
            border.Add(y * width + width - 1);
        }

        return [.. border];
    }
}
