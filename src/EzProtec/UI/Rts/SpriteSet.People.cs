using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>O que a pessoa tem na mão ao trabalhar. O movimento é de cada grupo; a ferramenta entra por cima.</summary>
internal enum Tool : byte { None, Hands, Cloth, Axe, Pick, Hammer, Hoe, Club, Line, Rod, Bow, Book, Knife, Fists }

/// <summary>Do que é a ponta da ferramenta: só a cor muda.</summary>
internal enum Tip : byte { Wood, Stone, Metal }

/// <summary>Gente: colonos trabalhando, quem ataca a vila, marcas sobre a cabeça, sangue e tochas.</summary>
internal sealed partial class SpriteSet
{
    private static readonly uint[][] TipTones = [[0xC79A6B, 0x8E5A36], [0xD9DCE0, 0x8F97A4], [0xCFE2F2, 0x6E93B4]];

    /// <param name="o">Quanto a pessoa está deslocada na tela de pintura.</param>
    /// <param name="second">O segundo dos dois quadros do movimento.</param>
    private static void Hold(PixelCanvas c, int o, Tool tool, Tip tip, bool second, uint skin)
    {
        var (light, dark) = (TipTones[(int)tip][0], TipTones[(int)tip][1]);
        void Box(int x, int y, int w, int h, uint color) => c.Box(x + o, y, w, h, color);
        void Dot(int x, int y, uint color) => c.Dot(x + o, y, color);
        switch (tool)
        {
            // Braços à frente, pegando no alto e embaixo.
            case Tool.Hands or Tool.Cloth or Tool.Fists or Tool.Knife:
                if (second) { Box(12, 13, 2, 2, skin); Box(13, 15, 2, 1, skin); } else { Box(12, 9, 3, 2, skin); Dot(15, 9, skin); }
                if (tool == Tool.Cloth) Box(second ? 13 : 14, second ? 15 : 8, 4, 2, 0xF4F0E6);
                else if (tool == Tool.Knife) { if (second) { Box(15, 14, 1, 2, Wood[1]); Box(16, 14, 4, 1, light); Box(16, 15, 3, 1, dark); } else { Box(15, 9, 2, 2, Wood[1]); Box(15, 5, 1, 4, light); Box(16, 6, 1, 3, dark); } }
                else if (tool == Tool.Hands && !second) { Dot(16, 8, 0xE8436A); Dot(16, 9, 0xB4244E); }
                break;

            // Golpe: cabo erguido e depois à frente.
            case Tool.Axe or Tool.Pick or Tool.Hammer or Tool.Hoe or Tool.Club:
                if (!second)
                {
                    Box(13, 3, 1, 9, Wood[0]);
                    switch (tool)
                    {
                        case Tool.Axe: Box(14, 2, 3, 4, light); Box(14, 5, 3, 1, dark); Box(16, 1, 1, 6, dark); break;
                        case Tool.Pick: Box(11, 2, 5, 1, light); Dot(10, 3, dark); Dot(16, 3, dark); Dot(17, 4, dark); break;
                        case Tool.Hammer: Box(11, 1, 5, 3, light); Box(11, 3, 5, 1, dark); break;
                        case Tool.Hoe: Box(13, 2, 4, 1, light); Box(16, 3, 1, 2, dark); break;
                        default: Box(12, 0, 3, 6, Wood[0]); Box(14, 0, 1, 6, Wood[2]); Dot(12, 1, Wood[2]); break;
                    }
                    Box(12, 9, 2, 2, skin);
                    break;
                }
                Box(13, 13, 5, 1, Wood[0]);
                switch (tool)
                {
                    case Tool.Axe: Box(17, 14, 4, 2, light); Box(16, 16, 6, 1, dark); break;
                    case Tool.Pick: Box(18, 11, 1, 5, light); Dot(17, 10, dark); Dot(17, 16, dark); Dot(16, 17, dark); break;
                    case Tool.Hammer: Box(17, 11, 3, 5, light); Box(19, 11, 1, 5, dark); break;
                    case Tool.Hoe: Box(17, 13, 1, 4, light); Dot(16, 17, dark); break;
                    default: Box(15, 12, 6, 3, Wood[0]); Box(15, 14, 6, 1, Wood[2]); break;
                }
                Box(12, 12, 2, 2, skin);
                break;

            case Tool.Bow:
                for (var i = 0; i < 11; i++) Box(15 + (5 - Math.Abs(i - 5)) / 2, 4 + i, 1, 1, i < 6 ? Wood[0] : Wood[1]);
                Box(12, 9, second ? 5 : 2, 1, skin);
                if (!second) { Box(13, 9, 6, 1, 0xE5C08E); Dot(19, 9, TipTones[1][0]); }
                break;

            case Tool.Book:
                Box(12, 10, 5, 4, 0x8E3B2E); Box(12, 9, second ? 3 : 2, 4, 0xFFFFFF); Box(second ? 15 : 14, 9, second ? 2 : 3, 4, 0xE6E2D6);
                Dot(11, 12, skin);
                break;

            case Tool.Rod:
                for (var i = 0; i < 9; i++) Dot(13 + i, 12 - i + (second ? 1 : 0), i < 4 ? Wood[1] : Wood[0]);
                Box(12, 11, 2, 2, skin);
                break;
            case Tool.Line:
                Box(12, second ? 11 : 10, 3, 1, skin);
                break;
        }
    }

