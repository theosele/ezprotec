using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>Cores e base das barras do jogo, que só se redesenham quando o conteúdo muda.</summary>
internal abstract class VillageControl : Control
{
    protected static readonly Color Back = Color.FromArgb(38, 30, 42), Raised = Color.FromArgb(62, 50, 64), Line = Color.FromArgb(94, 76, 88),
        Bright = Color.FromArgb(250, 240, 222), Dim = Color.FromArgb(186, 170, 164), Gold = Color.FromArgb(242, 179, 61), Bad = Color.FromArgb(255, 138, 120);

    private int _shown;

    protected VillageControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    /// <param name="content">Resumo do que aparece; igual ao anterior, não há o que redesenhar.</param>
    protected void ShowIfChanged(int content)
    {
        if (content == _shown) return;
        _shown = content;
        Invalidate();
    }

    /// <summary>O mapa embaixo da barra, de onde vem a transparência.</summary>
    public MapView? Under;

    protected abstract void Draw(Graphics g);

    protected sealed override void OnPaint(PaintEventArgs e)
    {
        var state = e.Graphics.Save();
        Draw(e.Graphics);
        e.Graphics.Restore(state);
        Under?.FadePanel(e.Graphics, Bounds);
    }

    protected int S(int value) => LogicalToDeviceUnits(value);
}

/// <summary>Barra de cima: recursos, moradia, era, o último aviso e o botão de fechar.</summary>
internal sealed class ResourceBar : VillageControl
{
    private readonly Bitmap[] _icons = [Icon("food"), Icon("wood"), Icon("stone"), Icon("metal"), Icon("people")];
    private readonly int[] _values = new int[4];
    private (int Units, int Room, int Era, int Idle, string Note, bool Paused) _state;

    public event Action? CloseRequested;

    private Rectangle CloseArea => new(Width - Height, 0, Height, Height);

    /// <summary>Transparência escolhida na barra ou por Ctrl + roda do mouse.</summary>
    public event Action<int>? FadeChosen;

    private bool _sliding;
    private Rectangle Track => new(Width - Height - S(108), 0, S(96), Height);

