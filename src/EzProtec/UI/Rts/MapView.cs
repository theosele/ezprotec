using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>O que o visualizador pinta por cima do mapa.</summary>
internal enum Lens { None, Soil, Ore, Fish, Zones }

/// <summary>O mapa: câmera, seleção e desenho. Não muda o mundo; só avisa o que o jogador pediu.</summary>
internal sealed class MapView : Control
{
    private readonly record struct Piece(long Order, Sprite Sprite, int X, int Y);

    private readonly Frame _frame = new();
    private readonly List<Piece> _pieces = [];
    private readonly List<int> _route = [];
    private readonly HashSet<int> _harvest = [], _goals = [];
    private SpriteSet _sprites = new(1);
    private Image? _background;
    private float _cameraX, _cameraY; // em pixels de arte
    private Point? _press, _drag, _right;
    private (int X, int Y)? _line; // começo da fila que está sendo desenhada
    private bool _panned;
    private (int X, int Y)? _zoneStart; // em casas do mapa: a câmera pode andar durante o arrasto
    private Point _mouse;
    private bool _stale = true;
    private (World?, int, int, int, Lens, int, int, int, bool) _ground; // com o que o chão guardado foi desenhado

    public World World = null!;
    /// <summary>A cor de cada jogador da região: a mesma em todas.</summary>
    public int[] Colors = [0];
    public int Me;
    /// <summary>Transparência de tudo, de 0 a <see cref="MaxFade"/>.</summary>
    public int Fade;
    public const int MaxFade = 99;
    private bool _solid;
    /// <summary>Em janela ou tela cheia: o chão é desenhado por inteiro, sem print nem transparência.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Solid
    {
        get => _solid;
        set { if (value == _solid) return; _solid = value; _sprites = new SpriteSet(Zoom, value); _stale = true; }
    }
    /// <summary>Ids dos colonos selecionados.</summary>
    public readonly HashSet<int> Selected = [];
    public int SelectedBuilding, SelectedAnimal, SelectedArea;
    /// <summary>Há um animal andando na tela.</summary>
    public bool Lively { get; private set; }
    /// <summary>Botão direito em um animal.</summary>
    public event Action<Animal>? AnimalCommanded;
    /// <summary>Botão direito em alguém de outra vila, com gente em combate escolhida.</summary>
    public event Action<Unit>? FoeCommanded;
    /// <summary>Fila desenhada com o botão direito, de um ponto a outro.</summary>
    public event Action<(int X, int Y), (int X, int Y)>? FormationDrawn;
    /// <summary>Há alguém em combate entre os escolhidos.</summary>
    public bool Troops => Selected.Count > 0 && World.Units.Exists(u => u.Drafted && Selected.Contains(u.Id));
    public BuildingKind? Placing { get; private set; }
    /// <summary>O próximo clique escolhe o que demolir.</summary>
    public bool Demolishing { get; private set; }
    /// <summary>Escolhido na aba Visualizador.</summary>
    public Lens Lens;
    /// <summary>O que está pintado agora: posicionar uma roça ou mina já mostra o solo que interessa.</summary>
    public Lens ShownLens => Placing == BuildingKind.Mine ? Lens.Ore : Zoning is not null || ShowZones ? Lens.Zones : Lens;
    /// <summary>A aba Áreas está aberta: elas aparecem pintadas.</summary>
    public bool ShowZones;
    /// <summary>O contorno das áreas, sempre à mostra se não for desligado. Visíveis, podem ser clicadas.</summary>
    public bool Outlines = true;
    private bool AreasShown => Outlines || ShownLens == Lens.Zones;
    /// <summary>Área que o próximo arrasto marca; None apaga.</summary>
    public ZoneKind? Zoning { get; private set; }
    /// <summary>Milagre esperando um clique: em um lugar ou, se ele não tem alcance, em alguém.</summary>
    public Miracle? Casting { get; private set; }
    public event Action<Miracle, int, int, Unit?>? MiracleAimed;
    public bool HasTool => Casting is not null || Demolishing || Zoning is not null || Placing is not null;

    public event Action? SelectionChanged;
    public event Action? BackgroundChanged;
    /// <summary>Botão direito em uma casa do mapa.</summary>
    public event Action<int, int>? Commanded;
    public event Action<BuildingKind, int, int, bool>? Placed;
    public event Action<Building>? DemolishChosen;
    public event Action<ZoneKind, (int X, int Y), (int X, int Y)>? ZoneDrawn;

    public MapView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Zoom
    {
        get => _sprites.Scale;
        set
        {
            value = Math.Clamp(value, 1, 6);
            if (value != Zoom) ZoomAt(value, new Point(Width / 2, Height / 2));
        }
    }

    public RectangleF Visible01 => new(_cameraX / (World.Size * SpriteSet.TileWidth), _cameraY / (World.Size * SpriteSet.TileHeight),
        (float)Width / Zoom / (World.Size * SpriteSet.TileWidth), (float)Height / Zoom / (World.Size * SpriteSet.TileHeight));