    /// <summary>Fina demais para levar contorno.</summary>
    private static void FishingLine(PixelCanvas c, int o, Tool tool, bool second)
    {
        const uint thread = 0xEDE8DC;
        if (tool == Tool.Rod) { for (var y = second ? 5 : 4; y < 18; y++) c.Dot(22 + o, y, thread); }
        else for (var i = 0; i < 8; i++) c.Dot(15 + i + o, (second ? 11 : 10) + i * i / 8, thread);
        c.Box(22 + o, second ? 17 : 16, 2, 2, 0xD9463A);
    }

    /// <summary>De quem ataca a vila: 0 parado, 1 e 2 andando, 3 e 4 batendo.</summary>
    private static Sprite Foe(AnimalKind kind, int step, bool dead)
    {
        var mad = kind == AnimalKind.Madman;
        var who = new Person(false, mad ? 1 : 2, mad ? 5 : 0, mad ? 2 : 1, true, "");
        // O maluco vem só com um pano na cintura.
        uint[] cloth = mad ? [SkinTones[1][0], SkinTones[1][0], SkinTones[1][1]] : [0x857A78, 0x5C5052, 0x3C3338];
        var standing = Villager(cloth, who, dead ? Pose.Stand : step switch { 1 => Pose.WalkA, 2 => Pose.WalkB, 3 => Pose.WorkA, 4 => Pose.WorkB, _ => Pose.Stand }, false, Tool.Club, Tip.Wood, armed: true);
        if (!dead) return standing;
        // Caído: o mesmo desenho deitado.
        var p = new uint[standing.Width * standing.Height];
        for (var y = 0; y < standing.Height; y++)
            for (var x = 0; x < standing.Width; x++) p[x * standing.Height + standing.Height - 1 - y] = standing.Pixels[y * standing.Width + x] is var c && c >> 24 == 255 ? c : 0;
        return new Sprite(standing.Height, standing.Width, p, 2, 6);
    }

    private readonly Sprite?[] _marks = new Sprite?[2];

    /// <summary>Balão de quem está à toa; também sobre a casa onde há alguém assim.</summary>
    public Sprite Waiting => _marks[0] ??= Hourglass().Enlarge(Scale);
    /// <summary>Sangrando muito: precisa de cuidado agora.</summary>
    public Sprite Drop => _marks[1] ??= BloodDrop().Enlarge(Scale);

