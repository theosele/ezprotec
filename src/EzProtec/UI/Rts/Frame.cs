using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace EzProtec.UI.Rts;

/// <summary>
/// Quadro montado na memória e copiado de uma vez para a janela. Compor assim, sem GDI+ para cada sprite,
/// é o que permite centenas de desenhos por quadro gastando pouco processador.
/// </summary>
internal sealed unsafe class Frame : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, XPels, YPels, Used, Important, Color; }

    [DllImport("gdi32.dll")]
    private static extern int SetDIBitsToDevice(nint dc, int x, int y, int w, int h, int sourceX, int sourceY, uint firstLine, uint lines, uint* bits, BitmapInfo* info, uint usage);

    private uint[] _pixels = [], _back = [], _ground = [];
    private Bitmap? _backImage; // a mesma memória de _back

    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>Ajusta o tamanho e prepara o fundo, cobrindo a área toda sem distorcer.</summary>
    public void Prepare(int width, int height, Image? picture)
    {
        if (width != Width || height != Height)
        {
            (Width, Height) = (width, height);
            _pixels = GC.AllocateUninitializedArray<uint>(width * height, pinned: true);
            _back = GC.AllocateUninitializedArray<uint>(width * height, pinned: true);
            _ground = GC.AllocateUninitializedArray<uint>(width * height);
            _backImage?.Dispose();
            _backImage = new Bitmap(width, height, width * 4, PixelFormat.Format32bppRgb, Marshal.UnsafeAddrOfPinnedArrayElement(_back, 0));
        }
        using (var g = Graphics.FromImage(_backImage!))
        {
            g.Clear(Color.FromArgb(74, 98, 66));
            if (picture is not null)
            {
                var scale = Math.Max((float)width / picture.Width, (float)height / picture.Height);
                var size = new SizeF(picture.Width * scale, picture.Height * scale);
                // Em tela cheia o print entra ponto por ponto, exatamente sobre o que estava ali.
                g.InterpolationMode = scale == 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(picture, (width - size.Width) / 2, (height - size.Height) / 2, size.Width, size.Height);
            }
            // Só um pouco mais escuro: destaca as peças, mas ainda parece a tela de verdade.
            using var shade = new SolidBrush(Color.FromArgb(28, 10, 14, 26));
            g.FillRectangle(shade, 0, 0, width, height);
        }
    }

    /// <summary>Começa a desenhar o chão, que fica guardado: ele muda pouco e é a parte mais cara do quadro.</summary>
    public void BeginGround() => _back.CopyTo(_pixels, 0);
    public void KeepGround() => _pixels.CopyTo(_ground, 0);
    public void Begin() => _ground.CopyTo(_pixels, 0);

    /// <param name="tint">Cor misturada pela metade, ou 0 para nenhuma.</param>
    public void Draw(Sprite s, int x, int y, uint tint = 0)
    {
        x -= s.AnchorX; y -= s.AnchorY;
        int left = Math.Max(0, -x), right = Math.Min(s.Width, Width - x), top = Math.Max(0, -y), bottom = Math.Min(s.Height, Height - y);
        if (left >= right) return;
        for (var j = top; j < bottom; j++)
        {
            var from = s.Pixels.AsSpan(j * s.Width + left, right - left);
            var to = _pixels.AsSpan((y + j) * Width + x + left, right - left);
            for (var i = 0; i < from.Length; i++)
            {
                var p = from[i];
                if (p == 0) continue;
                if (tint != 0) p = 0xFF000000 | (((p & 0xFEFEFE) >> 1) + ((tint & 0xFEFEFE) >> 1));
                to[i] = p >= 0xFF000000 ? p : Blend(to[i], p);
            }
        }
    }

    private static uint Blend(uint below, uint above)
    {
        uint a = above >> 24, rest = 256 - a;
        return (((below & 0xFF00FF) * rest + (above & 0xFF00FF) * a) >> 8 & 0xFF00FF) | (((below & 0xFF00) * rest + (above & 0xFF00) * a) >> 8 & 0xFF00);
    }

    /// <param name="color">ARGB; com transparência, mistura.</param>
    public void Fill(int x, int y, int w, int h, uint color)
    {
        int left = Math.Max(0, x), right = Math.Min(Width, x + w);
        if (left >= right) return;
        for (var j = Math.Max(0, y); j < Math.Min(Height, y + h); j++)
        {
            var row = _pixels.AsSpan(j * Width + left, right - left);
            if (color >= 0xFF000000) row.Fill(color);
            else for (var i = 0; i < row.Length; i++) row[i] = Blend(row[i], color);
        }
    }

    public void Border(int x, int y, int w, int h, int thick, uint color)
    {
        Fill(x, y, w, thick, color); Fill(x, y + h - thick, w, thick, color);
        Fill(x, y + thick, thick, h - 2 * thick, color); Fill(x + w - thick, y + thick, thick, h - 2 * thick, color);
    }

    /// <summary>Deixa tudo o que foi desenhado mais transparente, de uma vez: o que se sobrepõe não aparece dobrado.</summary>
    /// <param name="percent">0 não muda nada; 100 mostraria só o fundo.</param>
    public void Fade(int percent)
    {
        if (percent <= 0) return;
        var part = percent * 256 / 100;
        Vector<ushort> back = new((ushort)part), front = new((ushort)(256 - part));
        var to = MemoryMarshal.Cast<uint, Vector<byte>>(_pixels.AsSpan());
        var from = MemoryMarshal.Cast<uint, Vector<byte>>(_back.AsSpan());
        for (var i = 0; i < to.Length; i++)
        {
            if (to[i] == from[i]) continue; // só fundo neste trecho
            Vector.Widen(to[i], out var a, out var b);
            Vector.Widen(from[i], out var c, out var d);
            to[i] = Vector.Narrow((a * front + c * back) >> 8, (b * front + d * back) >> 8);
        }
    }

    /// <summary>Mistura um pedaço do fundo por cima de um painel já pintado, para ele também ficar transparente.</summary>
    public void FadePanel(Graphics g, Rectangle place, int percent)
    {
        if (percent <= 0 || _backImage is null) return;
        using var mix = new ImageAttributes();
        mix.SetColorMatrix(new ColorMatrix { Matrix33 = percent / 100f });
        g.DrawImage(_backImage, new Rectangle(Point.Empty, place.Size), place.X, place.Y, place.Width, place.Height, GraphicsUnit.Pixel, mix);
    }

    public void Dispose() => _backImage?.Dispose();

    public void Show(Graphics g)
    {
        if (_pixels.Length == 0) return;
        var info = new BitmapInfo { Size = 40, Width = Width, Height = -Height, Planes = 1, Bits = 32 };
        var dc = g.GetHdc();
        fixed (uint* bits = _pixels) SetDIBitsToDevice(dc, 0, 0, Width, Height, 0, 0, 0, (uint)Height, bits, &info, 0);
        g.ReleaseHdc(dc);
    }
}
