using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using EzProtec.Core;
using EzProtec.Security;

namespace EzProtec.UI;

/// <summary>
/// Fotos de perfil, dos contatos e dos grupos, e a escolha do tema. A foto do próprio usuário é enviada, e a de um grupo
/// é a mesma para todos; as que ele escolhe para contatos ficam neste computador e valem no lugar da que a pessoa enviou.
/// As fotos ficam cifradas com a mesma chave das conversas, na pasta que "Esqueci o PIN" apaga.
/// </summary>
internal sealed class Avatars
{
    public const int Side = 512;
    /// <summary>As fotos recebidas são pequenas; uma que se diga maior é recusada antes de ser aberta.</summary>
    private const long MaxSentPixels = 1024 * 1024;

    private readonly ChatStore _store;
    private readonly Dictionary<string, Bitmap?> _photos = [];
    private readonly Dictionary<(string Id, int Size), Bitmap> _round = [];

    public event Action? Changed;
    /// <summary>O usuário trocou ou removeu a própria foto.</summary>
    public event Action? MineChanged;
    /// <summary>O usuário trocou ou removeu (vazia) a foto de um grupo, para todos.</summary>
    public event Action<string, byte[]>? GroupChosen;

    public Avatars(ChatStore store)
    {
        _store = store;
        try { if (File.Exists(ThemePath)) Theme.Dark = File.ReadAllText(ThemePath) == "escuro"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* fica o tema do Windows */ }
    }

    private string ThemePath => Path.Combine(_store.Folder, "arquivos", "tema.txt");
    private string PathOf(string id) => Path.Combine(_store.Folder, "arquivos", $"foto-{id}.dat");
    private string SentPath(string id) => Path.Combine(_store.Folder, "arquivos", $"foto-recebida-{id}.dat");
    private bool HasOwn(string id) => File.Exists(PathOf(id));
    /// <summary>Foto de grupo escolhida em uma versão que não a enviava. Vale até o grupo ter uma foto de todos.</summary>
    public bool IsLocalOnly(string id) => ChatStore.IsGroup(id) && _store.TryGroupPhoto(id, out var shared) && shared is null && HasOwn(id);

    public void SaveTheme(bool dark)
    {
        Theme.Dark = dark;
        File.WriteAllText(ThemePath, dark ? "escuro" : "claro");
    }

    /// <summary>A foto escolhida neste computador ou, sem ela, a que a pessoa enviou.</summary>
    public Bitmap? Photo(string id)
    {
        // Imagem de desconhecido não é aberta; passa a valer se a pessoa virar contato ou entrar em um grupo.
        if (_photos.TryGetValue(id, out var photo)) return photo;
        GroupPhoto? shared = null;
        if (ChatStore.IsGroup(id) && !_store.TryGroupPhoto(id, out shared)) return null; // ocupada agora: tenta de novo no próximo desenho
        if (shared is not null)
            return _photos[id] = shared.Data.Length == 0 ? null
                : Pictures.Decode(new MemoryStream(shared.Data, 0, shared.Data.Length, false, true), new Size(Side, Side), MaxSentPixels);
        photo = _store.ReadSealed(PathOf(id), "photo:" + id) is { } mine ? Pictures.Decode(mine, new Size(Side, Side)) : null;
        if (photo is null && File.Exists(SentPath(id)))
        {
            if (!Known(id)) return null;
            photo = _store.ReadSealed(SentPath(id), "sent-photo:" + id) is { } sent ? Pictures.Decode(sent, new Size(Side, Side), MaxSentPixels) : null;
        }
        return _photos[id] = photo;
    }

    private bool Known(string id) => _store.Find(id) is { Added: true } || _store.Groups.Any(g => _store.IsActive(g) && g.Has(id));

    private static byte[] Jpeg(Bitmap bitmap)
    {
        using var data = new MemoryStream();
        bitmap.Save(data, ImageFormat.Jpeg);
        return data.ToArray();
    }

    internal void Set(string id, Bitmap square)
    {
        if (ChatStore.IsGroup(id)) { SetGroup(id, Shrink(square)); return; }
        _store.WriteSealed(PathOf(id), "photo:" + id, Jpeg(square));
        Forget(id);
    }

