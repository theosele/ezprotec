using EzProtec.Core;
using EzProtec.Core.Uno;
using EzProtec.UI.Uno;

namespace EzProtec.UI;

/// <summary>Conversa com um contato ou grupo, no lado direito da janela.</summary>
internal sealed partial class ChatPane : UserControl, IThemed
{
    private const int HistoryShown = 500;

    private readonly ChatStore _store;
    private readonly ChatNode _node;
    private readonly Avatars _avatars;
    private readonly Shelf _shelf;
    private readonly UnoLobby _uno;
    private readonly string _id;
    private readonly HashSet<string> _shown = [];

    private readonly MessageView _view;
    private readonly TextBox _input = new HintBox("Digite uma mensagem")
    {
        Multiline = true, AcceptsReturn = true, MaxLength = ChatNode.MaxText, BorderStyle = BorderStyle.None,
        AccessibleName = "Mensagem",
    };
    private readonly IconButton _back = new(Theme.Icons.Back, "Voltar para as conversas") { Visible = false };
    private readonly IconButton _more = new(Theme.Icons.More, "Mais opções");
    private readonly IconButton _attach = new(Theme.Icons.New, "Anexar arquivo") { Under = () => Theme.Composer };
    private readonly IconButton _media = new(Theme.Icons.Sticker, "Emojis, GIFs e figurinhas") { Under = () => Theme.Composer };
    private readonly MediaPanel _panel;
    private readonly IconButton _send = new(Theme.Icons.Send, "Enviar") { Under = () => Theme.Composer, Filled = true };
    private readonly PillButton _play = new() { Text = "Jogar", Primary = true, Visible = false, Under = () => Theme.AccentSoft };
    private readonly PillButton _refuse = new() { Text = "Recusar", Visible = false, Under = () => Theme.AccentSoft };
    private readonly (string Name, string Help, Action Run)[] _commands;

    private string _name = "", _detail = "", _status = "", _warning = "", _invite = "";
    private bool _active = true, _overHeader, _narrow;
    private Rectangle _header, _banner, _composer;

    public event Action? ContactEdited;
    public event Action? InfoRequested;
    public event Action? BackRequested;
    public event Action<Control, Point>? MenuRequested;
    public event Action? UpdateRequested;
    public event Action? PongRequested;
    public event Action? VillageRequested;
    public event Action<bool>? InviteAnswered;

    public ChatPane(ChatStore store, ChatNode node, Avatars avatars, Shelf shelf, UnoLobby uno, string id)
    {
        _store = store;
        _node = node;
        _avatars = avatars;
        _shelf = shelf;
        _uno = uno;
        _id = id;
        _commands =
        [
            ("ajuda", "mostra esta lista", ShowHelp),
            ("recorde", "mostra os recordes do pong", ShowRecords),
            ("conquistadores", "abre o jogo de construir uma vila", () => VillageRequested?.Invoke()),
            ("uno", "convida para uma partida de UNO", RequestUno),
            ("atualizar", "procura uma versão nova do EzProtec", () => UpdateRequested?.Invoke()),
        ];
        if (!IsGroup) _commands =
        [
            .. _commands,
            ("pong", "convida para uma partida de ping-pong", RequestPong),
            ("verificar", "abre o código de segurança", Verify),
        ];
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        _view = new MessageView(avatars, IsGroup);
        _view.OpenPicture += ShowPicture;
        _view.SaveFile += SaveFile;
        _view.KeepPicture += KeepPicture;
        _view.OpenMotion = OpenMotion;
        _view.ReadInvite = m => UnoText.Card(_store, _uno.Find(m.Uno!), m.Mine ? _store.Identity.Id : m.From ?? _id, _store.FindGroup(_id));
        _view.InviteClicked += _uno.Enter;
        _panel = new MediaPanel(shelf) { Visible = false };
        _panel.Chosen += SendMedia;
        _panel.EmojiChosen += InsertEmoji;
        _panel.Closed += () => { ShowPanel(false); FocusInput(); };
        _media.Click += (_, _) => { ShowPanel(!_panel.Visible); if (!_panel.Visible) FocusInput(); };
        _view.MouseDown += (_, _) => ShowPanel(false); // não pelo foco, que volta sozinho ao reativar a janela
        _input.MouseDown += (_, _) => ShowPanel(false);
        _view.SecurityClicked += () => { if (IsGroup) InfoRequested?.Invoke(); else Verify(); };
        _back.Click += (_, _) => BackRequested?.Invoke();
        _more.Click += (_, _) => MenuRequested?.Invoke(_more, new Point(0, _more.Height + 4));
        _attach.Click += (_, _) => PickFiles();
        _send.Click += (_, _) => { SendInput(); _input.Focus(); };
        _play.Click += (_, _) => InviteAnswered?.Invoke(true);
        _refuse.Click += (_, _) => InviteAnswered?.Invoke(false);

        // No lugar do menu do Windows, para seguir as cores do tema.
        var edit = Theme.Menu();
        edit.Items.Add("Desfazer", null, (_, _) => _input.Undo());
        edit.Items.Add("Recortar", null, (_, _) => _input.Cut());
        edit.Items.Add("Copiar", null, (_, _) => _input.Copy());
        edit.Items.Add("Colar", null, (_, _) => { if (!PasteFiles()) _input.Paste(); });
        edit.Items.Add("Selecionar tudo", null, (_, _) => _input.SelectAll());
        _input.ContextMenuStrip = edit;
        _input.TextChanged += (_, _) => { UpdateSend(); PerformLayout(); };
        _input.KeyDown += (_, e) =>
        {
            if (e.KeyData is (Keys.Control | Keys.V) or (Keys.Shift | Keys.Insert) && PasteFiles()) { e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.Escape && _panel.Visible) { e.SuppressKeyPress = true; ShowPanel(false); return; }
            // Enter envia; Shift+Enter quebra a linha.
            if (e.KeyCode != Keys.Enter || e.Shift) return;
            e.SuppressKeyPress = true;
            SendInput();
        };
        Controls.AddRange([_panel, _input, _attach, _media, _send, _view, _back, _more, _play, _refuse]);
        ApplyTheme();
        UpdateSend();
    }

