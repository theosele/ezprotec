using System.ComponentModel;
using System.Net.Http;
using EzProtec.Core;

namespace EzProtec.UI;

/// <summary>Grupos e atualização pelo GitHub.</summary>
internal sealed partial class MainForm
{
    private Group? SelectedGroup => SelectedId is { } id ? _store.FindGroup(id) : null;

    private bool IsMine(Group group) => _store.IsActive(group) && group.Owner == _store.Identity.Id;

    private void NewGroup()
    {
        if (Dialogs.EditGroup(this, _store, _node, null) is not { } edit) return;
        try { OpenChat(_node.CreateGroup(edit.Name, edit.People).Id); }
        catch (InvalidOperationException e) { Dialogs.Notice(this, e.Message); }
    }

    /// <summary>Edição, para o dono; para os outros, a lista de quem participa.</summary>
    private void ShowGroup(IWin32Window owner, string id)
    {
        if (_store.FindGroup(id) is not { } group || !_store.IsActive(group)) return;
        if (IsMine(group))
        {
            if (Dialogs.EditGroup(owner, _store, _node, group) is { } edit) _node.UpdateGroup(id, edit.Name, edit.People);
            return;
        }
        Dialogs.Notice(owner, $"Participantes de {group.Name}:\n\n" + string.Join("\n", group.Members.Select(m =>
            _store.NameOf(m.Id, group) + (m.Id == group.Owner ? " (criou o grupo)" : m.Id == _store.Identity.Id ? " (você)" : ""))));
    }

    private void LeaveGroup(Group group, string question, string yes)
    {
        if (!Dialogs.Confirm(this, $"{group.Name}\n\n{question} Não é possível desfazer.", yes)) return;
        if (_chats.TryGetValue(group.Id, out var chat)) chat.Close();
        _node.LeaveGroup(group.Id);
        RefreshList();
    }

    private void ClearBrowser()
    {
        if (Dialogs.Confirm(this, "Apagar os logins, cookies e o histórico do navegador protegido? Você terá de entrar nos sites de novo.", "Apagar"))
            ChangeBrowserData(_browser.ClearAsync, "Os dados do navegador foram apagados.");
    }

    private void TogglePrivate()
    {
        if (_browser.Private)
            ChangeBrowserData(() => _browser.SetPrivateAsync(false), "Modo privado desligado. Os próximos logins ficam salvos, cifrados com o seu PIN enquanto o navegador está fechado.");
        else if (Dialogs.Confirm(this, "Usar o navegador em modo privado?\n\nOs logins, cookies e o histórico salvos até agora serão apagados, sem volta. " +
            "Daqui em diante nada fica salvo: será preciso entrar nos sites a cada vez que abrir o navegador.", "Apagar e usar"))
            ChangeBrowserData(() => _browser.SetPrivateAsync(true), "Modo privado ligado. Os dados salvos do navegador foram apagados.");
    }

    private async void ChangeBrowserData(Func<Task<bool>> change, string done)
    {
        string message;
        try { message = await change() ? done : "Feche as janelas do navegador protegido e tente de novo."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            message = "Não foi possível apagar tudo agora. Espere alguns segundos e tente de novo.\n\nDetalhe: " + e.Message;
        }
        if (IsDisposed) return;
        _privateItem.Checked = _browser.Private;
        Dialogs.Notice(this, message);
    }

    // ---------- Atualização ----------

    private const long CheckInterval = 6 * 60 * 60 * 1000;
    private (string Path, Version Version)? _update;
    private long _nextCheck = Environment.TickCount64 + 20_000;
    private bool _checking, _installing;

    /// <summary>Procura de tempos em tempos e instala sozinho quando ninguém está usando o programa.</summary>
    private void UpdateTick()
    {
        if (_update is null)
        {
            if (Environment.TickCount64 >= _nextCheck) CheckUpdate(false);
        }
        else if (!_installing && !Visible && !_node.Transferring && !_browser.Busy
            && Application.OpenForms.Cast<Form>().All(f => f == this)) InstallUpdate(true);
    }

    private void ChangeUpdateSource()
    {
        if (Dialogs.UpdateSource(this, _store.UpdateSource) is not { } source || source == _store.UpdateSource) return;
        _store.UpdateSource = source;
        _update = null; // o que já foi baixado veio da origem anterior
        CheckUpdate(true);
    }

    private async void CheckUpdate(bool asked)
    {
        if (_checking) return;
        _checking = true;
        _nextCheck = Environment.TickCount64 + CheckInterval;
        string? error = null;
        var source = _store.UpdateSource;
        var found = _update;
        try { found ??= await GitHubRelease.DownloadNewerAsync(source, _store.Folder, Updater.Current, CancellationToken.None); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            error = e.Message;
        }
        _checking = false;
        if (IsDisposed) return;
        if (source != _store.UpdateSource)
        {
            CheckUpdate(true); // a origem mudou durante a procura
            return;
        }
        _update = found;
        UpdateHeader();
        if (!asked) return;
        var owner = Visible ? this : null;
        if (error is not null) Dialogs.Notice(owner, "Não foi possível procurar atualização. Confira a internet e a origem das atualizações e tente de novo.\n\nDetalhe: " + error);
        else if (_update is not { } update) Dialogs.Notice(owner, $"Você já tem a versão mais nova ({Updater.Current.ToString(3)}).");
        else if (Dialogs.Confirm(owner, $"A versão {update.Version.ToString(3)} está pronta. O EzProtec vai fechar e abrir de novo; contatos e conversas são mantidos.", "Atualizar"))
            InstallUpdate(false);
    }

    private void InstallUpdate(bool tray)
    {
        if (_installing || _update is not { } update) return;
        _installing = true; // uma tentativa por abertura, para não insistir se a pasta não permite gravação
        try { Updater.Launch(update.Path, _store.UnlockKey, tray); }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            if (!tray) Dialogs.Notice(this, "Não foi possível atualizar.\n\nDetalhe: " + e.Message);
        }
    }
}
