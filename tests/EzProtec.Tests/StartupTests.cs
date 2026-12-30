using System.IO;
using Microsoft.Win32;
using Xunit;

namespace EzProtec.Tests;

public sealed class StartupTests : IDisposable
{
    // Chave própria: o teste não mexe no que abre com o Windows de verdade.
    private readonly string _key = @"Software\EzProtec-testes-" + Guid.NewGuid().ToString("N");
    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_key, false);

    private object? Value()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_key);
        return key?.GetValue("EzProtec");
    }

    [Fact]
    public void Liga_acompanha_a_pasta_e_desliga()
    {
        Assert.Null(Startup.Set(true, @"C:\Meus Programas\EzProtec.exe", _key));
        Assert.Equal("\"C:\\Meus Programas\\EzProtec.exe\" --inicio", Value());
        Assert.Null(Startup.Set(true, @"D:\EzProtec.exe", _key));
        Assert.Equal("\"D:\\EzProtec.exe\" --inicio", Value());
        Assert.Null(Startup.Set(false, @"D:\EzProtec.exe", _key));
        Assert.Null(Value());
        Assert.Null(Startup.Set(false, @"D:\EzProtec.exe", _key)); // já desligado
    }

    [Fact]
    public void Usa_o_programa_instalado_e_nao_a_copia_aberta()
    {
        var dir = Directory.CreateTempSubdirectory("ezprotec-tests-").FullName;
        try
        {
            var program = Path.Combine(dir, "EzProtec.exe");
            Assert.Equal(Environment.ProcessPath, Updater.InstalledPath(dir));
            File.WriteAllText(Path.Combine(dir, "programa.txt"), program);
            Assert.Equal(Environment.ProcessPath, Updater.InstalledPath(dir)); // anotado, mas não existe mais
            File.WriteAllText(program, "");
            Assert.Equal(program, Updater.InstalledPath(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
