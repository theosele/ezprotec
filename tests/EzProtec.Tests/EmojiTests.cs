using System.Drawing;
using System.IO;
using EzProtec.Core;
using EzProtec.UI;
using Xunit;

namespace EzProtec.Tests;

public sealed class EmojiTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ezprotec-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Theory]
    [InlineData("Bom dia!", false)]
    [InlineData("ação 123 # * © 🄯", false)]
    [InlineData("oi 😀", true)]
    [InlineData("⚡", true)]
    [InlineData("❤\uFE0F", true)]
    [InlineData("❤\uFE0E", false)]
    [InlineData("1\uFE0F\u20E3", true)]
    public void Reconhece_emojis_no_texto(string text, bool expected) => Assert.Equal(expected, EmojiText.Has(text));

    [Fact]
    public void Emoji_de_varios_codigos_fica_inteiro()
    {
        var parts = EmojiText.Split("a👨‍👩‍👧b👍🏽").ToArray();
        Assert.Equal([("a", false), ("👨‍👩‍👧", true), ("b", false), ("👍🏽", true)], parts);
    }

    [Fact]
    public void Conta_so_quando_nao_ha_texto()
    {
        Assert.Equal(2, EmojiText.CountAlone("😀 👍"));
        Assert.Equal(0, EmojiText.CountAlone("oi 😀"));
    }

    [Fact]
    public void Tabela_so_tem_emojis_inteiros_e_sem_repetir()
    {
        var all = EmojiList.All.SelectMany(c => c.Items).ToArray();
        Assert.True(all.Length > 500, $"só {all.Length}");
        Assert.All(all, i => Assert.True(EmojiText.Split(i.Text).ToArray() is [(_, true)], i.Text + " " + i.Words));
        Assert.Empty(all.GroupBy(i => i.Text).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    [Fact]
    public void Busca_ignora_acentos_e_combina_palavras()
    {
        Assert.Contains("❤\uFE0F", EmojiPicker.Find("coracao"));
        Assert.Equal(["💙"], EmojiPicker.Find("azul coração"));
        Assert.Empty(EmojiPicker.Find("xyzw"));
    }

    [Fact]
    public void Texto_quebra_dentro_da_largura()
    {
        using var bitmap = new Bitmap(10, 10);
        using var g = Graphics.FromImage(bitmap);
        using var font = new Font("Segoe UI", 15, GraphicsUnit.Pixel);
        var one = new EmojiLayout(g, "oi 😀", font, 200, 20);
        var many = new EmojiLayout(g, "uma frase comprida 😀 " + new string('x', 80) + "\nfim", font, 200, 20);
        Assert.True(many.Width <= 200);
        Assert.True(many.Height >= one.Height * 4);
        Assert.True(many.LastWidth < 60);
    }

    [Fact]
    public void Recentes_vem_do_ultimo_para_o_primeiro_e_ficam_cifrados()
    {
        var shelf = new Shelf(ChatStore.Open(_root, "1234"));
        Assert.Empty(shelf.RecentEmojis());
        foreach (var emoji in (string[])["😀", "👍", "😀"]) shelf.UsedEmoji(emoji);
        Assert.Equal(["😀", "👍"], new Shelf(ChatStore.Open(_root, "1234")).RecentEmojis());
        var raw = File.ReadAllBytes(Path.Combine(_root, "arquivos", "emojis-recentes.dat"));
        Assert.Equal(-1, raw.AsSpan().IndexOf("👍"u8));
    }

    // ---------- WebP ----------

    private static byte[] TinyWebP => Convert.FromBase64String("UklGRiIAAABXRUJQVlA4IBYAAAAwAQCdASoBAAEADsD+JaQAA3AAAAAA");

    [Fact]
    public void Le_o_tamanho_do_webp_no_cabecalho()
    {
        Assert.Equal(new Size(1, 1), WebP.SizeOf(TinyWebP));
        Assert.Null(WebP.SizeOf(TinyWebP.AsSpan(0, 35))); // cortado
        Assert.True(new Attachment("foto.webp", 10, new string('a', 64)).IsImage);
    }

    [Fact]
    public void Webp_grande_demais_ou_danificado_e_recusado()
    {
        var huge = TinyWebP;
        (huge[26], huge[27], huge[28], huge[29]) = (0xFF, 0x3F, 0xFF, 0x3F); // diz ter 16383 x 16383
        Assert.Null(Pictures.Decode(new MemoryStream(huge, 0, huge.Length, false, true), new Size(100, 100)));
        var broken = TinyWebP;
        broken[23] = 0;
        Assert.Null(Pictures.Decode(new MemoryStream(broken, 0, broken.Length, false, true), new Size(100, 100)));
    }

    [Fact]
    public void Webp_abre_se_o_windows_tiver_o_decodificador()
    {
        // O Windows Server do GitHub pode não ter; aí a imagem aparece como arquivo.
        using var picture = Pictures.Decode(new MemoryStream(TinyWebP, 0, TinyWebP.Length, false, true), new Size(100, 100));
        if (picture is not null) Assert.Equal(new Size(1, 1), picture.Size);
    }
}
