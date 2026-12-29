using System.Buffers.Binary;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using EzProtec.Core;

namespace EzProtec.UI;

/// <summary>
/// GIFs e figurinhas do usuário, cifrados com a chave das conversas, na pasta que "Esqueci o PIN" apaga. São enviados
/// como arquivos de imagem comuns; o que faz uma figurinha aparecer sem balão é o nome, e outras versões a mostram como imagem.
/// </summary>
internal sealed class Shelf
{
    public sealed record Piece(string Path, bool Sticker);

    public const int StickerSide = 512;
    private const string StickerName = "figurinha-";

    private readonly ChatStore _store;
    private readonly string _folder;

    public event Action? Changed;

    public Shelf(ChatStore store)
    {
        _store = store;
        _folder = Path.Combine(store.Folder, "arquivos");
    }

    public static bool IsGif(Attachment file) => Path.GetExtension(file.Name).Equals(".gif", StringComparison.OrdinalIgnoreCase);
    public static bool IsSticker(Attachment file) => file.Name.StartsWith(StickerName, StringComparison.Ordinal) && Pictures.CanPreview(file);

    private static string Prefix(bool sticker) => sticker ? "minha-figurinha-" : "meu-gif-";
    private static string Context(string path) => "shelf:" + Path.GetFileNameWithoutExtension(path);

