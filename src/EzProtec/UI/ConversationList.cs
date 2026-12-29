namespace EzProtec.UI;

/// <summary>Uma linha da lista: conversa ou, sem <see cref="Id"/>, o título de uma seção.</summary>
internal sealed record Row(string? Id, string Name)
{
    public string Preview { get; init; } = "";
    /// <summary>Ícone antes da prévia (foto, arquivo).</summary>
    public string? Icon { get; init; }
    /// <summary>Null quando a última mensagem não é do usuário.</summary>
    public bool? Delivered { get; init; }
    public string Time { get; init; } = "";
    public int Unread { get; init; }
    public bool Online { get; init; }
    public bool Verified { get; init; }
    /// <summary>A prévia é um convite: em verde.</summary>
    public bool Highlight { get; init; }
}

/// <summary>Lista de conversas, com foto, prévia, hora e não lidas.</summary>
internal sealed class ConversationList : ScrollView
{
    private readonly Avatars _avatars;
    private List<Row> _rows = [];
    private int _over = -1;
    private string? _cursor;

    public string? OpenId;
    public string Empty = "";
    public event Action<string>? Opened;
    public event Action<string, Point>? MenuRequested;

    public ConversationList(Avatars avatars)
    {
        _avatars = avatars;
        AccessibleName = "Conversas";
        AccessibleRole = AccessibleRole.List;
        TabStop = true;
    }

    public void SetRows(List<Row> rows)
    {
        _rows = rows;
        _over = -1;
        SetContentHeight(rows.Sum(HeightOf) + S(12));
    }

    private int HeightOf(Row row) => S(row.Id is null ? 40 : 74);

    private Rectangle Place(int index)
    {
        var y = S(4) - Offset;
        for (var i = 0; i < index; i++) y += HeightOf(_rows[i]);
        return new Rectangle(S(10), y, Width - S(20), HeightOf(_rows[index]));
    }

    private int HitTest(Point p)
    {
        for (var i = 0; i < _rows.Count; i++) if (_rows[i].Id is not null && Place(i).Contains(p)) return i;
        return -1;
    }

