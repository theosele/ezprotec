using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>Popup de expedição, aberto ao clicar em uma região do mapa-múndi: quem vai, o que leva e quanto demora.</summary>
internal sealed class TripPanel : VillageControl
{
    private const int Herd = 5; // a linha dos animais, depois dos cinco recursos
    private readonly record struct Row(int Id, string Name, string Job, string Problem);
    private enum Part { None, Close, Person, All, Slide, Amount, Errand, Go, View }

    private readonly HashSet<int> _going = [];
    private readonly int[] _load = new int[6], _most = new int[6];
    private readonly Bitmap[] _icons = [.. Enumerable.Range(0, 5).Select(i => GameIcons.Draw((GameIcon)i)), GameIcons.Draw(GameIcon.Cow)];
    private List<Row> _rows = [];
    private World? _world;
    private Planet? _planet;
    private int _me, _top, _room, _ticks;
    private (int X, int Y) _to;
    private Errand _errand;
    private bool _homeward, _ruined; // indo para a vila; há ruínas lá
    private bool _packed, _viewable; // a carga já foi mexida; há gente lá
    private string? _problem;
    private (Part Part, int Index) _over;
    private int _sliding = -1, _typing = -1; // a barra arrastada; a caixa em que se escreve
    private bool _fresh; // o próximo número troca o que está na caixa

    public event Action? Closed, Viewed;
    /// <summary>Quem vai, a carga de cada recurso, quantos animais e o objetivo.</summary>
    public event Action<int[], int[], int, Errand>? Started;

    public void Open(World world, int me, (int X, int Y) to, IEnumerable<int> chosen)
    {
        (_world, _me, _to, _top, _packed) = (world, me, to, 0, false);
        _typing = -1;
        _going.Clear();
        foreach (var id in chosen) _going.Add(id);
        Array.Clear(_load);
        _chosen = null;
        Visible = true;
    }

    public void Show(Planet planet, bool viewable)
    {
        if (_world is null) return;
        (_planet, _viewable) = (planet, viewable);
        _homeward = planet.HomeOf(_world.Players[_me].Key) == _to;
        _ruined = planet.InfoOf(_to.X, _to.Y).Ruins > 0;
        _errand = _homeward ? Errand.Free : _chosen ?? (_ruined ? Errand.Ruins : Errand.Wood);
        var mine = _world.Units.FindAll(u => u.Owner == _me);
        _rows = [.. mine.OrderBy(u => u.Child).ThenBy(u => u.Job is { } job ? (int)job : 98).ThenBy(u => u.Id).Select(u => new Row(u.Id, _world.PersonOf(u).Name,
            u.Child ? "Criança" : ColonistList.JobOf(u, _world.PersonOf(u).Woman), u.Boat != 0 ? "de barco" : u.Order == Order.Leave ? "de saída" : ""))];
        _going.RemoveWhere(id => !_rows.Exists(r => r.Id == id && r.Problem == ""));
        var going = mine.FindAll(u => _going.Contains(u.Id));
        _room = World.CargoRoom(going);
        _ticks = Planet.TravelTicks(Planet.Distance(_world.RegionX, _world.RegionY, _to.X, _to.Y), going.Count > 0 && going.TrueForAll(u => u.Mounted), false);
        for (var i = 0; i < 5; i++) _most[i] = Math.Min(_world.Players[_me].Stock[i], _room);
        _most[Herd] = Math.Min(_world.HerdToTake(_me), going.Count * Rules.HerdPerTraveler);
        // Até alguém mexer na carga, sugere a comida do caminho.
        if (!_packed) _load[0] = going.Count * (((_homeward ? 1 : 2) * _ticks + (_homeward ? 0 : 900)) / Rules.MealEvery(_world.Level) + 2);
        for (var i = 0; i < 6; i++) _load[i] = Math.Min(_load[i], _most[i]);
        _problem = going.Count == 0 ? "Ninguém escolhido" : Load > _room ? "Carga demais" : null;
        _top = Math.Clamp(_top, 0, Math.Max(0, _rows.Count - Lines));
        var hash = new HashCode();
        foreach (var row in _rows) { hash.Add(row); hash.Add(_going.Contains(row.Id)); }
        foreach (var n in _load) hash.Add(n);
        foreach (var n in _most) hash.Add(n);
        hash.Add(_to); hash.Add(_errand); hash.Add(_top); hash.Add(_ticks); hash.Add(_problem); hash.Add(viewable); hash.Add(_typing); hash.Add(_fresh); hash.Add(Size);
        ShowIfChanged(hash.ToHashCode());
    }

