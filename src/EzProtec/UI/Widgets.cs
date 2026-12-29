using System.Drawing.Drawing2D;

namespace EzProtec.UI;

/// <summary>Botão só com ícone, redondo ao passar o mouse.</summary>
internal sealed class IconButton : Button
{
    private readonly string _glyph;
    private bool _over;

    /// <summary>Círculo verde, como o de enviar.</summary>
    public bool Filled;
    public bool Checked;
    /// <summary>Ponto que chama a atenção: algo espera resposta.</summary>
    public bool Dot;
    /// <summary>Cor sob o botão, quando não é a do controle que o contém.</summary>
    public Func<Color>? Under;

    public IconButton(string glyph, string name)
    {
        _glyph = glyph;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = name;
        Theme.Tip(this, name);
        Cursor = Cursors.Hand;
        MouseEnter += (_, _) => { _over = true; Invalidate(); };
        MouseLeave += (_, _) => { _over = false; Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var under = Under?.Invoke() ?? Parent?.BackColor ?? Theme.Surface;
        g.Clear(under);
        var size = Math.Min(Width, Height) - 2;
        var circle = new RectangleF((Width - size) / 2f, (Height - size) / 2f, size, size);
        var color = Theme.Text;
        if (Filled)
        {
            Theme.Fill(g, circle, size, Enabled ? Theme.Accent : Theme.Mix(under, Theme.Muted, 0.25));
            color = Theme.OnAccent;
        }
        else if (_over || Checked) Theme.Fill(g, circle, size, Theme.Mix(under, Theme.Text, Checked ? 0.1 : 0.06));
        if (!Enabled && !Filled) color = Theme.Mix(under, Theme.Muted, 0.5);
        Theme.Glyph(g, _glyph, circle, size * (Filled ? 0.42f : 0.48f), color);
        if (Dot) Theme.Fill(g, new RectangleF(circle.Right - size * 0.34f, circle.Y + size * 0.1f, size * 0.24f, size * 0.24f), size, Theme.Accent);
        if (!Focused || !ShowFocusCues) return;
        using var pen = new Pen(Theme.Accent, 2);
        circle.Inflate(-1, -1);
        g.DrawEllipse(pen, circle);
    }
}

/// <summary>Botão de texto arredondado, usado nos diálogos.</summary>
internal sealed class PillButton : Button
{
    private bool _over;
    /// <summary>Verde, para a ação principal; senão, só o contorno.</summary>
    public bool Primary;
    /// <summary>Tecla do teclado do PIN: fundo cinza, sem contorno.</summary>
    public bool Key;
    /// <summary>Cor sob o botão, quando não é a do controle que o contém.</summary>
    public Func<Color>? Under;

    public PillButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        MouseEnter += (_, _) => { _over = true; Invalidate(); };
        MouseLeave += (_, _) => { _over = false; Invalidate(); };
    }

    public override Size GetPreferredSize(Size proposed)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(Math.Max(MinimumSize.Width, text.Width + LogicalToDeviceUnits(36)), Math.Max(MinimumSize.Height, LogicalToDeviceUnits(36)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var under = Under?.Invoke() ?? Parent?.BackColor ?? Theme.Surface;
        g.Clear(under);
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        var radius = Key ? LogicalToDeviceUnits(16) : Height / 2f;
        var back = Primary ? Theme.Accent : Key ? Theme.Field : under;
        if (!Enabled) back = Theme.Mix(under, back, 0.4);
        else if (_over) back = Theme.Mix(back, Primary ? Color.Black : Theme.Text, 0.08);
        Theme.Fill(g, r, radius, back);
        if (!Primary && !Key || Focused && ShowFocusCues)
        {
            using var path = Theme.Rounded(r, radius);
            using var pen = new Pen(Focused && ShowFocusCues ? Theme.Text : Theme.Mix(under, Theme.Muted, 0.45));
            g.DrawPath(pen, path);
        }
        var color = Primary ? Theme.OnAccent : Key ? Theme.Text : Theme.Accent;
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? color : Theme.Mix(back, color, 0.5),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.HidePrefix);
    }
}

/// <summary>Caixa de busca arredondada, com a lupa.</summary>
internal sealed class SearchBox : Control, IThemed
{
    public readonly TextBox Box;