    private void SetGroup(string id, byte[] data)
    {
        GroupChosen?.Invoke(id, data);
        Remove(id); // a que só este computador via
    }

    private void Remove(string id)
    {
        File.Delete(PathOf(id));
        Forget(id);
    }

    /// <summary>A foto do usuário em tamanho de envio; vazia se não houver. É redesenhada, então não leva local nem outros dados do arquivo original.</summary>
    public byte[] ForSending() => Photo(_store.Identity.Id) is { } photo ? Shrink(photo) : [];

    private static byte[] Shrink(Bitmap photo)
    {
        foreach (var side in (int[])[360, 280, 200, 120])
        {
            using var small = new Bitmap(side, side);
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(photo, 0, 0, side, side);
            }
            if (Jpeg(small) is { Length: <= ChatNode.MaxPhoto } data) return data;
        }
        return [];
    }

    /// <summary>Guarda a foto que a pessoa enviou, ou apaga a anterior se vier vazia.</summary>
    public void Receive(string id, byte[] data)
    {
        try
        {
            if (data.Length == 0)
            {
                if (!File.Exists(SentPath(id))) return;
                File.Delete(SentPath(id));
            }
            else
            {
                if (!ChatNode.IsJpeg(data)) return;
                if (_store.ReadSealed(SentPath(id), "sent-photo:" + id) is { } old && old.GetBuffer().AsSpan(0, (int)old.Length).SequenceEqual(data)) return; // a mesma, reenviada ao conectar
                _store.WriteSealed(SentPath(id), "sent-photo:" + id, data);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; } // fica a de antes
        Forget(id);
    }

    /// <summary>Descarta a imagem aberta, para mostrar a que está guardada agora.</summary>
    public void Forget(string id)
    {
        if (_photos.Remove(id, out var old)) old?.Dispose();
        foreach (var key in _round.Keys.Where(k => k.Id == id).ToArray()) { _round[key].Dispose(); _round.Remove(key); }
        if (id == _store.Identity.Id) MineChanged?.Invoke();
        Changed?.Invoke();
    }

    public void Draw(Graphics g, string id, Rectangle r)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Photo(id) is not { } photo) { DrawDefault(g, id, r); return; }
        if (!_round.TryGetValue((id, r.Width), out var round))
        {
            _round[(id, r.Width)] = round = new Bitmap(r.Width, r.Width);
            using var small = new Bitmap(r.Width, r.Width);
            using (var s = Graphics.FromImage(small))
            {
                s.InterpolationMode = InterpolationMode.HighQualityBicubic;
                s.PixelOffsetMode = PixelOffsetMode.HighQuality;
                s.DrawImage(photo, 0, 0, r.Width, r.Width);
            }
            using var c = Graphics.FromImage(round);
            c.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new TextureBrush(small);
            c.FillEllipse(brush, 0, 0, r.Width - 1, r.Width - 1);
        }
        g.DrawImage(round, r);
    }

    // A silhueta de quem não tem foto, com uma cor fixa por pessoa.
    private static void DrawDefault(Graphics g, string id, Rectangle r)
    {
        var color = Theme.ColorOf(id);
        using var back = new SolidBrush(Theme.Mix(Theme.Surface, color, Theme.Dark ? 0.28 : 0.2));
        using var front = new SolidBrush(Theme.Mix(Theme.Surface, color, 0.75));
        g.FillEllipse(back, r);
        var state = g.Save();
        using (var clip = new GraphicsPath())
        {
            clip.AddEllipse(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            g.SetClip(clip, CombineMode.Intersect);
        }
        void Person(float x, float y, float size)
        {
            float w = r.Width * size, left = r.X + r.Width * x, top = r.Y + r.Height * y;
            g.FillEllipse(front, left - w * 0.18f, top, w * 0.36f, w * 0.36f);
            g.FillEllipse(front, left - w * 0.33f, top + w * 0.43f, w * 0.66f, w * 0.62f);
        }
        if (ChatStore.IsGroup(id))
        {
            Person(0.33f, 0.27f, 0.62f);
            Person(0.67f, 0.27f, 0.62f);
            using var gap = new Pen(back.Color, Math.Max(1.5f, r.Width / 22f));
            g.DrawEllipse(gap, r.X + r.Width * (0.5f - 0.15f), r.Y + r.Height * 0.31f, r.Width * 0.3f, r.Width * 0.3f);
            g.DrawEllipse(gap, r.X + r.Width * (0.5f - 0.264f), r.Y + r.Height * 0.655f, r.Width * 0.528f, r.Width * 0.5f);
            Person(0.5f, 0.32f, 0.78f);
        }
        else Person(0.5f, 0.2f, 0.92f);
        g.Restore(state);
    }

    // ---------- Trocar a foto ----------

    /// <summary>Ver, trocar ou remover, no lugar indicado.</summary>
    public void ShowMenu(Control owner, Point at, string id)
    {
        var group = _store.FindGroup(id);
        var canChange = group is null || _store.IsActive(group);
        var menu = Theme.Menu();
        if (Photo(id) is not null) menu.Items.Add("Ver foto", null, (_, _) => { if (Photo(id) is { } photo) new PictureForm(new Bitmap(photo)).Show(); });
        if (canChange) menu.Items.Add(Photo(id) is null ? "Escolher foto..." : "Trocar foto...", null, (_, _) => Choose(owner, id));
        if (canChange && IsLocalOnly(id)) menu.Items.Add("Enviar esta foto ao grupo", null, (_, _) => { if (Photo(id) is { } photo) Try(owner, () => SetGroup(id, Shrink(photo))); });
        if (canChange && group is not null && _store.GroupPhoto(id) is { Data.Length: > 0 })
            menu.Items.Add(new ToolStripMenuItem("Remover foto para todos", null, (_, _) => Try(owner, () => SetGroup(id, []))) { Tag = "perigo" });
        else if (HasOwn(id) && (group is null || IsLocalOnly(id))) menu.Items.Add(new ToolStripMenuItem(File.Exists(SentPath(id)) ? "Voltar à foto enviada pela pessoa" : "Remover foto", null, (_, _) => Try(owner, () => Remove(id))) { Tag = "perigo" });
        if (menu.Items.Count == 0) { menu.Dispose(); return; }
        menu.Closed += (_, _) => owner.BeginInvoke(menu.Dispose);
        menu.Show(owner, at);
    }

    private void Choose(Control owner, string id)
    {
        using var dialog = new OpenFileDialog { Title = "EzProtec - Escolher foto", Filter = "Imagens|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp" };
        if (dialog.ShowDialog(owner) != DialogResult.OK) return;
        if (Pictures.LoadFile(dialog.FileName, new Size(2000, 2000)) is not { } picture)
        {
            Dialogs.Notice(owner, "Não foi possível usar este arquivo. Escolha uma imagem JPG, PNG, BMP, GIF ou WebP de até 50 MB.");
            return;
        }
        using (picture)
        using (var form = new CropForm(picture))
        {
            if (form.ShowDialog(owner) != DialogResult.OK) return;
            using var square = form.Result();
            Try(owner, () => Set(id, square));
        }
    }

    private static void Try(Control owner, Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException or InvalidOperationException)
        {
            Dialogs.Notice(owner, "Não foi possível guardar a foto.\n\nDetalhe: " + e.Message);
        }
    }

    public void DisposeAll()
    {
        foreach (var photo in _photos.Values) photo?.Dispose();
        foreach (var round in _round.Values) round.Dispose();
        _photos.Clear();
        _round.Clear();
    }
}

