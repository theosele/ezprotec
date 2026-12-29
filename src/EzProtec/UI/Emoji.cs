using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace EzProtec.UI;

/// <summary>
/// Emojis coloridos, com a fonte do próprio Windows. O desenho de texto do WinForms só os mostra em uma cor,
/// então cada um é desenhado pelo Direct2D em uma imagem, que fica guardada para as próximas vezes.
/// </summary>
internal static unsafe class ColorEmoji
{
    private const int MaxCached = 3000;

    [DllImport("d2d1.dll")] private static extern int D2D1CreateFactory(int type, in Guid iid, nint options, out nint factory);
    [DllImport("dwrite.dll")] private static extern int DWriteCreateFactory(int type, in Guid iid, out nint factory);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important, Color; }
    [StructLayout(LayoutKind.Sequential)]
    private struct TargetProperties { public int Type, Format, Alpha; public float DpiX, DpiY; public int Usage, MinLevel; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Box { public int Left, Top, Right, Bottom; }

    private static readonly Dictionary<(string, int), Bitmap?> Images = [];
    private static nint _target, _writer, _brush;
    private static bool _broken;

    private static void* Slot(nint o, int index) => (*(void***)o)[index];

    /// <returns>Imagem quadrada com este lado, ou null se o Windows não conseguir; não descartar.</returns>
    public static Bitmap? Get(string emoji, int size)
    {
        if (_broken || size < 4) return null;
        if (Images.TryGetValue((emoji, size), out var image)) return image;
        if (Images.Count >= MaxCached)
        {
            foreach (var old in Images.Values) old?.Dispose();
            Images.Clear();
        }
        if (_target == 0 && !Start()) { _broken = true; return null; }
        return Images[(emoji, size)] = Render(emoji, size);
    }

    private static bool Start()
    {
        nint factory = 0;
        try
        {
            if (D2D1CreateFactory(0, new Guid("06152247-6f50-465a-9245-118bfd3b6007"), 0, out factory) < 0) return false;
            if (_writer == 0 && DWriteCreateFactory(0, new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48"), out _writer) < 0) return false;
            // Desenho por software, BGRA com transparência já aplicada às cores.
            var properties = new TargetProperties { Type = 1, Format = 87, Alpha = 1, DpiX = 96, DpiY = 96 };
            nint target, brush;
            if (((delegate* unmanaged[Stdcall]<nint, TargetProperties*, nint*, int>)Slot(factory, 16))(factory, &properties, &target) < 0) return false;
            _target = target;
            ((delegate* unmanaged[Stdcall]<nint, int, void>)Slot(target, 34))(target, 2); // suavização em cinza: a colorida não combina com transparência
            var gray = stackalloc float[] { 0.45f, 0.45f, 0.45f, 1 }; // só para o que a fonte não tem em cores
            if (((delegate* unmanaged[Stdcall]<nint, float*, void*, nint*, int>)Slot(target, 8))(target, gray, null, &brush) < 0) { Stop(); return false; }
            _brush = brush;
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
        finally { if (factory != 0) Marshal.Release(factory); }
    }

    private static void Stop()
    {
        if (_brush != 0) Marshal.Release(_brush);
        if (_target != 0) Marshal.Release(_target);
        _brush = _target = 0;
    }

    private static Bitmap? Render(string emoji, int size)
    {
        // Desenha com folga e depois centraliza pelo que foi mesmo pintado: as margens da fonte são desiguais.
        var side = size * 2;
        nint dc = CreateCompatibleDC(0), dib = 0, before = 0, format = 0;
        try
        {
            var info = new BitmapInfo { Size = 40, Width = side, Height = -side, Planes = 1, Bits = 32 };
            dib = CreateDIBSection(dc, info, 0, out var bits, 0, 0);
            if (dib == 0) return null;
            before = SelectObject(dc, dib);

            fixed (char* family = "Segoe UI Emoji", locale = "pt-BR")
                if (((delegate* unmanaged[Stdcall]<nint, char*, nint, int, int, int, float, char*, nint*, int>)Slot(_writer, 15))
                    (_writer, family, 0, 400, 0, 5, size * 0.76f, locale, &format) < 0) return null;
            ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(format, 3))(format, 2); // centralizado na horizontal
            ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(format, 4))(format, 2); // e na vertical
            ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(format, 5))(format, 1); // sem quebrar linha

            var box = new Box { Right = side, Bottom = side };
            if (((delegate* unmanaged[Stdcall]<nint, nint, Box*, int>)Slot(_target, 57))(_target, dc, &box) < 0) return null;
            var area = stackalloc float[] { 0, 0, side, side };
            var clear = stackalloc float[] { 0, 0, 0, 0 };
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(_target, 48))(_target);
            ((delegate* unmanaged[Stdcall]<nint, float*, void>)Slot(_target, 47))(_target, clear);
            fixed (char* text = emoji) // 4: com as cores da fonte
                ((delegate* unmanaged[Stdcall]<nint, char*, int, nint, float*, nint, int, int, void>)Slot(_target, 27))(_target, text, emoji.Length, format, area, _brush, 4, 0);
            if (((delegate* unmanaged[Stdcall]<nint, void*, void*, int>)Slot(_target, 49))(_target, null, null) < 0) { Stop(); return null; }
            GdiFlush();
            return Crop((uint*)bits, side, size);
        }
        finally
        {
            if (format != 0) Marshal.Release(format);
            if (before != 0) SelectObject(dc, before);
            if (dib != 0) DeleteObject(dib);
            DeleteDC(dc);
        }
    }

    private static Bitmap? Crop(uint* pixels, int side, int size)
    {
        int left = side, top = side, right = -1, bottom = -1;
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
                if (pixels[y * side + x] >> 24 != 0)
                {
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                }
        if (right < 0) return null;
        int width = right - left + 1, height = bottom - top + 1;
        using var all = new Bitmap(side, side, side * 4, PixelFormat.Format32bppPArgb, (nint)pixels);
        var image = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(image);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        // Só reduz se não couber; um emoji pequeno continua pequeno.
        var scale = Math.Min(1.0, (double)size / Math.Max(width, height));
        int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(height * scale));
        g.DrawImage(all, new Rectangle((size - w) / 2, (size - h) / 2, w, h), new Rectangle(left, top, width, height), GraphicsUnit.Pixel);
        return image;
    }
}