    public void ApplyTheme()
    {
        BackColor = Theme.Surface;
        _input.BackColor = Theme.Composer;
        _input.ForeColor = Theme.Text;
        Theme.Scrollbars(_input);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        AcceptDrops();
    }

    /// <summary>Há texto não enviado ou arquivo a caminho: a conversa não pode ser descartada.</summary>
    public bool Busy => _input.TextLength > 0 || _transfer is not null;
    public bool HasDraft => _input.TextLength > 0;

    /// <summary>Janela estreita: a conversa ocupa tudo e precisa do botão de voltar.</summary>
    public void SetNarrow(bool narrow)
    {
        if (_narrow == narrow) return;
        _narrow = narrow;
        _back.Visible = narrow;
        PerformLayout();
        Invalidate();
    }

    private void ShowPanel(bool visible)
    {
        if (_panel.Visible == visible) return;
        _media.Checked = _panel.Visible = visible;
        _media.Invalidate();
    }

    /// <summary>Põe o emoji onde está o cursor; a tabela continua aberta para escolher mais.</summary>
    private void InsertEmoji(string emoji)
    {
        // Só a digitação respeita o limite da caixa sozinha.
        if (!_input.Enabled || _input.TextLength - _input.SelectionLength + emoji.Length > ChatNode.MaxText) return;
        _input.SelectedText = emoji;
        FocusInput();
    }

    public void FocusInput() { if (_input.Enabled) _input.Focus(); }

    // ---------- Disposição e desenho ----------