    protected override void PaintContent(Graphics g)
    {
        g.Clear(Theme.Surface);
        if (_rows.Count == 0)
        {
            TextRenderer.DrawText(g, Empty, Theme.Font(S(14)), new Rectangle(S(30), S(40), Width - S(60), Height - S(40)), Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
            return;
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            var r = Place(i);
            if (r.Bottom < 0) continue;
            if (r.Y > Height) break;
            PaintRow(g, _rows[i], r, i == _over);
        }
    }

    private void PaintRow(Graphics g, Row row, Rectangle r, bool over)
    {
        if (row.Id is null)
        {
            Theme.Write(g, row.Name, Theme.Font(S(13), true), new Rectangle(r.X + S(12), r.Y + S(8), r.Width - S(20), S(28)), Theme.Accent);
            return;
        }
        var back = new Rectangle(r.X, r.Y + S(1), r.Width, r.Height - S(2));
        if (row.Id == OpenId) Theme.Fill(g, back, S(12), Theme.Selected);
        else if (over) Theme.Fill(g, back, S(12), Theme.Hover);
        if (Focused && row.Id == _cursor)
        {
            using var path = Theme.Rounded(new RectangleF(back.X, back.Y, back.Width - 1, back.Height - 1), S(12));
            using var pen = new Pen(Theme.Accent);
            g.DrawPath(pen, path);
        }

        var face = new Rectangle(r.X + S(10), r.Y + (r.Height - S(49)) / 2, S(49), S(49));
        _avatars.Draw(g, row.Id, face);
        if (row.Online)
        {
            var dot = new RectangleF(face.Right - S(14), face.Bottom - S(13), S(13), S(13));
            Theme.Fill(g, dot, S(13), row.Id == OpenId ? Theme.Selected : over ? Theme.Hover : Theme.Surface);
            dot.Inflate(-S(2), -S(2));
            Theme.Fill(g, dot, S(13), Theme.Accent);
        }

        int left = face.Right + S(14), right = r.Right - S(12);
        var small = Theme.Font(S(12), row.Unread > 0);
        var timeWidth = row.Time == "" ? 0 : Theme.Width(g, row.Time, small) + S(8);
        Theme.Write(g, row.Time, small, new Rectangle(right - timeWidth, r.Y + S(15), timeWidth, S(20)), row.Unread > 0 ? Theme.Accent : Theme.Muted, TextFormatFlags.Right);
        var nameFont = Theme.Font(S(16), row.Unread > 0);
        var nameRoom = right - timeWidth - left - (row.Verified ? S(20) : 0);
        Theme.Write(g, row.Name, nameFont, new Rectangle(left, r.Y + S(13), nameRoom, S(24)), Theme.Text);
        if (row.Verified)
            Theme.Glyph(g, Theme.Icons.Shield, new RectangleF(left + Math.Min(nameRoom, Theme.Width(g, row.Name, nameFont)) + S(3), r.Y + S(14), S(16), S(22)), S(13), Theme.Accent);

        if (row.Unread > 0)
        {
            var text = row.Unread > 99 ? "99+" : row.Unread.ToString();
            var font = Theme.Font(S(12), true);
            var width = Math.Max(S(20), Theme.Width(g, text, font) + S(11));
            var badge = new Rectangle(right - width, r.Y + S(40), width, S(20));
            Theme.Fill(g, badge, S(10), Theme.Accent);
            Theme.Write(g, text, font, badge, Theme.OnAccent, TextFormatFlags.HorizontalCenter);
            right -= width + S(8);
        }
        var color = row.Highlight ? Theme.Accent : row.Unread > 0 ? Theme.Text : Theme.Muted;
        if (row.Delivered is { } delivered)
        {
            Theme.Ticks(g, new RectangleF(left, r.Y + S(44), S(14), S(14)), delivered, Theme.Muted);
            left += S(21);
        }
        if (row.Icon is not null)
        {
            Theme.Glyph(g, row.Icon, new RectangleF(left, r.Y + S(40), S(16), S(21)), S(14), color);
            left += S(20);
        }
        Theme.Write(g, row.Preview, Theme.Font(S(14)), new Rectangle(left, r.Y + S(39), right - left, S(22)), color);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Dragging) return;
        var over = HitTest(e.Location);
        Cursor = over >= 0 ? Cursors.Hand : Cursors.Default;
        if (over != _over) { _over = over; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { _over = -1; base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (ScrollMouseDown(e)) return;
        Focus();
        var hit = HitTest(e.Location);
        if (hit < 0) return;
        _cursor = _rows[hit].Id;
        if (e.Button == MouseButtons.Right) MenuRequested?.Invoke(_cursor!, e.Location);
        else if (e.Button == MouseButtons.Left) Opened?.Invoke(_cursor!);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _cursor ??= OpenId ?? _rows.Find(r => r.Id is not null)?.Id; Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var index = _rows.FindIndex(r => r.Id is not null && r.Id == _cursor);
        switch (e.KeyCode)
        {
            case Keys.Up or Keys.Down:
                var step = e.KeyCode == Keys.Up ? -1 : 1;
                for (var i = index + step; i >= 0 && i < _rows.Count; i += step)
                {
                    if (_rows[i].Id is not { } id) continue;
                    _cursor = id;
                    Reveal(Place(i).Y + Offset, HeightOf(_rows[i]));
                    Invalidate();
                    break;
                }
                e.Handled = true;
                break;
            case Keys.Enter when index >= 0:
                e.Handled = e.SuppressKeyPress = true;
                Opened?.Invoke(_cursor!);
                break;
            case Keys.Apps when index >= 0:
                e.Handled = true;
                MenuRequested?.Invoke(_cursor!, new Point(S(80), Place(index).Y + S(40)));
                break;
        }
        base.OnKeyDown(e);
    }
}
