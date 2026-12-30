using System.Drawing.Drawing2D;
using System.Drawing.Text;
using EzProtec.Core.Uno;

namespace EzProtec.UI.Uno;

/// <summary>As cartas, desenhadas em qualquer tamanho.</summary>
internal static class UnoArt
{
    private static readonly Dictionary<(string, float), Font> Fonts = [];
    private static readonly StringFormat Center = new(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };

    public static Color Paint(UnoColor color) => color switch
    {
        UnoColor.Red => Color.FromArgb(214, 48, 44), UnoColor.Yellow => Color.FromArgb(236, 178, 14), UnoColor.Green => Color.FromArgb(52, 152, 64),
        UnoColor.Blue => Color.FromArgb(26, 104, 196), _ => Color.FromArgb(32, 33, 36),
    };

    public static Font Font(float size, string family = "Segoe UI Semibold")
    {
        size = MathF.Max(1, MathF.Round(size * 2) / 2);
        if (!Fonts.TryGetValue((family, size), out var font)) Fonts[(family, size)] = font = new Font(family, size, GraphicsUnit.Pixel);
        return font;
    }

    /// <param name="card">Null para o verso.</param>
    /// <param name="chosen">A cor escolhida para um coringa já jogado.</param>
    public static void Draw(Graphics g, RectangleF r, UnoCard? card, UnoColor chosen = UnoColor.None, bool dim = false)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        float w = r.Width, h = r.Height;
        Theme.Fill(g, new RectangleF(r.X + w * 0.02f, r.Y + w * 0.04f, w, h), w * 0.13f, Color.FromArgb(70, 0, 0, 0));
        Theme.Fill(g, r, w * 0.13f, Color.White);
        var inner = RectangleF.Inflate(r, -w * 0.06f, -w * 0.06f);
        var color = Paint(card is null ? UnoColor.None : card.Value.IsWild ? chosen : card.Value.Color);
        Theme.Fill(g, inner, w * 0.09f, color);

        // A elipse inclinada do meio.
        var middle = new PointF(r.X + w / 2, r.Y + h / 2);
        var turned = g.Save();
        g.TranslateTransform(middle.X, middle.Y);
        g.RotateTransform(28);
        var oval = new RectangleF(-w * 0.31f, -h * 0.38f, w * 0.62f, h * 0.76f);
        if (card is { IsWild: true })
        {
            using var clip = new GraphicsPath();
            clip.AddEllipse(oval);
            g.SetClip(clip, CombineMode.Intersect);
            for (var i = 0; i < 4; i++)
            {
                using var part = new SolidBrush(Paint((UnoColor)(i ^ i >> 1)));
                g.FillRectangle(part, i % 2 == 0 ? -w : 0, i < 2 ? -h : 0, w, h);
            }
        }
        else
        {
            using var fill = new SolidBrush(card is null ? Paint(UnoColor.Red) : Color.White);
            g.FillEllipse(fill, oval);
        }
        g.Restore(turned);

        if (card is null)
        {
            var tilt = g.Save();
            g.TranslateTransform(middle.X, middle.Y);
            g.RotateTransform(-18);
            Write(g, "UNO", w * 0.32f, new PointF(0, 0), Color.White, Color.FromArgb(120, 0, 0, 0));
            g.Restore(tilt);
        }
        else if (card is { } face)
        {
            var wild = face.Kind == UnoKind.Wild;
            if (!wild) Symbol(g, face.Kind, middle, w * 0.5f, face.IsWild ? Color.White : color, face.IsWild ? Color.FromArgb(170, 0, 0, 0) : Color.FromArgb(60, 0, 0, 0));
            foreach (var way in (int[])[-1, 1])
            {
                var corner = new PointF(middle.X + way * w * 0.3f, middle.Y + way * h * 0.375f);
                if (wild) Dots(g, corner, w * 0.1f);
                else Symbol(g, face.Kind, corner, w * 0.18f, Color.White, Color.Empty);
            }
        }
        if (dim) Theme.Fill(g, r, w * 0.13f, Color.FromArgb(135, 18, 20, 20));
        g.Restore(state);
    }

    private static void Dots(Graphics g, PointF at, float size)
    {
        for (var i = 0; i < 4; i++)
        {
            using var brush = new SolidBrush(Paint((UnoColor)(i ^ i >> 1)));
            g.FillRectangle(brush, at.X + (i % 2 - 1) * size, at.Y + (i / 2 - 1) * size, size, size);
        }
    }

    private static void Symbol(Graphics g, UnoKind kind, PointF at, float size, Color color, Color shade)
    {
        if (kind == UnoKind.Skip)
        {
            using var pen = new Pen(color, size * 0.17f);
            var half = size * 0.42f;
            g.DrawEllipse(pen, at.X - half, at.Y - half, half * 2, half * 2);
            var cut = half * 0.7f;
            g.DrawLine(pen, at.X - cut, at.Y + cut, at.X + cut, at.Y - cut);
        }
        else if (kind == UnoKind.Reverse)
        {
            // Duas setas em sentidos opostos.
            using var brush = new SolidBrush(color);
            foreach (var way in (int[])[-1, 1])
            {
                PointF P(float x, float y) => new(at.X + way * x * size, at.Y + way * y * size);
                g.FillPolygon(brush, (PointF[])[P(-0.45f, -0.3f), P(0.1f, -0.3f), P(0.1f, -0.48f), P(0.48f, -0.2f), P(0.1f, 0.08f), P(0.1f, -0.1f), P(-0.45f, -0.1f)]);
            }
        }
        else Write(g, kind switch { UnoKind.DrawTwo => "+2", UnoKind.WildFour => "+4", _ => ((int)kind).ToString() }, size * (kind > UnoKind.Skip ? 0.95f : 1.25f), at, color, shade);
    }

    private static void Write(Graphics g, string text, float size, PointF at, Color color, Color shade)
    {
        var font = Font(size, "Segoe UI Black");
        // Um 6 e um 9 só se distinguem pelo traço embaixo.
        var line = text is "6" or "9";
        void Put(float offset, Color c)
        {
            using var brush = new SolidBrush(c);
            g.DrawString(text, font, brush, new RectangleF(at.X - 200 + offset, at.Y - 200 + offset, 400, 400), Center);
            if (line) g.FillRectangle(brush, at.X - size * 0.24f + offset, at.Y + size * 0.42f + offset, size * 0.48f, size * 0.08f);
        }
        if (!shade.IsEmpty) Put(size * 0.05f, shade);
        Put(0, color);
    }
}
