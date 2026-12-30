using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>Mapa-múndi, aberto sobre o mapa com a aba Mundo: as regiões, onde há gente e quem está viajando. Clicar em uma região monta a expedição para lá.</summary>
internal sealed class RealmMap : VillageControl
{
    private const int Columns = 2 * Planet.ReachX + 1, Rows = 2 * Planet.ReachY + 1, CellW = 24, CellH = 18;
    private static readonly string[] Seas = ["Terra firme", "Litoral", "Mar e ilhas"];

    private Bitmap? _land;
    private Planet? _planet;
    private string _key = "";
    private (int X, int Y) _here, _chosen;
    private (int X, int Y)? _over;

    public event Action<int, int>? Chosen;

    public void Show(Planet planet, string key, (int X, int Y) here, (int X, int Y) chosen)
    {
        if (planet != _planet) { _land?.Dispose(); _land = DrawLand(planet); }
        (_planet, _key, _here, _chosen) = (planet, key, here, chosen);
        ShowIfChanged(HashCode.Combine(planet, here, chosen, planet.Time / 10));
    }

    /// <summary>O que já se conhece: em volta de onde alguém da vila esteve.</summary>
    public static bool Known(Planet planet, int x, int y)
    {
        for (var dy = -1; dy <= 1; dy++) for (var dx = -1; dx <= 1; dx++) if (planet.Visited(x + dx, y + dy)) return true;
        return false;
    }

    public static string About(Planet planet, int x, int y, string key)
    {
        var info = planet.InfoOf(x, y);
        var known = Known(planet, x, y);
        var home = planet.HomeOf(key);
        var lines = new List<string> { Seas[info.Sea] + (home is { } h && h != (x, y) ? $", a {Planet.Distance(h.X, h.Y, x, y)} de casa" : home == (x, y) ? ". Sua vila" : "") };
        if (planet.OwnerOf(x, y) is { } owner && owner != key) lines.Add($"Vila de {planet.NameOf(owner)}{(planet.IsAway(owner) ? ", fora do jogo" : "")}");
        lines.Add(!known ? "Ninguém da vila passou por perto ainda." : $"Mais comum: {AnimalSpec.Of(info.Likes).Plural}. " + (info.Ruins == 0 ? "Sem ruínas." : info.Ruins == 1 ? "1 assentamento abandonado." : $"{info.Ruins} assentamentos abandonados."));
        return string.Join("\n", lines);
    }

    /// <summary>O mesmo relevo de que as regiões são recortes, visto de longe.</summary>
    private static Bitmap DrawLand(Planet planet)
    {
        var geography = Geography.Of(planet.Realm, planet.Kind);
        var land = new Bitmap(Columns * CellW, Rows * CellH);
        const int step = World.Size / CellW, down = World.Size / CellH;
        for (var y = 0; y < land.Height; y++)
            for (var x = 0; x < land.Width; x++)
            {
                var color = geography.At(x * step + step / 2 - Planet.ReachX * World.Size, y * down + down / 2 - Planet.ReachY * World.Size, step) switch
                {
                    Relief.Sea => 0x2F6C9Fu, Relief.Water => 0x4C98C4u, Relief.Rock => 0x8C8F98u, Relief.Forest => MapGenerator.Hash(planet.Realm, x, y) % 3 == 0 ? 0x2F6B3Au : 0x3F7A44u, Relief.Fertile => 0x5F8F45u, _ => 0x7C9A5Eu,
                };
                land.SetPixel(x, y, Color.FromArgb(unchecked((int)PixelCanvas.Soften(0xFF000000 | color))));
            }
        return land;
    }