/// <summary>Reconhece emojis no meio de um texto e escreve os dois juntos.</summary>
internal static class EmojiText
{
    private const TextFormatFlags Plain = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    // Os símbolos antigos que o Unicode já mostra como emoji, sem precisar do seletor U+FE0F.
    private const string Old = "\u231A\u231B\u23E9\u23EA\u23EB\u23EC\u23F0\u23F3\u25FD\u25FE\u2614\u2615\u2648\u2649\u264A\u264B\u264C\u264D\u264E\u264F"
        + "\u2650\u2651\u2652\u2653\u267F\u2693\u26A1\u26AA\u26AB\u26BD\u26BE\u26C4\u26C5\u26CE\u26D4\u26EA\u26F2\u26F3\u26F5\u26FA\u26FD\u2705\u270A\u270B"
        + "\u2728\u274C\u274E\u2753\u2754\u2755\u2757\u2795\u2796\u2797\u27B0\u27BF\u2B1B\u2B1C\u2B50\u2B55";

    /// <summary>Um caractere visível (que pode ter vários códigos) é um emoji?</summary>
    public static bool IsEmoji(ReadOnlySpan<char> element)
    {
        if (element.IsEmpty || element.Contains('\uFE0E')) return false;
        if (element.Contains('\u20E3')) return true; // 1️⃣
        if (Rune.DecodeFromUtf16(element, out var rune, out _) != System.Buffers.OperationStatus.Done) return false;
        if (rune.IsBmp) return Old.Contains((char)rune.Value) || rune.Value >= 0xA9 && element.Contains('\uFE0F');
        return rune.Value is 0x1F004 or 0x1F0CF or 0x1F170 or 0x1F171 or 0x1F17E or 0x1F17F or 0x1F18E or (>= 0x1F191 and <= 0x1F19A)
            or (>= 0x1F1E6 and <= 0x1F1FF) or 0x1F201 or 0x1F202 or 0x1F21A or 0x1F22F or (>= 0x1F232 and <= 0x1F23A) or 0x1F250 or 0x1F251
            or (>= 0x1F300 and <= 0x1F64F) or (>= 0x1F680 and <= 0x1F6FF) or (>= 0x1F7E0 and <= 0x1F7EB) or (>= 0x1F90C and <= 0x1FAFF);
    }

    public static bool Has(string text)
    {
        foreach (var c in text)
            if (c is >= '\u20E3' or '\uFE0F' && (char.IsHighSurrogate(c) || c is '\u20E3' or '\uFE0F' || Old.Contains(c)))
                return Split(text).Any(p => p.Emoji);
        return false;
    }

    /// <summary>Trechos de texto e emojis, um a um, na ordem.</summary>
    public static IEnumerable<(string Text, bool Emoji)> Split(string text)
    {
        var start = 0;
        for (int at = 0, length; at < text.Length; at += length)
        {
            length = StringInfo.GetNextTextElementLength(text, at);
            if (!IsEmoji(text.AsSpan(at, length))) continue;
            if (at > start) yield return (text[start..at], false);
            yield return (text.Substring(at, length), true);
            start = at + length;
        }
        if (start < text.Length) yield return (text[start..], false);
    }

    /// <returns>Quantos emojis há, ou 0 se houver qualquer outra coisa.</returns>
    public static int CountAlone(string text)
    {
        var count = 0;
        foreach (var (part, emoji) in Split(text))
            if (emoji) count++;
            else if (part.AsSpan().Trim().Length > 0) return 0;
        return count;
    }

