using System.Globalization;
using System.Net;
using System.Net.Sockets;
using EzProtec.Core;
using EzProtec.Core.Uno;
using EzProtec.Security;

namespace EzProtec.UI;

/// <summary>Janela principal: conversas à esquerda e a conversa aberta à direita.</summary>
internal sealed partial class MainForm : GuardedForm, IThemed
{
    private readonly ChatStore _store;
    private readonly ChatNode _node;
    private readonly BrowserData _browser;
    private readonly Avatars _avatars;
    private readonly Shelf _shelf;
    // Além da aberta, ficam aqui as conversas com texto não enviado ou arquivo a caminho.
    private readonly Dictionary<string, ChatPane> _chats = [];
    private readonly PongLobby _pong;
    private readonly Rts.VillageLobby _worlds;
    private readonly UnoLobby _uno;
    private long _nextNotice;

    private readonly IconButton _railChats = new(Theme.Icons.Chats, "Conversas") { Under = () => Theme.Rail, Checked = true };
    private readonly IconButton _railGames = new(Theme.Icons.Game, "Jogos") { Under = () => Theme.Rail };
    private readonly IconButton _railBrowser = new(Theme.Icons.Globe, "Navegador protegido") { Under = () => Theme.Rail };
    private readonly IconButton _railSettings = new(Theme.Icons.Settings, "Configurações") { Under = () => Theme.Rail };
    private readonly Panel _railFace = new();
    private readonly IconButton _new = new(Theme.Icons.New, "Novo grupo ou conexão");
    private readonly IconButton _more = new(Theme.Icons.More, "Mais opções");
    private readonly SearchBox _search = new();
    private readonly Chips _filter = new("Tudo", "Não lidas", "Grupos");
    private readonly ConversationList _list;
    private readonly SidePanel _profile, _info;
    private readonly GamesPanel _games;
    private readonly ContextMenuStrip _systemMenu = Theme.Menu(), _newMenu = Theme.Menu(), _helpMenu = Theme.Menu(), _chatMenu;

    private readonly TrayIcon _tray = new("EzProtec");
    private Bitmap _notifyPicture;
    private readonly System.Windows.Forms.Timer _guardTimer = new() { Interval = 5000 };
    private readonly Icon _alertIcon;
    private readonly ClockSwitch _clock;
    private readonly ToolStripMenuItem _privateItem = new("Usar navegador em modo privado");
    private readonly ToolStripMenuItem _clockItem = new("Corrigir hora");
    private readonly bool _startHidden, _startupAvailable;
    private bool _exiting, _trayHintShown, _narrow, _infoOpen, _profileOpen, _gamesOpen;

    private readonly Dictionary<string, ChatMessage?> _last = [];
    private string? _open, _menuId;
    private string _address = "", _status = "";
    private Rectangle _rail, _side, _main, _footer;

