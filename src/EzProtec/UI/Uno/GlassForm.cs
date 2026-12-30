using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using EzProtec.Security;

namespace EzProtec.UI.Uno;

/// <summary>
/// Janela sem borda e sem fundo: o que não é desenhado mostra o que está atrás dela, ao vivo. Arrasta-se por qualquer lugar
/// que não seja clicável e muda-se o tamanho pelas beiradas.
/// A transparência vem do próprio compositor do Windows; uma janela "layered" poderia perder a proteção contra captura.
/// </summary>
internal abstract class GlassForm : GuardedForm
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BlurBehind { public uint Flags; public int Enable; public nint Region; public int Maximized; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important, Colors; }

    [DllImport("dwmapi.dll")] private static extern int DwmEnableBlurBehindWindow(nint window, in BlurBehind blur);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);

    private nint _dc, _dib, _bits, _before;
    private Bitmap? _canvas;

    /// <summary>De 0 a 100, sobre tudo o que é desenhado.</summary>
    protected int Fading;

    protected GlassForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
    }

    protected abstract void PaintGlass(Graphics g);
    /// <summary>O ponto é clicável; nos outros, o clique arrasta a janela.</summary>
    protected abstract bool IsControl(Point p);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Uma região vazia: nada é borrado, mas o Windows passa a respeitar a transparência de cada ponto.
        var region = CreateRectRgn(0, 0, -1, -1);
        DwmEnableBlurBehindWindow(Handle, new BlurBehind { Flags = 3, Enable = 1, Region = region });
        DeleteObject(region);
        int square = 1, none = unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(Handle, 33, ref square, 4); // sem cantos redondos nem contorno do Windows 11
        DwmSetWindowAttribute(Handle, 34, ref none, 4);
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x84;
        base.WndProc(ref m);
        if (m.Msg != WM_NCHITTEST || m.Result != 1) return;
        var p = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
        var edge = LogicalToDeviceUnits(7);
        int x = p.X < edge ? 0 : p.X >= Width - edge ? 2 : 1, y = p.Y < edge ? 0 : p.Y >= Height - edge ? 2 : 1;
        if (x != 1 || y != 1) m.Result = (nint)((int[])[13, 12, 14, 10, 1, 11, 16, 15, 17])[y * 3 + x];
        else if (!IsControl(p)) m.Result = 2; // como se fosse a barra de título
    }

    private void MakeCanvas()
    {
        if (_canvas is not null && _canvas.Size == ClientSize) return;
        FreeCanvas();
        _dc = CreateCompatibleDC(0);
        _dib = CreateDIBSection(_dc, new BitmapInfo { Size = 40, Width = ClientSize.Width, Height = -ClientSize.Height, Planes = 1, Bits = 32 }, 0, out _bits, 0, 0);
        if (_dib == 0) { FreeCanvas(); return; }
        _before = SelectObject(_dc, _dib);
        _canvas = new Bitmap(ClientSize.Width, ClientSize.Height, ClientSize.Width * 4, PixelFormat.Format32bppPArgb, _bits);
    }

    private void FreeCanvas()
    {
        _canvas?.Dispose();
        _canvas = null;
        if (_dib != 0) { SelectObject(_dc, _before); DeleteObject(_dib); }
        if (_dc != 0) DeleteDC(_dc);
        _dc = _dib = 0;
    }

    protected override unsafe void OnPaint(PaintEventArgs e)
    {
        if (Guard == GuardLevel.None || ClientSize.Width < 1 || ClientSize.Height < 1) return;
        MakeCanvas();
        if (_canvas is null) return;
        using (var g = Graphics.FromImage(_canvas))
        {
            g.Clear(Color.Transparent);
            PaintGlass(g);
        }
        if (Fading > 0)
        {
            var keep = (100 - Math.Clamp(Fading, 0, 100)) * 256 / 100;
            foreach (ref var b in new Span<byte>((void*)_bits, _canvas.Width * _canvas.Height * 4)) b = (byte)(b * keep >> 8);
        }
        var to = e.Graphics.GetHdc();
        BitBlt(to, 0, 0, _canvas.Width, _canvas.Height, _dc, 0, 0, 0x00CC0020);
        e.Graphics.ReleaseHdc(to);
    }

    /// <summary>A janela como está, para os testes.</summary>
    internal Bitmap Picture()
    {
        var picture = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        PaintGlass(g);
        return picture;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) FreeCanvas();
        base.Dispose(disposing);
    }
}
