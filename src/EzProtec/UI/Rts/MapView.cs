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
    private Point? _press, _drag;
    private (int X, int Y)? _zoneStart; // em casas do mapa: a câmera pode andar durante o arrasto
    private Point _mouse;
    private bool _stale = true;
    private (World?, int, int, int, Lens, int, int) _ground; // com o que o chão guardado foi desenhado

    public World World = null!;
    public int Me;
    /// <summary>Transparência de tudo, de 0 a <see cref="MaxFade"/>: além disso o jogo sumiria.</summary>
    public int Fade;
    public const int MaxFade = 85;
    private bool _solid;
    /// <summary>Modo Janela: o chão é desenhado por inteiro, sem print nem transparência.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Solid
    {
        get => _solid;
        set { if (value == _solid) return; _solid = value; _sprites = new SpriteSet(Zoom, value); _stale = true; }
    }
    /// <summary>Ids dos aldeões selecionados.</summary>
    public readonly HashSet<int> Selected = [];
    public int SelectedBuilding, SelectedAnimal;
    /// <summary>Há um animal andando na tela.</summary>
    public bool Lively { get; private set; }
    /// <summary>Botão direito em um animal.</summary>
    public event Action<Animal>? AnimalCommanded;
    public BuildingKind? Placing { get; private set; }
    /// <summary>O próximo clique escolhe o que demolir.</summary>
    public bool Demolishing { get; private set; }
    /// <summary>Escolhido na aba Visualizador.</summary>
    public Lens Lens;
    /// <summary>O que está pintado agora: posicionar uma roça ou mina já mostra o solo que interessa.</summary>
    public Lens ShownLens => Placing == BuildingKind.Mine ? Lens.Ore : Zoning is not null || ShowZones ? Lens.Zones : Lens;
    /// <summary>A aba Áreas está aberta.</summary>
    public bool ShowZones;
    /// <summary>Área que o próximo arrasto marca; None apaga.</summary>
    public ZoneKind? Zoning { get; private set; }
    public bool HasTool => Demolishing || Zoning is not null || Placing is not null;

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

    public void SetBackground(Image? picture)
    {
        _background?.Dispose();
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
        var ground = (World, left, top, Zoom, ShownLens, World.Time / 12, World.MapVersion);
        if (ground != _ground)
        {
            _ground = ground;
            _frame.BeginGround();
            DrawGround();
            _frame.KeepGround();
        }
        else _frame.Begin();
        FindAims();
        Collect(betweenTicks);
        foreach (var p in _pieces) _frame.Draw(p.Sprite, p.X, p.Y);
        DrawRoutes(betweenTicks);
        DrawMarks();
        if (!Solid) _frame.Fade(Fade);
        using var g = CreateGraphics();
        _frame.Show(g);
    }

    /// <summary>As barras ficam com metade da transparência: com a mesma do mapa, o texto delas se confundiria com o da tela.</summary>
    public void FadePanel(Graphics g, Rectangle place) => _frame.FadePanel(g, place, Solid ? 0 : Fade / 2);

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
                if (lens != Lens.None && LensColor(World, lens, x, y) is > 0 and var paint) _frame.Fill(px, py, tw, th, 0x78000000 | paint);
                if ((ground == Ground.Common ? look % 14 == 0 : ground == Ground.Fertile && look % 6 == 0) && World.NodeAt(x, y) == NodeKind.None
                    && World.SproutAt(x, y) == NodeKind.None && !World.IsBareFruitTree(x, y) && World.BuildingAt(x, y) is null)
                    _frame.Draw(_sprites.Tufts[look / 14 % 3], px, py);
            }
    }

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
                Add(foot, _sprites.Building(b.Owner, b.Kind, World.Players[b.Owner].Era), x, y);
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
            if (a.Id == SelectedAnimal) Add(y + th - 1, _sprites.Ring, x, y);
            Add(y + th, _sprites.AnimalOf(a.Kind, a.Adult, a.Walking ? 1 + World.Time / 4 % 2 : 0, a.X != a.FromX ? a.X < a.FromX : a.Id % 2 == 0, a.Dead), x, y, 1);
            if (a.LedBy == 0 && !a.Dead && (a.Task == AnimalTask.Capture && a.MarkedBy == Me ? 0 : a.Task == AnimalTask.Hunt && a.MarkedBy == Me ? 1 : a.Ready && a.Owner == Me ? 2 : -1) is >= 0 and var sign) Add(y + th, _sprites.SignOf(sign), x, y, 1);
        }

        foreach (var u in World.Units)
        {
            if (Math.Max(u.X, u.FromX) < left || Math.Min(u.X, u.FromX) > right || Math.Max(u.Y, u.FromY) < top || Math.Min(u.Y, u.FromY) > bottom) continue;
            var (x, y) = PlaceOf(u, between);
            if (Selected.Contains(u.Id)) Add(y + th - 1, _sprites.Ring, x, y);
            if (u.Mounted) Add(y + th, _sprites.AnimalOf(AnimalKind.Horse, true, u.Walking ? 1 + World.Time / 2 % 2 : 0, FacesLeft(u), false), x, y, 1);
            Add(y + th, _sprites.Villager(u.Owner, World.PersonOf(u), u.Mounted && !u.Working ? SpriteSet.Pose.Stand : PoseOf(u), FacesLeft(u), u.Child), x, u.Mounted ? y - 6 * Zoom : y, u.Mounted ? 0 : 1);
            if (World.IsWading(u)) Add(y + th, _sprites.Ripple, x, y, 2);
            if (u.Boat != 0) Add(y + th, _sprites.BoatOf(FacesLeft(u)), x, y + 5 * Zoom, 2); // por cima das pernas
            if (u.Hungry && u.Owner == Me) Add(y + th, _sprites.Hungry, x, y, 1);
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
    private static readonly uint[] ZoneColors = [0xFF4040, 0xF0C030, 0xF0508C, 0x2FA84F, 0x30C8F0, 0xB8E06A, 0xD9A06A, 0xD9A06A, 0xFFE0A0, 0xFF5040, 0xE5C08E];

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
            case Lens.Zones: return world.ZoneAt(x, y) is not ZoneKind.None and var zone ? ZoneColors[(int)zone] : 0;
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
            Lens.Soil => Rules.GroundNames[(int)ground] + (ground < Ground.Ford ? $": plantar cresce a {Rules.Fertility(ground)}% da velocidade." : "."),
            Lens.Ore when World.NodeAt(x, y) is NodeKind.Stone or NodeKind.Metal => $"Jazida: restam {World.AmountAt(x, y)}.",
            Lens.Ore => ground == Ground.Rock ? $"Uma mina aqui dá {World.MetalAt(x, y)}% metal e {100 - World.MetalAt(x, y)}% pedra." : "Sem minério aqui.",
            Lens.Fish => World.NodeAt(x, y) == NodeKind.Fish ? $"Cardume: restam {World.AmountAt(x, y)}." : Rules.GroundNames[(int)ground] + ".",
            Lens.Zones when Zoning == ZoneKind.Grow => Rules.GroundNames[(int)ground] + (Rules.Fertility(ground) > 0 ? $": cresce a {Rules.Fertility(ground)}% da velocidade." : ": não serve para plantar."),
            _ => "",
        };
    }

    /// <summary>Posição no mapa, em pixels da tela, deslizando entre as casas. Cada um fica um pouco fora do centro, para não se cobrirem.</summary>
    private (int X, int Y) PlaceOf(Unit u, float between)
    {
        var part = u.Walking ? Math.Min(1, (u.Step + between) / u.StepLength) : 1;
        var x = (u.FromX + (u.X - u.FromX) * part) * SpriteSet.TileWidth + u.Id * 5 % 7 - 3;
        var y = (u.FromY + (u.Y - u.FromY) * part) * SpriteSet.TileHeight + u.Id * 3 % 5 - 2;
        return ((int)(x * Zoom), (int)(y * Zoom));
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

    private bool FacesLeft(Unit u)
    {
        var goal = !u.Working ? u.X : u.Order is Order.Gather or Order.Tend or Order.Fence && u.Target >= 0 ? u.Target % World.Size : u.Order is Order.Capture or Order.Hunt or Order.Care ? World.FindAnimal(u.Target)?.X ?? u.X : World.FindBuilding(u.Target)?.X ?? u.X;
        return goal != u.X ? goal < u.X : u.X != u.FromX ? u.X < u.FromX : u.Id % 2 == 0;
    }

    private void DrawMarks()
    {
        int tw = SpriteSet.TileWidth * Zoom, th = SpriteSet.TileHeight * Zoom;
        var (ox, oy) = Origin;
        foreach (var a in World.Animals)
        {
            // A corda, do aldeão ao animal.
            if (a.LedBy == 0 || World.Units.Find(u => u.Id == a.LedBy) is not { } holder) continue;
            var ((x1, y1), (x2, y2)) = (PlaceOf(holder, 0), PlaceOf(a, 0));
            for (var i = 1; i < 6; i++) _frame.Fill((x1 * (6 - i) + x2 * i) / 6 + tw / 2 - ox, (y1 * (6 - i) + y2 * i) / 6 + th / 3 + (3 - Math.Abs(i - 3)) * Zoom / 2 - oy, Math.Max(2, Zoom), Zoom, 0xFFE5C08E);
        }
        foreach (var b in World.Buildings)
        {
            int x = b.X * tw - ox, y = b.Y * th - oy, w = b.Spec.Size * tw;
            if (b.Id == SelectedBuilding)
            {
                _frame.Border(x, y, w, b.Spec.Size * th, Math.Max(1, Zoom / 2), 0xFF8CFF6B);
                if (b.Rally >= 0) _frame.Draw(_sprites.Ring, b.Rally % World.Size * tw - ox, b.Rally / World.Size * th - oy);
            }
            if (!b.Done) Bar(x, y, w, (float)b.Work / b.Spec.Work, 0xFFF2B33D);
            else if (b.Kind == BuildingKind.School && World.Players[b.Owner].Research is { } tech) Bar(x, y, w, (float)World.Players[b.Owner].Progress[(int)tech] / Techs.Of(tech).Work, 0xFFC9A0FF);
            else if (b.Queue > 0) Bar(x, y, w, (float)b.Training / Rules.TrainTicks, 0xFF7FB8FF);
        }
        if (Placing is { } kind && ClientRectangle.Contains(_mouse))
        {
            var (x, y) = GhostTile(kind);
            var ok = World.CanPlace(Me, kind, x, y);
            var size = Rules.Of(kind).Size;
            _frame.Fill(x * tw - ox, y * th - oy, size * tw, size * th, ok ? 0x6040FF60u : 0x60FF3030u);
            _frame.Draw(_sprites.Building(Me, kind, 0), x * tw - ox, y * th - oy, ok ? 0x60FF80u : 0xFF4040u);
        }
        if (Demolishing && ClientRectangle.Contains(_mouse) && BuildingUnder(_mouse) is { } doomed && doomed.Owner == Me && doomed.Kind is not (BuildingKind.Center or BuildingKind.Camp))
            _frame.Fill(doomed.X * tw - ox, doomed.Y * th - oy, doomed.Spec.Size * tw, doomed.Spec.Size * th, 0x80FF3030);
        if (Zoning is { } zone && ClientRectangle.Contains(_mouse))
        {
            var (from, to) = ZoneBox();
            int x = Math.Min(from.X, to.X) * tw - ox, y = Math.Min(from.Y, to.Y) * th - oy, w = (Math.Abs(from.X - to.X) + 1) * tw, h = (Math.Abs(from.Y - to.Y) + 1) * th;
            _frame.Fill(x, y, w, h, 0x70000000 | ZoneColors[(int)zone]);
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

    // ---------- Mouse ----------

    public void StartPlacing(BuildingKind? kind) { DropTool(); Placing = kind; }
    public void StartDemolishing() { DropTool(); Demolishing = true; Cursor = Cursors.Cross; }
    public void DropTool() { Placing = null; Zoning = null; Demolishing = false; _press = null; _zoneStart = null; Cursor = Cursors.Default; }

    public void StartZoning(ZoneKind kind) { DropTool(); Zoning = kind; Cursor = Cursors.Cross; }

    /// <summary>Cantos da área sendo marcada, presos ao mapa.</summary>
    private ((int X, int Y) From, (int X, int Y) To) ZoneBox()
    {
        (int X, int Y) Snap(Point p) { var (x, y) = TileAt(p); return (Math.Clamp(x, 0, World.Size - 1), Math.Clamp(y, 0, World.Size - 1)); }
        return (_zoneStart ?? Snap(_mouse), Snap(_mouse));
    }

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
            if (HasTool) DropTool();
            else if (_press is null && Selected.Count > 0 && AnimalAt(e.Location) is { } animal) AnimalCommanded?.Invoke(animal);
            else if (_press is null) { var (x, y) = TargetAt(e.Location); if (World.Inside(x, y)) Commanded?.Invoke(x, y); }
        }
        else if (e.Button == MouseButtons.Left && Placing is { } kind)
        {
            var (x, y) = GhostTile(kind);
            var more = ModifierKeys.HasFlag(Keys.Shift);
            if (!more && World.CanPlace(Me, kind, x, y)) Placing = null;
            Placed?.Invoke(kind, x, y, more);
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
        if (_drag is not { } from) return;
        Pan(from.X - e.X, from.Y - e.Y);
        _drag = e.Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Middle) _drag = null;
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
        SelectedAnimal = 0;
        if (box is { } area) SelectIn(area);
        else if (UnitAt(e.Location) is { } unit)
        {
            if (unit.Owner == Me && !Selected.Add(unit.Id)) Selected.Remove(unit.Id);
            SelectedBuilding = 0;
        }
        else if (Selected.Count == 0 && AnimalAt(e.Location) is { } animal) (SelectedAnimal, SelectedBuilding) = (animal.Id, 0);
        else if (BuildingUnder(e.Location) is { } building && Selected.Count == 0) SelectedBuilding = building.Id;
        SelectionChanged?.Invoke();
    }

    /// <summary>Dois cliques em um aldeão escolhem todos os que estão na tela.</summary>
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
        if (!Capture && MouseButtons == MouseButtons.None) { _press = _drag = null; _zoneStart = null; }
    }

    private Rectangle BodyOf(Unit u)
    {
        var (x, y) = PlaceOf(u, 0);
        var (ox, oy) = Origin;
        var body = new Rectangle(x - ox + 3 * Zoom, y - oy - 5 * Zoom, 10 * Zoom, 15 * Zoom);
        if (Zoom == 1) body.Inflate(3, 2); // de longe, uma folga para acertar o clique
        return body;
    }

    private void SelectIn(Rectangle area)
    {
        SelectedBuilding = 0;
        foreach (var u in World.Units) if (u.Owner == Me && area.IntersectsWith(BodyOf(u))) Selected.Add(u.Id);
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
        if (!World.Inside(x, y) || World.NodeAt(x, y) != NodeKind.None || World.BuildingAt(x, y) is not null) return (x, y);
        if (World.Inside(x, y + 1) && World.NodeAt(x, y + 1) is NodeKind.Tree or NodeKind.Fruit) return (x, y + 1); // clicou na copa
        return BuildingUnder(p) is not null ? (x, y + 1) : (x, y);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _background?.Dispose(); _frame.Dispose(); }
        base.Dispose(disposing);
    }
}
