using System.Globalization;

namespace EzProtec.UI;

/// <summary>A tabela de emojis: busca, categorias e os usados por último.</summary>
internal sealed class EmojiPicker : Control, IThemed
{
    private readonly Shelf _shelf;
    private readonly SearchBox _search = new("Pesquisar emoji");
    private readonly EmojiGrid _grid = new() { AccessibleName = "Tabela de emojis" };
    private int _over = -1;

    public event Action<string>? Chosen;
    public event Action? Closed;

    public EmojiPicker(Shelf shelf)
    {
        _shelf = shelf;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = "Emojis";
        _search.Box.TextChanged += (_, _) => Fill();
        _search.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (_grid.First is { } first) Choose(first); }
            else if (e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; _grid.Focus(); }
            else if (e.KeyCode == Keys.Escape && _search.Box.TextLength == 0) Closed?.Invoke(); // com texto, a caixa só limpa
        };
        _grid.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Closed?.Invoke(); } };
        _grid.Chosen += Choose;
        _grid.SectionChanged += () => Invalidate();
        Controls.AddRange([_search, _grid]);
        ApplyTheme();
    }

    public void ApplyTheme() => BackColor = _grid.BackColor = Theme.Composer;

    /// <summary>Volta ao começo, com os usados por último já atualizados.</summary>
    public void Open()
    {
        _search.Box.Clear();
        Fill();
        _search.Box.Focus();
    }

    private void Choose(string emoji)
    {
        _shelf.UsedEmoji(emoji); // a lista só muda na próxima vez, para nada sair de baixo do mouse
        Chosen?.Invoke(emoji);
    }

    private void Fill()
    {
        var text = _search.Box.Text.Trim();
        if (text != "") { _grid.Show([("Resultados", Find(text))]); return; }
        _grid.Show([("Recentes", _shelf.RecentEmojis()), .. EmojiList.All.Select(c => (c.Name, c.Items.Select(i => i.Text).ToArray()))]);
    }

    /// <summary>Todas as palavras digitadas precisam estar no começo de alguma palavra do emoji; acentos não importam.</summary>
    internal static string[] Find(string text)
    {
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        var wanted = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. EmojiList.All.SelectMany(c => c.Items).Where(i => i.Text == text || wanted.All(w => i.Words.Split(' ')
            .Any(word => compare.IsPrefix(word, w, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)))).Select(i => i.Text)];
    }

    private int S(int value) => LogicalToDeviceUnits(value);
    private bool Searching => _search.Box.TextLength > 0;

    private Rectangle Tab(int index)
    {
        var width = Width / (EmojiList.All.Length + 1);
        return new Rectangle(index * width, 0, width, S(38));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_grid is null || Width < 60 || Height < S(120)) return;
        _search.SetBounds(S(4), S(44), Width - S(8), S(36));
        _grid.SetBounds(0, S(86), Width, Height - S(86));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        for (var i = 0; i <= EmojiList.All.Length; i++)
        {
            var r = Tab(i);
            var current = !Searching && i == _grid.Section;
            if (i == _over) Theme.Fill(g, Rectangle.Inflate(r, -S(2), -S(2)), S(8), Theme.Mix(BackColor, Theme.Text, 0.07));
            if (i == 0) Theme.Glyph(g, Theme.Icons.Clock, r, S(18), current ? Theme.Accent : Theme.Muted);
            else EmojiText.DrawEmoji(g, EmojiList.All[i - 1].Icon, new Rectangle(r.X + (r.Width - S(21)) / 2, r.Y + (r.Height - S(21)) / 2, S(21), S(21)), Font, Theme.Text);
            if (current) Theme.Fill(g, new Rectangle(r.X + S(8), r.Bottom - S(3), r.Width - S(16), S(3)), S(2), Theme.Accent);
        }
    }

    private int HitTest(Point p)
    {
        for (var i = 0; i <= EmojiList.All.Length; i++) if (Tab(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var over = HitTest(e.Location);
        Cursor = over >= 0 ? Cursors.Hand : Cursors.Default;
        if (over != _over) { _over = over; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = -1; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (HitTest(e.Location) is not (>= 0 and var hit)) return;
        if (Searching) _search.Box.Clear();
        _grid.GoTo(hit);
    }
}

/// <summary>A grade, com um título para cada categoria. Só desenha o que está à vista.</summary>
internal sealed class EmojiGrid : ScrollView
{
    private (string Name, string[] Items)[] _sections = [];
    private string? _over, _cursor;
    private int _overSection = -1, _cursorSection = -1;

    public event Action<string>? Chosen;
    public event Action? SectionChanged;

    /// <summary>A categoria no alto da grade.</summary>
    public int Section { get; private set; }
    public string? First => _sections.SelectMany(s => s.Items).FirstOrDefault();

    public void Show((string, string[])[] sections)
    {
        _sections = sections;
        _over = _cursor = null;
        ScrollTo(0);
        Arrange();
        UpdateSection();
    }

    public void GoTo(int section)
    {
        if (section >= _sections.Length) return;
        ScrollTo(Top(section));
        // Perto do fim não dá para rolar até o título: marca a escolhida assim mesmo.
        Section = section;
        SectionChanged?.Invoke();
    }

    private int Columns => Math.Max(4, (Width - S(10)) / S(42));
    private int Cell => Math.Max(1, (Width - S(10)) / Columns);
    private int Title => S(32);

    private int HeightOf(int section) => _sections[section].Items.Length is 0 and var none && section == 0 && _sections.Length > 1 ? none
        : Title + Math.Max(1, (_sections[section].Items.Length + Columns - 1) / Columns) * Cell;

    private new int Top(int section)
    {
        var y = 0;
        for (var i = 0; i < section; i++) y += HeightOf(i);
        return y;
    }

    private Rectangle Place(int section, int index) =>
        new(index % Columns * Cell, Top(section) + Title + index / Columns * Cell - Offset, Cell, Cell);

    private void Arrange()
    {
        if (Width >= 50) SetContentHeight(Top(_sections.Length) + S(6));
    }

    private void UpdateSection()
    {
        var now = 0;
        for (var i = 0; i < _sections.Length; i++) if (HeightOf(i) > 0 && Top(i) <= Offset + S(8)) now = i;
        if (now == Section) return;
        Section = now;
        SectionChanged?.Invoke();
    }

    protected override void OnScrolled() => UpdateSection();
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Arrange(); }

    protected override void PaintContent(Graphics g)
    {
        g.Clear(BackColor);
        var size = S(27);
        for (var s = 0; s < _sections.Length; s++)
        {
            var height = HeightOf(s);
            var y = Top(s) - Offset;
            if (height == 0 || y + height < 0) continue;
            if (y > Height) break;
            var (name, items) = _sections[s];
            Theme.Write(g, name, Theme.Font(S(13), true), new Rectangle(S(6), y, Width - S(12), Title), Theme.Muted);
            if (items.Length == 0) Theme.Write(g, "Nenhum emoji encontrado.", Theme.Font(S(14)), new Rectangle(S(6), y + Title, Width - S(12), Cell), Theme.Muted);
            for (var i = 0; i < items.Length; i++)
            {
                var r = Place(s, i);
                if (r.Bottom < 0) continue;
                if (r.Y > Height) break;
                if (s == _overSection && items[i] == _over || Focused && s == _cursorSection && items[i] == _cursor)
                    Theme.Fill(g, Rectangle.Inflate(r, -1, -1), S(8), Theme.Mix(BackColor, Theme.Text, 0.1));
                EmojiText.DrawEmoji(g, items[i], new Rectangle(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size), Theme.Font(S(18)), Theme.Text);
            }
        }
    }

    private (int Section, int Index)? HitTest(Point p)
    {
        for (var s = 0; s < _sections.Length; s++)
            for (var i = 0; i < _sections[s].Items.Length; i++)
                if (Place(s, i).Contains(p)) return (s, i);
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Dragging) return;
        var hit = HitTest(e.Location);
        var (section, over) = hit is { } h ? (h.Section, _sections[h.Section].Items[h.Index]) : (-1, null);
        Cursor = over is null ? Cursors.Default : Cursors.Hand;
        if ((section, over) == (_overSection, _over)) return;
        (_overSection, _over) = (section, over);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { (_overSection, _over) = (-1, null); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (ScrollMouseDown(e) || e.Button != MouseButtons.Left || HitTest(e.Location) is not { } hit) return;
        Chosen?.Invoke(_sections[hit.Section].Items[hit.Index]);
    }

    protected override bool IsInputKey(Keys key) => key is Keys.Left or Keys.Right || base.IsInputKey(key);

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (_cursor is null) MoveTo(Array.FindIndex(_sections, s => s.Items.Length > 0), 0);
    }

    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    private void MoveTo(int section, int index)
    {
        if (section < 0) return;
        (_cursorSection, _cursor) = (section, _sections[section].Items[index]);
        Reveal(Place(section, index).Y + Offset - (index < Columns ? Title : 0), Cell + (index < Columns ? Title : 0));
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = e.KeyCode switch { Keys.Left => -1, Keys.Right => 1, Keys.Up => -Columns, Keys.Down => Columns, _ => 0 };
        if (step != 0 && _cursor is not null)
        {
            e.Handled = true;
            var (section, index) = (_cursorSection, Array.IndexOf(_sections[_cursorSection].Items, _cursor) + step);
            if (index < 0)
            {
                do section--; while (section >= 0 && _sections[section].Items.Length == 0);
                if (section >= 0) MoveTo(section, _sections[section].Items.Length - 1);
            }
            else if (index < _sections[section].Items.Length) MoveTo(section, index);
            else if (section + 1 < _sections.Length) MoveTo(section + 1, 0);
            else MoveTo(section, _sections[section].Items.Length - 1);
        }
        else if (e.KeyCode == Keys.Enter && _cursor is not null) { e.Handled = true; Chosen?.Invoke(_cursor); }
        base.OnKeyDown(e);
    }
}
