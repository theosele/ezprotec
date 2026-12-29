using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using EzProtec.Security;

namespace EzProtec.UI;

/// <summary>Controle com cores próprias, que precisam ser refeitas quando o tema muda.</summary>
internal interface IThemed { void ApplyTheme(); }

/// <summary>Cores, fontes e desenhos comuns a todas as janelas, nos temas claro e escuro.</summary>
internal static class Theme
{
    /// <summary>Começa como o Windows; o usuário pode trocar em Configurações.</summary>
    public static bool Dark { get; set; } = WindowsIsDark();

    private static Color C(int light, int dark) => Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light));

    public static Color Rail => C(0xF7F5F3, 0x1D1F1F);
    public static Color Surface => C(0xFFFFFF, 0x161717);
    public static Color Hover => C(0xF7F5F3, 0x242626);
    public static Color Selected => C(0xF0EEEB, 0x2E2F2F);
    public static Color Field => C(0xF6F5F4, 0x2E2F2F);
    public static Color Line => C(0xE6E4E2, 0x2A2C2C);
    public static Color Text => C(0x0A0A0A, 0xFAFAFA);
    public static Color Muted => C(0x636261, 0xA5A5A4);
    public static Color Accent => C(0x1DAA61, 0x21C063);
    public static Color OnAccent => C(0xFFFFFF, 0x0A1510);
    public static Color AccentSoft => C(0xD9FDD3, 0x103529);
    public static Color OnAccentSoft => C(0x15603E, 0xD9FDD3);
    public static Color Danger => C(0xC4320A, 0xFB6F7C);
    public static Color Wall => C(0xF5F1EB, 0x161717);
    public static Color BubbleIn => C(0xFFFFFF, 0x242626);
    public static Color BubbleOut => C(0xD9FDD3, 0x144D37);
    public static Color Composer => C(0xFFFFFF, 0x242626);
    public static Color Notice => C(0xFFF0D4, 0x222E35);
    public static Color OnNotice => C(0x54504A, 0xFFD279);

    private static readonly int[] NamesLight = [0xC4532D, 0x1F7AEC, 0x7B4FC9, 0x02735E, 0xB4367C, 0x5E7A0B, 0xA35C00, 0x027EB5];
    private static readonly int[] NamesDark = [0xFF9A7B, 0x7FB4FF, 0xB79BFF, 0x4FD8BE, 0xFF8FC7, 0xB7D65C, 0xFFBC38, 0x53BDEB];

    /// <summary>Cor fixa de cada pessoa, em grupos e no avatar sem foto.</summary>
    public static Color ColorOf(string id)
    {
        var sum = 0;
        foreach (var c in id) sum = (sum * 31 + c) & 0xFFFFFF;
        return Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? NamesDark : NamesLight)[sum % NamesLight.Length]);
    }

    public static Color Mix(Color a, Color b, double part) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * part), (int)(a.G + (b.G - a.G) * part), (int)(a.B + (b.B - a.B) * part));

    private static bool WindowsIsDark() => Microsoft.Win32.Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    // ---------- Fontes e ícones ----------

    private static readonly Dictionary<(string, int), Font> Fonts = [];
    private static readonly string IconFamily = Installed("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    private static bool Installed(string family)
    {
        try { using var f = new FontFamily(family); return true; }
        catch (ArgumentException) { return false; }
    }

    private static Font Cached(string family, int pixels)
    {
        if (!Fonts.TryGetValue((family, pixels), out var font)) Fonts[(family, pixels)] = font = new Font(family, pixels, GraphicsUnit.Pixel);
        return font;
    }

    /// <param name="pixels">Já na escala da tela.</param>
    public static Font Font(int pixels, bool bold = false) => Cached(bold ? "Segoe UI Semibold" : "Segoe UI", pixels);

    internal static class Icons
    {
        public const string Chats = "\uE8BD", New = "\uE710", More = "\u22EE", Settings = "\uE713", Globe = "\uE774", Search = "\uE721",
            Back = "\uE72B", Close = "\uE711", Send = "\uE724", Lock = "\uE72E", Camera = "\uE722", Edit = "\uE70F", Down = "\uE70D",
            Save = "\uE896", File = "\uE8A5", Photo = "\uEB9F", People = "\uE716", AddPerson = "\uE8FA", Trash = "\uE74D", Leave = "\uF3B1",
            Shield = "\uEA18", Clock = "\uE823", Forward = "\uE72A", Reload = "\uE72C", Game = "\uE7FC", Update = "\uE777", Warning = "\uE7BA", Sticker = "\uE76E",
            FullScreen = "\uE740", Window = "\uE923";
    }

    public static void Glyph(Graphics g, string glyph, RectangleF r, float pixels, Color color)
    {
        using var brush = new SolidBrush(color);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (glyph == Icons.More)
        {
            float d = pixels * 0.2f, x = r.X + (r.Width - d) / 2, y = r.Y + r.Height / 2;
            for (var i = -1; i <= 1; i++) g.FillEllipse(brush, x, y - d / 2 + i * pixels * 0.33f, d, d);
            return;
        }
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap,
        };
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.DrawString(glyph, Cached(IconFamily, (int)pixels), brush, r, format);
        g.TextRenderingHint = hint;
    }

    // ---------- Desenho ----------

    private const TextFormatFlags Line1 = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine
        | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;

    /// <summary>Uma linha, com reticências se não couber.</summary>
    public static void Write(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags extra = 0)
    {
        if (EmojiText.Has(text)) EmojiText.WriteLine(g, text, font, r, color, Line1 | extra);
        else TextRenderer.DrawText(g, text, font, r, color, Line1 | extra);
    }

    public static int Width(Graphics g, string text, Font font) =>
        EmojiText.Has(text) ? EmojiText.LineWidth(g, text, font) : EmojiText.TextWidth(g, text, font);

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color color)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Rounded(r, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    /// <summary>Um risco: guardada, esperando a pessoa. Dois: entregue. Não há aviso de leitura, por isso nunca ficam azuis.</summary>
    public static void Ticks(Graphics g, RectangleF r, bool delivered, Color color)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, Math.Max(1.2f, r.Height / 8)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float h = r.Height, y = r.Y;
        void Tick(float x) => g.DrawLines(pen, (PointF[])[new(x, y + h * 0.55f), new(x + h * 0.28f, y + h * 0.82f), new(x + h * 0.82f, y + h * 0.2f)]);
        if (!delivered) { Tick(r.X + h * 0.3f); return; }
        Tick(r.X);
        g.DrawLines(pen, (PointF[])[new(r.X + h * 0.52f, y + h * 0.74f), new(r.X + h * 0.62f, y + h * 0.82f), new(r.X + h * 1.16f, y + h * 0.2f)]);
    }

    private static (bool Dark, int Size, TextureBrush Brush)? _wall;

    /// <summary>Papel de parede da conversa: desenhos discretos sobre a cor de fundo.</summary>
    public static void PaintWall(Graphics g, Rectangle area, int originY, int size)
    {
        if (_wall is not { } wall || wall.Dark != Dark || wall.Size != size)
        {
            _wall?.Brush.Dispose();
            using var tile = new Bitmap(size, size);
            using (var t = Graphics.FromImage(tile))
            {
                t.Clear(Wall);
                string[] glyphs = [Icons.Chats, Icons.Lock, Icons.Camera, "\uEB51", Icons.Globe, "\uE734", Icons.File, "\uE8D6", Icons.Send, "\uE706", Icons.People, "\uEC32",
                    "\uE715", Icons.Clock, "\uE708", Icons.Shield];
                var color = Mix(Wall, Dark ? Color.White : Color.FromArgb(120, 90, 50), Dark ? 0.045 : 0.1);
                var cell = size / 4f;
                for (var i = 0; i < 16; i++)
                {
                    var state = t.Save();
                    t.TranslateTransform((i % 4 + 0.5f) * cell + (i / 4 % 2 == 0 ? -cell : cell) * 0.12f, (i / 4 + 0.5f) * cell + (i % 2 == 0 ? -cell : cell) * 0.12f);
                    t.RotateTransform(i * 47 % 60 - 30);
                    Glyph(t, glyphs[i], new RectangleF(-cell / 2, -cell / 2, cell, cell), cell * (0.36f + i * 5 % 3 * 0.05f), color);
                    t.Restore(state);
                }
            }
            _wall = wall = (Dark, size, new TextureBrush(tile, WrapMode.Tile));
        }
        wall.Brush.ResetTransform();
        wall.Brush.TranslateTransform(0, -originY);
        g.FillRectangle(wall.Brush, area);
    }

    // ---------- Janelas e menus ----------

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(nint window, string? app, string? ids);

    /// <summary>Barra de título e barra de rolagem do Windows acompanhando o tema.</summary>
    public static void Frame(Form form)
    {
        if (!form.IsHandleCreated) return;
        var dark = Dark ? 1 : 0;
        DwmSetWindowAttribute(form.Handle, 20, ref dark, 4); // sem efeito em Windows mais antigo
    }

    public static void Scrollbars(Control control)
    {
        if (control.IsHandleCreated) SetWindowTheme(control.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
    }

    /// <summary>Reaplica as cores em uma janela inteira.</summary>
    public static void Refresh(Control root)
    {
        if (root is IThemed themed) themed.ApplyTheme();
        foreach (Control child in root.Controls) Refresh(child);
        root.Invalidate();
    }

    private static readonly ToolTip Tips = new();
    /// <summary>Só rótulos de botões; nunca nomes nem mensagens.</summary>
    public static void Tip(Control control, string text) => Tips.SetToolTip(control, text);

    /// <summary>Menu já protegido contra captura.</summary>
    public static ContextMenuStrip Menu()
    {
        var menu = new ContextMenuStrip { Renderer = new MenuPainter(), ShowImageMargin = false, Padding = new Padding(4, 6, 4, 6) };
        menu.Opening += (_, _) =>
        {
            menu.BackColor = Surface;
            menu.Font = Font(menu.LogicalToDeviceUnits(14));
            menu.ShowCheckMargin = menu.Items.OfType<ToolStripMenuItem>().Any(i => i.Checked || i.CheckOnClick);
            foreach (ToolStripItem item in menu.Items)
                if (item is ToolStripMenuItem) item.Padding = new Padding(4, menu.LogicalToDeviceUnits(5), 4, menu.LogicalToDeviceUnits(5));
        };
        menu.HandleCreated += (_, _) => { var round = 2; DwmSetWindowAttribute(menu.Handle, 33, ref round, 4); };
        ScreenGuard.Protect(menu);
        return menu;
    }

    private sealed class MenuPainter : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Surface);

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Line);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected && e.Item.Enabled) Fill(e.Graphics, new RectangleF(3, 0, e.Item.Width - 6, e.Item.Height), 6, Theme.Selected);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Muted : e.Item.Tag as string == "perigo" ? Danger : Theme.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) =>
            Glyph(e.Graphics, "\uE73E", new RectangleF(4, 0, e.Item.Height, e.Item.Height), e.Item.Height * 0.42f, Accent);

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(Line);
            e.Graphics.DrawLine(pen, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
        }
    }
}
