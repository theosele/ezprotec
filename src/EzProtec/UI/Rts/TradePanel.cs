using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>Popup de troca com outra vila: monta uma proposta ou responde à que chegou.</summary>
internal sealed class TradePanel : VillageControl
{
    private enum Part { None, Close, Give, Want, Go, Refuse }

    private readonly int[] _give = new int[Offer.Goods], _want = new int[Offer.Goods];
    private int[] _mine = new int[Offer.Goods], _theirs = new int[Offer.Goods];
    private readonly Bitmap[] _icons;
    private World? _world;
    private int _me, _with, _offer; // a proposta que chegou, ou 0
    private bool _waiting; // a minha proposta espera resposta
    private string? _problem;
    private (Part Part, int Index) _over, _sliding;

    public event Action? Closed;
    /// <summary>Com quem e o que se dá e, depois, o que se pede.</summary>
    public event Action<int, int[]>? Proposed;
    /// <summary>A proposta e se foi aceita.</summary>
    public event Action<int, bool>? Answered;

    public TradePanel()
    {
        var sprites = new SpriteSet(1);
        _icons = [.. Enumerable.Range(0, 5).Select(i => GameIcons.Draw((GameIcon)i)), .. Enumerable.Range(0, AnimalSpec.Tame).Select(i => sprites.AnimalOf((AnimalKind)i, true, 0, false, false).ToBitmap())];
    }

    public void Open(World world, int me, int with)
    {
        (_world, _me, _with) = (world, me, with);
        Array.Clear(_give);
        Array.Clear(_want);
        Show(world);
        Visible = true;
    }

    /// <returns>Falso se não há mais com quem trocar.</returns>
    public bool Show(World world)
    {
        if (_world is null || world != _world && (world.RegionX, world.RegionY) != (_world.RegionX, _world.RegionY) || world.WhyNotTrade(_me, _with) is not null) return false;
        _world = world;
        (_mine, _theirs) = (world.GoodsOf(_me), world.GoodsOf(_with));
        var theirs = world.Offers.Find(o => o.From == _with && o.To == _me);
        var mine = world.Offers.Find(o => o.From == _me && o.To == _with);
        _waiting = theirs is null && mine is not null;
        _offer = (theirs ?? mine)?.Id ?? 0;
        if (theirs is not null) { theirs.Want.CopyTo(_give, 0); theirs.Give.CopyTo(_want, 0); }
        else if (mine is not null) { mine.Give.CopyTo(_give, 0); mine.Want.CopyTo(_want, 0); }
        else for (var i = 0; i < Offer.Goods; i++) (_give[i], _want[i]) = (Math.Min(_give[i], _mine[i]), Math.Min(_want[i], _theirs[i]));
        _problem = _waiting ? "Esperando resposta" : _give.Sum() + _want.Sum() == 0 ? "Escolha o que trocar" : _offer != 0 && Enumerable.Range(0, Offer.Goods).Any(i => _give[i] > _mine[i]) ? "Falta o que foi pedido" : null;
        var hash = new HashCode();
        foreach (var list in (int[][])[_mine, _theirs, _give, _want]) foreach (var n in list) hash.Add(n);
        hash.Add(_offer); hash.Add(_problem); hash.Add(_with); hash.Add(Size);
        ShowIfChanged(hash.ToHashCode());
        return true;
    }

    private bool Editing => _offer == 0;

    // ---------- Lugares ----------

