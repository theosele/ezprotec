using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace EzProtec.Core;

/// <summary>
/// Cookies e demais dados do navegador. O Edge só trabalha com uma pasta comum, então ela existe apenas enquanto há
/// janela aberta; ao fechar a última, tudo vira um arquivo cifrado com a chave que depende do PIN.
/// No modo privado o Edge não grava logins, e ao fechar a última janela tudo é apagado.
/// Pastas usadas no caminho, para uma queda de energia nunca perder nem misturar dados:
///   navegador         em uso; se existir, vale mais que o arquivo cifrado
///   navegador.lacrar  sendo cifrada; o Edge já a soltou
///   navegador.apagar  já está no arquivo cifrado, ou é do modo privado; falta só apagar
///   navegador.abrir   sendo decifrada, ainda incompleta
/// </summary>
public sealed class BrowserData
{
    private static readonly string[] Caches =
        ["Cache", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache", "GrShaderCache", "ShaderCache"];

    /// <summary>
    /// Onde o Edge anota os sites visitados. Nada disso é preciso para continuar conectado, e ele refaz os arquivos vazios.
    /// Preferences entra porque lista os sites com o tempo de uso de cada um; as opções do navegador são dadas a cada abertura.
    /// </summary>
    private static readonly string[] Visits =
    [
        "History", "Archived History", "Visited Links", "Top Sites", "Favicons", "Shortcuts", "Media History", "Network Action Predictor", "DIPS", "Sessions",
        "Preferences", "Secure Preferences", "Site Characteristics Database", "Network Persistent State", "Reporting and NEL",
    ];

    /// <param name="path">A partir da pasta dos dados.</param>
    private static bool IsHistory(string path) =>
        path.Split('\\', '/') is [_, "Default", .. var rest] && (rest is ["Network", var inside] ? inside : rest[0]) is var name
        && Visits.Any(v => name == v || name.StartsWith(v + "-") || name == v + ".bak");

    private readonly ChatStore _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeSpan _patience;
    private int _windows;
    private Task _sealing = Task.CompletedTask;
    private long _nextTry;

    public string Folder { get; }
    private string Sealing => Folder + ".lacrar";
    private string Trash => Folder + ".apagar";
    private string Opening => Folder + ".abrir";
    private string Sealed => Folder + ".dat";

    /// <param name="patience">Quanto esperar o Edge soltar a pasta depois de fechado.</param>
    public BrowserData(ChatStore store, TimeSpan? patience = null)
    {
        _store = store;
        _patience = patience ?? TimeSpan.FromSeconds(12);
        Folder = Path.Combine(store.Folder, "navegador");
    }

    public bool Private => _store.BrowserPrivate;

    /// <summary>Há janela aberta ou dados ainda sendo cifrados.</summary>
    public bool Busy => Volatile.Read(ref _windows) > 0 || !_sealing.IsCompleted;

    /// <summary>Chamar uma vez por janela, antes de criá-la; cada chamada pede um <see cref="Close"/>.</summary>
    public async Task OpenAsync()
    {
        Interlocked.Increment(ref _windows); // também faz um fechamento em andamento desistir de esperar o Edge
        await _gate.WaitAsync().ConfigureAwait(false);
        try { await Task.Run(Prepare).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    /// <returns>True se era a última janela.</returns>
    public bool Close()
    {
        if (Interlocked.Decrement(ref _windows) > 0) return false;
        StartSealing();
        return true;
    }

    /// <summary>Chamado de tempos em tempos: cifra o que sobrou de uma queda, ou de uma versão que não cifrava.</summary>
    public void Tick()
    {
        if (Busy || Environment.TickCount64 < _nextTry) return;
        if (Directory.Exists(Folder) || Directory.Exists(Sealing) || Directory.Exists(Trash) || Directory.Exists(Opening)
            || Private && File.Exists(Sealed)) StartSealing();
    }

    /// <summary>Ao encerrar o programa: espera os dados ficarem cifrados. O que não der tempo é feito na próxima abertura.</summary>
    public void Finish()
    {
        Tick();
        _sealing.Wait(_patience + TimeSpan.FromSeconds(8));
    }

    /// <summary>Apaga logins e demais dados. Só com o navegador fechado.</summary>
    /// <returns>False se há janela aberta.</returns>
    public Task<bool> ClearAsync() => ClearAsync(null);

    /// <summary>Liga ou desliga o modo privado e apaga o que houver. Só com o navegador fechado.</summary>
    /// <returns>False se há janela aberta; nada muda.</returns>
    public Task<bool> SetPrivateAsync(bool value) => ClearAsync(value);

    private async Task<bool> ClearAsync(bool? setPrivate)
    {
        if (Volatile.Read(ref _windows) > 0) return false;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _windows) > 0) return false;
            if (setPrivate is { } value) _store.BrowserPrivate = value; // antes: se a limpeza falhar, Tick a termina
            await Task.Run(() => Erase(_store.Folder)).ConfigureAwait(false);
            return true;
        }
        finally { _gate.Release(); }
    }

