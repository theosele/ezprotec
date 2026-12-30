using System.Security;
using Microsoft.Win32;

namespace EzProtec;

/// <summary>Abertura junto com o Windows, só para esta conta e sem precisar de administrador.</summary>
public static class Startup
{
    /// <summary>Aberto pelo Windows: o PIN é pedido em uma janela minimizada.</summary>
    internal const string Argument = "--inicio";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", ValueName = "EzProtec";

    /// <summary>Liga ou desliga. Refeito a cada abertura, para acompanhar o programa se ele mudar de pasta.</summary>
    /// <returns>Null se deu certo; senão, o motivo.</returns>
    public static string? Set(bool enabled, string program, string key = RunKey)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(key);
            var command = $"\"{program}\" {Argument}";
            if (!enabled) run.DeleteValue(ValueName, false);
            else if (run.GetValue(ValueName) as string != command) run.SetValue(ValueName, command);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { return e.Message; }
    }
}
