using System.Drawing.Drawing2D;
using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>Ao lado do minimapa: o relógio, o dia, quem está à toa e o botão das camadas. Com pouco espaço, só o botão; o relógio vai para a barra de cima.</summary>
internal sealed class SkyPanel : VillageControl
{
    private (int Hour, int Day, int Idle, Lens Lens, bool Outlines) _state;
    private int _over;

    public bool Compact;
    public event Action? LensRequested;
    public event Action? IdleRequested;

    /// <summary>Do tamanho do que mostra; fica centralizado com o minimapa.</summary>
    public int Tall => S(Compact ? 38 : 140);
    public Rectangle LensArea => new(S(5), Height - S(32), Width - S(10), S(26));
    private Rectangle IdleArea => Compact || _state.Idle == 0 ? Rectangle.Empty : new(S(4), S(86), Width - S(8), S(20));

    public void Show(World world, int idle, Lens lens, bool outlines)
    {
        // O ponteiro anda aos poucos: não precisa redesenhar a cada passo.
        _state = (world.Hour / 40 * 40, world.Day, idle, lens, outlines);
        ShowIfChanged(HashCode.Combine(_state, Compact));
    }

    /// <summary>O dia inteiro em um círculo: claro, entardecer e noite, com o ponteiro na hora de agora.</summary>
    public static void Dial(Graphics g, Rectangle r, int hour)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const int dusk = 300;
        float Angle(int at) => at * 360f / World.DayTicks;
        using (var brush = new SolidBrush(Color.FromArgb(214, 168, 78))) g.FillPie(brush, r, -90, Angle(World.NightAt - dusk));
        using (var brush = new SolidBrush(Color.FromArgb(178, 92, 70))) g.FillPie(brush, r, -90 + Angle(World.NightAt - dusk), Angle(dusk));
        using (var brush = new SolidBrush(Color.FromArgb(62, 74, 122))) g.FillPie(brush, r, -90 + Angle(World.NightAt), Angle(World.DayTicks - World.NightAt));
        using (var pen = new Pen(Color.FromArgb(27, 20, 32), Math.Max(1, r.Width / 32f)))
        {
            g.DrawEllipse(pen, r);
            // Uma divisão por minuto.
            for (var i = 0; r.Width > 30 && i < 8; i++)
            {
                var a = i * Math.PI / 4;
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, outer = r.Width / 2f, inner = outer * 0.82f;
                g.DrawLine(pen, cx + (float)Math.Sin(a) * inner, cy - (float)Math.Cos(a) * inner, cx + (float)Math.Sin(a) * outer, cy - (float)Math.Cos(a) * outer);
            }
        }
        using var hand = new Pen(Color.FromArgb(250, 240, 222), Math.Max(1.5f, r.Width / 18f)) { EndCap = LineCap.Round, StartCap = LineCap.Round };
        var turn = hour * 2 * Math.PI / World.DayTicks;
        float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f, length = r.Width * 0.38f;
        g.DrawLine(hand, x, y, x + (float)Math.Sin(turn) * length, y - (float)Math.Cos(turn) * length);
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        if (!Compact)
        {
            var size = S(60);
            Dial(g, new Rectangle((Width - size) / 2, S(6), size, size), _state.Hour);
            Theme.Write(g, $"Dia {_state.Day}", Theme.Font(S(14), true), new Rectangle(0, S(67), Width, S(20)), Bright, TextFormatFlags.HorizontalCenter);
            if (IdleArea is { IsEmpty: false } idle)
            {
                if (_over == 2) Theme.Fill(g, idle, S(5), Raised);
                Theme.Write(g, $"{_state.Idle} à toa", Theme.Font(S(13)), idle, Gold, TextFormatFlags.HorizontalCenter);
            }
        }
        var (r, on) = (LensArea, _state.Lens is not (Lens.None or Lens.Zones));
        Theme.Fill(g, r, S(5), on ? Gold : _over == 1 ? Line : Raised);
        Theme.Write(g, "Visualizar", Theme.Font(S(12), true), r, on ? Back : Bright, TextFormatFlags.HorizontalCenter);
    }

    private void Hover(int over)
    {
        if (over == _over) return;
        _over = over;
        Cursor = over > 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(LensArea.Contains(e.Location) ? 1 : IdleArea.Contains(e.Location) ? 2 : 0); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(0); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (LensArea.Contains(e.Location)) LensRequested?.Invoke(); else if (IdleArea.Contains(e.Location)) IdleRequested?.Invoke();
    }
}

