using EzProtec.Core;
using EzProtec.UI.Uno;

namespace EzProtec.UI;

/// <summary>O histórico em balões. Só desenha o que está visível.</summary>
internal sealed class MessageView : ScrollView, IThemed
{
    private enum Kind { Day, Security, Note, Message }

    private sealed class Item
    {
        public Kind Kind;
        public string Text = "";
        public ChatMessage? Message;
        /// <summary>Nome a mostrar em cima, nas mensagens recebidas em grupo.</summary>
        public string? Who;
        /// <summary>Primeira de uma sequência da mesma pessoa: leva a ponta do balão.</summary>
        public bool First;
        public Bitmap? Picture;
        /// <summary>Aparece solta, sem balão.</summary>
        public bool Sticker;
        public string Time = "";
        // Medidas, refeitas quando a largura muda.
        public int MeasuredFor = -1, Top;
        public Size Size;
        public string Padded = "";
        /// <summary>Só nos textos com emojis, que têm desenho próprio.</summary>
        public EmojiLayout? Layout;
        public Rectangle TextBox; // dentro do balão
        /// <summary>Convite para o UNO: aparece no lugar do texto e acompanha a partida.</summary>
        public InviteCard? Card;
    }

    private const TextFormatFlags Wrap = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;

    private readonly Avatars _avatars;
    private readonly bool _group;
    private readonly List<Item> _items = [];
    private readonly TextBox _selector = new() { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, Visible = false, TabStop = false };
    private readonly MotionPlayer _player;
    private Item? _over;
    private bool _overSave, _overDown;

    public event Action<ChatMessage>? OpenPicture;
    public event Action<ChatMessage>? SaveFile;
    /// <summary>Guardar entre os GIFs (false) ou as figurinhas (true) do usuário.</summary>
    public event Action<ChatMessage, bool>? KeepPicture;
    /// <summary>Abre um GIF para animar, enquanto ele está à vista.</summary>
    public Func<ChatMessage, Motion?>? OpenMotion;
    public event Action? SecurityClicked;
    /// <summary>Como está a partida de um convite.</summary>
    public Func<ChatMessage, InviteCard>? ReadInvite;
    public event Action<string>? InviteClicked;

