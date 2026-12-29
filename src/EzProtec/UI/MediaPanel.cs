using System.Drawing.Drawing2D;

namespace EzProtec.UI;

/// <summary>Painel de emojis, GIFs e figurinhas, aberto acima da caixa de mensagem.</summary>
internal sealed class MediaPanel : Control, IThemed
{
    private readonly Shelf _shelf;
    private readonly Chips _tabs = new("Emojis", "GIFs", "Figurinhas") { AccessibleName = "Emojis, GIFs ou figurinhas" };
    private readonly PillButton _add = new() { Text = "Adicionar", Primary = true };
    private readonly MediaGrid _grid;
    private readonly EmojiPicker _emojis;

    public event Action<byte[], bool>? Chosen;
    public event Action<string>? EmojiChosen;
    public event Action? Closed;

    private bool Emojis => _tabs.Current == 0;
    private bool Stickers => _tabs.Current == 2;

    public MediaPanel(Shelf shelf)
    {
        _shelf = shelf;
        _grid = new MediaGrid(shelf);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = "Emojis, GIFs e figurinhas";
        _emojis = new EmojiPicker(shelf);
        _emojis.Chosen += emoji => EmojiChosen?.Invoke(emoji);
        _emojis.Closed += () => Closed?.Invoke();
        _add.Visible = _grid.Visible = false; // abre nos emojis
        _tabs.Changed += Open;
        _add.Click += (_, _) => Pick();
        _grid.Chosen += piece =>
        {
            if (_shelf.Read(piece) is not { } data) { Dialogs.Notice(this, "Não foi possível abrir este arquivo."); return; }
            _shelf.Used(piece);
            Chosen?.Invoke(data, piece.Sticker);
        };
        _grid.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Closed?.Invoke(); } };
        _shelf.Changed += Reload;
        Controls.AddRange([_tabs, _add, _grid, _emojis]);
        ApplyTheme();
    }

    public void ApplyTheme() => BackColor = _grid.BackColor = Theme.Composer;

    private void Reload() { if (Visible && !Emojis) _grid.Show(Stickers); }

    private void Open()
    {
        _emojis.Visible = Emojis;
        _add.Visible = _grid.Visible = !Emojis;
        if (Emojis) { _grid.Release(); _emojis.Open(); }
        else { _grid.Show(Stickers); _grid.Focus(); }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) Open();
        else _grid.Release();
    }

    private void Pick()
    {
        var sticker = Stickers;
        using var dialog = new OpenFileDialog
        {
            Title = sticker ? "EzProtec - Adicionar figurinhas" : "EzProtec - Adicionar GIFs", Multiselect = true,
            Filter = sticker ? "Imagens|*.png;*.webp;*.gif;*.jpg;*.jpeg;*.bmp" : "GIFs|*.gif",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var failed = new List<string>();
        foreach (var path in dialog.FileNames)
            if (_shelf.AddFile(path, sticker) is { } error) failed.Add($"{Path.GetFileName(path)}: {error}");
        if (failed.Count > 0)
            Dialogs.Notice(this, "Não foi possível adicionar:\n\n" + string.Join("\n", failed.Take(6)) + (failed.Count > 6 ? $"\ne mais {failed.Count - 6}" : ""));
        if (!IsDisposed && Visible) _grid.Focus();
    }

    private int S(int value) => LogicalToDeviceUnits(value);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_grid is null || Width < 60 || Height < 60) return;
        _add.Font = Theme.Font(S(13), true);
        var width = _add.GetPreferredSize(Size.Empty).Width;
        _add.SetBounds(Width - S(12) - width, S(10), width, S(34));
        _tabs.SetBounds(S(12), S(11), Math.Max(10, _add.Left - S(20)), S(32));
        _grid.SetBounds(S(8), S(54), Width - S(16), Height - S(62));
        _emojis.SetBounds(S(8), S(50), Width - S(16), Height - S(58));
        Region?.Dispose();
        using var path = Theme.Rounded(new RectangleF(0, 0, Width, Height), S(14));
        Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), S(14));
        using var pen = new Pen(Theme.Mix(Theme.Line, Theme.Muted, 0.3), 1.5f);
        e.Graphics.DrawPath(pen, path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _shelf.Changed -= Reload;
        base.Dispose(disposing);
    }
}

/// <summary>A grade de miniaturas. Só abre o que está à vista.</summary>
internal sealed class MediaGrid : ScrollView
{
    private readonly Shelf _shelf;
    private readonly MotionPlayer _player;
    private readonly Dictionary<string, Bitmap?> _thumbs = [];
    private List<Shelf.Piece> _pieces = [];
    private bool _stickers;
    private int _over = -1, _cursor = -1;

    public event Action<Shelf.Piece>? Chosen;

    public MediaGrid(Shelf shelf)
    {
        _shelf = shelf;
        _player = new MotionPlayer(this);
        AccessibleName = "Miniaturas";
    }

    public int Count => _pieces.Count;

    public void Show(bool stickers)
    {
        if (stickers != _stickers) { Release(); ScrollTo(0); }
        _stickers = stickers;
        _pieces = _shelf.List(stickers);
        _over = _cursor = -1;
        Arrange();
    }

    /// <summary>Solta as miniaturas da memória enquanto o painel está fechado.</summary>
    public void Release()
    {
        _player.Clear();
        foreach (var thumb in _thumbs.Values) thumb?.Dispose();
        _thumbs.Clear();
    }

    private int Columns => Math.Max(2, Width / S(_stickers ? 96 : 130));
    private int Gap => S(6);
    private int CellWidth => (Width - S(10) - Gap * (Columns - 1)) / Columns;
    private int CellHeight => _stickers ? CellWidth : CellWidth * 3 / 4;