/// <summary>Botão com a foto de alguém.</summary>
internal sealed class AvatarButton : Button
{
    private readonly Avatars _avatars;
    private readonly string _id;

    public AvatarButton(Avatars avatars, string id, string name)
    {
        _avatars = avatars;
        _id = id;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = name;
        Theme.Tip(this, name);
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Surface);
        var r = ClientRectangle;
        r.Inflate(-2, -2);
        _avatars.Draw(e.Graphics, _id, r);
        if (!Focused || !ShowFocusCues) return;
        using var pen = new Pen(Theme.Accent, 2);
        e.Graphics.DrawEllipse(pen, r);
    }
}

/// <summary>Enquadrar a foto: arrastar move, a roda do mouse ou os botões aproximam.</summary>
internal sealed class CropForm : GuardedForm
{
    private readonly Canvas _canvas;

    public CropForm(Bitmap picture)
    {
        Text = "EzProtec - Ajustar foto";
        BackColor = Theme.Surface;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 512);
        _canvas = new Canvas(picture) { Bounds = new Rectangle(0, 0, 420, 420) };
        var hint = new Label
        {
            Text = "Arraste para posicionar. Use a roda do mouse para aproximar.", ForeColor = Theme.Muted,
            Bounds = new Rectangle(0, 424, 420, 24), TextAlign = ContentAlignment.MiddleCenter,
        };
        var less = new IconButton("\uE738", "Afastar") { Bounds = new Rectangle(16, 460, 38, 38) };
        var more = new IconButton("\uE710", "Aproximar") { Bounds = new Rectangle(58, 460, 38, 38) };
        less.Click += (_, _) => _canvas.Zoom(1 / 1.15f);
        more.Click += (_, _) => _canvas.Zoom(1.15f);
        var cancel = new PillButton { Text = "Cancelar", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(196, 461, 100, 36) };
        var ok = new PillButton { Text = "Concluir", Primary = true, DialogResult = DialogResult.OK, Bounds = new Rectangle(304, 461, 100, 36) };
        Controls.AddRange([_canvas, hint, less, more, cancel, ok]);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Frame(this); }

    public Bitmap Result() => _canvas.Result();

    private sealed class Canvas : Control
    {
        private readonly Bitmap _picture;
        private float _zoom = 1;        // 1 = o menor lado preenche o círculo
        private PointF _center;         // em pontos da imagem
        private Point? _grab;

        public Canvas(Bitmap picture)
        {
            _picture = picture;
            _center = new PointF(picture.Width / 2f, picture.Height / 2f);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.SizeAll;
        }

        private float Circle => Math.Min(Width, Height) * 0.86f;
        /// <summary>Lado, na imagem, do quadrado escolhido.</summary>
        private float Crop => Math.Min(_picture.Width, _picture.Height) / _zoom;

        public void Zoom(float factor)
        {
            _zoom = Math.Clamp(_zoom * factor, 1, 8);
            Move(0, 0);
        }

        private new void Move(float dx, float dy)
        {
            var half = Crop / 2;
            _center = new PointF(Math.Clamp(_center.X + dx, half, _picture.Width - half), Math.Clamp(_center.Y + dy, half, _picture.Height - half));
            Invalidate();
        }

        public Bitmap Result()
        {
            var result = new Bitmap(Avatars.Side, Avatars.Side);
            using var g = Graphics.FromImage(result);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(_picture, new RectangleF(0, 0, result.Width, result.Height), new RectangleF(_center.X - Crop / 2, _center.Y - Crop / 2, Crop, Crop), GraphicsUnit.Pixel);
            return result;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.FromArgb(24, 26, 26));
            var scale = Circle / Crop;
            g.DrawImage(_picture, Width / 2f - _center.X * scale, Height / 2f - _center.Y * scale, _picture.Width * scale, _picture.Height * scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var circle = new RectangleF((Width - Circle) / 2, (Height - Circle) / 2, Circle, Circle);
            using var outside = new GraphicsPath();
            outside.AddRectangle(ClientRectangle);
            outside.AddEllipse(circle);
            using var shade = new SolidBrush(Color.FromArgb(150, 0, 0, 0));
            g.FillPath(shade, outside);
            using var pen = new Pen(Color.White, 2);
            g.DrawEllipse(pen, circle);
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); _grab = e.Location; }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _grab = null; }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Zoom(e.Delta > 0 ? 1.1f : 1 / 1.1f); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_grab is not { } from) return;
            var scale = Circle / Crop;
            Move((from.X - e.X) / scale, (from.Y - e.Y) / scale);
            _grab = e.Location;
        }
    }
}