    /// <param name="startHidden">Abre sem mostrar a janela (reinício após atualizar).</param>
    public MainForm(ChatStore store, ChatNode node, BrowserData browser, bool startHidden, bool startupAvailable)
    {
        _startupAvailable = startupAvailable;
        _browser = browser;
        _startHidden = startHidden;
        _store = store;
        _node = node;
        _avatars = new Avatars(store);
        _shelf = new Shelf(store);
        _search.ApplyTheme(); // criada antes de o tema escolhido ser lido
        _pong = new PongLobby(store, node);
        _worlds = new Rts.VillageLobby(store, node);
        _uno = new UnoLobby(store, node);
        _clock = new ClockSwitch(store.Folder);
        _clockItem.Checked = _clock.IsOn;
        _clockItem.Click += OnClock;
        Text = "EzProtec";
        MinimizeBox = true; // aqui, minimizar esconde perto do relógio
        ClientSize = new Size(1080, 700);
        MinimumSize = new Size(420, 480);
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = ResizeRedraw = true;

        _list = new ConversationList(_avatars);
        _profile = new SidePanel(_avatars, Theme.Icons.Back, () => ShowProfile(false)) { Title = "Perfil", PersonId = store.Identity.Id, Hint = "Seus colegas veem esta foto.", Visible = false };
        _info = new SidePanel(_avatars, Theme.Icons.Close, () => ShowInfo(false)) { Visible = false };
        _games = new GamesPanel(_avatars) { Visible = false };
        _games.BackRequested += () => ShowGames(false);
        _games.VillageRequested += OpenVillage;
        _games.FriendsRequested += () => { if (Village is { Visible: true } open) { open.Activate(); open.InviteFriends(); } else if (Village is { } hidden) { hidden.Return(); hidden.InviteFriends(); } else OpenVillage(true); };
        _games.RealmRequested += id => { if (Village is { } open && _worlds.List(open.Game).Exists(r => r.Id == id && r.Here)) open.Return(); else OpenWorld(id); };
        _games.RealmRefused += id => _worlds.Refuse(id);
        _games.RealmDeleted += DeleteWorld;
        _games.ViewChosen += view => { if (Village is { } open) open.SetView(view); else _store.VillageView = view; FillGames(); };
        _games.FadeChosen += percent => { if (Village is { } open) open.SetFade(percent); else _store.VillageFade = percent; };
        _games.PongRequested += id => { _pong.Request(id); FillGames(); };
        _games.InviteAnswered += (id, accept) => { _pong.Answer(id, accept); FillGames(); };
        _games.UnoRequested += NewUno;
        _games.UnoEntered += _uno.Enter;
        var face = new AvatarButton(_avatars, store.Identity.Id, "Seu perfil") { Dock = DockStyle.Fill };
        _railFace.Controls.Add(face);
        _chatMenu = BuildChatMenu();
        BuildMenus();

        face.Click += (_, _) => ShowProfile(!_profileOpen);
        _railChats.Click += (_, _) => { ShowProfile(false); ShowGames(false); if (_narrow) CloseChat(); };
        _railGames.Click += (_, _) => ShowGames(!_gamesOpen);
        _railBrowser.Click += (_, _) => new BrowserForm(_browser).Show();
        _railSettings.Click += (_, _) => _systemMenu.Show(_railSettings, new Point(_railSettings.Width + 6, _railSettings.Height), ToolStripDropDownDirection.AboveRight);
        _new.Click += (_, _) => _newMenu.Show(_new, new Point(_new.Width, _new.Height + 4), ToolStripDropDownDirection.BelowLeft);
        _more.Click += (_, _) => _helpMenu.Show(_more, new Point(_more.Width, _more.Height + 4), ToolStripDropDownDirection.BelowLeft);
        _search.Box.TextChanged += (_, _) => RefreshList();
        _filter.Changed += RefreshList;
        _list.Opened += OpenChat;
        _list.MenuRequested += (id, at) => { _menuId = id; _chatMenu.Show(_list, at); };
        _avatars.Changed += () => { if (_infoOpen) FillInfo(); _profile.Invalidate(); _info.Invalidate(); _list.Invalidate(); face.Invalidate(); foreach (var chat in _chats.Values) Theme.Refresh(chat); };
        // Os painéis vêm primeiro para ficarem por cima. Não use BringToFront: passariam na frente do aviso que cobre a janela sem proteção.
        Controls.AddRange([_profile, _games, _info, _search, _filter, _list, _new, _more, _railChats, _railGames, _railBrowser, _railSettings, _railFace]);

        var trayMenu = Theme.Menu();
        trayMenu.Items.Add("Abrir", null, (_, _) => ShowFromTray());
        var game = trayMenu.Items.Add("Voltar ao Conquistadores", null, (_, _) => OpenVillage());
        trayMenu.Opening += (_, _) => game.Visible = Village is { Visible: false };
        trayMenu.Items.Add("Sair", null, (_, _) => Exit());
        _tray.Icon = Icon;
        _alertIcon = WithRedDot(Icon!);
        _tray.Menu = trayMenu;
        _tray.Click += ShowFromTray;
        _tray.NotificationClick += ShowFromTray;
        _notifyPicture = NotifyPicture() ?? AppPicture();

        _guardTimer.Tick += (_, _) =>
        {
            foreach (var form in Application.OpenForms.OfType<GuardedForm>().ToArray()) form.CheckGuard();
            UpdateHeader();
            _browser.Tick();
            UpdateTick();
        };
        ApplyTheme();
    }

    private void BuildMenus()
    {
        _systemMenu.Items.Add("Seu perfil", null, (_, _) => ShowProfile(true));
        _systemMenu.Items.Add("Alterar PIN...", null, (_, _) => { if (Dialogs.ChangePin(this, _store)) Dialogs.Notice(this, "PIN alterado."); });
        var dark = new ToolStripMenuItem("Tema escuro") { Checked = Theme.Dark, CheckOnClick = true };
        dark.CheckedChanged += (_, _) => { _avatars.SaveTheme(dark.Checked); foreach (Form form in Application.OpenForms) Theme.Refresh(form); };
        _systemMenu.Items.Add(dark);
        _systemMenu.Items.Add("Configurar notificações...", null, (_, _) => ConfigureNotifications());
        if (_startupAvailable)
        {
            var startup = new ToolStripMenuItem("Abrir com o Windows") { Checked = _store.OpenAtStartup };
            startup.Click += (_, _) =>
            {
                if (Startup.Set(!startup.Checked, Updater.InstalledPath(_store.Folder)) is { } error)
                {
                    Dialogs.Notice(this, "Não foi possível mudar a abertura com o Windows.\n\nDetalhe: " + error);
                    return;
                }
                _store.OpenAtStartup = startup.Checked = !startup.Checked;
            };
            _systemMenu.Items.Add(startup);
        }
        _systemMenu.Items.Add(_clockItem);
        _systemMenu.Items.Add(new ToolStripSeparator());
        _systemMenu.Items.Add("Navegador protegido", null, (_, _) => new BrowserForm(_browser).Show());
        _privateItem.Checked = _browser.Private;
        _privateItem.Click += (_, _) => TogglePrivate();
        _systemMenu.Items.Add(_privateItem);
        _systemMenu.Items.Add("Apagar logins do navegador...", null, (_, _) => ClearBrowser());
        _systemMenu.Items.Add(new ToolStripSeparator());
        _systemMenu.Items.Add("Sair", null, (_, _) => Exit());

        _newMenu.Items.Add("Novo grupo...", null, (_, _) => NewGroup());
        _newMenu.Items.Add("Conectar por endereço IP...", null, OnConnect);

        _helpMenu.Items.Add("Não encontro um colega...", null, (_, _) => Dialogs.Notice(this,
            "Os dois computadores precisam estar na mesma rede, com o EzProtec aberto e liberado no Firewall do Windows.\n\n" +
            "Se ainda assim não aparecer, use + > Conectar por endereço IP, com o endereço mostrado no topo da janela do colega."));
        _helpMenu.Items.Add("Procurar atualização", null, (_, _) => CheckUpdate(true));
        _helpMenu.Items.Add("Origem das atualizações...", null, (_, _) => ChangeUpdateSource());
        _helpMenu.Items.Add("Sobre", null, (_, _) => Dialogs.Notice(this,
            $"EzProtec {Application.ProductVersion.Split('+')[0]}\n\nMensagens cifradas de ponta a ponta, direto entre os computadores da rede interna, sem servidor.\n\n" +
            "As janelas ficam fora de capturas de tela, mas isso não impede uma foto da tela com o celular."));
        _helpMenu.Items.Add(new ToolStripSeparator());
        _helpMenu.Items.Add("Sair", null, (_, _) => Exit());
    }

