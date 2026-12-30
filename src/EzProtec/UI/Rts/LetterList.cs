using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <param name="Region">Onde aconteceu; null se não há lugar.</param>
internal sealed record Letter(NewsKind Kind, string Text, (int X, int Y)? Region, int Tile, double Until);

/// <summary>
/// Notícias sem pressa, na borda direita, como cartas: ficam até serem vistas. Clicar abre, e o botão direito dispensa.
/// Embaixo delas, o que está sendo pesquisado.
/// </summary>
internal sealed class LetterList : VillageControl
{
    public const int Most = 7;
    private List<Letter> _letters = [];
    private readonly List<Rectangle> _places = [];
    private string _research = "";
    private int _part, _over = -1;

    public event Action<Letter>? Opened;
    public event Action<Letter>? Dismissed;
    public event Action? ResearchRequested;

    protected override bool Glass => true;
    private int RowHeight => S(34);
    private int ResearchHeight => _research == "" ? 0 : S(34);

    /// <param name="part">Quanto falta da pesquisa, de 0 a 100; sem pesquisa, o texto vem vazio.</param>
    public void Show(IEnumerable<Letter> letters, string research, int part)
    {
        (_letters, _research, _part) = ([.. letters], research, part);
        var height = _letters.Count * RowHeight + ResearchHeight;
        if (Height != height) Height = height;
        if (Visible != height > 0) Visible = height > 0;
        _places.Clear();
        if (height == 0) return;
        using (var g = CreateGraphics())
        {
            for (var i = 0; i < _letters.Count; i++) _places.Add(Row(g, _letters[i].Text, i * RowHeight, S(44)));
            if (_research != "") _places.Add(Row(g, _research, _letters.Count * RowHeight, S(16)));
        }
        var hash = new HashCode();
        foreach (var letter in _letters) hash.Add(letter);
        hash.Add(_research);
        hash.Add(_part);
        ShowIfChanged(hash.ToHashCode());

        Rectangle Row(Graphics g, string text, int y, int extra)
        {
            var width = Math.Min(Width, GlassSize(g, text, Theme.Font(S(13), true), 4000).Width + S(14) + extra);
            return new(Width - width, y + S(2), width, RowHeight - S(4));
        }
    }

    protected override void Draw(Graphics g)
    {
        for (var i = 0; i < _places.Count; i++)
        {
            var r = _places[i];
            using (var brush = new SolidBrush(Color.FromArgb(_over == i ? 170 : 105, 22, 16, 26))) g.FillRectangle(brush, r);
            var letter = i < _letters.Count ? _letters[i] : null;
            var font = Theme.Font(S(13), true);
            GlassText(g, letter?.Text ?? _research, font, RectangleF.FromLTRB(r.X + S(10), r.Y + (r.Height - font.Height) / 2f, r.Right - S(letter is null ? 4 : 38), r.Y + (r.Height + font.Height) / 2f + S(2)));
            if (letter is null)
            {
                using var back = new SolidBrush(Color.FromArgb(140, Line));
                using var done = new SolidBrush(Gold);
                g.FillRectangle(back, r.X, r.Bottom - S(3), r.Width, S(3));
                g.FillRectangle(done, r.X, r.Bottom - S(3), r.Width * _part / 100, S(3));
                continue;
            }
            var (light, dark) = letter.Kind switch
            {
                NewsKind.Bad => (Color.FromArgb(226, 118, 102), Color.FromArgb(150, 58, 52)),
                NewsKind.Research => (Color.FromArgb(236, 200, 120), Color.FromArgb(166, 122, 52)),
                NewsKind.Faith => (Color.FromArgb(226, 214, 184), Color.FromArgb(142, 124, 92)),
                _ => (Color.FromArgb(120, 176, 226), Color.FromArgb(52, 98, 150)),
            };
            var paper = new Rectangle(r.Right - S(34), r.Y + S(5), S(28), r.Height - S(10));
            using (var brush = new SolidBrush(dark)) g.FillRectangle(brush, paper);
            using var pen = new Pen(light, Math.Max(1, S(2)));
            g.DrawRectangle(pen, paper);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawLines(pen, [new Point(paper.X, paper.Y), new Point(paper.X + paper.Width / 2, paper.Y + paper.Height * 3 / 5), new Point(paper.Right, paper.Y)]);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }
    }

    private int RowAt(Point p) => _places.FindIndex(r => r.Contains(p));

    private void Hover(int over)
    {
        if (over == _over) return;
        _over = over;
        Cursor = over >= 0 ? Cursors.Hand : Cursors.Default;
        Redraw();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(RowAt(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(-1); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var i = RowAt(e.Location);
        if (i < 0) return;
        if (i >= _letters.Count) { if (e.Button == MouseButtons.Left) ResearchRequested?.Invoke(); }
        else if (e.Button == MouseButtons.Left) Opened?.Invoke(_letters[i]);
        else if (e.Button == MouseButtons.Right) Dismissed?.Invoke(_letters[i]);
    }

    /// <summary>Fora das linhas, o mouse é do mapa.</summary>
    protected override void WndProc(ref Message m)
    {
        const int hitTest = 0x84, transparent = -1;
        if (m.Msg == hitTest && RowAt(PointToClient(new Point((short)(m.LParam & 0xFFFF), (short)(m.LParam >> 16 & 0xFFFF)))) < 0) m.Result = transparent;
        else base.WndProc(ref m);
    }
}
