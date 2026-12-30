using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>Todos os colonos, uma linha cada, aberta sobre o mapa com a aba Colonos. Em cima, os filtros por profissão; clicar em alguém leva até ele.</summary>
internal sealed class ColonistList : VillageControl
{
    private const int All = -2, Jobless = -1, Columns = 3;

    private readonly record struct Row(int Id, uint Face, bool Child, string Name, string Job, string Gift, string State, bool Bad);
    private readonly record struct Chip(int Filter, string Text);

    private readonly Dictionary<(uint, bool), Bitmap> _faces = [];
    private readonly SpriteSet _sprites = new(1);
    private List<Row> _rows = [];
    private List<Chip> _chips = [];
    private HashSet<int> _selected = [];
    private int _filter = All, _top, _over = -1;

    public event Action<int>? Chosen;

    public void Show(World world, int me, HashSet<int> selected)
    {
        var mine = world.Units.FindAll(u => u.Owner == me);
        _chips = [new(All, $"Todos {mine.Count}")];
        for (var d = 0; d < Rules.DutyCount; d++) if (mine.Count(u => u.Job == (Duty)d) is > 0 and var n) _chips.Add(new(d, $"{Rules.Trades[d].Plural} {n}"));
        if (mine.Count(u => u.Job is null) is > 0 and var rest && _chips.Count > 1) _chips.Add(new(Jobless, $"Sem profissão {rest}"));
        if (!_chips.Exists(c => c.Filter == _filter)) _filter = All;
        _rows = [.. mine.Where(u => _filter == All || (u.Job is { } job ? (int)job : Jobless) == _filter)
            .OrderBy(u => u.Job is { } job ? (int)job : u.Child ? 99 : 98).ThenByDescending(u => u.Job is { } job ? u.SkillIn(job) : 0).ThenBy(u => u.Id)
            .Select(u =>
            {
                var who = world.PersonOf(u);
                foreach (var key in _faces.ContainsKey((u.Face, u.Child)) ? [] : ((uint, bool)[])[(u.Face, u.Child)]) _faces[key] = _sprites.Villager(me, who, SpriteSet.Pose.Stand, false, u.Child).ToBitmap();
                var (state, bad) = u.Health < Unit.MaxHealth ? (who.Woman ? "ferida" : "ferido", true) : u.Hungry ? ("com fome", true) : u.Loafing && !world.Resting(me) ? ("à toa", false) : ("", false);
                return new Row(u.Id, u.Face, u.Child, who.Name, u.Child ? "Criança" : JobOf(u, who.Woman), u.Ruler ? who.Woman ? "Rainha" : "Rei" : u.Prophet ? who.Woman ? "Profetisa" : "Profeta" : GiftOf(u.BlessLeft > 0 ? u.Blessing : u.Gift, who.Woman), state, bad);
            })];
        _selected = [.. selected];
        _top = Math.Clamp(_top, 0, MaxTop);
        var hash = new HashCode();
        foreach (var chip in _chips) hash.Add(chip);
        foreach (var row in _rows) { hash.Add(row); hash.Add(_selected.Contains(row.Id)); }
        hash.Add(_filter); hash.Add(_top); hash.Add(Size);
        ShowIfChanged(hash.ToHashCode());
    }

    public static string Stars(int skill) => new('★', Rules.Stars(skill));

    /// <summary>A profissão com as estrelas; sem uma, o que a pessoa faz melhor aparece entre parênteses.</summary>
    public static string JobOf(Unit u, bool woman)
    {
        string Name(Duty d) => woman ? Rules.Trades[(int)d].Woman : Rules.Trades[(int)d].Man;
        if (u.Job is { } job) return $"{Name(job)} {Stars(u.SkillIn(job))}".TrimEnd();
        var best = (Duty)Enumerable.Range(0, Rules.DutyCount).MaxBy(d => u.SkillIn((Duty)d));
        return u.SkillIn(best) > 0 ? $"({Name(best)} {Stars(u.SkillIn(best))})" : "Sem profissão";
    }

    public static string GiftOf(Gift gift, bool woman) => gift switch { Gift.Strong => "Forte", Gift.Swift => "Veloz", Gift.Brave => woman ? "Corajosa" : "Corajoso", Gift.Genius => "Gênio", _ => "" };