    public MessageView(Avatars avatars, bool group)
    {
        _avatars = avatars;
        _group = group;
        _player = new MotionPlayer(this);
        AccessibleName = "Mensagens";
        Controls.Add(_selector);
        _selector.LostFocus += (_, _) => _selector.Visible = false;
        _selector.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Focus(); } };
        // No lugar do menu do Windows, para seguir as cores do tema.
        var menu = Theme.Menu();
        menu.Items.Add("Copiar", null, (_, _) => _selector.Copy());
        _selector.ContextMenuStrip = menu;
    }

    public void ApplyTheme() { _selector.Visible = false; Invalidate(); }

    // ---------- Conteúdo ----------

    private bool _suspended;

    /// <summary>Enquanto o histórico é carregado, mede só no fim.</summary>
    public void SuspendArrange() => _suspended = true;
    public void ResumeArrange() { _suspended = false; Arrange(); ScrollToEnd(); }

    public void Clear()
    {
        _selector.Visible = false;
        _player.Clear();
        foreach (var item in _items) item.Picture?.Dispose();
        _items.Clear();
        _over = null;
        Arrange();
    }

    public void AddSecurity(string text) => Add(new Item { Kind = Kind.Security, Text = text });
    public void AddNote(string text) => Add(new Item { Kind = Kind.Note, Text = text });

    public void AddMessage(ChatMessage message, string? who, Bitmap? picture)
    {
        var time = DateTimeOffset.FromUnixTimeMilliseconds(message.Ts).LocalDateTime;
        var last = _items.FindLast(i => i.Kind is Kind.Message or Kind.Day);
        var lastDay = last?.Message is { } m ? DateTimeOffset.FromUnixTimeMilliseconds(m.Ts).LocalDateTime.Date : default;
        if (lastDay != time.Date) _items.Add(new Item { Kind = Kind.Day, Text = DayName(time.Date) });
        var previous = _items.Count > 0 ? _items[^1].Message : null;
        Add(new Item
        {
            Kind = Kind.Message, Message = message, Text = message.File is null ? message.Text.ReplaceLineEndings("\n") : "", Who = who, Picture = picture,
            Card = message.Uno is null ? null : ReadInvite?.Invoke(message),
            Sticker = picture is not null && Shelf.IsSticker(message.File!),
            Time = time.ToString("HH:mm"), First = previous is null || previous.Mine != message.Mine || previous.From != message.From,
        });
    }

    /// <summary>As partidas mudaram: refaz os convites.</summary>
    public void RefreshInvites()
    {
        var changed = false;
        foreach (var item in _items.Where(i => i.Card is not null))
        {
            var card = ReadInvite!(item.Message!);
            if (card with { Faces = item.Card!.Faces } == item.Card && card.Faces.SequenceEqual(item.Card.Faces)) continue;
            (item.Card, item.MeasuredFor, changed) = (card, -1, true);
        }
        if (!changed) return;
        var end = Pinned;
        Arrange();
        if (end) ScrollToEnd();
    }

    private static string DayName(DateTime day) => (DateTime.Today - day).Days switch
    {
        0 => "Hoje",
        1 => "Ontem",
        > 1 and < 7 => System.Globalization.CultureInfo.GetCultureInfo("pt-BR").DateTimeFormat.GetDayName(day.DayOfWeek),
        _ => day.ToString("dd/MM/yyyy"),
    };

    private void Add(Item item)
    {
        _items.Add(item);
        Arrange();
        if (!_suspended) ScrollToEnd();
    }

    // ---------- Medidas ----------

    private int Side => Math.Clamp(Width * 6 / 100, S(14), S(63)) + (_group ? S(18) : 0);
    private int FaceSize => S(28);
    private Font TextFont => Theme.Font(S(15));
    private Font SmallFont => Theme.Font(S(11));

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        _selector.Visible = false;
        var end = Pinned;
        Arrange();
        if (end) ScrollToEnd();
    }

    private void Arrange()
    {
        if (Width < 50 || _suspended) return;
        using var g = CreateGraphics();
        var y = S(14);
        foreach (var item in _items)
        {
            if (item.MeasuredFor != Width) { Measure(g, item); item.MeasuredFor = Width; }
            y += item.Kind == Kind.Message ? item.First ? S(10) : S(2) : S(10);
            item.Top = y;
            y += item.Size.Height;
        }
        SetContentHeight(y + S(12));
    }

    private void Measure(Graphics g, Item item)
    {
        if (item.Kind != Kind.Message)
        {
            var font = Theme.Font(S(item.Kind == Kind.Day ? 13 : 12));
            var size = TextRenderer.MeasureText(g, item.Text, font, new Size(Math.Min(Width - S(70), S(520)), int.MaxValue), Wrap);
            item.Size = new Size(size.Width + S(26), size.Height + S(12));
            return;
        }
        var message = item.Message!;
        var max = Math.Min(Width - Side * 2, Width * (Width < S(560) ? 84 : 65) / 100);
        var stamp = Theme.Width(g, item.Time, SmallFont) + (message.Mine ? S(22) : 0) + S(10);
        int padX = S(10), padY = S(6), name = item.Who is not null && item.First ? S(21) : 0;
        if (item.Card is { } card)
        {
            var width = Math.Min(max, S(300));
            item.TextBox = new Rectangle(padX, padY + name, width - padX * 2, S(50) + (card.Faces.Length > 0 ? S(56) : 0) + (card.Button is null ? 0 : S(44)));
            item.Size = new Size(width, item.TextBox.Bottom + S(20));
        }
        else if (item.Sticker)
        {
            var side = Math.Min(max, S(170));
            var scale = Math.Min((double)side / item.Picture!.Width, (double)side / item.Picture.Height);
            var size = new Size(Math.Max(1, (int)(item.Picture.Width * scale)), Math.Max(1, (int)(item.Picture.Height * scale)));
            item.Size = new Size(Math.Max(size.Width, stamp + S(12)), name + size.Height + S(24));
            item.TextBox = new Rectangle(message.Mine ? item.Size.Width - size.Width : 0, name, size.Width, size.Height);
        }
        else if (item.Picture is { } picture)
        {
            var scale = Math.Min(1.0, Math.Min((double)Math.Min(max - S(8), S(330)) / picture.Width, (double)S(330) / picture.Height));
            var size = new Size(Math.Max(S(120), (int)(picture.Width * scale)), Math.Max(S(60), (int)(picture.Height * scale)));
            item.TextBox = new Rectangle(S(4), S(4) + name, size.Width, size.Height);
            item.Size = new Size(size.Width + S(8), size.Height + S(8) + name);
        }
        else if (message.File is not null)
        {
            var width = Math.Min(max, S(330));
            item.TextBox = new Rectangle(S(4), S(4) + name, width - S(8), S(58));
            item.Size = new Size(width, name + S(4) + S(58) + S(22));
        }
        else if (EmojiText.Has(item.Text))
        {
            // Até três emojis sozinhos aparecem grandes, com a hora embaixo.
            var alone = EmojiText.CountAlone(item.Text);
            var emoji = alone switch { 1 => S(52), 2 => S(42), 3 => S(34), _ => EmojiText.SizeFor(TextFont) };
            var room = max - padX * 2;
            var layout = item.Layout = new EmojiLayout(g, item.Text, TextFont, room, emoji);
            var beside = alone is 0 or > 3 && layout.LastWidth + stamp <= room;
            var size = new Size(Math.Max(layout.Width, beside ? layout.LastWidth + stamp : stamp), layout.Height + (beside ? 0 : S(17)));
            if (name > 0) size.Width = Math.Max(size.Width, Math.Min(room, Theme.Width(g, item.Who!, Theme.Font(S(13), true))));
            item.TextBox = new Rectangle(padX, padY + name, size.Width + 1, layout.Height);
            item.Size = new Size(size.Width + padX * 2, size.Height + padY * 2 + name + S(1));
        }
        else
        {
            // Espaços que não quebram reservam o lugar da hora no fim da última linha; se não couber, viram outra linha.
            var space = Math.Max(1, Theme.Width(g, new string('\u00A0', 10), TextFont));
            item.Padded = item.Text + " " + new string('\u00A0', stamp * 10 / space + 1);
            var size = TextRenderer.MeasureText(g, item.Padded, TextFont, new Size(max - padX * 2, int.MaxValue), Wrap);
            if (name > 0) size.Width = Math.Max(size.Width, Math.Min(max - padX * 2, Theme.Width(g, item.Who!, Theme.Font(S(13), true))));
            item.TextBox = new Rectangle(padX, padY + name, size.Width + 1, size.Height);
            item.Size = new Size(size.Width + padX * 2, size.Height + padY * 2 + name + S(1));
        }
    }

    /// <summary>Lugar do item na tela.</summary>
    private Rectangle Place(Item item)
    {
        var x = item.Kind != Kind.Message ? (Width - item.Size.Width) / 2 : item.Message!.Mine ? Width - Side - item.Size.Width : Side;
        return new Rectangle(x, item.Top - Offset, item.Size.Width, item.Size.Height);
    }

    private static Rectangle Inside(Rectangle bubble, Rectangle part) => new(bubble.X + part.X, bubble.Y + part.Y, part.Width, part.Height);

    private Rectangle SaveButton(Item item, Rectangle bubble)
    {
        var box = Inside(bubble, item.TextBox);
        return item.Picture is not null ? new Rectangle(box.Right - S(40), box.Y + S(8), S(32), S(32))
            : new Rectangle(box.Right - S(42), box.Y + (box.Height - S(32)) / 2, S(32), S(32));
    }

    private Rectangle DownButton => new(Width - S(58), Height - S(54), S(42), S(42));

    // ---------- Desenho ----------

    protected override void PaintContent(Graphics g)
    {
        Theme.PaintWall(g, ClientRectangle, Top, S(280));
        _player.Begin();
        foreach (var item in _items)
        {
            // Abrir um WebP pode fazer o Windows redesenhar no meio do carregamento, antes de os balões serem medidos.
            if (item.MeasuredFor < 0) continue;
            var r = Place(item);
            if (r.Bottom < 0) continue;
            if (r.Y > Height) break;
            if (item.Kind == Kind.Message) PaintBubble(g, item, r);
            else
            {
                var security = item.Kind == Kind.Security;
                Theme.Fill(g, r, S(8), security ? Theme.Notice : Theme.BubbleIn);
                TextRenderer.DrawText(g, item.Text, Theme.Font(S(item.Kind == Kind.Day ? 13 : 12)), Rectangle.Inflate(r, -S(12), -S(6)),
                    security ? Theme.OnNotice : Theme.Muted, Wrap | (item.Kind == Kind.Note ? 0 : TextFormatFlags.HorizontalCenter));
            }
        }
        _player.End();
        if (AtBottom) return;
        var down = DownButton;
        Theme.Fill(g, new RectangleF(down.X, down.Y + 1, down.Width, down.Height), down.Width, Color.FromArgb(40, 0, 0, 0));
        Theme.Fill(g, down, down.Width, _overDown ? Theme.Hover : Theme.BubbleIn);
        Theme.Glyph(g, Theme.Icons.Down, down, S(15), Theme.Muted);
    }

    private void PaintBubble(Graphics g, Item item, Rectangle r)
    {
        var message = item.Message!;
        if (item.Sticker) { PaintSticker(g, item, r); return; }
        var color = message.Mine ? Theme.BubbleOut : Theme.BubbleIn;
        Theme.Fill(g, new RectangleF(r.X, r.Y + 1, r.Width, r.Height), S(8), Color.FromArgb(Theme.Dark ? 60 : 28, 0, 0, 0));
        Theme.Fill(g, r, S(8), color);
        if (item.First)
        {
            using var brush = new SolidBrush(color);
            var x = message.Mine ? r.Right : r.X;
            var way = message.Mine ? 1 : -1;
            g.FillPolygon(brush, (PointF[])[new(x - way * S(10), r.Y), new(x + way * S(7), r.Y), new(x + way * S(7), r.Y + S(1)), new(x - way * S(1), r.Y + S(11)), new(x - way * S(10), r.Y + S(11))]);
        }
        PaintSender(g, item, r);

        var box = Inside(r, item.TextBox);
        var stampColor = message.Mine ? Theme.Mix(color, Theme.Text, 0.6) : Theme.Muted;
        if (item.Picture is { } picture)
        {
            var state = g.Save();
            using (var clip = Theme.Rounded(box, S(6))) g.SetClip(clip, System.Drawing.Drawing2D.CombineMode.Intersect);
            using (var back = new SolidBrush(Theme.Mix(color, Theme.Text, 0.08))) g.FillRectangle(back, box);
            var scale = Math.Min((double)box.Width / picture.Width, (double)box.Height / picture.Height);
            int w = (int)Math.Round(picture.Width * scale), h = (int)Math.Round(picture.Height * scale);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            var place = new Rectangle(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
            if (Frame(item, box) is { } frame)
            {
                g.FillRectangle(Brushes.White, place); // a imagem parada também tem fundo branco
                g.DrawImage(frame, place);
            }
            else g.DrawImage(picture, place);
            var shade = new Rectangle(box.X, box.Bottom - S(36), box.Width, S(37));
            using (var fade = new System.Drawing.Drawing2D.LinearGradientBrush(shade, Color.Transparent, Color.FromArgb(130, 0, 0, 0), 90f))
                g.FillRectangle(fade, shade.X, shade.Y + 1, shade.Width, shade.Height - 1);
            g.Restore(state);
            stampColor = Color.White;
            if (_over == item) PaintSave(g, SaveButton(item, r), Color.FromArgb(_overSave ? 200 : 130, 0, 0, 0), Color.White);
        }
        else if (message.File is { } file)
        {
            Theme.Fill(g, box, S(6), Theme.Mix(color, Theme.Text, _over == item ? 0.09 : 0.05));
            var icon = new RectangleF(box.X + S(12), box.Y + S(11), S(30), S(36));
            Theme.Fill(g, icon, S(4), Theme.ColorOf(Path.GetExtension(file.Name).ToLowerInvariant()));
            var extension = Path.GetExtension(file.Name).TrimStart('.').ToUpperInvariant();
            if (extension.Length is 0 or > 4) Theme.Glyph(g, Theme.Icons.File, icon, S(16), Theme.Surface);
            else Theme.Write(g, extension, Theme.Font(S(10), true), Rectangle.Round(icon), Theme.Surface, TextFormatFlags.HorizontalCenter);
            var left = box.X + S(54);
            var width = box.Right - S(48) - left;
            Theme.Write(g, file.Name, Theme.Font(S(14)), new Rectangle(left, box.Y + S(9), width, S(21)), Theme.Text);
            Theme.Write(g, ChatPane.SizeText(file.Size), Theme.Font(S(12)), new Rectangle(left, box.Y + S(30), width, S(18)), stampColor);
            PaintSave(g, SaveButton(item, r), Theme.Mix(color, Theme.Text, _overSave && _over == item ? 0.2 : 0.1), Theme.Text);
        }
        else if (item.Card is { } card) PaintInvite(g, item, card, box, color, stampColor);
        else if (item.Layout is { } layout) layout.Draw(g, box.Location, TextFont, Theme.Text);
        else TextRenderer.DrawText(g, item.Padded, TextFont, box, Theme.Text, Wrap);

        // Hora e recebimento, no canto.
        var right = r.Right - S(item.Picture is null ? 9 : 12);
        var line = r.Bottom - S(item.Picture is null ? 20 : 25);
        if (message.Mine)
        {
            Theme.Ticks(g, new RectangleF(right - S(17), line + S(2), S(13), S(13)), message.Delivered, stampColor);
            right -= S(21);
        }
        Theme.Write(g, item.Time, SmallFont, new Rectangle(right - S(60), line, S(60), S(17)), stampColor, TextFormatFlags.Right);
    }

    private Rectangle InviteButton(Item item, Rectangle bubble) => item.Card?.Button is null ? Rectangle.Empty
        : Inside(bubble, item.TextBox) is var box ? new Rectangle(box.X, box.Bottom - S(38), box.Width, S(36)) : default;

    private void PaintInvite(Graphics g, Item item, InviteCard card, Rectangle box, Color back, Color muted)
    {
        UnoArt.Draw(g, new RectangleF(box.X + S(2), box.Y + S(3), S(28), S(42)), null);
        var text = new Rectangle(box.X + S(42), box.Y + S(3), box.Width - S(42), S(22));
        Theme.Write(g, card.Title, Theme.Font(S(15), true), text, Theme.Text);
        Theme.Write(g, card.Status, Theme.Font(S(13)), text with { Y = text.Bottom, Height = S(19) }, muted);
        if (card.Faces.Length > 0)
        {
            var size = S(28);
            var step = Math.Min(size + S(4), (box.Width - size) / Math.Max(1, card.Faces.Length - 1));
            for (var i = 0; i < card.Faces.Length; i++) _avatars.Draw(g, card.Faces[i], new Rectangle(box.X + i * step, box.Y + S(53), size, size));
            Theme.Write(g, card.Names, Theme.Font(S(12)), new Rectangle(box.X, box.Y + S(84), box.Width, S(18)), muted);
        }
        if (card.Button is null) return;
        var button = new Rectangle(box.X, box.Bottom - S(38), box.Width, S(36));
        Theme.Fill(g, button, button.Height / 2f, _over == item && _overSave ? Theme.Mix(Theme.Accent, Color.Black, 0.08) : Theme.Accent);
        Theme.Write(g, card.Button, Theme.Font(S(14), true), button, Theme.OnAccent, TextFormatFlags.HorizontalCenter);
    }

    private void PaintSender(Graphics g, Item item, Rectangle r)
    {
        if (!item.First || item.Message!.Mine) return;
        if (_group && item.Message.From is { } from) _avatars.Draw(g, from, new Rectangle(r.X - FaceSize - S(14), r.Y, FaceSize, FaceSize));
        if (item.Who is not null)
            Theme.Write(g, item.Who, Theme.Font(S(13), true), new Rectangle(r.X + S(10), r.Y + S(5), r.Width - S(20), S(20)), Theme.ColorOf(item.Message.From ?? ""));
    }

    private Image? Frame(Item item, Rectangle box) =>
        Shelf.IsGif(item.Message!.File!) ? _player.Frame(item, box, () => OpenMotion?.Invoke(item.Message)) : null;

    private void PaintSticker(Graphics g, Item item, Rectangle r)
    {
        var message = item.Message!;
        PaintSender(g, item, r);
        var box = Inside(r, item.TextBox);
        var state = g.Save();
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.DrawImage(Frame(item, box) ?? item.Picture!, box);
        g.Restore(state);
        // Só a hora e o recebimento levam fundo.
        var width = Theme.Width(g, item.Time, SmallFont) + S(14) + (message.Mine ? S(21) : 0);
        var tag = new Rectangle(message.Mine ? r.Right - width : r.X, r.Bottom - S(20), width, S(20));
        var color = message.Mine ? Theme.BubbleOut : Theme.BubbleIn;
        var front = message.Mine ? Theme.Mix(color, Theme.Text, 0.6) : Theme.Muted;
        Theme.Fill(g, tag, S(7), color);
        Theme.Write(g, item.Time, SmallFont, new Rectangle(tag.X + S(7), tag.Y, tag.Width, tag.Height), front);
        if (message.Mine) Theme.Ticks(g, new RectangleF(tag.Right - S(23), tag.Y + S(4), S(13), S(13)), message.Delivered, front);
    }

    private void PaintSave(Graphics g, Rectangle r, Color back, Color front)
    {
        Theme.Fill(g, r, r.Width, back);
        Theme.Glyph(g, Theme.Icons.Save, r, S(15), front);
    }

    // ---------- Mouse ----------

    private Item? HitTest(Point p) => _items.Find(i => i.Kind is Kind.Message or Kind.Security && Place(i).Contains(p));

    protected override void OnScrolled() => _selector.Visible = false;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Dragging) return;
        var down = !AtBottom && DownButton.Contains(e.Location);
        var over = down ? null : HitTest(e.Location);
        var save = over is { Sticker: false, Message.File: not null } && SaveButton(over, Place(over)).Contains(e.Location)
            || over?.Card is not null && InviteButton(over, Place(over)).Contains(e.Location);
        Cursor = down || over is { Kind: Kind.Security } || over?.Message?.File is not null || over?.Card is not null && save ? Cursors.Hand : Cursors.Default;
        if (over == _over && save == _overSave && down == _overDown) return;
        (_over, _overSave, _overDown) = (over, save, down);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        (_over, _overSave, _overDown) = (null, false, false);
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (ScrollMouseDown(e)) return;
        if (!AtBottom && DownButton.Contains(e.Location)) { ScrollToEnd(); return; }
        if (HitTest(e.Location) is not { } item) return;
        if (item.Card is not null)
        {
            if (e.Button == MouseButtons.Left && InviteButton(item, Place(item)).Contains(e.Location)) InviteClicked?.Invoke(item.Message!.Uno!);
            return;
        }
        if (e.Button == MouseButtons.Right) { ShowMenu(item, e.Location); return; }
        if (e.Button != MouseButtons.Left) return;
        if (item.Kind == Kind.Security) SecurityClicked?.Invoke();
        else if (item.Message!.File is null) { if (e.Clicks == 2) SelectText(item); }
        else if (item.Sticker) ShowMenu(item, e.Location);
        else if (item.Picture is not null && !SaveButton(item, Place(item)).Contains(e.Location)) OpenPicture?.Invoke(item.Message);
        else SaveFile?.Invoke(item.Message);
    }

    private void ShowMenu(Item item, Point at)
    {
        if (item.Message is not { } message) return;
        var menu = Theme.Menu();
        if (message.File is { } file)
        {
            if (item.Picture is not null)
            {
                if (Shelf.IsGif(file) && !item.Sticker) menu.Items.Add("Adicionar aos meus GIFs", null, (_, _) => KeepPicture?.Invoke(message, false));
                menu.Items.Add("Adicionar às minhas figurinhas", null, (_, _) => KeepPicture?.Invoke(message, true));
            }
            if (Pictures.CanPreview(file)) menu.Items.Add("Ampliar", null, (_, _) => OpenPicture?.Invoke(message));
            menu.Items.Add("Salvar como...", null, (_, _) => SaveFile?.Invoke(message));
        }
        else
        {
            menu.Items.Add("Copiar", null, (_, _) =>
            {
                try { Clipboard.SetText(message.Text.ReplaceLineEndings()); }
                catch (System.Runtime.InteropServices.ExternalException) { /* área de transferência ocupada por outro programa */ }
            });
            menu.Items.Add("Selecionar um trecho", null, (_, _) => SelectText(item));
        }
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(this, at);
    }

    /// <summary>Põe uma caixa de texto por cima do balão, para copiar só uma parte.</summary>
    private void SelectText(Item item)
    {
        var bubble = Place(item);
        var box = Rectangle.Intersect(Inside(bubble, item.TextBox), ClientRectangle);
        _selector.Font = TextFont;
        _selector.BackColor = item.Message!.Mine ? Theme.BubbleOut : Theme.BubbleIn;
        _selector.ForeColor = Theme.Text;
        _selector.Text = item.Text.ReplaceLineEndings();
        // Um pouco mais larga: a margem interna da caixa não pode mudar as quebras de linha.
        _selector.SetBounds(box.X - S(2), box.Y, box.Width + S(6), box.Height);
        _selector.Visible = true;
        _selector.Focus();
        _selector.SelectAll();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _player.Dispose();
            foreach (var item in _items) item.Picture?.Dispose();
            _selector.ContextMenuStrip?.Dispose();
        }
        base.Dispose(disposing);
    }
}
