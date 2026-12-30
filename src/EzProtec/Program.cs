using System.Security.Cryptography;
using System.Text.Json;
using EzProtec.Core;
using EzProtec.Security;
using EzProtec.UI;

namespace EzProtec;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is [ClockSwitch.HelperArgument, var pipe])
        {
            ClockSwitch.RunHelper(pipe);
            return;
        }

        ApplicationConfiguration.Initialize();
        // O aviso de erro padrão do WinForms é uma janela sem proteção contra captura; este é o nosso.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Dialogs.Error(e.Exception);

        // "--perfil nome" abre um segundo usuário no mesmo computador, útil para testar.
        var at = Array.IndexOf(args, "--perfil");
        var profile = at >= 0 && at + 1 < args.Length
            ? new string([.. args[at + 1].Where(char.IsAsciiLetterOrDigit).Take(32)]) : "";
        var suffix = profile == "" ? "" : "-" + profile;
        var folder = "EzProtec" + suffix;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string dataDir = Path.Combine(local, folder), oldDir = Path.Combine(local, Updater.OldName + suffix);
        // Quem vem do EzChat ainda tem os dados na pasta antiga; ela só muda de nome com o programa antigo fechado.
        var fromOldName = !Directory.Exists(dataDir) && Directory.Exists(oldDir);

        try { if (Updater.Run(fromOldName ? oldDir : dataDir, args)) return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sem atualização; abre normalmente */ }

        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{folder}-mostrar", out var first);
        if (!first)
        {
            showSignal.Set(); // já está aberto: só traz a janela para a frente
            return;
        }
        if (fromOldName)
        {
            if (EventWaitHandle.TryOpenExisting($@"Local\{Updater.OldName}{suffix}-mostrar", out var running))
            {
                running.Dispose();
                Dialogs.Notice(null, "O EzChat ainda está aberto. Feche-o em Sistema > Sair e abra o EzProtec de novo; suas conversas serão trazidas para cá.");
                return;
            }
            // Sem conseguir mover, não abre: começar com uma pasta vazia pareceria que tudo foi perdido.
            if (MoveData(oldDir, dataDir) is { } error)
            {
                Dialogs.Notice(null, "Não foi possível trazer os dados do EzChat. Nada foi perdido; reinicie o computador e tente de novo.\n\nDetalhe: " + error);
                return;
            }
        }

        ScreenGuard.ProtectNewWindows();
        ChatStore store;
        try
        {
            if (Unlock(dataDir, Updater.ReceiveKey(args), args.Contains(Startup.Argument) ? showSignal : null) is not { } opened) return;
            store = opened;
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException or JsonException)
        {
            Dialogs.Notice(null, "Não foi possível abrir seus dados do EzProtec.\n\n" +
                "Eles só abrem na conta do Windows em que foram criados.\n\nDetalhe: " + e.Message);
            return;
        }

        if (store.MyName == "")
        {
            var name = Dialogs.Prompt(null, "Bem-vindo ao EzProtec", "Seu nome, como os colegas vão ver:", Environment.UserName);
            if (name is null) return;
            store.MyName = name;
            if (store.MyName == "") store.MyName = Environment.MachineName;
        }

        // Perfis de teste e a versão de desenvolvimento não abrem com o Windows.
        var startupAvailable = profile == "";
#if DEBUG
        startupAvailable = false;
#endif
        if (startupAvailable) Startup.Set(store.OpenAtStartup, Updater.InstalledPath(dataDir)); // se falhar, tenta na próxima vez

        using var node = new ChatNode(store);
        var browser = new BrowserData(store);
        using var main = new MainForm(store, node, browser, args.Contains(Updater.TrayArgument), startupAvailable);
        var registration = ThreadPool.RegisterWaitForSingleObject(showSignal,
            (_, _) => main.Post(main.ShowFromTray), null, Timeout.Infinite, false);
        Application.Run(main);
        registration.Unregister(null);
        browser.Finish();
    }

    /// <returns>Null se deu certo; senão, o motivo.</returns>
    private static string? MoveData(string from, string to)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { Directory.Move(from, to); return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == 10) return e.Message;
                Thread.Sleep(500); // o navegador do programa antigo pode levar um instante para fechar
            }
        }
    }

    /// <param name="minimizedUntil">Se não for null, o PIN começa minimizado e aparece com este sinal.</param>
    /// <returns>Null se o usuário desistiu.</returns>
    private static ChatStore? Unlock(string dataDir, byte[]? key, WaitHandle? minimizedUntil)
    {
        if (key is not null)
        {
            try { return ChatStore.OpenWithKey(dataDir, key); }
            catch (WrongPinException) { /* pede o PIN */ }
        }
        while (true)
        {
            var state = Vault.StateOf(dataDir);
            if (state != VaultState.Locked)
            {
                if (minimizedUntil is not null) return null; // sem PIN criado, não interrompe quem acabou de ligar o PC
                var pin = Dialogs.NewPin((state == VaultState.New ? "Escolha de 4 a 8 números." : "Escolha de 4 a 8 números. Suas conversas continuam aqui.")
                    + "\nRedefinir o PIN exclui o histórico de conversas e configurações.");
                return pin is null ? null : ChatStore.Open(dataDir, pin);
            }
            ChatStore? store = null;
            var result = Dialogs.AskPin(pin =>
            {
                try { store = ChatStore.Open(dataDir, pin); return true; }
                catch (WrongPinException) { return false; }
            }, minimizedUntil);
            minimizedUntil = null;
            if (result == DialogResult.OK) return store;
            if (result != DialogResult.Retry) return null;
            if (!Dialogs.Confirm(null, "Sem o PIN não dá para recuperar os dados. Redefinir apaga deste computador o histórico, os contatos, " +
                "os grupos, os arquivos recebidos, os logins do navegador e as configurações.\n\n" +
                "Não é possível desfazer, e os colegas verão você como um contato novo.", "Apagar tudo e criar outro PIN")) continue;
            try { Vault.Erase(dataDir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Dialogs.Notice(null, "Não foi possível apagar tudo. Tente de novo em instantes.\n\nDetalhe: " + e.Message);
            }
        }
    }
}