    private static Sprite Hourglass()
    {
        var c = new PixelCanvas(13, 14);
        c.Ball(6.5, 5.5, 5.5, 5, 0xFFFFFF, 0xF4F0E6);
        c.Dot(4, 11, 0xFFFFFF); c.Dot(3, 13, 0xFFFFFF);
        c.Box(4, 2, 5, 1, 0x8E5A36); c.Box(4, 8, 5, 1, 0x8E5A36);
        c.Box(5, 3, 3, 1, 0x9FC4D8); c.Box(5, 4, 3, 1, 0xF2B33D); c.Dot(6, 5, 0xF2B33D); c.Dot(6, 6, 0xF2B33D); c.Box(5, 7, 3, 1, 0xF2B33D);
        return c.Outline().Done(-2, 23);
    }

    private static Sprite BloodDrop()
    {
        var c = new PixelCanvas(9, 11);
        c.Dot(4, 1, 0xF07A6A); c.Box(3, 2, 3, 2, 0xD9463A); c.Ball(4.5, 6, 3, 3, 0xF07A6A, 0xD9463A, 0x9C2B24);
        return c.Outline().Done(-4, 21);
    }

    private readonly Sprite?[] _stains = new Sprite?[12];

    /// <param name="level">De 1 a 3.</param>
    public Sprite Stain(int level, int look) => _stains[(level - 1) * 4 + look % 4] ??= Splash(level, look % 4).Enlarge(Scale);

    private static Sprite Splash(int level, int variant)
    {
        var c = new PixelCanvas(TileWidth, TileHeight);
        for (var i = 0; i < 1 + level * 2; i++)
        {
            var dice = MapGenerator.Hash(610, variant, i);
            double r = i == 0 ? 0.8 + level * 0.8 : 0.8;
            c.Ball(i == 0 ? 8 : 3 + dice % 10, i == 0 ? 6 : 2 + dice / 16 % 8, r * 1.4, r, 0x9A3A32, 0x7E2A26);
        }
        return Faint(c.Done(), 0xB0);
    }

    // ---------- Tocha ----------

    private Sprite[]? _torchFire;
    public Sprite TorchFire(int frame) => (_torchFire ??= [.. Enumerable.Range(0, 3).Select(i => TorchFlame(i).Enlarge(Scale))])[frame % 3];

    private static Sprite TorchFlame(int frame)
    {
        var c = new PixelCanvas(8, 9);
        c.Taper(4, 1 + frame % 2, 7 - frame % 2, 0.6, 2.8, (_, _) => 0xE8552D); c.Dot(3 + frame, 0, 0xE8552D);
        c.Taper(4, 4, 4, 0.6, 1.8, (_, _) => 0xFFD979);
        return c.Done(-4, 14);
    }

    private static Sprite Torch()
    {
        var c = new PixelCanvas(16, 26);
        c.Box(7, 9, 2, 13, Wood[1]); c.Box(7, 9, 1, 13, Wood[0]);
        c.Box(6, 7, 4, 3, Grey[2]); c.Box(6, 7, 4, 1, Grey[1]);
        c.Taper(8, 1, 6, 0.6, 2.6, (_, _) => 0xE8552D); c.Taper(8, 4, 3, 0.6, 1.6, (_, _) => 0xFFD979);
        c.Ball(6, 22, 2.2, 1.6, Grey[0], Grey[1], Grey[2]); c.Ball(10, 22, 2.2, 1.6, Grey[1], Grey[2], Grey[3]);
        return c.Outline().Shadow(8, 23, 5, 1.8).Done(0, 14);
    }

    private static Sprite SmallSite()
    {
        var c = new PixelCanvas(16, 14);
        c.Ball(8, 9, 5, 3, 0x94704F, 0x7A5A40);
        c.Box(4, 4, 1, 6, Wood[0]); c.Box(11, 4, 1, 6, Wood[2]); c.Box(4, 6, 8, 1, Wood[1]);
        return c.Outline().Done(0, 2);
    }
}
