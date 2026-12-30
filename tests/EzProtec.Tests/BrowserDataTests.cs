using System.IO;
using System.Security.Cryptography;
using System.Text;
using EzProtec.Core;
using Xunit;

namespace EzProtec.Tests;

public sealed class BrowserDataTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ezprotec-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ChatStore _store;
    private readonly BrowserData _data;
    private string At(string path) => Path.Combine(_dir, path);
    private string Cookies => At(@"navegador\EBWebView\Default\Network\Cookies");

    public BrowserDataTests()
    {
        _store = ChatStore.Open(_dir, "1234");
        _data = new BrowserData(_store, TimeSpan.FromSeconds(3));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private async Task Use(string cookies)
    {
        await _data.OpenAsync();
        Put(Cookies, cookies);
        Put(At(@"navegador\EBWebView\Local State"), "chave");
        Put(At(@"navegador\EBWebView\Default\Cache\x"), "cache");
        File.WriteAllBytes(At(@"navegador\EBWebView\Default\grande"), new byte[200_000]);
        Assert.True(_data.Close());
        await Idle();
    }

    private async Task Idle()
    {
        for (var i = 0; i < 200 && _data.Busy; i++) await Task.Delay(50);
        Assert.False(_data.Busy);
    }

    private string[] Left => [.. Directory.GetFileSystemEntries(_dir, "navegador*").Select(p => Path.GetFileName(p)!)];

    [Fact]
    public async Task Fechado_so_existe_o_arquivo_cifrado_e_reabrir_devolve_tudo()
    {
        await Use("sessao=marca-secreta");
        Assert.Equal(["navegador.dat"], Left);
        Assert.Equal(-1, File.ReadAllBytes(At("navegador.dat")).AsSpan().IndexOf("marca-secreta"u8));
        await _data.OpenAsync();
        Assert.Equal("sessao=marca-secreta", File.ReadAllText(Cookies));
        Assert.Equal(200_000, new FileInfo(At(@"navegador\EBWebView\Default\grande")).Length);
        Assert.False(File.Exists(At(@"navegador\EBWebView\Default\Cache\x")));
        _data.Close();
        await Idle();
    }

    [Fact]
    public async Task Historico_nao_e_guardado_e_os_logins_sim()
    {
        string[] visits = ["History", "History-journal", "Favicons", "Top Sites", "DIPS-wal", "Preferences", "Preferences.bak", @"Sessions\Tabs_1", @"Network\Network Persistent State"];
        string[] logins = [@"Network\Cookies-journal", @"Local Storage\leveldb\000003.log", @"IndexedDB\History\x", "Login Data", "Web Data"];
        await _data.OpenAsync();
        Put(Cookies, "sessao");
        Put(At(@"navegador\EBWebView\Local State"), "chave");
        foreach (var name in visits.Concat(logins)) Put(At(@"navegador\EBWebView\Default\" + name), name);
        _data.Close();
        await Idle();
        await _data.OpenAsync();
        Assert.Equal("sessao", File.ReadAllText(Cookies));
        Assert.Equal("chave", File.ReadAllText(At(@"navegador\EBWebView\Local State")));
        foreach (var name in visits) Assert.False(File.Exists(At(@"navegador\EBWebView\Default\" + name)), name);
        foreach (var name in logins) Assert.Equal(name, File.ReadAllText(At(@"navegador\EBWebView\Default\" + name)));
        _data.Close();
        await Idle();
    }

    [Fact]
    public async Task Historico_guardado_por_uma_versao_antiga_some_ao_abrir()
    {
        using (var stream = _store.CreateSealed(At("navegador.dat"), "browser"))
        {
            using (var w = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                foreach (var (name, text) in ((string, string)[])[("History", "visitas"), (@"Network\Cookies", "sessao")])
                {
                    w.Write(true); w.Write(@"EBWebView\Default\" + name); w.Write((long)text.Length); w.Write(Encoding.UTF8.GetBytes(text));
                }
                w.Write(false);
            }
            stream.Finish();
        }
        await _data.OpenAsync();
        Assert.Equal("sessao", File.ReadAllText(Cookies));
        Assert.False(File.Exists(At(@"navegador\EBWebView\Default\History")));
        _data.Close();
        await Idle();
    }

    [Fact]
    public async Task Espera_a_ultima_janela_e_o_navegador_soltar_os_arquivos()
    {
        await _data.OpenAsync(); await _data.OpenAsync();
        Put(Cookies, "a");
        Assert.False(_data.Close());
        using (File.Open(Cookies, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(_data.Close());
            await Task.Delay(700);
            Assert.True(File.Exists(Cookies));
            Assert.True(_data.Busy);
        }
        await Idle();
        Assert.Equal(["navegador.dat"], Left);
    }

    [Fact]
    public async Task Reabrir_durante_o_fechamento_nao_perde_nada()
    {
        await _data.OpenAsync();
        Put(Cookies, "a");
        using (File.Open(Cookies, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            _data.Close();
            await Task.Delay(300);
            await _data.OpenAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
        Assert.Equal("a", File.ReadAllText(Cookies));
        _data.Close();
        await Idle();
    }

    [Theory]
    [InlineData("navegador")]        // caiu com o navegador aberto, ou veio de uma versão que não cifrava
    [InlineData("navegador.lacrar")] // caiu enquanto cifrava
    public async Task Depois_de_uma_queda_vale_o_mais_novo_e_e_cifrado(string leftover)
    {
        await Use("velho");
        Put(At(leftover + @"\EBWebView\Default\Network\Cookies"), "novo");
        Put(At("navegador.dat.tmp"), "pela metade");
        _data.Tick();
        await Idle();
        Assert.Equal(["navegador.dat"], Left);
        await _data.OpenAsync();
        Assert.Equal("novo", File.ReadAllText(Cookies));
        _data.Close();
        await Idle();
    }

    [Fact]
    public async Task Restos_ja_cifrados_ou_incompletos_nunca_substituem_os_dados()
    {
        await Use("bom");
        Put(At(@"navegador.apagar\EBWebView\Default\Network\Cookies"), "meio apagado");
        Put(At(@"navegador.abrir\EBWebView\Default\Network\Cookies"), "meio aberto");
        _data.Tick();
        await Idle();
        Assert.Equal(["navegador.dat"], Left);
        await _data.OpenAsync();
        Assert.Equal("bom", File.ReadAllText(Cookies));
        _data.Close();
        await Idle();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Arquivo_alterado_ou_cortado_e_recusado(bool cut)
    {
        await Use("bom");
        var raw = File.ReadAllBytes(At("navegador.dat"));
        if (cut) raw = raw[..(16 + 4 + 28 + 65536)]; // só o primeiro bloco, inteiro
        else raw[^1] ^= 1;
        File.WriteAllBytes(At("navegador.dat"), raw);
        await _data.OpenAsync();
        Assert.False(Directory.Exists(_data.Folder));
        Assert.True(File.Exists(At("navegador.dat.corrompido")));
        _data.Close();
        await Idle();
    }

    [Fact]
    public async Task Apagar_logins_so_com_o_navegador_fechado()
    {
        await Use("a");
        await _data.OpenAsync();
        Assert.False(await _data.ClearAsync());
        _data.Close();
        await Idle();
        Assert.True(await _data.ClearAsync());
        Assert.Empty(Left);
    }

    [Fact]
    public async Task Modo_privado_apaga_o_que_havia_e_nao_guarda_nada()
    {
        Assert.False(_data.Private);
        await Use("antigo");
        await _data.OpenAsync();
        Assert.False(await _data.SetPrivateAsync(true)); // aberto: nada muda
        Assert.False(_data.Private);
        _data.Close();
        await Idle();
        Assert.True(await _data.SetPrivateAsync(true));
        Assert.Empty(Left);
        await Use("nao guardar");
        Assert.Empty(Left);
        Assert.True(ChatStore.Open(_dir, "1234").BrowserPrivate);

        Put(Cookies, "queda");
        Put(At("navegador.dat"), "limpeza interrompida");
        await _data.OpenAsync();
        Assert.Empty(Left);
        _data.Close();
        await Idle();
        Put(At("navegador.dat"), "limpeza interrompida");
        _data.Tick();
        await Idle();
        Assert.Empty(Left);

        Assert.True(await _data.SetPrivateAsync(false));
        await Use("volta a guardar");
        Assert.Equal(["navegador.dat"], Left);
    }

    [Fact]
    public async Task Trocar_o_pin_mantem_e_redefinir_apaga()
    {
        await Use("a");
        _store.ChangePin("1234", "567890");
        var data = new BrowserData(ChatStore.Open(_dir, "567890"));
        await data.OpenAsync();
        Assert.Equal("a", File.ReadAllText(Cookies));
        data.Close();
        data.Finish();
        Assert.Equal(["navegador.dat"], Left);
        Vault.Erase(_dir);
        Assert.Empty(Left);
    }
}
