using EzProtec.Core;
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
        Redraw();
    }

    /// <summary>O conteúdo mudou. Em um painel de vidro, <see cref="Control.Invalidate()"/> sozinho só troca o fundo.</summary>
    protected void Redraw()
    {
        _layer?.Dispose();
        _layer = null;
        Invalidate();
    }

    /// <summary>Painel de vidro: o texto já desenhado sobre transparente, para custar pouco a cada quadro do mapa.</summary>
    private Bitmap? _layer;

    /// <summary>O mapa embaixo da barra, de onde vem a transparência.</summary>
    public MapView? Under;

    /// <summary>O mapa aparece por trás; quem é assim se redesenha junto com ele.</summary>
    protected virtual bool Glass => false;

    protected abstract void Draw(Graphics g);

    private static readonly StringFormat Wrapping = new(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisWord };

    /// <summary>Texto legível sobre qualquer fundo, que quebra a linha quando não cabe.</summary>
    protected void GlassText(Graphics g, string text, Font font, RectangleF r)
    {
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using (var shade = new SolidBrush(Color.FromArgb(20, 14, 22))) g.DrawString(text, font, shade, r with { X = r.X + S(1), Y = r.Y + S(1) }, Wrapping);
        using var brush = new SolidBrush(Bright);
        g.DrawString(text, font, brush, r, Wrapping);
    }

    protected Size GlassSize(Graphics g, string text, Font font, int width)
    {
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        return Size.Ceiling(g.MeasureString(text, font, width, Wrapping));
    }

    protected override void Dispose(bool disposing) { if (disposing) _layer?.Dispose(); base.Dispose(disposing); }

    protected sealed override void OnPaint(PaintEventArgs e)
    {
        if (Glass)
        {
            if (_layer?.Size != Size)
            {
                _layer?.Dispose();
                _layer = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using var g = Graphics.FromImage(_layer);
                Draw(g);
            }
            Under?.ShowBehind(e.Graphics, Bounds);
            e.Graphics.DrawImageUnscaled(_layer, 0, 0);
            return;
        }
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
    private readonly Bitmap[] _icons = [.. Enumerable.Range(0, 6).Select(i => GameIcons.Draw((GameIcon)i)), GameIcons.Draw(GameIcon.Mood)];
    private readonly int[] _values = new int[5];
    private (int Units, int Room, int Era, int Idle, string Note, bool Paused, bool Starving, int Space, int Hour, int Day, int Mood) _state;

    public event Action? CloseRequested;

    // A janela comum já tem o botão de fechar; a transparência é só do Overlay.
    public GameView View;
    private bool Windowed => View == GameView.Window;
    private Rectangle CloseArea => Windowed ? Rectangle.Empty : new(Width - Height, 0, Height, Height);
    private Rectangle ModeArea => new(Width - Height * (Windowed ? 1 : 2), 0, Height, Height);

    /// <summary>Entrar ou sair da tela cheia.</summary>
    public event Action? ModeRequested;

    /// <summary>Transparência escolhida na barra ou por Ctrl + roda do mouse.</summary>
    public event Action<int>? FadeChosen;

    private bool _sliding;
    private Rectangle Track => View != GameView.Overlay ? Rectangle.Empty : new(ModeArea.X - S(108), 0, S(96), Height);

    private void Slide(int x) => FadeChosen?.Invoke(Math.Clamp((x - Track.X) * MapView.MaxFade / Track.Width, 0, MapView.MaxFade));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (View != GameView.Overlay || e.Button != MouseButtons.Left || !Rectangle.Inflate(Track, S(8), 0).Contains(e.Location)) return;
        _sliding = true;
        Slide(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _sliding = false; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_sliding) Slide(e.X);
        Hover(e.X >= S(6) && (e.X - S(6)) / Step is < 5 and var i ? i : _village && e.X >= MoodLeft && e.X < MoodLeft + Step ? MoodIndex : -1);
        Cursor = CloseArea.Contains(e.Location) || ModeArea.Contains(e.Location) || Track.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
    }

    /// <summary>Recurso sob o mouse e onde ele começa na barra; -1 se nenhum.</summary>
    public event Action<int, int>? ResourceHovered;
    private int _hovered = -1;
    private bool _village; // só a vila tem satisfação
    public const int MoodIndex = 6;

    private int MoodLeft => S(6) + 6 * Step + S(8);
    private int Step => GameIcons.Fit(_icons[0], S(24)) + S(6) + S(52);

    private void Hover(int resource)
    {
        if (resource == _hovered) return;
        _hovered = resource;
        ResourceHovered?.Invoke(resource, S(12) + Math.Max(0, resource) * Step - S(6));
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(-1); }

    private int DrawTrack(Graphics g)
    {
        if (View != GameView.Overlay) return ModeArea.X - S(4);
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
        if (e.Button != MouseButtons.Left) return;
        if (CloseArea.Contains(e.Location)) CloseRequested?.Invoke();
        else if (ModeArea.Contains(e.Location)) ModeRequested?.Invoke();
    }

    /// <summary>Sem lugar ao lado do minimapa: o relógio e quem está à toa ficam aqui.</summary>
    public bool Crowded;

    public void Show(Player p, int idle, string note, bool paused, World world)
    {
        for (var i = 0; i < _values.Length; i++) _values[i] = p.Stock[i];
        _village = world.CenterOf(world.Players.IndexOf(p)) is not null;
        _state = (p.Units, p.Room, p.Era, Crowded ? idle : 0, note, paused, p.Starving, p.Space, Crowded ? world.Hour / 60 * 60 : -1, world.Day, _village ? p.Mood : -1);
        ShowIfChanged(HashCode.Combine(_values[0], _values[1], _values[2], _values[3], _values[4], _state));
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        var font = Theme.Font(S(15), true);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        int x = S(12), icon = GameIcons.Fit(_icons[0], S(24));
        for (var i = 0; i < (_state.Mood < 0 ? 6 : 7); i++)
        {
            g.DrawImage(_icons[i], new Rectangle(x, (Height - icon) / 2, icon, icon));
            x += icon + S(6);
            var text = i < 5 ? _values[i].ToString() : i == MoodIndex ? $"{_state.Mood}%" : $"{_state.Units}/{_state.Room}";
            Theme.Write(g, text, font, new Rectangle(x, 0, S(64), Height), i == 5 && _state.Units >= _state.Room || i == 0 && _state.Starving || i == MoodIndex && _state.Mood < Moods.Low ? Bad : i < 5 && _values[i] >= _state.Space ? Gold : Bright);
            x += S(i == 5 ? 60 : 52);
        }
        var right = $"{Rules.Eras[_state.Era]}{(_state.Idle > 0 ? $"  ·  {_state.Idle} à toa" : "")}{(_state.Paused ? "  ·  PAUSADO" : "")}";
        if (!Windowed) Theme.Glyph(g, Theme.Icons.Close, CloseArea, S(14), Bright);
        Theme.Glyph(g, Windowed ? Theme.Icons.FullScreen : Theme.Icons.Window, ModeArea, S(14), Bright);
        if (_state.Hour >= 0) right = $"Dia {_state.Day}  ·  {right}";
        var width = Theme.Width(g, right, font) + S(20) + Width - DrawTrack(g);
        Theme.Write(g, right, font, new Rectangle(Width - width, 0, width, Height), Gold);
        if (_state.Hour >= 0) { width += S(32); SkyPanel.Dial(g, new Rectangle(Width - width, (Height - S(24)) / 2, S(24), S(24)), _state.Hour); }
        if (Width - width - x > S(80)) Theme.Write(g, _state.Note, Theme.Font(S(14)), new Rectangle(x, 0, Width - width - x - S(12), Height), Dim);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var icon in _icons) icon.Dispose();
        base.Dispose(disposing);
    }
}