    private int S(int value) => LogicalToDeviceUnits(value);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_view is null || Width < 100 || Height < 100) return; // o primeiro cálculo vem ainda durante a construção
        _header = new Rectangle(0, 0, Width, S(64));
        _back.SetBounds(S(8), S(12), S(40), S(40));
        _more.SetBounds(Width - S(54), S(12), S(40), S(40));

        _banner = new Rectangle(0, _header.Bottom, Width, _invite != "" ? S(52) : _warning != "" ? S(36) : 0);
        _play.Visible = _refuse.Visible = _invite != "";
        _play.Font = _refuse.Font = Theme.Font(S(14), true);
        _refuse.SetBounds(Width - S(108), _banner.Y + S(9), S(92), S(34));
        _play.SetBounds(Width - S(204), _banner.Y + S(9), S(88), S(34));

        _input.Font = Theme.Font(S(15));
        var line = TextRenderer.MeasureText("Ág", _input.Font).Height;
        var lines = Math.Clamp(_input.IsHandleCreated ? _input.GetLineFromCharIndex(_input.TextLength) + 1 : 1, 1, 6);
        var text = line * lines + S(2);
        var pill = Math.Max(S(52), text + S(26));
        _composer = new Rectangle(S(14), Height - pill - S(12), Width - S(28), pill);
        _attach.Visible = _media.Visible = _send.Visible = _input.Visible = _active;
        _attach.SetBounds(_composer.X + S(7), _composer.Bottom - S(46), S(40), S(40));
        _media.SetBounds(_composer.X + S(46), _composer.Bottom - S(46), S(40), S(40));
        _send.SetBounds(_composer.Right - S(47), _composer.Bottom - S(46), S(40), S(40));
        _input.SetBounds(_composer.X + S(94), _composer.Y + (pill - text) / 2, _composer.Width - S(154), text);

        var bottom = _composer.Y - (_status == "" ? S(4) : S(28));
        _view.SetBounds(0, _banner.Bottom, Width, Math.Max(0, bottom - _banner.Bottom));
        var height = Math.Min(S(400), _composer.Y - _header.Bottom - S(16));
        _panel.SetBounds(_composer.X, _composer.Y - S(8) - height, Math.Min(S(430), _composer.Width), Math.Max(S(60), height));
        if (!_active) ShowPanel(false);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Surface);
        Theme.PaintWall(g, new Rectangle(0, _view.Bottom, Width, Height - _view.Bottom), 0, S(280));

        // Cabeçalho
        var x = _narrow ? S(52) : S(16);
        if (_overHeader) Theme.Fill(g, new RectangleF(x - S(6), S(6), _more.Left - x, S(52)), S(10), Theme.Hover);
        _avatars.Draw(g, _id, new Rectangle(x, S(12), S(40), S(40)));
        var left = x + S(54);
        var width = _more.Left - left - S(8);
        Theme.Write(g, _name, Theme.Font(S(16), true), new Rectangle(left, S(10), width, S(24)), Theme.Text);
        Theme.Write(g, _detail, Theme.Font(S(13)), new Rectangle(left, S(33), width, S(20)), Theme.Muted);
        using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, 0, _header.Bottom - 1, Width, _header.Bottom - 1);

        if (_banner.Height > 0)
        {
            using (var back = new SolidBrush(_invite != "" ? Theme.AccentSoft : Theme.Mix(Theme.Surface, Theme.Danger, 0.14))) g.FillRectangle(back, _banner);
            var color = _invite != "" ? Theme.OnAccentSoft : Theme.Danger;
            Theme.Glyph(g, _invite != "" ? Theme.Icons.Game : Theme.Icons.Warning, new RectangleF(S(16), _banner.Y, S(30), _banner.Height), S(17), color);
            Theme.Write(g, _invite != "" ? _invite : _warning, Theme.Font(S(14)),
                new Rectangle(S(54), _banner.Y, (_invite != "" ? _play.Left : Width) - S(64), _banner.Height), color);
        }

        // Caixa de mensagem
        Theme.Fill(g, new RectangleF(_composer.X, _composer.Y + 1, _composer.Width, _composer.Height), S(26), Color.FromArgb(28, 0, 0, 0));
        Theme.Fill(g, _composer, S(26), Theme.Composer);
        if (!_active) Theme.Write(g, "Você não participa mais deste grupo.", Theme.Font(S(14)), _composer, Theme.Muted, TextFormatFlags.HorizontalCenter);
        if (_status == "") return;
        var font = Theme.Font(S(12));
        var room = Math.Min(Width - S(40), Theme.Width(g, _status, font) + S(24));
        var tag = new Rectangle((Width - room) / 2, _composer.Y - S(26), room, S(21));
        Theme.Fill(g, tag, S(10), Theme.Notice);
        Theme.Write(g, _status, font, Rectangle.Inflate(tag, -S(8), 0), Theme.OnNotice, TextFormatFlags.HorizontalCenter);
    }

    private bool OnHeader(Point p) => _header.Contains(p) && p.X < _more.Left - S(8);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var over = OnHeader(e.Location);
        Cursor = over || _warning != "" && _invite == "" && _banner.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        if (over != _overHeader) { _overHeader = over; Invalidate(_header); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _overHeader = false; Invalidate(_header); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (OnHeader(e.Location)) InfoRequested?.Invoke();
        else if (_warning != "" && _invite == "" && _banner.Contains(e.Location)) Verify();
        else if (_composer.Contains(e.Location)) FocusInput();
    }

    // ---------- Conversa ----------

    private bool IsGroup => ChatStore.IsGroup(_id);
    private bool CanSend => !IsGroup || _store.FindGroup(_id) is { } group && _store.IsActive(group);

    private void UpdateSend() => _send.Enabled = _input.Text.AsSpan().Trim().Length > 0;

    private void SendInput()
    {
        var text = _input.Text.Trim();
        if (text == "") return;
        if (ChatCommand.Parse(ref text) is { } name)
        {
            var command = Array.Find(_commands, c => c.Name == (name == "vila" ? "conquistadores" : name));
            if (command.Run is null)
            {
                WriteNote($"O comando /{name} não existe. Digite /ajuda para ver a lista, ou comece com // para enviar o texto assim mesmo.");
                return;
            }
            _input.Clear();
            command.Run();
            return;
        }
        if (!CanSend) return;
        _node.Send(_id, text); // se a gravação falhar, o texto continua na caixa
        _input.Clear();
        RefreshStatus();
    }

    private void Verify()
    {
        if (_store.Find(_id) is { } c && Dialogs.Verify(this, _store, c)) ContactEdited?.Invoke();
    }

    private void ShowHelp() => WriteNote("Comandos:\n" + string.Join("\n", _commands.Select(c => $"/{c.Name} - {c.Help}")));

    public void RequestPong()
    {
        if (_node.IsOnline(_id)) PongRequested?.Invoke();
        else WriteNote("Para jogar pong, a pessoa precisa estar on-line.");
    }

    private void RequestUno()
    {
        var group = _store.FindGroup(_id);
        if (!CanSend) return;
        if (group is null ? _node.IsOnline(_id) : group.Members.Any(m => _node.IsOnline(m.Id))) _uno.Create(_id);
        else WriteNote(group is null ? "Para jogar UNO, a pessoa precisa estar on-line." : "Ninguém do grupo está on-line.");
    }

    public void RefreshInvites() => _view.RefreshInvites();

    private void ShowRecords()
    {
        var played = _store.Contacts.Where(c => c.PongBest > 0 || c.PongWins + c.PongLosses > 0)
            .OrderByDescending(c => c.PongBest).ToList();
        WriteNote(played.Count == 0 ? "Ainda não há recordes. Digite /pong para jogar."
            : "Recordes do pong (maior troca de bola):\n" + string.Join("\n", played.Select((c, i) =>
                $"{i + 1}. {c.Name}: {PongForm.Hits(c.PongBest)}, você {c.PongWins} x {c.PongLosses}")));
    }

    public void ShowInvite(bool visible)
    {
        _invite = visible ? $"{_store.Find(_id)?.Name} chamou você para um pong." : "";
        PerformLayout();
        Invalidate();
    }

    /// <summary>Aviso do próprio programa: só aparece aqui e não fica no histórico.</summary>
    public void WriteNote(string text) => _view.AddNote(text);

    public void LoadHistory()
    {
        _shown.Clear();
        _view.Clear();
        _view.AddSecurity(IsGroup
            ? "As mensagens deste grupo são protegidas com criptografia de ponta a ponta. Clique para ver os participantes."
            : "As mensagens são protegidas com criptografia de ponta a ponta. Clique para conferir o código de segurança.");
        var messages = _store.Messages(_id);
        if (messages.Count > HistoryShown) _view.AddNote($"Mostrando as últimas {HistoryShown} mensagens.");
        _view.SuspendArrange();
        try { foreach (var message in messages.TakeLast(HistoryShown)) Add(message); }
        finally { _view.ResumeArrange(); }
        RefreshStatus();
    }

    public void Append(ChatMessage message)
    {
        Add(message);
        RefreshStatus();
    }

    private void Add(ChatMessage message)
    {
        if (!_shown.Add((message.Mine ? ">" : "<") + message.From + message.Id)) return;
        var who = IsGroup && !message.Mine ? _store.NameOf(message.From ?? _id, _store.FindGroup(_id)) : null;
        _view.AddMessage(message, who, message.File is null ? null : PreviewOf(message));
    }

    public void RefreshStatus()
    {
        if (IsGroup) RefreshGroup();
        else if (_store.Find(_id) is { } contact)
        {
            var online = _node.IsOnline(_id);
            _name = contact.Name;
            var sameName = _store.Contacts.Any(c => c.Id != _id && c.Name.Equals(contact.Name, StringComparison.CurrentCultureIgnoreCase));
            _detail = (online ? "on-line" : "off-line") + (contact.Verified ? " · identidade verificada"
                : contact.Added ? " · identidade não verificada" : " · não está nos seus contatos");
            _warning = !contact.Verified && sameName ? "Atenção: há outra pessoa com este nome. Clique para verificar." : "";
            ShowWaiting(online ? "" : " (vai quando a pessoa entrar)");
        }
        PerformLayout();
        Invalidate();
        _view.Invalidate();
    }

    private void RefreshGroup()
    {
        if (_store.FindGroup(_id) is not { } group) return;
        _active = _store.IsActive(group);
        _input.Enabled = _active;
        _name = group.Name;
        var others = group.Members.Where(m => m.Id != _store.Identity.Id).Select(m => _store.NameOf(m.Id, group)).ToArray();
        _detail = !_active ? "Você não participa mais deste grupo."
            : others.Length == 0 ? "Só você" : string.Join(", ", others.Take(6)) + (others.Length > 6 ? $" e mais {others.Length - 6}" : "") + ", você";
        ShowWaiting(" (vai quando as pessoas entrarem)");
    }

    private void ShowWaiting(string hint)
    {
        var waiting = _store.CountWaiting(_id);
        _status = _transfer ?? (waiting == 0 ? ""
            : (waiting == 1 ? "1 mensagem aguardando entrega" : $"{waiting} mensagens aguardando entrega") + hint);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _input.ContextMenuStrip?.Dispose();
        base.Dispose(disposing);
    }
}