    public SearchBox(string hint = "Pesquisar uma conversa")
    {
        Box = new HintBox(hint) { BorderStyle = BorderStyle.None, AccessibleName = hint, MaxLength = 40 };
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Controls.Add(Box);
        Click += (_, _) => Box.Focus();
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Box.Clear(); } };
        ApplyTheme();
    }

    public void ApplyTheme() { Box.BackColor = Theme.Field; Box.ForeColor = Theme.Text; }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Box.Font = Theme.Font(LogicalToDeviceUnits(15));
        var x = LogicalToDeviceUnits(42);
        Box.SetBounds(x, (Height - Box.PreferredHeight) / 2, Math.Max(10, Width - x - LogicalToDeviceUnits(14)), Box.PreferredHeight);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Surface);
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        Theme.Fill(e.Graphics, r, Height, Theme.Field);
        if (Box.Focused)
        {
            using var path = Theme.Rounded(r, Height);
            using var pen = new Pen(Theme.Accent, 2);
            e.Graphics.DrawPath(pen, path);
        }
        Theme.Glyph(e.Graphics, Theme.Icons.Search, new RectangleF(LogicalToDeviceUnits(8), 0, LogicalToDeviceUnits(30), Height), LogicalToDeviceUnits(15), Theme.Muted);
    }
}

/// <summary>Filtros da lista de conversas.</summary>
internal sealed class Chips : Control
{
    private readonly string[] _names;
    private readonly Rectangle[] _boxes;
    private int _over = -1;
    public int Current;
    public event Action? Changed;

    public Chips(params string[] names)
    {
        _names = names;
        _boxes = new Rectangle[names.Length];
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        var font = Theme.Font(LogicalToDeviceUnits(14));
        var x = 0;
        for (var i = 0; i < _names.Length; i++)
        {
            var width = Theme.Width(g, _names[i], font) + LogicalToDeviceUnits(24);
            var box = _boxes[i] = new Rectangle(x, 0, width, Height);
            var r = new RectangleF(box.X + 1, 1, width - 2, Height - 3);
            Theme.Fill(g, r, Height, i == Current ? Theme.AccentSoft : i == _over ? Theme.Hover : Theme.Surface);
            using (var path = Theme.Rounded(r, Height))
            using (var pen = new Pen(i == Current ? Theme.Mix(Theme.AccentSoft, Theme.Accent, 0.4) : Theme.Line)) g.DrawPath(pen, path);
            Theme.Write(g, _names[i], font, box, i == Current ? Theme.OnAccentSoft : Theme.Muted, TextFormatFlags.HorizontalCenter);
            x += width + LogicalToDeviceUnits(8);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var over = Array.FindIndex(_boxes, b => b.Contains(e.Location));
        Cursor = over >= 0 ? Cursors.Hand : Cursors.Default;
        if (over != _over) { _over = over; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = -1; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var hit = Array.FindIndex(_boxes, b => b.Contains(e.Location));
        if (hit < 0 || hit == Current) return;
        Current = hit;
        Invalidate();
        Changed?.Invoke();
    }
}

/// <summary>Área desenhada por nós, com barra de rolagem fina.</summary>
internal abstract class ScrollView : Control
{
    private int _offset, _content;
    private int? _dragFrom;
    private int _dragOffset, _wheel;
    private bool _over;

    protected ScrollView() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
        | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);

    protected int S(int value) => LogicalToDeviceUnits(value);

    private int MaxOffset => Math.Max(0, _content - Height);
    protected int Offset => _offset;
    protected bool AtBottom => _offset >= MaxOffset - S(30);
    /// <summary>Estava no fim depois da última rolagem; continua valendo enquanto a altura muda.</summary>
    protected bool Pinned { get; private set; } = true;

    protected void SetContentHeight(int height) { _content = height; ScrollTo(_offset); }
    protected void ScrollToEnd() => ScrollTo(int.MaxValue);

    protected void ScrollTo(int offset)
    {
        offset = Math.Clamp(offset, 0, MaxOffset);
        if (offset != _offset) { _offset = offset; OnScrolled(); }
        Pinned = AtBottom;
        Invalidate();
    }

    protected void Reveal(int top, int height)
    {
        if (top < _offset) ScrollTo(top);
        else if (top + height > _offset + Height) ScrollTo(top + height - Height);
    }

    protected virtual void OnScrolled() { }

    private Rectangle Thumb
    {
        get
        {
            if (MaxOffset == 0 || Height == 0) return Rectangle.Empty;
            var size = Math.Max(S(30), (int)((long)Height * Height / _content));
            return new Rectangle(Width - S(8), (int)((long)(Height - size) * _offset / MaxOffset), S(6), size);
        }
    }

    protected abstract void PaintContent(Graphics g);

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintContent(e.Graphics);
        if (Thumb is { IsEmpty: false } thumb && (_over || _dragFrom is not null))
            Theme.Fill(e.Graphics, thumb, S(3), Color.FromArgb(_dragFrom is null ? 90 : 150, Theme.Muted));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _wheel += e.Delta;
        var step = _wheel * S(90) / 120;
        if (step == 0) return;
        _wheel = 0;
        ScrollTo(_offset - step);
    }

