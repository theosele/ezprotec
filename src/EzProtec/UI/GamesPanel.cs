using System.Drawing.Drawing2D;
using EzProtec.Core;
using EzProtec.Core.Rts;
using EzProtec.UI.Rts;
using EzProtec.UI.Uno;

namespace EzProtec.UI;

/// <param name="Invited">Esta pessoa convidou e espera a resposta.</param>
/// <param name="Playing">Já há uma janela de partida com ela.</param>
internal sealed record Rival(string Id, string Name, string Record, bool Invited, bool Playing);

/// <summary>Um mundo do Conquistadores com amigos.</summary>
/// <param name="Invited">É um convite ainda sem resposta.</param>
/// <param name="Live">Alguém está jogando nele agora.</param>
internal sealed record Realm(string Id, string Who, string About, bool Invited, bool Live, bool Here);

/// <summary>Uma partida de UNO aberta.</summary>
internal sealed record Table(string Id, string Title, string Status, string? Button, bool Joined);

/// <summary>Aba de jogos: cada um com o botão de jogar, os colegas para convidar e as configurações que tiver.</summary>
internal sealed class GamesPanel : ScrollView
{
    private readonly record struct Spot(Rectangle Place, Action<int> Run, bool Slider = false);

    private readonly Avatars _avatars;
    private readonly IconButton _back = new(Theme.Icons.Back, "Voltar às conversas") { Under = () => Theme.Surface };
    private readonly List<Spot> _spots = []; // em coordenadas do conteúdo, sem a rolagem
    private Bitmap? _village;
    private List<Rival> _rivals = [];
    private List<Realm> _realms = [];
    private List<Table> _tables = [];
    private GameView _view;
    private bool _villageOpen, _sliding;
    private int _fade, _over = -1, _cursor = -1;

    public event Action? BackRequested, VillageRequested, FriendsRequested, UnoRequested;
    public event Action<string>? RealmRequested, RealmRefused, RealmDeleted;
    public event Action<GameView>? ViewChosen;
    public event Action<int>? FadeChosen;
    public event Action<string>? PongRequested, UnoEntered;
    public event Action<string, bool>? InviteAnswered;

    public GamesPanel(Avatars avatars)
    {
        _avatars = avatars;
        TabStop = true;
        AccessibleName = "Jogos";
        _back.Click += (_, _) => BackRequested?.Invoke();
        Controls.Add(_back);
    }

    public void Show(GameView view, int fade, bool villageOpen, List<Realm> realms, List<Table> tables, List<Rival> rivals)
    {
        (_view, _villageOpen, _realms, _tables, _rivals) = (view, villageOpen, realms, tables, rivals);
        if (!_sliding) _fade = fade;
        SetContentHeight(Compose(null));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        _back.SetBounds(S(14), S(12), S(40), S(40));
        SetContentHeight(Compose(null));
    }