/// <param name="Problem">Por que não dá agora; null se dá.</param>
/// <param name="Less">Botão direito ou Shift + número: o contrário da ação, se houver.</param>
internal sealed record PanelAction(string Name, string Detail, string Help, string? Problem, Action Run, Action? Less = null, Image? Icon = null);

/// <summary>
/// Barra de baixo: à esquerda o que está selecionado; à direita as abas, sempre visíveis, e os botões da aba aberta (teclas 1 a 9).
/// </summary>
internal sealed class VillagePanel : VillageControl
{
    private readonly record struct Spot(int Kind, int Index); // 0 nada, 1 aba, 2 botão, 3 voltar, 4 título

    private string _title = "", _text = "", _inside = "";
    private string[] _tabs = [];
    private int _tab;
    private PanelAction[] _actions = [];
    private Spot _over;

    public event Action<int>? TabChosen;
    public event Action? BackChosen;
    /// <summary>Clique no nome de alguém, para trocá-lo. Só com <see cref="Renames"/>.</summary>
    public event Action? TitleChosen;
    public bool Renames;
    private Rectangle TitleArea => new(S(12), S(10), TextWidth - S(16), S(24));

    /// <param name="tab">Aba aberta, ou -1 se os botões são da construção selecionada.</param>
    /// <param name="inside">Nome do grupo aberto dentro da aba, ou vazio.</param>
    public void Show(string title, string text, string[] tabs, int tab, string inside, PanelAction[] actions)
    {
        (_title, _text, _tabs, _tab, _inside, _actions) = (title, text, tabs, tab, inside, actions);
        var hash = new HashCode();
        hash.Add(title); hash.Add(text); hash.Add(tab); hash.Add(inside);
        foreach (var a in actions) { hash.Add(a.Name); hash.Add(a.Detail); hash.Add(a.Problem); }
        ShowIfChanged(hash.ToHashCode());
    }

