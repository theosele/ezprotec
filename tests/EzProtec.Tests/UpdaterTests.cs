using System.IO;
using Xunit;

namespace EzProtec.Tests;

public sealed class UpdaterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ezprotec-tests-").FullName;
    private string At(string name) => Path.Combine(_dir, name);
    public void Dispose() => Directory.Delete(_dir, true);

    public UpdaterTests()
    {
        File.WriteAllText(At("novo.exe"), "novo");
        File.WriteAllText(At("EzProtec.exe"), "antigo");
    }

    [Fact]
    public void Troca_o_arquivo_e_nao_deixa_sobras()
    {
        Updater.Replace(At("novo.exe"), At("EzProtec.exe"), () => Assert.Equal("antigo", File.ReadAllText(At("EzProtec.exe"))));
        Assert.Equal("novo", File.ReadAllText(At("EzProtec.exe")));
        Assert.Equal(2, Directory.GetFiles(_dir).Length);
    }

    [Fact]
    public void Instalacao_do_EzChat_passa_a_se_chamar_EzProtec()
    {
        File.WriteAllText(At("EzChat.exe"), "ezchat");
        File.Delete(At("EzProtec.exe"));
        Assert.Equal(At("EzProtec.exe"), Updater.ReplaceAndRename(At("novo.exe"), At("EzChat.exe"), () => { }));
        Assert.Equal("novo", File.ReadAllText(At("EzProtec.exe")));
        Assert.False(File.Exists(At("EzChat.exe")));
        // O novo já está na mesma pasta do antigo: só tira o antigo.
        File.WriteAllText(At("EzChat.exe"), "ezchat");
        Assert.Equal(At("EzProtec.exe"), Updater.ReplaceAndRename(At("EzProtec.exe"), At("EzChat.exe"), () => { }));
        Assert.Equal("novo", File.ReadAllText(At("EzProtec.exe")));
        Assert.False(File.Exists(At("EzChat.exe")));
    }

    [Fact]
    public void Se_a_copia_falhar_o_programa_antigo_nem_e_fechado()
    {
        Assert.ThrowsAny<IOException>(() =>
            Updater.Replace(At("nao-existe.exe"), At("EzProtec.exe"), () => Assert.Fail("não deveria fechar")));
        Assert.Equal("antigo", File.ReadAllText(At("EzProtec.exe")));
    }

    [Theory]
    [InlineData("0.2.0.0", "0.1.0.0", true)]
    [InlineData("0.10.0.0", "0.9.0.0", true)]
    [InlineData("0.2.0.0", "0.2.0.0", false)]
    [InlineData("0.1.0.0", "0.2.0.0", false)]
    [InlineData("0.2.0.0", null, false)]
    public void So_atualiza_para_versao_mais_nova(string mine, string? other, bool expected) =>
        Assert.Equal(expected, Updater.IsNewer(new Version(mine), other is null ? null : new Version(other)));

    private static string Json(string url = "https://github.com/theosele/ezprotec/releases/download/v0.5.0/EzProtec.exe", string digest = "sha256:") =>
        $$"""{"tag_name":"v0.5.0","assets":[{"name":"outro.txt"},{"name":"EzProtec.exe","size":10,"digest":"{{digest}}{{new string('A', 64)}}","browser_download_url":"{{url}}"}]}""";

    [Fact]
    public void Le_a_release_do_github()
    {
        var release = GitHubRelease.Parse(Json())!;
        Assert.Equal(new Version(0, 5, 0, 0), release.Version);
        Assert.Equal(new string('a', 64), release.Sha256);
    }

    [Fact]
    public void Recusa_release_de_outro_lugar_ou_sem_sha256()
    {
        Assert.Null(GitHubRelease.Parse(Json(url: "https://github.com/outro/ezprotec/releases/download/v0.5.0/EzProtec.exe")));
        Assert.Null(GitHubRelease.Parse(Json(digest: "md5:")));
        Assert.Null(GitHubRelease.Parse("""{"message":"Not Found"}"""));
        Assert.Null(GitHubRelease.Parse("isto não é json"));
    }

    [Fact]
    public void So_aceita_downloads_da_origem_escolhida()
    {
        var other = Json(url: "https://github.com/Outro/App/releases/download/v0.5.0/EzProtec.exe");
        Assert.NotNull(GitHubRelease.Parse(other, "outro/app"));
        Assert.Null(GitHubRelease.Parse(Json(), "outro/app"));
    }

    [Theory]
    [InlineData("", "theosele/ezprotec")]
    [InlineData(" outro/app ", "outro/app")]
    [InlineData("https://github.com/outro/app.git", "outro/app")]
    [InlineData("https://github.com/outro/app/", "outro/app")]
    [InlineData("outro", null)]
    [InlineData("outro/..", null)]
    [InlineData("outro/app/mais", null)]
    [InlineData("outro/app?x=1", null)]
    [InlineData("https://exemplo.com/outro/app", null)]
    public void Le_a_origem_das_atualizacoes(string text, string? expected) =>
        Assert.Equal(expected, GitHubRelease.ParseSource(text));

    [Fact]
    public void Origem_escolhida_continua_depois_de_reabrir()
    {
        var store = Core.ChatStore.Open(At("dados"), "1234");
        Assert.Equal(GitHubRelease.DefaultSource, store.UpdateSource);
        store.UpdateSource = "outro/app";
        Assert.Equal("outro/app", Core.ChatStore.Open(At("dados"), "1234").UpdateSource);
    }
}