    private void Slide(int x) => FadeChosen?.Invoke(Math.Clamp((x - Track.X) * MapView.MaxFade / Track.Width, 0, MapView.MaxFade));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Rectangle.Inflate(Track, S(8), 0).Contains(e.Location)) return;
        _sliding = true;
        Slide(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _sliding = false; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_sliding) Slide(e.X);
        Cursor = CloseArea.Contains(e.Location) || Track.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
    }

    private int DrawTrack(Graphics g)
    {
        var r = Track;
        int thick = S(4), knob = S(12), x = r.X + r.Width * (Under?.Fade ?? 0) / MapView.MaxFade;
        Theme.Fill(g, new Rectangle(r.X, (Height - thick) / 2, r.Width, thick), thick / 2f, Line);
        Theme.Fill(g, new Rectangle(r.X, (Height - thick) / 2, Math.Max(1, x - r.X), thick), thick / 2f, Gold);
        Theme.Fill(g, new Rectangle(x - knob / 2, (Height - knob) / 2, knob, knob), knob / 2f, Bright);
        const string label = "Transparência";
        var font = Theme.Font(S(13));
        var width = Theme.Width(g, label, font) + S(4);
        Theme.Write(g, label, font, new Rectangle(r.X - S(12) - width, 0, width, Height), Dim);
        return r.X - S(12) - width;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && CloseArea.Contains(e.Location)) CloseRequested?.Invoke();
    }

    public void Show(Player p, int idle, string note, bool paused)
    {
        p.Stock.CopyTo(_values, 0);
        _state = (p.Units, p.Room, p.Era, idle, note, paused);
        ShowIfChanged(HashCode.Combine(_values[0], _values[1], _values[2], _values[3], _state));
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        var font = Theme.Font(S(15), true);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        int x = S(12), icon = S(20);
        for (var i = 0; i < 5; i++)
        {
            g.DrawImage(_icons[i], new Rectangle(x, (Height - icon) / 2, icon, icon));
            x += icon + S(6);
            var text = i < 4 ? _values[i].ToString() : $"{_state.Units}/{_state.Room}";
            Theme.Write(g, text, font, new Rectangle(x, 0, S(64), Height), i == 4 && _state.Units >= _state.Room ? Bad : Bright);
            x += S(i == 4 ? 60 : 52);
        }
        var right = $"{Rules.Eras[_state.Era]}{(_state.Idle > 0 ? $"  ·  {_state.Idle} à toa" : "")}{(_state.Paused ? "  ·  PAUSADO" : "")}";
        Theme.Glyph(g, Theme.Icons.Close, CloseArea, S(14), Bright);
        var width = Theme.Width(g, right, font) + S(20) + Width - DrawTrack(g);
        Theme.Write(g, right, font, new Rectangle(Width - width, 0, width, Height), Gold);
        if (Width - width - x > S(80)) Theme.Write(g, _state.Note, Theme.Font(S(14)), new Rectangle(x, 0, Width - width - x - S(12), Height), Dim);
    }

    private static Bitmap Icon(string name)
    {
        var c = new PixelCanvas(12, 12);
        switch (name)
        {
            case "food": c.Ball(6, 7, 4, 4, 0xFF8FA6, 0xE8436A, 0xB4244E); c.Box(6, 1, 1, 3, 0x643C28); c.Box(7, 1, 3, 2, 0x63B03E); break;
            case "wood": c.Box(1, 5, 9, 5, 0x8E5A36); c.Box(1, 5, 9, 1, 0xB98050); c.Ball(9, 7.5, 2, 2.6, 0xF0D2A4, 0xD9A94C); break;
            case "stone": c.Ball(6, 6.5, 4.8, 4, 0xD9DCE0, 0xA9AFB8, 0x7B828F, 0x565C6B); break;
            case "metal": c.Taper(6, 3, 7, 2.5, 5, (x, j) => j == 0 ? 0xFFF0B0u : x < 5 ? 0xF2C86Bu : 0xC08428u); break;
            default: c.Ball(6, 3.5, 2.4, 2.5, 0xF2C49B, 0xC98F6B); c.Ball(6, 9.5, 4, 3.4, 0x7FB8FF, 0x3B7DE0, 0x24509E); break;
        }
        return c.Outline().Done().ToBitmap();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var icon in _icons) icon.Dispose();
        base.Dispose(disposing);
    }
}

/// <param name="Problem">Por que não dá agora; null se dá.</param>
internal sealed record PanelAction(string Name, string Detail, string Help, string? Problem, Action Run);

/// <summary>Barra de baixo: o que está selecionado e os botões do que dá para fazer, com as teclas 1 a 6.</summary>
internal sealed class VillagePanel : VillageControl
{
    private string _title = "", _text = "";
    private PanelAction[] _actions = [];
    private int _over = -1;

    public void Show(string title, string text, PanelAction[] actions)
    {
        (_title, _text, _actions) = (title, text, actions);
        var hash = new HashCode();
        hash.Add(title); hash.Add(text);
        foreach (var a in actions) { hash.Add(a.Name); hash.Add(a.Detail); hash.Add(a.Problem); }
        ShowIfChanged(hash.ToHashCode());
    }

    public void Press(int index) { if (index < _actions.Length) _actions[index].Run(); }

    private int TextWidth => Math.Min(S(300), Width * 2 / 5);