    private int RowHeight => S(30);
    private int Head => S(44);
    private int Lines => Math.Max(1, (Height - Head - S(10)) / RowHeight);
    private int MaxTop => Math.Max(0, (_rows.Count + Columns - 1) / Columns - Lines);

    private Rectangle RowAt(int index)
    {
        var width = (Width - S(24)) / Columns;
        return new Rectangle(S(12) + index % Columns * width, Head + (index / Columns - _top) * RowHeight, width - S(6), RowHeight - S(3));
    }

    private Rectangle ChipAt(int index)
    {
        using var g = CreateGraphics();
        var x = S(12);
        for (var i = 0; ; i++)
        {
            var width = Theme.Width(g, _chips[i].Text, Theme.Font(S(13), true)) + S(16);
            if (i == index) return new Rectangle(x, S(9), width, S(26));
            x += width + S(5);
        }
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        for (var i = 0; i < _chips.Count; i++)
        {
            var r = ChipAt(i);
            Theme.Fill(g, r, S(6), _chips[i].Filter == _filter ? Gold : _over == ~i ? Line : Raised);
            Theme.Write(g, _chips[i].Text, Theme.Font(S(13), true), r, _chips[i].Filter == _filter ? Back : Bright, TextFormatFlags.HorizontalCenter);
        }
        for (var i = _top * Columns; i < Math.Min(_rows.Count, (_top + Lines) * Columns); i++)
        {
            var (row, r) = (_rows[i], RowAt(i));
            Theme.Fill(g, r, S(5), _selected.Contains(row.Id) || _over == i ? Line : Raised);
            // Só a cabeça: a parte de cima do desenho.
            var face = _faces[(row.Face, row.Child)];
            int part = Math.Min(face.Height, row.Child ? face.Height : face.Height * 3 / 5), scale = Math.Max(1, r.Height / part), w = face.Width * scale, h = part * scale;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(face, new Rectangle(r.X + S(4) + (S(26) - w) / 2, r.Bottom - h, w, h), new Rectangle(0, 0, face.Width, part), GraphicsUnit.Pixel);
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Default;
            int x = r.X + S(36), name = S(88), job = S(128), end = r.Right - S(6);
            Theme.Write(g, row.Name, Theme.Font(S(14), true), new Rectangle(x, r.Y, name, r.Height), Bright);
            Theme.Write(g, row.Job, Theme.Font(S(13)), new Rectangle(x + name, r.Y, job, r.Height), row.Child || row.Job[0] is '(' or 'S' ? Dim : Gold);
            Theme.Write(g, row.State == "" ? row.Gift : row.State, Theme.Font(S(13)), Rectangle.FromLTRB(x + name + job, r.Y, end, r.Bottom), row.Bad ? Bad : row.State == "" ? Bright : Dim, TextFormatFlags.Right);
        }
        if (MaxTop == 0) return;
        int track = Height - Head - S(10), knob = Math.Max(S(20), track * Lines / (Lines + MaxTop));
        Theme.Fill(g, new Rectangle(Width - S(9), Head + (track - knob) * _top / MaxTop, S(4), knob), S(2), Line);
    }

    public void Scroll(int lines)
    {
        var top = Math.Clamp(_top + lines, 0, MaxTop);
        if (top == _top) return;
        _top = top;
        Invalidate();
    }

    /// <returns>A linha, ou ~i para o filtro i, ou <see cref="int.MinValue"/> fora de tudo.</returns>
    private int Find(Point p)
    {
        if (p.Y < Head) { for (var i = 0; i < _chips.Count; i++) if (ChipAt(i).Contains(p)) return ~i; }
        else for (var i = _top * Columns; i < Math.Min(_rows.Count, (_top + Lines) * Columns); i++) if (RowAt(i).Contains(p)) return i;
        return int.MinValue;
    }

    private void Hover(int over)
    {
        if (over == _over) return;
        _over = over;
        Cursor = over == int.MinValue ? Cursors.Default : Cursors.Hand;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(Find(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(int.MinValue); }

    public event Action? FilterChanged;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || Find(e.Location) is var at && at == int.MinValue) return;
        if (at >= 0) { Chosen?.Invoke(_rows[at].Id); return; }
        (_filter, _top) = (_chips[~at].Filter, 0);
        FilterChanged?.Invoke();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var face in _faces.Values) face.Dispose();
        base.Dispose(disposing);
    }
}