    /// <summary>Os usados por último vêm primeiro.</summary>
    public List<Piece> List(bool sticker)
    {
        try
        {
            if (sticker) AddStarters();
            return !Directory.Exists(_folder) ? [] : [.. new DirectoryInfo(_folder).GetFiles(Prefix(sticker) + "*.dat")
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name).Select(f => new Piece(f.FullName, sticker))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <returns>Null se o arquivo sumiu ou foi danificado.</returns>
    public byte[]? Read(Piece piece)
    {
        try
        {
            using var data = new MemoryStream();
            using var file = _store.OpenSealed(piece.Path, Context(piece.Path));
            file.CopyTo(data);
            return data.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return null; }
    }

    /// <summary>Nome com que vai na mensagem. O número só evita nomes iguais ao salvar.</summary>
    public static string NameFor(bool sticker, byte[] data) => (sticker ? StickerName : "gif-")
        + Convert.ToHexStringLower(SHA256.HashData(data))[..8] + (data.AsSpan().StartsWith("GIF8"u8) ? ".gif" : ".png");

    public void Used(Piece piece)
    {
        try { File.SetLastWriteTimeUtc(piece.Path, DateTime.UtcNow); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* só a ordem */ }
    }

    public void Remove(Piece piece)
    {
        File.Delete(piece.Path);
        Changed?.Invoke();
    }

    /// <returns>Null se deu certo; senão, o motivo.</returns>
    public string? AddFile(string path, bool sticker)
    {
        try
        {
            if (new FileInfo(path).Length > Pictures.MaxLocal) return "O arquivo é grande demais.";
            return Add(File.ReadAllBytes(path), sticker);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException or ArgumentException) { return e.Message; }
    }

    /// <summary>GIF animado entra como está; outras imagens viram figurinha de até 512 pontos, com o fundo transparente mantido.</summary>
    public string? Add(byte[] data, bool sticker)
    {
        try
        {
            var gif = data.AsSpan().StartsWith("GIF8"u8);
            if (!sticker && !gif) return "Só arquivos GIF entram aqui. Outras imagens podem virar figurinha.";
            using var picture = Pictures.Decode(new MemoryStream(data, 0, data.Length, false, true), new Size(StickerSide, StickerSide), transparent: true);
            if (picture is null) return WebP.Is(data) ? "Este Windows não conseguiu abrir a imagem WebP." : "Este arquivo não é uma imagem que o EzProtec consiga mostrar.";
            if (gif)
            {
                using var motion = Motion.Open(data);
                if (motion is not null || !sticker)
                    return data.Length > Pictures.MaxPreview ? $"O GIF passa do limite de {Pictures.MaxPreview / 1024 / 1024} MB." : Save(data, sticker);
            }
            // Já no tamanho, fica igual: uma figurinha recebida não vira outra ao ser guardada.
            if (data.AsSpan().StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47]) && data.Length is > 24 and <= 1024 * 1024
                && BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16)) == picture.Width && BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20)) == picture.Height)
                return Save(data, true);
            return Save(StickerPng(picture), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException or ArgumentException) { return e.Message; }
    }

    private static byte[] StickerPng(Bitmap picture)
    {
        var scale = Math.Min(1.0, (double)StickerSide / Math.Max(picture.Width, picture.Height));
        using var small = new Bitmap(Math.Max(1, (int)(picture.Width * scale)), Math.Max(1, (int)(picture.Height * scale)), PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(picture, 0, 0, small.Width, small.Height);
        }
        using var data = new MemoryStream();
        small.Save(data, ImageFormat.Png);
        return data.ToArray();
    }

    private string? Save(byte[] data, bool sticker)
    {
        if (sticker) AddStarters(); // antes, para a nova ficar na frente delas
        Directory.CreateDirectory(_folder);
        // O nome é sorteado, para não revelar que uma imagem conhecida está aqui.
        var path = Path.Combine(_folder, Prefix(sticker) + Guid.NewGuid().ToString("N") + ".dat");
        var temp = path + ".parte"; // sobras com este nome são limpas ao abrir
        using (var file = _store.CreateSealed(temp, Context(path)))
        {
            file.Write(data);
            file.Finish();
        }
        // Repetida: fica a que já havia. Cifrado, o mesmo conteúdo tem sempre o mesmo tamanho.
        var size = new FileInfo(temp).Length;
        foreach (var old in new DirectoryInfo(_folder).GetFiles(Prefix(sticker) + "*.dat").Where(f => f.Length == size))
            if (Read(new Piece(old.FullName, sticker)) is { } same && same.AsSpan().SequenceEqual(data))
            {
                File.Delete(temp);
                old.LastWriteTimeUtc = DateTime.UtcNow;
                Changed?.Invoke();
                return null;
            }
        File.Move(temp, path);
        Changed?.Invoke();
        return null;
    }

    // ---------- Emojis usados por último ----------

    private const int MaxRecent = 24;
    private string RecentPath => Path.Combine(_folder, "emojis-recentes.dat");

    public string[] RecentEmojis()
    {
        if (!File.Exists(RecentPath)) return [];
        try
        {
            using var file = _store.OpenSealed(RecentPath, "emojis");
            using var reader = new StreamReader(file);
            return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(MaxRecent)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return []; }
    }

    public void UsedEmoji(string emoji)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var temp = RecentPath + ".parte"; // sobras com este nome são limpas ao abrir
            using (var file = _store.CreateSealed(temp, "emojis"))
            {
                file.Write(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', RecentEmojis().Where(e => e != emoji).Prepend(emoji).Take(MaxRecent))));
                file.Finish();
            }
            File.Move(temp, RecentPath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* só a lista de recentes */ }
    }

    // ---------- Figurinhas que já vêm no programa ----------

    private bool _adding;

    /// <summary>Na primeira vez, para o painel não começar vazio. Depois são do usuário: as removidas não voltam.</summary>
    private void AddStarters()
    {
        var mark = Path.Combine(_folder, "figurinhas-iniciais.txt");
        if (_adding || File.Exists(mark)) return;
        _adding = true; // guardar avisa o painel, que lista de novo
        try
        {
            (string Text, int Color)[] all = [("Até mais!", 0x7B4FC9), ("Só um\nminuto", 0xA35C00), ("Urgente!", 0xD93025), ("Parabéns!", 0xB4367C),
                ("Obrigado!", 0x1F7AEC), ("Resolvido", 0x02735E), ("Bom dia!", 0xF29900), ("OK!", 0x1DAA61)];
            foreach (var (text, color) in all)
            {
                using var bitmap = Draw(text, Color.FromArgb(unchecked((int)0xFF000000) | color));
                using var data = new MemoryStream();
                bitmap.Save(data, ImageFormat.Png);
                Save(data.ToArray(), true);
            }
            File.WriteAllText(mark, "");
        }
        finally { _adding = false; }
    }

    private static Bitmap Draw(string text, Color color)
    {
        const int side = 384;
        using var bitmap = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(side / 2f, side / 2f);
        g.RotateTransform(-8);
        using var family = new FontFamily("Segoe UI");
        using var letters = new GraphicsPath();
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        letters.AddString(text, family, (int)FontStyle.Bold, 100, PointF.Empty, center);
        var box = letters.GetBounds();
        var scale = Math.Min(290 / box.Width, 170 / box.Height);
        using (var fit = new Matrix())
        {
            fit.Scale(scale, scale);
            fit.Translate(-box.X - box.Width / 2, -box.Y - box.Height / 2);
            letters.Transform(fit);
        }
        box = letters.GetBounds();
        box.Inflate(28, 30);
        using var card = Theme.Rounded(box, 34);
        using var edge = new Pen(Color.White, 22) { LineJoin = LineJoin.Round };
        using var shadow = new Pen(Color.FromArgb(50, 0, 0, 0), 28) { LineJoin = LineJoin.Round };
        using var back = new LinearGradientBrush(box, Theme.Mix(color, Color.White, 0.18), color, 90f);
        g.DrawPath(shadow, card);
        g.DrawPath(edge, card);
        g.FillPath(back, card);
        g.FillPath(Brushes.White, letters);
        // Sem sobra em volta, para a hora ficar perto na conversa.
        using var turned = g.Transform;
        var used = Rectangle.Intersect(Rectangle.Ceiling(RectangleF.Inflate(card.GetBounds(turned), 16, 16)), new Rectangle(0, 0, side, side));
        return bitmap.Clone(used, bitmap.PixelFormat);
    }
}