    private Errand? _chosen;
    private bool Offers(int errand) => errand != (int)Errand.Ruins || _ruined;
    private int Load => _load.Take(5).Sum();

    // ---------- Lugares ----------

    private int Side => Width * 9 / 20;
    private int RowHeight => S(25);
    private int ListTop => S(72);
    private int Lines => Math.Max(1, (Height - ListTop - S(10)) / RowHeight);
    private Rectangle CloseArea => new(Width - S(36), S(4), S(32), S(32));
    private Rectangle AllArea => new(S(12), S(44), Side - S(24), S(25));
    private Rectangle RowAt(int index) => new(S(12), ListTop + (index - _top) * RowHeight, Side - S(24), RowHeight - S(2));
    private Rectangle LineAt(int index) => new(Side + S(8), S(44) + index * S(31), Width - Side - S(20), S(29));
    private Rectangle TrackAt(int index) { var r = LineAt(index); return Rectangle.FromLTRB(r.X + S(34), r.Y, r.Right - S(112), r.Bottom); }
    private Rectangle AmountAt(int index) { var t = TrackAt(index); return new(t.Right + S(12), t.Y + S(2), S(50), t.Height - S(4)); }
    private Rectangle ErrandAt(int index) { var r = LineAt(7); var w = r.Width / World.ErrandNames.Length; return new(r.X + index * w, r.Y + S(1), w - S(4), S(26)); }
    private Rectangle GoArea => new(Width - S(12) - S(120), Height - S(44), S(120), S(34));
    private Rectangle ViewArea => _viewable ? new(GoArea.X - S(128), GoArea.Y, S(120), S(34)) : Rectangle.Empty;

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        using (var pen = new Pen(Gold)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        if (_world is null || _planet is null) return;
        Theme.Write(g, _planet.InfoOf(_to.X, _to.Y).Name, Theme.Font(S(17), true), new Rectangle(S(12), S(6), Width - S(60), S(30)), Gold);
        Theme.Glyph(g, Theme.Icons.Close, CloseArea, S(13), _over.Part == Part.Close ? Gold : Bright);

        var free = _rows.Count(r => r.Problem == "");
        Check(AllArea, "Todos", $"{_going.Count}/{_rows.Count}", free > 0 && _going.Count == free, free > 0, _over.Part == Part.All);
        for (var i = _top; i < Math.Min(_rows.Count, _top + Lines); i++)
            Check(RowAt(i), _rows[i].Name, _rows[i].Problem == "" ? _rows[i].Job : _rows[i].Problem, _going.Contains(_rows[i].Id), _rows[i].Problem == "", _over == (Part.Person, i));

        for (var i = 0; i < 6; i++)
        {
            var (r, track) = (LineAt(i), TrackAt(i));
            var size = GameIcons.Fit(_icons[i], S(24));
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(_icons[i], new Rectangle(r.X + (S(26) - size) / 2, r.Y + (r.Height - size) / 2, size, size));
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Default;
            int thick = S(4), knob = S(12), middle = r.Y + r.Height / 2, x = track.X + (_most[i] == 0 ? 0 : track.Width * _load[i] / _most[i]);
            Theme.Fill(g, new Rectangle(track.X, middle - thick / 2, track.Width, thick), thick / 2f, Line);
            if (_most[i] > 0)
            {
                Theme.Fill(g, new Rectangle(track.X, middle - thick / 2, Math.Max(1, x - track.X), thick), thick / 2f, Gold);
                Theme.Fill(g, new Rectangle(x - knob / 2, middle - knob / 2, knob, knob), knob / 2f, Bright);
            }
            var (box, color) = (AmountAt(i), _most[i] > 0 ? Bright : Dim);
            if (_typing == i) Theme.Fill(g, Rectangle.Inflate(box, S(1), S(1)), S(5), Gold);
            Theme.Fill(g, box, S(4), _typing == i ? Back : _over == (Part.Amount, i) ? Line : Raised);
            Theme.Write(g, $"{_load[i]}", Theme.Font(S(13)), Rectangle.Inflate(box, -S(6), 0), _typing == i && _fresh ? Gold : color, TextFormatFlags.Right);
            Theme.Write(g, $"/{(i == Herd ? _most[i] : _world.Players[_me].Stock[i])}", Theme.Font(S(13)), Rectangle.FromLTRB(box.Right + S(2), r.Y, r.Right, r.Bottom), Dim, TextFormatFlags.Right);
        }

        var line = LineAt(6);
        Theme.Write(g, $"Carga {Load}/{_room}", Theme.Font(S(14), true), line, Load > _room ? Bad : Bright);
        Theme.Write(g, VillageForm.Lasting(_ticks), Theme.Font(S(14), true), line, Bright, TextFormatFlags.Right);
        for (var i = 0; i < World.ErrandNames.Length && !_homeward; i++) Chip(ErrandAt(i), World.ErrandNames[i], Offers(i), _errand == (Errand)i, _over == (Part.Errand, i));
        Button(GoArea, "Partir", _problem is null, true, _over.Part == Part.Go);
        if (_viewable) Button(ViewArea, "Ver região", true, false, _over.Part == Part.View);

        void Check(Rectangle r, string name, string detail, bool on, bool usable, bool over)
        {
            Theme.Fill(g, r, S(5), over && usable ? Line : Raised);
            var box = new Rectangle(r.X + S(6), r.Y + (r.Height - S(13)) / 2, S(13), S(13));
            Theme.Fill(g, box, S(3), on ? Gold : Back);
            var text = Rectangle.FromLTRB(box.Right + S(8), r.Y, r.Right - S(6), r.Bottom);
            Theme.Write(g, name, Theme.Font(S(13), true), text, usable ? Bright : Dim);
            Theme.Write(g, detail, Theme.Font(S(12)), text with { X = text.X + S(88), Width = text.Width - S(88) }, Dim, TextFormatFlags.Right);
        }

        void Chip(Rectangle r, string text, bool usable, bool on, bool over)
        {
            Theme.Fill(g, r, S(5), on ? Gold : over && usable ? Line : Raised);
            Theme.Write(g, text, Theme.Font(S(12), on), r, on ? Back : usable ? Bright : Dim, TextFormatFlags.HorizontalCenter);
        }

        void Button(Rectangle r, string text, bool usable, bool main, bool over)
        {
            Theme.Fill(g, r, S(6), !usable ? Raised : main ? Gold : over ? Line : Raised);
            Theme.Write(g, text, Theme.Font(S(14), true), r, !usable ? Dim : main ? Back : Bright, TextFormatFlags.HorizontalCenter);
        }
    }

