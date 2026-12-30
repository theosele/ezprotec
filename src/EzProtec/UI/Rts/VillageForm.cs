using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using EzProtec.Core;
using EzProtec.Core.Rts;
using EzProtec.Security;

namespace EzProtec.UI.Rts;

/// <summary>
/// Jogo de vila. Em janela ou tela cheia, com o chão desenhado; no Overlay, sem borda e com o print alinhado ao monitor, a vila parece estar em cima das janelas. Liga o mundo à tela: traduz cliques em <see cref="RtsCommand"/>, dá os passos da simulação
/// e decide quando vale a pena desenhar.
/// </summary>
internal sealed class VillageForm : GuardedForm
{
    private const int SaveEverySeconds = 60, NoteSeconds = 6;

    private readonly ChatStore _store;
    private readonly MapView _map = new();
    private readonly ResourceBar _bar = new();
    private readonly VillagePanel _panel = new();
    private readonly Minimap _minimap = new();
    private readonly TechTree _tree = new() { Visible = false };
    private readonly RealmMap _realm = new() { Visible = false };
    private readonly ColonistList _people = new() { Visible = false };
    private readonly TripPanel _trip = new() { Visible = false };
    private readonly TradePanel _trade = new() { Visible = false };
    private readonly AlertList _alerts = new() { Visible = false };
    private readonly PanelArrow _arrow = new();
    private readonly SkyPanel _sky = new();
    private readonly GoalCard _goals = new() { Visible = false };
    private readonly TipBalloon _tip = new() { Visible = false };
    private double _tipUntil;
    private int _tipsSeen;
    private Replant _replant; // das próximas áreas de derrubada
    private readonly ContextMenuStrip _menu = Theme.Menu();
    private readonly List<(double Until, Warning What)> _news = [];
    private AreaLevel _level; // das próximas áreas
    private bool _folded;
    private float _shown = 1; // quanto da barra de baixo está à mostra, de 0 a 1
    /// <summary>Recolhida, a barra volta enquanto houver uma construção, um animal ou uma área escolhida.</summary>
    private bool PanelOut => !_folded || _map.SelectedBuilding != 0 || _map.SelectedAnimal != 0 || _map.SelectedArea != 0;
    private readonly LetterList _letters = new() { Visible = false };
    private readonly List<Letter> _mail = [];
    private readonly SoilTip _soil = new() { Visible = false };
    private readonly ItemList _items = new() { Visible = false };
    private int _itemsOf = -1;
    private bool _onMap;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly HashSet<Keys> _held = [];
    private Rectangle _screen = Screen.FromPoint(Cursor.Position).Bounds;
    private bool _following;
    private GameView _view;
    private int _fade; // a do Modo Overlay
    public int Fade => _fade;

    private readonly VillageLobby _lobby;
    private SharedGame _game = null!;
    private Planet _planet = null!;
    private World _world = null!; // a região na tela
    private (int X, int Y) _destination;
    private bool _fresh;
    private int _me;
    private double _last, _lastSave, _noteUntil;
    private string _note = "";
    private bool _paused, _moved = true, _saveFailed;
    private int _quiet, _lastIdle;

    private static readonly string[] Tabs = ["Construções", "Ações", "Áreas", "Colonos", "Pesquisa", "Fé", "Mundo"];
    private const int ZoneTab = 2, PeopleTab = 3, ResearchTab = 4, FaithTab = 5, WorldTab = 6;
    private static readonly string[] LensNames = ["", "Solo", "Minérios", "Peixes", "Áreas"];
    private static readonly string[] ReplantNames = ["Sempre", "Quando todas caírem", "Nunca"]; // na ordem de Replant
    private static readonly string[] LevelNames = ["Preferida", "Importante", "Exclusiva"]; // na ordem de AreaLevel
    private static readonly GameIcon[] TradeIcons = [GameIcon.Build, GameIcon.Grow, GameIcon.Food, GameIcon.Fish, GameIcon.Chop, GameIcon.Mine, GameIcon.Study, GameIcon.Cow, GameIcon.Bow, GameIcon.Shield];
    private static readonly string[] LensHelp =
    [
        "", "Verde: fértil. Oliva: comum.\nAmarelo: areia. Roxo: rocha.",
        "Laranja: metal. Cinza: pedra.", "Amarelo: cardumes. Azul-escuro: água funda.",
        "",
    ];
    private static readonly string[] Groups = ["", "Moradia", "Produção", "Armazenamento", "Conhecimento", "Água", "Fé", "Animais", "Conforto", "Defesa"]; // na ordem de BuildingGroup
    private int _tab;
    private BuildingGroup _group;
    private string _page = ""; // da aba Fé: Doutrinas, Religião ou o milagre que pede uma escolha
    private Miracle _giving;
    private int _choice;
    private readonly Dictionary<BuildingKind, Bitmap> _pictures = [];
    private readonly Bitmap[] _icons = [.. Enum.GetValues<GameIcon>().Select(GameIcons.Draw)];