    /// <summary>A imagem continua sendo de quem a passou.</summary>
    public void SetBackground(Image? picture)
    {
        _background = picture;
        _stale = true;
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); _stale = true; Pan(0, 0); }

    // ---------- Câmera ----------

    public void LookAt(float tileX, float tileY)
    {
        _cameraX = tileX * SpriteSet.TileWidth - Width / 2f / Zoom;
        _cameraY = tileY * SpriteSet.TileHeight - Height / 2f / Zoom;
        Pan(0, 0);
    }

    /// <param name="dx">Em pixels da tela.</param>
    public void Pan(float dx, float dy)
    {
        if (World is null) return;
        float w = World.Size * SpriteSet.TileWidth, h = World.Size * SpriteSet.TileHeight, vw = (float)Width / Zoom, vh = (float)Height / Zoom;
        // Não passa da borda do mapa; só embaixo sobra espaço para o que ficaria atrás dos painéis.
        var spare = (float)LogicalToDeviceUnits(150) / Zoom;
        _cameraX = vw >= w ? (w - vw) / 2 : Math.Clamp(_cameraX + dx / Zoom, 0, w - vw);
        _cameraY = vh >= h + spare ? (h - vh) / 2 : Math.Clamp(_cameraY + dy / Zoom, 0, Math.Max(0, h + spare - vh));
    }

    /// <summary>Aproxima mantendo no lugar o ponto sob o mouse.</summary>
    public void ZoomAt(int zoom, Point at)
    {
        zoom = Math.Clamp(zoom, 1, 6);
        if (zoom == Zoom) return;
        _cameraX += (float)at.X / Zoom - (float)at.X / zoom;
        _cameraY += (float)at.Y / Zoom - (float)at.Y / zoom;
        _sprites = new SpriteSet(zoom, Solid);
        Pan(0, 0);
    }

    private (int X, int Y) Origin => ((int)MathF.Round(_cameraX * Zoom), (int)MathF.Round(_cameraY * Zoom));

    /// <summary>Onde está o mouse e a casa embaixo dele.</summary>
    public (Point Mouse, int X, int Y) Pointed { get { var (x, y) = TileAt(_mouse); return (_mouse, x, y); } }

    private (int X, int Y) TileAt(Point p)
    {
        var (ox, oy) = Origin;
        return ((int)Math.Floor((double)(p.X + ox) / (SpriteSet.TileWidth * Zoom)), (int)Math.Floor((double)(p.Y + oy) / (SpriteSet.TileHeight * Zoom)));
    }

    // ---------- Desenho ----------

    public void Render(float betweenTicks)
    {
        if (World is null || Width == 0 || Height == 0) return;
        if (_stale || _frame.Width != Width || _frame.Height != Height)
        {
            _frame.Prepare(Width, Height, _background);
            _stale = false;
            _ground = default;
            BackgroundChanged?.Invoke();
        }
        var (left, top) = Origin;
        var ground = (World, left, top, Zoom, ShownLens, World.Time / 12, World.MapVersion, SelectedArea, Outlines);
        if (ground != _ground)
        {
            _ground = ground;
            _frame.BeginGround();
            DrawGround();
            if (AreasShown) DrawAreas();
            _frame.KeepGround();
        }
        else _frame.Begin();
        FindAims();
        Collect(betweenTicks);
        foreach (var p in _pieces) _frame.Draw(p.Sprite, p.X, p.Y);
        DrawNight();
        DrawRoutes(betweenTicks);
        DrawMarks();
        if (!Solid) _frame.Fade(Fade);
        using var g = CreateGraphics();
        _frame.Show(g);
    }

    /// <summary>As barras ficam com metade da transparência: com a mesma do mapa, o texto delas se confundiria com o da tela.</summary>
    public void FadePanel(Graphics g, Rectangle place) => _frame.FadePanel(g, place, Solid ? 0 : Fade / 2);

    /// <summary>O mapa como está agora atrás de um painel de vidro.</summary>
    public void ShowBehind(Graphics g, Rectangle place) => _frame.Show(g, place.X, place.Y);

    /// <summary>Quem está sob o ponteiro ou na mesma casa do mapa, sem repetir.</summary>
    public (List<Unit> People, List<Animal> Animals) BeingsUnderMouse()
    {
        var (x, y) = TileAt(_mouse);
        List<Unit> people = [.. World.Units.Where(u => u.X == x && u.Y == y && !u.Inside)];
        List<Animal> animals = [.. World.Animals.Where(a => a.X == x && a.Y == y)];
        if (UnitAt(_mouse) is { Inside: false } person) { people.Remove(person); people.Insert(0, person); }
        if (AnimalAt(_mouse) is { } animal) { animals.Remove(animal); animals.Insert(0, animal); }
        return (people, animals);
    }

    public Building? BuildingUnderMouse => BuildingUnder(_mouse);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_frame.Width == Width && _frame.Height == Height) _frame.Show(e.Graphics);
        else Render(0); // primeira vez: já aparece pronta, sem piscar
    }

    /// <summary>Onde vão os círculos: o destino de cada selecionado e o que ele vai coletar em volta.</summary>
    private void FindAims()
    {
        _harvest.Clear();
        _goals.Clear();
        if (Selected.Count == 0) return;
        foreach (var u in World.Units)
        {
            if (!Selected.Contains(u.Id)) continue;
            World.HarvestOf(u, _harvest);
            World.RouteOf(u, _route);
            if (_route.Count > 0) _goals.Add(_route[^1]);
        }
    }

    private float[] _light = [];

    /// <summary>Um tom azulado, bem mais leve sobre as janelas dos outros programas; em volta das luzes tudo continua claro.</summary>
    private void DrawNight()
    {
        var dark = World.Darkness;
        if (dark == 0) return;
        int tw = SpriteSet.TileWidth * Zoom, th = SpriteSet.TileHeight * Zoom;
        var (ox, oy) = Origin;
        int left = (int)Math.Floor((double)ox / tw) - 1, top = (int)Math.Floor((double)oy / th) - 1, columns = Width / tw + 4, rows = Height / th + 4;
        if (_light.Length < columns * rows) _light = new float[columns * rows];
        var light = _light.AsSpan(0, columns * rows);
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < columns; x++) light[y * columns + x] = World.Inside(left + x, top + y) ? World.LightAt(left + x, top + y) / 8f : 0;
        // Quem ataca à noite traz uma tocha: dá para ver de longe.
        foreach (var a in World.Animals)
        {
            if (!a.Human || a.Dead) continue;
            for (var dy = -3; dy <= 3; dy++)
                for (var dx = -3; dx <= 3; dx++)
                    if (a.X + dx - left is >= 0 and var x && x < columns && a.Y + dy - top is >= 0 and var y && y < rows)
                        light[y * columns + x] = Math.Max(light[y * columns + x], 1 - MathF.Sqrt(dx * dx + dy * dy) / 4);
        }
        var (r, g, b) = Solid ? (104, 118, 168) : (196, 204, 228);
        _frame.Darken(light, columns, tw, th, left * tw - ox, top * th - oy, (256 - (256 - r) * dark / 100, 256 - (256 - g) * dark / 100, 256 - (256 - b) * dark / 100));
    }

    /// <summary>Trajeto pontilhado de quem está selecionado, por cima de tudo para não sumir na mata.</summary>
    private void DrawRoutes(float between)
    {
        if (Selected.Count == 0) return;
        int tw = SpriteSet.TileWidth * Zoom, th = SpriteSet.TileHeight * Zoom, gap = 8 * Zoom, dot = Math.Max(3, 2 * Zoom), rim = Math.Max(1, Zoom / 2);
        var (ox, oy) = Origin;
        foreach (var u in World.Units)
        {
            if (!Selected.Contains(u.Id)) continue;
            World.RouteOf(u, _route);
            if (_route.Count == 0) continue;
            var (px, py) = PlaceOf(u, between);
            float x = px + tw / 2f, y = py + th * 0.7f, left = gap;
            foreach (var tile in _route)
            {
                float nx = (tile % World.Size + 0.5f) * tw, ny = (tile / World.Size + 0.6f) * th, length = MathF.Sqrt((nx - x) * (nx - x) + (ny - y) * (ny - y));
                for (; left < length; left += gap)
                {
                    int dx = (int)(x + (nx - x) * left / length) - ox, dy = (int)(y + (ny - y) * left / length) - oy;
                    _frame.Fill(dx - dot / 2 - rim, dy - dot / 2 - rim, dot + 2 * rim, dot + 2 * rim, 0xFF1B1420); // contorno: aparece também sobre fundo claro
                    _frame.Fill(dx - dot / 2, dy - dot / 2, dot, dot, 0xFF8CFF6B);
                }
                left -= length;
                (x, y) = (nx, ny);
            }
        }
    }

    /// <summary>Solo, água, visualizador e capim.</summary>
    private void DrawGround()
    {
        int tw = SpriteSet.TileWidth * Zoom, th = SpriteSet.TileHeight * Zoom;
        var (ox, oy) = Origin;
        // Fora do mapa, escuro.
        int endX = World.Size * tw - ox, endY = World.Size * th - oy;
        const uint outside = 0x70000000;
        if (oy < 0) _frame.Fill(0, 0, Width, -oy, outside);
        if (endY < Height) _frame.Fill(0, endY, Width, Height - endY, outside);
        int innerTop = Math.Max(0, -oy), innerHeight = Math.Min(Height, endY) - innerTop;
        if (ox < 0) _frame.Fill(0, innerTop, -ox, innerHeight, outside);
        if (endX < Width) _frame.Fill(endX, innerTop, Width - endX, innerHeight, outside);

        var lens = ShownLens;
        for (var y = Math.Max(0, oy / th); y <= Math.Min(World.Size - 1, (oy + Height) / th); y++)
            for (var x = Math.Max(0, ox / tw); x <= Math.Min(World.Size - 1, (ox + Width) / tw); x++)
            {
                var look = LookOf(x, y);
                var ground = World.GroundAt(x, y);
                int px = x * tw - ox, py = y * th - oy;
                if (Solid)
                {
                    _frame.Draw(_sprites.BaseAt(ground switch { Ground.Ford => Ground.Sand, > Ground.Ford => Ground.Common, _ => ground }, look), px, py);
                    if (ground < Ground.Ford)
                        for (var side = 0; side < 4; side++)
                            if (LandAt(x + (side == 2 ? -1 : side == 3 ? 1 : 0), y + (side == 0 ? -1 : side == 1 ? 1 : 0)) is >= 0 and var near && near < (int)ground) _frame.Draw(_sprites.FringeOf((Ground)near, side, look), px, py);
                }
                if (ground >= Ground.Shallow) _frame.Draw(_sprites.WaterAt(ground == Ground.Deep, World.Time / 12 + look, Edges(x, y, ground)), px, py);
                else if (ground != Ground.Common && (!Solid || ground is Ground.Rock or Ground.Ford)) _frame.Draw(_sprites.SoilAt(ground, look), px, py);
                if (lens != Lens.None && (lens != Lens.Zones || Solid) && LensColor(World, lens, x, y) is > 0 and var paint) _frame.Fill(px, py, tw, th, 0x78000000 | paint);
                if ((ground == Ground.Common ? look % 14 == 0 : ground == Ground.Fertile && look % 6 == 0) && World.NodeAt(x, y) == NodeKind.None
                    && World.SproutAt(x, y) == NodeKind.None && !World.IsBareFruitTree(x, y) && World.BuildingAt(x, y) is null)
                    _frame.Draw(_sprites.Tufts[look / 14 % 3], px, py);
            }
    }

    /// <summary>Contorno das áreas, mais grosso quanto mais elas prendem. No Overlay é só isso, para não cobrir a tela.</summary>
    private void DrawAreas()
    {
        int tw = SpriteSet.TileWidth * Zoom, th = SpriteSet.TileHeight * Zoom, thin = Math.Max(1, Zoom);
        var (ox, oy) = Origin;
        for (var watch = 0; watch < 2; watch++)
            for (var y = Math.Max(0, oy / th); y <= Math.Min(World.Size - 1, (oy + Height) / th); y++)
                for (var x = Math.Max(0, ox / tw); x <= Math.Min(World.Size - 1, (ox + Width) / tw); x++)
                {
                    var mark = MarkAt(x, y, watch);
                    if (mark == 0) continue;
                    var area = World.FindArea(mark);
                    var color = 0xFF000000 | (area is not null && area.Id == SelectedArea ? 0xFFFFFF : ZoneColors[(int)(area?.Kind ?? ZoneKind.Pasture)]);
                    int thick = thin * (1 + (int)(area?.Level ?? 0)), px = x * tw - ox, py = y * th - oy;
                    if (MarkAt(x, y - 1, watch) != mark) _frame.Fill(px, py, tw, thick, color);
                    if (MarkAt(x, y + 1, watch) != mark) _frame.Fill(px, py + th - thick, tw, thick, color);
                    if (MarkAt(x - 1, y, watch) != mark) _frame.Fill(px, py, thick, th, color);
                    if (MarkAt(x + 1, y, watch) != mark) _frame.Fill(px + tw - thick, py, thick, th, color);
                }
    }

    /// <returns>O id da área, -1 para pasto ou 0.</returns>
    private int MarkAt(int x, int y, int watch) => !World.Inside(x, y) ? 0 : watch == 1 ? World.WatchAt(x, y)?.Id ?? 0 : World.ZoneAt(x, y) == ZoneKind.Pasture ? -1 : World.AreaAt(x, y)?.Id ?? 0;

    /// <returns>O tipo de solo, ou -1 na água e fora do mapa.</returns>
    private int LandAt(int x, int y) => World.Inside(x, y) && World.GroundAt(x, y) is < Ground.Ford and var ground ? (int)ground : -1;

    /// <summary>Sorteio fixo de cada casa, para variar os desenhos.</summary>
    private int LookOf(int x, int y) => (int)(MapGenerator.Hash(World.Seed, x, y) >> 8 & 0xFFFF);

    /// <summary>Tira árvores, pedras e cardumes do alinhamento da grade. É só no desenho: a casa ocupada continua a mesma.</summary>
    private static (int X, int Y) NudgeOf(int look) => ((look >> 2) % 9 - 4, (look >> 7) % 7 - 3);

    private void Collect(float between)
    {
        _pieces.Clear();
        int tw = SpriteSet.TileWidth * Zoom, th = SpriteSet.TileHeight * Zoom;
        var (ox, oy) = Origin;
        // As árvores são mais altas que a casa delas: olha algumas linhas abaixo da tela.
        int left = Math.Max(0, ox / tw - 1), right = Math.Min(World.Size - 1, (ox + Width) / tw + 1);
        int top = Math.Max(0, oy / th - 1), bottom = Math.Min(World.Size - 1, (oy + Height) / th + 2);
        for (var y = top; y <= bottom; y++)
            for (var x = left; x <= right; x++)
            {
                var look = LookOf(x, y);
                var sprite = World.NodeAt(x, y) switch
                {
                    NodeKind.Tree => _sprites.Trees[look % 4],
                    NodeKind.Berry => World.AmountAt(x, y) > 15 ? _sprites.Berries[0] : _sprites.Bush,
                    NodeKind.Stone => _sprites.Stones[look % 2],
                    NodeKind.Metal => _sprites.Metals[look % 2],
                    NodeKind.Fruit => _sprites.Fruits[1],
                    NodeKind.Fish => _sprites.Fish[(World.Time / 6 + look) % 2],
                    NodeKind.Ruin => _sprites.Ruins[look % 4],
                    NodeKind.None when World.IsBareFruitTree(x, y) => _sprites.Fruits[0],
                    _ => null,
                };
                if (World.HasBlood && World.BloodAt(x, y) is > 0 and var blood) Add(1, _sprites.Stain(blood, look), x * tw, y * th);
                if (World.HasTreeMarks && World.TreeMarkAt(x, y) is > 0 and var mark) Add((y + 1) * th + 2 * Zoom, _sprites.TreeMark(mark == 2), x * tw, y * th);
                if (World.PileAt(x, y) is > 0 and var logs) Add((y + 1) * th - 4 * Zoom, _sprites.Logs[logs > 15 ? 1 : 0], x * tw, y * th);
                if (World.CropAt(x, y) is >= 0 and var stage) Add(0, _sprites.CropOf(stage), x * tw, y * th);
                if (sprite is null && World.SproutAt(x, y) != NodeKind.None) sprite = _sprites.Sprouts[0];
                if (sprite is null) continue;
                var (dx, dy) = World.NodeAt(x, y) == NodeKind.Ruin ? (0, 0) : NudgeOf(look); // paredes ficam alinhadas
                Add((y + 1) * th + dy * Zoom, sprite, x * tw + dx * Zoom, y * th + dy * Zoom);
            }

        foreach (var b in World.Buildings)
        {
            if (b.X > right + 1 || b.Y > bottom + 3 || b.X + b.Spec.Size < left || b.Y + b.Spec.Size < top) continue;
            int x = b.X * tw, y = b.Y * th, foot = (b.Y + b.Spec.Size) * th;
            if (!b.Done) Add(0, _sprites.Site(b.Kind), x, y);
            else
            {
                Add(foot, _sprites.Building(b.Spec.Group == BuildingGroup.Faith ? World.Players[b.Owner].Faith.Color : Colors[b.Owner], b.Kind, World.Players[b.Owner].Era), x, y);
                if (b.Spec.Group == BuildingGroup.Faith && World.Players[b.Owner].Faith is { Level: >= Beliefs.LookLevel } faith)
                    Add(foot, _sprites.EmblemOf(faith.Symbol, faith.Color), x + (b.Kind == BuildingKind.Shrine ? 11 : 20) * Zoom, y - (b.Kind == BuildingKind.Shrine ? 3 : 9) * Zoom, 1);
                if (b.Kind == BuildingKind.Torch) Add(foot, _sprites.TorchFire(World.Time / 2 + b.Id), x, y, 1);
                if (b.Owner == Me && World.Units.Exists(u => u.Order == Order.Lounge && u.Inside && u.Target == b.Id)) Add(foot, _sprites.Waiting, x + (b.Spec.Size - 1) * tw / 2, y + 4 * Zoom, 1);
                if (b.Kind == BuildingKind.Center && World.Players[b.Owner].Era == 0) Add(foot, _sprites.Fire[World.Time / 2 % 3], x, y, 1);
            }
        }

        foreach (var p in World.Players)
            foreach (var tile in p.Fences)
            {
                int x = tile % World.Size, y = tile / World.Size;
                if (x < left || x > right || y < top || y > bottom) continue;
                if (World.BridgeAt(x, y) is > 0 and var bridge)
                {
                    int End(int ny, int bit) => World.Inside(x, ny) && World.GroundAt(x, ny) >= Ground.Shallow && World.BridgeAt(x, ny) == 0 ? bit : 0;
                    Add(0, _sprites.BridgeOf(End(y - 1, 1) | End(y + 1, 2), bridge == 2), x * tw, y * th);
                    continue;
                }
                int Joined(int nx, int ny, int bit) => World.FenceAt(nx, ny) > 0 ? bit : 0;
                Add((y + 1) * th - 2 * Zoom, _sprites.FenceOf(Joined(x, y - 1, 1) | Joined(x, y + 1, 2) | Joined(x - 1, y, 4) | Joined(x + 1, y, 8), World.FenceAt(x, y) == 2), x * tw, y * th);
            }

        foreach (var b in World.Boats)
            if (b.Captain == 0 && b.X >= left && b.X <= right && b.Y >= top && b.Y <= bottom) Add((b.Y + 1) * th, _sprites.BoatOf(b.Id % 2 == 0), b.X * tw, b.Y * th + 2 * Zoom);

        _harvest.UnionWith(_goals);
        foreach (var tile in _harvest)
        {
            int x = tile % World.Size, y = tile / World.Size;
            if (x < left || x > right || y < top || y > bottom) continue;
            // Acompanha o recurso, que é desenhado um pouco fora da casa.
            var (dx, dy) = World.NodeAt(x, y) is not (NodeKind.None or NodeKind.Ruin) ? NudgeOf(LookOf(x, y)) : (0, 0);
            Add((y + 1) * th + dy * Zoom - 1, _goals.Contains(tile) ? _sprites.AimRing : _sprites.SoftRing, x * tw + dx * Zoom, y * th + dy * Zoom);
        }

        Lively = false;
        foreach (var a in World.Animals)
        {
            if (Math.Max(a.X, a.FromX) < left || Math.Min(a.X, a.FromX) > right || Math.Max(a.Y, a.FromY) < top || Math.Min(a.Y, a.FromY) > bottom) continue;
            Lively |= a.Walking;
            var (x, y) = PlaceOf(a, between);
            if (World.IsEnemy(a)) Add(y + th - 1, _sprites.FoeRing, x, y);
            else if (a.Id == SelectedAnimal) Add(y + th - 1, _sprites.Ring, x, y);
            Add(y + th, _sprites.AnimalOf(a.Kind, a.Adult, a.Walking ? 1 + World.Time / (a.Human ? 2 : 4) % 2 : a.Human && a.Prey != 0 && a.BiteAt > World.Time ? 3 + World.Time / 6 % 2 : 0, a.X != a.FromX ? a.X < a.FromX : a.Id % 2 == 0, a.Dead), x, y, 1);
            if (a.LedBy == 0 && !a.Dead && (a.Task == AnimalTask.Capture && a.MarkedBy == Me ? 0 : a.Task == AnimalTask.Hunt && a.MarkedBy == Me ? 1 : a.Ready && a.Owner == Me ? 2 : -1) is >= 0 and var sign) Add(y + th, _sprites.SignOf(sign), x, y, 1);
        }

        foreach (var u in World.Units)
        {
            if (u.Inside) continue;
            if (Math.Max(u.X, u.FromX) < left || Math.Min(u.X, u.FromX) > right || Math.Max(u.Y, u.FromY) < top || Math.Min(u.Y, u.FromY) > bottom) continue;
            var (x, y) = PlaceOf(u, between);
            var foot = FootOf(u, y + th);
            if (World.IsEnemy(Me, u)) Add(foot - 1, _sprites.FoeRing, x, y);
            else if (Selected.Contains(u.Id)) Add(foot - 1, _sprites.Ring, x, y);
            else if (u.Drafted && u.Owner == Me) Add(foot - 1, _sprites.TroopRing, x, y);
            if (u.Mounted) Add(foot, _sprites.AnimalOf(AnimalKind.Horse, true, u.Walking ? 1 + World.Time / 2 % 2 : 0, FacesLeft(u), false), x, y, 1);
            Add(foot, _sprites.Villager(Colors[u.Owner], World.PersonOf(u), u.Mounted && !u.Working ? SpriteSet.Pose.Stand : PoseOf(u), FacesLeft(u), u.Child, ToolOf(u), TipOf(u)), x, u.Mounted ? y - 6 * Zoom : y, u.Mounted ? 0 : 1);
            if (World.IsWading(u)) Add(foot, _sprites.Ripple, x, y, 2);
            if (u.Boat != 0) Add(foot, _sprites.BoatOf(FacesLeft(u)), x, y + 5 * Zoom, 2); // por cima das pernas
            if (u.Prophet) Add(foot, _sprites.EmblemOf(World.Players[u.Owner].Faith.Symbol, World.Players[u.Owner].Faith.Color), x + 4 * Zoom, y - (u.Mounted ? 20 : 15) * Zoom, 1);
            if (u.Ruler) Add(foot, _sprites.Crown, x + 4 * Zoom, y - ((u.Mounted ? 19 : 14) + (u.Prophet ? 8 : 0)) * Zoom, 1);
            if (World.InDanger(u)) Add(foot, _sprites.Alarm, x, y, 1);
            else if (u.Gushing) Add(foot, _sprites.Drop, x, y, 1);
            else if (u.Hungry && u.Owner == Me) Add(foot, _sprites.Hungry, x, y, 1);
            else if (u.Loafing && u.Owner == Me && !u.Holding && !World.Resting(Me)) Add(foot, _sprites.Waiting, x, y, 1);
        }
        _pieces.Sort(static (a, b) => a.Order.CompareTo(b.Order));

        void Add(int depth, Sprite sprite, int x, int y, int layer = 0) =>
            _pieces.Add(new Piece(((long)depth << 20) + x * 2 + layer, sprite, x - ox, y - oy));
    }

    private int Edges(int x, int y, Ground ground)
    {
        int Ends(int px, int py, int bit) => World.Inside(px, py) && World.GroundAt(px, py) < ground && !(ground == Ground.Shallow && World.GroundAt(px, py) == Ground.Ford) ? bit : 0;
        return Ends(x, y - 1, 1) | Ends(x, y + 1, 2) | Ends(x - 1, y, 4) | Ends(x + 1, y, 8);
    }

    /// <summary>Por <see cref="ZoneKind"/>; None é o apagador.</summary>
    private static readonly uint[] ZoneColors = [0xFF4040, 0xF0C030, 0xF0508C, 0x2FA84F, 0x30C8F0, 0xB8E06A, 0xFF9A3C, 0x6FA0FF, 0xD9A06A, 0xD9A06A, 0xFFE0A0, 0xFF5040, 0xE5C08E, 0xE0705A, 0x7CCB5E];

    /// <summary>Cor da casa no visualizador, ou 0 para deixar como está.</summary>
    public static uint LensColor(World world, Lens lens, int x, int y)
    {
        var (ground, node) = (world.GroundAt(x, y), world.NodeAt(x, y));
        switch (lens)
        {
            case Lens.Soil:
                return ground switch { Ground.Fertile => 0x3FBF4Au, Ground.Common => 0xB9C46Au, Ground.Sand => 0xF0CF6Eu, Ground.Rock => 0x8A7FA8u, _ => 0 };
            case Lens.Ore:
                if (node == NodeKind.Stone) return 0xE8ECF2;
                if (node == NodeKind.Metal) return 0xFF9A1E;
                if (ground != Ground.Rock) return 0;
                var metal = (uint)world.MetalAt(x, y); // do cinza ao laranja
                return (120 + metal * 135 / 100) << 16 | (130 + metal * 20 / 100) << 8 | (160 - metal * 130 / 100);
            case Lens.Fish:
                return node == NodeKind.Fish ? 0xFFE45Eu : ground == Ground.Deep ? 0x2A5FD0u : ground == Ground.Shallow ? 0x46C6D8u : 0;
            case Lens.Zones: return world.ZoneAt(x, y) is not ZoneKind.None and var zone ? ZoneColors[(int)zone] : world.WatchAt(x, y) is not null ? ZoneColors[(int)ZoneKind.Guard] : 0;
            default: return 0;
        }
    }

    /// <summary>O que o visualizador tem a dizer sobre a casa sob o mouse.</summary>
    public string LensInfo()
    {
        var (x, y) = Placing is { } kind ? GhostTile(kind) : TileAt(_mouse);
        if (!World.Inside(x, y)) return "";
        var ground = World.GroundAt(x, y);
        return ShownLens switch
        {
            Lens.Soil => Rules.GroundNames[(int)ground] + (ground < Ground.Ford ? $": plantio {Rules.Fertility(ground)}%" : "."),
            Lens.Ore when World.NodeAt(x, y) is NodeKind.Stone or NodeKind.Metal => $"Jazida: restam {World.AmountAt(x, y)}.",
            Lens.Ore => ground == Ground.Rock ? $"{World.MetalAt(x, y)}% metal, {100 - World.MetalAt(x, y)}% pedra" : "Sem minério aqui.",
            Lens.Fish => World.NodeAt(x, y) == NodeKind.Fish ? $"Cardume: restam {World.AmountAt(x, y)}." : Rules.GroundNames[(int)ground] + ".",
            Lens.Zones when Zoning == ZoneKind.Grow => Rules.GroundNames[(int)ground] + (Rules.Fertility(ground) > 0 ? $": plantio {Rules.Fertility(ground)}%" : ": plantio 0%"),
            _ => "",
        };
    }

    /// <summary>Posição no mapa, em pixels da tela, deslizando entre as casas. Cada um fica um pouco fora do centro, para não se cobrirem.</summary>
    private (int X, int Y) PlaceOf(Unit u, float between)
    {
        var part = u.Walking ? Math.Min(1, (u.Step + between) / u.StepLength) : 1;
        // Entre duas casas, anda pela emenda delas.
        float from = World.LeanAt(u.FromX, u.FromY), lean = (from + (World.LeanAt(u.X, u.Y) - from) * part) * 7;
        var x = (u.FromX + (u.X - u.FromX) * part) * SpriteSet.TileWidth + lean + (u.Id * 5 % 7 - 3) * (1 - Math.Abs(lean) / 7);
        var y = (u.FromY + (u.Y - u.FromY) * part) * SpriteSet.TileHeight + u.Id * 3 % 5 - 2;
        return ((int)(x * Zoom), (int)(y * Zoom));
    }

    /// <summary>Quem passa rente a uma construção aparece na frente dela.</summary>
    private int FootOf(Unit u, int foot)
    {
        foreach (var (x, y) in ((int, int)[])[(u.X, u.Y), (u.FromX, u.FromY)])
            if (World.LeanAt(x, y) != 0 && World.BuildingAt(x, y) is { } b) foot = Math.Max(foot, (b.Y + b.Spec.Size) * SpriteSet.TileHeight * Zoom + 1);
        return foot;
    }

    private (int X, int Y) PlaceOf(Animal a, float between)
    {
        var part = a.Walking ? Math.Min(1, (a.Step + between) / a.StepLength) : 1;
        var x = (a.FromX + (a.X - a.FromX) * part) * SpriteSet.TileWidth + a.Id * 5 % 9 - 4;
        var y = (a.FromY + (a.Y - a.FromY) * part) * SpriteSet.TileHeight + a.Id * 3 % 5 - 2;
        return ((int)(x * Zoom), (int)(y * Zoom));
    }

    private SpriteSet.Pose PoseOf(Unit u)
    {
        var beat = (World.Time + u.Id) % 4 < 2;
        if (u.Working) return (World.Time + u.Id * 3) % 8 < 4 ? SpriteSet.Pose.WorkA : SpriteSet.Pose.WorkB;
        var loaded = u.Amount > 0 && (u.Returning || u.Order is Order.Idle or Order.Tend or Order.Care);
        if (u.Walking) return loaded ? beat ? SpriteSet.Pose.LoadA : SpriteSet.Pose.LoadB : beat ? SpriteSet.Pose.WalkA : SpriteSet.Pose.WalkB;
        return loaded ? SpriteSet.Pose.LoadStand : SpriteSet.Pose.Stand;
    }

    /// <summary>Cada trabalho tem a sua ferramenta, que muda com as pesquisas.</summary>
    private Tool ToolOf(Unit u) => u.Order switch
    {
        Order.Gather => u.Wants switch
        {
            NodeKind.Tree => Tool.Axe, NodeKind.Stone or NodeKind.Metal or NodeKind.Ruin => Tool.Pick,
            NodeKind.Fish => World.Players[u.Owner].Knows(Tech.Rods) ? Tool.Rod : Tool.Line, _ => Tool.Hands,
        },
        Order.Mine => Tool.Pick, Order.Build or Order.Fence or Order.Craft => Tool.Hammer, Order.Tend => Tool.Hoe, Order.Study => Tool.Book, Order.Treat or Order.Clean => Tool.Cloth,
        Order.Hunt or Order.Fight or Order.Attack => World.Players[u.Owner].Knows(Tech.Bows) ? Tool.Bow : u.Weapon switch { Weapon.Club => Tool.Club, Weapon.Knife => Tool.Knife, _ => Tool.Fists },
        _ => Tool.Hands,
    };

    private Tip TipOf(Unit u)
    {
        var p = World.Players[u.Owner];
        return ToolOf(u) is Tool.Axe or Tool.Pick or Tool.Hammer or Tool.Hoe ? p.Knows(Tech.MetalTools) ? Tip.Metal : ToolOf(u) == Tool.Axe && !p.Knows(Tech.Axes) ? Tip.Wood : Tip.Stone : ToolOf(u) == Tool.Knife ? Tip.Stone : Tip.Wood;
    }

    private bool FacesLeft(Unit u)
    {
        var goal = !u.Working ? u.X : u.Order == Order.Attack ? World.Units.Find(o => o.Id == u.Target)?.X ?? World.FindBuilding(u.Target)?.X ?? u.X : u.Order is Order.Gather or Order.Tend or Order.Fence && u.Target >= 0 ? u.Target % World.Size : u.Order is Order.Capture or Order.Hunt or Order.Fight or Order.Care ? World.FindAnimal(u.Target)?.X ?? u.X : u.Order == Order.Treat ? World.Units.Find(o => o.Id == u.Target)?.X ?? u.X : u.Order == Order.Clean ? u.Target % World.Size : World.FindBuilding(u.Target)?.X ?? u.X;
        return goal != u.X ? goal < u.X : u.X != u.FromX ? u.X < u.FromX : u.Id % 2 == 0;
    }

    private void DrawMarks()
    {
        int tw = SpriteSet.TileWidth * Zoom, th = SpriteSet.TileHeight * Zoom;
        var (ox, oy) = Origin;
        foreach (var a in World.Animals)
        {
            // A corda, do colono ao animal.
            if (a.LedBy == 0 || World.Units.Find(u => u.Id == a.LedBy) is not { } holder) continue;
            var ((x1, y1), (x2, y2)) = (PlaceOf(holder, 0), PlaceOf(a, 0));
            for (var i = 1; i < 6; i++) _frame.Fill((x1 * (6 - i) + x2 * i) / 6 + tw / 2 - ox, (y1 * (6 - i) + y2 * i) / 6 + th / 3 + (3 - Math.Abs(i - 3)) * Zoom / 2 - oy, Math.Max(2, Zoom), Zoom, 0xFFE5C08E);
        }
        DrawFaith(ox, oy, tw, th);
        foreach (var s in World.Shots)
        {
            // A flecha, do arqueiro ou da torre ao alvo.
            Lively = true;
            int age = Math.Clamp(World.Time - s.When, 0, 3), high = s.High ? 14 * Zoom : 0;
            int fx = (s.From % World.Size + (s.High ? 1 : 0)) * tw + tw / 2, fy = s.From / World.Size * th - high, gx = s.To % World.Size * tw + tw / 2, gy = s.To / World.Size * th;
            for (var i = 0; i < 4; i++)
            {
                var part = (age * 4 + i + 1) / 16f;
                _frame.Fill((int)(fx + (gx - fx) * part) - ox, (int)(fy + (gy - fy) * part) - oy, Math.Max(2, Zoom), Math.Max(1, Zoom), i == 3 ? 0xFFF4F0E4 : 0xFFE5C08E);
            }
        }
        if (_line is { } head && ClientRectangle.Contains(_mouse))
        {
            var tail = Snap(_mouse);
            foreach (var (_, tile) in World.FormationOf(World.Units.FindAll(u => Selected.Contains(u.Id) && u is { Child: false, Boat: 0 }), head.X, head.Y, tail.X, tail.Y))
                _frame.Draw(_sprites.AimRing, tile % World.Size * tw - ox, tile / World.Size * th - oy);
        }
        foreach (var u in World.Units)
            if (u.Health < Unit.MaxHealth && !u.Inside && PlaceOf(u, 0) is var (ux, uy)) Bar(ux - ox + 2 * Zoom, uy - oy, 12 * Zoom, (float)u.Health / Unit.MaxHealth, 0xFFFF6A5A);
        foreach (var a in World.Animals)
            if (a is { Fierce: true, Dead: false } && a.Health < a.Spec.Health && PlaceOf(a, 0) is var (ax, ay)) Bar(ax - ox + 2 * Zoom, ay - oy, 12 * Zoom, (float)a.Health / a.Spec.Health, 0xFFFFB04A);
        foreach (var b in World.Buildings)
        {
            int x = b.X * tw - ox, y = b.Y * th - oy, w = b.Spec.Size * tw;
            if (b.Id == SelectedBuilding)
            {
                _frame.Border(x, y, w, b.Spec.Size * th, Math.Max(1, Zoom / 2), 0xFF8CFF6B);
                if (b.Rally >= 0) _frame.Draw(_sprites.Ring, b.Rally % World.Size * tw - ox, b.Rally / World.Size * th - oy);
            }
            if (b.Claim > 0) Bar(x, y, w, (float)b.Claim / World.ConvertWork, 0xFFC9A0FF);
            else if (!b.Done) Bar(x, y, w, (float)b.Work / b.Spec.Work, b.Damaged ? 0xFFFF6A5A : 0xFFF2B33D);
            else if (b.Kind == BuildingKind.School && World.Players[b.Owner].Research is { } tech) Bar(x, y, w, (float)World.Players[b.Owner].Progress[(int)tech] / Techs.Of(tech).Work, 0xFFC9A0FF);
            else if (World.NextOf(b) != Weapon.None) Bar(x, y, w, (float)b.Training / Weapons.CraftWork, 0xFFF2B33D);
            else if (b.Queue > 0) Bar(x, y, w, (float)b.Training / Rules.TrainTicks, 0xFF7FB8FF);
        }
        if (Placing is { } kind && ClientRectangle.Contains(_mouse))
        {
            var (x, y) = GhostTile(kind);
            var ok = World.CanPlace(Me, kind, x, y);
            var size = Rules.Of(kind).Size;
            _frame.Fill(x * tw - ox, y * th - oy, size * tw, size * th, ok ? 0x6040FF60u : 0x60FF3030u);
            _frame.Draw(_sprites.Building(Colors[Me], kind, 0), x * tw - ox, y * th - oy, ok ? 0x60FF80u : 0xFF4040u);
        }
        if (Demolishing && ClientRectangle.Contains(_mouse) && BuildingUnder(_mouse) is { } doomed && doomed.Owner == Me && doomed.Kind is not (BuildingKind.Center or BuildingKind.Camp))
            _frame.Fill(doomed.X * tw - ox, doomed.Y * th - oy, doomed.Spec.Size * tw, doomed.Spec.Size * th, 0x80FF3030);
        if (Zoning is { } zone && ClientRectangle.Contains(_mouse))
        {
            var (from, to) = ZoneBox();
            int x = Math.Min(from.X, to.X) * tw - ox, y = Math.Min(from.Y, to.Y) * th - oy, w = (Math.Abs(from.X - to.X) + 1) * tw, h = (Math.Abs(from.Y - to.Y) + 1) * th;
            if (Solid) _frame.Fill(x, y, w, h, 0x70000000 | ZoneColors[(int)zone]);
            _frame.Border(x, y, w, h, Math.Max(1, Zoom / 2), 0xFF000000 | ZoneColors[(int)zone]);
        }
        else if (DragBox() is { } box) _frame.Border(box.X, box.Y, box.Width, box.Height, Math.Max(1, Zoom / 2), 0xFF8CFF6B);

        void Bar(int x, int y, int w, float part, uint color)
        {
            var thick = Math.Max(2, Zoom); // legível também de longe
            _frame.Fill(x, y - 4 * thick, w, 3 * thick, 0xFF1B1420);
            _frame.Fill(x + thick, y - 3 * thick, (int)((w - 2 * thick) * part), thick, color);
        }
    }

    /// <summary>Milagres de agora há pouco, presságios e a mira do próximo milagre.</summary>
    private void DrawFaith(int ox, int oy, int tw, int th)
    {
        foreach (var (kind, sx, sy, when, owner) in World.Signs)
        {
            var age = World.Time - when;
            if (age > World.SignTicks) continue;
            Lively = true;
            var color = SpriteSet.Teams[World.Players[owner].Faith.Color];
            int cx = sx * tw + tw / 2 - ox, cy = sy * th + th / 2 - oy;
            if (kind == Miracle.Bolt)
            {
                if (age > 6 || age == 3) continue; // pisca duas vezes
                int x = cx + 12 * Zoom, y = cy - 110 * Zoom;
                for (var i = 0; i < 11; i++)
                {
                    var next = i == 10 ? cx : cx + (int)(MapGenerator.Hash((uint)when, i, 1) % 23 - 11) * Zoom;
                    _frame.Fill(x - Zoom, y, 3 * Zoom, 10 * Zoom, 0xFFFFF6C8);
                    _frame.Fill(Math.Min(x, next), y + 9 * Zoom, Math.Abs(next - x) + 2 * Zoom, 2 * Zoom, 0xFFFFE98A);
                    (x, y) = (next, y + 10 * Zoom);
                }
                _frame.Fill(cx - tw, cy - th / 2, 2 * tw, th, 0x80FFF6C8);
                continue;
            }
            var wide = Math.Max(1, Beliefs.Of(kind).Reach);
            for (var i = 0; i < 6 + 4 * wide; i++)
            {
                var dice = MapGenerator.Hash((uint)when + 5, i, 3);
                int rise = age - (int)(dice >> 20) % 8;
                if (rise is < 0 or > 16) continue;
                int x = cx + ((int)(dice % 1000) - 500) * (2 * wide + 1) * tw / 1000, y = cy + ((int)(dice / 1000 % 1000) - 500) * (2 * wide + 1) * th / 1000 - rise * 2 * Zoom;
                var fade = (uint)(255 - rise * 12) << 24;
                if (kind == Miracle.Heal)
                {
                    // Uma cruz cheia, com contorno e brilho.
                    _frame.Fill(x - Zoom, y - 3 * Zoom, 4 * Zoom, 8 * Zoom, (fade >> 24) * 2 / 3 << 24 | 0x1B1420); _frame.Fill(x - 3 * Zoom, y - Zoom, 8 * Zoom, 4 * Zoom, (fade >> 24) * 2 / 3 << 24 | 0x1B1420);
                    _frame.Fill(x, y - 2 * Zoom, 2 * Zoom, 6 * Zoom, fade | 0xF07A6A); _frame.Fill(x - 2 * Zoom, y, 6 * Zoom, 2 * Zoom, fade | 0xF07A6A);
                    _frame.Fill(x, y - 2 * Zoom, Zoom, 3 * Zoom, fade | 0xFFE3DC);
                    continue;
                }
                _frame.Fill(x, y - Zoom, Zoom, 3 * Zoom, fade | color[0]); _frame.Fill(x - Zoom, y, 3 * Zoom, Zoom, fade | color[1]);
            }
        }
        foreach (var u in World.Omens(Me))
        {
            Lively = true;
            var (ux, uy) = PlaceOf(u, 0);
            var color = SpriteSet.Teams[World.Players[Me].Faith.Color];
            var omen = World.Players[Me].Faith.Omen;
            for (var i = 0; i < 4; i++)
            {
                var turn = (World.Time * (3 + i % 2) + i * 47) * 0.045;
                int x = ux - ox + tw / 2 + (int)(Math.Cos(turn) * (9 + 2 * i)) * Zoom, y = uy - oy - 2 * Zoom + (int)(Math.Sin(turn * 1.3 + i) * 8) * Zoom, beat = (World.Time + i) % 4 < 2 ? 2 : 1;
                uint light = 0xFF000000 | color[0], main = 0xFF000000 | color[1];
                const uint ink = 0xFF1B1420;
                switch (omen)
                {
                    case 0: // borboletas
                        _frame.Fill(x - beat * Zoom, y - Zoom, beat * Zoom, 2 * Zoom, light); _frame.Fill(x + Zoom, y - Zoom, beat * Zoom, 2 * Zoom, main);
                        _frame.Fill(x, y - Zoom, Zoom, 3 * Zoom, ink);
                        break;
                    case 1: // brilhos
                        _frame.Fill(x, y - beat * Zoom, Zoom, (2 * beat + 1) * Zoom, light); _frame.Fill(x - beat * Zoom, y, (2 * beat + 1) * Zoom, Zoom, light);
                        break;
                    case 2: // passarinhos
                        _frame.Fill(x - 2 * Zoom, y, 4 * Zoom, 2 * Zoom, main); _frame.Fill(x + 2 * Zoom, y - Zoom, 2 * Zoom, 2 * Zoom, light); _frame.Fill(x + 4 * Zoom, y, Zoom, Zoom, 0xFFF2B33D);
                        _frame.Fill(x - Zoom, y + (beat == 2 ? -2 : 1) * Zoom, 2 * Zoom, 2 * Zoom, light);
                        break;
                    default: // folhas
                        _frame.Fill(x, y, 2 * Zoom, Zoom, light); _frame.Fill(x - Zoom, y + Zoom, 3 * Zoom, Zoom, main); _frame.Fill(x - 2 * Zoom, y + 2 * Zoom, Zoom, Zoom, ink);
                        break;
                }
            }
        }
        if (Casting is not { } aimed || !ClientRectangle.Contains(_mouse)) return;
        var paint = SpriteSet.Teams[World.Players[Me].Faith.Color][0];
        if (Beliefs.Of(aimed).Reach is >= 0 and var reach)
        {
            var (x, y) = AimAt(_mouse);
            _frame.Border((x - reach) * tw - ox, (y - reach) * th - oy, (2 * reach + 1) * tw, (2 * reach + 1) * th, Math.Max(1, Zoom), 0xFF000000 | paint);
        }
        else if (UnitAt(_mouse) is { } person && person.Owner == Me) { var body = BodyOf(person); _frame.Border(body.X, body.Y, body.Width, body.Height, Math.Max(1, Zoom), 0xFF000000 | paint); }
    }

    /// <summary>O raio e a calmaria acertam o animal, mesmo com o clique na cabeça dele.</summary>
    private (int X, int Y) AimAt(Point p) => Casting is (Miracle.Bolt or Miracle.Calm) && AnimalAt(p) is { } a ? (a.X, a.Y) : TileAt(p);

    // ---------- Mouse ----------

    public void StartCasting(Miracle miracle) { DropTool(); Casting = miracle; Cursor = Cursors.Cross; }

    public void StartPlacing(BuildingKind? kind) { DropTool(); Placing = kind; }
    public void StartDemolishing() { DropTool(); Demolishing = true; Cursor = Cursors.Cross; }
    public void DropTool() { Placing = null; Casting = null; Zoning = null; Demolishing = false; _press = null; _zoneStart = null; Cursor = Cursors.Default; }

    public void StartZoning(ZoneKind kind) { DropTool(); Zoning = kind; Cursor = Cursors.Cross; }

    /// <summary>Cantos da área sendo marcada, presos ao mapa.</summary>
    private ((int X, int Y) From, (int X, int Y) To) ZoneBox()
    {
        return (_zoneStart ?? Snap(_mouse), Snap(_mouse));
    }

    private (int X, int Y) Snap(Point p) { var (x, y) = TileAt(p); return (Math.Clamp(x, 0, World.Size - 1), Math.Clamp(y, 0, World.Size - 1)); }

    private (int X, int Y) GhostTile(BuildingKind kind)
    {
        var back = Rules.Of(kind).Size - 1;
        return TileAt(new Point(_mouse.X - back * SpriteSet.TileWidth * Zoom / 2, _mouse.Y - back * SpriteSet.TileHeight * Zoom / 2));
    }

    private Rectangle? DragBox()
    {
        if (_press is not { } a || Math.Abs(_mouse.X - a.X) + Math.Abs(_mouse.Y - a.Y) < 8) return null;
        return Rectangle.FromLTRB(Math.Min(a.X, _mouse.X), Math.Min(a.Y, _mouse.Y), Math.Max(a.X, _mouse.X) + 1, Math.Max(a.Y, _mouse.Y) + 1);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _mouse = e.Location;
        if (e.Button == MouseButtons.Middle) _drag = e.Location;
        else if (e.Button == MouseButtons.Right)
        {
            // Arrastar move a câmera ou, em combate, forma a fila; soltar no lugar dá a ordem.
            (_right, _panned) = (e.Location, false);
        }
        else if (e.Button == MouseButtons.Left && Placing is { } kind)
        {
            var (x, y) = GhostTile(kind);
            var more = ModifierKeys.HasFlag(Keys.Shift);
            if (!more && World.CanPlace(Me, kind, x, y)) Placing = null;
            Placed?.Invoke(kind, x, y, more);
        }
        else if (e.Button == MouseButtons.Left && Casting is { } miracle)
        {
            var (x, y) = AimAt(e.Location);
            if (Beliefs.Of(miracle).Reach >= 0) { if (World.Inside(x, y)) MiracleAimed?.Invoke(miracle, x, y, null); }
            else if (UnitAt(e.Location) is { } person && person.Owner == Me) MiracleAimed?.Invoke(miracle, person.X, person.Y, person);
        }
        else if (e.Button == MouseButtons.Left && Demolishing)
        {
            if (BuildingUnder(e.Location) is { } chosen) DemolishChosen?.Invoke(chosen);
        }
        else if (e.Button == MouseButtons.Left && Zoning is not null) { _zoneStart = null; _zoneStart = ZoneBox().From; }
        else if (e.Button == MouseButtons.Left) _press = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _mouse = e.Location;
        base.OnMouseMove(e);
        if (_right is { } start)
        {
            if (!_panned && Math.Abs(e.X - start.X) + Math.Abs(e.Y - start.Y) < LogicalToDeviceUnits(6)) return;
            _panned = true;
            if (_line is null && !HasTool && Troops) _line = Snap(start);
            if (_line is not null) return;
            Pan(start.X - e.X, start.Y - e.Y);
            _right = e.Location;
            return;
        }
        if (_drag is not { } from) return;
        Pan(from.X - e.X, from.Y - e.Y);
        _drag = e.Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Middle) _drag = null;
        if (e.Button == MouseButtons.Right && _right is not null)
        {
            _right = null;
            if (_line is { } head) { _line = null; FormationDrawn?.Invoke(head, Snap(e.Location)); }
            else if (!_panned) Command(e.Location);
        }
        if (e.Button != MouseButtons.Left) return;
        _mouse = e.Location;
        if (_zoneStart is not null)
        {
            var (from, to) = ZoneBox();
            _zoneStart = null;
            if (Zoning is { } kind) ZoneDrawn?.Invoke(kind, from, to);
            return;
        }
        if (_press is null) return;
        var box = DragBox();
        _press = null;
        if (!ModifierKeys.HasFlag(Keys.Shift)) { Selected.Clear(); SelectedBuilding = 0; }
        SelectedAnimal = SelectedArea = 0;
        if (box is { } area) SelectIn(area);
        else if (UnitAt(e.Location) is { } unit)
        {
            if (unit.Owner == Me && !Selected.Add(unit.Id)) Selected.Remove(unit.Id);
            SelectedBuilding = 0;
        }
        else if (Selected.Count == 0 && AnimalAt(e.Location) is { } animal) (SelectedAnimal, SelectedBuilding) = (animal.Id, 0);
        else if (BuildingUnder(e.Location) is { } building && Selected.Count == 0) SelectedBuilding = building.Id;
        else if (AreasShown && Selected.Count == 0 && TileAt(e.Location) is var (tx, ty) && (World.AreaAt(tx, ty) ?? World.WatchAt(tx, ty)) is { } marked && marked.Owner == Me) SelectedArea = marked.Id;
        SelectionChanged?.Invoke();
    }

    private void Command(Point at)
    {
        if (HasTool) DropTool();
        else if (_press is not null) return;
        else if (Troops && UnitAt(at) is { } foe && foe.Owner != Me) FoeCommanded?.Invoke(foe);
        else if ((Selected.Count > 0 || SelectedBuilding == 0) && AnimalAt(at) is { } animal) AnimalCommanded?.Invoke(animal);
        else if (TargetAt(at) is var (x, y) && World.Inside(x, y)) Commanded?.Invoke(x, y);
    }

    /// <summary>Dois cliques em um colono escolhem todos os que estão na tela.</summary>
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left || HasTool || UnitAt(e.Location)?.Owner != Me) return;
        _press = null;
        SelectIn(ClientRectangle);
        SelectionChanged?.Invoke();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && MouseButtons == MouseButtons.None) { _press = _drag = _right = null; _zoneStart = _line = null; }
    }

    private Rectangle BodyOf(Unit u)
    {
        if (u.Inside) return Rectangle.Empty;
        var (x, y) = PlaceOf(u, 0);
        var (ox, oy) = Origin;
        var body = new Rectangle(x - ox + 3 * Zoom, y - oy - 5 * Zoom, 10 * Zoom, 15 * Zoom);
        if (Zoom == 1) body.Inflate(3, 2); // de longe, uma folga para acertar o clique
        return body;
    }

    private void SelectIn(Rectangle area)
    {
        SelectedBuilding = 0;
        foreach (var u in World.Units) if (u.Owner == Me && !u.Inside && area.IntersectsWith(BodyOf(u))) Selected.Add(u.Id);
    }

    private Unit? UnitAt(Point p)
    {
        Unit? best = null;
        foreach (var u in World.Units) if (BodyOf(u).Contains(p) && (best is null || u.Y >= best.Y)) best = u;
        return best;
    }

    private Animal? AnimalAt(Point p)
    {
        var (ox, oy) = Origin;
        Animal? best = null;
        foreach (var a in World.Animals)
        {
            var (x, y) = PlaceOf(a, 0);
            var body = new Rectangle(x - ox, y - oy - 2 * Zoom, 16 * Zoom, 13 * Zoom);
            if (Zoom == 1) body.Inflate(3, 2);
            if (body.Contains(p) && (best is null || a.Y >= best.Y)) best = a;
        }
        return best;
    }

    /// <summary>Clicar no telhado também vale: a construção é desenhada acima da área que ocupa.</summary>
    private Building? BuildingUnder(Point p)
    {
        var (x, y) = TileAt(p);
        if (World.BuildingAt(x, y) is { } b) return b;
        if (World.Inside(x, y) && World.NodeAt(x, y) != NodeKind.None) return null;
        return World.BuildingAt(x, y + 1) is { Done: true } below ? below : null;
    }

    private (int X, int Y) TargetAt(Point p)
    {
        var (x, y) = TileAt(p);
        if (!World.Inside(x, y) || World.NodeAt(x, y) != NodeKind.None || World.PileAt(x, y) > 0 || World.BuildingAt(x, y) is not null) return (x, y);
        if (World.Inside(x, y + 1) && World.NodeAt(x, y + 1) is NodeKind.Tree or NodeKind.Fruit) return (x, y + 1); // clicou na copa
        return BuildingUnder(p) is not null ? (x, y + 1) : (x, y);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _frame.Dispose();
        base.Dispose(disposing);
    }
}