    private ContextMenuStrip BuildChatMenu()
    {
        var menu = Theme.Menu();
        void Item(string text, Action<Contact> action, Func<Contact, bool>? visible = null) => menu.Items.Add(
            new ToolStripMenuItem(text, null, (_, _) => { if (Selected is { } c) action(c); }) { Tag = (Func<bool>)(() => Selected is { } c && visible?.Invoke(c) != false) });
        void GroupItem(string text, Action<Group> action, Func<Group, bool>? visible = null) => menu.Items.Add(
            new ToolStripMenuItem(text, null, (_, _) => { if (SelectedGroup is { } g) action(g); }) { Tag = (Func<bool>)(() => SelectedGroup is { } g && visible?.Invoke(g) != false) });

        Item("Dados do contato", c => { OpenChat(c.Id); ShowInfo(true); });
        GroupItem("Dados do grupo", g => { OpenChat(g.Id); ShowInfo(true); });
        Item("Mudar foto...", c => _avatars.ShowMenu(this, PointToClient(Cursor.Position), c.Id));
        GroupItem("Mudar foto...", g => _avatars.ShowMenu(this, PointToClient(Cursor.Position), g.Id), _store.IsActive);
        Item("Adicionar aos contatos", c => { _store.AddContact(c.Id); RefreshContact(c.Id); }, c => !c.Added);
        Item("Código de segurança...", c => { if (Dialogs.Verify(this, _store, c)) RefreshContact(c.Id); });
        GroupItem("Editar grupo...", g => EditGroup(this, g.Id), IsMine);
        menu.Items.Add("Apagar conversa...", null, (_, _) => { if (_menuId is { } id) ClearChat(id); });
        Item("Remover dos contatos", RemoveContact, c => c.Added);
        GroupItem("Encerrar grupo...", LeaveGroup, IsMine);
        GroupItem("Sair do grupo...", LeaveGroup, g => _store.IsActive(g) && !IsMine(g));
        GroupItem("Remover da lista...", LeaveGroup, g => !_store.IsActive(g));
        menu.Opening += (_, e) =>
        {
            if (_menuId is null) { e.Cancel = true; return; }
            foreach (ToolStripItem item in menu.Items) item.Visible = item.Tag is not Func<bool> visible || visible();
        };
        return menu;
    }

    private void ClearChat(string id)
    {
        if (!Dialogs.Confirm(this,
            $"Apagar toda a conversa {(_store.FindGroup(id) is { } g ? $"do grupo {g.Name}" : $"com {_store.NameOf(id)}")} deste computador? Não é possível desfazer.\n\n" +
            "As cópias das outras pessoas não são apagadas.", "Apagar")) return;
        _store.ClearHistory(id);
        _last.Remove(id);
        if (_chats.TryGetValue(id, out var chat)) chat.LoadHistory();
        RefreshList();
    }

    private void RemoveContact(Contact contact) { _store.RemoveContact(contact.Id); RefreshContact(contact.Id); }

    // ---------- Janela ----------

