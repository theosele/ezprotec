using System.Drawing;
using System.Windows.Forms;
using EzProtec.Core;
using EzProtec.UI;
using Xunit;

namespace EzProtec.Tests;

public sealed class MessageViewTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ezprotec-tests-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>As janelas do Windows precisam de uma thread STA.</summary>
    private static void OnUiThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    [Fact]
    public void Desenhar_no_meio_do_carregamento_nao_quebra() => OnUiThread(() =>
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, true); // falha o teste em vez de abrir uma janela
        using var view = new MessageView(new Avatars(ChatStore.Open(_dir, "1234")), true) { Size = new Size(600, 400) };
        using var screen = new Bitmap(600, 400);
        view.CreateControl();
        view.SuspendArrange();
        var file = new Attachment("foto.webp", 10, new string('a', 64));
        view.AddMessage(new ChatMessage("1", false, "", 0) { From = new string('b', 64), File = file }, "Bob", new Bitmap(200, 100));
        view.DrawToBitmap(screen, new Rectangle(0, 0, 600, 400)); // o Windows pode pedir isto enquanto a próxima imagem é aberta
        view.ResumeArrange();
        view.DrawToBitmap(screen, new Rectangle(0, 0, 600, 400));
    });
}