    public void Press(int index, bool less)
    {
        if (index >= _actions.Length) return;
        Pressed = ButtonAt(index);
        if (!less) _actions[index].Run();
        else _actions[index].Less?.Invoke();
    }

    /// <summary>Botão apertado por último; é nele que os menus abrem.</summary>
    public Rectangle Pressed { get; private set; }

    private int TextWidth => Math.Min(S(290), Width * 2 / 5);
    private int Left0 => TextWidth + S(12);

    private int TabWidth => Math.Min(S(104), (Width - Left0 - S(110)) / Math.Max(1, _tabs.Length));
    private Rectangle TabAt(int index) => new(Left0 + index * TabWidth, S(8), TabWidth - S(4), S(28));
    private Rectangle BackArea => _inside == "" ? Rectangle.Empty : new(Left0 + _tabs.Length * TabWidth + S(2), S(8), Width - Left0 - _tabs.Length * TabWidth - S(8), S(28));

    private Rectangle ButtonAt(int index)
    {
        int columns = Math.Max(3, (_actions.Length + 1) / 2), gap = S(6), top = S(44);
        int width = (Width - Left0 - S(10) - gap * (columns - 1)) / columns, height = (Height - top - S(10) - gap) / 2;
        return new Rectangle(Left0 + index % columns * (width + gap), top + index / columns * (height + gap), width, height);
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        var over = _over.Kind == 2 && _over.Index < _actions.Length ? _actions[_over.Index] : null;
        var area = new Rectangle(S(12), S(10), TextWidth - S(16), Height - S(20));
        Theme.Write(g, over?.Name ?? _title, Theme.Font(S(16), true), area with { Height = S(24) }, over is null && _over.Kind == 4 ? Gold : Bright);
        TextRenderer.DrawText(g, over is null ? _text : (over.Help + (over.Problem is null ? "" : "\n" + over.Problem)).Trim(), Theme.Font(S(13)),
            Rectangle.FromLTRB(area.Left, area.Top + S(26), area.Right, area.Bottom), over?.Problem is null ? Dim : Bad,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

        for (var i = 0; i < _tabs.Length; i++)
        {
            var r = TabAt(i);
            Theme.Fill(g, r, S(6), i == _tab ? Gold : _over == new Spot(1, i) ? Line : Raised);
            Theme.Write(g, _tabs[i], Theme.Font(S(TabWidth < S(96) ? 12 : 14), true), r, i == _tab ? Back : Bright, TextFormatFlags.HorizontalCenter);
        }
        if (_inside != "")
        {
            var r = BackArea;
            if (_over.Kind == 3) Theme.Fill(g, r, S(6), Raised);
            Theme.Glyph(g, Theme.Icons.Back, new RectangleF(r.X, r.Y, r.Height, r.Height), S(13), Dim);
            Theme.Write(g, _inside, Theme.Font(S(14), true), Rectangle.FromLTRB(r.Left + r.Height, r.Top, r.Right, r.Bottom), Gold);
        }

        for (var i = 0; i < _actions.Length; i++)
        {
            var a = _actions[i];
            var r = ButtonAt(i);
            Theme.Fill(g, r, S(6), _over == new Spot(2, i) ? Line : Raised);
            var usable = a.Problem is null;
            var text = Rectangle.FromLTRB(r.Left + S(10), r.Top, r.Right - S(8), r.Bottom);
            if (a.Icon is { } icon)
            {
                // Só múltiplos inteiros, sem suavizar: cada pixel do desenho continua um quadrado.
                var box = new Rectangle(r.Left + S(4), r.Top, S(50), r.Height);
                int w = GameIcons.Fit(icon, S(40)), h = w * icon.Height / icon.Width;
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(icon, new Rectangle(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Default;
                text = Rectangle.FromLTRB(box.Right + S(6), r.Top, r.Right - S(6), r.Bottom);
            }
            var half = r.Height / 2;
            // Nome comprido diminui um pouco em vez de ser cortado.
            var label = $"{i + 1}  {a.Name}";
            Theme.Write(g, label, Theme.Font(S(Theme.Width(g, label, Theme.Font(S(14), true)) > text.Width - S(6) ? 12 : 14), true), text with { Y = r.Top + S(3), Height = half }, usable ? Bright : Dim);
            Theme.Write(g, a.Detail, Theme.Font(S(12)), text with { Y = r.Top + half - S(2), Height = half }, usable ? Gold : Dim);
        }
    }

    private void Hover(Spot spot)
    {
        if (spot == _over) return;
        _over = spot;
        Cursor = spot.Kind > 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    private Spot Find(Point p)
    {
        for (var i = 0; i < _tabs.Length; i++) if (TabAt(i).Contains(p)) return new Spot(1, i);
        if (BackArea.Contains(p)) return new Spot(3, 0);
        for (var i = 0; i < _actions.Length; i++) if (ButtonAt(i).Contains(p)) return new Spot(2, i);
        return Renames && TitleArea.Contains(p) ? new Spot(4, 0) : default;
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(Find(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(default); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var spot = Find(e.Location);
        if (spot.Kind == 2 && e.Button is (MouseButtons.Left or MouseButtons.Right)) Press(spot.Index, e.Button == MouseButtons.Right);
        else if (e.Button != MouseButtons.Left) return;
        else if (spot.Kind == 1) TabChosen?.Invoke(spot.Index);
        else if (spot.Kind == 3) BackChosen?.Invoke();
        else if (spot.Kind == 4) TitleChosen?.Invoke();
    }
}

/// <summary>Mapa inteiro em miniatura; clicar leva a câmera.</summary>
internal sealed class Minimap : VillageControl
{
    private readonly Bitmap _land = new(World.Size, World.Size);
    private World? _world;
    private int _version = -1;
    private Lens _lens;
    private RectangleF _view;

    /// <summary>Casa do mapa escolhida.</summary>
    public event Action<float, float>? Chosen;

    public void Show(World world, RectangleF view, Lens lens)
    {
        if (world != _world || _version != world.MapVersion || lens != _lens)
        {
            (_world, _version, _lens) = (world, world.MapVersion, lens);
            DrawLand(world);
        }
        _view = view;
        ShowIfChanged(HashCode.Combine(_version, lens, (int)(view.X * 256), (int)(view.Y * 256), view.Width, world.Time / 10));
    }

    private unsafe void DrawLand(World world)
    {
        var data = _land.LockBits(new Rectangle(0, 0, World.Size, World.Size), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        for (var y = 0; y < World.Size; y++)
        {
            var row = new Span<uint>((byte*)data.Scan0 + y * data.Stride, World.Size);
            for (var x = 0; x < World.Size; x++)
                row[x] = MapView.LensColor(world, _lens, x, y) is > 0 and var paint && world.BuildingAt(x, y) is null ? 0xFF000000 | paint : PixelCanvas.Soften(0xFF000000 | (world.BuildingAt(x, y) is { } b ? SpriteSet.Teams[b.Owner][1] : world.BridgeAt(x, y) == 2 ? 0xC79A6Bu : world.NodeAt(x, y) switch
                {
                    NodeKind.Tree => 0x2F6B3Au, NodeKind.Berry => 0xE8436Au, NodeKind.Stone => 0xC4C9D0u, NodeKind.Metal => 0xF2B33Du, NodeKind.Fruit => 0xF08A2Cu, NodeKind.Ruin => 0x9C8FA0u,
                    _ => world.GroundAt(x, y) switch
                    {
                        Ground.Fertile => 0x5F8F45u, Ground.Sand => 0xD8C486u, Ground.Rock => 0x8C8F98u, Ground.Ford => 0x9CC9D6u, Ground.Shallow => 0x4C98C4u, Ground.Deep => 0x2F6C9Fu, _ => 0x7C9A5Eu,
                    },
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
        foreach (var a in _world.Animals)
            // A onça só aparece aqui depois do aviso de que ronda alguém.
            if (a is { Fierce: true, Dead: false }) { if (a.Human || a.Prey != 0 && a.Warned) g.FillRectangle(Brushes.Red, r.X + a.X * r.Width / World.Size - dot / 2, r.Y + a.Y * r.Height / World.Size - dot / 2, 2 * dot, 2 * dot); }
            else if (!a.Dead) g.FillRectangle(a.Owner < 0 ? Brushes.White : Brushes.SandyBrown, r.X + a.X * r.Width / World.Size, r.Y + a.Y * r.Height / World.Size, dot, dot);
        g.SetClip(r);
        using var pen = new Pen(Color.White, S(1));
        g.DrawRectangle(pen, r.X + _view.X * r.Width, r.Y + _view.Y * r.Height, _view.Width * r.Width, _view.Height * r.Height);
        g.ResetClip();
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