    private Rectangle Cell(int i) => new(i % Columns * (CellWidth + Gap), i / Columns * (CellHeight + Gap) - Offset, CellWidth, CellHeight);

    private void Arrange()
    {
        if (Width < 50) return;
        SetContentHeight((_pieces.Count + Columns - 1) / Columns * (CellHeight + Gap));
    }

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Arrange(); }

    protected override void PaintContent(Graphics g)
    {
        g.Clear(BackColor);
        if (_pieces.Count == 0)
        {
            var box = new Rectangle(S(20), Height / 2 - S(60), Width - S(40), S(130));
            Theme.Glyph(g, Theme.Icons.Sticker, new RectangleF(box.X, box.Y - S(10), box.Width, S(40)), S(32), Theme.Muted);
            TextRenderer.DrawText(g, _stickers ? "Nenhuma figurinha ainda.\nClique em Adicionar e escolha uma imagem, ou clique com o botão direito em uma imagem da conversa."
                : "Nenhum GIF ainda.\nClique em Adicionar e escolha arquivos .gif, ou clique com o botão direito em um GIF da conversa.",
                Theme.Font(S(14)), new Rectangle(box.X, box.Y + S(40), box.Width, box.Height - S(40)), Theme.Muted,
                TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            return;
        }
        _player.Begin();
        for (var i = 0; i < _pieces.Count; i++)
        {
            var cell = Cell(i);
            if (cell.Bottom < 0) continue;
            if (cell.Y > Height) break;
            PaintPiece(g, i, cell);
        }
        _player.End();
    }

    private void PaintPiece(Graphics g, int i, Rectangle cell)
    {
        var piece = _pieces[i];
        if (!_thumbs.TryGetValue(piece.Path, out var thumb))
            _thumbs[piece.Path] = thumb = _shelf.Read(piece) is { } data
                ? Pictures.Decode(new MemoryStream(data, 0, data.Length, false, true), new Size(S(200), S(200)), transparent: true) : null;
        var hot = i == _over || i == _cursor && Focused;
        if (_stickers && hot) Theme.Fill(g, cell, S(8), Theme.Mix(BackColor, Theme.Text, 0.08));
        var image = _player.Frame(piece.Path, cell, () => _shelf.Read(piece) is { } data ? Motion.Open(data) : null) ?? thumb;
        if (image is null) { Theme.Glyph(g, Theme.Icons.Warning, cell, S(20), Theme.Muted); return; }
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        if (_stickers) g.DrawImage(image, Fit(image.Size, Rectangle.Inflate(cell, -S(6), -S(6)), false));
        else
        {
            using (var clip = Theme.Rounded(cell, S(8))) g.SetClip(clip, CombineMode.Intersect);
            g.FillRectangle(Brushes.White, cell);
            g.DrawImage(image, Fit(image.Size, cell, true));
        }
        g.Restore(state);
        if (_stickers || !hot) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.Rounded(RectangleF.Inflate(cell, -1, -1), S(8));
        using var pen = new Pen(Theme.Accent, S(3));
        g.DrawPath(pen, path);
    }

    private static Rectangle Fit(Size image, Rectangle box, bool cover)
    {
        double x = (double)box.Width / image.Width, y = (double)box.Height / image.Height;
        var scale = cover ? Math.Max(x, y) : Math.Min(x, y);
        int w = Math.Max(1, (int)Math.Round(image.Width * scale)), h = Math.Max(1, (int)Math.Round(image.Height * scale));
        return new Rectangle(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }

    private int HitTest(Point p)
    {
        for (var i = 0; i < _pieces.Count; i++) if (Cell(i).Contains(p)) return i;
        return -1;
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
        Focus();
        if (ScrollMouseDown(e) || HitTest(e.Location) is not (>= 0 and var hit)) return;
        var piece = _pieces[hit];
        if (e.Button == MouseButtons.Left) Chosen?.Invoke(piece);
        else if (e.Button == MouseButtons.Right) ShowMenu(piece, e.Location);
    }

    private void ShowMenu(Shelf.Piece piece, Point at)
    {
        var menu = Theme.Menu();
        menu.Items.Add("Enviar", null, (_, _) => Chosen?.Invoke(piece));
        menu.Items.Add(new ToolStripMenuItem(piece.Sticker ? "Remover das minhas figurinhas" : "Remover dos meus GIFs", null, (_, _) =>
        {
            try { _shelf.Remove(piece); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Dialogs.Notice(this, "Não foi possível remover.\n\n" + e.Message); }
        }) { Tag = "perigo" });
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(this, at);
    }

    protected override bool IsInputKey(Keys key) => key is Keys.Left or Keys.Right || base.IsInputKey(key);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = e.KeyCode switch { Keys.Left => -1, Keys.Right => 1, Keys.Up => -Columns, Keys.Down => Columns, _ => 0 };
        if (step != 0 && _pieces.Count > 0)
        {
            e.Handled = true;
            _cursor = _cursor < 0 ? 0 : Math.Clamp(_cursor + step, 0, _pieces.Count - 1);
            Reveal(Cell(_cursor).Y + Offset, CellHeight);
            Invalidate();
        }
        else if (e.KeyCode == Keys.Enter && _cursor >= 0 && _cursor < _pieces.Count) { e.Handled = true; Chosen?.Invoke(_pieces[_cursor]); }
        base.OnKeyDown(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Release(); _player.Dispose(); }
        base.Dispose(disposing);
    }
}