    /// <param name="game">Uma partida já aberta com amigos; null abre a vila deste computador.</param>
    public VillageForm(ChatStore store, VillageLobby lobby, SharedGame? game = null)
    {
        (_store, _lobby) = (store, lobby);
        Text = "EzProtec - Conquistadores";
        StartPosition = FormStartPosition.Manual;
        _view = store.VillageView;
        _fade = Math.Clamp(store.VillageFade, 0, MapView.MaxFade);
        BackColor = Color.Black;
        KeyPreview = true;
        Control[] layers = [_soil, _items, _trip, _trade, _bar, _arrow, _panel, _sky, _minimap, _tree, _realm, _people, _tip, _goals, _alerts, _letters, _map]; // os avisos embaixo dos painéis e o mapa por último
        Controls.AddRange(layers);
        // O Windows põe em outra camada quem estava escondido e aparece pela primeira vez.
        foreach (var layer in layers)
            layer.VisibleChanged += (_, _) => { for (var i = 0; i < layers.Length; i++) if (Controls.GetChildIndex(layers[i], false) != i) Controls.SetChildIndex(layers[i], i); };

        _tipsSeen = store.VillageTips;
        PlaceWindow();
        _map.SelectionChanged += () => { if (_world.FindArea(_map.SelectedArea) is { } area) _level = area.Level; _moved = true; ShowPanels(); };
        _map.Commanded += OnCommand;
        _map.AnimalCommanded += OnAnimal;
        _map.FoeCommanded += foe => Attack(SelectedIds, foe.Id, foe.Owner, WarAim.Kill);
        _map.FormationDrawn += (from, to) => Do(new RtsCommand(CommandKind.Form, SelectedIds, from.X, from.Y, X2: to.X, Y2: to.Y));
        _map.Placed += OnPlaced;
        _map.DemolishChosen += b => { if (b.Owner == _me && b.Kind is not (BuildingKind.Center or BuildingKind.Camp)) Demolish(b); else Tell("Essa construção não pode ser demolida."); };
        _panel.TabChosen += OpenTab;
        _map.ZoneDrawn += (kind, from, to) => Do(new RtsCommand(CommandKind.Zone, X: from.X, Y: from.Y, Arg: (int)kind, X2: to.X, Y2: to.Y, Level: _level, Replant: _replant));
        _panel.BackChosen += () => { _group = BuildingGroup.None; _page = ""; _map.DropTool(); ShowPanels(); };
        _map.MiracleAimed += (miracle, x, y, who) => Cast(miracle, x, y, who?.Id ?? 0);
        _map.MouseMove += (_, _) => _moved |= _map.HasTool || MouseButtons != MouseButtons.None;
        _map.MouseMove += (_, _) => { _onMap = true; ShowSoil(); };
        _map.MouseLeave += (_, _) => { _onMap = false; ShowSoil(); };
        _bar.ResourceHovered += (resource, x) => { _itemsOf = resource; _items.Location = new Point(_bar.Left + x, _bar.Bottom + LogicalToDeviceUnits(2)); ShowItems(); };
        _minimap.Chosen += (x, y) => { _map.LookAt(x, y); _moved = true; };
        _timer.Tick += (_, _) => Beat();
        _bar.CloseRequested += Close;
        _bar.FadeChosen += SetFade;
        _bar.ModeRequested += () => SetView(_view == GameView.Window ? GameView.Full : GameView.Window);
        _sky.IdleRequested += NextIdle;
        _goals.Dismissed += () => Do(new RtsCommand(CommandKind.SkipGoals));
        _alerts.SizeChanged += (_, _) => PlaceSides();
        _tip.SizeChanged += (_, _) => PlaceSides();
        _tip.VisibleChanged += (_, _) => PlaceSides();
        _goals.VisibleChanged += (_, _) => PlaceSides();
        _letters.SizeChanged += (_, _) => PlaceSides();
        _letters.Opened += Open;
        _letters.Dismissed += letter => { _mail.Remove(letter); ShowPanels(); };
        _letters.ResearchRequested += () => OpenTab(ResearchTab);
        _arrow.Click += (_, _) => ToggleFold();
        _alerts.Chosen += LookAt;
        _sky.LensRequested += ChooseLens;
        _trip.Closed += () => { _trip.Visible = false; ShowPanels(); };
        _trip.Viewed += () => { var (x, y) = _destination; OpenTab(0); View(x, y); };
        _trip.Started += Travel;
        _trade.Closed += () => { _trade.Visible = false; ShowPanels(); };
        _trade.Proposed += (with, goods) => Do(new RtsCommand(CommandKind.Offer, Arg: with, Cargo: goods));
        _trade.Answered += (offer, yes) => { _trade.Visible = false; Do(new RtsCommand(CommandKind.Answer, X: yes ? 1 : -1, Arg: offer)); };
        _tree.Chosen += Study;
        _panel.TitleChosen += Rename;
        _people.Chosen += GoTo;
        _people.FilterChanged += ShowPanels;
        _bar.Under = _sky.Under = _goals.Under = _tip.Under = _trip.Under = _trade.Under = _letters.Under = _alerts.Under = _arrow.Under = _panel.Under = _minimap.Under = _tree.Under = _realm.Under = _people.Under = _soil.Under = _items.Under = _map;
        _realm.Chosen += (x, y) =>
        {
            _destination = (x, y);
            _trip.Visible = false;
            if ((x, y) != (_world.RegionX, _world.RegionY)) _trip.Open(_world, _me, _destination, _map.Selected);
            ShowPanels();
        };
        _map.BackgroundChanged += RepaintPanels;
        _menu.Closing += (_, e) => { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && ModifierKeys.HasFlag(Keys.Shift)) e.Cancel = true; };
        Tell("F1: ajuda");
        Attach(game ?? _lobby.Host(LoadPlanet()));
    }

    // ---------- Mundo ----------

    /// <summary>Lança o erro se o arquivo não puder ser lido agora: ele está bom, só ocupado, e não deve ser trocado por uma vila nova.</summary>
    private Planet LoadPlanet()
    {
        try
        {
            if (ReadVillage() is { } data) return Planet.Load(data);
            _fresh = true;
        }
        catch (Exception e) when (e is InvalidDataException or CryptographicException)
        {
            // Guarda o arquivo ruim em vez de gravar por cima dele.
            _store.SetVillageAside();
            Tell("A vila salva não pôde ser aberta. Uma nova foi criada, e a antiga ficou guardada.");
        }
        return new Planet((uint)Random.Shared.NextInt64(uint.MaxValue), WorldKind.Normal);
    }

    private byte[]? ReadVillage()
    {
        for (var attempt = 1; ; attempt++)
            try { return _store.LoadVillage(); }
            catch (Exception e) when (attempt < 4 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(150); }
    }

    private void Attach(SharedGame game)
    {
        _news.Clear();
        _mail.Clear();
        _game = game;
        game.Replaced += OnReplaced;
        game.RosterChanged += () => { ShareScreen(); _moved = true; };
        game.Note += News;
        game.Refused += key => News($"{_store.NameOf(key)} recusou o convite.");
        game.Answered += (command, problem) => { if (problem is not null) Tell(problem); else if (LessonOf(command) is { } lesson) Teach(lesson); _moved = true; };
        game.PictureChanged += key =>
        {
            _picturesOf.Remove(key, out var old);
            if (_backOf == key) _backOf = null;
            ShowBackground();
            old?.Dispose();
        };
        game.Ended += reason => BeginInvoke(() => { Dialogs.Notice(this, reason); Close(); });
        var planet = _planet = game.Planet!;
        ShareScreen();
        var (x, y) = planet.HomeOf(_store.Identity.Id)!.Value;
        View(x, y);
        // Se a vila ficou vazia, mostra onde há gente.
        if (_world.Units.Count == 0 && planet.Live.FirstOrDefault(w => WhyNotView(w.RegionX, w.RegionY) is null) is { } busy) View(busy.RegionX, busy.RegionY);
    }

    /// <summary>O mundo foi relido, igual ou quase: continua mostrando o mesmo lugar, com os mesmos escolhidos.</summary>
    private void OnReplaced()
    {
        _planet = _game.Planet!;
        var (x, y) = (_world.RegionX, _world.RegionY);
        if (WhyNotView(x, y) is not null) { (x, y) = _planet.HomeOf(_store.Identity.Id)!.Value; View(x, y); return; }
        _planet.Viewed = (x, y);
        Show(_planet.Region(x, y));
    }

    private void Show(World world)
    {
        _world = world;
        _me = IndexIn(world);
        (_map.World, _map.Me, _map.Colors) = (world, _me, [.. world.Players.Select(p => _planet.NumberOf(p.Key))]);
        _moved = true;
    }

    private int IndexIn(World world) => world.Players.FindIndex(p => p.Key == _store.Identity.Id);

    /// <returns>Null se dá para ver a região: a da vila ou onde há alguém dela.</returns>
    private string? WhyNotView(int x, int y) => _planet.HomeOf(_store.Identity.Id) == (x, y) || _planet.Live.Any(w => (w.RegionX, w.RegionY) == (x, y) && w.Units.Exists(u => u.Owner == IndexIn(w))) ? null : "Você não tem ninguém nessa região.";

    /// <summary>Passa a mostrar outra região; as demais com gente continuam andando.</summary>
    private void View(int x, int y)
    {
        _planet.Viewed = _destination = (x, y);
        Show(_planet.Region(x, y));
        ShowBackground();
        _map.SelectedAnimal = _map.SelectedArea = 0;
        _map.Selected.Clear();
        _map.SelectedBuilding = 0;
        _map.StartPlacing(null);
        GoHome();
    }

    private void Save()
    {
        _lastSave = _clock.Elapsed.TotalSeconds;
        try { _lobby.Save(_game); _saveFailed = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!_saveFailed) Tell("Não foi possível salvar a vila: " + e.Message);
            _saveFailed = true;
        }
    }

    private void NewWorld()
    {
        // Um mundo com amigos fica guardado; o novo só ocupa o lugar da vila que é só deste computador.
        var lost = !_fresh && (!_lobby.IsForFriends(_planet) || _lobby.HasSolo);
        if (Dialogs.NewVillage(this, lost ? "Começar um mundo novo apaga a sua vila só deste PC e tudo o que há nas outras regiões dela. Não é possível desfazer.\n\n" : "") is not { } chosen) return;
        if (_lobby.IsForFriends(_planet)) Save();
        _game.Leave();
        Attach(_lobby.Host(new Planet(chosen.Seed, chosen.Kind, chosen.Level, chosen.End)));
        Save();
        _moved = true;
    }

    private void Do(RtsCommand command)
    {
        if (_game.Do(_world, command) is { } problem) Tell(problem);
        else if (!_game.IsShared && LessonOf(command) is { } lesson) Teach(lesson);
        _moved = true;
        ShowPanels();
    }

    private static Lesson? LessonOf(RtsCommand c) => c.Kind switch
    {
        CommandKind.Employ when c.X > 0 && c.Arg >= 0 => Lesson.Job,
        CommandKind.Zone when c.Arg == (int)ZoneKind.Chop => Lesson.Chop,
        CommandKind.Zone when c.Arg is (int)ZoneKind.Grow or (int)ZoneKind.Fruit or (int)ZoneKind.Fish or (int)ZoneKind.Mine or (int)ZoneKind.Guard => Lesson.Area,
        CommandKind.Place => (BuildingKind)c.Arg switch { BuildingKind.Hut or BuildingKind.House => Lesson.House, BuildingKind.Shrine => Lesson.Faith, _ => Lesson.Build },
        CommandKind.Research => Lesson.Research,
        _ => null,
    };

    /// <summary>Explica uma coisa só na primeira vez, e uma por vez.</summary>
    private void Teach(Lesson lesson)
    {
        if ((_tipsSeen >> (int)lesson & 1) != 0 || _tip.Visible) return;
        _tipsSeen |= 1 << (int)lesson;
        _tipUntil = _clock.Elapsed.TotalSeconds + 10;
        _tip.Show(lesson);
        try { _store.VillageTips = _tipsSeen; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* só uma preferência */ }
    }

    /// <summary>O que acabou de acontecer e merece uma explicação.</summary>
    private void NoticeEvents(Player me)
    {
        if (_tip.Visible) { if (_clock.Elapsed.TotalSeconds > _tipUntil) _tip.Visible = false; return; }
        if (me.Guest is not null) Teach(Lesson.Guest);
        else if (_world.Animals.Exists(a => a is { Human: true, Dead: false })) Teach(Lesson.Raid);
        else if (_world.Units.Exists(u => u.Owner == _me && u.Gushing)) Teach(Lesson.Blood);
        else if (_world.Animals.Exists(a => a is { Kind: AnimalKind.Jaguar, Dead: false, Warned: true, Prey: not 0 })) Teach(Lesson.Jaguar);
        else if (_world.IsNight) Teach(Lesson.Night);
        else if (Enumerable.Range(0, Rules.ResourceNames.Length).Any(i => _world.IsFull(_me, (Resource)i))) Teach(Lesson.Full);
    }

    private void Tell(string text) { _note = text; _noteUntil = _clock.Elapsed.TotalSeconds + NoteSeconds; }

    // ---------- Fundo ----------

    /// <summary>Print do monitor onde o jogo está. As janelas do EzProtec não saem nele, por causa da proteção contra captura.</summary>
    private Bitmap? TakePicture()
    {
        var picture = new Bitmap(_screen.Width, _screen.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        try
        {
            using var g = Graphics.FromImage(picture);
            g.CopyFromScreen(_screen.Location, Point.Empty, _screen.Size);
            return picture;
        }
        catch (Win32Exception) { picture.Dispose(); return null; } // tela bloqueada
    }

    // Prints já decodificados dos amigos; null se a imagem não presta.
    private readonly Dictionary<string, Bitmap?> _picturesOf = [];
    private string? _backOf = ""; // de quem é o fundo na tela; vazio para o daqui
    private Bitmap? _shot;
    private bool _shared; // a imagem de agora já foi oferecida aos amigos

    private void NewPicture()
    {
        var old = _shot;
        _shot = _view == GameView.Overlay ? TakePicture() : null;
        _shared = false;
        _backOf = null;
        ShowBackground();
        old?.Dispose();
        ShareScreen();
    }

    /// <summary>Na região de um amigo, o fundo é a tela dele; nas outras, a daqui.</summary>
    private void ShowBackground()
    {
        var owner = _planet?.OwnerOf(_world.RegionX, _world.RegionY) is { } key && key != _store.Identity.Id && _view == GameView.Overlay && PictureOf(key) is not null ? key : "";
        if (owner == _backOf) return;
        _backOf = owner;
        _map.SetBackground(owner == "" ? _shot : PictureOf(owner));
        _moved = true;
        RepaintPanels();
    }

    private Bitmap? PictureOf(string key)
    {
        if (_picturesOf.TryGetValue(key, out var have)) return have;
        if (_game.PictureOf(key) is not { } data) return null;
        return _picturesOf[key] = Pictures.Decode(new MemoryStream(data, 0, data.Length, false, true), new Size(MaxShared, MaxShared), 16_000_000);
    }

    private const int MaxShared = 1920;

    /// <summary>O print vai só para quem está na partida, e nunca para o disco.</summary>
    private void ShareScreen()
    {
        if (_game is not { IsShared: true } || _shared) return;
        _shared = true;
        if (_shot is null) { _game.ShowPicture([]); return; }
        var scale = Math.Min(1, (double)MaxShared / Math.Max(_shot.Width, _shot.Height));
        using var small = new Bitmap((int)(_shot.Width * scale), (int)(_shot.Height * scale), System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(small)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(_shot, 0, 0, small.Width, small.Height); }
        using var data = new MemoryStream();
        small.Save(data, System.Drawing.Imaging.ImageFormat.Jpeg);
        _game.ShowPicture(data.ToArray());
    }

    private void ToggleFull() => SetView(_view == GameView.Full ? GameView.Window : GameView.Full);

    public void SetView(GameView view)
    {
        if (view == _view) return;
        _screen = Screen.FromControl(this).Bounds;
        _view = view;
        _following = true; // a troca mexe na janela várias vezes; não é o Windows mudando de tela
        PlaceWindow();
        _following = false;
        try { _store.VillageView = view; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* só uma preferência */ }
        Tell(view switch { GameView.Window => "Janela", GameView.Full => "Tela cheia", _ => "Overlay" });
        _moved = true;
        ShowPanels();
        RepaintPanels();
    }

    /// <summary>Borda, lugar e fundo do modo escolhido.</summary>
    private void PlaceWindow()
    {
        if (_view == GameView.Window)
        {
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.Sizable;
            var area = Screen.FromRectangle(_screen).WorkingArea;
            MinimumSize = new Size(Math.Min(area.Width, LogicalToDeviceUnits(1180)), Math.Min(area.Height, LogicalToDeviceUnits(620)));
            var size = new Size(Math.Min(area.Width * 9 / 10, LogicalToDeviceUnits(1360)), Math.Min(area.Height * 9 / 10, LogicalToDeviceUnits(860)));
            Bounds = new Rectangle(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);
        }
        else
        {
            WindowState = FormWindowState.Normal;
            MinimumSize = Size.Empty;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = _screen;
        }
        _bar.View = _view;
        _map.Solid = _view != GameView.Overlay;
        _map.Fade = _map.Solid ? 0 : _fade;
        NewPicture();
    }

    public void SetFade(int percent)
    {
        percent = Math.Clamp(percent, 0, MapView.MaxFade);
        if (_view != GameView.Overlay) { Tell("Só no Overlay (F9)."); return; }
        if (percent == _fade) return;
        _fade = _map.Fade = percent;
        _moved = true;
        RepaintPanels();
    }

    private void RepaintPanels() { _bar.Invalidate(); _panel.Invalidate(); _minimap.Invalidate(); _tree.Invalidate(); _people.Invalidate(); _soil.Invalidate(); _items.Invalidate(); _trip.Invalidate(); _trade.Invalidate(); _alerts.Invalidate(); _letters.Invalidate(); _arrow.Invalidate(); _sky.Invalidate(); _goals.Invalidate(); _tip.Invalidate(); }

    /// <summary>O Windows (Win+Shift+seta, escala, resolução) ou o F6 mudou a janela: ocupa a tela nova e usa o print dela.</summary>
    private void FollowScreen()
    {
        if (_view == GameView.Window || _following || !_timer.Enabled || IsDisposed) return;
        _following = true;
        // Depois da mudança terminar; no meio dela o tamanho ainda é o antigo.
        BeginInvoke(() =>
        {
            _following = false;
            if (IsDisposed || _view == GameView.Window) return;
            var screen = Screen.FromControl(this).Bounds;
            var changed = screen != _screen;
            _screen = screen;
            if (Bounds != screen) Bounds = screen;
            if (changed && _view == GameView.Overlay) NewPicture();
            _moved = true;
        });
    }

    private void NextScreen()
    {
        if (_view == GameView.Window) { Tell("Arraste a janela para a outra tela."); return; }
        var all = Screen.AllScreens;
        if (all.Length < 2) { Tell("Só há uma tela."); return; }
        Bounds = all[(Array.FindIndex(all, s => s.Bounds == _screen) + 1) % all.Length].Bounds;
    }

    protected override void OnMove(EventArgs e) { base.OnMove(e); if (_timer is not null) FollowScreen(); }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        const int WM_DISPLAYCHANGE = 0x7E, WM_DPICHANGED = 0x2E0;
        if (m.Msg is WM_DISPLAYCHANGE or WM_DPICHANGED) FollowScreen();
    }

    // ---------- Ritmo ----------

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Frame(this); }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _following = true;
        PlaceWindow(); // de novo: o ajuste de escala do Windows pode ter mudado o tamanho
        _following = false;
        _map.Zoom = Math.Max(1, (int)Math.Round(DeviceDpi / 96.0));
        GoHome();
        ShowPanels();
        _last = _clock.Elapsed.TotalSeconds;
        _timer.Start();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_fresh)
        {
            _paused = true;
            NewWorld(); // cancelar fica com um mundo normal sorteado
            _fresh = _paused = false;
            _last = _clock.Elapsed.TotalSeconds;
        }
        if (_inviting) { _inviting = false; InviteFriends(); }
    }

    private bool _inviting = false;
    public void InviteWhenShown() => _inviting = true;
    public SharedGame Game => _game;

    public void InviteFriends()
    {
        var room = World.MaxPlayers - _planet.Homes.Count - _planet.Invited.Count;
        if (room <= 0) { Tell($"O mundo já tem os {World.MaxPlayers} jogadores."); return; }
        var people = _lobby.Friends().Where(p => !_planet.Admits(p.Id)).ToArray();
        if (people.Length == 0) { Dialogs.Notice(this, "Não há mais ninguém on-line para convidar."); return; }
        var before = _paused;
        _paused = true;
        if (Dialogs.PickFriends(this, people, room) is { } chosen)
        {
            if (!_lobby.IsForFriends(_planet)) Save(); // para o arquivo dela ser reconhecido quando o mundo mudar de lugar
            foreach (var key in chosen) _game.Invite(key);
            Save();
            Tell(chosen.Length == 1 ? "Convite enviado." : "Convites enviados.");
        }
        _paused = before;
        _held.Clear();
        _last = _clock.Elapsed.TotalSeconds;
        ShowPanels();
    }

    private void Beat()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var passed = Math.Min(now - _last, 0.5); // depois de uma pausa longa do computador, não tenta recuperar tudo
        _last = now;
        var active = ActiveForm == this;
        if (active) MoveCamera((float)passed);
        if (_shown != (PanelOut ? 1 : 0))
        {
            _shown = Math.Clamp(_shown + (PanelOut ? 1 : -1) * (float)passed / 0.18f, 0, 1);
            PlacePanels();
        }

        // Minimizado, só para no tempo se não houver ninguém jogando junto.
        var still = (_paused || !Visible) && !_game.IsShared;
        var ticked = _game.Step(passed, still);
        if (IsDisposed || _game.Role == GameRole.Over) return;
        if (ticked && now - _lastSave > SaveEverySeconds) Save();
        if (!Visible && !_game.IsShared && !_lobby.IsForFriends(_planet)) { _timer.Stop(); return; }
        if (ticked)
        {
            foreach (var world in _planet.Live)
            {
                foreach (var n in world.Notices)
                {
                    if (n.Player != IndexIn(world)) continue;
                    var text = world == _world ? n.Text : $"{world.Info.Name}: {n.Text}";
                    if (n.Kind == NewsKind.Passing) News(text); else Keep(n.Kind, text, n.Tile < 0 ? null : (world.RegionX, world.RegionY), n.Tile);
                }
                world.Notices.Clear();
            }
            foreach (var (key, text, region) in _planet.Notices)
                if (key != _store.Identity.Id) continue; else if (region is null) News(text); else Keep(NewsKind.Good, text, region, -1);
            _planet.Notices.Clear();
        }
        if (!Visible) return;
        if (ticked && _planet.Time % 3 == 0) ShowPanels(); // cliques e teclas já atualizam na hora
        else if (_moved) _minimap.Show(_world, _map.Visible01, _map.ShownLens);
        if (Guard == GuardLevel.None) return;

        // Com alguém andando, desenha sempre; com tudo parado, só para o fogo mexer.
        // Sem o foco, um quadro por passo basta: o jogo está ao lado enquanto a pessoa faz outra coisa.
        _quiet++;
        var walking = !still && (_map.Lively || _world.Units.Exists(u => u.Walking));
        if (!(_moved || (active ? walking || (ticked && _quiet >= 3) : ticked))) return;
        _moved = false;
        _quiet = 0;
        _map.Render(still ? 0 : _game.Between);
        // O mapa aparece atrás destes.
        if (_alerts.Visible) _alerts.Invalidate();
        if (_letters.Visible) _letters.Invalidate();
    }

    private void MoveCamera(float seconds)
    {
        bool Held(params Keys[] keys) => keys.Any(_held.Contains);
        int dx = 0, dy = 0;
        if (Held(Keys.Left, Keys.A)) dx--;
        if (Held(Keys.Right, Keys.D)) dx++;
        if (Held(Keys.Up, Keys.W)) dy--;
        if (Held(Keys.Down, Keys.S)) dy++;
        // Encostar o mouse na borda também anda, mas não durante uma seleção que saiu da janela.
        var mouse = PointToClient(Cursor.Position);
        if (ClientRectangle.Contains(mouse) && MouseButtons == MouseButtons.None)
        {
            const int edge = 4;
            if (mouse.X < edge) dx--;
            if (mouse.X >= ClientSize.Width - edge) dx++;
            if (mouse.Y < edge) dy--;
            if (mouse.Y >= ClientSize.Height - edge) dy++;
        }
        if ((dx | dy) == 0) return;
        var step = LogicalToDeviceUnits(900) * Math.Min(seconds, 0.1f);
        _map.Pan(Math.Sign(dx) * step, Math.Sign(dy) * step);
        _moved = true;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_map is null) return;
        int gap = LogicalToDeviceUnits(10), width = ClientSize.Width, height = ClientSize.Height, bar = Math.Min(width, LogicalToDeviceUnits(1360));
        _map.SetBounds(0, 0, width, height);
        _bar.SetBounds((width - bar) / 2, 0, bar, LogicalToDeviceUnits(36));
        _bar.Crowded = _sky.Compact = width < LogicalToDeviceUnits(1280);
        _minimap.SetBounds(gap, height - Side - gap, Side, Side);
        _sky.SetBounds(_minimap.Right + LogicalToDeviceUnits(4), _minimap.Top + (Side - _sky.Tall) / 2, LogicalToDeviceUnits(_sky.Compact ? 76 : 84), _sky.Tall);
        PlacePanels();
        _goals.Size = new Size(LogicalToDeviceUnits(270), LogicalToDeviceUnits(66));
        _tip.Width = _goals.Width;
        _alerts.Width = _letters.Width = Math.Min(LogicalToDeviceUnits(400), width * 2 / 5);
        PlaceSides();
        _moved = true;
    }

    private int Side => LogicalToDeviceUnits(164);

    /// <summary>A barra de baixo e o que abre em cima dela. É o que se move quando ela desliza.</summary>
    private void PlacePanels()
    {
        int gap = LogicalToDeviceUnits(10), width = ClientSize.Width, height = ClientSize.Height, left = _sky.Right + gap;
        int panel = Math.Min(width - left - gap, LogicalToDeviceUnits(1120)), arrow = LogicalToDeviceUnits(18), above = arrow + LogicalToDeviceUnits(4);
        // Começa rápido e termina devagar.
        var hidden = (1 - _shown) * (1 - _shown);
        _panel.SetBounds(Math.Max(left, (width - panel) / 2), height - Side - gap + (int)((Side + gap) * hidden), Math.Max(1, panel), Side);
        if (_panel.Visible != _shown > 0) _panel.Visible = _shown > 0;
        _arrow.SetBounds(_panel.Right - LogicalToDeviceUnits(48), Math.Min(_panel.Top, height) - arrow, LogicalToDeviceUnits(48), arrow);
        if (_arrow.Folded == PanelOut) { _arrow.Folded = !PanelOut; _arrow.Invalidate(); }
        int rest = height - Side - gap, tree = Math.Min(rest - gap - above - LogicalToDeviceUnits(36), LogicalToDeviceUnits(360));
        _tree.SetBounds(_panel.Left, rest - above - tree, _panel.Width, Math.Max(1, tree));
        _realm.Bounds = _people.Bounds = _tree.Bounds;
        var trip = new Size(Math.Min(_tree.Width, LogicalToDeviceUnits(680)), Math.Min(_tree.Height, LogicalToDeviceUnits(356)));
        _trip.SetBounds(_tree.Left + (_tree.Width - trip.Width) / 2, _tree.Top + (_tree.Height - trip.Height) / 2, trip.Width, trip.Height);
        _trade.Bounds = _trip.Bounds;
        _moved = true;
    }

    /// <summary>À esquerda, o tutorial e, abaixo dele, os avisos. À direita, as notícias, subindo a partir da barra de baixo.</summary>
    private void PlaceSides()
    {
        int gap = LogicalToDeviceUnits(10), top = _bar.Bottom + gap, bottom = ClientSize.Height - Side - gap - LogicalToDeviceUnits(28);
        int lesson = (_goals.Visible ? _goals.Height + gap : 0) + (_tip.Visible ? _tip.Height + gap : 0);
        // Com pouca altura, tudo sobe para caber.
        var first = Math.Max(top, Math.Min(ClientSize.Height / 4, bottom - _alerts.Height - lesson));
        _goals.Location = new Point(gap, first);
        _tip.Location = new Point(gap, _goals.Visible ? _goals.Bottom + gap : first);
        _alerts.Location = new Point(0, Math.Max(first + lesson, Math.Min(ClientSize.Height * 44 / 100, bottom - _alerts.Height)));
        _letters.Location = new Point(ClientSize.Width - _letters.Width, bottom - _letters.Height);
    }

    // ---------- Ordens ----------

    private int[] SelectedIds => [.. _map.Selected];

    private void OnCommand(int x, int y)
    {
        // Em combate, clicar em uma construção de outra vila é atacá-la: saque onde se guarda, derrubada no resto.
        if (_map.Troops && _world.BuildingAt(x, y) is { } site && site.Owner != _me) Attack(SelectedIds, site.Id, site.Owner, site is { Done: true, Spec.DropOff: true } ? WarAim.Plunder : WarAim.Kill);
        else if (_map.Selected.Count == 0 && _world.FindBuilding(_map.SelectedBuilding) is { } home) { if (home.Done && home.Owner == _me && World.Trains(home)) Do(new RtsCommand(CommandKind.Rally, X: x, Y: y, Arg: home.Id)); }
        else if (!_map.Troops && TasksAt(x, y) is { Count: > 0 } tasks) PickHere([.. tasks]);
        else if (_map.Selected.Count > 0) Do(new RtsCommand(CommandKind.Order, SelectedIds, x, y));
    }

    /// <summary>O que dá para fazer naquela casa. Vazio quando só há uma coisa óbvia, que não precisa de menu.</summary>
    private List<(string, bool, Action)> TasksAt(int x, int y)
    {
        List<(string, bool, Action)> tasks = [];
        var chosen = _world.Units.FindAll(u => _map.Selected.Contains(u.Id));
        if (chosen.Exists(u => u.Boat != 0)) return tasks; // no barco, o clique navega
        var node = _world.NodeAt(x, y);
        void Only(string name, Duty duty) => tasks.Add((name, false, () => Do(new RtsCommand(CommandKind.Task, HelpersFor(x, y, duty), x, y))));
        void Order(string name, Duty duty) => tasks.Add((name, false, () => Do(new RtsCommand(CommandKind.Order, HelpersFor(x, y, duty), x, y))));
        void Mark(string name, ZoneKind kind) => tasks.Add((name, false, () => Do(new RtsCommand(CommandKind.Zone, X: x, Y: y, Arg: (int)kind, X2: x, Y2: y))));

        if (_world.PileAt(x, y) > 0) Only("Recolher a madeira", Duty.Chop);
        else if (node != NodeKind.None)
        {
            var (one, around, duty) = node switch
            {
                NodeKind.Tree => ("Derrubar só esta", "Derrubar por aqui", Duty.Chop),
                NodeKind.Berry => ("Colher só este", "Colher por aqui", Duty.Fruit),
                NodeKind.Fruit => ("Colher só esta", "Colher por aqui", Duty.Fruit),
                NodeKind.Fish => ("Pescar só aqui", "Pescar por perto", Duty.Fish),
                NodeKind.Ruin => ("Revirar só esta", "Revirar por aqui", Duty.Mine),
                _ => ("Minerar só esta", "Minerar por aqui", Duty.Mine),
            };
            Only(one, duty);
            Order(around, duty);
        }
        else if (_world.ZoneAt(x, y) == ZoneKind.Grow && _world.AreaAt(x, y)?.Owner == _me && _world.CropAt(x, y) is -1 or 3) Only(_world.CropAt(x, y) == 3 ? "Colher agora" : "Semear agora", Duty.Grow);
        if (node is NodeKind.Tree or NodeKind.Fruit && _world.TreeMarkAt(x, y) == 0) Mark("Arrancar, sem renascer", ZoneKind.Clear);
        if (node == NodeKind.None && _world.BloodAt(x, y) > 0) Only("Limpar", Duty.Build);
        if (chosen.Count == 0)
        {
            if (_world.BuildingAt(x, y) is { Done: false } site && site.Owner == _me || _world.FenceAt(x, y) == 1 || _world.BridgeAt(x, y) == 1) Order("Construir agora", Duty.Build);
            if (tasks.Count == 0 && _world.CanPlantAt(x, y) && _world.TreeMarkAt(x, y) == 0) Mark("Plantar uma árvore", ZoneKind.Plant);
            return tasks;
        }
        if (tasks.Count == 0) return tasks;
        if (_world.AreaAt(x, y) is { } area && area.Owner == _me && World.TradeOf(area.Kind) is { } trade && chosen.Exists(u => u.Job == trade)) tasks.Add(("Trabalhar nesta área", false, () => Do(new RtsCommand(CommandKind.Order, SelectedIds, x, y))));
        else if (node == NodeKind.None && _world.PileAt(x, y) == 0) tasks.Add(("Andar até aqui", false, () => Do(new RtsCommand(CommandKind.Order, SelectedIds, x, y))));
        return tasks;
    }

    /// <summary>Os escolhidos ou, sem ninguém selecionado, o mais próximo, de preferência quem tem a profissão ou está à toa.</summary>
    private int[] HelpersFor(int x, int y, Duty duty) => _map.Selected.Count > 0 ? SelectedIds :
        [.. _world.Units.Where(u => u.Owner == _me && u is { Boat: 0, Bleed: 0, Drafted: false, Order: not (Order.Build or Order.Leave or Order.Flee or Order.Fight or Order.Treat or Order.Capture or Order.Board) })
            .OrderBy(u => (u.Child ? 100_000 : 0) + (u.Job == duty ? 0 : u.Loafing ? 100 : u.Job == Duty.Guard ? 900 : 300) + PathFinder.Distance(u.X - x, u.Y - y)).Take(1).Select(u => u.Id)];

    /// <summary>Menu no ponteiro, com a primeira opção já embaixo dele.</summary>
    private void PickHere(params (string Name, bool On, Action Run)[] options)
    {
        var at = _map.PointToClient(Cursor.Position);
        Pick(_map, new Rectangle(at.X - LogicalToDeviceUnits(12), at.Y - LogicalToDeviceUnits(12), 0, 0), ToolStripDropDownDirection.BelowRight, options);
    }

    private void Attack(int[] who, int target, int owner, WarAim aim)
    {
        if (who.Length == 0) { Tell("Ninguém em combate (R)."); return; }
        if (_world.WhyNotAttack(_me, owner) is { } reason) { Tell(reason); return; }
        if (!_world.AtWar(_me, owner) && !Dialogs.Confirm(this, $"Atacar {_world.Players[owner].Name}? Isso começa uma guerra.", "Atacar")) return;
        Do(new RtsCommand(CommandKind.Attack, who, (int)aim, Arg: target));
    }

    /// <summary>Entra em combate; se todos já estão, sai.</summary>
    private void ToggleDraft()
    {
        if (_map.Selected.Count == 0) { Tell("Ninguém escolhido."); return; }
        var ready = _world.Units.Where(u => _map.Selected.Contains(u.Id) && !u.Child).All(u => u.Drafted);
        Do(new RtsCommand(CommandKind.Draft, SelectedIds, Arg: ready ? 0 : 1));
    }

    private void OpenTrade(int with)
    {
        if (_world.WhyNotTrade(_me, with) is { } reason) { Tell(reason); return; }
        _trip.Visible = false;
        _trade.Open(_world, _me, with);
        ShowPanels();
    }

    /// <summary>Selvagem: captura, ou caça se foi marcado para isso. Da vila: colhe o que ele dá ou o traz de volta.</summary>
    private void OnAnimal(Animal a)
    {
        if (a is { Kind: AnimalKind.Horse, Dead: false, Adult: true, Task: not AnimalTask.Hunt } && a.Owner == _me) { Do(new RtsCommand(CommandKind.Mount, SelectedIds, Arg: a.Id)); return; }
        if (_map.Troops && !a.Fierce) { OnCommand(a.X, a.Y); return; } // em combate, não se lida com o gado
        if (a is { Owner: < 0, Fierce: false, Dead: false, LedBy: 0 })
        {
            void Go(AnimalTask task) => Do(new RtsCommand(CommandKind.Animal, HelpersFor(a.X, a.Y, task == AnimalTask.Hunt ? Duty.Hunt : Duty.Animals), (int)task, Arg: a.Id));
            PickHere(("Capturar", a.Task == AnimalTask.Capture, () => Go(AnimalTask.Capture)), ("Caçar", a.Task == AnimalTask.Hunt, () => Go(AnimalTask.Hunt)));
            return;
        }
        if (_map.Selected.Count == 0) return;
        Do(new RtsCommand(CommandKind.Animal, SelectedIds, Arg: a.Id,
        X: (int)(a.Task == AnimalTask.Hunt || a.Dead || a.Fierce ? AnimalTask.Hunt : a.Owner == _me && (a.Ready || _world.IsKept(a)) ? AnimalTask.None : AnimalTask.Capture)));
    }

    private void OnPlaced(BuildingKind kind, int x, int y, bool more)
    {
        var builders = HelpersFor(x, y, Duty.Build);
        Do(new RtsCommand(CommandKind.Place, builders, x, y, (int)kind));
        if (more && !_world.Players[_me].CanPay(Rules.Of(kind).Cost)) _map.StartPlacing(null);
    }

    private void GoHome()
    {
        if (_world.HomeOf(_me) is not { } home) { var (x, y) = _planet.HomeOf(_store.Identity.Id)!.Value; View(x, y); return; } // todos saíram dali
        _map.LookAt(home.X + home.Spec.Size / 2f, home.Y + home.Spec.Size / 2f);
        _moved = true;
    }

    private void NextIdle()
    {
        var idle = _world.Units.FindAll(u => u.Owner == _me && u.Loafing);
        if (idle.Count == 0) { Tell("Ninguém está à toa."); return; }
        var unit = idle[_lastIdle++ % idle.Count];
        _map.Selected.Clear();
        _map.SelectedBuilding = 0;
        _map.Selected.Add(unit.Id);
        _map.LookAt(unit.X, unit.Y);
        _moved = true;
        ShowPanels();
    }

    /// <summary>Escolhe a pessoa e a mostra acima da lista.</summary>
    private void GoTo(int id)
    {
        if (_world.Units.Find(u => u.Id == id) is not { } unit) return;
        if (ModifierKeys.HasFlag(Keys.Shift))
        {
            _map.SelectedBuilding = _map.SelectedAnimal = _map.SelectedArea = 0;
            if (!_map.Selected.Add(id)) _map.Selected.Remove(id);
            _moved = true;
            ShowPanels();
            return;
        }
        _map.Selected.Clear();
        _map.SelectedBuilding = _map.SelectedAnimal = _map.SelectedArea = 0;
        _map.Selected.Add(id);
        _map.LookAt(unit.X, unit.Y);
        _map.Pan(0, (_people.Height + _panel.Height) / 2);
        _moved = true;
        ShowPanels();
    }

    private void Rename()
    {
        if (_map.Selected.Count != 1 || _world.Units.Find(u => _map.Selected.Contains(u.Id)) is not { } unit) return;
        var before = _paused;
        _paused = true;
        if (Dialogs.Prompt(this, "Renomear", "Nome", _world.PersonOf(unit).Name) is { } name) Do(new RtsCommand(CommandKind.Rename, [unit.Id], Text: name));
        _paused = before;
        _held.Clear();
        _last = _clock.Elapsed.TotalSeconds;
    }

    // ---------- Painéis ----------

    private void ShowItems()
    {
        if (_itemsOf == ResourceBar.MoodIndex) _items.ShowMood(_world, _me);
        else if (_itemsOf >= 0) _items.Show(_planet, _world, _me, _itemsOf);
        if (_items.Visible != _itemsOf >= 0) _items.Visible = _itemsOf >= 0;
    }

    /// <summary>Com o solo à mostra ou segurando Alt; perto das bordas o quadro passa para o outro lado do ponteiro.</summary>
    private void ShowSoil()
    {
        var (mouse, x, y) = _map.Pointed;
        var show = _onMap && (_map.ShownLens == Lens.Soil || ModifierKeys == Keys.Alt && ActiveForm == this) && World.Inside(x, y) && MouseButtons == MouseButtons.None;
        if (show)
        {
            _soil.Show(_world, x, y, Beings(), _map.BuildingUnderMouse);
            int gap = LogicalToDeviceUnits(18), left = mouse.X + gap, top = mouse.Y + gap;
            _soil.Location = new Point(left + _soil.Width > ClientSize.Width ? mouse.X - gap - _soil.Width : left, top + _soil.Height > ClientSize.Height ? Math.Max(0, mouse.Y - gap - _soil.Height) : top);
        }
        if (_soil.Visible != show) _soil.Visible = show;
    }

    /// <summary>Quem está sob o ponteiro, uma parte por ser.</summary>
    private List<HoverPanel.Row> Beings()
    {
        const int most = 3; // mais do que isso não cabe ao lado do ponteiro
        List<HoverPanel.Row> rows = [];
        var (people, animals) = _map.BeingsUnderMouse();
        foreach (var u in people.Take(most))
        {
            var person = _world.PersonOf(u);
            if (u.Owner != _me) { rows.Add(new(person.Name, "De " + _world.Players[u.Owner].Name, Title: true)); continue; }
            rows.Add(new(person.Name, u.Child ? "Criança" : u.Job is null ? "Sem profissão" : ColonistList.JobOf(u, person.Woman), Title: true));
            foreach (var line in Describe(u).Split('\n')) rows.Add(new(line, ""));
        }
        foreach (var a in animals.Take(most - Math.Min(most, people.Count)))
        {
            rows.Add(new(a.Adult ? a.Spec.Name : a.Spec.Name + " (filhote)", a.Dead ? a.Human ? "Caído" : "Abatido" : a.Fierce ? "" : a.Owner < 0 ? "Selvagem" : a.Owner == _me ? "Da vila" : "De " + _world.Players[a.Owner].Name, Title: true));
            if (a.Dead)
            {
                if (a.Meat > 0) rows.Add(new("Carne", a.Meat.ToString()));
                if (a.Hide > 0) rows.Add(new("Couro", a.Hide.ToString()));
                continue;
            }
            rows.Add(new("Vida", $"{a.Health}/{a.Spec.Health}"));
            if (a.Fierce) rows.Add(new(a.Human ? _world.IsAngry(a) ? "Atacando!" : "Indo embora" : _world.IsAngry(a) ? "Furiosa!" : a.Prey != 0 ? "Caçando!" : "Rondando", ""));
            else if (a.Owner == _me && !_world.IsKept(a)) rows.Add(new("Solto! Pode fugir", ""));
            else if (!a.Adult) rows.Add(new("Crescido", $"{a.Age * 100 / a.Spec.Grow}%"));
            else if (a.Owner == _me && a.Spec.Amount > 0) rows.Add(new("Colheita", a.Ready ? "pronta" : $"{a.Product * 100 / a.Spec.Every}%"));
            if (a.Task != AnimalTask.None) rows.Add(new(a.Task == AnimalTask.Hunt ? "Marcado para caça" : "Marcado para captura", ""));
        }
        return rows;
    }

    /// <summary>Guarda a notícia na lateral por alguns minutos, ou até ser vista.</summary>
    private void Keep(NewsKind kind, string text, (int X, int Y)? region, int tile)
    {
        _mail.Add(new Letter(kind, text, region, tile, _clock.Elapsed.TotalSeconds + LetterSeconds));
        if (_mail.Count > LetterList.Most) _mail.RemoveAt(0);
    }

    private const double LetterSeconds = 300;

    private void Open(Letter letter)
    {
        _mail.Remove(letter);
        if (letter.Kind == NewsKind.Research) OpenTab(ResearchTab);
        else if (letter.Kind == NewsKind.Faith) OpenTab(FaithTab);
        else if (letter.Region is { } at)
        {
            if (at != (_world.RegionX, _world.RegionY) && WhyNotView(at.X, at.Y) is null) View(at.X, at.Y);
            if (at == (_world.RegionX, _world.RegionY) && letter.Tile >= 0) _map.LookAt(letter.Tile % World.Size, letter.Tile / World.Size);
        }
        _moved = true;
        ShowPanels();
    }

    private void ShowLetters(Player me)
    {
        _mail.RemoveAll(m => m.Until < _clock.Elapsed.TotalSeconds);
        var tech = me.Research;
        _letters.Show(_mail, tech is { } t ? $"{Techs.Of(t).Name}  {ShareOf(me, t)}%" : "", tech is { } n ? ShareOf(me, n) : 0);
    }

    private static int ShareOf(Player me, Tech tech) => me.Progress[(int)tech] * 100 / Techs.Of(tech).Work;

    /// <summary>O que acabou de acontecer fica um tempo no canto, abaixo do que ainda pede atenção.</summary>
    private void News(string text)
    {
        _news.RemoveAll(n => n.What.Text == text);
        _news.Insert(0, (_clock.Elapsed.TotalSeconds + 2 * NoteSeconds, new Warning(AlertLevel.Notice, text, null, -1)));
        if (_news.Count > 3) _news.RemoveRange(3, _news.Count - 3);
    }

    private void ShowAlerts()
    {
        _news.RemoveAll(n => n.Until < _clock.Elapsed.TotalSeconds);
        List<Warning> all = [];
        foreach (var world in _planet.Live)
            if (IndexIn(world) is >= 0 and var me && world.Units.Exists(u => u.Owner == me))
                foreach (var a in world.Alerts(me)) all.Add(new(a.Level, world == _world ? a.Text : $"{world.Info.Name}: {a.Text}", world != _world || a.Tile >= 0 || a.Tile is Alert.Guest or Alert.Trade ? world : null, a.Tile));
        _alerts.Show([.. all.OrderByDescending(a => a.Level).Take(AlertList.Most - _news.Count), .. _news.Select(n => n.What)]);
    }

    private void LookAt(Warning what)
    {
        if (what.Where is not { } world) return;
        if (world != _world) View(world.RegionX, world.RegionY);
        if (what.Tile == Alert.Trade) { if (_world.Offers.Find(o => o.To == _me) is { } offer) OpenTrade(offer.From); return; }
        if (what.Tile == Alert.Guest)
        {
            var full = _world.Players[_me].Units + _world.QueueOf(_me) >= _world.Players[_me].Room;
            Pick(_alerts, _alerts.RowOf(what), (full ? "Receber (falta moradia)" : "Receber", false, () => Do(new RtsCommand(CommandKind.Welcome, X: 1))), ("Recusar", false, () => Do(new RtsCommand(CommandKind.Welcome, X: -1))));
            return;
        }
        if (what.Tile >= 0) _map.LookAt(what.Tile % World.Size, what.Tile / World.Size);
        _moved = true;
        ShowPanels();
    }

    private void Fold(bool folded)
    {
        if (folded == _folded) return;
        _folded = folded;
        if (folded) _map.DropTool();
        ShowPanels();
    }

    /// <summary>A seta e o F8. Com a barra de volta só por causa de uma construção, fechar também a solta.</summary>
    private void ToggleFold()
    {
        if (!PanelOut) { Fold(false); return; }
        _map.SelectedBuilding = _map.SelectedAnimal = _map.SelectedArea = 0;
        Fold(true);
        ShowPanels();
    }

    /// <summary>Menu ao lado do botão apertado. Com Shift, continua aberto para escolher mais.</summary>
    private void Pick(Control where, Rectangle button, params (string Name, bool On, Action Run)[] options) => Pick(where, button, ToolStripDropDownDirection.AboveRight, options);

    private void Pick(Control where, Rectangle button, ToolStripDropDownDirection side, (string Name, bool On, Action Run)[] options)
    {
        while (_menu.Items.Count > 0) _menu.Items[0].Dispose();
        foreach (var (name, on, run) in options) _menu.Items.Add(new ToolStripMenuItem(name, null, (_, _) => { run(); _moved = true; ShowPanels(); }) { Checked = on });
        _held.Clear();
        _menu.Show(where, button.Location, side);
    }

    /// <summary>Quem está dentro da casa. Com Shift, junta à seleção e o menu continua aberto.</summary>
    private void PickInside(Building home)
    {
        var inside = _world.InsideOf(home);
        void Choose(IEnumerable<int> ids)
        {
            var more = ModifierKeys.HasFlag(Keys.Shift);
            if (!more) _map.Selected.Clear();
            var all = ids.ToArray();
            if (more && all.All(_map.Selected.Contains)) _map.Selected.ExceptWith(all); else _map.Selected.UnionWith(all);
            _map.SelectedBuilding = 0;
            for (var i = 0; more && i < inside.Count; i++) ((ToolStripMenuItem)_menu.Items[i + 1]).Checked = _map.Selected.Contains(inside[i].Id);
        }
        Pick(_panel, _panel.Pressed, [("Todos", false, () => Choose(inside.Select(u => u.Id))), .. inside.Select(u => (_world.PersonOf(u).Name, false, (Action)(() => Choose([u.Id]))))]);
    }

    /// <summary>Com uma camada ligada, o botão a desliga; sem nenhuma, abre a lista.</summary>
    private void ChooseLens()
    {
        if (_map.Lens != Lens.None) { _map.Lens = Lens.None; _moved = true; ShowPanels(); return; }
        Pick(_sky, _sky.LensArea,
        [
            .. ((Lens[])[Lens.None, Lens.Soil, Lens.Ore, Lens.Fish]).Select(l => (l == Lens.None ? "Nada" : LensNames[(int)l], _map.Lens == l, (Action)(() => _map.Lens = _map.Lens == l ? Lens.None : l))),
            ("Áreas", _map.Outlines, () => _map.Outlines = !_map.Outlines),
        ]);
    }

    private PanelAction ReplantAction(Replant now, Action<Replant> choose) => new("Replantar", ReplantNames[(int)now] + " ▾", "", null,
        () => Pick(_panel, _panel.Pressed, [.. ReplantNames.Select((name, i) => (name, i == (int)now, (Action)(() => choose((Replant)i))))]), Icon: IconOf(GameIcon.Sapling));

    private PanelAction LevelAction(AreaLevel now, Action<AreaLevel> choose) => new("Prioridade", LevelNames[(int)now] + " ▾", "Preferida: vem primeiro.\nImportante: saem só para obras ou ataques.\nExclusiva: nunca saem.", null,
        () => Pick(_panel, _panel.Pressed, [.. LevelNames.Select((name, i) => (name, i == (int)now, (Action)(() => choose((AreaLevel)i))))]), Icon: IconOf(GameIcon.Priority));

    private string? WhyNotTrain(Player me) => me.Units + _world.QueueOf(_me) >= me.Room ? "Falta moradia." : me.CanPay(Rules.VillagerCost) || me.Units + _world.QueueOf(_me) == 0 ? null : "Falta comida.";

    private void Travel(int[] people, int[] cargo, int herd, Errand errand)
    {
        if (_game.Do(_world, new RtsCommand(CommandKind.Travel, people, _destination.X, _destination.Y, herd, X2: (int)errand, Cargo: cargo)) is { } refused) { Tell(refused); return; }
        Tell("Expedição saindo.");
        OpenTab(0);
    }

    private void ShowPanels()
    {
        ShowAlerts();
        _map.ShowZones = !_folded && _map.SelectedBuilding == 0 && (_tab == ZoneTab || _tab == 0 && _group == BuildingGroup.Animals);
        ShowItems();
        ShowSoil();
        _map.Selected.RemoveWhere(id => !_world.Units.Exists(u => u.Id == id));
        var building = _world.FindBuilding(_map.SelectedBuilding);
        if (building is null) _map.SelectedBuilding = 0;
        if (_clock.Elapsed.TotalSeconds > _noteUntil) _note = "";
        var animal = _world.FindAnimal(_map.SelectedAnimal);
        if (animal is null) _map.SelectedAnimal = 0;
        var area = _world.FindArea(_map.SelectedArea);
        if (area is null) _map.SelectedArea = 0;
        var me = _world.Players[_me];
        var idle = _world.Resting(_me) ? 0 : _world.Units.Count(u => u.Owner == _me && u.Loafing);
        _bar.Show(me, idle, _note, _paused && !_game.IsShared, _world);
        _sky.Show(_world, idle, _map.ShownLens, _map.Outlines);
        _goals.Show(_world.CenterOf(_me) is null ? Goals.Count : me.Goal);
        ShowLetters(me);
        NoticeEvents(me);
        _minimap.Show(_world, _map.Visible01, _map.ShownLens);

        var tree = !_folded && _tab == ResearchTab && building is null && animal is null;
        if (tree) _tree.Show(_world, _me, _icons);
        if (_tree.Visible != tree) _tree.Visible = tree;
        var realm = !_folded && _tab == WorldTab && building is null && animal is null;
        if (realm) _realm.Show(_planet, _store.Identity.Id, (_world.RegionX, _world.RegionY), _destination);
        if (_realm.Visible != realm) _realm.Visible = realm;
        if (!realm) { if (_trip.Visible) _trip.Visible = false; }
        else if (_trip.Visible) _trip.Show(_planet, WhyNotView(_destination.X, _destination.Y) is null);
        if (_trade.Visible && !_trade.Show(_world)) _trade.Visible = false;
        var people = !_folded && _tab == PeopleTab && building is null && animal is null;
        if (people) _people.Show(_world, _me, _map.Selected);
        if (_people.Visible != people) _people.Visible = people;
        _panel.Renames = _map.Selected.Count == 1 && building is null && animal is null && area is null && _tab is not (ResearchTab or WorldTab);

        if (building is not null) ShowBuilding(me, building);
        else if (animal is not null) ShowAnimal(animal);
        else if (area is not null) ShowArea(area);
        else
        {
            var units = _world.Units.FindAll(u => _map.Selected.Contains(u.Id));
            var (title, text) = units.Count switch
            {
                0 => (_world.CenterOf(_me) is null ? _world.Info.Name : me.Name, $"{me.Units} colonos\nF1: ajuda"),
                1 => (_world.PersonOf(units[0]).Name, Card(units[0])),
                _ => ($"{units.Count} colonos", string.Join("\n", units.GroupBy(u => Describe(u).Split('\n')[0]).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Count()}  {g.Key}"))),
            };
            var actions = _tab switch { 0 => BuildActions(me), 1 => GeneralActions(me), ZoneTab => ZoneActions(me), PeopleTab => PeopleActions(), ResearchTab => TechActions(me), FaithTab => FaithActions(me), _ => TravelActions() };
            if (_map.ShownLens is not Lens.None and var lens && (_tab == ZoneTab || _map.Lens != Lens.None && units.Count == 0 || _map.HasTool))
                (title, text) = (LensNames[(int)lens], (_map.LensInfo() + "\n" + LensHelp[(int)lens]).Trim());
            if (_tab == 0 && _group == BuildingGroup.Animals && _map.Selected.Count == 0) (title, text) = Herds(me);
            if (_tab == ResearchTab) (title, text) = Studying(me);
            if (_tab == WorldTab) (title, text) = Trip();
            if (_tab == FaithTab && (units.Count == 0 || _page == "")) (title, text) = Faith(me);
            _panel.Show(title, text, Tabs, _tab, _tab == 0 ? Groups[(int)_group] : _tab == FaithTab ? _page : "", actions);
        }
    }

    private void OpenTab(int tab)
    {
        // Clicar de novo na aba aberta volta ao começo dela.
        _tab = (tab + Tabs.Length) % Tabs.Length;
        _group = BuildingGroup.None;
        _page = "";
        Fold(false);
        _map.SelectedBuilding = _map.SelectedAnimal = _map.SelectedArea = 0;
        _map.DropTool();
        _moved = true;
        ShowPanels();
    }

    // ---------- Viagens ----------

    internal static string Lasting(int ticks) => ticks < 600 ? $"{ticks / 10} s" : ticks % 600 < 60 ? $"{ticks / 600} min" : $"{ticks / 600} min {ticks % 600 / 10} s";

    private (string Title, string Text) Trip() => (_planet.InfoOf(_destination.X, _destination.Y).Name,
        string.Join("\n", _planet.Caravans.Where(c => c.Key == _store.Identity.Id).Take(5).Select(c => $"A caminho de {_planet.InfoOf(c.Group.ToX, c.Group.ToY).Name}: {Lasting(c.Left)}")));

    private PanelAction[] TravelActions()
    {
        var (x, y) = _destination;
        var here = (x, y) == (_world.RegionX, _world.RegionY);
        var view = here ? "Já está na tela." : WhyNotView(x, y);
        return
        [
            new("Expedição", "Quem vai e o que leva", "", here ? "Clique em outra região." : null, () => { if (!here) { _trip.Open(_world, _me, _destination, _map.Selected); ShowPanels(); } }, Icon: IconOf(GameIcon.Travel)),
            new("Ver região", view is null ? "Abre na tela" : here ? "Na tela" : "Sem ninguém lá", "", view, () => { if (view is not null) Tell(view); else { OpenTab(0); View(x, y); } }, Icon: IconOf(GameIcon.View)),
            new("Convidar", _game.IsShared ? $"{_game.Roster.Count} no jogo" : "Amigos on-line", "", null, InviteFriends, Icon: IconOf(GameIcon.NewPerson)),
        ];
    }

    private Bitmap? _horse;
    private Bitmap HorsePicture() => _horse ??= new SpriteSet(1).AnimalOf(AnimalKind.Horse, true, 0, false, false).ToBitmap();

    private PanelAction[] BuildActions(Player me)
    {
        if (_world.CenterOf(_me) is null) return ErrandActions(me);
        var kinds = Enumerable.Range(0, Rules.BuildingCount).Select(i => (BuildingKind)i);
        if (_group == BuildingGroup.Water)
            return
            [
                BuildAction(me, BuildingKind.Dock),
                AreaTool("Ponte", ZoneKind.Bridge, $"{Rules.BridgeWood} madeira por casa", "", GameIcon.Bridge, me.Knows(Tech.Bridges) ? null : "Precisa da pesquisa Pontes."),
                AreaTool("Apagar", ZoneKind.None, "Tira pontes e cercas", "", GameIcon.Erase),
            ];
        if (_group == BuildingGroup.Animals) return AnimalActions();
        if (_group != BuildingGroup.None) return [.. kinds.Where(k => Rules.Of(k).Group == _group).Select(k => BuildAction(me, k))];
        return [.. kinds.Where(k => Rules.Of(k).Group != BuildingGroup.None).GroupBy(k => Rules.Of(k).Group).OrderBy(g => g.Key).Select(g =>
            new PanelAction(Groups[(int)g.Key], g.Key == BuildingGroup.Water ? "Cais e pontes" : g.Count() == 1 ? "1 construção" : $"{g.Count()} construções", string.Join(", ", g.Select(k => Rules.Of(k).Name)) + (g.Key == BuildingGroup.Water ? " e pontes." : "."), null,
                () => { _group = g.Key; ShowPanels(); }, Icon: PictureOf(g.First()))),
            new("Animais", "Cercas e pasto", "", null, () => { _group = BuildingGroup.Animals; ShowPanels(); }, Icon: IconOf(GameIcon.Fence))];
    }

    private static readonly GameIcon[] ErrandIcons = [GameIcon.Stop, GameIcon.Stone, GameIcon.Bow, GameIcon.Wood, GameIcon.Mine, GameIcon.Basket];

    /// <summary>Em uma expedição não se constrói: escolhe-se o que buscar e quando voltar.</summary>
    private PanelAction[] ErrandActions(Player me) =>
    [
        new("Voltar", $"Carga {Math.Min(_world.LoadOf(_me), _world.LoadRoom(_me))}/{_world.LoadRoom(_me)}", "Todos voltam à vila com o que couber.", null, () => Do(new RtsCommand(CommandKind.Errand, X: -1)), Icon: IconOf(GameIcon.House)),
        .. World.ErrandNames.Select((name, i) => new PanelAction(name, me.Errand == (Errand)i ? "✓ Objetivo" : "", i == 0 ? "Só fazem o que você mandar." : "", i == (int)Errand.Ruins && _world.Info.Ruins == 0 ? "Não há ruínas aqui." : null,
            () => Do(new RtsCommand(CommandKind.Errand, X: i)), Icon: IconOf(ErrandIcons[i]))),
        .. Enumerable.Range(0, Rules.BuildingCount).Where(i => Rules.IsPortable((BuildingKind)i)).Select(i => BuildAction(me, (BuildingKind)i)),
    ];

    private Bitmap PictureOf(BuildingKind kind)
    {
        if (_pictures.TryGetValue(kind, out var picture)) return picture;
        var sprites = new SpriteSet(1);
        return _pictures[kind] = sprites.Building(Rules.Of(kind).Group == BuildingGroup.Faith ? 0 : _me, kind, 0).ToBitmap();
    }

    private Bitmap IconOf(GameIcon icon) => _icons[(int)icon];

    private PanelAction[] GeneralActions(Player me)
    {
        var idle = _world.Units.Count(u => u.Owner == _me && u.Loafing);
        void Choose(Func<Unit, bool> wanted)
        {
            _map.Selected.Clear();
            foreach (var u in _world.Units) if (u.Owner == _me && wanted(u)) _map.Selected.Add(u.Id);
            _moved = true;
            ShowPanels();
        }
        return
        [
            new("Escolher à toa", idle.ToString(), "Tab: um de cada vez", idle > 0 ? null : "Ninguém está à toa.", () => Choose(u => u.Loafing), Icon: IconOf(GameIcon.Idle)),
            new("Escolher todos", me.Units.ToString(), "", null, () => Choose(_ => true), Icon: IconOf(GameIcon.Everyone)),
            new("Combate", _map.Troops ? "Ligado (R)" : "Tecla R", "Só seguem ordens. Parados, atacam quem entrar no alcance.\nBotão direito: atacar. Arrastar: formar fila.", _map.Selected.Count > 0 ? null : "Ninguém escolhido.", ToggleDraft, Icon: IconOf(GameIcon.Shield)),
            new("Parar", "Tecla Z", "Esperam ordens ali.", _map.Selected.Count > 0 ? null : "Ninguém escolhido.",
                () => { if (_map.Selected.Count > 0) Do(new RtsCommand(CommandKind.Stop, SelectedIds)); }, Icon: IconOf(GameIcon.Stop)),
            new("Liberar", "Tecla L", "Voltam a trabalhar sozinhos.", _map.Selected.Count > 0 ? null : "Ninguém escolhido.",
                () => { if (_map.Selected.Count > 0) Do(new RtsCommand(CommandKind.Release, SelectedIds)); }, Icon: IconOf(GameIcon.Areas)),
            AreaTool("Caçar", ZoneKind.Hunt, "Marca selvagens", "Carne e couro.", GameIcon.Bow), AreaTool("Capturar", ZoneKind.Capture, "Marca selvagens", "Gasta comida.", GameIcon.Rope),
            AreaTool("Limpar", ZoneKind.Clear, "Corta de vez", "As árvores não voltam a crescer.", GameIcon.Clear), AreaTool("Plantar árvores", ZoneKind.Plant, "Onde marcar", "Solo comum ou fértil.", GameIcon.Sapling),
            new("Demolir", "Clique na construção", "", null, () => { _map.StartDemolishing(); _moved = true; }, Icon: IconOf(GameIcon.Demolish)),
            AreaTool("Apagar", ZoneKind.None, "Tira as marcas", "Também tira áreas e cercas.", GameIcon.Erase),
            .. _world.Units.Exists(u => u.Mounted && _map.Selected.Contains(u.Id)) ? (PanelAction[])[new("Desmontar", "Deixa o cavalo ali", "", null, () => Do(new RtsCommand(CommandKind.Dismount, SelectedIds)), Icon: HorsePicture())] : [],
        ];
    }

    /// <summary>Quantos há na vila e quais bandos andam pelo mapa.</summary>
    private (string Title, string Text) Herds(Player me)
    {
        string Count(Func<Animal, bool> wanted) => string.Join(", ", _world.Animals.Where(a => !a.Dead && !a.Fierce && wanted(a)).GroupBy(a => a.Kind).OrderBy(g => g.Key)
            .Select(g => $"{g.Count()} {(g.Count() == 1 ? AnimalSpec.Of(g.Key).Name.ToLowerInvariant() : AnimalSpec.Of(g.Key).Plural)}")) is { Length: > 0 } found ? found : "nenhum";
        return ("Animais", $"Na vila: {Count(a => a.Owner == _me)}\nSelvagens: {Count(a => a.Owner < 0)}\n"
            + (me.Herd == 0 ? _world.WhyNoPen(_me) ?? "Cercado pronto." : me.Fed < 100 ? $"Pasto: {me.Fed}%" : _world.WhyNoPen(_me) ?? "Pasto: 100%"));
    }

    private int _lastWild;

    /// <summary>Botão que liga uma ferramenta de arrastar no mapa.</summary>
    private PanelAction AreaTool(string name, ZoneKind kind, string detail, string help, GameIcon icon, string? problem = null) => new(name, _map.Zoning == kind ? "Arraste" : detail, help, problem, () =>
    {
        if (problem is not null) { Tell(problem); return; }
        if (_map.Zoning == kind) _map.DropTool(); else _map.StartZoning(kind);
        _moved = true;
        ShowPanels();
    }, Icon: IconOf(icon));

    private PanelAction[] AnimalActions()
    {
        PanelAction Of(string name, ZoneKind kind, string detail, string help, GameIcon icon) => AreaTool(name, kind, detail, help, icon);
        return
        [
            Of("Cercado", ZoneKind.Pen, "1 madeira por casa", "Cerca em volta e pasto dentro.", GameIcon.Fence), Of("Cerca", ZoneKind.Fence, "1 madeira por casa", "", GameIcon.Fence),
            Of("Pasto", ZoneKind.Pasture, "Onde os animais comem", "", GameIcon.Pasture), Of("Apagar", ZoneKind.None, "Tira cercas e marcas", "", GameIcon.Erase),
            new("Procurar", "Vai de um em um", "", null, () =>
            {
                var herds = _world.Animals.Where(a => a.Owner < 0 && !a.Dead && !a.Fierce).GroupBy(a => a.Herd).Select(g => g.First()).ToArray();
                if (herds.Length == 0) { Tell("Nenhum por aí."); return; }
                var a = herds[_lastWild++ % herds.Length];
                _map.LookAt(a.X, a.Y);
                _moved = true;
                ShowPanels();
            }, Icon: IconOf(GameIcon.Cow)),
        ];
    }

    private void ShowAnimal(Animal a)
    {
        var spec = a.Spec;
        var state = a.Dead ? $"Abatido: restam {a.Meat} de comida e {a.Hide} de couro." : a.LedBy != 0 ? "Sendo levado." : a.Owner >= 0 && a.Owner != _me ? "De " + _world.Players[a.Owner].Name
            : a.Owner < 0 ? $"Selvagem. Atrair gasta {(_world.Players[_me].Knows(Tech.Ropes) ? (spec.Price + 1) / 2 : spec.Price)} de comida."
            : !_world.IsKept(a) ? "Solto! Pode fugir." : !a.Adult ? $"Filhote: {a.Age * 100 / spec.Grow}% crescido." : a.Spec.Amount == 0 ? "Manso: pode ser montado." : a.Ready ? "Pronto para colher." : $"Próxima colheita: {a.Product * 100 / spec.Every}%";
        PanelAction Of(string name, string detail, string help, AnimalTask task, GameIcon icon, string? problem = null) => new(name, a.Task == task && task != AnimalTask.None ? "Marcado" : detail, help, problem,
            () => { if (problem is null) Do(new RtsCommand(CommandKind.Animal, Arg: a.Id, X: (int)task)); else Tell(problem); }, Icon: IconOf(icon));
        if (a.Fierce)
        {
            _panel.Show(spec.Name, (a.Human ? a.Dead ? "Caído." : _world.IsAngry(a) ? "Atacando!" : "Indo embora." : a.Dead ? "Abatida." : a.Prey != 0 ? "Caçando!" : "Rondando, longe da vila.") + (a.Dead ? "" : $" Vida {a.Health}/{spec.Health}") + "\n" + spec.Help, Tabs, -1, "", a.Dead ? [] :
            [
                new PanelAction(a.Human ? "Atacar" : "Caçar", a.Task == AnimalTask.Hunt ? "Marcado" : "Os 3 mais próximos", "", null, () =>
                {
                    var hunters = _world.Units.Where(u => u.Owner == _me && u is { Child: false, Boat: 0 }).OrderBy(u => PathFinder.Distance(u.X - a.X, u.Y - a.Y)).Take(3).Select(u => u.Id).ToArray();
                    Do(new RtsCommand(CommandKind.Animal, hunters, Arg: a.Id, X: (int)AnimalTask.Hunt));
                }, Icon: IconOf(GameIcon.Bow)),
                Of("Deixar em paz", "Tira a marca", "", AnimalTask.None, GameIcon.Erase),
            ]);
            return;
        }
        PanelAction[] actions = a.Dead || a.Owner >= 0 && a.Owner != _me ? [] :
        [
            Of("Capturar", a.Owner < 0 ? "Leva ao cercado" : "Traz de volta", "", AnimalTask.Capture, GameIcon.Rope, a.Owner == _me && _world.IsKept(a) ? "Já está no cercado." : null),
            Of(a.Owner < 0 ? "Caçar" : "Abater", $"{spec.Meat} comida{(spec.Hide > 0 ? $"  {spec.Hide} couro" : "")}", "", AnimalTask.Hunt, GameIcon.Bow),
            .. a is { Kind: AnimalKind.Horse, Adult: true } && a.Owner == _me ? (PanelAction[])[new PanelAction("Montar", "O adulto mais perto", "Dobro da velocidade.", null, () =>
            {
                var rider = _world.Units.Where(u => u.Owner == _me && u is { Child: false, Mounted: false, Boat: 0 }).OrderBy(u => (u.Order == Order.Idle ? 0 : 200) + PathFinder.Distance(u.X - a.X, u.Y - a.Y)).FirstOrDefault();
                if (rider is null) Tell("Nenhum adulto a pé."); else Do(new RtsCommand(CommandKind.Mount, [rider.Id], Arg: a.Id));
            }, Icon: HorsePicture())] : [],
            Of("Deixar em paz", "Tira a marca", "", AnimalTask.None, GameIcon.Erase),
        ];
        _panel.Show(a.Adult ? spec.Name : spec.Name + " (filhote)", state + "\n" + spec.Help, Tabs, -1, "", actions);
    }

    private static string AreaName(ZoneKind kind) => kind switch { ZoneKind.Grow => "Cultivo", ZoneKind.Fruit => "Frutas", ZoneKind.Chop => "Derrubada", ZoneKind.Fish => "Pesca", ZoneKind.Mine => "Mineração", _ => "Guarda" };

    private PanelAction[] ZoneActions(Player me)
    {
        PanelAction Of(ZoneKind kind, GameIcon icon) => AreaTool(AreaName(kind), kind, me.Zones[(int)kind].Count is 1 ? "1 casa" : $"{me.Zones[(int)kind].Count} casas", "", icon,
            kind == ZoneKind.Grow && !me.Knows(Tech.Sowing) ? "Precisa da pesquisa Semeadura." : null);
        return
        [
            Of(ZoneKind.Grow, GameIcon.Grow), Of(ZoneKind.Fruit, GameIcon.Food), Of(ZoneKind.Chop, GameIcon.Chop), Of(ZoneKind.Fish, GameIcon.Fish), Of(ZoneKind.Mine, GameIcon.Mine), Of(ZoneKind.Guard, GameIcon.Shield),
            LevelAction(_level, level => _level = level),
            .. _map.Zoning == ZoneKind.Chop ? (PanelAction[])[ReplantAction(_replant, how => _replant = how)] : [],
            AreaTool("Apagar", ZoneKind.None, "Desmarca", "", GameIcon.Erase),
        ];
    }

    /// <summary>A área clicada: quanto ela prende e quantos trabalham nela.</summary>
    private void ShowArea(Area area)
    {
        var duty = (int)World.TradeOf(area.Kind)!.Value;
        var workers = _world.Units.Count(u => u.Area == area.Id);
        void Assign(int by) => Do(new RtsCommand(CommandKind.Assign, X: by, Arg: area.Id));
        _panel.Show(AreaName(area.Kind), $"{LevelNames[(int)area.Level]}\n{area.Count} casas", Tabs, ZoneTab, "",
        [
            LevelAction(area.Level, level => { _level = level; Do(new RtsCommand(CommandKind.AreaLevel, Arg: area.Id, X: (int)level)); }),
            .. area.Kind == ZoneKind.Chop ? (PanelAction[])[ReplantAction(area.Replant, how => { _replant = how; Do(new RtsCommand(CommandKind.Replant, X: (int)how, Arg: area.Id)); })] : [],
            new(Rules.Trades[duty].Plural, workers.ToString(), "Clique: +1\nBotão direito: -1", null, () => Assign(1), () => Assign(-1), IconOf(TradeIcons[duty])),
            new("Apagar", "", "", null, () => Do(new RtsCommand(CommandKind.EraseArea, Arg: area.Id)), Icon: IconOf(GameIcon.Erase)),
        ]);
    }

    /// <summary>Quantos há em cada profissão. Com gente escolhida, vale para ela; sem, a vila escolhe quem é melhor.</summary>
    private PanelAction[] PeopleActions()
    {
        var chosen = _world.Units.FindAll(u => _map.Selected.Contains(u.Id));
        return [.. Enumerable.Range(0, Rules.DutyCount).Select(d =>
        {
            var duty = (Duty)d;
            var there = _world.Units.Count(u => u.Owner == _me && u.Job == duty);
            void Employ(int by) => Do(new RtsCommand(CommandKind.Employ, SelectedIds, X: by, Arg: chosen.Count > 0 && (by < 0 || chosen.TrueForAll(u => u.Job == duty)) ? -1 : d));
            return new PanelAction(Rules.Trades[d].Plural, there + (chosen.Count == 1 ? "  " + (chosen[0].Job == duty ? "✓ " : "") + ColonistList.Stars(chosen[0].SkillIn(duty)) : ""), "Clique: +1\nBotão direito: -1",
                chosen.Count > 0 && chosen.TrueForAll(u => u.Child) ? "Crianças não têm profissão." : null, () => Employ(1), () => Employ(-1), IconOf(TradeIcons[d]));
        })];
    }

    /// <summary>No centro da vila: abre a lista de adultos para escolher quem governa.</summary>
    private PanelAction CrownAction()
    {
        var ruler = _world.Units.Find(u => u.Owner == _me && u.Ruler);
        return new(ruler is null ? "Escolher rei" : _world.PersonOf(ruler).Woman ? "Rainha" : "Rei", ruler is null ? "Ninguém ▾" : _world.PersonOf(ruler).Name + " ▾", "+10 de satisfação. Herda o filho mais velho.",
            _world.Units.Exists(u => u.Owner == _me && !u.Child) ? null : "Ninguém disponível.", () =>
            {
                var adults = _world.Units.FindAll(u => u.Owner == _me && !u.Child).OrderBy(u => _world.PersonOf(u).Name).ToArray();
                if (adults.Length > 0) Pick(_panel, _panel.Pressed, [.. adults.Select(u => (_world.PersonOf(u).Name, u.Ruler, (Action)(() => Do(new RtsCommand(CommandKind.Crown, [u.Id], X: u.Ruler ? -1 : 1)))))]);
            }, Icon: IconOf(GameIcon.Crown));
    }

    /// <summary>Profissão, dom, o que faz agora e no que é bom.</summary>
    private string Card(Unit u)
    {
        var woman = _world.PersonOf(u).Woman;
        var gift = ColonistList.GiftOf(u.Gift, woman);
        var duties = Enumerable.Range(0, Rules.DutyCount).Select(d => (Duty)d).ToArray();
        var good = duties.Where(d => d != u.Job && u.SkillIn(d) > 0).OrderByDescending(u.SkillIn).Take(2).Select(d => $"{Rules.DutyNames[(int)d]} {ColonistList.Stars(u.SkillIn(d))}").ToArray();
        var likes = duties.Where(d => u.InterestIn(d) > 0).OrderByDescending(u.InterestIn).Take(2).Select(d => Rules.DutyNames[(int)d]).ToArray();
        return (u.Child ? "Criança" : u.Job is null ? "Sem profissão" : ColonistList.JobOf(u, woman)) + (gift == "" ? "" : "  ·  " + gift) + (u.Ruler ? woman ? "  ·  Rainha" : "  ·  Rei" : "") + (u.Prophet ? woman ? "  ·  Profetisa" : "  ·  Profeta" : "") + (u.BlessLeft > 0 ? $"\nBênção: {ColonistList.GiftOf(u.Blessing, woman)}, {Lasting(u.BlessLeft)}" : "") + "\n" + Describe(u)
            + (u.Weapon == Weapon.None ? "" : "\n" + Weapons.Of(u.Weapon).Name) + (likes.Length > 0 ? "\nGosta de " + string.Join(" e ", likes) : "") + (good.Length > 0 ? "\nTambém: " + string.Join(", ", good) : "");
    }

    // ---------- Fé ----------

    private (string Title, string Text) Faith(Player me)
    {
        var faith = me.Faith;
        var name = faith.Name ?? "Fé";
        if (faith.Level == 0) return (name, _world.CenterOf(_me) is null ? "Só na sua vila." : "Sem santuário");
        var prophet = _world.Units.Find(u => u.Owner == _me && u.Prophet);
        return (name, $"{faith.Points}/{faith.Room} de fé, +{_world.FaithPerMinute(_me)}/min\nNível {faith.Level}{(faith.Level < Beliefs.Levels.Length ? $", {faith.Progress}% do próximo" : "")}"
            + (prophet is null ? "" : $"\nProfeta: {_world.PersonOf(prophet).Name}") + (faith.ChaseLeft > 0 ? $"\nBoa caçada: {Lasting(faith.ChaseLeft)}" : "") + (_world.Resting(_me) ? "\nDia de descanso" : ""));
    }

    private static readonly GameIcon[] MiracleIcons = [GameIcon.Grow, GameIcon.Heart, GameIcon.Moon, GameIcon.Star, GameIcon.Bow, GameIcon.Bolt, GameIcon.NewPerson, GameIcon.Halo];
    private static readonly GameIcon[] DoctrineIcons = [GameIcon.Food, GameIcon.Fish, GameIcon.Cow, GameIcon.Idle, GameIcon.Basket, GameIcon.Study];
    private static readonly GameIcon[] GiftIcons = [GameIcon.Star, GameIcon.Cart, GameIcon.Travel, GameIcon.Shield, GameIcon.Study];
    private readonly Dictionary<int, Bitmap> _emblems = [];

    private Bitmap Emblem(Religion faith) => _emblems.TryGetValue(faith.Symbol * 8 + faith.Color, out var made) ? made : _emblems[faith.Symbol * 8 + faith.Color] = new SpriteSet(1).EmblemOf(faith.Symbol, faith.Color).ToBitmap();

    private void Cast(Miracle miracle, int x, int y, int person)
    {
        if (_game.Do(_world, new RtsCommand(CommandKind.Miracle, person == 0 ? null : [person], x, y, (int)miracle, X2: _choice)) is { } problem) Tell(problem);
        else { _map.DropTool(); _page = ""; }
        _moved = true;
        ShowPanels();
    }

    private PanelAction[] FaithActions(Player me)
    {
        var faith = me.Faith;
        void Open(string page) { _page = page; _map.DropTool(); ShowPanels(); }
        if (_page == "Doutrinas")
            return [.. Enumerable.Range(0, Beliefs.DoctrineCount).Select(i => (Doctrine)i).Select(d =>
            {
                var (spec, on, problem) = (Beliefs.Of(d), faith.Follows(d), _world.WhyNotDoctrine(_me, d));
                return new PanelAction(spec.Name, on ? $"Seguindo  ·  largar: {Beliefs.DropCost} fé" : $"+{spec.Bonus}% de fé", $"{spec.Help}\n+{spec.Bonus}% de fé\n{Beliefs.Of(spec.Helps).Name}: -{Beliefs.DoctrineSaving}%", problem, () =>
                {
                    if (problem is not null) { Tell(problem); return; }
                    if (on && !Dialogs.Confirm(this, $"Largar: {spec.Name}? Custa {Beliefs.DropCost} de fé.", "Largar")) return;
                    Do(new RtsCommand(CommandKind.Doctrine, X: on ? -1 : 1, Arg: (int)d));
                }, Icon: IconOf(DoctrineIcons[(int)d]));
            })];
        if (_page == "Religião")
        {
            var locked = faith.Level < Beliefs.LookLevel ? $"Religião nível {Beliefs.LookLevel}." : null;
            void Look(int symbol, int color, string? text = null, int? omen = null) => Do(new RtsCommand(CommandKind.Religion, X: (symbol + Beliefs.Symbols) % Beliefs.Symbols, Y: (color + Beliefs.Colors) % Beliefs.Colors, X2: omen ?? faith.Omen, Text: text));
            var chosen = _map.Selected.Count == 1 ? _world.Units.Find(u => _map.Selected.Contains(u.Id)) : null;
            var prophet = _world.Units.Find(u => u.Owner == _me && u.Prophet);
            return
            [
                new("Nome", faith.Name ?? "Sem nome", "", locked, () =>
                {
                    if (locked is not null) { Tell(locked); return; }
                    var before = _paused;
                    _paused = true;
                    if (Dialogs.Prompt(this, "Religião", "Nome", faith.Name ?? "") is { } text) Look(faith.Symbol, faith.Color, text);
                    _paused = before;
                    _held.Clear();
                    _last = _clock.Elapsed.TotalSeconds;
                }, Icon: IconOf(GameIcon.Scroll)),
                new("Símbolo", $"{faith.Symbol + 1}/{Beliefs.Symbols}", "", locked, () => Look(faith.Symbol + 1, faith.Color), () => Look(faith.Symbol - 1, faith.Color), Emblem(faith)),
                new("Cor", $"{faith.Color + 1}/{Beliefs.Colors}", "", locked, () => Look(faith.Symbol, faith.Color + 1), () => Look(faith.Symbol, faith.Color - 1), Emblem(faith)),
                new("Presságio", Beliefs.Omens[faith.Omen] + " ▾", "Avisa quando alguém corre perigo.", locked, () =>
                {
                    if (locked is not null) { Tell(locked); return; }
                    Pick(_panel, _panel.Pressed, [.. Beliefs.Omens.Select((name, i) => (name, i == faith.Omen, (Action)(() => Look(faith.Symbol, faith.Color, omen: i))))]);
                }, Icon: IconOf(GameIcon.View)),
                new("Profeta", prophet is null ? "Ninguém" : _world.PersonOf(prophet).Name, $"+{Beliefs.ProphetBonus}% de fé, milagres -{Beliefs.ProphetSaving}%", locked ?? (chosen is null ? "Escolha uma pessoa." : chosen.Child ? "Precisa ser um adulto." : null),
                    () => { if (chosen is null) Tell("Escolha uma pessoa."); else Do(new RtsCommand(CommandKind.Anoint, [chosen.Id], X: chosen.Prophet ? -1 : 1)); }, Icon: IconOf(GameIcon.Halo)),
            ];
        }
        if (_page == Beliefs.Of(Miracle.Revive).Name)
            return [.. _world.Graves.Where(g => g.Owner == _me).OrderByDescending(g => g.Left).Take(10).Select(g => new PanelAction(g.Name, Lasting(g.Left), "", _world.WhyNotCast(_me, Miracle.Revive), () => { _choice = g.Id; Cast(Miracle.Revive, 0, 0, 0); }, Icon: IconOf(GameIcon.NewPerson)))];
        if (_page != "")
            return [.. Enumerable.Range(1, (int)Gift.Genius).Select(i => new PanelAction(ColonistList.GiftOf((Gift)i, false), _map.Casting == _giving && _choice == i ? "Clique em alguém" : "", GiftHelp[i], _world.WhyNotCast(_me, _giving), () =>
            {
                if (_world.WhyNotCast(_me, _giving) is { } problem) { Tell(problem); return; }
                _choice = i;
                if (_map.Selected.Count == 1) Cast(_giving, 0, 0, _map.Selected.First()); else { _map.StartCasting(_giving); _moved = true; ShowPanels(); }
            }, Icon: IconOf(GiftIcons[i])))];
        return
        [
            .. Enumerable.Range(0, Beliefs.MiracleCount).Select(i => (Miracle)i).Select(m =>
            {
                var (spec, problem) = (Beliefs.Of(m), _world.WhyNotCast(_me, m));
                return new PanelAction(spec.Name, _map.Casting == m ? "Clique no mapa" : $"{faith.CostOf(m)} fé", spec.Help, problem, () =>
                {
                    if (problem is not null) { Tell(problem); return; }
                    (_giving, _choice) = (m, 0);
                    if (m == Miracle.Chase) Cast(m, 0, 0, 0);
                    else if (spec.Reach < 0) Open(spec.Name);
                    else { if (_map.Casting == m) _map.DropTool(); else _map.StartCasting(m); _moved = true; ShowPanels(); }
                }, Icon: IconOf(MiracleIcons[(int)m]));
            }),
            new("Doutrinas", $"{faith.Count}/{faith.Slots}", "", faith.Slots == 0 ? $"Religião nível {Beliefs.LookLevel}." : null, () => Open("Doutrinas"), Icon: IconOf(GameIcon.Scroll)),
            new("Religião", faith.Name ?? "", "", null, () => Open("Religião"), Icon: Emblem(faith)),
        ];
    }

    private static readonly string[] GiftHelp = ["", "Carrega 50% mais.", "Anda mais rápido.", "Luta melhor.", "Aprende no dobro da velocidade."];

    private void Study(Tech tech)
    {
        if (!_world.Players[_me].Knows(tech)) Do(new RtsCommand(CommandKind.Research, Arg: (int)tech));
    }

    private (string Title, string Text) Studying(Player me)
    {
        var queue = me.Plan.Count > 0 ? "\nDepois: " + string.Join(", ", me.Plan.Select(t => Techs.Of(t).Name)) : "";
        if (me.Research is not { } tech) return ("Pesquisa", me.Plan.Count > 0 ? $"{Techs.Of(me.Plan[0]).Name}: {_world.WhyNotResearch(_me, me.Plan[0])}" : "Nada sendo estudado.");
        var school = _world.Buildings.Exists(b => b.Owner == _me && b.Done && b.Kind == BuildingKind.School);
        var people = _world.Units.Count(u => u.Owner == _me && u.Order == Order.Study);
        return (Techs.Of(tech).Name, $"{me.Progress[(int)tech] * 100 / Techs.Of(tech).Work}%\n" + (!school ? "Falta a Casa do saber." : people == 0 ? "Ninguém está estudando." : people == 1 ? "1 estudando" : $"{people} estudando") + queue);
    }

    /// <summary>As que já dá para estudar, também pelas teclas numéricas.</summary>
    private PanelAction[] TechActions(Player me) =>
        [.. Enumerable.Range(0, Techs.Count).Select(i => (Tech)i).Where(t => !me.Knows(t) && Techs.Of(t).Needs.All(me.Knows)).Take(8).Select(t => new PanelAction(Techs.Of(t).Name,
            me.Research == t ? "Estudando" : Price(Techs.Of(t).Cost), Techs.Of(t).Help, _world.WhyNotResearch(_me, t), () => Study(t), Icon: IconOf(TechTree.IconFor(t))))];

    private string Describe(Unit u)
    {
        var doing = u.Returning ? (_world.CenterOf(_me) is null ? "Levando ao acampamento" : "Levando para a vila") : u.Order switch
        {
            Order.Move => u.Auto && u.Job == Duty.Guard ? "Rondando" : "Andando", Order.Build => "Construindo", Order.Tend => "Cuidando da plantação", Order.Mine => "Trabalhando na mina", Order.Study => "Estudando", Order.Craft => "Fazendo armas",
            Order.Leave => "Partindo em viagem", Order.Mount => "Indo montar", Order.Gather when u.Wants == NodeKind.Ruin => "Revirando as ruínas",
            Order.Board => "Indo para o barco", Order.Fence => _world.BridgeAt(u.Target % World.Size, u.Target / World.Size) > 0 ? "Fazendo a ponte" : "Fazendo a cerca", Order.Capture => "Buscando um animal", Order.Hunt => "Caçando", Order.Care => "Cuidando dos animais",
            Order.Gather when u.Wants == NodeKind.Fish => "Pescando", Order.Gather => "Coletando " + Rules.ResourceNames[(int)Rules.Yields(u.Wants)].ToLowerInvariant(),
            Order.Fight or Order.Attack => "Lutando", Order.Plunder => "Saqueando", Order.Convert => "Convertendo a vila", Order.Home => "Em casa", Order.Flee => "Fugindo!", Order.Clean => "Limpando sangue",
            Order.Treat => u.Target == u.Id ? "Cuidando da própria ferida" : _world.Units.Find(o => o.Id == u.Target) is { } hurt ? $"Cuidando de {_world.PersonOf(hurt).Name}" : "Cuidando de uma ferida",
            Order.Stroll or Order.Lounge when u.Loafing => u.Inside ? "À toa, em casa" : "À toa, passeando", Order.Stroll => "Passeando", Order.Lounge => "Em casa",
            _ => u.Drafted ? "Em combate" : u.Holding ? "Esperando ordens" : _world.Resting(_me) && u.Job != Duty.Guard ? "Descansando" : u.Loafing ? "À toa" : u.Child ? "Brincando" : "De guarda",
        };
        if (u.Boat != 0) doing += ", de barco";
        if (u.Mounted) doing += ", a cavalo";
        if (u.Child) doing = $"{doing}\nCresce em {(u.Growth + 599) / 600} min";
        if (u.Amount > 0) doing += $"\nCarrega {u.Amount} de {Items.Names[(int)u.Carries].ToLowerInvariant()}";
        if (u.Bleed > 0) doing += u.Gushing ? "\nSangrando muito!" : "\nSangrando pouco";
        if (u.Health < Unit.MaxHealth) doing += $"\nVida {u.Health}/{Unit.MaxHealth}";
        return u.Hungry ? doing + "\nCom fome" : doing;
    }

    private static string Price(int[] cost) => cost.Sum() == 0 ? "Grátis"
        : string.Join("  ", cost.Select((n, i) => (n, i)).Where(c => c.n > 0).Select(c => $"{c.n} {Rules.ResourceNames[c.i].ToLowerInvariant()}"));

    private PanelAction BuildAction(Player me, BuildingKind kind)
    {
        var spec = Rules.Of(kind);
        var problem = spec.Era > me.Era ? $"Precisa da era {Rules.Eras[spec.Era]}." : kind == BuildingKind.Dock && !me.Knows(Tech.Boats) ? "Precisa da pesquisa Barcos." : kind is BuildingKind.School or BuildingKind.Shrine or BuildingKind.Temple && _world.CenterOf(_me) is null ? "Só na sua vila." : me.CanPay(spec.Cost) ? null : "Faltam recursos.";
        return new PanelAction(spec.Name, spec.Era > me.Era ? $"Era {Rules.Eras[spec.Era]}" : Price(spec.Cost), spec.Help, problem, () =>
        {
            if (problem is not null) Tell(problem);
            else _map.StartPlacing(kind);
            _moved = true;
        }, Icon: PictureOf(kind));
    }

    private void ShowBuilding(Player me, Building b)
    {
        var name = b.Kind == BuildingKind.Center && _world.Players[b.Owner].Era > 0 ? "Centro da aldeia" : b.Spec.Name;
        if (b.Owner != _me) { ShowTheirs(name, b); return; }
        if (b.Kind == BuildingKind.Center)
        {
            _panel.Show(name, $"{me.Units}/{me.Room} colonos" + (b.Queue > 0 ? $"\nNa fila: {b.Queue}" : ""), Tabs, -1, "",
            [
                TrainAction(me, b),
                new PanelAction("Pesquisa", $"Era {Rules.Eras[me.Era]}", "", null, () => OpenTab(ResearchTab), Icon: IconOf(GameIcon.Study)),
                CrownAction(),
            ]);
            return;
        }
        if (b.Kind == BuildingKind.Camp)
        {
            _panel.Show(name, b.Spec.Help, Tabs, -1, "", ErrandActions(me));
            return;
        }
        var about = b.Kind switch
        {
            BuildingKind.Mine => $"{_world.WorkersOf(b)}/{_world.RoomFor(b)} trabalhando\n{_world.MetalAt(b.X, b.Y)}% metal, {100 - _world.MetalAt(b.X, b.Y)}% pedra",
            BuildingKind.School => $"{_world.WorkersOf(b)}/{_world.RoomFor(b)} estudando\n{Studying(me).Text}",
            BuildingKind.Dock => $"Barcos: {_world.BoatsOf(_me)}/{_world.DocksOf(_me) * Rules.BoatsPerDock}\n" + (b.Queue > 0 ? $"Na fila: {b.Queue}" : ""),
            BuildingKind.Bench => World.NextOf(b) is not Weapon.None and var making ? $"{Weapons.Of(making).Name}: {b.Training * 100 / Weapons.CraftWork}%" : "Nada encomendado",
            BuildingKind.Storage => $"Cabem {me.Space} de cada",
            BuildingKind.Hut or BuildingKind.House => $"{_world.InsideOf(b).Count} em casa" + (b.Queue > 0 ? $"\nNa fila: {b.Queue}" : ""),
            _ => b.Spec.Help,
        };
        var within = _world.InsideOf(b).Count;
        PanelAction[] own = !b.Done ? [] : b.Spec.Group == BuildingGroup.Housing ?
        [
            new("Colonos", within == 0 ? "Ninguém dentro" : $"{within} dentro ▾", "Shift: escolher vários", within == 0 ? "Ninguém dentro." : null, () => { if (_world.InsideOf(b).Count > 0) PickInside(b); }, Icon: IconOf(GameIcon.Everyone)),
            TrainAction(me, b),
        ] : b.Kind == BuildingKind.Bench ? [WeaponAction(me, b, Weapon.Club, GameIcon.Club), WeaponAction(me, b, Weapon.Knife, GameIcon.Knife)] : b.Kind == BuildingKind.Storage ? [.. Enumerable.Range(0, Rules.ResourceNames.Length).Select(i => StockAction(me, i))] : [];
        PanelAction[] boats = b is not { Done: true, Kind: BuildingKind.Dock } ? [] :
        [
            new("Fazer barco", Price(Rules.BoatCost), "", _world.BoatsOf(_me) + b.Queue >= _world.DocksOf(_me) * Rules.BoatsPerDock ? "Cais cheio." : me.CanPay(Rules.BoatCost) ? null : "Faltam recursos.",
                () => Do(new RtsCommand(CommandKind.Train, Arg: b.Id)), Icon: IconOf(GameIcon.Boat)),
        ];
        _panel.Show(name, b.Done ? about : $"{(b.Damaged ? "Danificada" : "Em obras")}: {b.Work * 100 / b.Spec.Work}%", Tabs, -1, "",
            [.. own, .. boats, new PanelAction(b.Done || b.Damaged ? "Demolir" : "Cancelar obra", b.Done || b.Damaged ? "Não devolve nada" : "Devolve tudo", "", null, () => Demolish(b), Icon: IconOf(GameIcon.Demolish))]);
    }

    /// <summary>Construção de outra vila: trocar, ou o que fazer dela com quem está em combate.</summary>
    private void ShowTheirs(string name, Building b)
    {
        var owner = _world.Players[b.Owner];
        var troops = _world.Units.Where(u => u.Owner == _me && u.Drafted).Select(u => u.Id).ToArray();
        var refused = _world.WhyNotAttack(_me, b.Owner) ?? (troops.Length == 0 ? "Ninguém em combate (R)." : null);
        var lord = _planet.LordOf(owner.Key);
        PanelAction Aim(string title, string detail, WarAim aim, GameIcon icon, string? problem) => new(title, detail, "", problem, () => { if (problem is null) Attack(troops, b.Id, b.Owner, aim); else Tell(problem); }, Icon: IconOf(icon));
        List<PanelAction> actions = [new("Trocar", "Recursos e animais", "", _world.WhyNotTrade(_me, b.Owner), () => OpenTrade(b.Owner), Icon: IconOf(GameIcon.Cart))];
        if (b is { Done: true, Spec.DropOff: true }) actions.Add(Aim("Saquear", "Levam o que couber", WarAim.Plunder, GameIcon.Basket, refused));
        if (b.Kind is not (BuildingKind.Center or BuildingKind.Camp)) actions.Add(Aim("Destruir", "", WarAim.Kill, GameIcon.Demolish, refused));
        if (b.Kind == BuildingKind.Center && _planet.Ending == Ending.OneGod) actions.Add(Aim("Converter", b.Claim > 0 ? $"{b.Claim * 100 / World.ConvertWork}%" : "Para o seu deus", WarAim.Convert, GameIcon.Halo, _world.WhyNotConvert(_me, b.Owner) ?? refused));
        _panel.Show(name, "De " + owner.Name + (_world.AtWar(_me, b.Owner) ? "\nEm guerra" : "") + (lord != owner.Key ? $"\nSegue o deus de {_planet.NameOf(lord)}" : ""), Tabs, -1, "", [.. actions]);
    }

    private PanelAction TrainAction(Player me, Building b) => new("Criar colono", b.Queue > 0 ? $"Na fila: {b.Queue}" : Price(Rules.VillagerCost), "Botão direito: tirar da fila\nNo mapa, botão direito: ponto de encontro",
        WhyNotTrain(me), () => Do(new RtsCommand(CommandKind.Train, Arg: b.Id)), () => { if (b.Queue > 0) Do(new RtsCommand(CommandKind.CancelTrain, Arg: b.Id)); }, IconOf(GameIcon.NewPerson));

    private PanelAction WeaponAction(Player me, Building b, Weapon weapon, GameIcon icon)
    {
        var spec = Weapons.Of(weapon);
        var used = _world.Units.Count(u => u.Owner == _me && u.Weapon == weapon);
        void Order(int by) => Do(new RtsCommand(CommandKind.Forge, X: (int)weapon, Y: by, Arg: b.Id));
        return new(spec.Name, b.Orders[(int)weapon] > 0 ? $"Na fila: {b.Orders[(int)weapon]}" : Price(spec.Cost), $"{spec.Help}\nEm uso: {used}   Guardadas: {me.Arms[(int)weapon]}\nBotão direito: tirar da fila",
            me.CanPay(spec.Cost) ? null : "Faltam recursos.", () => Order(1), () => { if (b.Orders[(int)weapon] > 0) Order(-1); }, IconOf(icon));
    }

    /// <summary>Só para ver: quanto há do recurso e, no menu, de cada item dele.</summary>
    private PanelAction StockAction(Player me, int resource)
    {
        var items = Enumerable.Range(Items.First(resource), Items.End(resource) - Items.First(resource)).Where(i => me.Stock[(Item)i] > 0).ToArray();
        return new(Rules.ResourceNames[resource], $"{me.Stock[resource]}/{me.Space}", string.Join("\n", items.Select(i => $"{Items.Names[i]}: {me.Stock[(Item)i]}")), null,
            () => { if (items.Length > 0) Pick(_panel, _panel.Pressed, [.. items.Select(i => ($"{Items.Names[i]}  {me.Stock[(Item)i]}", false, (Action)(() => { })))]); }, Icon: IconOf((GameIcon)resource));
    }

    private void Demolish(Building b)
    {
        if (b.Done && !Dialogs.Confirm(this, $"Demolir: {b.Spec.Name}? Os recursos gastos não voltam.", "Demolir")) return;
        Do(new RtsCommand(CommandKind.Demolish, Arg: b.Id));
    }

    // ---------- Teclado ----------

    protected override void OnPreviewKeyDown(PreviewKeyDownEventArgs e)
    {
        if (e.KeyCode is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Tab) e.IsInputKey = true;
        base.OnPreviewKeyDown(e);
    }

    /// <summary>Antes de Tab e das setas mudarem o foco: a caixa de quantidade da expedição.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => _trip.Visible && _trip.Type(keyData) || base.ProcessCmdKey(ref msg, keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Menu) { e.Handled = true; ShowSoil(); return; } // Alt mostra o solo, em vez de abrir o menu da janela
        var first = _held.Add(e.KeyCode);
        if (!first || e.Alt) return;
        switch (e.KeyCode)
        {
            case >= Keys.D1 and <= Keys.D9: if (PanelOut) _panel.Press(e.KeyCode - Keys.D1, e.Shift); break;
            case >= Keys.NumPad1 and <= Keys.NumPad9: if (PanelOut) _panel.Press(e.KeyCode - Keys.NumPad1, e.Shift); break;
            case Keys.Q or Keys.E: OpenTab(_tab + (e.KeyCode == Keys.E ? 1 : -1)); break;
            case Keys.Escape: PutAway(); return;
            case Keys.Back:
                if (_map.HasTool) _map.DropTool();
                else if (_trade.Visible) _trade.Visible = false;
                else if (_trip.Visible) _trip.Visible = false;
                else if ((_tab is ResearchTab or WorldTab || _tab == PeopleTab && _map.Selected.Count == 0) && _map.SelectedBuilding == 0) { OpenTab(0); break; }
                else if (_group != BuildingGroup.None && _map.SelectedBuilding == 0) _group = BuildingGroup.None;
                else if (_page != "" && _map.SelectedBuilding == 0) _page = "";
                else if (_map.Lens != Lens.None) _map.Lens = Lens.None;
                else { _map.Selected.Clear(); _map.SelectedBuilding = _map.SelectedAnimal = _map.SelectedArea = 0; }
                break;
            case Keys.Tab: NextIdle(); break;
            case Keys.H: GoHome(); _map.Selected.Clear(); _map.SelectedBuilding = _world.HomeOf(_me)?.Id ?? 0; break;
            case Keys.X: Unselect(); break;
            case Keys.Z when _map.Selected.Count > 0: Do(new RtsCommand(CommandKind.Stop, SelectedIds)); break;
            case Keys.L when _map.Selected.Count > 0: Do(new RtsCommand(CommandKind.Release, SelectedIds)); break;
            case Keys.R: ToggleDraft(); break;
            case Keys.F2: Rename(); break;
            case Keys.C: OpenTab(_tab == PeopleTab ? 0 : PeopleTab); break;
            case Keys.Delete when _map.SelectedArea != 0: Do(new RtsCommand(CommandKind.EraseArea, Arg: _map.SelectedArea)); break;
            case Keys.Delete when _world.FindBuilding(_map.SelectedBuilding) is { } b && b.Owner == _me && b.Kind is not (BuildingKind.Center or BuildingKind.Camp): Demolish(b); break;
            case Keys.M: OpenTab(_tab == WorldTab ? 0 : WorldTab); break;
            case Keys.F8: ToggleFold(); break;
            case Keys.P: if (_game.IsShared) Tell("Com amigos, o jogo não para."); else _paused = !_paused; break;
            case Keys.F1: ShowHelp(); break;
            case Keys.F11: ToggleFull(); return;
            case Keys.F9: SetView(_view == GameView.Overlay ? GameView.Window : GameView.Overlay); return;
            case Keys.F5 when _view != GameView.Overlay: Tell("Só no Overlay (F9)."); break;
            case Keys.F5 when _view == GameView.Overlay: NewPicture(); Tell("Fundo trocado pela tela de agora."); break;
            case Keys.F6: NextScreen(); break;
            case Keys.N when e.Control: NewWorld(); break;
            case Keys.Add or Keys.Oemplus: _map.Zoom++; break;
            case Keys.Subtract or Keys.OemMinus: _map.Zoom--; break;
            default: return;
        }
        _moved = true;
        ShowPanels();
    }

    /// <summary>Some da tela e, sem amigos no jogo, para no tempo: ninguém ataca a vila sem o jogador ver. Volta pela aba Jogos ou pelo ícone perto do relógio.</summary>
    private void PutAway()
    {
        if (!_lobby.IsForFriends(_planet)) _timer.Stop(); // com amigos, continua avisando que está aberto
        _held.Clear();
        Save();
        Hide();
    }

    /// <summary>Mostra o jogo de novo, se estava minimizado, e o traz para a frente.</summary>
    public void Return()
    {
        if (!Visible)
        {
            if (_view == GameView.Overlay) NewPicture();
            _last = _clock.Elapsed.TotalSeconds;
            _moved = true;
            Show();
            _timer.Start();
            ShowPanels();
        }
        Activate();
    }

    /// <summary>Solta tudo o que está escolhido. Quem esperava ali ou ia aonde foi mandado volta ao seu trabalho.</summary>
    private void Unselect()
    {
        var waiting = _world.Units.Where(u => _map.Selected.Contains(u.Id) && (u.Holding || u is { Order: Order.Move, Auto: false, Post: < 0 })).Select(u => u.Id).ToArray();
        if (waiting.Length > 0) _game.Do(_world, new RtsCommand(CommandKind.Release, waiting));
        _map.DropTool();
        _map.Selected.Clear();
        _map.SelectedBuilding = _map.SelectedAnimal = _map.SelectedArea = 0;
    }

    private void ShowHelp()
    {
        var before = _paused;
        _paused = true;
        Dialogs.Notice(this, "MAPA\nBotão esquerdo: escolher (arraste para vários, dois cliques para todos na tela)\nBotão direito: construir, andar, embarcar, montar ou atacar. Em árvores, pedras, plantações e animais, abre as tarefas dali\nSem ninguém escolhido, vai quem estiver mais perto\nArrastar com o botão direito ou do meio, WASD, setas ou borda da tela: mover a câmera\nRoda: aproximar   ·   Alt: ver o que há ali e o solo\n\n" +
            "COLONOS\nCom profissão, cada um trabalha sozinho no que estiver mais perto. ★ a ★★★: prática\nBotão direito em uma área: trabalhar nela. Com guardas: vigiar aquele ponto\nNovos colonos: clique no centro da vila ou em uma cabana\nAmpulheta: à toa. Clique na casa para ver quem está dentro\nA madeira só vem quando a árvore cai. O que sobra fica no chão até alguém buscar\n\n" +
            "ÁREAS (clique em uma para mudar)\nPreferida: vem primeiro\nImportante: saem só para obras ou, os guardas, em um ataque\nExclusiva: nunca saem, nem para fugir\n\n" +
            "PERIGO\n!: fugindo ou lutando. Gota: sangrando muito, precisa de cuidado\nOnças caçam animais e, famintas, gente. À noite, longe da luz, ousam mais\nAdultos juntos revidam juntos. Guardas espantam onças, mas às vezes elas se irritam\nAtaques são avisados antes e crescem com a vila\n\n" +
            "SATISFAÇÃO (rosto na barra de cima)\nAbaixo de 35% o trabalho fica mais lento; abaixo de 15% só se cuida da comida\nRei ou rainha: clique no centro da vila\n\n" +
            "EXPEDIÇÕES\nCom objetivo, juntam o que foram buscar e voltam sozinhas\nFora da vila só se monta o que é leve\n\n" +
            "AMIGOS\nConvide na aba Mundo ou na aba Jogos. Cada um tem a própria região; para visitar, mande uma expedição\nA vila de quem sai fica parada e fechada. Com amigos, o jogo não pausa nem minimizado\n\n" +
            "COMBATE (tecla R)\nBotão direito: atacar, saquear ou andar. Arrastar o botão direito: formar fila\nParados, atacam quem entrar no alcance. Círculo vermelho: inimigo\nVila nova fica protegida por 15 minutos. Trocas: clique no centro ou no acampamento do outro\nUm só deus: sem templos e sem defensores, o centro de uma vila pode ser convertido\n\n" +
            "NOTÍCIAS (borda direita)\nClique para ver, botão direito para dispensar\n\n" +
            "FÉ\nSantuários e templos juntam fé, que paga os milagres. À noite ela cresce mais rápido\nO nível conta a fé já ganha: gastar não o diminui\nDoutrinas dificultam a vida, mas dão mais fé e barateiam um milagre\n\n" +
            "TECLAS\n1 a 9: botões do painel   ·   Q e E: trocar de aba\nC: colonos   ·   M: mapa-múndi   ·   H: centro da vila\nTab: próximo à toa   ·   X: soltar tudo   ·   Z: parar   ·   R: combate   ·   L: liberar   ·   F2: renomear\nShift: escolher ou construir vários   ·   Delete: demolir ou apagar a área\nP: pausar   ·   F8: esconder o painel   ·   Ctrl+N: mundo novo   ·   Esc: minimizar   ·   Backspace: voltar\n" +
            "F5: trocar o fundo   ·   F6: outra tela   ·   F9: Overlay   ·   F11: tela cheia   ·   Ctrl+roda: transparência\n\nA vila é salva a cada minuto e ao fechar.");
        _paused = before;
        _last = _clock.Elapsed.TotalSeconds;
    }

    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); _held.Remove(e.KeyCode); if (e.KeyCode == Keys.Menu) { e.Handled = true; ShowSoil(); } }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); _held.Clear(); _soil.Visible = false; }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (ModifierKeys.HasFlag(Keys.Control)) { SetFade(_fade - Math.Sign(e.Delta) * 5); return; }
        if (_trade.Visible && _trade.Bounds.Contains(PointToClient(Cursor.Position))) { _trade.Scroll(Math.Sign(e.Delta) * (ModifierKeys.HasFlag(Keys.Shift) ? 10 : 1)); return; }
        if (_trip.Visible && _trip.Bounds.Contains(PointToClient(Cursor.Position))) { _trip.Scroll(-Math.Sign(e.Delta)); return; }
        if (_people.Visible && _people.Bounds.Contains(PointToClient(Cursor.Position))) { _people.Scroll(-Math.Sign(e.Delta)); return; }
        _map.ZoomAt(_map.Zoom + Math.Sign(e.Delta), _map.PointToClient(PointToScreen(e.Location)));
        _moved = true;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        Save();
        _game.Leave();
        try { if (_store.VillageFade != _fade) _store.VillageFade = _fade; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* só uma preferência */ }
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _menu.Dispose();
            foreach (var picture in _pictures.Values.Concat(_icons).Concat(_emblems.Values)) picture.Dispose();
            _horse?.Dispose();
            _shot?.Dispose();
            foreach (var picture in _picturesOf.Values) picture?.Dispose();
        }
        base.Dispose(disposing);
    }
}