    public void ApplyTheme()
    {
        BackColor = Theme.Surface;
        _railFace.BackColor = Theme.Rail;
        Theme.Frame(this);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Frame(this); }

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

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (_open is { } id) MarkRead(id);
        if (_gamesOpen) FillGames(); // o jogo pode ter mudado as próprias configurações
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_startHidden) Opacity = 0; // evita piscar antes de esconder
        _node.ContactChanged += id => Post(() => { _pong.OnContactChanged(id); _worlds.OnContactChanged(id); _uno.OnContactChanged(id); RefreshContact(id); });
        _node.GroupChanged += id => Post(() => RefreshContact(id));
        _node.FileProgress += (hash, percent) => Post(() => { foreach (var chat in _chats.Values.ToArray()) chat.OnFileProgress(hash, percent); });
        _node.PongReceived += (id, packet) => Post(() => _pong.OnPacket(id, packet));
        _node.PhotoReceived += (id, data) => Post(() => _avatars.Receive(id, data));
        _node.GroupPhotoChanged += id => Post(() => _avatars.Forget(id));
        _avatars.GroupChosen += _node.SetGroupPhoto;
        _avatars.MineChanged += () => _ = _node.SetPhotoAsync(_avatars.ForSending());
        _ = _node.SetPhotoAsync(_avatars.ForSending());
        _node.GameReceived += (id, packet) => Post(() => _worlds.OnPacket(id, packet));
        _worlds.Changed += () => { MarkInvites(); if (_gamesOpen) FillGames(); };
        _worlds.InviteArrived += NotifyInvite;
        _worlds.Ready += game => ShowVillage(() => new Rts.VillageForm(_store, _worlds, game));
        _worlds.Failed += reason => Dialogs.Notice(this, reason);
        _node.UnoReceived += (id, packet) => Post(() => _uno.OnPacket(id, packet));
        _uno.Changed += OnUnoChanged;
        _uno.Entered += ShowUno;
        _unoTimer.Tick += (_, _) => _uno.Step();
        _pong.InviteChanged += OnInvite;
        _pong.Note += (id, text) => { if (_chats.TryGetValue(id, out var chat)) chat.WriteNote(text); };
        _node.MessageAdded += (id, m) => Post(() => OnMessage(id, m));
        _node.MessageDelivered += (id, _) => Post(() => { _list.Invalidate(); RefreshList(); if (_chats.TryGetValue(id, out var chat)) chat.RefreshStatus(); });
        _node.Start();
        RefreshList();
        ActiveControl = _list;
        _guardTimer.Start();
    }

    /// <summary>Executa na thread da interface; ignora eventos que chegam durante o encerramento.</summary>
    public void Post(Action action)
    {
        try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); }
        catch (InvalidOperationException) { }
    }

    private int S(int value) => LogicalToDeviceUnits(value);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_list is null || ClientSize.Width < 100 || ClientSize.Height < 200) return;
        int width = ClientSize.Width, height = ClientSize.Height;
        _rail = new Rectangle(0, 0, S(60), height);
        _narrow = width < S(720);
        var side = _narrow ? width - _rail.Width : Math.Clamp((width - _rail.Width) * 38 / 100, S(320), S(430));
        _side = new Rectangle(_rail.Right, 0, side, height);
        _main = _narrow ? _side : new Rectangle(_side.Right + 1, 0, width - _side.Right - 1, height);

        _railChats.SetBounds(S(9), S(12), S(42), S(42));
        _railGames.SetBounds(S(9), S(60), S(42), S(42));
        _railBrowser.SetBounds(S(9), S(108), S(42), S(42));
        _railFace.SetBounds(S(11), height - S(52), S(38), S(38));
        _railSettings.SetBounds(S(9), height - S(102), S(42), S(42));

        _more.SetBounds(_side.Right - S(50), S(12), S(40), S(40));
        _new.SetBounds(_side.Right - S(94), S(12), S(40), S(40));
        _search.SetBounds(_side.X + S(16), S(68), _side.Width - S(32), S(40));
        _filter.SetBounds(_side.X + S(16), S(118), _side.Width - S(32), S(32));
        _footer = new Rectangle(_side.X, height - S(34), _side.Width, S(34));
        _list.SetBounds(_side.X, S(156), _side.Width, _footer.Y - S(156));
        _profile.Bounds = _games.Bounds = _side;

        // Na janela estreita, a conversa cobre a lista.
        var showSide = !_profileOpen && !_gamesOpen && (!_narrow || _open is null);
        foreach (var control in (Control[])[_more, _new, _search, _filter, _list]) control.Visible = showSide;
        var info = _infoOpen ? _main.Width >= S(760) ? S(370) : _main.Width : 0;
        _info.Bounds = new Rectangle(_main.Right - info, 0, info, height);
        foreach (var (id, chat) in _chats)
        {
            chat.Visible = id == _open && info < _main.Width;
            if (id != _open) continue;
            chat.Bounds = new Rectangle(_main.X, 0, info < _main.Width ? _main.Width - info - (info > 0 ? 1 : 0) : _main.Width, height);
            chat.SetNarrow(_narrow);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var rail = new SolidBrush(Theme.Rail);
        using var line = new Pen(Theme.Line);
        g.FillRectangle(rail, _rail);
        g.DrawLine(line, _rail.Right - 1, 0, _rail.Right - 1, _rail.Bottom);
        if (_narrow && _open is not null) return;

        Theme.Write(g, "EzProtec", Theme.Font(S(22), true), new Rectangle(_side.X + S(18), S(8), _new.Left - _side.X - S(20), S(32)), Theme.Accent);
        Theme.Write(g, $"{_store.MyName} · {_address}", Theme.Font(S(12)), new Rectangle(_side.X + S(19), S(38), _new.Left - _side.X - S(22), S(18)), Theme.Muted);
        g.DrawLine(line, _footer.X, _footer.Y, _footer.Right, _footer.Y);
        var link = _update is not null;
        if (link) { using var soft = new SolidBrush(Theme.AccentSoft); g.FillRectangle(soft, _footer.X, _footer.Y + 1, _footer.Width, _footer.Height); }
        var font = Theme.Font(S(12));
        var width = Math.Min(_footer.Width - S(50), Theme.Width(g, _status, font));
        var x = _footer.X + (_footer.Width - width - S(20)) / 2;
        Theme.Glyph(g, link ? Theme.Icons.Update : Theme.Icons.Lock, new RectangleF(x, _footer.Y, S(16), _footer.Height), S(12), link ? Theme.OnAccentSoft : Theme.Muted);
        Theme.Write(g, _status, font, new Rectangle(x + S(20), _footer.Y, width, _footer.Height), link ? Theme.OnAccentSoft : Theme.Muted);
        if (_narrow) return;

        g.DrawLine(line, _side.Right, 0, _side.Right, _side.Bottom);
        if (_open is not null) return;
        using var empty = new SolidBrush(Theme.Rail);
        g.FillRectangle(empty, _main);
        var center = _main.Y + _main.Height / 2 - S(110);
        var circle = new Rectangle(_main.X + (_main.Width - S(120)) / 2, center, S(120), S(120));
        Theme.Fill(g, circle, circle.Width, Theme.AccentSoft);
        Theme.Glyph(g, Theme.Icons.Chats, circle, S(52), Theme.Accent);
        Theme.Write(g, "EzProtec", Theme.Font(S(30)), new Rectangle(_main.X, circle.Bottom + S(20), _main.Width, S(44)), Theme.Text, TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, "Escolha uma conversa ao lado para começar.\nAs mensagens vão direto de um computador para o outro.", Theme.Font(S(14)),
            new Rectangle(_main.X + S(20), circle.Bottom + S(70), _main.Width - S(40), S(50)), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        Theme.Write(g, "Protegidas com criptografia de ponta a ponta", Theme.Font(S(13)), new Rectangle(_main.X, height(), _main.Width, S(30)), Theme.Muted, TextFormatFlags.HorizontalCenter);
        int height() => ClientSize.Height - S(50);
    }

    private bool OnUpdateLink(Point p) => _update is not null && _footer.Contains(p) && (!_narrow || _open is null);

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = OnUpdateLink(e.Location) ? Cursors.Hand : Cursors.Default; }
    protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); if (OnUpdateLink(e.Location)) InstallUpdate(false); }

    protected override bool ProcessCmdKey(ref Message m, Keys key)
    {
        if (key == Keys.Escape && _infoOpen) { ShowInfo(false); return true; }
        if (key == Keys.Escape && _gamesOpen) { ShowGames(false); return true; }
        if (key == Keys.Escape && _profileOpen) { ShowProfile(false); return true; }
        return base.ProcessCmdKey(ref m, key);
    }

    // ---------- Painéis ----------

    private void ShowProfile(bool visible)
    {
        if (visible)
        {
            if (_narrow) CloseChat();
            ShowGames(false);
            FillProfile();
        }
        _profile.Visible = _profileOpen = visible;
        PerformLayout();
        MarkRail();
        if (visible) _profile.Focus();
    }

    private void ShowGames(bool visible)
    {
        if (visible == _gamesOpen) return;
        if (visible)
        {
            if (_narrow) CloseChat();
            ShowProfile(false);
            FillGames();
        }
        _games.Visible = _gamesOpen = visible;
        PerformLayout();
        MarkRail();
        if (visible) _games.Focus();
    }

    private void MarkRail()
    {
        (_railChats.Checked, _railGames.Checked) = (!_profileOpen && !_gamesOpen, _gamesOpen);
        _railChats.Invalidate();
        _railGames.Invalidate();
    }

    private void FillGames() => _games.Show(_store.VillageView, Village?.Fade ?? _store.VillageFade, Village is not null, _worlds.List(Village?.Game),
        [.. _uno.List().Select(i => new Table(i.Id, Uno.UnoText.Title(_store, i.Host), Uno.UnoText.Status(i, _store.Identity.Id), Uno.UnoText.Button(i), i.Joined))],
        [.. _store.Contacts.Where(c => _node.IsOnline(c.Id)).OrderByDescending(c => _pong.HasInvite(c.Id)).ThenByDescending(c => c.Added).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new Rival(c.Id, c.Name, c.PongBest == 0 ? "on-line" : $"{PongForm.Hits(c.PongBest)}, {c.PongWins} x {c.PongLosses}", _pong.HasInvite(c.Id), _pong.IsPlaying(c.Id)))]);

    private void FillProfile()
    {
        _profile.Heading = _store.MyName;
        _profile.Detail = _address;
        _profile.Show(
        [
            new("Seu nome", _store.MyName, Theme.Icons.Edit, () => OnRename(this, EventArgs.Empty)),
            new("Seu PIN", "Pedido sempre que o EzProtec é aberto", Theme.Icons.Lock, () => { if (Dialogs.ChangePin(this, _store)) Dialogs.Notice(this, "PIN alterado."); }),
            new("Só quem tem uma versão com fotos vê a sua.") { Heading = true },
        ]);
    }

    private void ShowInfo(bool visible)
    {
        visible &= _open is not null;
        if (visible) FillInfo();
        _info.Visible = _infoOpen = visible;
        PerformLayout();
        Invalidate();
        if (visible) _info.Focus();
        else if (_open is { } id && _chats.TryGetValue(id, out var chat)) chat.FocusInput();
    }

    private void FillInfo()
    {
        if (_open is not { } id) return;
        _info.PersonId = id;
        var rows = new List<PanelRow>();
        if (_store.FindGroup(id) is { } group)
        {
            var active = _store.IsActive(group);
            _info.Title = "Dados do grupo";
            _info.CanChangePhoto = active;
            _info.Hint = !active ? "" : _avatars.IsLocalOnly(id) ? "Só você vê esta foto. Clique para enviá-la ao grupo." : "Todos do grupo veem a mesma foto.";
            _info.Heading = group.Name;
            _info.Detail = active ? $"Grupo · {group.Members.Length} pessoas" : "Você não participa mais deste grupo.";
            if (IsMine(group)) rows.Add(new("Editar grupo", "Nome e participantes", Theme.Icons.Edit, () => EditGroup(this, id)));
            if (active)
            {
                rows.Add(new($"{group.Members.Length} participantes") { Heading = true });
                foreach (var m in group.Members.OrderBy(m => m.Id != _store.Identity.Id).ThenBy(m => _store.NameOf(m.Id, group), StringComparer.CurrentCultureIgnoreCase))
                {
                    var me = m.Id == _store.Identity.Id;
                    string[] notes = [.. m.Id == group.Owner ? (string[])["criou o grupo"] : [], me ? "você" : _node.IsOnline(m.Id) ? "on-line" : "off-line"];
                    rows.Add(new(_store.NameOf(m.Id, group), string.Join(" · ", notes), Run: me || _store.Find(m.Id) is null ? null : () => OpenChat(m.Id)) { Face = m.Id });
                }
            }
            rows.Add(new("") { Heading = true });
            rows.Add(new("Apagar conversa", Icon: Theme.Icons.Trash, Run: () => ClearChat(id)) { Danger = true });
            rows.Add(new(IsMine(group) ? "Encerrar grupo" : active ? "Sair do grupo" : "Remover da lista", Icon: Theme.Icons.Leave, Run: () => LeaveGroup(group)) { Danger = true });
        }
        else if (_store.Find(id) is { } contact)
        {
            _info.Title = "Dados do contato";
            _info.CanChangePhoto = true;
            _info.Hint = "A foto escolhida aqui aparece só neste computador.";
            _info.Heading = contact.Name;
            _info.Detail = _node.IsOnline(id) ? "on-line" : "off-line";
            rows.Add(new("Código de segurança", contact.Verified ? "Identidade verificada" : "Ainda não verificado. Clique para conferir", Theme.Icons.Shield,
                () => { if (Dialogs.Verify(this, _store, contact)) RefreshContact(id); }));
            rows.Add(new("Jogar pong", contact.PongBest == 0 ? "Convide para uma partida" : $"Recorde: {PongForm.Hits(contact.PongBest)}, você {contact.PongWins} x {contact.PongLosses}",
                Theme.Icons.Game, () => { if (_chats.TryGetValue(id, out var chat)) { ShowInfo(false); chat.RequestPong(); } }));
            if (!contact.Added) rows.Add(new("Adicionar aos contatos", Icon: Theme.Icons.AddPerson, Run: () => { _store.AddContact(id); RefreshContact(id); }));
            rows.Add(new("") { Heading = true });
            rows.Add(new("Apagar conversa", Icon: Theme.Icons.Trash, Run: () => ClearChat(id)) { Danger = true });
            if (contact.Added) rows.Add(new("Remover dos contatos", Icon: Theme.Icons.Leave, Run: () => RemoveContact(contact)) { Danger = true });
        }
        _info.Show(rows);
    }

    // ---------- Lista ----------

    private Contact? Selected => _menuId is { } id ? _store.Find(id) : null;

    private void RefreshContact(string id)
    {
        RefreshList();
        if (_chats.TryGetValue(id, out var chat)) chat.RefreshStatus();
        if (_gamesOpen) FillGames();
        if (_infoOpen) FillInfo(); // em um grupo, pode ser um participante que entrou ou saiu
    }

    private ChatMessage? LastOf(string id)
    {
        if (!_last.TryGetValue(id, out var last)) _last[id] = last = _store.Messages(id).LastOrDefault();
        return last;
    }

    private bool Matches(string name) => _search.Box.Text.Trim() is var text && (text == ""
        || CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    private void RefreshList()
    {
        UpdateHeader();
        // Quem não é contato só aparece enquanto está on-line ou se deixou mensagem não lida.
        var people = _store.Contacts.Select(c => (Contact: c, Online: _node.IsOnline(c.Id)))
            .Where(x => x.Contact.Added || x.Online || x.Contact.Unread > 0).ToList();
        var groups = _store.Groups.Where(g => !g.Left).ToList();

        var chats = people.Where(x => x.Contact.Added && _filter.Current != 2).Select(x => ContactRow(x.Contact, x.Online))
            .Concat(groups.Select(GroupRow))
            .Where(r => Matches(r.Name) && (_filter.Current != 1 || r.Unread > 0))
            .OrderByDescending(r => LastOf(r.Id!)?.Ts ?? 0).ThenByDescending(r => r.Online).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
        var nearby = people.Where(x => !x.Contact.Added && _filter.Current != 2).Select(x => ContactRow(x.Contact, x.Online))
            .Where(r => Matches(r.Name) && (_filter.Current != 1 || r.Unread > 0)).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        List<Row> rows = [.. chats];
        if (nearby.Count > 0) rows.AddRange([new Row(null, "Outras pessoas na rede"), .. nearby]);

        _list.OpenId = _open;
        _list.Empty = _search.Box.Text.Trim() != "" ? "Nenhuma conversa encontrada." : _filter.Current == 1 ? "Nenhuma mensagem não lida."
            : _filter.Current == 2 ? "Você ainda não participa de grupos. Use + para criar um."
            : "Ninguém por aqui ainda.\n\nQuem estiver com o EzProtec aberto na mesma rede aparece aqui.";
        _list.SetRows(rows);
        _tray.Icon = _store.Contacts.Any(c => c.Unread > 0 || _pong.HasInvite(c.Id)) || groups.Any(g => g.Unread > 0) ? _alertIcon : Icon;
    }

    private Row ContactRow(Contact c, bool online) => WithLast(new Row(c.Id, c.Name)
    {
        Online = online, Unread = c.Unread, Verified = c.Verified, Preview = online ? "on-line" : "off-line",
    }, null) is var row && _pong.HasInvite(c.Id) ? row with { Preview = "Quer jogar pong", Icon = Theme.Icons.Game, Delivered = null, Highlight = true } : row;

    private Row GroupRow(Group g)
    {
        var active = _store.IsActive(g);
        return WithLast(new Row(g.Id, g.Name)
        {
            Online = active && g.Members.Any(m => _node.IsOnline(m.Id)), Unread = g.Unread, Preview = active ? $"{g.Members.Length} pessoas" : "Você não participa mais",
        }, g);
    }

    private Row WithLast(Row row, Group? group)
    {
        if (LastOf(row.Id!) is not { } last) return row;
        var time = DateTimeOffset.FromUnixTimeMilliseconds(last.Ts).LocalDateTime;
        var who = group is null || last.Mine ? "" : _store.NameOf(last.From ?? "", group).Split(' ')[0] + ": ";
        var text = last.Uno is not null ? "UNO" : last.File is { } file ? Shelf.IsSticker(file) ? "Figurinha" : Shelf.IsGif(file) ? "GIF" : file.IsImage ? "Foto" : file.Name : last.Text.Length > 200 ? last.Text[..200] : last.Text;
        return row with
        {
            Preview = who + text.ReplaceLineEndings(" "), Delivered = last.Mine ? last.Delivered : null,
            Icon = last.Uno is not null && who == "" ? Theme.Icons.Game : last.File is null || who != "" ? null : Shelf.IsSticker(last.File) ? Theme.Icons.Sticker : last.File.IsImage ? Theme.Icons.Camera : Theme.Icons.File,
            Time = time.Date == DateTime.Today ? time.ToString("HH:mm") : time.Date == DateTime.Today.AddDays(-1) ? "Ontem" : time.ToString("dd/MM/yyyy"),
        };
    }

    private void UpdateHeader()
    {
        var port = _node.TcpPort is 0 or ChatNode.DefaultTcpPort ? "" : $":{_node.TcpPort}";
        var addresses = ChatNode.LocalAddresses().Select(a => a + port).ToArray();
        var address = addresses.Length == 0 ? "sem rede" : string.Join(", ", addresses.Take(2));
        var status = _update is { } update ? $"Atualizar agora para a {update.Version.ToString(3)}"
            : _node.DiscoveryError is not null ? "Busca automática indisponível; conecte por IP"
            : Guard == GuardLevel.Black ? "Protegido (sai preto na captura)" : "Protegido contra captura de tela";
        if (address == _address && status == _status) return;
        (_address, _status) = (address, status);
        Invalidate();
    }

    // ---------- Conversa aberta ----------

    private void OpenChat(string id)
    {
        if (_open != id)
        {
            var info = _infoOpen;
            PutAside();
            _open = id;
            if (!_chats.TryGetValue(id, out var chat))
            {
                _chats[id] = chat = new ChatPane(_store, _node, _avatars, _shelf, _uno, id) { Visible = false };
                chat.ContactEdited += () => RefreshContact(id);
                chat.InfoRequested += () => ShowInfo(!_infoOpen);
                chat.BackRequested += CloseChat;
                chat.MenuRequested += (owner, at) => { _menuId = id; _chatMenu.Show(owner, new Point(owner.Width, at.Y), ToolStripDropDownDirection.BelowLeft); };
                chat.UpdateRequested += () => CheckUpdate(true);
                chat.PongRequested += () => _pong.Request(id);
                chat.VillageRequested += OpenVillage;
                chat.InviteAnswered += accept => _pong.Answer(id, accept);
                Controls.Add(chat);
                PerformLayout();
                chat.LoadHistory();
                chat.ShowInvite(_pong.HasInvite(id));
            }
            if (info) FillInfo();
        }
        if (_narrow) { ShowProfile(false); ShowGames(false); }
        PerformLayout();
        Invalidate();
        _chats[id].FocusInput();
        MarkRead(id);
        RefreshList();
    }

    private void CloseChat()
    {
        if (_open is null) return;
        PutAside();
        _info.Visible = _infoOpen = false;
        PerformLayout();
        Invalidate();
        RefreshList();
        if (_list.Visible) _list.Focus();
    }

    /// <summary>Tira a conversa da frente; só continua na memória se houver algo por terminar nela.</summary>
    private void PutAside()
    {
        if (_open is not { } id) return;
        _open = null;
        if (!_chats.TryGetValue(id, out var chat)) return;
        chat.Visible = false;
        if (!chat.Busy) Discard(id);
    }

    private void Discard(string id)
    {
        if (!_chats.Remove(id, out var chat)) return;
        Controls.Remove(chat);
        BeginInvoke(chat.Dispose); // o pedido pode ter vindo de um botão da própria conversa
    }

    private void MarkRead(string id)
    {
        if (_store.Find(id) is not { Unread: > 0 } && _store.FindGroup(id) is not { Unread: > 0 }) return;
        _store.MarkRead(id);
        RefreshList();
    }

    /// <summary>A conversa está na frente do usuário agora.</summary>
    private bool Watching(string id) => _open == id && ActiveForm == this;

    private void OnMessage(string id, ChatMessage message)
    {
        _last[id] = message;
        if (_chats.TryGetValue(id, out var chat)) chat.Append(message);
        ChatPane.AutoDownload(_store, _node, id, message);
        if (message.Mine) { RefreshList(); return; }
        if (Watching(id)) { MarkRead(id); return; }

        RefreshList();
        if (message.Uno is not null) { NotifyInvite(); return; }
        // Sem nome nem texto: a notificação é do Windows e apareceria numa captura.
        Notify(_store.NotifyTexts.Message is { Length: > 0 } text ? text : ChatStore.DefaultNotifyMessage);
    }

    private void OnInvite(string id, bool pending)
    {
        RefreshList();
        MarkInvites();
        if (_gamesOpen) FillGames();
        if (_chats.TryGetValue(id, out var chat)) chat.ShowInvite(pending);
        if (pending && !Watching(id)) NotifyInvite();
    }

    private void MarkInvites()
    {
        _railGames.Dot = _worlds.HasInvite || _uno.HasInvite || _store.Contacts.Any(c => _pong.HasInvite(c.Id));
        _railGames.Invalidate();
    }

    private void NotifyInvite() => Notify(_store.NotifyTexts.Invite is { Length: > 0 } text ? text : ChatStore.DefaultNotifyInvite);

    // ---------- Ações dos menus ----------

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
        if (IsDisposed) return;
        FillProfile();
        Invalidate();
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

    private void OpenVillage() => OpenVillage(false);

    /// <summary>Volta ao jogo aberto ou ao mundo em que se jogou por último.</summary>
    private void OpenVillage(bool inviting)
    {
        if (Village is { } open) { open.Return(); return; }
        if (_worlds.Last is { } last && !inviting) { OpenWorld(last); return; }
        ShowVillage(() => { var form = new Rts.VillageForm(_store, _worlds); if (inviting) form.InviteWhenShown(); return form; });
    }

    /// <summary>Entra no mundo se alguém já o abriu; senão, abre a cópia daqui. Vazio é a vila só deste computador.</summary>
    private void OpenWorld(string id)
    {
        Village?.Close();
        if (id == "") { ShowVillage(() => new Rts.VillageForm(_store, _worlds)); return; }
        try { _worlds.Enter(id); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Dialogs.Notice(this, "Este mundo não pôde ser aberto agora. Ele não foi alterado.\n\nDetalhe: " + e.Message);
        }
    }

    private void DeleteWorld(string id)
    {
        if (_worlds.List(Village?.Game).Find(r => r.Id == id) is not { Here: false, Live: false } realm) return;
        if (!Dialogs.Confirm(this, $"Apagar o mundo \"{realm.Who}\"? Não dá para desfazer." + (id == "" ? "" : " Os amigos continuam com a cópia deles."), "Apagar")) return;
        // Enquanto a pergunta estava aberta, o mundo pode ter sido aberto.
        if (_worlds.List(Village?.Game).Find(r => r.Id == id) is not { Here: false, Live: false }) return;
        try { _worlds.Delete(id); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Dialogs.Notice(this, "O mundo não pôde ser apagado agora.\n\nDetalhe: " + e.Message); }
        FillGames();
    }

    private void ShowVillage(Func<Rts.VillageForm> make)
    {
        Rts.VillageForm form;
        try { form = make(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Dialogs.Notice(this, "A vila salva está em uso por outro programa. Ela não foi alterada; tente de novo em instantes.\n\nDetalhe: " + e.Message);
            return;
        }
        form.FormClosed += (_, _) => Post(() => { if (_gamesOpen) FillGames(); });
        form.Show();
        if (_gamesOpen) FillGames();
    }

    private static Rts.VillageForm? Village => Application.OpenForms.OfType<Rts.VillageForm>().FirstOrDefault();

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
            _tray.Remove();
            // Fecha o navegador antes, para os dados dele serem cifrados na saída.
            foreach (var form in Application.OpenForms.OfType<BrowserForm>().ToArray()) form.Close();
            foreach (var form in Application.OpenForms.OfType<Uno.UnoForm>().ToArray()) form.CloseNow();
            foreach (var form in Application.OpenForms.OfType<Rts.VillageForm>().ToArray()) form.Close(); // salva a vila
            return;
        }
        e.Cancel = true;
        Hide();
        if (_trayHintShown) return;
        _trayHintShown = Notify("O EzProtec continua aberto aqui. Para encerrar, use Configurações > Sair.");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose(); _tray.Dispose(); _notifyPicture.Dispose(); _guardTimer.Dispose(); _unoTimer.Dispose();
            foreach (var menu in (ContextMenuStrip[])[_systemMenu, _newMenu, _helpMenu, _chatMenu]) menu.Dispose();
        }
        base.Dispose(disposing);
        if (disposing) _avatars.DisposeAll();
    }

    /// <summary>No máximo uma a cada 30 s, seja mensagem ou convite. As do intervalo não aparecem depois: o ponto vermelho no ícone já avisa.</summary>
    /// <returns>Se apareceu.</returns>
    private bool Notify(string text)
    {
        if (!_store.Notifications || Environment.TickCount64 < _nextNotice || !_tray.Notify("EzProtec", text, _notifyPicture)) return false;
        _nextNotice = Environment.TickCount64 + 30_000;
        return true;
    }

    private Bitmap? NotifyPicture() => _store.NotifyIcon is { } data ? Pictures.Decode(data, new Size(256, 256), transparent: true) : null;

    private static Bitmap AppPicture()
    {
        using var icon = new Icon(typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")!, 256, 256);
        return icon.ToBitmap();
    }

    private void ConfigureNotifications()
    {
        using var app = AppPicture();
        using var form = new NotifyForm(_store.Notifications, _store.NotifyTexts, NotifyPicture(), app, (text, picture) =>
        {
            if (!_tray.Notify("EzProtec", text, picture)) Dialogs.Notice(ActiveForm ?? this, "O Windows não mostrou a notificação.");
        });
        if (form.ShowDialog(this) != DialogResult.OK) return;
        _store.Notifications = form.On;
        _store.NotifyTexts = form.Texts;
        if (form.PictureChanged) _store.SetNotifyIcon(form.PicturePng());
        _notifyPicture.Dispose();
        _notifyPicture = NotifyPicture() ?? AppPicture();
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
}