/// <summary>O objetivo de agora, um por vez. Dá para dispensar todos.</summary>
internal sealed class GoalCard : VillageControl
{
    private int _goal = -1;
    private bool _over;

    public event Action? Dismissed;
    private Rectangle CloseArea => new(Width - S(30), S(2), S(28), S(28));

    public void Show(int goal)
    {
        var show = goal < Goals.Count;
        if (Visible != show) Visible = show;
        if (!show) return;
        _goal = goal;
        ShowIfChanged(goal + 1);
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        if (_goal is < 0 || _goal >= Goals.Count) return;
        var (title, where) = Goals.All[_goal];
        using (var brush = new SolidBrush(Gold)) g.FillRectangle(brush, 0, S(4), S(3), Height - S(8));
        Theme.Write(g, $"Objetivo {_goal + 1}/{Goals.Count}", Theme.Font(S(12)), new Rectangle(S(12), S(5), Width - S(44), S(18)), Dim);
        Theme.Write(g, title, Theme.Font(S(14), true), new Rectangle(S(12), S(22), Width - S(18), S(20)), Bright);
        Theme.Write(g, where, Theme.Font(S(12)), new Rectangle(S(12), S(42), Width - S(18), S(18)), Gold);
        Theme.Glyph(g, Theme.Icons.Close, CloseArea, S(11), _over ? Bright : Dim);
    }

    private void Hover(bool over)
    {
        if (over == _over) return;
        _over = over;
        Cursor = over ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(CloseArea.Contains(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(false); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left && CloseArea.Contains(e.Location)) Dismissed?.Invoke(); }
}

/// <summary>Na ordem dos bits guardados: novas entram no fim.</summary>
internal enum Lesson { Job, Area, Chop, Build, House, Research, Night, Blood, Full, Jaguar, Faith, Raid, Guest }

/// <summary>Balão que explica, uma vez só, o que o jogador acabou de fazer ou de ver. Some sozinho ou com um clique.</summary>
internal sealed class TipBalloon : VillageControl
{
    private static readonly string[] Texts = // na ordem de Lesson
    [
        "Cada um trabalha sozinho no que estiver mais perto. Quem pratica ganha ★.",
        "Clique na área para mudar a prioridade ou pôr mais gente nela.",
        "Clique na área para escolher se as árvores são replantadas.",
        "Quem estiver livre vem construir. Botão direito na obra manda alguém.",
        "Cabanas dão moradia e também criam colonos. Clique nelas para ver quem está dentro.",
        "A pesquisa só anda com alguém estudando na Casa do saber.",
        "No escuro se trabalha menos e as onças ousam mais. Tochas iluminam em volta.",
        "Quem sangra muito para e espera ajuda. Sem cuidado, morre.",
        "Um depósito aumenta o espaço de tudo.",
        "Onças caçam animais; famintas, também gente. Guardas as espantam.",
        "Quanto mais fiéis, mais fé. Ela paga os milagres.",
        "Todos os adultos por perto revidam juntos.",
        "Clique no aviso para receber ou recusar.",
    ];

    private string _text = "";

    public TipBalloon() => Click += (_, _) => Visible = false;

    public void Show(Lesson tip)
    {
        _text = Texts[(int)tip];
        var size = TextRenderer.MeasureText(_text, Theme.Font(S(13)), new Size(Width - S(46), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        Height = size.Height + S(20);
        Visible = true;
        Invalidate();
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Raised);
        using (var pen = new Pen(Gold)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        Theme.Fill(g, new Rectangle(S(8), S(10), S(18), S(18)), S(9), Gold);
        Theme.Write(g, "?", Theme.Font(S(13), true), new Rectangle(S(8), S(10), S(18), S(18)), Back, TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, _text, Theme.Font(S(13)), new Rectangle(S(34), S(10), Width - S(46), Height - S(16)), Bright, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }
}
