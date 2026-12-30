using System.Runtime.InteropServices;
using System.Security.Cryptography;
using EzProtec.Core;
using EzProtec.Security;

namespace EzProtec.UI;

/// <summary>Imagens recebidas de outras pessoas: limita tamanho e formato antes de abrir.</summary>
internal static class Pictures
{
    /// <summary>Até aqui a imagem é baixada sozinha e aparece na conversa; acima, é tratada como arquivo.</summary>
    public const long MaxPreview = 10 * 1024 * 1024;
    public const long MaxLocal = 50 * 1024 * 1024;
    private const long MaxPixels = 50_000_000;

    public static bool CanPreview(Attachment file) => file.IsImage && file.Size <= MaxPreview;

    /// <returns>Null se o conteúdo não for uma imagem aceitável.</returns>
    public static Bitmap? Load(ChatStore store, Attachment file, Size max, bool transparent = false)
    {
        try
        {
            using var data = new MemoryStream();
            foreach (var chunk in store.ReadFile(file)) data.Write(chunk);
            return Decode(data, max, transparent: transparent);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return null; }
    }

    /// <summary>Imagem escolhida neste computador, com os mesmos cuidados das recebidas.</summary>
    public static Bitmap? LoadFile(string path, Size max, bool transparent = false)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > MaxLocal) return null;
            using var data = new MemoryStream();
            file.CopyTo(data);
            return Decode(data, max, transparent: transparent);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <returns>Null se o conteúdo não for uma imagem aceitável.</returns>
    public static Bitmap? Decode(MemoryStream data, Size max, long maxPixels = MaxPixels, bool transparent = false)
    {
        try
        {
            var bytes = data.GetBuffer().AsSpan(0, (int)data.Length);
            var webp = WebP.Is(bytes);
            if (!webp && !HasKnownHeader(bytes)) return null;
            data.Position = 0;
            // Sem validar, só o cabeçalho é lido: dá para recusar uma imagem gigante antes de ocupar a memória.
            using var image = webp ? WebP.Load(bytes, maxPixels) : Image.FromStream(data, false, false);
            if (image is null) return null;
            if ((long)image.Width * image.Height > maxPixels) return null;
            Rotate(image);
            var scale = Math.Min(1, Math.Min((double)max.Width / image.Width, (double)max.Height / image.Height));
            var bitmap = new Bitmap(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
            using var g = Graphics.FromImage(bitmap);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            if (!transparent) g.Clear(Color.White);
            g.DrawImage(image, 0, 0, bitmap.Width, bitmap.Height);
            return bitmap;
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException or IOException) { return null; }
    }

    private static bool HasKnownHeader(ReadOnlySpan<byte> data) =>
        data.StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47]) || data.StartsWith((byte[])[0xFF, 0xD8, 0xFF])
        || data.StartsWith("GIF8"u8) || data.StartsWith("BM"u8);

    // Fotos de celular vêm deitadas, com a posição certa anotada no arquivo.
    private static void Rotate(Image image)
    {
        const int orientation = 0x0112;
        if (!image.PropertyIdList.Contains(orientation) || image.GetPropertyItem(orientation)?.Value is not { Length: > 0 } value) return;
        var turn = value[0] switch { 3 => RotateFlipType.Rotate180FlipNone, 6 => RotateFlipType.Rotate90FlipNone, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone };
        if (turn != RotateFlipType.RotateNoneFlipNone) image.RotateFlip(turn);
    }
}

/// <summary>Imagem ampliada, em janela protegida.</summary>
internal sealed class PictureForm : GuardedForm
{
    /// <param name="owner">O que soltar ao fechar, se não for só a imagem.</param>
    public PictureForm(Image bitmap, IDisposable? owner = null)
    {
        Text = "EzProtec - Imagem";
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
        ClientSize = new Size(Math.Clamp(bitmap.Width, 240, screen.Width * 8 / 10), Math.Clamp(bitmap.Height, 180, screen.Height * 8 / 10));
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Controls.Add(new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = bitmap, BackColor = Color.FromArgb(24, 26, 26) });
        Disposed += (_, _) => (owner ?? bitmap).Dispose(); // depois de a caixa parar de animar
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Frame(this); }
}
