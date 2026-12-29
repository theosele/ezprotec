using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using EzProtec.Core;
using EzProtec.Core.Rts;
using EzProtec.Security;

namespace EzProtec.UI.Rts;

/// <summary>
/// Jogo de vila. No Modo Overlay, em tela cheia e sem borda, com o print alinhado ao monitor: a vila parece estar em cima das janelas.
/// No Modo Janela, em uma janela comum, com o chão desenhado. Liga o mundo à tela: traduz cliques em <see cref="RtsCommand"/>, dá os passos da simulação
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
    private readonly SoilTip _soil = new() { Visible = false };
    private readonly ItemList _items = new() { Visible = false };
    private int _itemsOf = -1;
    private bool _onMap;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly HashSet<Keys> _held = [];
    private Rectangle _screen = Screen.FromPoint(Cursor.Position).Bounds;
    private bool _following, _windowed;
    private int _fade; // a do Modo Overlay
    public int Fade => _fade;

    private Planet _planet = null!;
    private World _world = null!; // a região na tela
    private (int X, int Y) _destination;
    private readonly int[] _cargo = new int[5];
    private int _herd;
    private bool _fresh;
    private int _me;
    private double _last, _owed, _lastSave, _noteUntil;
    private string _note = "";
    private bool _paused, _moved = true, _saveFailed;
    private int _quiet, _lastIdle;

    private static readonly string[] Tabs = ["Construções", "Ações", "Áreas", "Aldeões", "Animais", "Pesquisa", "Visualizador", "Mundo"];
    private const int AnimalTab = 4, ResearchTab = 5, LensTab = 6, WorldTab = 7;
    private static readonly string[] LensNames = ["", "Solo", "Minérios", "Peixes", "Áreas"];
    private static readonly string[] Levels = ["Nunca", "Baixa", "Normal", "Alta"];
    private static readonly string[] Pages = ["", "Tarefas", "Prioridades"]; // da aba Aldeões
    private static readonly string[] LensHelp =
    [
        "", "Verde: fértil. Oliva: comum.\nAmarelo: areia. Roxo: rocha, bom para minas.",
        "Rocha: quanto mais laranja, mais metal; quanto mais cinza, mais pedra.", "Amarelo: cardumes. Azul-escuro: água funda.\nPescar demais em um lugar faz os peixes demorarem mais a voltar.",
        "Arraste para marcar. Quem está livre trabalha nelas sozinho.",
    ];
    private static readonly string[] Groups = ["", "Moradia", "Produção", "Armazenamento", "Conhecimento", "Água"]; // na ordem de BuildingGroup
    private int _tab, _page;
    private BuildingGroup _group;
    private readonly Dictionary<BuildingKind, Bitmap> _pictures = [];
    private readonly Bitmap[] _icons = [.. Enum.GetValues<GameIcon>().Select(GameIcons.Draw)];

    public VillageForm(ChatStore store)
    {
        _store = store;
        Text = "EzProtec - Conquistadores";
        StartPosition = FormStartPosition.Manual;
        _windowed = store.VillageWindowed;
        _fade = Math.Clamp(store.VillageFade, 0, MapView.MaxFade);
        BackColor = Color.Black;
        KeyPreview = true;
        Controls.AddRange([_soil, _items, _bar, _panel, _minimap, _tree, _realm, _map]); // o mapa por último, embaixo das barras

        PlaceWindow();
        _map.SelectionChanged += () => { _moved = true; ShowPanels(); };
        _map.Commanded += OnCommand;
        _map.AnimalCommanded += OnAnimal;
        _map.Placed += OnPlaced;
        _map.DemolishChosen += b => { if (b.Owner == _me && b.Kind is not (BuildingKind.Center or BuildingKind.Camp)) Demolish(b); else Tell("Essa construção não pode ser demolida."); };
        _panel.TabChosen += OpenTab;
        _map.ZoneDrawn += (kind, from, to) => Do(new RtsCommand(CommandKind.Zone, X: from.X, Y: from.Y, Arg: (int)kind, X2: to.X, Y2: to.Y));
        _panel.BackChosen += () => { _group = BuildingGroup.None; _page = 0; ShowPanels(); };
        _map.MouseMove += (_, _) => _moved |= _map.HasTool || MouseButtons != MouseButtons.None;
        _map.MouseMove += (_, _) => { _onMap = true; ShowSoil(); };
        _map.MouseLeave += (_, _) => { _onMap = false; ShowSoil(); };
        _bar.ResourceHovered += (resource, x) => { _itemsOf = resource; _items.Location = new Point(_bar.Left + x, _bar.Bottom + LogicalToDeviceUnits(2)); ShowItems(); };
        _minimap.Chosen += (x, y) => { _map.LookAt(x, y); _moved = true; };
        _timer.Tick += (_, _) => Beat();
        _bar.CloseRequested += Close;
        _bar.FadeChosen += SetFade;
        _bar.ModeRequested += () => SetWindowed(!_windowed);
        _tree.Chosen += Study;
        _bar.Under = _panel.Under = _minimap.Under = _tree.Under = _realm.Under = _soil.Under = _items.Under = _map;
        _realm.Chosen += (x, y) => { _destination = (x, y); ShowPanels(); };
        _realm.Opened += (x, y) => { if (WhyNotView(x, y) is { } problem) Tell(problem); else View(x, y); };
        _map.BackgroundChanged += RepaintPanels;
        Tell("F1 mostra os controles. Esc fecha e salva.");
        Open(LoadPlanet());
    }

    // ---------- Mundo ----------

    private Planet LoadPlanet()
    {
        try
        {
            if (_store.LoadVillage() is { } data) return Planet.Load(data);
            _fresh = true;
        }
        catch (Exception e) when (e is InvalidDataException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            // Guarda o arquivo ruim em vez de gravar por cima dele.
            _store.SetVillageAside();
            Tell("A vila salva não pôde ser aberta. Uma nova foi criada, e a antiga ficou guardada.");
        }
        return new Planet((uint)Random.Shared.NextInt64(uint.MaxValue), WorldKind.Normal);
    }

    private void Open(Planet planet)
    {
        _planet = planet;
        planet.Join(_store.Identity.Id, _store.MyName);
        var (x, y) = planet.HomeOf(_store.Identity.Id)!.Value;
        View(x, y);
        // Se a vila ficou vazia, mostra onde há gente.
        if (_world.Units.Count == 0 && planet.Live.FirstOrDefault(w => WhyNotView(w.RegionX, w.RegionY) is null) is { } busy) View(busy.RegionX, busy.RegionY);
    }

    private int IndexIn(World world) => world.Players.FindIndex(p => p.Key == _store.Identity.Id);

    /// <returns>Null se dá para ver a região: a da vila ou onde há alguém dela.</returns>
    private string? WhyNotView(int x, int y) => _planet.HomeOf(_store.Identity.Id) == (x, y) || _planet.Live.Any(w => (w.RegionX, w.RegionY) == (x, y) && w.Units.Exists(u => u.Owner == IndexIn(w))) ? null : "Você não tem ninguém nessa região.";

    /// <summary>Passa a mostrar outra região; as demais com gente continuam andando.</summary>
    private void View(int x, int y)
    {
        _planet.Viewed = _destination = (x, y);
        _world = _planet.Region(x, y);
        _me = IndexIn(_world);
        (_map.World, _map.Me) = (_world, _me);
        _map.SelectedAnimal = 0;
        _map.Selected.Clear();
        _map.SelectedBuilding = 0;
        _map.StartPlacing(null);
        GoHome();
    }

    private void Save()
    {
        _lastSave = _clock.Elapsed.TotalSeconds;
        try { _store.SaveVillage(_planet.Save()); _saveFailed = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!_saveFailed) Tell("Não foi possível salvar a vila: " + e.Message);
            _saveFailed = true;
        }
    }

    private void NewWorld()
    {
        if (Dialogs.NewVillage(this, _fresh ? "" : "Começar um mundo novo apaga a vila atual e tudo o que há nas outras regiões. Não é possível desfazer.\n\n") is not { } chosen) return;
        Open(new Planet(chosen.Seed, chosen.Kind));
        Save();
        _moved = true;
    }

    private void Do(RtsCommand command)
    {
        if (_world.Apply(_me, command) is { } problem) Tell(problem);
        _moved = true;
        ShowPanels();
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

    public void SetWindowed(bool on)
    {
        if (on == _windowed) return;
        if (!on) _screen = Screen.FromControl(this).Bounds;
        _windowed = on;
        _following = true; // a troca mexe na janela várias vezes; não é o Windows mudando de tela
        PlaceWindow();
        _following = false;
        try { _store.VillageWindowed = on; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* só uma preferência */ }
        Tell(on ? "Modo Janela. F11 volta para o Overlay." : "Modo Overlay. F11 abre em uma janela.");
        _moved = true;
        ShowPanels();
        RepaintPanels();
    }

    /// <summary>Borda, lugar e fundo do modo escolhido.</summary>
    private void PlaceWindow()
    {
        if (_windowed)
        {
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
        _map.Solid = _windowed;
        _map.Fade = _windowed ? 0 : _fade;
        _map.SetBackground(_windowed ? null : TakePicture());
    }

    public void SetFade(int percent)
    {
        percent = Math.Clamp(percent, 0, MapView.MaxFade);
        if (_windowed) { Tell("A transparência é do Modo Overlay (F11)."); return; }
        if (percent == _fade) return;
        _fade = _map.Fade = percent;
        _moved = true;
        RepaintPanels();
    }

    private void RepaintPanels() { _bar.Invalidate(); _panel.Invalidate(); _minimap.Invalidate(); _tree.Invalidate(); _soil.Invalidate(); _items.Invalidate(); }

    /// <summary>O Windows (Win+Shift+seta, escala, resolução) ou o F6 mudou a janela: ocupa a tela nova e usa o print dela.</summary>
    private void FollowScreen()
    {
        if (_windowed || _following || !_timer.Enabled || IsDisposed) return;
        _following = true;
        // Depois da mudança terminar; no meio dela o tamanho ainda é o antigo.
        BeginInvoke(() =>
        {
            _following = false;
            if (IsDisposed || _windowed) return;
            var screen = Screen.FromControl(this).Bounds;
            var changed = screen != _screen;
            _screen = screen;
            if (Bounds != screen) Bounds = screen;
            if (changed) _map.SetBackground(TakePicture());
            _moved = true;
        });
    }

    private void NextScreen()
    {
        if (_windowed) { Tell("No Modo Janela, arraste a janela para a outra tela."); return; }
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
        if (!_fresh) return;
        _paused = true;
        NewWorld(); // cancelar fica com um mundo normal sorteado
        _fresh = _paused = false;
        _last = _clock.Elapsed.TotalSeconds;
    }

    private void Beat()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var passed = Math.Min(now - _last, 0.5); // depois de uma pausa longa do computador, não tenta recuperar tudo
        _last = now;
        var active = ActiveForm == this;
        if (active) MoveCamera((float)passed);

        var ticked = false;
        if (!_paused)
        {
            for (_owed += passed * Rules.TicksPerSecond; _owed >= 1; _owed--) { _planet.Tick(); ticked = true; }
            if (now - _lastSave > SaveEverySeconds) Save();
        }
        if (ticked)
        {
            foreach (var world in _planet.Live)
            {
                foreach (var (player, text) in world.Notices) if (player == IndexIn(world)) Tell(world == _world ? text : $"{world.Info.Name}: {text}");
                world.Notices.Clear();
            }
            foreach (var (key, text) in _planet.Notices) if (key == _store.Identity.Id) Tell(text);
            _planet.Notices.Clear();
        }
        if (ticked && _planet.Time % 3 == 0) ShowPanels(); // cliques e teclas já atualizam na hora
        else if (_moved) _minimap.Show(_world, _map.Visible01, _map.ShownLens);
        if (!Visible || Guard == GuardLevel.None) return;

        // Com alguém andando, desenha sempre; com tudo parado, só para o fogo mexer.
        // Sem o foco, um quadro por passo basta: o jogo está ao lado enquanto a pessoa faz outra coisa.
        _quiet++;
        var walking = !_paused && (_map.Lively || _world.Units.Exists(u => u.Walking));
        if (!(_moved || (active ? walking || (ticked && _quiet >= 3) : ticked))) return;
        _moved = false;
        _quiet = 0;
        _map.Render(_paused ? 0 : (float)_owed);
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
        int side = LogicalToDeviceUnits(164), gap = LogicalToDeviceUnits(10), width = ClientSize.Width, height = ClientSize.Height;
        int bar = Math.Min(width, LogicalToDeviceUnits(1360)), panel = Math.Min(width - side - 3 * gap, LogicalToDeviceUnits(1120));
        _map.SetBounds(0, 0, width, height);
        _bar.SetBounds((width - bar) / 2, 0, bar, LogicalToDeviceUnits(36));
        _minimap.SetBounds(gap, height - side - gap, side, side);
        _panel.SetBounds(Math.Max(side + 2 * gap, (width - panel) / 2), height - side - gap, Math.Max(1, panel), side);
        var tree = Math.Min(height - side - 3 * gap - LogicalToDeviceUnits(36), LogicalToDeviceUnits(360));
        _tree.SetBounds(_panel.Left, _panel.Top - gap - tree, _panel.Width, Math.Max(1, tree));
        _realm.Bounds = _tree.Bounds;
        _moved = true;
    }

    // ---------- Ordens ----------

    private int[] SelectedIds => [.. _map.Selected];

    private void OnCommand(int x, int y)
    {
        if (_map.Selected.Count > 0) Do(new RtsCommand(CommandKind.Order, SelectedIds, x, y));
        else if (_world.FindBuilding(_map.SelectedBuilding) is { Kind: BuildingKind.Center } center && center.Owner == _me)
            Do(new RtsCommand(CommandKind.Rally, X: x, Y: y, Arg: center.Id));
    }

    /// <summary>Selvagem: captura, ou caça se foi marcado para isso. Da vila: colhe o que ele dá ou o traz de volta.</summary>
    private void OnAnimal(Animal a)
    {
        if (a is { Kind: AnimalKind.Horse, Dead: false, Adult: true, Task: not AnimalTask.Hunt } && a.Owner == _me) { Do(new RtsCommand(CommandKind.Mount, SelectedIds, Arg: a.Id)); return; }
        Do(new RtsCommand(CommandKind.Animal, SelectedIds, Arg: a.Id,
        X: (int)(a.Task == AnimalTask.Hunt || a.Dead ? AnimalTask.Hunt : a.Owner == _me && (a.Ready || _world.IsKept(a)) ? AnimalTask.None : AnimalTask.Capture)));
    }

    private void OnPlaced(BuildingKind kind, int x, int y, bool more)
    {
        var builders = SelectedIds;
        // Sem ninguém selecionado, vai o mais próximo, de preferência um que esteja à toa.
        if (builders.Length == 0)
            builders = [.. _world.Units.Where(u => u.Owner == _me && u.Order != Order.Build)
                .OrderBy(u => (u.Order == Order.Idle ? 0 : 200) + PathFinder.Distance(u.X - x, u.Y - y)).Take(1).Select(u => u.Id)];
        Do(new RtsCommand(CommandKind.Place, builders, x, y, (int)kind));
        if (more && !_world.Players[_me].CanPay(Rules.Of(kind).Cost)) _map.StartPlacing(null);
    }

    private void GoHome()
    {
        var home = _world.HomeOf(_me)!;
        _map.LookAt(home.X + home.Spec.Size / 2f, home.Y + home.Spec.Size / 2f);
        _moved = true;
    }

    private void NextIdle()
    {
        var idle = _world.Units.FindAll(u => u.Owner == _me && u.Order == Order.Idle);
        if (idle.Count == 0) { Tell("Ninguém está à toa."); return; }
        var unit = idle[_lastIdle++ % idle.Count];
        _map.Selected.Clear();
        _map.SelectedBuilding = 0;
        _map.Selected.Add(unit.Id);
        _map.LookAt(unit.X, unit.Y);
        _moved = true;
        ShowPanels();
    }

    // ---------- Painéis ----------

    private void ShowItems()
    {
        if (_itemsOf >= 0) _items.Show(_planet, _world, _me, _itemsOf);
        if (_items.Visible != _itemsOf >= 0) _items.Visible = _itemsOf >= 0;
    }

    /// <summary>Só com o solo à mostra; perto das bordas o quadro passa para o outro lado do ponteiro.</summary>
    private void ShowSoil()
    {
        var (mouse, x, y) = _map.Pointed;
        var show = _onMap && _map.ShownLens == Lens.Soil && World.Inside(x, y) && MouseButtons == MouseButtons.None;
        if (show)
        {
            _soil.Show(_world, x, y);
            int gap = LogicalToDeviceUnits(18), left = mouse.X + gap, top = mouse.Y + gap;
            _soil.Location = new Point(left + _soil.Width > ClientSize.Width ? mouse.X - gap - _soil.Width : left, top + _soil.Height > ClientSize.Height ? mouse.Y - gap - _soil.Height : top);
        }
        if (_soil.Visible != show) _soil.Visible = show;
    }

    private void ShowPanels()
    {
        ShowItems();
        ShowSoil();
        _map.Selected.RemoveWhere(id => !_world.Units.Exists(u => u.Id == id));
        var building = _world.FindBuilding(_map.SelectedBuilding);
        if (building is null) _map.SelectedBuilding = 0;
        if (_clock.Elapsed.TotalSeconds > _noteUntil) _note = "";
        var animal = _world.FindAnimal(_map.SelectedAnimal);
        if (animal is null) _map.SelectedAnimal = 0;
        var me = _world.Players[_me];
        _bar.Show(me, _world.Units.Count(u => u.Owner == _me && u.Order == Order.Idle), _note, _paused);
        _minimap.Show(_world, _map.Visible01, _map.ShownLens);

        var tree = _tab == ResearchTab && building is null && animal is null;
        if (tree) _tree.Show(_world, _me, _icons);
        if (_tree.Visible != tree) _tree.Visible = tree;
        var realm = _tab == WorldTab && building is null && animal is null;
        if (realm) _realm.Show(_planet, _store.Identity.Id, (_world.RegionX, _world.RegionY), _destination);
        if (_realm.Visible != realm) _realm.Visible = realm;

        if (building is not null) ShowBuilding(me, building);
        else if (animal is not null) ShowAnimal(animal);
        else
        {
            var units = _world.Units.FindAll(u => _map.Selected.Contains(u.Id));
            var (title, text) = units.Count switch
            {
                0 => (_world.CenterOf(_me) is null ? _world.Info.Name : me.Name, "Arraste para escolher aldeões e clique com o botão direito em árvores, frutas ou pedras.\nF1 mostra todos os controles."),
                1 => (_world.PersonOf(units[0]).Name, Describe(units[0]) + "\n" + Talents(units[0])),
                _ => ($"{units.Count} aldeões", string.Join("\n", units.GroupBy(u => Describe(u).Split('\n')[0]).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Count()}  {g.Key}"))),
            };
            var actions = _tab switch { 0 => BuildActions(me), 1 => GeneralActions(), 2 => ZoneActions(me), 3 => PeopleActions(), AnimalTab => AnimalActions(), ResearchTab => TechActions(me), WorldTab => TravelActions(me), _ => LensActions() };
            if (_map.ShownLens is not Lens.None and var lens && (_tab is 2 or LensTab || _map.HasTool))
                (title, text) = (LensNames[(int)lens], (_map.LensInfo() + "\n" + LensHelp[(int)lens]).Trim());
            if (_tab == AnimalTab && _map.Selected.Count == 0) (title, text) = Herds(me);
            if (_tab == ResearchTab) (title, text) = Studying(me);
            if (_tab == WorldTab) (title, text) = Trip();
            _panel.Show(title, text, Tabs, _tab, _tab == 0 ? Groups[(int)_group] : Pages[_page], actions);
        }
    }

    private void OpenTab(int tab)
    {
        // Clicar de novo na aba aberta volta ao começo dela.
        _tab = (tab + Tabs.Length) % Tabs.Length;
        _group = BuildingGroup.None;
        _page = 0;
        _map.ShowZones = _tab is 2 or AnimalTab;
        _map.SelectedBuilding = _map.SelectedAnimal = 0;
        _map.DropTool();
        if (_tab == WorldTab)
        {
            // Sugere comida para o caminho.
            Array.Clear(_cargo);
            _herd = 0;
            _cargo[0] = Math.Min(_world.Players[_me].Stock[0], 10 * _map.Selected.Count);
        }
        _moved = true;
        ShowPanels();
    }

    // ---------- Viagens ----------

    private List<Unit> Travelers => _world.Units.FindAll(u => _map.Selected.Contains(u.Id));

    private static string Lasting(int ticks) => ticks < 600 ? $"{ticks / 10} s" : ticks % 600 < 60 ? $"{ticks / 600} min" : $"{ticks / 600} min {ticks % 600 / 10} s";

    private (string Title, string Text) Trip()
    {
        var going = Travelers;
        var cells = Planet.Distance(_world.RegionX, _world.RegionY, _destination.X, _destination.Y);
        var text = going.Count == 0 ? "Escolha no mapa quem vai viajar e, aqui, o destino e a carga."
            : cells == 0 ? $"{(going.Count == 1 ? "1 pessoa" : $"{going.Count} pessoas")}. Escolha o destino no mapa-múndi."
            : $"{(going.Count == 1 ? "1 pessoa" : $"{going.Count} pessoas")}, {Lasting(Planet.TravelTicks(cells, going.TrueForAll(u => u.Mounted), false))} de viagem depois da borda.\nCarga: {_cargo.Sum()} de {World.CargoRoom(going)}.";
        foreach (var c in _planet.Caravans.Where(c => c.Key == _store.Identity.Id).Take(2)) text += $"\nCaravana chega a {_planet.InfoOf(c.Group.ToX, c.Group.ToY).Name} em {Lasting(c.Left)}.";
        return (_planet.InfoOf(_destination.X, _destination.Y).Name, text);
    }

    private PanelAction[] TravelActions(Player me)
    {
        var going = Travelers;
        var (x, y) = _destination;
        var problem = going.Count == 0 ? "Escolha quem vai: feche esta aba, selecione no mapa e volte." : (x, y) == (_world.RegionX, _world.RegionY) ? "Escolha outra região como destino."
            : _cargo.Sum() > World.CargoRoom(going) ? $"É carga demais: esse grupo leva até {World.CargoRoom(going)}." : null;
        var view = (x, y) == (_world.RegionX, _world.RegionY) ? "Já está na tela." : WhyNotView(x, y);
        PanelAction Load(int i)
        {
            _cargo[i] = Math.Min(_cargo[i], me.Stock[i]);
            void Change(int by) { _cargo[i] = Math.Clamp(_cargo[i] + by, 0, me.Stock[i]); ShowPanels(); }
            return new PanelAction(Rules.ResourceNames[i], $"{_cargo[i]} de {me.Stock[i]}", "Quanto levar. Clique põe 10 e botão direito tira 10.", me.Stock[i] > 0 ? null : "Não há disso aqui.", () => Change(10), () => Change(-10), _icons[i]);
        }
        var most = Math.Min(_world.HerdToTake(_me), going.Count * Rules.HerdPerTraveler);
        _herd = Math.Min(_herd, most);
        return
        [
            new("Viajar", going.Count == 0 ? "Ninguém escolhido" : going.Count == 1 ? "1 pessoa" : $"{going.Count} pessoas", "Os escolhidos vão até a borda do mapa e partem juntos.", problem, () =>
            {
                if (problem is not null) { Tell(problem); return; }
                if (_world.Apply(_me, new RtsCommand(CommandKind.Travel, SelectedIds, x, y, _herd, Cargo: [.. _cargo])) is { } refused) { Tell(refused); return; }
                Tell("A caravana está saindo. Outra ordem a quem ainda não partiu o faz ficar.");
                OpenTab(0);
            }, Icon: IconOf(GameIcon.Travel)),
            new("Ver região", view is null ? "Abre na tela" : "Sem ninguém lá", "Leva a tela para essa região. A atual continua andando.", view, () => { if (view is not null) Tell(view); else { View(x, y); OpenTab(0); } }, Icon: IconOf(GameIcon.View)),
            Load(0), Load(1), Load(2), Load(3), Load(4),
            new("Animais", $"{_herd} de {most}", $"Quantos da vila vão junto, cavalos primeiro. Cada pessoa guia até {Rules.HerdPerTraveler}. Botão direito tira.", most > 0 ? null : "Nenhum animal para levar.",
                () => { _herd = Math.Min(most, _herd + 1); ShowPanels(); }, () => { _herd = Math.Max(0, _herd - 1); ShowPanels(); }, HorsePicture()),
        ];
    }

    private Bitmap? _horse;
    private Bitmap HorsePicture() => _horse ??= new SpriteSet(1).AnimalOf(AnimalKind.Horse, true, 0, false, false).ToBitmap();

    private PanelAction[] BuildActions(Player me)
    {
        var kinds = Enumerable.Range(0, Rules.BuildingCount).Select(i => (BuildingKind)i);
        if (_group == BuildingGroup.Water)
            return
            [
                BuildAction(me, BuildingKind.Dock),
                AreaTool("Ponte", ZoneKind.Bridge, $"{Rules.BridgeWood} madeira por casa", "Arraste sobre a água, de margem a margem. As pessoas atravessam; os animais, só pela corda.", GameIcon.Bridge, me.Knows(Tech.Bridges) ? null : "Precisa da pesquisa Pontes."),
                AreaTool("Apagar", ZoneKind.None, "Tira pontes e cercas", "O que ainda não foi feito devolve a madeira.", GameIcon.Erase),
            ];
        if (_group != BuildingGroup.None) return [.. kinds.Where(k => Rules.Of(k).Group == _group).Select(k => BuildAction(me, k))];
        return [.. kinds.Where(k => Rules.Of(k).Group != BuildingGroup.None).GroupBy(k => Rules.Of(k).Group).OrderBy(g => g.Key).Select(g =>
            new PanelAction(Groups[(int)g.Key], g.Key == BuildingGroup.Water ? "Cais e pontes" : g.Count() == 1 ? "1 construção" : $"{g.Count()} construções", string.Join(", ", g.Select(k => Rules.Of(k).Name)) + (g.Key == BuildingGroup.Water ? " e pontes." : "."), null,
                () => { _group = g.Key; ShowPanels(); }, Icon: PictureOf(g.First())))];
    }

    private Bitmap PictureOf(BuildingKind kind)
    {
        if (_pictures.TryGetValue(kind, out var picture)) return picture;
        var sprites = new SpriteSet(1);
        return _pictures[kind] = sprites.Building(_me, kind, 0).ToBitmap();
    }

    private Bitmap IconOf(GameIcon icon) => _icons[(int)icon];

    private PanelAction[] GeneralActions()
    {
        var idle = _world.Units.Count(u => u.Owner == _me && u.Order == Order.Idle);
        void Choose(Func<Unit, bool> wanted)
        {
            _map.Selected.Clear();
            foreach (var u in _world.Units) if (u.Owner == _me && wanted(u)) _map.Selected.Add(u.Id);
            _moved = true;
            ShowPanels();
        }
        return
        [
            new("Escolher à toa", idle == 1 ? "1 aldeão" : $"{idle} aldeões", "Seleciona todos os que estão sem fazer nada. Tab vai de um em um.", idle > 0 ? null : "Ninguém está à toa.", () => Choose(u => u.Order == Order.Idle), Icon: IconOf(GameIcon.Idle)),
            new("Escolher todos", "A vila inteira", "Seleciona todos os aldeões.", null, () => Choose(_ => true), Icon: IconOf(GameIcon.Everyone)),
            new("Parar", "Tecla X", "Os selecionados largam o que estão fazendo e esperam ordens ali.", _map.Selected.Count > 0 ? null : "Selecione aldeões primeiro.",
                () => { if (_map.Selected.Count > 0) Do(new RtsCommand(CommandKind.Stop, SelectedIds)); }, Icon: IconOf(GameIcon.Stop)),
            new("Liberar", "Escolhem o trabalho", "Os selecionados largam o que estão fazendo e voltam a trabalhar nas áreas, conforme as prioridades.", _map.Selected.Count > 0 ? null : "Selecione aldeões primeiro.",
                () => { if (_map.Selected.Count > 0) Do(new RtsCommand(CommandKind.Release, SelectedIds)); }, Icon: IconOf(GameIcon.Areas)),
            new("Desmontar", "Deixa o cavalo ali", "Quem está a cavalo desce. Faça isso dentro do cercado, para ele não fugir. Botão direito em um cavalo da vila monta.", _world.Units.Exists(u => u.Mounted && _map.Selected.Contains(u.Id)) ? null : "Ninguém escolhido está a cavalo.",
                () => Do(new RtsCommand(CommandKind.Dismount, SelectedIds)), Icon: HorsePicture()),
            new("Demolir", "Clique na construção", "Remove construções. Botão direito ou Esc termina.", null, () => { _map.StartDemolishing(); _moved = true; }, Icon: IconOf(GameIcon.Demolish)),
        ];
    }

    /// <summary>Um de cada vez; clicar de novo desliga. Continua ligado ao trocar de aba.</summary>
    private PanelAction[] LensActions()
    {
        PanelAction Of(Lens lens, string help, GameIcon icon) => new(LensNames[(int)lens], _map.Lens == lens ? "Ligado" : "Desligado", help, null, () =>
        {
            _map.Lens = _map.Lens == lens ? Lens.None : lens;
            _moved = true;
            ShowPanels();
        }, Icon: IconOf(icon));
        return
        [
            Of(Lens.Soil, "Onde plantar rende mais.", GameIcon.Soil), Of(Lens.Ore, "Onde pôr uma mina e o que ela dá.", GameIcon.Ore),
            Of(Lens.Fish, "Onde há cardumes.", GameIcon.Fish), Of(Lens.Zones, "Áreas marcadas.", GameIcon.Areas),
        ];
    }

    /// <summary>Quantos há na vila e quais bandos andam pelo mapa.</summary>
    private (string Title, string Text) Herds(Player me)
    {
        string Count(Func<Animal, bool> wanted) => string.Join(", ", _world.Animals.Where(a => !a.Dead && wanted(a)).GroupBy(a => a.Kind).OrderBy(g => g.Key)
            .Select(g => $"{g.Count()} {(g.Count() == 1 ? AnimalSpec.Of(g.Key).Name.ToLowerInvariant() : AnimalSpec.Of(g.Key).Plural)}")) is { Length: > 0 } found ? found : "nenhum";
        return ("Animais", $"Na vila: {Count(a => a.Owner == _me)}.\nSoltos pelo mapa: {Count(a => a.Owner < 0)}.\n"
            + (me.Herd == 0 ? _world.WhyNoPen(_me) ?? "Cercado pronto. Marque quem capturar." : me.Fed < 100 ? $"O pasto só dá para {me.Fed}%: rendem menos e não têm crias." : _world.WhyNoPen(_me) ?? "Há pasto para todos."));
    }

    private int _lastWild;

    /// <summary>Botão que liga uma ferramenta de arrastar no mapa.</summary>
    private PanelAction AreaTool(string name, ZoneKind kind, string detail, string help, GameIcon icon, string? problem = null) => new(name, _map.Zoning == kind ? "Arraste no mapa" : detail, help + " Botão direito ou Esc termina.", problem, () =>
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
            Of("Capturar", ZoneKind.Capture, "Marca selvagens", "Alguém vai até eles, atrai com comida e traz pela corda.", GameIcon.Rope), Of("Caçar", ZoneKind.Hunt, "Marca selvagens", "Dá carne e couro na hora.", GameIcon.Bow),
            Of("Cercado", ZoneKind.Pen, "1 madeira por casa", "Cerca em volta e pasto dentro.", GameIcon.Fence), Of("Cerca", ZoneKind.Fence, "1 madeira por casa", "Uma linha ou um retângulo só de cerca, para emendar ou dividir.", GameIcon.Fence),
            Of("Pasto", ZoneKind.Pasture, "Onde os animais comem", "Precisa estar todo cercado. Solo fértil alimenta mais.", GameIcon.Pasture), Of("Apagar", ZoneKind.None, "Tira cercas e marcas", "Desfaz cercas, pasto e marcas dos animais.", GameIcon.Erase),
            new("Procurar", "Vai de um em um", "Leva a câmera até um animal solto pelo mapa.", null, () =>
            {
                var herds = _world.Animals.Where(a => a.Owner < 0 && !a.Dead).GroupBy(a => a.Herd).Select(g => g.First()).ToArray();
                if (herds.Length == 0) { Tell("Nenhum animal por aí agora."); return; }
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
        PanelAction[] actions = a.Dead || a.Owner >= 0 && a.Owner != _me ? [] :
        [
            Of("Capturar", a.Owner < 0 ? "Leva ao cercado" : "Traz de volta", "Um aldeão livre vai buscar.", AnimalTask.Capture, GameIcon.Rope, a.Owner == _me && _world.IsKept(a) ? "Já está no cercado." : null),
            Of(a.Owner < 0 ? "Caçar" : "Abater", $"{spec.Meat} comida{(spec.Hide > 0 ? $"  {spec.Hide} couro" : "")}", "Um adulto livre cuida disso. Filhote dá um terço.", AnimalTask.Hunt, GameIcon.Bow),
            .. a is { Kind: AnimalKind.Horse, Adult: true } && a.Owner == _me ? (PanelAction[])[new PanelAction("Montar", "O adulto mais perto", "Alguém vai até ele e monta. A cavalo se anda o dobro e se laça muito melhor.", null, () =>
            {
                var rider = _world.Units.Where(u => u.Owner == _me && u is { Child: false, Mounted: false, Boat: 0 }).OrderBy(u => (u.Order == Order.Idle ? 0 : 200) + PathFinder.Distance(u.X - a.X, u.Y - a.Y)).FirstOrDefault();
                if (rider is null) Tell("Nenhum adulto a pé."); else Do(new RtsCommand(CommandKind.Mount, [rider.Id], Arg: a.Id));
            }, Icon: HorsePicture())] : [],
            Of("Deixar em paz", "Tira a marca", "Desfaz a ordem dada para este animal.", AnimalTask.None, GameIcon.Erase),
        ];
        _panel.Show(a.Adult ? spec.Name : spec.Name + " (filhote)", state + "\n" + spec.Help, Tabs, -1, "", actions);
    }

    private PanelAction[] ZoneActions(Player me)
    {
        PanelAction Of(string name, ZoneKind kind, string help, GameIcon icon)
        {
            var problem = kind == ZoneKind.Grow && !me.Knows(Tech.Sowing) ? "Precisa da pesquisa Semeadura." : null;
            var count = me.Zones[(int)kind].Count;
            return new PanelAction(name, _map.Zoning == kind ? "Arraste no mapa" : kind == ZoneKind.None ? "Desmarca casas" : count == 1 ? "1 casa" : $"{count} casas", help + " Botão direito ou Esc termina.", problem, () =>
            {
                if (problem is not null) { Tell(problem); return; }
                if (_map.Zoning == kind) _map.DropTool(); else _map.StartZoning(kind);
                _moved = true;
                ShowPanels();
            }, Icon: IconOf(icon));
        }
        return
        [
            Of("Cultivo", ZoneKind.Grow, "Semeiam e colhem. Cresce mais rápido em solo fértil.", GameIcon.Grow), Of("Frutas", ZoneKind.Fruit, "Colhem arbustos e pomares.", GameIcon.Food),
            Of("Derrubada", ZoneKind.Chop, "Cortam as árvores, e as que renascerem.", GameIcon.Chop), Of("Pesca", ZoneKind.Fish, "Pescam os cardumes ao alcance da margem.", GameIcon.Fish),
            Of("Apagar", ZoneKind.None, "Tira a marcação. A plantação se perde.", GameIcon.Erase),
        ];
    }

    private PanelAction[] PeopleActions() => _page switch
    {
        1 => WorkActions(),
        2 => PriorityActions(),
        _ =>
        [
            new("Tarefas", "Ordens diretas", "Quantos cuidam de cada recurso, e mandar gente para um deles.", null, () => { _page = 1; ShowPanels(); }, Icon: IconOf(GameIcon.Everyone)),
            new("Prioridades", "Quem está livre", "O que os aldeões livres preferem fazer.", null, () => { _page = 2; ShowPanels(); }, Icon: IconOf(GameIcon.Priority)),
        ],
    };

    /// <summary>Dos selecionados ou, sem seleção, da vila inteira.</summary>
    private PanelAction[] PriorityActions()
    {
        var units = _world.Units.FindAll(u => u.Owner == _me && (_map.Selected.Count == 0 || _map.Selected.Contains(u.Id)));
        PanelAction Of(string name, Duty duty, GameIcon icon)
        {
            var levels = units.Select(u => u.PriorityOf(duty)).Distinct().ToArray();
            void Set(int change)
            {
                // Níveis misturados primeiro se igualam no normal.
                var level = levels.Length == 1 ? Math.Clamp(levels[0] + change, 0, 3) : 2;
                Do(new RtsCommand(CommandKind.Priority, [.. units.Select(u => u.Id)], X: (int)duty, Arg: level));
            }
            return new PanelAction(name, (levels.Length == 1 ? Levels[levels[0]] : "Variada") + (units.Count == 1 ? $"  ·  nível {units[0].SkillIn(duty)}{Hearts(units[0].InterestIn(duty))}" : ""),
                (_map.Selected.Count == 0 ? "Vale para a vila inteira." : "Vale para os selecionados.") + " Clique aumenta e botão direito diminui.", null, () => Set(1), () => Set(-1), IconOf(icon));
        }
        return
        [
            Of("Construir", Duty.Build, GameIcon.Build), Of("Cultivar", Duty.Grow, GameIcon.Grow), Of("Frutas", Duty.Fruit, GameIcon.Food),
            Of("Pescar", Duty.Fish, GameIcon.Fish), Of("Cortar", Duty.Chop, GameIcon.Chop), Of("Minerar", Duty.Mine, GameIcon.Mine), Of("Estudar", Duty.Study, GameIcon.Study),
            Of("Animais", Duty.Animals, GameIcon.Cow), Of("Caçar", Duty.Hunt, GameIcon.Bow),
        ];
    }

    /// <summary>Quantos cuidam de cada recurso, com um clique para pôr e outro para tirar.</summary>
    private PanelAction[] WorkActions()
    {
        var idle = _world.Units.FindAll(u => u.Owner == _me && u.Order == Order.Idle);
        PanelAction Job(string name, NodeKind kind)
        {
            var resource = (int)Rules.Yields(kind);
            var busy = _world.Units.FindAll(u => u.Owner == _me && (u.Wants == kind && u.Order == Order.Gather || kind == NodeKind.Berry && u.Order == Order.Tend));
            return new PanelAction(name, busy.Count == 1 ? "1 trabalhando" : $"{busy.Count} trabalhando",
                "Clique envia os selecionados ou, sem seleção, um que esteja à toa. Botão direito tira um.",
                _map.Selected.Count > 0 || idle.Count > 0 ? null : "Ninguém está à toa.",
                () =>
                {
                    int[] who = _map.Selected.Count > 0 ? SelectedIds : [.. idle.Take(1).Select(u => u.Id)];
                    if (who.Length == 0) { Tell("Ninguém está à toa."); return; }
                    Do(new RtsCommand(CommandKind.Work, who, Arg: (int)kind));
                },
                () =>
                {
                    // De preferência quem está de mãos vazias.
                    if (busy.MinBy(u => u.Amount) is { } one) Do(new RtsCommand(CommandKind.Stop, [one.Id]));
                }, kind == NodeKind.Fish ? IconOf(GameIcon.Fish) : _icons[resource]);
        }
        PanelAction Mines()
        {
            var mines = _world.Buildings.FindAll(b => b.Owner == _me && b.Done && b.Kind == BuildingKind.Mine);
            var busy = _world.Units.FindAll(u => u.Owner == _me && u.Order == Order.Mine);
            var limit = _world.Players[_me].MineWorkers;
            var free = mines.Find(b => _world.WorkersOf(b) < limit);
            var problem = mines.Count == 0 ? "Construa uma mina primeiro." : free is null ? "As minas estão cheias." : _map.Selected.Count > 0 || idle.Count > 0 ? null : "Ninguém está à toa.";
            return new PanelAction("Minas", $"{busy.Count} de {mines.Count * limit}", "Clique envia os selecionados ou, sem seleção, um que esteja à toa. Botão direito tira um.", problem,
                () =>
                {
                    if (problem is not null) { Tell(problem); return; }
                    int[] who = _map.Selected.Count > 0 ? SelectedIds : [.. idle.Take(1).Select(u => u.Id)];
                    who = [.. who.Except(busy.Select(u => u.Id)).Take(limit - _world.WorkersOf(free!))];
                    if (who.Length > 0) Do(new RtsCommand(CommandKind.Order, who, free!.X, free.Y));
                },
                () => { if (busy.MinBy(u => u.Amount) is { } one) Do(new RtsCommand(CommandKind.Stop, [one.Id])); }, IconOf(GameIcon.Mine));
        }
        return [Job("Comida", NodeKind.Berry), Job("Madeira", NodeKind.Tree), Job("Pedra", NodeKind.Stone), Job("Metal", NodeKind.Metal), Job("Pesca", NodeKind.Fish), Mines()];
    }

    private static string Hearts(int interest) => interest == 0 ? "" : " " + new string('♥', interest);

    private static string Talents(Unit u)
    {
        var duties = Enumerable.Range(0, Rules.DutyCount).ToArray();
        var likes = string.Join(" e ", duties.Where(d => u.InterestIn((Duty)d) > 0).OrderByDescending(d => u.InterestIn((Duty)d)).Select(d => Rules.DutyNames[d] + Hearts(u.InterestIn((Duty)d))));
        var best = duties.MaxBy(d => u.Experience[d]);
        return (likes == "" ? u.Child ? "Ainda descobrindo do que gosta" : "" : "Gosta de " + likes) + (u.SkillIn((Duty)best) > 0 ? $"\nMelhor em {Rules.DutyNames[best]}: nível {u.SkillIn((Duty)best)}" : "");
    }

    private void Study(Tech tech)
    {
        if (!_world.Players[_me].Knows(tech)) Do(new RtsCommand(CommandKind.Research, Arg: (int)tech));
    }

    private (string Title, string Text) Studying(Player me)
    {
        if (me.Research is not { } tech) return ("Pesquisa", "Nada sendo estudado. Escolha na árvore.");
        var school = _world.Buildings.Exists(b => b.Owner == _me && b.Done && b.Kind == BuildingKind.School);
        var people = _world.Units.Count(u => u.Owner == _me && u.Order == Order.Study);
        return (Techs.Of(tech).Name, $"{me.Progress[(int)tech] * 100 / Techs.Of(tech).Work}% pronta\n" + (!school ? "Falta construir a Casa do saber." : people == 0 ? "Ninguém está estudando." : people == 1 ? "1 estudando" : $"{people} estudando"));
    }

    /// <summary>As que já dá para estudar, também pelas teclas numéricas.</summary>
    private PanelAction[] TechActions(Player me) =>
        [.. Enumerable.Range(0, Techs.Count).Select(i => (Tech)i).Where(t => !me.Knows(t) && Techs.Of(t).Needs.All(me.Knows)).Take(8).Select(t => new PanelAction(Techs.Of(t).Name,
            me.Research == t ? "Estudando" : Price(Techs.Of(t).Cost), Techs.Of(t).Help, _world.WhyNotResearch(_me, t), () => Study(t), Icon: IconOf(TechTree.IconFor(t))))];

    private string Describe(Unit u)
    {
        var doing = u.Returning ? "Levando para a vila" : u.Order switch
        {
            Order.Move => "Andando", Order.Build => "Construindo", Order.Tend => "Cuidando da plantação", Order.Mine => "Trabalhando na mina", Order.Study => "Estudando",
            Order.Leave => "Partindo em viagem", Order.Mount => "Indo montar", Order.Gather when u.Wants == NodeKind.Ruin => "Revirando as ruínas",
            Order.Board => "Indo para o barco", Order.Fence => _world.BridgeAt(u.Target % World.Size, u.Target / World.Size) > 0 ? "Fazendo a ponte" : "Fazendo a cerca", Order.Capture => "Buscando um animal", Order.Hunt => "Caçando", Order.Care => "Cuidando dos animais",
            Order.Gather when u.Wants == NodeKind.Fish => "Pescando", Order.Gather => "Coletando " + Rules.ResourceNames[(int)Rules.Yields(u.Wants)].ToLowerInvariant(),
            _ => u.Holding ? "Esperando ordens" : "À toa",
        };
        if (u.Auto) doing += " por conta própria";
        if (u.Boat != 0) doing += ", de barco";
        if (u.Mounted) doing += ", a cavalo";
        if (u.Child) doing = $"Criança, cresce em {(u.Growth + 599) / 600} min\n" + doing;
        if (u.Amount > 0) doing += $"\nCarrega {u.Amount} de {Items.Names[(int)u.Carries].ToLowerInvariant()}";
        return u.Hungry ? doing + "\nCom fome: trabalha na metade da velocidade" : doing;
    }

    private static string Price(int[] cost) => cost.Sum() == 0 ? "Grátis"
        : string.Join("  ", cost.Select((n, i) => (n, i)).Where(c => c.n > 0).Select(c => $"{c.n} {Rules.ResourceNames[c.i].ToLowerInvariant()}"));

    private PanelAction BuildAction(Player me, BuildingKind kind)
    {
        var spec = Rules.Of(kind);
        var problem = spec.Era > me.Era ? $"Precisa da era {Rules.Eras[spec.Era]}." : kind == BuildingKind.Dock && !me.Knows(Tech.Boats) ? "Precisa da pesquisa Barcos." : kind == BuildingKind.School && _world.CenterOf(_me) is null ? "A pesquisa é feita só na sua vila." : me.CanPay(spec.Cost) ? null : "Faltam recursos.";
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
        if (b.Owner != _me) { _panel.Show(name, "De " + _world.Players[b.Owner].Name, Tabs, -1, "", []); return; }
        if (b.Kind == BuildingKind.Center)
        {
            _panel.Show(name, (b.Queue > 0 ? $"Aldeões na fila: {b.Queue}\n" : "")
                + "Botão direito no mapa define para onde vão os novos aldeões.", Tabs, -1, "",
            [
                new PanelAction("Criar aldeão", Price(Rules.VillagerCost), "Coleta e constrói.",
                    me.Units + b.Queue >= me.Room ? "Falta moradia." : me.CanPay(Rules.VillagerCost) ? null : "Falta comida.", () => Do(new RtsCommand(CommandKind.Train, Arg: b.Id)), Icon: IconOf(GameIcon.NewPerson)),
                new PanelAction("Tirar da fila", "Devolve a comida", "Cancela o último aldeão da fila.",
                    b.Queue > 0 ? null : "A fila está vazia.", () => { if (b.Queue > 0) Do(new RtsCommand(CommandKind.CancelTrain, Arg: b.Id)); }, Icon: IconOf(GameIcon.LessPerson)),
                new PanelAction("Pesquisa", $"Era {Rules.Eras[me.Era]}", "Abre a árvore de tecnologias. A próxima era também sai dela.", null, () => OpenTab(ResearchTab), Icon: IconOf(GameIcon.Study)),
            ]);
            return;
        }
        if (b.Kind == BuildingKind.Camp)
        {
            _panel.Show(name, b.Spec.Help, Tabs, -1, "", [new PanelAction("Viajar", "Abre o mapa-múndi", "Para voltar para casa ou seguir adiante, escolha quem vai antes.", null, () => OpenTab(WorldTab), Icon: IconOf(GameIcon.Travel))]);
            return;
        }
        var about = b.Kind switch
        {
            BuildingKind.Mine => $"Trabalhando: {_world.WorkersOf(b)} de {_world.RoomFor(b)}\nDá {_world.MetalAt(b.X, b.Y)}% metal e {100 - _world.MetalAt(b.X, b.Y)}% pedra.",
            BuildingKind.School => $"Estudando: {_world.WorkersOf(b)} de {_world.RoomFor(b)}\n{Studying(me).Text}",
            BuildingKind.Dock => $"Barcos da vila: {_world.BoatsOf(_me)} de {_world.DocksOf(_me) * Rules.BoatsPerDock}\n" + (b.Queue > 0 ? $"Fazendo barcos: {b.Queue}" : "Marque uma área de pesca no lago, ou mande alguém clicar no barco."),
            _ => b.Spec.Help,
        };
        PanelAction[] boats = b is not { Done: true, Kind: BuildingKind.Dock } ? [] :
        [
            new("Fazer barco", Price(Rules.BoatCost), "Leva uma pessoa e mais carga.", _world.BoatsOf(_me) + b.Queue >= _world.DocksOf(_me) * Rules.BoatsPerDock ? $"Cada cais comporta {Rules.BoatsPerDock} barcos." : me.CanPay(Rules.BoatCost) ? null : "Faltam recursos.",
                () => Do(new RtsCommand(CommandKind.Train, Arg: b.Id)), Icon: IconOf(GameIcon.Boat)),
        ];
        _panel.Show(name, b.Done ? about : $"Em obras: {b.Work * 100 / b.Spec.Work}%\nMais aldeões terminam mais rápido.", Tabs, -1, "",
            [.. boats, new PanelAction(b.Done ? "Demolir" : "Cancelar obra", b.Done ? "Não devolve nada" : "Devolve tudo", b.Done ? "Remove a construção." : "Desiste da construção.", null, () => Demolish(b), Icon: IconOf(GameIcon.Demolish))]);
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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var first = _held.Add(e.KeyCode);
        if (!first || e.Alt) return;
        switch (e.KeyCode)
        {
            case >= Keys.D1 and <= Keys.D9: _panel.Press(e.KeyCode - Keys.D1, e.Shift); break;
            case >= Keys.NumPad1 and <= Keys.NumPad9: _panel.Press(e.KeyCode - Keys.NumPad1, e.Shift); break;
            case Keys.Q or Keys.E: OpenTab(_tab + (e.KeyCode == Keys.E ? 1 : -1)); break;
            case Keys.Escape:
                if (_map.HasTool) _map.DropTool();
                else if (_tab is ResearchTab or WorldTab && _map.SelectedBuilding == 0) { OpenTab(0); break; }
                else if (_group != BuildingGroup.None && _map.SelectedBuilding == 0) _group = BuildingGroup.None;
                else if (_page != 0 && _map.SelectedBuilding == 0) _page = 0;
                else if (_map.Lens != Lens.None) _map.Lens = Lens.None;
                else if (_map.Selected.Count == 0 && _map.SelectedBuilding == 0 && _map.SelectedAnimal == 0) { Close(); return; }
                else { _map.Selected.Clear(); _map.SelectedBuilding = _map.SelectedAnimal = 0; }
                break;
            case Keys.Tab: NextIdle(); break;
            case Keys.H: GoHome(); _map.Selected.Clear(); _map.SelectedBuilding = _world.HomeOf(_me)!.Id; break;
            case Keys.X when _map.Selected.Count > 0: Do(new RtsCommand(CommandKind.Stop, SelectedIds)); break;
            case Keys.Delete when _world.FindBuilding(_map.SelectedBuilding) is { } b && b.Owner == _me && b.Kind is not (BuildingKind.Center or BuildingKind.Camp): Demolish(b); break;
            case Keys.M: OpenTab(_tab == WorldTab ? 0 : WorldTab); break;
            case Keys.P: _paused = !_paused; break;
            case Keys.F1: ShowHelp(); break;
            case Keys.F11: SetWindowed(!_windowed); return;
            case Keys.F5 when _windowed: Tell("O fundo é do Modo Overlay (F11)."); break;
            case Keys.F5: _map.SetBackground(TakePicture()); Tell("Fundo trocado pela tela de agora."); break;
            case Keys.F6: NextScreen(); break;
            case Keys.N when e.Control: NewWorld(); break;
            case Keys.Add or Keys.Oemplus: _map.Zoom++; break;
            case Keys.Subtract or Keys.OemMinus: _map.Zoom--; break;
            default: return;
        }
        _moved = true;
        ShowPanels();
    }

    private void ShowHelp()
    {
        var before = _paused;
        _paused = true;
        Dialogs.Notice(this, "Botão esquerdo: escolher, ou arrastar para escolher vários\nBotão direito: mandar coletar, construir ou andar\n" +
            "Dois cliques em um aldeão: escolher todos na tela\nQuem está escolhido mostra o trajeto, o destino e o que vai coletar\nSetas, WASD, borda da tela ou botão do meio: mover a câmera\nRoda do mouse: aproximar\nAba Áreas: arraste para marcar; quem está livre trabalha nelas sozinho\nAba Animais: faça um cercado e marque quem capturar; as pessoas pulam a cerca, os animais não\nBotão direito em um barco: embarcar; em terra, desembarcar\nBotão direito em um cavalo da vila: montar\nAba Mundo: mandar os escolhidos para outra região\n\n" +
            "1 a 9: botões do painel\nQ e E: trocar de aba\nShift ao construir: colocar várias\nTab: próximo aldeão à toa\nH: voltar para o centro da vila\nM: mapa-múndi\nX: parar e esperar ordens\nDelete: demolir\nP: pausar\n" +
            "F5: trocar o fundo pela tela de agora\nF6: passar para a outra tela\nF11: trocar entre Overlay e Janela\nCtrl+roda do mouse: transparência\nCtrl+N: mundo novo, com escolha de seed\nEsc: cancelar ou voltar; sem nada escolhido, fechar\n\nA vila é salva sozinha a cada minuto e ao fechar.");
        _paused = before;
        _last = _clock.Elapsed.TotalSeconds;
    }

    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); _held.Remove(e.KeyCode); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); _held.Clear(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (ModifierKeys.HasFlag(Keys.Control)) { SetFade(_fade - Math.Sign(e.Delta) * 5); return; }
        _map.ZoomAt(_map.Zoom + Math.Sign(e.Delta), _map.PointToClient(PointToScreen(e.Location)));
        _moved = true;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        Save();
        try { if (_store.VillageFade != _fade) _store.VillageFade = _fade; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* só uma preferência */ }
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            foreach (var picture in _pictures.Values.Concat(_icons)) picture.Dispose();
            _horse?.Dispose();
        }
        base.Dispose(disposing);
    }
}