    private int RowHeight => (Height - S(66) - S(50)) / Offer.Goods;
    private int Middle => Width / 2;
    private Rectangle CloseArea => new(Width - S(36), S(4), S(32), S(32));
    private Rectangle IconAt(int i) => new(Middle - S(14), S(66) + i * RowHeight, S(28), RowHeight);
    private Rectangle TrackAt(Part side, int i) => side == Part.Give ? new(S(100), S(66) + i * RowHeight, Middle - S(130), RowHeight) : new(Middle + S(30), S(66) + i * RowHeight, Middle - S(130), RowHeight);
    private Rectangle GoArea => new(Width - S(142), Height - S(44), S(130), S(34));
    private Rectangle RefuseArea => _offer != 0 ? GoArea with { X = GoArea.X - S(138) } : Rectangle.Empty;
    private int[] Most(Part side) => side == Part.Give ? _mine : _theirs;
    private int[] Load(Part side) => side == Part.Give ? _give : _want;

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        using (var pen = new Pen(Gold)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        if (_world is null) return;
        Theme.Write(g, "Troca com " + _world.Players[_with].Name, Theme.Font(S(17), true), new Rectangle(S(12), S(6), Width - S(60), S(30)), Gold);
        Theme.Glyph(g, Theme.Icons.Close, CloseArea, S(13), _over.Part == Part.Close ? Gold : Bright);
        Theme.Write(g, "Você dá", Theme.Font(S(13), true), new Rectangle(S(12), S(40), Middle - S(40), S(24)), Bright);
        Theme.Write(g, "Você recebe", Theme.Font(S(13), true), new Rectangle(Middle + S(30), S(40), Middle - S(42), S(24)), Bright, TextFormatFlags.Right);
        for (var i = 0; i < Offer.Goods; i++)
        {
            var at = IconAt(i);
            var size = GameIcons.Fit(_icons[i], Math.Min(S(26), at.Height));
            var wide = _icons[i].Width > _icons[i].Height ? size : size * _icons[i].Width / Math.Max(1, _icons[i].Width);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            var tall = wide * _icons[i].Height / Math.Max(1, _icons[i].Width);
            g.DrawImage(_icons[i], new Rectangle(at.X + (at.Width - wide) / 2, at.Y + (at.Height - tall) / 2, wide, tall));
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Default;
            Bar(Part.Give, i);
            Bar(Part.Want, i);
        }
        if (_problem is not null) Theme.Write(g, _problem, Theme.Font(S(13)), new Rectangle(S(12), GoArea.Y, Width / 2 - S(20), GoArea.Height), _waiting ? Dim : Bad);
        if (!_waiting) Button(GoArea, _offer == 0 ? "Propor" : "Aceitar", _problem is null, true, _over.Part == Part.Go);
        if (_offer != 0) Button(_waiting ? GoArea : RefuseArea, _waiting ? "Desistir" : "Recusar", true, false, _over.Part == Part.Refuse);

        void Bar(Part side, int i)
        {
            var track = TrackAt(side, i);
            int most = Math.Max(Most(side)[i], Load(side)[i]), load = Load(side)[i], thick = S(4), knob = S(12), middle = track.Y + track.Height / 2, x = track.X + (most == 0 ? 0 : (int)((long)track.Width * load / most));
            Theme.Fill(g, new Rectangle(track.X, middle - thick / 2, track.Width, thick), thick / 2f, Line);
            if (most > 0)
            {
                Theme.Fill(g, new Rectangle(track.X, middle - thick / 2, Math.Max(1, x - track.X), thick), thick / 2f, Gold);
                if (Editing) Theme.Fill(g, new Rectangle(x - knob / 2, middle - knob / 2, knob, knob), knob / 2f, _over == (side, i) ? Gold : Bright);
            }
            var text = side == Part.Give ? new Rectangle(S(8), track.Y, S(80), track.Height) : new Rectangle(Width - S(88), track.Y, S(80), track.Height);
            Theme.Write(g, $"{load}/{Most(side)[i]}", Theme.Font(S(13)), text, load > Most(side)[i] ? Bad : load > 0 ? Bright : Dim, TextFormatFlags.Right);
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
        if (GoArea.Contains(p)) return (_waiting ? Part.Refuse : Part.Go, 0);
        if (RefuseArea.Contains(p)) return (Part.Refuse, 0);
        if (Editing)
            foreach (var side in (Part[])[Part.Give, Part.Want])
                for (var i = 0; i < Offer.Goods; i++) if (Most(side)[i] > 0 && Rectangle.Inflate(TrackAt(side, i), S(8), 0).Contains(p)) return (side, i);
        return (Part.None, 0);
    }

    private void Take((Part Side, int Index) at, int amount)
    {
        Load(at.Side)[at.Index] = Math.Clamp(amount, 0, Most(at.Side)[at.Index]);
        if (_world is not null) Show(_world);
    }

    private void Slide(int x)
    {
        var track = TrackAt(_sliding.Part, _sliding.Index);
        Take(_sliding, (int)Math.Round((x - track.X) * (double)Most(_sliding.Part)[_sliding.Index] / Math.Max(1, track.Width)));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var (part, index) = Find(e.Location);
        switch (part)
        {
            case Part.Close: Closed?.Invoke(); break;
            case Part.Go when _problem is null: if (_offer == 0) Proposed?.Invoke(_with, [.. _give, .. _want]); else Answered?.Invoke(_offer, true); break;
            case Part.Refuse: Answered?.Invoke(_offer, false); break;
            case Part.Give or Part.Want: _sliding = (part, index); Slide(e.X); break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_sliding.Part != Part.None) { if (Editing) Slide(e.X); return; }
        var over = Find(e.Location);
        if (over == _over) return;
        _over = over;
        Cursor = over.Item1 == Part.None ? Cursors.Default : Cursors.Hand;
        Redraw();
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _sliding = default; }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = default; Redraw(); }

    /// <summary>A roda acerta de um em um a barra sob o mouse; com Shift, de dez em dez.</summary>
    public void Scroll(int steps) { if (_over.Part is Part.Give or Part.Want && Editing) Take(_over, Load(_over.Part)[_over.Index] + steps); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var icon in _icons) icon.Dispose();
        base.Dispose(disposing);
    }
}
