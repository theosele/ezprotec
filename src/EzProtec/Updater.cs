using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using EzProtec.UI;

namespace EzProtec;

/// <summary>
/// Atualização sem instalador: ao abrir um EzProtec.exe mais novo que o instalado, ele oferece se copiar
/// para o lugar do outro. Contatos, histórico e identidade ficam na pasta de dados e não são tocados.
/// Na atualização pelo GitHub, o próprio EzProtec aberto chama a versão baixada com <see cref="InstallArgument"/>.
/// </summary>
public static class Updater
{
    /// <summary>Nome do programa até a 0.4.0.</summary>
    internal const string OldName = "EzChat";

    private const string InstallArgument = "--instalar", KeyArgument = "--chave";
    /// <summary>Abre escondido, perto do relógio.</summary>
    internal const string TrayArgument = "--bandeja";

    internal static Version Current => Normalize(VersionOf(Environment.ProcessPath!) ?? new Version(0, 0));

    /// <summary>"0.4.0" e "0.4.0.0" são a mesma versão, mas o .NET as considera diferentes.</summary>
    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    /// <summary>
    /// Entrega a atualização à versão baixada, que fecha este programa, troca o arquivo e o reabre.
    /// A chave vai por um canal só entre os dois processos, para não pedir o PIN de novo.
    /// </summary>
    internal static void Launch(string downloaded, byte[] unlockKey, bool tray)
    {
        List<string> args = [InstallArgument, Environment.ProcessPath!, .. UserArguments(Environment.GetCommandLineArgs()[1..])];
        if (tray) args.Add(TrayArgument);
        Start(downloaded, args, Convert.ToHexString(unlockKey));
    }

    // Só o que o usuário digitou; as opções internas são refeitas a cada etapa.
    private static IEnumerable<string> UserArguments(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
            if (args[i] == InstallArgument) i++;
            else if (args[i] is not (KeyArgument or TrayArgument or Startup.Argument)) yield return args[i];
    }

    private static void Start(string path, IEnumerable<string> args, string? key)
    {
        var info = new ProcessStartInfo(path, args) { UseShellExecute = false, RedirectStandardInput = key is not null };
        if (key is not null) info.ArgumentList.Add(KeyArgument);
        using var process = Process.Start(info)!;
        if (key is null) return;
        try
        {
            process.StandardInput.WriteLine(key);
            process.StandardInput.Close();
        }
        catch (IOException) { /* o outro lado vai pedir o PIN */ }
    }

    /// <summary>A chave enviada por <see cref="Start"/>, ou null.</summary>
    internal static byte[]? ReceiveKey(string[] args)
    {
        if (!args.Contains(KeyArgument)) return null;
        using var input = new StreamReader(Console.OpenStandardInput());
        var line = input.ReadLine();
        return line is { Length: 64 } && line.All(char.IsAsciiHexDigit) ? Convert.FromHexString(line) : null;
    }