    private Rectangle ButtonAt(int index)
    {
        int left = TextWidth + S(12), gap = S(6), width = (Width - left - S(10) - gap * 2) / 3, height = (Height - S(20) - gap) / 2;
        return new Rectangle(left + index % 3 * (width + gap), S(10) + index / 3 * (height + gap), width, height);
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        var over = _over < _actions.Length && _over >= 0 ? _actions[_over] : null;
        var area = new Rectangle(S(12), S(10), TextWidth - S(16), Height - S(20));
        Theme.Write(g, over?.Name ?? _title, Theme.Font(S(16), true), area with { Height = S(24) }, Bright);
        TextRenderer.DrawText(g, over is null ? _text : over.Help + (over.Problem is null ? "" : "\n" + over.Problem), Theme.Font(S(13)),
            Rectangle.FromLTRB(area.Left, area.Top + S(26), area.Right, area.Bottom), over?.Problem is null ? Dim : Bad,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        for (var i = 0; i < _actions.Length; i++)
        {
            var a = _actions[i];
            var r = ButtonAt(i);
            Theme.Fill(g, r, S(6), i == _over ? Line : Raised);
            var usable = a.Problem is null;
            var text = Rectangle.FromLTRB(r.Left + S(10), r.Top, r.Right - S(8), r.Bottom);
            var half = r.Height / 2;
            Theme.Write(g, $"{i + 1}  {a.Name}", Theme.Font(S(14), true), text with { Y = r.Top + S(3), Height = half }, usable ? Bright : Dim);
            Theme.Write(g, a.Detail, Theme.Font(S(12)), text with { Y = r.Top + half - S(2), Height = half }, usable ? Gold : Dim);
        }
    }

    private void Hover(int index)
    {
        if (index == _over) return;
        _over = index;
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    private int Find(Point p)
    {
        for (var i = 0; i < _actions.Length; i++) if (ButtonAt(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(Find(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(-1); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Find(e.Location) is >= 0 and var index) Press(index);
    }
}

/// <summary>Mapa inteiro em miniatura; clicar leva a câmera.</summary>
internal sealed class Minimap : VillageControl
{
    private readonly Bitmap _land = new(World.Size, World.Size);
    private World? _world;
    private int _version = -1;
    private RectangleF _view;

    /// <summary>Casa do mapa escolhida.</summary>
    public event Action<float, float>? Chosen;

    public void Show(World world, RectangleF view)
    {
        if (world != _world || _version != world.MapVersion)
        {
            (_world, _version) = (world, world.MapVersion);
            DrawLand(world);
        }
        _view = view;
        ShowIfChanged(HashCode.Combine(_version, (int)(view.X * 256), (int)(view.Y * 256), view.Width, world.Time / 10));
    }

    private unsafe void DrawLand(World world)
    {
        var data = _land.LockBits(new Rectangle(0, 0, World.Size, World.Size), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        for (var y = 0; y < World.Size; y++)
        {
            var row = new Span<uint>((byte*)data.Scan0 + y * data.Stride, World.Size);
            for (var x = 0; x < World.Size; x++)
                row[x] = PixelCanvas.Soften(0xFF000000 | (world.BuildingAt(x, y) is { } b ? SpriteSet.Teams[b.Owner][1] : world.NodeAt(x, y) switch
                {
                    NodeKind.Tree => 0x2F6B3Au, NodeKind.Berry => 0xE8436Au, NodeKind.Stone => 0xC4C9D0u, NodeKind.Metal => 0xF2B33Du, _ => 0x7C9A5Eu,
                }));
        }
        _land.UnlockBits(data);
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        if (_world is null) return;
        var r = new Rectangle(S(8), S(8), Width - S(16), Height - S(16));
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; // o mapa tem mais casas que pontos aqui
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.DrawImage(_land, r);
        var dot = S(2);
        foreach (var team in _world.Units.GroupBy(u => u.Owner))
        {
            using var brush = new SolidBrush(Color.FromArgb(unchecked((int)(0xFF000000 | SpriteSet.Teams[team.Key][0]))));
            foreach (var u in team) g.FillRectangle(brush, r.X + u.X * r.Width / World.Size, r.Y + u.Y * r.Height / World.Size, dot, dot);
        }
        g.SetClip(r);
        using var pen = new Pen(Color.White, S(1));
        g.DrawRectangle(pen, r.X + _view.X * r.Width, r.Y + _view.Y * r.Height, _view.Width * r.Width, _view.Height * r.Height);
    }

    private void Go(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Chosen?.Invoke((float)(e.X - S(8)) / (Width - S(16)) * World.Size, (float)(e.Y - S(8)) / (Height - S(16)) * World.Size);
    }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Go(e); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Go(e); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _land.Dispose();
        base.Dispose(disposing);
    }
}