    /// <summary>Tamanho do emoji ao lado de um texto nesta fonte.</summary>
    public static int SizeFor(Font font) => (int)Math.Round(font.Size * 1.3);

    public static int TextWidth(Graphics g, string text, Font font) =>
        TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), Plain).Width;

    public static int LineWidth(Graphics g, string text, Font font) =>
        Split(text).Sum(p => p.Emoji ? SizeFor(font) + 1 : TextWidth(g, p.Text, font));

    public static void DrawEmoji(Graphics g, string emoji, Rectangle r, Font font, Color color)
    {
        if (ColorEmoji.Get(emoji, r.Width) is { } image) g.DrawImage(image, r);
        else TextRenderer.DrawText(g, emoji, font, r, color, Plain | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    /// <summary>Uma linha, com reticências se não couber.</summary>
    public static void WriteLine(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags flags)
    {
        var size = SizeFor(font);
        var room = r.Width - LineWidth(g, text, font);
        var x = r.X + (room <= 0 ? 0 : flags.HasFlag(TextFormatFlags.Right) ? room : flags.HasFlag(TextFormatFlags.HorizontalCenter) ? room / 2 : 0);
        flags &= ~(TextFormatFlags.Right | TextFormatFlags.HorizontalCenter);
        foreach (var (part, emoji) in Split(text))
        {
            var rest = new Rectangle(x, r.Y, r.Right - x, r.Height);
            if (rest.Width <= 0) return;
            if (!emoji)
            {
                TextRenderer.DrawText(g, part, font, rest, color, flags);
                x += TextWidth(g, part, font);
                continue;
            }
            if (rest.Width < size) { TextRenderer.DrawText(g, "…", font, rest, color, flags); return; }
            DrawEmoji(g, part, new Rectangle(x, r.Y + (r.Height - size) / 2, size, size), font, color);
            x += size + 1;
        }
    }
}

/// <summary>Texto de várias linhas com emojis, já com o lugar de cada pedaço.</summary>
internal sealed class EmojiLayout
{
    private readonly List<(string Text, bool Emoji, int X, int Line)> _pieces = [];
    private readonly int _emoji, _line;
    private int _lines = 1;

    public int Width { get; private set; }
    /// <summary>Até onde vai a última linha: a hora pode ficar ao lado, se couber.</summary>
    public int LastWidth { get; private set; }
    public int Height => _lines * _line;

    public EmojiLayout(Graphics g, string text, Font font, int max, int emoji)
    {
        _emoji = emoji;
        _line = Math.Max(TextRenderer.MeasureText(g, "Ág", font, Size.Empty, TextFormatFlags.NoPadding).Height, emoji + 2);
        var x = 0;
        void Break() { _lines++; x = LastWidth = 0; }
        void Put(string piece, bool isEmoji, int width, int visible)
        {
            if (x > 0 && x + visible > max) Break();
            _pieces.Add((piece, isEmoji, x, _lines - 1));
            LastWidth = x + visible;
            Width = Math.Max(Width, LastWidth);
            x += width;
        }

        var first = true;
        foreach (var line in text.Split('\n'))
        {
            if (!first) Break();
            first = false;
            foreach (var (part, isEmoji) in EmojiText.Split(line))
            {
                if (isEmoji) { Put(part, true, emoji + 1, emoji); continue; }
                foreach (var word in Words(part))
                {
                    var width = EmojiText.TextWidth(g, word, font);
                    var visible = word.EndsWith(' ') ? EmojiText.TextWidth(g, word.TrimEnd(' '), font) : width;
                    if (visible <= max) { Put(word, false, width, visible); continue; }
                    // Palavra maior que a linha, como um endereço: quebra onde for preciso.
                    for (int at = 0, length; at < word.Length; at += length)
                    {
                        length = StringInfo.GetNextTextElementLength(word, at);
                        var letter = word.Substring(at, length);
                        width = EmojiText.TextWidth(g, letter, font);
                        Put(letter, false, width, width);
                    }
                }
            }
        }
    }

    // Cada palavra leva os espaços que vêm depois dela.
    private static IEnumerable<string> Words(string text)
    {
        var start = 0;
        for (var i = 1; i < text.Length; i++)
            if (text[i - 1] == ' ' && text[i] != ' ') { yield return text[start..i]; start = i; }
        yield return text[start..];
    }

    public void Draw(Graphics g, Point at, Font font, Color color)
    {
        foreach (var (text, emoji, x, line) in _pieces)
        {
            var r = new Rectangle(at.X + x, at.Y + line * _line, _emoji, _line);
            if (emoji) EmojiText.DrawEmoji(g, text, new Rectangle(r.X, r.Y + (_line - _emoji) / 2, _emoji, _emoji), font, color);
            else TextRenderer.DrawText(g, text, font, r with { Width = 10_000 }, color,
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        }
    }
}