    private static bool Install(string dataDir, string target, string[] args)
    {
        var key = ReceiveKey(args) is { } bytes ? Convert.ToHexString(bytes) : null;
        var tray = args.Contains(TrayArgument);
        var me = Environment.ProcessPath!;
        if (SamePath(me, target) || !File.Exists(target) || !IsNewer(VersionOf(me), VersionOf(target))) return true;
        string? error = null;
        try
        {
            Replace(me, target, () => CloseAll(target));
            if (Directory.Exists(dataDir)) File.WriteAllText(Path.Combine(dataDir, "programa.txt"), target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { error = e.Message; }
        if (!Running().Any(p => SamePath(p.Path, target)))
            Start(target, [.. UserArguments(args), .. tray ? (string[])[TrayArgument] : []], key);
        if (error is not null && !tray)
            Dialogs.Notice(null, "Não foi possível atualizar. A versão instalada foi mantida.\n\nDetalhe: " + error);
        return true;
    }

    /// <returns>True se a versão instalada foi trocada e reaberta; este processo deve terminar.</returns>
    internal static bool Run(string dataDir, string[] args)
    {
        var install = Array.IndexOf(args, InstallArgument);
        if (install >= 0) return install + 1 >= args.Length || Install(dataDir, args[install + 1], args);

        var me = Environment.ProcessPath!;
        var pathFile = Path.Combine(dataDir, "programa.txt");
        var saved = File.Exists(pathFile) ? File.ReadAllText(pathFile) : null;
        if (saved is null || !File.Exists(saved)) saved = null;
        if (saved is not null && SamePath(saved, me)) return false; // este já é o programa instalado

        var target = Running().Select(p => (string?)p.Path).Prepend(saved)
            .FirstOrDefault(path => path is not null && !SamePath(path, me) && IsNewer(VersionOf(me), VersionOf(path)));
        if (target is null)
        {
            if (saved is null && Directory.Exists(dataDir)) File.WriteAllText(pathFile, me);
            return false;
        }

        var renamed = IsOldName(target);
        if (!Dialogs.Confirm(null, (renamed ? $"O EzChat agora se chama EzProtec. Atualizar da versão {VersionOf(target)?.ToString(3)} para a {VersionOf(me)?.ToString(3)}?\n\n"
            : $"Atualizar o EzProtec deste computador da versão {VersionOf(target)?.ToString(3)} para a {VersionOf(me)?.ToString(3)}?\n\n") +
            $"{target}\n\nEle será fechado e aberto de novo. Contatos e conversas são mantidos.", "Atualizar")) return renamed;
        try
        {
            target = ReplaceAndRename(me, target, () => CloseAll(target));
            if (Directory.Exists(dataDir)) File.WriteAllText(pathFile, target);
            Process.Start(new ProcessStartInfo(target, args) { UseShellExecute = false });
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Dialogs.Notice(null, "Não foi possível atualizar. A versão instalada foi mantida.\n\n" +
                "Se ela estiver em uma pasta protegida, como Arquivos de Programas, abra este arquivo como administrador.\n\nDetalhe: " + e.Message);
            return true;
        }
    }

    /// <summary>O programa instalado, mesmo que este seja uma cópia aberta de outro lugar, como um pendrive.</summary>
    public static string InstalledPath(string dataDir)
    {
        try
        {
            var saved = File.ReadAllText(Path.Combine(dataDir, "programa.txt"));
            if (File.Exists(saved)) return saved;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* ainda não anotado */ }
        return Environment.ProcessPath!;
    }

    private static bool IsOldName(string path) => Path.GetFileName(path).StartsWith(OldName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Troca o programa e, se ele ainda tiver o nome antigo, passa a se chamar EzProtec.exe na mesma pasta.</summary>
    /// <returns>O caminho final.</returns>
    public static string ReplaceAndRename(string source, string target, Action closeRunning)
    {
        if (!IsOldName(target)) { Replace(source, target, closeRunning); return target; }
        var renamed = Path.Combine(Path.GetDirectoryName(target)!, "EzProtec.exe");
        if (SamePath(source, renamed)) // o novo já foi colocado ao lado do antigo
        {
            closeRunning();
            TryDelete(target);
            return renamed;
        }
        Replace(source, target, closeRunning);
        try { File.Move(target, renamed, true); return renamed; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return target; } // atualizado, só com o nome antigo
    }

    /// <summary>
    /// Copia primeiro e só então fecha e troca, para que um erro de cópia não deixe o PC sem o programa.
    /// </summary>
    public static void Replace(string source, string target, Action closeRunning)
    {
        string fresh = target + ".novo", old = target + ".antigo";
        try
        {
            File.Copy(source, fresh, true);
            closeRunning();
            File.Move(target, old, true);
            try { File.Move(fresh, target); }
            catch { File.Move(old, target); throw; }
        }
        finally { TryDelete(fresh); }
        TryDelete(old);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sobra inofensiva */ }
    }

    public static bool IsNewer(Version? mine, Version? other) => mine is not null && other is not null && mine > other;

    /// <summary>Versão de um EzProtec.exe (ou EzChat.exe), ou null se o arquivo for outro programa.</summary>
    private static Version? VersionOf(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return info.ProductName is "EzProtec" or OldName && Version.TryParse(info.FileVersion, out var version) ? version : null;
        }
        catch (IOException) { return null; }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static List<(int Id, string Path)> Running()
    {
        var found = new List<(int, string)>();
        var session = Process.GetCurrentProcess().SessionId;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (!process.ProcessName.StartsWith("EzProtec", StringComparison.OrdinalIgnoreCase)
                    && !process.ProcessName.StartsWith(OldName, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    if (process.SessionId == session && process.MainModule?.FileName is { } path) found.Add((process.Id, path));
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { /* encerrou ou sem acesso */ }
            }
        }
        return found;
    }

    private static void CloseAll(string path)
    {
        foreach (var (id, running) in Running())
        {
            if (!SamePath(running, path)) continue;
            try
            {
                using var process = Process.GetProcessById(id);
                // Um WM_CLOSE vindo de fora encerra de verdade, em vez de esconder perto do relógio.
                EnumWindows((window, _) =>
                {
                    GetWindowThreadProcessId(window, out var owner);
                    if (owner == id) PostMessage(window, 0x0010, 0, 0);
                    return true;
                }, 0);
                if (process.WaitForExit(20_000)) continue; // pode estar cifrando os dados do navegador
                process.Kill();
                process.WaitForExit(5000);
            }
            catch (ArgumentException) { /* já encerrou */ }
        }
    }

    private delegate bool EnumProc(nint window, nint param);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, nint param);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint w, nint l);
}