    private int Times => Math.Max(1, Math.Min((Width - S(24)) * 3 / 4 / (Columns * CellW), (Height - S(24)) / (Rows * CellH)));
    private Rectangle MapArea => new(S(12), (Height - Times * Rows * CellH) / 2, Times * Columns * CellW, Times * Rows * CellH);
    private Rectangle CellAt(int x, int y) => new(MapArea.X + (x + Planet.ReachX) * CellW * Times, MapArea.Y + (y + Planet.ReachY) * CellH * Times, CellW * Times, CellH * Times);

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        if (_planet is null || _land is null) return;
        var area = MapArea;
        var state = g.Save();
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.DrawImage(_land, area);
        g.Restore(state);
        using var fog = new SolidBrush(Color.FromArgb(120, Back));
        using var grid = new Pen(Color.FromArgb(70, Back));
        for (var y = -Planet.ReachY; y <= Planet.ReachY; y++)
            for (var x = -Planet.ReachX; x <= Planet.ReachX; x++)
            {
                var cell = CellAt(x, y);
                var known = Known(_planet, x, y);
                if (!known) g.FillRectangle(fog, cell);
                g.DrawRectangle(grid, cell);
                if (known && _planet.InfoOf(x, y).Ruins > 0) Label(cell, "▲", Color.FromArgb(225, 214, 200), ContentAlignment.TopRight);
            }
        // Onde os amigos moram se sabe desde o começo.
        foreach (var (key, (x, y)) in _planet.Homes)
            if (key != _key) Label(CellAt(x, y), "⌂", Color.FromArgb(unchecked((int)(0xFF000000 | SpriteSet.Teams[_planet.NumberOf(key)][_planet.IsAway(key) ? 1 : 0]))), ContentAlignment.MiddleCenter);
        foreach (var world in _planet.Live)
        {
            var cell = CellAt(world.RegionX, world.RegionY);
            foreach (var (player, i) in world.Players.Select((p, i) => (p, i)))
            {
                var mine = player.Key == _key;
                var people = world.Units.Count(u => u.Owner == i);
                if (people == 0 && world.CenterOf(i) is null || !mine && world.CenterOf(i) is not null) continue;
                Label(cell, (world.CenterOf(i) is null ? "" : "⌂ ") + people, mine ? Gold : Bright, ContentAlignment.MiddleCenter);
            }
        }
        foreach (var c in _planet.Caravans)
        {
            Point Middle(int x, int y) { var r = CellAt(x, y); return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }
            Point a = Middle(c.FromX, c.FromY), b = Middle(c.Group.ToX, c.Group.ToY);
            using var road = new Pen(Bright, S(2)) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
            g.DrawLine(road, a, b);
            var part = 1 - (float)c.Left / c.Total;
            Theme.Fill(g, new Rectangle((int)(a.X + (b.X - a.X) * part) - S(5), (int)(a.Y + (b.Y - a.Y) * part) - S(5), S(10), S(10)), S(5), c.Key == _key ? Gold : Bright);
        }
        Frame(_here, Color.FromArgb(140, 214, 120), S(2));
        if (_over is { } over) Frame(over, Bright, S(1));
        Frame(_chosen, Gold, S(3));

        var (sx, sy) = _over ?? _chosen;
        var text = Rectangle.FromLTRB(area.Right + S(18), S(14), Width - S(12), Height - S(10));
        Theme.Write(g, _planet.InfoOf(sx, sy).Name, Theme.Font(S(17), true), text with { Height = S(26) }, Bright);
        TextRenderer.DrawText(g, About(_planet, sx, sy, _key) + "\n\n⌂ vila   ▲ ruínas   nº: pessoas",
            Theme.Font(S(13)), text with { Y = text.Y + S(32), Height = text.Height - S(62) }, Dim, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        Theme.Write(g, $"Seed {_planet.Realm}  ·  {(_planet.Kind == WorldKind.Oceans ? "vários oceanos" : "terra firme")}  ·  {Rules.Levels[(int)_planet.Level]}", Theme.Font(S(13)), text with { Y = text.Bottom - S(24), Height = S(22) }, Gold);

        void Frame((int X, int Y) at, Color color, int thick) { using var pen = new Pen(color, thick); var r = CellAt(at.X, at.Y); g.DrawRectangle(pen, r.X + thick / 2, r.Y + thick / 2, r.Width - thick, r.Height - thick); }
        void Label(Rectangle cell, string what, Color color, ContentAlignment where)
        {
            var font = Theme.Font(S(where == ContentAlignment.TopRight ? 9 : 14), true);
            var flags = TextFormatFlags.NoPadding | (where == ContentAlignment.TopRight ? TextFormatFlags.Right | TextFormatFlags.Top : TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            foreach (var (dx, dy) in ((int, int)[])[(-1, 0), (1, 0), (0, -1), (0, 1)]) TextRenderer.DrawText(g, what, font, cell with { X = cell.X + dx, Y = cell.Y + dy }, Back, flags);
            TextRenderer.DrawText(g, what, font, cell, color, flags);
        }
    }

    private (int X, int Y)? Find(Point p)
    {
        if (!MapArea.Contains(p)) return null;
        return ((p.X - MapArea.X) / (CellW * Times) - Planet.ReachX, (p.Y - MapArea.Y) / (CellH * Times) - Planet.ReachY);
    }

    private void Hover((int X, int Y)? cell)
    {
        if (cell == _over) return;
        _over = cell;
        Cursor = cell is null ? Cursors.Default : Cursors.Hand;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(Find(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(null); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || Find(e.Location) is not { } cell) return;
        Chosen?.Invoke(cell.X, cell.Y);
    }

    protected override void Dispose(bool disposing) { if (disposing) _land?.Dispose(); base.Dispose(disposing); }
}