    // ---------- Mouse ----------

    private (Part, int) Find(Point p)
    {
        if (CloseArea.Contains(p)) return (Part.Close, 0);
        if (AllArea.Contains(p)) return (Part.All, 0);
        for (var i = 0; i < World.ErrandNames.Length && !_homeward; i++) if (ErrandAt(i).Contains(p)) return (Part.Errand, i);
        if (GoArea.Contains(p)) return (Part.Go, 0);
        if (ViewArea.Contains(p)) return (Part.View, 0);
        for (var i = _top; i < Math.Min(_rows.Count, _top + Lines); i++) if (RowAt(i).Contains(p)) return (Part.Person, i);
        for (var i = 0; i < 6; i++) if (_most[i] > 0 && AmountAt(i).Contains(p)) return (Part.Amount, i);
        for (var i = 0; i < 6; i++) if (_most[i] > 0 && Rectangle.Inflate(TrackAt(i), S(8), 0).Contains(p)) return (Part.Slide, i);
        return (Part.None, 0);
    }

    private void Slide(int x)
    {
        var track = TrackAt(_sliding);
        Take(_sliding, (int)Math.Round((x - track.X) * (double)_most[_sliding] / track.Width));
    }

    private void Take(int index, int amount)
    {
        _packed = true;
        // O último pedaço da carga: o que os outros recursos deixaram livre.
        var limit = index == Herd ? _most[Herd] : Math.Min(_most[index], Math.Max(0, _room - Load + _load[index]));
        _load[index] = Math.Clamp(amount, 0, limit);
        Reload();
    }

