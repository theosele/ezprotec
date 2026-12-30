using System.Drawing.Drawing2D;
using System.Drawing.Text;
using EzProtec.Core;
using EzProtec.Core.Uno;

namespace EzProtec.UI.Uno;

/// <summary>
/// A mesa do UNO, por cima das outras janelas e com o fundo visível. Só mostra o <see cref="UnoView"/> recebido e pede jogadas;
/// quem decide é o <see cref="UnoTable"/> de quem criou. Tudo é desenhado em uma medida própria e ampliado para caber na janela.
/// </summary>
internal sealed class UnoForm : GlassForm
{
    public const int MaxFade = 80;
    private const float BaseWidth = 640, BaseHeight = 440, CardWidth = 78, CardHeight = 117;

    /// <param name="Key">Identifica o lugar entre um desenho e outro.</param>
    private readonly record struct Spot(string Key, RectangleF Place, Action<float> Run);

    private static readonly Color Panel = Color.FromArgb(200, 22, 24, 24), Soft = Color.FromArgb(190, 255, 255, 255), Accent = Color.FromArgb(33, 192, 99);

    private readonly ChatStore _store;
    private readonly UnoLobby _lobby;
    private readonly Avatars _avatars;
    private readonly string _id, _me;
    private readonly List<Spot> _spots = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private UnoInvite _invite;
    private long _seen;
    private string _over = "";
    private int _cursor = -1, _move = -1;
    private UnoCard? _choosing;
    private bool _sliding, _closing;

    public string Game => _id;

    public UnoForm(ChatStore store, UnoLobby lobby, Avatars avatars, string id)
    {
        (_store, _lobby, _avatars, _id, _me) = (store, lobby, avatars, id, store.Identity.Id);
        _invite = lobby.Find(id);
        _seen = Environment.TickCount64;
        Text = "EzProtec - UNO";
        AccessibleName = "UNO";
        TopMost = true;
        KeyPreview = true;
        StartPosition = FormStartPosition.Manual;
        Fading = Math.Clamp(store.UnoFade, 0, MaxFade);
        _timer.Tick += (_, _) => { if (_invite.Phase == UnoPhase.Playing) Invalidate(); };
        _timer.Start();
        PlaceWindow();
    }

