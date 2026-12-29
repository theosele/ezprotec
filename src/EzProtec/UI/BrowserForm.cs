using System.Runtime.InteropServices;
using EzProtec.Browser;
using EzProtec.Core;
using EzProtec.Security;

namespace EzProtec.UI;

/// <summary>
/// Navegador com o motor do Edge dentro de uma janela protegida. Listas, calendários e sugestões são janelas
/// do próprio Edge, mas ele repete nelas a proteção da nossa. O que abriria janelas do Windows ou do Edge
/// fora desse controle (imprimir, menus, avisos, permissões) é desligado ou refeito aqui.
/// </summary>
internal sealed class BrowserForm : GuardedForm
{
    private readonly BrowserData _data;
    private bool _counted;
    private readonly IconButton _back = Tool(Theme.Icons.Back, "Voltar"), _forward = Tool(Theme.Icons.Forward, "Avançar"), _reload = Tool(Theme.Icons.Reload, "Atualizar");
    private readonly TextBox _address = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Field, ForeColor = Theme.Text, Font = new Font("Segoe UI", 11) };
    private readonly Panel _page = new() { Dock = DockStyle.Fill, BackColor = SystemColors.Window };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Abrindo..." };
    private ComObject? _controller, _view;
    private Task? _ready;

    private static IconButton Tool(string glyph, string name) => new(glyph, name)
    {
        Dock = DockStyle.Left, Width = 36, Enabled = false, TabStop = false,
    };

    public BrowserForm(BrowserData data)
    {
        _data = data;
        Text = "EzProtec - Navegador"; // sem o título da página: a barra de tarefas pode ser capturada
        ClientSize = new Size(1000, 680);
        MinimumSize = new Size(420, 300);
        StartPosition = FormStartPosition.WindowsDefaultLocation;

        var bar = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(6, 8, 10, 6), BackColor = Theme.Surface };
        bar.Controls.AddRange([_address, _reload, _forward, _back]);
        var status = new StatusStrip { BackColor = Theme.Surface, ForeColor = Theme.Muted };
        status.Items.Add(_status);
        Controls.AddRange([_page, bar, status]);

        _back.Click += (_, _) => _view?.Call(40);
        _forward.Click += (_, _) => _view?.Call(41);
        _reload.Click += (_, _) => _view?.Call(31);
        _address.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            if (_view is null || _address.Text.Trim() == "") return;
            _view.Call(5, AddressBar.ToUrl(_address.Text));
            _controller!.Call(12, 0); // passa o foco para a página
        };
        _page.Resize += (_, _) => FitPage();
        ActiveControl = _address;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Frame(this); }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try { await ReadyAsync(); }
        catch (Exception x) when (x is COMException or IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (IsDisposed) return;
            Dialogs.Notice(this, "Não foi possível abrir o navegador.\n\nEle usa o Microsoft Edge WebView2, que já vem no Windows 11. " +
                "Em alguns PCs com Windows 10 é preciso instalá-lo pelo site da Microsoft.\n\nDetalhe: " + x.Message);
            Close();
        }
    }

    private Task ReadyAsync() => _ready ??= CreateViewAsync();

    private async Task CreateViewAsync()
    {
        _counted = true;
        await _data.OpenAsync();
        if (IsDisposed) return;
        var environment = await WebView2.GetEnvironmentAsync(_data.Folder);
        if (IsDisposed) return;
        var controller = await WebView2.CreateControllerAsync(environment, _page.Handle, _data.Private);
        if (IsDisposed) { controller.Call(24); controller.Dispose(); return; }
        _controller = controller;
        var view = _view = controller.GetObject(25);

        using (var settings = view.GetObject(3))
        {
            settings.Call(8, 0);  // avisos de página (alert, confirm): mostrados por nós
            settings.Call(10, 0); // barra de status flutuante
            settings.Call(12, 0); // ferramentas de desenvolvedor
            settings.Call(14, 0); // menu do botão direito
            using var more = settings.Query("cb56846c-4168-4d53-b04f-03b6d6796ff2");
            more?.Call(24, 0);    // atalhos que abrem janelas: imprimir, localizar, captura do Edge
            more?.Call(26, 0);    // oferta para salvar senhas
            more?.Call(28, 0);    // sugestões de preenchimento
        }
        view.On(11, "3c067f9f-5388-4772-8b48-79f7ef1ab37c", _ => ShowAddress());
        view.On(13, "c79a420c-efd9-4058-9295-3e8b4bcab645", _ =>
        {
            _back.Enabled = view.GetInt(38) != 0;
            _forward.Enabled = view.GetInt(39) != 0;
        });
        view.On(21, "ef381bf9-afa8-4e37-91c4-8ac48524bdfb", OnScriptDialog);
        view.On(23, "15e1c6a3-c72a-4df3-91d7-d097fbec6bfd", args => args.Call(7, 2)); // câmera, notificações etc.: negar
        view.On(44, "d4c185fe-c81c-4989-97af-2d3fa7ab5651", OnNewWindow);
        view.On(59, "5c19e9e0-092f-486b-affa-ca8231913039", _ => BeginInvoke(Close));
        using (var downloads = view.Query("20d02d59-6df2-42dc-bd06-f98a694b1302"))
            downloads?.On(75, "efedc989-c396-41ca-83f7-07f845a55724", args =>
            {
                args.Call(9, 1); // sem o painel de downloads do Edge
                _status.Text = "Baixando para " + args.GetString(6);
            });

        _reload.Enabled = true;
        OnGuardChecked();
        FitPage();
    }

    private void ShowAddress()
    {
        var url = _view!.GetString(4);
        if (!_address.Focused || url != "about:blank") _address.Text = url == "about:blank" ? "" : url;
    }

    private void FitPage()
    {
        if (_controller is null || _page.Width == 0) return;
        _controller.Call(6, new Rect { Right = _page.ClientSize.Width, Bottom = _page.ClientSize.Height });
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        _controller?.Call(23);
    }

    // Sem proteção, a página some; a janela do Edge ficaria por cima do nosso aviso.
    protected override void OnGuardChecked()
    {
        if (_controller is null) return;
        _controller.Call(4, Guard == GuardLevel.None ? 0 : 1);
        _status.Text = Guard == GuardLevel.Black ? "Página protegida (sai preta na captura)" : "Página protegida contra captura de tela";
        if (_data.Private) _status.Text += " - modo privado: nada fica salvo";
    }

    // target="_blank" e window.open viram outra janela protegida, ligada à que abriu.
    private void OnNewWindow(ComObject args)
    {
        args.Call(6, 1);
        if (args.GetInt(8) == 0) return; // janela que a página abriu sozinha: bloqueia
        var pending = ComObject.Borrow(args.Pointer);
        var deferral = args.GetObject(9);
        BeginInvoke(async () =>
        {
            using (pending)
            using (deferral)
            {
                var form = new BrowserForm(_data);
                form.Show();
                try
                {
                    await form.ReadyAsync();
                    if (form._view is not null) pending.Call(4, form._view.Pointer);
                }
                catch (Exception e) when (e is COMException or InvalidOperationException) { /* a janela nova já avisou */ }
                finally { deferral.Call(3); }
            }
        });
    }

    private void OnScriptDialog(ComObject args)
    {
        const int alert = 0, prompt = 2, beforeUnload = 3;
        var kind = args.GetInt(4);
        if (kind == beforeUnload) { args.Call(6); return; }
        var text = args.GetString(5);
        if (text.Length > 1000) text = text[..1000] + "...";
        var pending = ComObject.Borrow(args.Pointer);
        var deferral = args.GetObject(10);
        // Fora do evento: o WebView2 não permite abrir um diálogo dentro dele.
        BeginInvoke(() =>
        {
            using (pending)
            using (deferral)
            {
                try
                {
                    if (kind == alert) Dialogs.Notice(this, "A página diz:\n\n" + text);
                    else if (kind == prompt)
                    {
                        if (Dialogs.Prompt(this, "A página pergunta", text, pending.GetString(7)) is { } answer)
                        {
                            pending.Call(9, answer);
                            pending.Call(6);
                        }
                    }
                    else if (Dialogs.Confirm(this, "A página pergunta:\n\n" + text, "OK")) pending.Call(6);
                }
                finally { deferral.Call(3); }
            }
        });
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        var controller = _controller;
        _controller = null;
        _view?.Dispose();
        _view = null;
        controller?.Call(24);
        controller?.Dispose();
        if (!_counted) return;
        _counted = false;
        if (_data.Close()) WebView2.Release();
    }
}
