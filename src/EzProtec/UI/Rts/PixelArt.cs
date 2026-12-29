namespace EzProtec.UI.Rts;

/// <summary>Imagem pequena em ARGB. <c>AnchorX/Y</c> é o ponto que encosta no canto superior esquerdo da casa do mapa.</summary>
internal sealed class Sprite(int width, int height, uint[] pixels, int anchorX = 0, int anchorY = 0)
{
    public readonly int Width = width, Height = height, AnchorX = anchorX, AnchorY = anchorY;
    public readonly uint[] Pixels = pixels;

    /// <summary>Cada pixel vira um quadrado. Fica pronto na memória para o desenho de cada quadro ser só cópia.</summary>
    public Sprite Enlarge(int times)
    {
        var big = new uint[Pixels.Length * times * times];
        var stride = Width * times;
        for (var y = 0; y < Height; y++)
        {
            var row = big.AsSpan(y * times * stride, stride);
            for (var x = 0; x < Width; x++) row.Slice(x * times, times).Fill(Pixels[y * Width + x]);
            for (var i = 1; i < times; i++) row.CopyTo(big.AsSpan((y * times + i) * stride, stride));
        }
        return new Sprite(stride, Height * times, big, AnchorX * times, AnchorY * times);
    }

    public Sprite Flip()
    {
        var pixels = new uint[Pixels.Length];
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++) pixels[y * Width + x] = Pixels[y * Width + Width - 1 - x];
        return new Sprite(Width, Height, pixels, AnchorX, AnchorY);
    }

    public Bitmap ToBitmap()
    {
        var bitmap = new Bitmap(Width, Height);
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++) bitmap.SetPixel(x, y, Color.FromArgb(unchecked((int)Pixels[y * Width + x])));
        return bitmap;
    }
}

/// <summary>Tela pequena para desenhar os sprites por código, com a luz sempre vindo de cima e da esquerda.</summary>
internal sealed class PixelCanvas(int width, int height)
{
    private const uint Ink = 0xFF1B1420;
    private readonly uint[] _p = new uint[width * height];

    public void Dot(int x, int y, uint color)
    {
        if ((uint)x < width && (uint)y < height) _p[y * width + x] = 0xFF000000 | color;
    }

    public uint Get(int x, int y) => (uint)x < width && (uint)y < height ? _p[y * width + x] : 0;

    public void Box(int x, int y, int w, int h, uint color)
    {
        for (var j = y; j < y + h; j++) for (var i = x; i < x + w; i++) Dot(i, j, color);
    }

    /// <summary>Oval com até quatro tons, do mais claro ao mais escuro.</summary>
    public void Ball(double cx, double cy, double rx, double ry, params uint[] tones)
    {
        for (var y = (int)(cy - ry); y <= cy + ry; y++)
            for (var x = (int)(cx - rx); x <= cx + rx; x++)
            {
                double u = (x + 0.5 - cx) / rx, v = (y + 0.5 - cy) / ry;
                if (u * u + v * v > 1) continue;
                var shade = (u * 0.55 + v + 1.2) / 2.4 + (((x * 7 + y * 13) % 5) - 2) * 0.035;
                Dot(x, y, tones[Math.Clamp((int)(shade * tones.Length), 0, tones.Length - 1)]);
            }
    }

    /// <summary>Faixa que vai de uma largura a outra, para telhados e copas.</summary>
    public void Taper(int cx, int y, int h, double from, double to, Func<int, int, uint> color)
    {
        for (var j = 0; j < h; j++)
        {
            var half = from + (to - from) * j / Math.Max(1, h - 1);
            for (var x = (int)Math.Ceiling(cx - half); x < cx + half; x++) Dot(x, y + j, color(x, j));
        }
    }

    /// <summary>Linhas de texto em que cada letra é uma cor; ponto é transparente.</summary>
    public void Text(int x, int y, string[] rows, Func<char, uint> color)
    {
        for (var j = 0; j < rows.Length; j++)
            for (var i = 0; i < rows[j].Length; i++)
                if (rows[j][i] != '.') Dot(x + i, y + j, color(rows[j][i]));
    }

    /// <summary>Contorno escuro por fora: é o que mantém tudo legível sobre qualquer print.</summary>
    public PixelCanvas Outline()
    {
        var before = (uint[])_p.Clone();
        bool Solid(int x, int y) => (uint)x < width && (uint)y < height && before[y * width + x] >> 24 == 255;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (!Solid(x, y) && (Solid(x - 1, y) || Solid(x + 1, y) || Solid(x, y - 1) || Solid(x, y + 1))) _p[y * width + x] = Ink;
        return this;
    }

    /// <summary>Sombra no chão, só onde ainda não há nada.</summary>
    public PixelCanvas Shadow(double cx, double cy, double rx, double ry)
    {
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                double u = (x + 0.5 - cx) / rx, v = (y + 0.5 - cy) / ry;
                if (u * u + v * v <= 1 && _p[y * width + x] == 0) _p[y * width + x] = 0x70000000;
            }
        return this;
    }

    public Sprite Done(int anchorX = 0, int anchorY = 0) => new(width, height, [.. _p.Select(Soften)], anchorX, anchorY);

    /// <summary>Puxa a cor para o cinza de mesmo brilho. É o ajuste único de saturação do jogo: 0 deixa como está, 100 tira toda a cor.</summary>
    public static uint Soften(uint color)
    {
        const int amount = 32;
        int r = (int)(color >> 16 & 255), g = (int)(color >> 8 & 255), b = (int)(color & 255), grey = (r * 30 + g * 59 + b * 11) / 100;
        uint Mix(int c) => (uint)(c + (grey - c) * amount / 100);
        return color & 0xFF000000 | Mix(r) << 16 | Mix(g) << 8 | Mix(b);
    }
}
