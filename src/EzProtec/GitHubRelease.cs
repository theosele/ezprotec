using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace EzProtec;

/// <summary>
/// Procura e baixa a versão mais nova publicada no GitHub. A confiança está no HTTPS e em quem controla o
/// repositório; o SHA-256 informado pelo GitHub garante que o download chegou inteiro.
/// </summary>
public sealed record GitHubRelease(Version Version, string Url, string Sha256, long Size)
{
    public const string DefaultSource = "theosele/ezprotec";
    private const long MaxSize = 200L * 1024 * 1024;

    /// <summary>Aceita "dono/repositório" ou o link do GitHub; vazio é o repositório padrão. Null se não for válido.</summary>
    public static string? ParseSource(string text)
    {
        const string site = "https://github.com/";
        text = text.Trim();
        if (text == "") return DefaultSource;
        if (text.StartsWith(site, StringComparison.OrdinalIgnoreCase)) text = text[site.Length..];
        text = text.TrimEnd('/');
        if (text.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) text = text[..^4];
        return text.Split('/') is [{ Length: > 0 and <= 39 } owner, { Length: > 0 and <= 100 } name] && name is not ("." or "..")
            && owner.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') ? text : null;
    }

    /// <summary>Lê a resposta da API. Null se não houver um EzProtec.exe que dê para conferir.</summary>
    public static GitHubRelease? Parse(string json, string source = DefaultSource)
    {
        var downloads = $"https://github.com/{source}/releases/download/";
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version)) return null;
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != "EzProtec.exe") continue;
                var url = asset.GetProperty("browser_download_url").GetString() ?? "";
                var digest = asset.GetProperty("digest").GetString() ?? "";
                var size = asset.GetProperty("size").GetInt64();
                if (!url.StartsWith(downloads, StringComparison.OrdinalIgnoreCase) || !digest.StartsWith("sha256:", StringComparison.Ordinal)
                    || digest.Length != 71 || size is <= 0 or > MaxSize) return null;
                return new GitHubRelease(Updater.Normalize(version), url, digest[7..].ToLowerInvariant(), size);
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { /* resposta inesperada */ }
        return null;
    }

    /// <summary>Baixa a versão nova, se houver. Null quando a atual já é a última.</summary>
    /// <exception cref="HttpRequestException">Sem internet ou GitHub fora do ar.</exception>
    public static async Task<(string Path, Version Version)?> DownloadNewerAsync(string source, string dataDir, Version current, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("EzProtec"); // o GitHub exige algum nome
        var release = Parse(await http.GetStringAsync($"https://api.github.com/repos/{source}/releases/latest", ct), source);
        var folder = Path.Combine(dataDir, "atualizacao");
        if (release is null || !Updater.IsNewer(release.Version, current))
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sobra inofensiva */ }
            return null;
        }

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "EzProtec.exe");
        if (File.Exists(path) && await HashAsync(path, ct) == release.Sha256) return (path, release.Version);

        var partial = path + ".parte";
        try
        {
            using (var response = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                await using var body = await response.Content.ReadAsStreamAsync(ct);
                await using var file = File.Create(partial);
                var buffer = new byte[81920];
                long total = 0;
                for (int n; (n = await body.ReadAsync(buffer, ct)) > 0;)
                {
                    if ((total += n) > release.Size) throw new InvalidDataException("O download veio maior que o esperado.");
                    await file.WriteAsync(buffer.AsMemory(0, n), ct);
                }
            }
            if (await HashAsync(partial, ct) != release.Sha256) throw new InvalidDataException("O download não confere com o SHA-256 publicado.");
            if (FileVersionInfo.GetVersionInfo(partial) is not { ProductName: "EzProtec" } info || info.FileVersion is null
                || Updater.Normalize(Version.Parse(info.FileVersion)) != release.Version)
                throw new InvalidDataException("O arquivo publicado não é a versão anunciada.");
            File.Move(partial, path, true);
            return (path, release.Version);
        }
        finally { File.Delete(partial); }
    }

    private static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
    }
}