    internal static void Erase(string dataDir)
    {
        var folder = Path.Combine(dataDir, "navegador");
        foreach (var path in (string[])[folder, folder + ".lacrar", folder + ".apagar", folder + ".abrir"]) DeleteFolder(path);
        foreach (var path in (string[])[folder + ".dat", folder + ".dat.tmp", folder + ".dat.corrompido"]) File.Delete(path);
    }

    private static void DeleteFolder(string path) { if (Directory.Exists(path)) Directory.Delete(path, true); }

    private void StartSealing() => _sealing = Task.Run(async () =>
    {
        await _gate.WaitAsync();
        try { await SealAsync(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _nextTry = Environment.TickCount64 + 60_000; // disco cheio ou pasta presa: Tick tenta de novo
        }
        finally { _gate.Release(); }
    });

    private async Task SealAsync()
    {
        DeleteFolder(Trash);
        DeleteFolder(Opening);
        if (Directory.Exists(Folder))
        {
            DeleteFolder(Sealing); // resto antigo: a pasta em uso é a mais nova
            var limit = Environment.TickCount64 + (long)_patience.TotalMilliseconds;
            while (true)
            {
                if (Volatile.Read(ref _windows) > 0) return; // reabriu: a pasta segue em uso
                // Só dá para renomear depois que o processo do Edge fecha todos os arquivos.
                try { Directory.Move(Folder, Private ? Trash : Sealing); break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && Environment.TickCount64 < limit) { await Task.Delay(200); }
            }
        }
        if (Private) { Erase(_store.Folder); return; }
        if (!Directory.Exists(Sealing)) return;
        using (var stream = _store.CreateSealed(Sealed + ".tmp", "browser"))
        {
            Pack(Sealing, stream);
            stream.Finish();
        }
        File.Move(Sealed + ".tmp", Sealed, true);
        Directory.Move(Sealing, Trash);
        DeleteFolder(Trash);
    }

    private void Prepare()
    {
        if (Private)
        {
            // Nada de antes é reaproveitado. Se o Edge ainda usa a pasta, é a mesma sessão privada, reaberta em seguida.
            try
            {
                DeleteFolder(Trash);
                if (Directory.Exists(Folder)) Directory.Move(Folder, Trash);
                Erase(_store.Folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* apagado ao fechar */ }
            return;
        }
        if (Directory.Exists(Folder)) return;
        if (Directory.Exists(Sealing)) { Directory.Move(Sealing, Folder); return; }
        if (!File.Exists(Sealed)) return;
        DeleteFolder(Opening);
        try
        {
            using var stream = _store.OpenSealed(Sealed, "browser");
            Unpack(stream, Opening);
        }
        catch (Exception e) when (e is CryptographicException or EndOfStreamException or InvalidDataException)
        {
            // Arquivo danificado: guarda-o e começa sem logins, em vez de nunca mais abrir o navegador.
            DeleteFolder(Opening);
            File.Move(Sealed, Sealed + ".corrompido", true);
            return;
        }
        Directory.Move(Opening, Folder);
    }

    // Só o necessário para continuar conectado, sem o histórico; caches e componentes o Edge refaz.
    private static void Pack(string folder, Stream output)
    {
        using var writer = new BinaryWriter(output, Encoding.UTF8, true);
        var root = Path.Combine(folder, "EBWebView");
        var files = new List<string>();
        if (File.Exists(Path.Combine(root, "Local State"))) files.Add(Path.Combine(root, "Local State")); // tem a chave dos cookies
        var profile = new DirectoryInfo(Path.Combine(root, "Default"));
        if (profile.Exists)
        {
            files.AddRange(profile.GetFiles().Select(f => f.FullName));
            foreach (var part in profile.GetDirectories().Where(d => !Caches.Contains(d.Name)))
                files.AddRange(part.GetFiles("*", SearchOption.AllDirectories).Select(f => f.FullName));
        }
        foreach (var path in files)
        {
            var name = Path.GetRelativePath(folder, path);
            if (IsHistory(name)) continue;
            using var file = File.OpenRead(path);
            writer.Write(true);
            writer.Write(name);
            writer.Write(file.Length);
            writer.Flush();
            file.CopyTo(output);
        }
        writer.Write(false);
    }

    private static void Unpack(Stream input, string folder)
    {
        using var reader = new BinaryReader(input, Encoding.UTF8, true);
        var root = Directory.CreateDirectory(folder).FullName + Path.DirectorySeparatorChar;
        var buffer = new byte[64 * 1024];
        while (reader.ReadBoolean())
        {
            var name = reader.ReadString();
            var path = Path.GetFullPath(Path.Combine(root, name));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Caminho inválido.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Até a 0.9.3, o histórico era guardado junto: não volta para o disco.
            using var file = IsHistory(name) ? Stream.Null : File.Create(path);
            for (var left = reader.ReadInt64(); left > 0;)
            {
                var n = input.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                if (n == 0) throw new EndOfStreamException();
                file.Write(buffer, 0, n);
                left -= n;
            }
        }
        if (input.ReadByte() != -1) throw new InvalidDataException("Sobra de dados.");
    }
}