    /// <returns>True se o clique foi na barra de rolagem.</returns>
    protected bool ScrollMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || Thumb.IsEmpty || e.X < Width - S(12)) return false;
        if (!Thumb.Contains(Thumb.X, e.Y)) ScrollTo(_offset + (e.Y < Thumb.Y ? -Height : Height));
        _dragFrom = e.Y;
        _dragOffset = _offset;
        return true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom is { } from) ScrollTo(_dragOffset + (int)((long)(e.Y - from) * MaxOffset / Math.Max(1, Height - Thumb.Height)));
    }

    protected bool Dragging => _dragFrom is not null;

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _dragFrom = null; Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _over = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = false; Invalidate(); }

    protected override bool IsInputKey(Keys key) => key is Keys.Up or Keys.Down or Keys.Enter || base.IsInputKey(key);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        switch (e.KeyCode)
        {
            case Keys.Up: ScrollTo(_offset - S(40)); break;
            case Keys.Down: ScrollTo(_offset + S(40)); break;
            case Keys.PageUp: ScrollTo(_offset - Height); break;
            case Keys.PageDown: ScrollTo(_offset + Height); break;
            case Keys.Home: ScrollTo(0); break;
            case Keys.End: ScrollToEnd(); break;
        }
    }
}

/// <summary>Caixa de texto que mostra a dica enquanto está vazia, mesmo com o cursor nela, e os emojis em cores.</summary>
internal sealed class HintBox(string hint) : TextBox
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool HideCaret(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowCaret(nint window);

    private bool _emojis;

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        var had = _emojis;
        _emojis = EmojiText.Has(Text);
        if (TextLength <= 1 || had || _emojis) Invalidate();
    }

    // Ao mudar a seleção, o Windows redesenha o trecho sem avisar.
    private void Repaint() { if (_emojis) Invalidate(); }
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); Repaint(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Repaint(); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (e.Button != MouseButtons.None) Repaint(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Repaint(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Repaint(); }

    /// <summary>Cobre cada emoji de uma cor só, desenhado pela caixa, com o colorido.</summary>
    private void PaintEmojis(Graphics g)
    {
        var text = Text;
        var size = Math.Min(EmojiText.SizeFor(Font), Font.Height);
        var at = 0;
        foreach (var (part, emoji) in EmojiText.Split(text))
        {
            var start = at;
            at += part.Length;
            if (!emoji) continue;
            var from = GetPositionFromCharIndex(start);
            if (from.Y + Font.Height < 0) continue;
            if (from.Y > Height) return;
            var to = at < text.Length ? GetPositionFromCharIndex(at) : Point.Empty;
            var width = to.Y == from.Y && to.X > from.X ? to.X - from.X : EmojiText.TextWidth(g, part, Font);
            var selected = Focused && start >= SelectionStart && start < SelectionStart + SelectionLength;
            using (var back = new SolidBrush(selected ? SystemColors.Highlight : BackColor)) g.FillRectangle(back, from.X, from.Y, width, Font.Height);
            var side = Math.Min(size, width);
            EmojiText.DrawEmoji(g, part, new Rectangle(from.X + (width - side) / 2, from.Y + (Font.Height - side) / 2, side, side), Font, ForeColor);
        }
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_PAINT = 0x0F, WM_PRINTCLIENT = 0x318;
        base.WndProc(ref m);
        if (m.Msg is not (WM_PAINT or WM_PRINTCLIENT) || TextLength > 0 && !_emojis) return;
        using var g = m.Msg == WM_PAINT ? CreateGraphics() : Graphics.FromHdc(m.WParam);
        if (TextLength > 0)
        {
            var caret = m.Msg == WM_PAINT && Focused && HideCaret(Handle); // senão ficaria um risco onde ele estava
            PaintEmojis(g);
            if (caret) ShowCaret(Handle);
            return;
        }
        Theme.Write(g, hint, Font, new Rectangle(1, 0, Width - 1, Math.Min(Height, Font.Height + 2)), Theme.Muted);
    }
}