    private void PlaceWindow()
    {
        MinimumSize = new Size(LogicalToDeviceUnits(260), LogicalToDeviceUnits(180));
        if (_store.UnoPlace is [var x, var y, var width, var height] && Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea, new Rectangle(x, y, width, height)) is { Width: > 100, Height: > 60 }))
        {
            Bounds = new Rectangle(x, y, width, height);
            return;
        }
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var size = new Size(LogicalToDeviceUnits((int)BaseWidth), LogicalToDeviceUnits((int)BaseHeight));
        Bounds = new Rectangle(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);
    }

    public void Return()
    {
        Show();
        Activate();
    }

    /// <summary>A partida mudou.</summary>
    public void Renew()
    {
        var before = _invite.View?.Number;
        _invite = _lobby.Find(_id);
        if (_invite.View?.Number != before) _seen = Environment.TickCount64;
        if (_invite.View?.Move != _move) { _move = _invite.View?.Move ?? -1; _choosing = null; _cursor = -1; }
        if (!Visible && !_invite.Joined) { CloseNow(); return; } // escondida, ninguém a fecharia
        Invalidate();
    }

    /// <summary>Fecha sem perguntar.</summary>
    public void CloseNow() { _closing = true; Close(); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason != CloseReason.UserClosing || _closing) return;
        if (_invite is { Joined: true, Phase: UnoPhase.Playing } && !Dialogs.Confirm(this, "Sair da partida?", "Sair")) { e.Cancel = true; return; }
        _closing = true;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        SavePlace();
        _lobby.Act(_id, "leave"); // sem efeito se já saiu
        base.OnFormClosed(e);
    }

    private void SavePlace()
    {
        try
        {
            int[] place = [Left, Top, Width, Height];
            if (_store.UnoPlace is not { } old || !old.SequenceEqual(place)) _store.UnoPlace = place;
            if (_store.UnoFade != Fading) _store.UnoFade = Fading;
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* só uma preferência */ }
    }

    private void HideNow() { SavePlace(); Hide(); }

    private void SetFade(int percent) { Fading = Math.Clamp(percent, 0, MaxFade); Invalidate(); }

    // ---------- Pedidos ----------

    private UnoView? View => _invite.View;
    private bool MyTurn => View is { Phase: UnoPhase.Playing, Hand: not null } v && v.Turn == _me && !_invite.Lost;

    private bool CanPlay(UnoCard card) => MyTurn && (View!.Drawn < 0 || View.Drawn == card.Code) && card.Fits(UnoCard.FromCode(View.Top), View.Color);

    private void Ask(string action, UnoCard card = default, UnoColor color = UnoColor.None, string target = "") =>
        _lobby.Act(_id, action, new UnoMove(View?.Move ?? 0, card.Code, color, target));

    private void Play(UnoCard card)
    {
        if (!CanPlay(card)) return;
        if (card.IsWild) { _choosing = card; Invalidate(); }
        else Ask("play", card);
    }

    private void Choose(UnoColor color)
    {
        if (_choosing is not { } card) return;
        _choosing = null;
        Ask("play", card, color);
        Invalidate();
    }

    private bool CanCall => View is { Phase: UnoPhase.Playing, Hand: { } hand } v && !Array.Exists(v.People, p => p.Id == _me && p.Said) && (hand.Length == 1 || hand.Length == 2 && MyTurn);
    private bool CanCatch => View is { Phase: UnoPhase.Playing, Hand: not null, Exposed: { Length: > 0 } who } && who != _me;
    private bool CanStart => _invite is { Joined: true, Phase: UnoPhase.Waiting or UnoPhase.Finished } && _invite.Host == _me && View!.People.Count(p => !p.Away) >= 2;

    // ---------- Desenho ----------

    private float Zoom => Math.Max(0.05f, Math.Min(ClientSize.Width / BaseWidth, ClientSize.Height / BaseHeight));

    protected override void PaintGlass(Graphics g)
    {
        _spots.Clear();
        var zoom = Zoom;
        g.ScaleTransform(zoom, zoom);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        float w = ClientSize.Width / zoom, h = ClientSize.Height / zoom;

        PaintBar(g, w);
        if (View is { Phase: UnoPhase.Playing, Hand: { } hand } view && !_invite.Lost && _invite.Joined) PaintTable(g, view, hand, w, h);
        else PaintRoom(g, w, h);
    }

    private void PaintBar(Graphics g, float w)
    {
        Theme.Fill(g, new RectangleF(8, 6, w - 16, 28), 14, Panel);
        Write(g, "UNO", 14, new RectangleF(22, 6, 60, 28), Color.White, StringAlignment.Near);
        var track = new RectangleF(w - 172, 6, 80, 28);
        var knob = track.X + track.Width * Fading / MaxFade;
        Theme.Fill(g, new RectangleF(track.X, 18.5f, track.Width, 3), 1.5f, Color.FromArgb(110, 255, 255, 255));
        Theme.Fill(g, new RectangleF(knob - 5, 15, 10, 10), 5, Color.White);
        _spots.Add(new Spot("fade", RectangleF.Inflate(track, 8, 0), x => SetFade((int)((x - track.X) * MaxFade / track.Width))));
        foreach (var (at, key, run) in ((float, string, Action)[])[(w - 68, "hide", HideNow), (w - 38, "close", Close)])
        {
            var place = new RectangleF(at, 8, 24, 24);
            _spots.Add(new Spot(key, place, _ => run()));
            if (_over == key) Theme.Fill(g, place, 12, Color.FromArgb(70, 255, 255, 255));
            using var pen = new Pen(Color.White, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (key == "hide") g.DrawLine(pen, at + 7, 20, at + 17, 20);
            else { g.DrawLine(pen, at + 8, 16, at + 16, 24); g.DrawLine(pen, at + 16, 16, at + 8, 24); }
        }
    }

    /// <summary>Antes de começar, no fim e quando algo impede de continuar.</summary>
    private void PaintRoom(Graphics g, float w, float h)
    {
        var people = View?.People ?? [];
        var box = new RectangleF((w - 460) / 2, 44, 460, 134 + (people.Length + 4) / 5 * 100);
        Theme.Fill(g, box, 18, Panel);
        var won = View is { Winner.Length: > 0 } && _invite.Phase != UnoPhase.Waiting;
        var title = _invite.Lost && _invite.Phase != UnoPhase.Closed ? "Sem conexão com " + _store.NameOf(_invite.Host)
            : won ? View!.Winner == _me ? "Você venceu!" : View.WinnerName + " venceu!"
            : _invite.Phase == UnoPhase.Closed ? "Partida encerrada"
            : !_invite.Joined ? "Você saiu da partida"
            : $"{people.Length}/{UnoGame.MaxPlayers}";
        Write(g, title, 24, new RectangleF(box.X + 20, box.Y + 14, box.Width - 40, 40), Color.White);
        for (var i = 0; i < people.Length; i++)
        {
            var row = i / 5;
            var inRow = Math.Min(5, people.Length - row * 5);
            var x = box.X + box.Width / 2 + (i % 5 - (inRow - 1) / 2f) * 86;
            PaintFace(g, people[i], new RectangleF(x - 40, box.Y + 70 + row * 100, 80, 88), won && people[i].Id == View!.Winner);
        }
        var bottom = new RectangleF(box.X + (box.Width - 170) / 2, box.Bottom - 58, 170, 40);
        if (!_invite.Joined || _invite.Phase is UnoPhase.Closed) Button(g, "leave", "Fechar", bottom, false, Close);
        else if (_invite.Host != _me) Write(g, $"Esperando {_store.NameOf(_invite.Host)}", 15, bottom, Soft);
        else if (CanStart) Button(g, "start", won ? "Jogar de novo" : "Começar", bottom, true, () => Ask("start"));
        else Write(g, "Esperando jogadores", 15, bottom, Soft);
    }

    private void PaintFace(Graphics g, UnoPerson person, RectangleF r, bool marked)
    {
        var face = new Rectangle((int)(r.X + r.Width / 2 - 24), (int)r.Y + 4, 48, 48);
        _avatars.Draw(g, person.Id, face);
        if (marked) { using var ring = new Pen(Accent, 3); g.DrawEllipse(ring, Rectangle.Inflate(face, 3, 3)); }
        Write(g, person.Id == _me ? "Você" : person.Name, 13, new RectangleF(r.X, face.Bottom + 6, r.Width, 20), person.Away ? Color.FromArgb(110, 255, 255, 255) : Color.White);
    }

    private void PaintTable(Graphics g, UnoView view, int[] hand, float w, float h)
    {
        PaintOthers(g, view, w);

        // O meio: monte e descarte, ou a escolha da cor.
        var middle = (120 + h - CardHeight - 22) / 2;
        var top = middle - CardHeight / 2 - 12;
        if (_choosing is not null)
        {
            Theme.Fill(g, new RectangleF(w / 2 - 142, middle - 46, 284, 76), 18, Panel);
            for (var i = 0; i < 4; i++)
            {
                var (color, place) = ((UnoColor)i, new RectangleF(w / 2 - 130 + i * 67, middle - 36, 58, 56));
                Theme.Fill(g, _over == "color" + i ? RectangleF.Inflate(place, 3, 3) : place, 12, UnoArt.Paint(color));
                _spots.Add(new Spot("color" + i, place, _ => Choose(color)));
            }
        }
        else
        {
            var pile = new RectangleF(w / 2 - CardWidth - 12, top, CardWidth, CardHeight);
            var canDraw = MyTurn && view.Drawn < 0;
            if (view.Pile > 1) UnoArt.Draw(g, pile with { X = pile.X - 4, Y = pile.Y - 3 }, null);
            UnoArt.Draw(g, _over == "draw" ? pile with { Y = pile.Y - 4 } : pile, null);
            if (canDraw) _spots.Add(new Spot("draw", pile, _ => Ask("draw")));
            var used = new RectangleF(w / 2 + 12, top, CardWidth, CardHeight);
            using (var glow = new SolidBrush(UnoArt.Paint(view.Color)))
            using (var ring = Theme.Rounded(RectangleF.Inflate(used, 6, 6), 16)) g.FillPath(glow, ring);
            UnoArt.Draw(g, used, UnoCard.FromCode(view.Top), view.Color);
            PaintWay(g, view.Way, new PointF(pile.X - 40, middle - 12));

            var side = new RectangleF(used.Right + 22, middle - 34, 104, 38);
            if (CanCall) { Button(g, "uno", "UNO!", side, true, () => Ask("uno")); side.Y += 46; }
            if (view.Drawn >= 0 && MyTurn) Button(g, "pass", "Passar", side, false, () => Ask("pass"));
        }

        PaintNews(g, view, w, top + CardHeight + 8);
        PaintHand(g, hand, w, h);
    }

    private void PaintOthers(Graphics g, UnoView view, float w)
    {
        // A partir de quem joga depois desta pessoa.
        var mine = Array.FindIndex(view.People, p => p.Id == _me);
        UnoPerson[] others = [.. view.People[(mine + 1)..], .. view.People[..mine]];
        var step = Math.Min(104, (w - 16) / others.Length);
        var x = (w - step * others.Length) / 2;
        foreach (var person in others)
        {
            var tile = new RectangleF(x + 2, 40, step - 4, 78);
            x += step;
            Theme.Fill(g, tile, 12, Panel);
            if (person.Id == view.Turn)
            {
                using var path = Theme.Rounded(tile, 12);
                using var pen = new Pen(Accent, 2.5f);
                g.DrawPath(pen, path);
            }
            var face = new Rectangle((int)(tile.X + tile.Width / 2 - 25), 46, 36, 36);
            _avatars.Draw(g, person.Id, face);
            var count = new RectangleF(face.Right - 4, 50, 21, 30);
            Theme.Fill(g, count, 4, person.Said || person.Id == view.Exposed ? UnoArt.Paint(UnoColor.Red) : UnoArt.Paint(UnoColor.None));
            using (var edge = Theme.Rounded(count, 4)) using (var pen = new Pen(Color.White, 1.5f)) g.DrawPath(pen, edge);
            Write(g, person.Cards.ToString(), 14, count, Color.White);
            var label = new RectangleF(tile.X + 4, 88, tile.Width - 8, 24);
            if (CanCatch && person.Id == view.Exposed) Button(g, "catch", "Pegar", label, true, () => Ask("catch", target: view.Exposed));
            else Write(g, person.Said ? "UNO!" : person.Name, 13, label, person.Said ? Color.FromArgb(255, 122, 110) : person.Away ? Color.FromArgb(110, 255, 255, 255) : Color.White);
        }
    }

    /// <summary>O sentido do jogo. Os outros estão em cima, na ordem das jogadas da esquerda para a direita.</summary>
    private static void PaintWay(Graphics g, int way, PointF at)
    {
        Theme.Fill(g, new RectangleF(at.X - 20, at.Y - 13, 40, 26), 13, Panel);
        using var pen = new Pen(Color.White, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, at.X - 10, at.Y, at.X + 10, at.Y);
        g.DrawLine(pen, at.X + way * 10, at.Y, at.X + way * 5, at.Y - 5);
        g.DrawLine(pen, at.X + way * 10, at.Y, at.X + way * 5, at.Y + 5);
    }

    private void PaintNews(Graphics g, UnoView view, float w, float y)
    {
        string NameOf(string id) => id == _me ? "Você" : Array.Find(view.People, p => p.Id == id)?.Name ?? _store.NameOf(id);
        var left = Math.Max(0, view.Seconds - (int)((Environment.TickCount64 - _seen) / 1000));
        var turn = MyTurn ? "Sua vez" : "Vez de " + NameOf(view.Turn);
        if (left <= 20) turn += $" · {left}";
        var text = view.News == "" ? turn : $"{NameOf(view.NewsWho)} {view.News}   |   {turn}";
        var font = UnoArt.Font(14);
        var width = Math.Min(w - 20, g.MeasureString(text, font).Width + 28);
        var tag = new RectangleF((w - width) / 2, y, width, 24);
        Theme.Fill(g, tag, 12, MyTurn ? Color.FromArgb(225, 20, 120, 66) : Panel);
        Write(g, text, 14, tag, Color.White);
    }

    private void PaintHand(Graphics g, int[] hand, float w, float h)
    {
        var step = hand.Length < 2 ? 0 : Math.Min(CardWidth + 4, (w - 24 - CardWidth) / (hand.Length - 1));
        var x = (w - step * (hand.Length - 1) - CardWidth) / 2;
        for (var i = 0; i < hand.Length; i++)
        {
            var card = UnoCard.FromCode(hand[i]);
            var (key, playable) = ("card" + i, CanPlay(card));
            var place = new RectangleF(x + i * step, h - CardHeight - 10, CardWidth, CardHeight);
            var raised = playable && (_over == key || _cursor == i || _choosing == card);
            UnoArt.Draw(g, raised ? place with { Y = place.Y - 14 } : place, card, dim: MyTurn && !playable);
            // Continua no mesmo lugar embaixo ao subir, para o mouse não ficar entrando e saindo.
            if (playable) _spots.Add(new Spot(key, raised ? new RectangleF(place.X, place.Y - 14, place.Width, place.Height + 14) : place, _ => Play(card)));
            else _spots.Add(new Spot("", place, _ => { })); // cobre o resto da carta de baixo
        }
    }

    private void Button(Graphics g, string key, string text, RectangleF place, bool primary, Action run)
    {
        var back = primary ? Accent : Color.FromArgb(235, 70, 74, 74);
        Theme.Fill(g, place, place.Height / 2, _over == key ? Theme.Mix(back, Color.White, 0.15) : back);
        Write(g, text, Math.Min(16, place.Height * 0.55f), place, Color.White);
        _spots.Add(new Spot(key, place, _ => run()));
    }

    private static void Write(Graphics g, string text, float size, RectangleF r, Color color, StringAlignment align = StringAlignment.Center)
    {
        using var format = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var brush = new SolidBrush(color);
        g.DrawString(text, UnoArt.Font(size), brush, r, format);
    }

    // ---------- Mouse e teclado ----------

    private Spot? HitTest(Point p)
    {
        var at = new PointF(p.X / Zoom, p.Y / Zoom);
        var hit = _spots.FindLastIndex(s => s.Place.Contains(at));
        return hit < 0 ? null : _spots[hit];
    }

    protected override bool IsControl(Point p) => _sliding || HitTest(p) is not null;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_sliding) { _spots.Find(s => s.Key == "fade").Run(e.X / Zoom); return; }
        var over = HitTest(e.Location)?.Key ?? "";
        Cursor = over == "" ? Cursors.Default : Cursors.Hand;
        if (over == _over) return;
        _over = over;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_over != "") { _over = ""; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _sliding = false; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || HitTest(e.Location) is not { } spot) return;
        _sliding = spot.Key == "fade";
        spot.Run(e.X / Zoom);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (ModifierKeys.HasFlag(Keys.Control)) SetFade(Fading - Math.Sign(e.Delta) * 5);
    }

    protected override bool ProcessCmdKey(ref Message m, Keys key)
    {
        if (!Press(key)) return base.ProcessCmdKey(ref m, key);
        Invalidate();
        return true;
    }

    private bool Press(Keys key)
    {
        if (key == Keys.Escape) { if (_choosing is null) HideNow(); else _choosing = null; return true; }
        if (_choosing is not null && key is >= Keys.D1 and <= Keys.D4) { Choose((UnoColor)(key - Keys.D1)); return true; }
        if (key == Keys.Enter && CanStart) { Ask("start"); return true; }
        if (View is not { Hand: { } hand } view) return false;
        switch (key)
        {
            case Keys.Left or Keys.Right:
                var way = key == Keys.Left ? -1 : 1;
                for (var i = _cursor < 0 && way < 0 ? hand.Length - 1 : _cursor + way; i >= 0 && i < hand.Length; i += way)
                    if (CanPlay(UnoCard.FromCode(hand[i]))) { _cursor = i; break; }
                return true;
            case Keys.Enter when _cursor >= 0 && _cursor < hand.Length: Play(UnoCard.FromCode(hand[_cursor])); return true;
            case Keys.C when MyTurn && view.Drawn < 0: Ask("draw"); return true;
            case Keys.P when MyTurn && view.Drawn >= 0: Ask("pass"); return true;
            case Keys.U when CanCall: Ask("uno"); return true;
            case Keys.G when CanCatch: Ask("catch", target: view.Exposed); return true;
            default: return false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
