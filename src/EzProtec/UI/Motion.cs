using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace EzProtec.UI;

/// <summary>GIF animado, um quadro de cada vez.</summary>
internal sealed class Motion : IDisposable
{
    // Um GIF pequeno em disco pode abrir em quadros enormes; acima disto, fica a imagem parada.
    private const long MaxPixels = 4_000_000;
    private const int MaxFrames = 2000;

    private readonly MemoryStream _data; // precisa continuar aberto enquanto a imagem existir
    private readonly int[] _delays;
    private int _frame;
    private long _next;

    public Image Image { get; }

    private Motion(MemoryStream data, Image image, int[] delays)
    {
        (_data, Image, _delays) = (data, image, delays);
        _next = Environment.TickCount64 + delays[0];
    }

    /// <returns>Null se não for um GIF, tiver um quadro só ou passar dos limites.</returns>
    public static Motion? Open(byte[] bytes)
    {
        if (!bytes.AsSpan().StartsWith("GIF8"u8)) return null;
        var data = new MemoryStream(bytes, false);
        Image? image = null;
        try
        {
            image = Image.FromStream(data, false, false);
            if ((long)image.Width * image.Height <= MaxPixels && image.FrameDimensionsList.Contains(System.Drawing.Imaging.FrameDimension.Time.Guid)
                && image.GetFrameCount(System.Drawing.Imaging.FrameDimension.Time) is > 1 and <= MaxFrames and var count)
            {
                var delays = new int[count];
                var raw = image.PropertyIdList.Contains(0x5100) ? image.GetPropertyItem(0x5100)?.Value : null;
                for (var i = 0; i < count; i++)
                {
                    var ms = raw is not null && raw.Length >= i * 4 + 4 ? BitConverter.ToInt32(raw, i * 4) * 10L : 0;
                    delays[i] = ms < 20 ? 100 : (int)Math.Min(ms, 10_000); // como nos navegadores
                }
                return new Motion(data, image, delays);
            }
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException) { /* GIF danificado */ }
        image?.Dispose();
        data.Dispose();
        return null;
    }

    /// <returns>True se mudou de quadro.</returns>
    public bool Advance(long now)
    {
        if (now < _next) return false;
        var frame = (_frame + 1) % _delays.Length;
        try { Image.SelectActiveFrame(System.Drawing.Imaging.FrameDimension.Time, frame); }
        catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException) { _next = long.MaxValue; return false; } // para no último bom
        _frame = frame;
        _next = now + _delays[frame];
        return true;
    }

    public void Dispose() { Image.Dispose(); _data.Dispose(); }
}

/// <summary>Anima os GIFs que estão à vista em um controle e solta os que saíram dela.</summary>
internal sealed class MotionPlayer : IDisposable
{
    private sealed class Entry { public Motion? Motion; public Rectangle Place; public int Round; }

    private readonly Control _owner;
    private readonly Dictionary<object, Entry> _entries = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    private int _round;

    public int Playing => _entries.Values.Count(e => e.Motion is not null);

    public MotionPlayer(Control owner)
    {
        _owner = owner;
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>Chamar no começo e no fim de cada desenho.</summary>
    public void Begin() => _round++;

    public void End()
    {
        foreach (var (key, entry) in _entries.Where(e => e.Value.Round != _round).ToArray()) { entry.Motion?.Dispose(); _entries.Remove(key); }
        _timer.Enabled = Playing > 0;
    }

    /// <returns>O quadro atual, ou null para desenhar a imagem parada.</returns>
    public Image? Frame(object key, Rectangle place, Func<Motion?> open)
    {
        if (!_entries.TryGetValue(key, out var entry)) _entries[key] = entry = new Entry { Motion = open() };
        (entry.Place, entry.Round) = (place, _round);
        return entry.Motion?.Image;
    }

    private void Tick()
    {
        // Escondido, para; o próximo desenho começa de novo.
        if (!_owner.Visible || _owner.FindForm() is null or { WindowState: FormWindowState.Minimized }) { _timer.Stop(); return; }
        var now = Environment.TickCount64;
        foreach (var entry in _entries.Values)
            if (entry.Motion?.Advance(now) == true) _owner.Invalidate(entry.Place);
    }

    public void Clear()
    {
        _timer.Stop();
        foreach (var entry in _entries.Values) entry.Motion?.Dispose();
        _entries.Clear();
    }

    public void Dispose() { Clear(); _timer.Dispose(); }
}

/// <summary>
/// WebP, o formato das figurinhas do WhatsApp, pelo decodificador do Windows, que o atualiza pela Microsoft Store.
/// Serve também para imagens recebidas: por isso o tamanho é conferido no cabeçalho antes de o decodificador ver o arquivo.
/// </summary>
internal static unsafe class WebP
{
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid type, nint outer, uint context, in Guid iid, out nint result);
    [DllImport("windowscodecs.dll")] private static extern int WICConvertBitmapSource(in Guid format, nint source, out nint result);

