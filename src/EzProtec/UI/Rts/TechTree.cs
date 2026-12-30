using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>Árvore de tecnologias, aberta sobre o mapa com a aba Pesquisa. Cada coluna depende da anterior; clicar escolhe o que estudar.</summary>
internal sealed class TechTree : VillageControl
{
    private static readonly int[] Column = [.. Enumerable.Range(0, Techs.Count).Select(i => Depth((Tech)i))];
    private static readonly int Columns = Column.Max() + 1, Rows = Column.GroupBy(c => c).Max(g => g.Count());

    private readonly (string State, Color Color, float Part)[] _state = new (string, Color, float)[Techs.Count];
    private readonly string?[] _problem = new string?[Techs.Count];
    private Player? _player;
    private Bitmap[] _icons = [];
    private int _over = -1;

    public event Action<Tech>? Chosen;

    private static int Depth(Tech tech) => Techs.Of(tech).Needs is { Length: > 0 } needs ? needs.Max(Depth) + 1 : 0;

    public static GameIcon IconFor(Tech tech) => tech switch
    {
        Tech.Axes => GameIcon.Chop, Tech.Baskets => GameIcon.Basket, Tech.Rods => GameIcon.Fish, Tech.Sowing => GameIcon.Grow, Tech.Village => GameIcon.NextEra,
        Tech.MetalTools => GameIcon.Build, Tech.Irrigation => GameIcon.Water, Tech.Granary => GameIcon.Food, Tech.Carts => GameIcon.Cart, Tech.Masonry => GameIcon.House, Tech.Ropes => GameIcon.Rope, Tech.Bows => GameIcon.Bow, Tech.Nets => GameIcon.Net, Tech.Clothes => GameIcon.Shirt, Tech.Boats => GameIcon.Boat, Tech.Bridges => GameIcon.Bridge, _ => GameIcon.Mine,
    };

    public void Show(World world, int me, Bitmap[] icons)
    {
        _icons = icons;
        _player = world.Players[me];
        var hash = new HashCode();
        for (var i = 0; i < Techs.Count; i++)
        {
            var tech = (Tech)i;
            _problem[i] = world.WhyNotResearch(me, tech);
            var part = (float)_player.Progress[i] / Techs.Of(tech).Work;
            var percent = $"{(int)(part * 100)}%";
            _state[i] = _player.Knows(tech) ? ("Pronta", Good, 0) : _player.Research == tech ? ("Estudando  " + percent, Gold, part)
                : _player.Plan.IndexOf(tech) is >= 0 and var place ? ($"Na fila  {place + 1}", Gold, part)
                : _problem[i] is null ? (part > 0 ? "Parada em " + percent : "Disponível", Bright, part) : (part > 0 ? "Parada em " + percent : "", Dim, part);
            hash.Add(_state[i].State); hash.Add(_problem[i]);
        }
        ShowIfChanged(hash.ToHashCode());
    }

    private static readonly Color Good = Color.FromArgb(140, 214, 120);

    private Rectangle BoxOf(int index)
    {
        int foot = S(44), gapX = S(34), gapY = S(8), side = S(12);
        int width = (Width - 2 * side - gapX * (Columns - 1)) / Columns, height = (Height - 2 * side - foot - gapY * (Rows - 1)) / Rows;
        int row = 0, count = 0;
        for (var i = 0; i < Techs.Count; i++) if (Column[i] == Column[index]) { if (i < index) row++; count++; }
        var top = side + (Rows - count) * (height + gapY) / 2;
        return new Rectangle(side + Column[index] * (width + gapX), top + row * (height + gapY), width, height);
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        if (_player is null) return;
        for (var i = 0; i < Techs.Count; i++)
            foreach (var need in Techs.Of((Tech)i).Needs)
            {
                Rectangle from = BoxOf((int)need), to = BoxOf(i);
                using var pen = new Pen(_player.Knows(need) ? Good : Line, S(2));
                int y1 = from.Top + from.Height / 2, y2 = to.Top + to.Height / 2, middle = (from.Right + to.Left) / 2;
                g.DrawLines(pen, [new Point(from.Right, y1), new Point(middle, y1), new Point(middle, y2), new Point(to.Left, y2)]);
            }
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        for (var i = 0; i < Techs.Count; i++)
        {
            var (state, color, part) = _state[i];
            var r = BoxOf(i);
            Theme.Fill(g, r, S(6), i == _over ? Line : Raised);
            if (part > 0) Theme.Fill(g, new Rectangle(r.X + S(4), r.Bottom - S(6), Math.Max(S(4), (int)((r.Width - S(8)) * part)), S(3)), S(1), Gold);
            var icon = _icons[(int)IconFor((Tech)i)];
            var size = GameIcons.Fit(icon, S(40));
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(icon, new Rectangle(r.X + S(8), r.Y + (r.Height - size) / 2, size, size));
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Default;
            var text = Rectangle.FromLTRB(r.X + S(54), r.Y + S(4), r.Right - S(6), r.Bottom - S(6));
            Theme.Write(g, Techs.Of((Tech)i).Name, Theme.Font(S(14), true), text with { Height = text.Height / 2 }, color == Dim ? Dim : Bright);
            Theme.Write(g, state, Theme.Font(S(12)), text with { Y = text.Y + text.Height / 2, Height = text.Height / 2 }, color);
        }
        var foot = Rectangle.FromLTRB(S(14), Height - S(46), Width - S(14), Height - S(6));
        if (_over < 0) return;
        var cost = Techs.Of((Tech)_over).Cost;
        var price = cost.Sum() == 0 || _player.Progress[_over] > 0 ? "" : "  Custa " + string.Join(", ", cost.Select((n, i) => (n, i)).Where(c => c.n > 0).Select(c => $"{c.n} de {Rules.ResourceNames[c.i].ToLowerInvariant()}")) + ".";
        Theme.Write(g, Techs.Of((Tech)_over).Help + price, Theme.Font(S(14)), foot with { Height = foot.Height / 2 }, Bright);
        if (!_player.Knows((Tech)_over) && _problem[_over] is { } why) Theme.Write(g, why, Theme.Font(S(14)), foot with { Y = foot.Y + foot.Height / 2, Height = foot.Height / 2 }, Bad);
    }

    private int Find(Point p) { for (var i = 0; i < Techs.Count; i++) if (BoxOf(i).Contains(p)) return i; return -1; }

    private void Hover(int index)
    {
        if (index == _over) return;
        _over = index;
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(Find(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(-1); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Find(e.Location) is >= 0 and var index) Chosen?.Invoke((Tech)index);
    }
}
