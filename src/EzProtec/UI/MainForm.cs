using System.Net;
using System.Net.Sockets;
using EzProtec.Core;
using EzProtec.Security;

namespace EzProtec.UI;

/// <summary>Janela principal: lista de contatos. Cada conversa abre em sua própria janela.</summary>
internal sealed partial class MainForm : GuardedForm
{
    private readonly ChatStore _store;
    private readonly ChatNode _node;
    private readonly BrowserData _browser;
    private readonly Dictionary<string, ChatForm> _chats = [];
    private readonly PongLobby _pong;
    private long _lastInviteAlert = long.MinValue / 2;

    private readonly Label _me = new() { AutoSize = true, Location = new Point(10, 8) };
    private readonly Label _address = new() { AutoSize = true, Location = new Point(10, 32), ForeColor = SystemColors.GrayText };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, HeaderStyle = ColumnHeaderStyle.None, FullRowSelect = true,
        MultiSelect = false, BorderStyle = BorderStyle.None, ShowGroups = true,
    };
    private readonly ListViewGroup _contacts = new("Contatos");
    private readonly ListViewGroup _groups = new("Grupos");
    private readonly ListViewGroup _nearby = new("Outras pessoas na rede");
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly NotifyIcon _tray = new() { Text = "EzProtec", Visible = true };
    private readonly System.Windows.Forms.Timer _guardTimer = new() { Interval = 5000 };
    private readonly Icon _alertIcon;
    private readonly ClockSwitch _clock;
    private readonly ToolStripMenuItem _privateItem = new("&Usar navegador em modo privado");
    private readonly ToolStripMenuItem _clockItem = new("Corrigir &hora");
    private Font? _bold;
    private readonly bool _startHidden;
    private bool _exiting, _trayHintShown;

    /// <param name="startHidden">Abre sem mostrar a janela (reinício após atualizar).</param>
    public MainForm(ChatStore store, ChatNode node, BrowserData browser, bool startHidden)
    {
        _browser = browser;
        _startHidden = startHidden;
        _store = store;
        _node = node;
        _pong = new PongLobby(store, node);
        _clock = new ClockSwitch(store.Folder);
        _clockItem.Checked = _clock.IsOn;
        _clockItem.Click += OnClock;
        Text = "EzProtec";
        MinimizeBox = true; // aqui, minimizar esconde perto do relógio
        ClientSize = new Size(270, 440);
        MinimumSize = new Size(220, 260);
        StartPosition = FormStartPosition.CenterScreen;

        var menu = new MenuStrip();
        var system = new ToolStripMenuItem("&Sistema");
        system.DropDownItems.Add("Novo &grupo...", null, (_, _) => NewGroup());
        system.DropDownItems.Add("Alterar meu &nome...", null, OnRename);
        system.DropDownItems.Add("Alterar &PIN...", null, (_, _) => { if (Dialogs.ChangePin(this, _store)) Dialogs.Notice(this, "PIN alterado."); });
        system.DropDownItems.Add("&Conectar por endereço IP...", null, OnConnect);
        system.DropDownItems.Add(new ToolStripSeparator());
        system.DropDownItems.Add(_clockItem);
        system.DropDownItems.Add("Na&vegador protegido", null, (_, _) => new BrowserForm(_browser).Show());
        _privateItem.Checked = browser.Private;
        _privateItem.Click += (_, _) => TogglePrivate();
        system.DropDownItems.Add(_privateItem);
        system.DropDownItems.Add("Apagar &logins do navegador...", null, (_, _) => ClearBrowser());
        var notify = new ToolStripMenuItem("&Mostrar notificações do Windows") { Checked = store.Notifications, CheckOnClick = true };
        notify.CheckedChanged += (_, _) => _store.Notifications = notify.Checked;
        system.DropDownItems.Add(notify);
        system.DropDownItems.Add("&Sair", null, (_, _) => Exit());
        var help = new ToolStripMenuItem("Aj&uda");
        help.DropDownItems.Add("Não encontro um colega...", null, (_, _) => Dialogs.Notice(this,
            "Os dois computadores precisam estar na mesma rede, com o EzProtec aberto e liberado no Firewall do Windows.\n\n" +
            "Se ainda assim não aparecer, use Sistema > Conectar por endereço IP, com o endereço mostrado no topo da janela do colega."));
        help.DropDownItems.Add("&Procurar atualização", null, (_, _) => CheckUpdate(true));
        help.DropDownItems.Add("&Origem das atualizações...", null, (_, _) => ChangeUpdateSource());
        help.DropDownItems.Add("&Sobre", null, (_, _) => Dialogs.Notice(this,
            $"EzProtec {Application.ProductVersion.Split('+')[0]}\n\nMensagens cifradas de ponta a ponta, direto entre os computadores da rede interna, sem servidor.\n\n" +
            "As janelas ficam fora de capturas de tela, mas isso não impede uma foto da tela com o celular."));
        menu.Items.AddRange([system, help]);
        ScreenGuard.Protect(system.DropDown);
        ScreenGuard.Protect(help.DropDown);

        var header = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = SystemColors.Window };
        _me.Font = new Font(Font.FontFamily, 11, FontStyle.Bold);
        header.Controls.AddRange([_me, _address]);
        var line = new Label { Dock = DockStyle.Top, Height = 2, BorderStyle = BorderStyle.Fixed3D };

        _list.Columns.Add("");
        _list.Groups.AddRange([_contacts, _groups, _nearby]);
        _list.ItemActivate += (_, _) => { if (SelectedId is { } id) OpenChat(id); };
        _list.Resize += (_, _) => FitColumn();
        _list.ContextMenuStrip = BuildContextMenu();

        var status = new StatusStrip { SizingGrip = true };
        status.Items.Add(_status);
        _status.Click += (_, _) => { if (_update is not null) InstallUpdate(false); };
        Controls.AddRange([_list, line, header, status, menu]);
        MainMenuStrip = menu;

        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Abrir", null, (_, _) => ShowFromTray());
        trayMenu.Items.Add("Sair", null, (_, _) => Exit());
        ScreenGuard.Protect(trayMenu);
        _tray.Icon = Icon;
        _alertIcon = WithRedDot(Icon!);
        _tray.ContextMenuStrip = trayMenu;
        _tray.DoubleClick += (_, _) => ShowFromTray();
        _tray.BalloonTipClicked += (_, _) => ShowFromTray();

        _guardTimer.Tick += (_, _) =>
        {
            foreach (var form in Application.OpenForms.OfType<GuardedForm>().ToArray()) form.CheckGuard();
            UpdateHeader();
            _browser.Tick();
            UpdateTick();
        };
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!_startHidden) return;
        Hide();
        Opacity = 1;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState != FormWindowState.Minimized || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            Hide();
            WindowState = FormWindowState.Normal;
        });
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_startHidden) Opacity = 0; // evita piscar antes de esconder
        _bold = new Font(_list.Font, FontStyle.Bold);
        _list.SmallImageList = StatusImages();
        _node.ContactChanged += id => Post(() => { _pong.OnContactChanged(id); RefreshContact(id); });
        _node.GroupChanged += id => Post(() => RefreshContact(id));
        _node.FileProgress += (hash, percent) => Post(() => { foreach (var chat in _chats.Values.ToArray()) chat.OnFileProgress(hash, percent); });
        _node.PongReceived += (id, packet) => Post(() => _pong.OnPacket(id, packet));
        _pong.InviteChanged += OnInvite;
        _pong.Note += (id, text) => { if (_chats.TryGetValue(id, out var chat)) chat.WriteNote(text); };
        _node.MessageAdded += (id, m) => Post(() => OnMessage(id, m));
        _node.MessageDelivered += (id, _) => Post(() => { if (_chats.TryGetValue(id, out var chat)) chat.RefreshStatus(); });
        _node.Start();
        RefreshList();
        _guardTimer.Start();
    }

    /// <summary>Executa na thread da interface; ignora eventos que chegam durante o encerramento.</summary>
    public void Post(Action action)
    {
        try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); }
        catch (InvalidOperationException) { }
    }

    private string? SelectedId => _list.SelectedItems.Count > 0 ? (string)_list.SelectedItems[0].Tag! : null;
    private Contact? Selected => SelectedId is { } id ? _store.Find(id) : null;

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();
        void Item(string text, Action<Contact> action, Func<Contact, bool>? visible = null) => menu.Items.Add(
            new ToolStripMenuItem(text, null, (_, _) => { if (Selected is { } c) action(c); }) { Tag = (Func<bool>)(() => Selected is { } c && visible?.Invoke(c) != false) });
        void GroupItem(string text, Action<Group> action, Func<Group, bool>? visible = null) => menu.Items.Add(
            new ToolStripMenuItem(text, null, (_, _) => { if (SelectedGroup is { } g) action(g); }) { Tag = (Func<bool>)(() => SelectedGroup is { } g && visible?.Invoke(g) != false) });

        menu.Items.Add("Abrir conversa", null, (_, _) => { if (SelectedId is { } id) OpenChat(id); });
        Item("Adicionar aos contatos", c => { _store.AddContact(c.Id); RefreshContact(c.Id); }, c => !c.Added);
        Item("Código de segurança...", c => { if (Dialogs.Verify(this, _store, c)) RefreshContact(c.Id); });
        GroupItem("Editar grupo...", g => ShowGroup(this, g.Id), IsMine);
        GroupItem("Participantes...", g => ShowGroup(this, g.Id), g => _store.IsActive(g) && !IsMine(g));
        menu.Items.Add("Apagar conversa...", null, (_, _) =>
        {
            if (SelectedId is not { } id || !Dialogs.Confirm(this,
                $"Apagar toda a conversa {(SelectedGroup is { } g ? $"do grupo {g.Name}" : $"com {_store.NameOf(id)}")} deste computador? Não é possível desfazer.\n\n" +
                "As cópias das outras pessoas não são apagadas.", "Apagar")) return;
            _store.ClearHistory(id);
            if (_chats.TryGetValue(id, out var chat)) chat.LoadHistory();
            RefreshList();
        });
        Item("Remover dos contatos", c => { _store.RemoveContact(c.Id); RefreshContact(c.Id); }, c => c.Added);
        GroupItem("Encerrar grupo...", g => LeaveGroup(g, "Encerrar o grupo para todos e apagar a conversa deste computador?", "Encerrar"), IsMine);
        GroupItem("Sair do grupo...", g => LeaveGroup(g, "Sair do grupo e apagar a conversa deste computador?", "Sair"), g => _store.IsActive(g) && !IsMine(g));
        GroupItem("Remover da lista...", g => LeaveGroup(g, "Remover o grupo da lista e apagar a conversa deste computador?", "Remover"), g => !_store.IsActive(g));
        menu.Opening += (_, e) =>
        {
            if (SelectedId is null) { e.Cancel = true; return; }
            foreach (ToolStripItem item in menu.Items) item.Visible = item.Tag is not Func<bool> visible || visible();
        };
        ScreenGuard.Protect(menu);
        return menu;
    }

    private void RefreshContact(string id)
    {
        RefreshList();
        if (_chats.TryGetValue(id, out var chat)) chat.RefreshStatus();
    }

    private void RefreshList()
    {
        UpdateHeader();
        var selected = SelectedId;
        // Quem não é contato só aparece enquanto está on-line ou se deixou mensagem não lida.
        var shown = _store.Contacts.Select(c => (Contact: c, Online: _node.IsOnline(c.Id)))
            .Where(x => x.Contact.Added || x.Online || x.Contact.Unread > 0)
            .OrderByDescending(x => x.Online).ThenBy(x => x.Contact.Name, StringComparer.CurrentCultureIgnoreCase);
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var (c, online) in shown)
        {
            var item = new ListViewItem((c.Unread > 0 ? $"{c.Name} ({c.Unread})" : c.Name) + (_pong.HasInvite(c.Id) ? " - quer jogar" : ""), online ? 0 : 1)
            {
                Tag = c.Id, Group = c.Added ? _contacts : _nearby, Selected = c.Id == selected,
                ForeColor = online || c.Unread > 0 ? SystemColors.WindowText : SystemColors.GrayText,
            };
            if (c.Unread > 0 || _pong.HasInvite(c.Id)) item.Font = _bold;
            _list.Items.Add(item);
        }
        foreach (var g in _store.Groups.Where(g => !g.Left).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var active = _store.IsActive(g);
            var online = active && g.Members.Any(m => _node.IsOnline(m.Id));
            var item = new ListViewItem(g.Unread > 0 ? $"{g.Name} ({g.Unread})" : g.Name, online ? 0 : 1)
            {
                Tag = g.Id, Group = _groups, Selected = g.Id == selected,
                ForeColor = active || g.Unread > 0 ? SystemColors.WindowText : SystemColors.GrayText,
            };
            if (g.Unread > 0) item.Font = _bold;
            _list.Items.Add(item);
        }
        _list.EndUpdate();
        FitColumn();
        _tray.Icon = _store.Contacts.Any(c => c.Unread > 0 || _pong.HasInvite(c.Id)) || _store.Groups.Any(g => !g.Left && g.Unread > 0) ? _alertIcon : Icon;
    }

    private void UpdateHeader()
    {
        _me.Text = _store.MyName;
        var port = _node.TcpPort is 0 or ChatNode.DefaultTcpPort ? "" : $":{_node.TcpPort}";
        var addresses = ChatNode.LocalAddresses().Select(a => a + port).ToArray();
        _address.Text = addresses.Length == 0 ? "sem rede" : string.Join(", ", addresses.Take(2));
        _status.IsLink = _update is not null;
        _status.Text = _update is { } update ? $"Atualizar agora para a {update.Version.ToString(3)}"
            : _node.DiscoveryError is not null ? "Busca automática indisponível; conecte por IP"
            : Guard == GuardLevel.Black ? "Protegido (sai preto na captura)" : "Protegido contra captura de tela";
    }

    private void FitColumn() => _list.Columns[0].Width = Math.Max(50, _list.ClientSize.Width - 2);

    private void OpenChat(string id)
    {
        if (!_chats.TryGetValue(id, out var chat))
        {
            _chats[id] = chat = new ChatForm(_store, _node, id);
            chat.ContactEdited += () => RefreshContact(id);
            chat.FormClosed += (_, _) => _chats.Remove(id);
            chat.Activated += (_, _) => MarkRead(id);
            chat.GroupClicked += () => ShowGroup(chat, id);
            chat.UpdateRequested += () => CheckUpdate(true);
            chat.PongRequested += () => _pong.Request(id);
            chat.InviteAnswered += accept => _pong.Answer(id, accept);
            chat.Show();
            chat.ShowInvite(_pong.HasInvite(id));
        }
        if (chat.WindowState == FormWindowState.Minimized) chat.WindowState = FormWindowState.Normal;
        chat.Activate();
        MarkRead(id);
    }

    private void MarkRead(string id)
    {
        if (_store.Find(id) is not { Unread: > 0 } && _store.FindGroup(id) is not { Unread: > 0 }) return;
        _store.MarkRead(id);
        RefreshList();
    }

    private void OnMessage(string id, ChatMessage message)
    {
        _chats.TryGetValue(id, out var chat);
        chat?.Append(message);
        ChatForm.AutoDownload(_store, _node, id, message);
        if (message.Mine) { RefreshList(); return; }
        if (chat is not null && ActiveForm == chat) { MarkRead(id); return; }

        RefreshList();
        // Sem nome nem texto: a notificação é do Windows e apareceria numa captura.
        Notify("Você recebeu uma nova mensagem.");
    }

    private void OnInvite(string id, bool pending)
    {
        RefreshList();
        _chats.TryGetValue(id, out var chat);
        chat?.ShowInvite(pending);
        // No máximo um alerta a cada 10 s, para ninguém incomodar repetindo convites.
        if (!pending || (chat is not null && ActiveForm == chat) || Environment.TickCount64 - _lastInviteAlert < 10_000) return;
        _lastInviteAlert = Environment.TickCount64;
        Notify("Você recebeu um convite para jogar.");
    }

    private async void OnClock(object? sender, EventArgs e)
    {
        _clockItem.Enabled = false;
        var error = await _clock.ToggleAsync();
        if (IsDisposed) return;
        _clockItem.Enabled = true;
        _clockItem.Checked = _clock.IsOn;
        if (error is not null) Dialogs.Notice(this, error);
    }

    private async void OnRename(object? sender, EventArgs e)
    {
        if (Dialogs.Prompt(this, "Alterar nome", "Seu nome, como os colegas vão ver:", _store.MyName) is not { } name
            || ChatStore.CleanName(name) == "") return;
        await _node.RenameAsync(name);
        UpdateHeader();
    }

    private async void OnConnect(object? sender, EventArgs e)
    {
        if (Dialogs.Prompt(this, "Conectar por IP", "Endereço do colega (aparece no topo da janela dele):", "") is not { } text) return;
        if (!IPEndPoint.TryParse(text, out var endpoint) || endpoint.AddressFamily != AddressFamily.InterNetwork)
        {
            Dialogs.Notice(this, "Endereço inválido. Exemplo: 192.168.0.25");
            return;
        }
        if (endpoint.Port == 0) endpoint.Port = ChatNode.DefaultTcpPort;
        UseWaitCursor = true;
        string? error = null;
        try { await _node.ConnectAsync(endpoint); }
        catch (InvalidOperationException x) when (x is not ObjectDisposedException) { error = x.Message; }
        catch (Exception x) when (x is SocketException or OperationCanceledException or IOException)
        {
            error = "Ninguém respondeu nesse endereço. Confira se o EzProtec está aberto lá e liberado no firewall.";
        }
        catch (System.Security.Cryptography.CryptographicException) { error = "A conexão não pôde ser autenticada."; }
        if (IsDisposed) return;
        UseWaitCursor = false;
        if (error is not null) Dialogs.Notice(this, error);
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void Exit()
    {
        _exiting = true;
        Close();
    }

    // Fechar só esconde, para continuar recebendo mensagens; sair é pelo menu.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (_exiting || e.CloseReason != CloseReason.UserClosing) 
        {
            _tray.Visible = false;
            // Fecha o navegador antes, para os dados dele serem cifrados na saída.
            foreach (var form in Application.OpenForms.OfType<BrowserForm>().ToArray()) form.Close();
            return;
        }
        e.Cancel = true;
        Hide();
        if (_trayHintShown) return;
        _trayHintShown = true;
        Notify("O EzProtec continua aberto aqui. Para encerrar, use Sistema > Sair.");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _clock.Dispose(); _tray.Dispose(); _guardTimer.Dispose(); _bold?.Dispose(); }
        base.Dispose(disposing);
    }

    private void Notify(string text)
    {
        if (_store.Notifications) _tray.ShowBalloonTip(3000, "EzProtec", text, ToolTipIcon.None);
    }

    /// <summary>Ícone perto do relógio quando há algo não lido: avisa sem notificação.</summary>
    private static Icon WithRedDot(Icon icon)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawIcon(icon, new Rectangle(0, 0, 32, 32));
            g.FillEllipse(Brushes.White, 14, 14, 18, 18);
            g.FillEllipse(Brushes.Red, 16, 16, 15, 15);
        }
        return Icon.FromHandle(bitmap.GetHicon()); // criado uma vez, dura até o programa encerrar
    }

    private ImageList StatusImages()
    {
        var size = LogicalToDeviceUnits(16);
        var images = new ImageList { ImageSize = new Size(size, size), ColorDepth = ColorDepth.Depth32Bit };
        foreach (var color in (Color[])[Color.FromArgb(76, 175, 60), Color.FromArgb(170, 170, 170)])
        {
            var bitmap = new Bitmap(size, size);
            using var g = Graphics.FromImage(bitmap);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            using var pen = new Pen(ControlPaint.Dark(color, 0.1f));
            var box = new RectangleF(size * 0.2f, size * 0.2f, size * 0.6f, size * 0.6f);
            g.FillEllipse(brush, box);
            g.DrawEllipse(pen, box);
            images.Images.Add(bitmap);
        }
        return images;
    }
}