    /// <summary>Percorre o conteúdo de cima a baixo, guardando onde se clica e, com <paramref name="g"/>, desenhando.</summary>
    /// <returns>A altura total.</returns>
    private int Compose(Graphics? g)
    {
        _spots.Clear();
        int left = S(20), width = Width - S(40), y = S(76);

        Header("Conquistadores", "1 a 6 jogadores · estratégia");
        Button(new Rectangle(left + width - S(96), y - S(58), S(96), S(36)), _villageOpen ? "Voltar" : "Jogar", true, () => VillageRequested?.Invoke());
        var third = (width - S(16)) / 3;
        foreach (var (at, name, view) in ((int, string, GameView)[])[(0, "Overlay", GameView.Overlay), (1, "Janela", GameView.Window), (2, "Tela cheia", GameView.Full)])
            Choice(new Rectangle(left + at * (third + S(8)), y, third, S(36)), name, _view == view, () => ViewChosen?.Invoke(view));
        y += S(44);
        if (_view == GameView.Overlay)
        {
            var label = S(130);
            var track = new Rectangle(left + label, y, width - label - S(50), S(32));
            _spots.Add(new Spot(track, x => ChooseFade((x - track.X) * MapView.MaxFade / Math.Max(1, track.Width)), true));
            if (g is not null)
            {
                var r = track with { Y = track.Y - Offset };
                int thick = S(4), knob = S(16), at = r.X + r.Width * _fade / MapView.MaxFade, middle = r.Y + r.Height / 2;
                Theme.Write(g, "Transparência", Theme.Font(S(14)), new Rectangle(left, r.Y, label, r.Height), Theme.Text);
                Theme.Fill(g, new Rectangle(r.X, middle - thick / 2, r.Width, thick), thick, Theme.Line);
                Theme.Fill(g, new Rectangle(r.X, middle - thick / 2, Math.Max(1, at - r.X), thick), thick, Theme.Accent);
                Theme.Fill(g, new Rectangle(at - knob / 2, middle - knob / 2, knob, knob), knob, Theme.Accent);
                Theme.Write(g, $"{_fade}%", Theme.Font(S(13)), new Rectangle(r.Right + S(12), r.Y, S(38), r.Height), Theme.Muted);
                Focus(g, Rectangle.Inflate(r, S(10), 0));
            }
            y += S(36);
        }
        y += S(8);
        foreach (var realm in _realms)
        {
            var id = realm.Id;
            Button(new Rectangle(left + width - S(104), y + S(8), S(104), S(36)), realm.Here ? "Voltar" : realm.Invited ? "Aceitar" : realm.Live ? "Entrar" : "Abrir", realm.Invited || realm.Live && !realm.Here, () => RealmRequested?.Invoke(id));
            if (realm.Invited) Button(new Rectangle(left + width - S(204), y + S(8), S(94), S(36)), "Recusar", false, () => RealmRefused?.Invoke(id));
            var removable = realm is { Invited: false, Live: false, Here: false };
            if (removable) Bin(new Rectangle(left + width - S(146), y + S(8), S(36), S(36)), () => RealmDeleted?.Invoke(id));
            if (g is not null)
            {
                var text = new Rectangle(left, y - Offset + S(6), width - (realm.Invited ? S(214) : removable ? S(156) : S(114)), S(21));
                Theme.Write(g, realm.Who, Theme.Font(S(15)), text, Theme.Text);
                Theme.Write(g, realm.About, Theme.Font(S(13)), text with { Y = text.Bottom, Height = S(19) }, realm.Invited || realm.Live ? Theme.Accent : Theme.Muted);
            }
            y += S(52);
        }
        Button(new Rectangle(left, y, width, S(36)), "Convidar amigos", false, () => FriendsRequested?.Invoke());
        y += S(36);
        Separate();

        Header("UNO", "2 a 10 jogadores · cartas");
        Button(new Rectangle(left + width - S(96), y - S(58), S(96), S(36)), "Jogar", true, () => UnoRequested?.Invoke());
        foreach (var table in _tables)
        {
            var id = table.Id;
            if (table.Button is { } label) Button(new Rectangle(left + width - S(104), y + S(8), S(104), S(36)), label, !table.Joined, () => UnoEntered?.Invoke(id));
            if (g is not null)
            {
                var text = new Rectangle(left, y - Offset + S(6), width - S(114), S(21));
                Theme.Write(g, table.Title, Theme.Font(S(15)), text, Theme.Text);
                Theme.Write(g, table.Status, Theme.Font(S(13)), text with { Y = text.Bottom, Height = S(19) }, table.Button is null ? Theme.Muted : Theme.Accent);
            }
            y += S(52);
        }
        Separate();

        Header("Pong", "2 jogadores · ganha quem fizer 7 pontos");
        if (_rivals.Count == 0) Line("Ninguém on-line agora. Quem abrir o EzProtec na mesma rede aparece aqui para você convidar.");
        foreach (var rival in _rivals)
        {
            var row = new Rectangle(left, y, width, S(56));
            var (id, name) = (rival.Id, rival.Name);
            var buttons = S(104);
            Button(new Rectangle(row.Right - S(104), y + S(10), S(104), S(36)), rival.Playing ? "Abrir" : rival.Invited ? "Aceitar" : "Convidar", rival.Invited,
                () => { if (rival is { Invited: true, Playing: false }) InviteAnswered?.Invoke(id, true); else PongRequested?.Invoke(id); });
            if (rival is { Invited: true, Playing: false })
            {
                Button(new Rectangle(row.Right - S(204), y + S(10), S(94), S(36)), "Recusar", false, () => InviteAnswered?.Invoke(id, false));
                buttons = S(204);
            }
            if (g is not null)
            {
                var top = y - Offset;
                _avatars.Draw(g, id, new Rectangle(left, top + S(9), S(38), S(38)));
                var text = new Rectangle(left + S(50), top + S(8), width - S(60) - buttons, S(21));
                Theme.Write(g, name, Theme.Font(S(15)), text, Theme.Text);
                Theme.Write(g, rival.Playing ? "Partida aberta" : rival.Invited ? "Convite" : rival.Record, Theme.Font(S(13)), text with { Y = text.Bottom, Height = S(19) }, rival.Invited ? Theme.Accent : Theme.Muted);
            }
            y += row.Height;
        }
        return y + S(20);

        void Separate()
        {
            y += S(14);
            if (g is not null) { using var line = new Pen(Theme.Line); g.DrawLine(line, left, y - Offset, left + width, y - Offset); }
            y += S(18);
        }

        void Header(string name, string about)
        {
            if (g is not null)
            {
                var icon = new Rectangle(left, y - Offset, S(52), S(52));
                Theme.Fill(g, icon, S(14), Theme.AccentSoft);
                if (name == "Conquistadores")
                {
                    _village ??= new SpriteSet(1).Building(0, BuildingKind.Center, 1).ToBitmap();
                    var state = g.Save();
                    (g.InterpolationMode, g.PixelOffsetMode) = (InterpolationMode.NearestNeighbor, PixelOffsetMode.Half);
                    var times = Math.Max(1, S(48) / Math.Max(_village.Width, _village.Height));
                    var size = new Size(_village.Width * times, _village.Height * times);
                    g.DrawImage(_village, new Rectangle(icon.X + (icon.Width - size.Width) / 2, icon.Y + (icon.Height - size.Height) / 2, size.Width, size.Height));
                    g.Restore(state);
                }
                else if (name == "UNO") UnoArt.Draw(g, new RectangleF(icon.X + S(13), icon.Y + S(7), S(26), S(38)), null);
                else Theme.Glyph(g, Theme.Icons.Game, icon, S(26), Theme.Accent);
                var text = new Rectangle(icon.Right + S(14), icon.Y, width - S(66) - (name == "Pong" ? 0 : S(104)), S(26));
                Theme.Write(g, name, Theme.Font(S(17), true), text, Theme.Text);
                Theme.Write(g, about, Theme.Font(S(13)), text with { Y = text.Bottom, Height = S(22) }, Theme.Muted);
            }
            y += S(66);
        }

        void Line(string text)
        {
            var font = Theme.Font(S(13));
            const TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            var height = TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), 0), flags).Height;
            if (g is not null) TextRenderer.DrawText(g, text, font, new Rectangle(left, y - Offset, width, height), Theme.Muted, flags);
            y += height + S(8);
        }

        void Button(Rectangle place, string text, bool primary, Action run)
        {
            _spots.Add(new Spot(place, _ => run()));
            if (g is null) return;
            var r = place with { Y = place.Y - Offset };
            var back = primary ? Theme.Accent : Theme.Field;
            Theme.Fill(g, r, r.Height / 2f, _over == _spots.Count - 1 ? Theme.Mix(back, primary ? Color.Black : Theme.Text, 0.08) : back);
            Theme.Write(g, text, Theme.Font(S(14), true), r, primary ? Theme.OnAccent : Theme.Text, TextFormatFlags.HorizontalCenter);
            Focus(g, r);
        }

        void Bin(Rectangle place, Action run)
        {
            _spots.Add(new Spot(place, _ => run()));
            if (g is null) return;
            var r = place with { Y = place.Y - Offset };
            if (_over == _spots.Count - 1) Theme.Fill(g, r, r.Height / 2f, Theme.Hover);
            Theme.Glyph(g, Theme.Icons.Trash, r, S(16), Theme.Muted);
            Focus(g, r);
        }

        void Choice(Rectangle place, string text, bool chosen, Action run)
        {
            _spots.Add(new Spot(place, _ => { if (!chosen) run(); }));
            if (g is null) return;
            var r = place with { Y = place.Y - Offset };
            Theme.Fill(g, r, r.Height / 2f, chosen ? Theme.AccentSoft : _over == _spots.Count - 1 ? Theme.Hover : Theme.Surface);
            using (var path = Theme.Rounded(r, r.Height / 2f))
            using (var pen = new Pen(chosen ? Theme.Mix(Theme.AccentSoft, Theme.Accent, 0.4) : Theme.Line)) g.DrawPath(pen, path);
            Theme.Write(g, text, Theme.Font(S(14)), r, chosen ? Theme.OnAccentSoft : Theme.Muted, TextFormatFlags.HorizontalCenter);
            Focus(g, r);
        }

        void Focus(Graphics to, Rectangle r)
        {
            if (!Focused || _cursor != _spots.Count - 1) return;
            using var path = Theme.Rounded(r, r.Height / 2f);
            using var pen = new Pen(Theme.Text, 2);
            to.DrawPath(pen, path);
        }
    }

    protected override void PaintContent(Graphics g)
    {
        g.Clear(Theme.Surface);
        Compose(g);
        using (var back = new SolidBrush(Theme.Surface)) g.FillRectangle(back, 0, 0, Width, S(64)); // título por cima do que rolou
        Theme.Write(g, "Jogos", Theme.Font(S(17), true), new Rectangle(S(64), 0, Width - S(80), S(64)), Theme.Text);
    }

    private void ChooseFade(int percent)
    {
        percent = Math.Clamp(percent, 0, MapView.MaxFade);
        if (percent == _fade) return;
        _fade = percent;
        FadeChosen?.Invoke(percent);
        Invalidate();
    }

    private int HitTest(Point p) => p.Y < S(64) ? -1 : _spots.FindIndex(s => s.Place.Contains(p.X, p.Y + Offset));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_sliding) { if (_spots.Find(s => s.Slider) is { Run: { } run }) run(e.X); return; }
        if (Dragging) return;
        var over = HitTest(e.Location);
        Cursor = over < 0 ? Cursors.Default : Cursors.Hand;
        if (over != _over) { _over = over; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { _over = -1; base.OnMouseLeave(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _sliding = false; base.OnMouseUp(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (ScrollMouseDown(e) || e.Button != MouseButtons.Left || HitTest(e.Location) is not (>= 0 and var hit)) return;
        _sliding = _spots[hit].Slider;
        _cursor = -1;
        _spots[hit].Run(e.X);
    }

    protected override bool IsInputKey(Keys key) => key is Keys.Left or Keys.Right || base.IsInputKey(key);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = e.KeyCode switch { Keys.Up => -1, Keys.Down => 1, _ => 0 };
        if (step != 0 && _spots.Count > 0)
        {
            _cursor = _cursor < 0 ? 0 : Math.Clamp(_cursor + step, 0, _spots.Count - 1);
            Reveal(_spots[_cursor].Place.Y - S(80), _spots[_cursor].Place.Height + S(100));
            Invalidate();
            e.Handled = true;
        }
        else if (_cursor >= 0 && _cursor < _spots.Count)
        {
            var spot = _spots[_cursor];
            if (e.KeyCode == Keys.Enter && !spot.Slider) { e.Handled = true; spot.Run(0); }
            else if (spot.Slider && e.KeyCode is Keys.Left or Keys.Right) { e.Handled = true; ChooseFade(_fade + (e.KeyCode == Keys.Left ? -5 : 5)); }
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void Dispose(bool disposing) { if (disposing) _village?.Dispose(); base.Dispose(disposing); }
}
