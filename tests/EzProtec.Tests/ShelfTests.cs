using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using EzProtec.Core;
using EzProtec.UI;
using Xunit;

namespace EzProtec.Tests;

public sealed class ShelfTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ezprotec-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ChatStore _store;
    private readonly Shelf _shelf;

    public ShelfTests()
    {
        _store = ChatStore.Open(_root, "1234");
        _shelf = new Shelf(_store);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private static byte[] Encode(Color color, ImageFormat format, int width = 40, int height = 30)
    {
        using var bitmap = new Bitmap(width, height);
        using (var g = Graphics.FromImage(bitmap)) g.Clear(color);
        using var data = new MemoryStream();
        bitmap.Save(data, format);
        return data.ToArray();
    }

    /// <summary>Junta GIFs de um quadro só em um animado: a paleta de cada um vira local.</summary>
    internal static byte[] Animated(int hundredths, params Color[] colors)
    {
        var output = new MemoryStream();
        for (var i = 0; i < colors.Length; i++)
        {
            var one = Encode(colors[i], ImageFormat.Gif);
            var palette = 3 << ((one[10] & 7) + 1);
            if (i == 0)
            {
                output.Write(one, 0, 10);
                output.Write([0, 0, 0]); // sem paleta global
                output.Write([0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, 0, 0, 0]);
            }
            var at = 13 + palette;
            while (one[at] == 0x21) { at += 2; while (one[at] != 0) at += one[at] + 1; at++; } // extensões do original
            output.Write([0x21, 0xF9, 4, 4, (byte)hundredths, 0, 0, 0]);
            output.Write(one, at, 9);
            output.WriteByte((byte)(0x80 | one[10] & 7));
            output.Write(one, 13, palette);
            output.Write(one, at + 10, one.Length - at - 11);
        }
        output.WriteByte(0x3B);
        return output.ToArray();
    }

    [Fact]
    public void Gif_entra_como_esta_cifrado_e_sem_repetir()
    {
        var gif = Animated(5, Color.Red, Color.Blue);
        Assert.Null(_shelf.Add(gif, false));
        Assert.Null(_shelf.Add(gif, false));
        var piece = Assert.Single(_shelf.List(false));
        Assert.Equal(gif, _shelf.Read(piece));
        Assert.Equal(-1, File.ReadAllBytes(piece.Path).AsSpan().IndexOf("GIF8"u8));
        Assert.Equal(gif, new Shelf(ChatStore.Open(_root, "1234")).Read(piece)); // depois de reabrir

        Assert.NotNull(_shelf.Add(Encode(Color.Red, ImageFormat.Png), false)); // só GIF entre os GIFs
        Assert.NotNull(_shelf.Add([1, 2, 3], true));
        Assert.NotNull(_shelf.Add([.. "GIF89a"u8, 1, 2, 3], false));
        _shelf.Remove(piece);
        Assert.Empty(_shelf.List(false));
    }

    [Fact]
    public void Imagem_vira_figurinha_menor_e_mantem_a_transparencia()
    {
        Assert.Null(_shelf.Add(Encode(Color.FromArgb(0, 0, 0, 0), ImageFormat.Png, 1200, 600), true));
        var data = _shelf.Read(_shelf.List(true)[0])!; // a última adicionada vem primeiro
        using var picture = new Bitmap(new MemoryStream(data));
        Assert.Equal(new Size(512, 256), picture.Size);
        Assert.Equal(0, picture.GetPixel(100, 100).A);

        var name = Shelf.NameFor(true, data);
        Assert.True(Shelf.IsSticker(new Attachment(name, data.Length, new string('a', 64))));
        Assert.Equal(name, Attachment.CleanName(name)); // aceito por quem recebe
        Assert.False(Shelf.IsSticker(new Attachment("figurinha-1.exe", 10, new string('a', 64))));
        Assert.False(Shelf.IsSticker(new Attachment("foto.png", 10, new string('a', 64))));
    }

    [Fact]
    public void Figurinhas_iniciais_removidas_nao_voltam()
    {
        var first = _shelf.List(true);
        Assert.Equal(8, first.Count);
        foreach (var piece in first) _shelf.Remove(piece);
        Assert.Empty(new Shelf(_store).List(true));
    }

    [Fact]
    public void Gif_troca_de_quadro_no_tempo_e_recomeca()
    {
        Assert.Null(Motion.Open(Animated(5, Color.Red))); // um quadro só não anima
        Assert.Null(Motion.Open(Encode(Color.Red, ImageFormat.Png)));
        using var motion = Motion.Open(Animated(5, Color.Red, Color.Blue))!;
        Color Now() { using var copy = new Bitmap(motion.Image); return copy.GetPixel(5, 5); }
        var time = Environment.TickCount64;
        Assert.True(Now().R > 200);
        Assert.False(motion.Advance(time - 1000));
        Assert.True(motion.Advance(time + 1000));
        Assert.True(Now().B > 200);
        Assert.False(motion.Advance(time + 1049));
        Assert.True(motion.Advance(time + 1050));
        Assert.True(Now().R > 200);
    }
}
