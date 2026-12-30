using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <param name="Where">Região e casa para onde olhar; null se não há lugar.</param>
internal sealed record Warning(AlertLevel Level, string Text, World? Where, int Tile);

/// <summary>Avisos na borda esquerda, os mais graves em cima, sobre um fundo bem transparente. O texto comprido quebra a linha; clicar leva ao lugar.</summary>
internal sealed class AlertList : VillageControl
{
    public const int Most = 6;
    private List<Warning> _rows = [];
    private readonly List<Rectangle> _places = [];
    private int _over = -1;

    public event Action<Warning>? Chosen;

    protected override bool Glass => true;

    public void Show(List<Warning> rows)
    {
        _rows = rows.Count > Most ? rows.GetRange(0, Most) : rows;
        _places.Clear();
        var hash = new HashCode();
        var y = 0;
        using var g = CreateGraphics();
        foreach (var row in _rows)
        {
            var height = GlassSize(g, row.Text, FontOf(row), Width - S(24)).Height + S(10);
            _places.Add(new Rectangle(0, y, Width, height));
            y += height + S(3);
            hash.Add(row.Level);
            hash.Add(row.Text);
        }
        if (Height != y) Height = y;
        if (Visible != _rows.Count > 0) Visible = _rows.Count > 0;
        ShowIfChanged(hash.ToHashCode());
    }

    public Rectangle RowOf(Warning row) => _rows.IndexOf(row) is >= 0 and var i ? _places[i] : Rectangle.Empty;

    private Font FontOf(Warning row) => Theme.Font(S(14), row.Level != AlertLevel.Notice);

    protected override void Draw(Graphics g)
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var (row, r) = (_rows[i], _places[i]);
            var danger = row.Level == AlertLevel.Danger;
            using (var brush = new SolidBrush(Color.FromArgb((_over == i && row.Where is not null ? 80 : 0) + (danger ? 105 : 75), danger ? Color.FromArgb(120, 24, 24) : Color.FromArgb(22, 16, 26)))) g.FillRectangle(brush, r);
            using (var brush = new SolidBrush(danger ? Bad : row.Level == AlertLevel.Warning ? Gold : Line)) g.FillRectangle(brush, r.X, r.Y, S(4), r.Height);
            GlassText(g, row.Text, FontOf(row), RectangleF.FromLTRB(S(14), r.Y + S(5), r.Right - S(8), r.Bottom + S(4)));
        }
    }

    private int RowAt(int y) => _places.FindIndex(r => y >= r.Top && y < r.Bottom);

    private void Hover(int over)
    {
        if (over == _over) return;
        _over = over;
        Cursor = over >= 0 && _rows[over].Where is not null ? Cursors.Hand : Cursors.Default;
        Redraw();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(RowAt(e.Y)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(-1); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && RowAt(e.Y) is >= 0 and var i && _rows[i].Where is not null) Chosen?.Invoke(_rows[i]);
    }
}

/// <summary>Setinha que recolhe e mostra a barra de baixo.</summary>
internal sealed class PanelArrow : VillageControl
{
    private bool _over;
    /// <summary>Com a barra recolhida, aponta para cima.</summary>
    public bool Folded;

    protected override void Draw(Graphics g)
    {
        g.Clear(_over ? Raised : Back);
        // Desenhada à mão: a mesma forma, de cabeça para baixo.
        int w = S(6), h = S(4), x = Width / 2, y = Height / 2, d = Folded ? -h / 2 : h / 2;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(Bright, S(2));
        g.DrawLines(pen, [new Point(x - w, y - d), new Point(x, y + d), new Point(x + w, y - d)]);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _over = true; Cursor = Cursors.Hand; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = false; Invalidate(); }
}