    private static readonly Guid Factory = new("cacaf262-9370-4615-a13b-9f5539da4c0a"), IFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70"),
        Bgra = new("6fddc324-4e03-4bfe-b185-3d77768dc90f");

    public static bool Is(ReadOnlySpan<byte> data) => data.Length > 12 && data.StartsWith("RIFF"u8) && data[8..].StartsWith("WEBP"u8);

    [DllImport("shlwapi.dll")] private static extern nint SHCreateMemStream(byte* data, uint size);

    private static void* Slot(nint o, int index) => (*(void***)o)[index];

    /// <summary>Largura e altura anotadas no arquivo, ou null se o começo dele não estiver certo.</summary>
    public static Size? SizeOf(ReadOnlySpan<byte> data)
    {
        if (!Is(data) || data.Length < 30 || BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) + 8L > data.Length) return null;
        var kind = data.Slice(12, 4);
        if (kind.SequenceEqual("VP8X"u8))
            return new Size(1 + (data[24] | data[25] << 8 | data[26] << 16), 1 + (data[27] | data[28] << 8 | data[29] << 16));
        if (kind.SequenceEqual("VP8L"u8) && data[20] == 0x2F)
        {
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(data[21..]);
            return new Size((int)(bits & 0x3FFF) + 1, (int)(bits >> 14 & 0x3FFF) + 1);
        }
        if (kind.SequenceEqual("VP8 "u8) && data.Slice(23, 3).SequenceEqual((byte[])[0x9D, 0x01, 0x2A]))
            return new Size(BinaryPrimitives.ReadUInt16LittleEndian(data[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(data[28..]) & 0x3FFF);
        return null;
    }

    /// <returns>Null se este Windows não abre WebP ou o arquivo não presta. De um WebP animado, só o primeiro quadro.</returns>
    public static Bitmap? Load(ReadOnlySpan<byte> data, long maxPixels)
    {
        if (SizeOf(data) is not { Width: > 0, Height: > 0 } size || (long)size.Width * size.Height > maxPixels) return null;
        nint stream = 0, factory = 0, decoder = 0, frame = 0, source = 0;
        try
        {
            if (CoCreateInstance(Factory, 0, 1, IFactory, out factory) < 0) return null;
            fixed (byte* bytes = data) stream = SHCreateMemStream(bytes, (uint)data.Length); // guarda uma cópia
            if (stream == 0) return null;
            if (((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint*, int>)Slot(factory, 4))(factory, stream, null, 0, &decoder) < 0) return null;
            if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(decoder, 13))(decoder, 0, &frame) < 0) return null;
            if (WICConvertBitmapSource(Bgra, frame, out source) < 0) return null;
            uint width, height;
            if (((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Slot(source, 3))(source, &width, &height) < 0) return null;
            // Tem de ser o tamanho anunciado, que já passou pelo limite.
            if (width != size.Width || height != size.Height) return null;
            var bitmap = new Bitmap((int)width, (int)height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var bits = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, bitmap.PixelFormat);
            var ok = ((delegate* unmanaged[Stdcall]<nint, void*, uint, uint, nint, int>)Slot(source, 7))(source, null, (uint)bits.Stride, (uint)bits.Stride * height, bits.Scan0) >= 0;
            bitmap.UnlockBits(bits);
            if (ok) return bitmap;
            bitmap.Dispose();
            return null;
        }
        finally { foreach (var o in (nint[])[source, frame, decoder, stream, factory]) if (o != 0) Marshal.Release(o); }
    }
}