    /// <returns>Se a tecla era para a caixa de quantidade, e não um atalho do jogo.</returns>
    public bool Type(Keys key)
    {
        if (_typing < 0 || (key & Keys.Modifiers & ~Keys.Shift) != 0) return false;
        var code = key & Keys.KeyCode;
        if (code is >= Keys.F1 and <= Keys.F24) return false;
        var digit = code is >= Keys.D0 and <= Keys.D9 ? code - Keys.D0 : code is >= Keys.NumPad0 and <= Keys.NumPad9 ? code - Keys.NumPad0 : -1;
        var index = _typing;
        if (digit >= 0)
        {
            var amount = _fresh ? digit : _load[index] * 10 + digit;
            _fresh = false;
            Take(index, amount);
        }
        else if (code is Keys.Back or Keys.Delete)
        {
            var amount = _fresh || code == Keys.Delete ? 0 : _load[index] / 10;
            _fresh = false;
            Take(index, amount);
        }
        else if (code is Keys.Up or Keys.Down) { _fresh = false; Take(index, _load[index] + (code == Keys.Up ? 1 : -1)); }
        else if (code == Keys.Tab)
        {
            var step = (key & Keys.Shift) != 0 ? 5 : 1;
            do _typing = (_typing + step) % 6; while (_most[_typing] == 0 && _typing != index);
            _fresh = true;
            Reload();
        }
        else if (code is Keys.Enter or Keys.Escape) { _typing = -1; Reload(); }
        return true;
    }

    private void Reload() { if (_planet is not null) Show(_planet, _viewable); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var (part, index) = Find(e.Location);
        (_typing, _fresh) = (part == Part.Amount ? index : -1, true);
        switch (part)
        {
            case Part.Close: Closed?.Invoke(); return;
            case Part.View: Viewed?.Invoke(); return;
            case Part.Go: if (_problem is null) Started?.Invoke([.. _going], _load[..5], _load[Herd], _errand); return;
            case Part.Errand: if (Offers(index)) _chosen = (Errand)index; break;
            case Part.Slide: _sliding = index; Slide(e.X); return;
            case Part.Person when _rows[index].Problem == "": if (!_going.Add(_rows[index].Id)) _going.Remove(_rows[index].Id); break;
            case Part.All:
                var free = _rows.FindAll(r => r.Problem == "");
                if (_going.Count == free.Count) _going.Clear(); else foreach (var r in free) _going.Add(r.Id);
                break;
        }
        Reload();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_sliding >= 0) { Slide(e.X); return; }
        var over = Find(e.Location);
        if (over == _over) return;
        _over = over;
        Cursor = over.Item1 == Part.None ? Cursors.Default : Cursors.Hand;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _sliding = -1; }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = default; Invalidate(); }

    public void Scroll(int lines) { _top += lines; Reload(); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var icon in _icons) icon.Dispose();
        base.Dispose(disposing);
    }
}
