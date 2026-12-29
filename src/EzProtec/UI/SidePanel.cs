namespace EzProtec.UI;

/// <summary>Uma linha clicável do painel. Sem ação, é só informação.</summary>
internal sealed record PanelRow(string Text, string Detail = "", string? Icon = null, Action? Run = null)
{
    public bool Danger { get; init; }
    /// <summary>Mostra a foto desta pessoa no lugar do ícone.</summary>
    public string? Face { get; init; }
    public bool Heading { get; init; }
}

/// <summary>Painel com foto grande: o perfil do usuário ou os dados de um contato ou grupo.</summary>
internal sealed class SidePanel : ScrollView
{
    private readonly Avatars _avatars;
    private readonly IconButton _close;
    private int _over = -1; // -2: a foto
    private int _cursor = -1;

    public string Title = "", Heading = "", Detail = "", Hint = "";
    public string PersonId = "";
    /// <summary>Falso em um grupo de que o usuário não participa mais.</summary>
    public bool CanChangePhoto = true;
    public List<PanelRow> Rows = [];

    public SidePanel(Avatars avatars, string closeIcon, Action close)
    {
        _avatars = avatars;
        BackColor = Theme.Surface;
        TabStop = true;
        _close = new IconButton(closeIcon, "Fechar") { Under = () => Theme.Surface };
        _close.Click += (_, _) => close();
        Controls.Add(_close);
    }

    private Rectangle Face => new((Width - S(180)) / 2, S(84) - Offset, S(180), S(180));
    private int RowsTop => S(84 + 180 + 14 + 26 + 34 + 26 + 18);

    private int HeightOf(PanelRow row) => S(row.Heading ? 44 : row.Detail == "" ? 54 : 64);

    private Rectangle Place(int index)
    {
        var y = RowsTop - Offset;
        for (var i = 0; i < index; i++) y += HeightOf(Rows[i]);
        return new Rectangle(S(12), y, Width - S(24), HeightOf(Rows[index]));
    }

    /// <summary>Chamar depois de mudar o conteúdo.</summary>
    public void Show(List<PanelRow> rows)
    {
        Rows = rows;
        _over = -1;
        SetContentHeight(RowsTop + rows.Sum(HeightOf) + S(20));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        _close.SetBounds(S(14), S(12), S(40), S(40));
        SetContentHeight(RowsTop + Rows.Sum(HeightOf) + S(20));
    }

    protected override void PaintContent(Graphics g)
    {
        g.Clear(Theme.Surface);
        var face = Face;
        _avatars.Draw(g, PersonId, face);
        if (!CanChangePhoto) { /* só a foto */ }
        else if (_over == -2)
        {
            Theme.Fill(g, face, face.Width, Color.FromArgb(140, 0, 0, 0));
            Theme.Glyph(g, Theme.Icons.Camera, new RectangleF(face.X, face.Y + S(46), face.Width, S(36)), S(26), Color.White);
            TextRenderer.DrawText(g, _avatars.Photo(PersonId) is null ? "ADICIONAR\nFOTO" : "MUDAR\nFOTO", Theme.Font(S(13)),
                new Rectangle(face.X, face.Y + S(90), face.Width, S(50)), Color.White, TextFormatFlags.HorizontalCenter);
        }
        else
        {
            var badge = new Rectangle(face.Right - S(50), face.Bottom - S(48), S(44), S(44));
            Theme.Fill(g, Rectangle.Inflate(badge, S(3), S(3)), badge.Width, Theme.Surface);
            Theme.Fill(g, badge, badge.Width, Theme.Accent);
            Theme.Glyph(g, Theme.Icons.Camera, badge, S(19), Theme.OnAccent);
        }
        var y = face.Bottom + S(12);
        Theme.Write(g, Hint, Theme.Font(S(12)), new Rectangle(S(12), y, Width - S(24), S(22)), Theme.Muted, TextFormatFlags.HorizontalCenter);
        Theme.Write(g, Heading, Theme.Font(S(23), true), new Rectangle(S(16), y + S(26), Width - S(32), S(34)), Theme.Text, TextFormatFlags.HorizontalCenter);
        Theme.Write(g, Detail, Theme.Font(S(14)), new Rectangle(S(16), y + S(61), Width - S(32), S(24)), Theme.Muted, TextFormatFlags.HorizontalCenter);

        for (var i = 0; i < Rows.Count; i++)
        {
            var r = Place(i);
            if (r.Bottom < 0) continue;
            if (r.Y > Height) break;
            var row = Rows[i];
            if (row.Heading) { Theme.Write(g, row.Text, Theme.Font(S(14)), new Rectangle(r.X + S(12), r.Y + S(10), r.Width - S(24), S(28)), Theme.Muted); continue; }
            if (i == _over || Focused && i == _cursor) Theme.Fill(g, r, S(10), Theme.Hover);
            var color = row.Danger ? Theme.Danger : Theme.Text;
            if (row.Face is not null) _avatars.Draw(g, row.Face, new Rectangle(r.X + S(8), r.Y + (r.Height - S(38)) / 2, S(38), S(38)));
            else if (row.Icon is not null) Theme.Glyph(g, row.Icon, new RectangleF(r.X + S(10), r.Y, S(34), r.Height), S(18), row.Danger ? color : Theme.Muted);
            var text = new Rectangle(r.X + S(58), r.Y, r.Width - S(68), r.Height);
            if (row.Detail == "") { Theme.Write(g, row.Text, Theme.Font(S(15)), text, color); continue; }
            Theme.Write(g, row.Text, Theme.Font(S(15)), new Rectangle(text.X, r.Y + S(10), text.Width, S(23)), color);
            Theme.Write(g, row.Detail, Theme.Font(S(13)), new Rectangle(text.X, r.Y + S(33), text.Width, S(20)), Theme.Muted);
        }
        // Título por cima do que rolou.
        using (var back = new SolidBrush(Theme.Surface)) g.FillRectangle(back, 0, 0, Width, S(64));
        Theme.Write(g, Title, Theme.Font(S(17), true), new Rectangle(S(64), 0, Width - S(80), S(64)), Theme.Text);
    }

    private int HitTest(Point p)
    {
        if (p.Y < S(64)) return -1;
        if (Face.Contains(p)) return -2;
        for (var i = 0; i < Rows.Count; i++) if (Rows[i].Run is not null && Place(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Dragging) return;
        var over = HitTest(e.Location);
        Cursor = over == -1 ? Cursors.Default : Cursors.Hand;
        if (over != _over) { _over = over; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { _over = -1; base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (ScrollMouseDown(e) || e.Button != MouseButtons.Left) return;
        var hit = HitTest(e.Location);
        if (hit == -2) _avatars.ShowMenu(this, e.Location, PersonId);
        else if (hit >= 0) Rows[hit].Run!();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Up or Keys.Down)
        {
            var step = e.KeyCode == Keys.Up ? -1 : 1;
            for (var i = _cursor + step; i >= 0 && i < Rows.Count; i += step)
            {
                if (Rows[i].Run is null) continue;
                _cursor = i;
                Reveal(Place(i).Y + Offset - S(64), HeightOf(Rows[i]) + S(64));
                break;
            }
            Invalidate();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter && _cursor >= 0 && _cursor < Rows.Count) { e.Handled = true; Rows[_cursor].Run?.Invoke(); }
        base.OnKeyDown(e);
    }
}
