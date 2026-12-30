namespace EzProtec.UI.Rts;

/// <summary>Os cinco primeiros na ordem de <see cref="Core.Rts.Resource"/>.</summary>
internal enum GameIcon { Food, Wood, Stone, Metal, Hide, People, Idle, Everyone, Stop, Demolish, NewPerson, LessPerson, NextEra, Fish, Mine, Soil, Ore, Grow, Chop, Build, Erase, Areas, Priority, Study, Basket, Water, Cart, House, Cow, Rope, Bow, Fence, Pasture, Net, Shirt, Boat, Bridge, Travel, View, Shield, Heart, Star, Bolt, Halo, Scroll, Moon, Sapling, Clear, Club, Knife, Crown, Mood }

/// <summary>Ícones das barras, desenhados por código como o resto.</summary>
internal static class GameIcons
{
    private static readonly uint[] Skin = [0xF2C49B, 0xC98F6B], Blue = [0x7FB8FF, 0x3B7DE0, 0x24509E], Red = [0xFF9A8A, 0xD9463A, 0x8E2520];

    /// <summary>Largura do ícone ampliado por um número inteiro até caber no espaço, para não borrar nem entortar os pixels.</summary>
    public static int Fit(Image icon, int room) => icon.Width * Math.Max(1, room / Math.Max(icon.Width, icon.Height));

    private static void Person(PixelCanvas c, double x, int y, uint[] shirt)
    {
        c.Ball(x, y + 6.5, 3.6, 3.4, shirt);
        c.Ball(x, y + 1.5, 2.3, 2.3, Skin);
        c.Box((int)(x - 2), y - 1, 4, 2, 0x6B3F2A);
    }

    public static Bitmap Draw(GameIcon icon)
    {
        var small = icon <= GameIcon.People;
        var c = small ? new PixelCanvas(12, 12) : new PixelCanvas(16, 16);
        switch (icon)
        {
            case GameIcon.Food: c.Ball(6, 7, 4, 4, 0xFF8FA6, 0xE8436A, 0xB4244E); c.Box(6, 1, 1, 3, 0x643C28); c.Box(7, 1, 3, 2, 0x63B03E); break;
            case GameIcon.Wood: c.Box(1, 5, 9, 5, 0x8E5A36); c.Box(1, 5, 9, 1, 0xB98050); c.Ball(9, 7.5, 2, 2.6, 0xF0D2A4, 0xD9A94C); break;
            case GameIcon.Stone: c.Ball(6, 6.5, 4.8, 4, 0xD9DCE0, 0xA9AFB8, 0x7B828F, 0x565C6B); break;
            case GameIcon.Metal: c.Taper(6, 3, 7, 2.5, 5, (x, j) => j == 0 ? 0xFFF0B0u : x < 5 ? 0xF2C86Bu : 0xC08428u); break;
            case GameIcon.Hide: c.Taper(6, 2, 8, 3, 4.5, (x, j) => x < 5 ? 0xE0B888u : 0xB98050u); c.Box(1, 2, 2, 2, 0xE0B888); c.Box(9, 2, 2, 2, 0xB98050); c.Box(1, 9, 2, 2, 0xB98050); c.Box(9, 9, 2, 2, 0x8E5A36); c.Ball(6, 6, 2, 2, 0xFFFDF4, 0xEFE8D8); break;
            case GameIcon.People: c.Ball(6, 3.5, 2.4, 2.5, Skin); c.Ball(6, 9.5, 4, 3.4, Blue); break;
            case GameIcon.Idle:
                Person(c, 6, 5, Blue);
                Zed(9, 1, 5); Zed(11, 8, 3);
                break;
            case GameIcon.Everyone:
                Person(c, 4, 3, [0x8FE9D5, 0x2FAE93, 0x1A6B5B]); Person(c, 12, 3, [0xFFE07A, 0xE0A81E, 0x96690B]);
                c.Outline(); Person(c, 8, 6, Blue);
                break;
            case GameIcon.Stop:
                c.Taper(8, 2, 3, 3, 6, (_, _) => Red[0]); c.Box(2, 5, 12, 6, Red[1]); c.Taper(8, 11, 3, 6, 3, (_, _) => Red[2]);
                c.Box(4, 7, 8, 2, 0xFFFFFF);
                break;
            case GameIcon.Demolish:
                for (var i = 0; i < 9; i++) { c.Dot(3 + i, 13 - i, 0x8E5A36); c.Dot(4 + i, 13 - i, 0xB98050); }
                for (var i = 0; i < 6; i++) { c.Dot(7 + i, 1 + i, 0xD9DCE0); c.Dot(7 + i, 2 + i, 0xA9AFB8); c.Dot(8 + i, 1 + i, 0xA9AFB8); c.Dot(6 + i, 2 + i, 0x7B828F); c.Dot(6 + i, 3 + i, 0x7B828F); }
                break;
            case GameIcon.NewPerson:
                Person(c, 6, 5, Blue);
                c.Box(12, 2, 2, 6, 0x7CCB5E); c.Box(10, 4, 6, 2, 0x7CCB5E); c.Box(12, 2, 1, 5, 0xB6F09A); c.Box(10, 4, 5, 1, 0xB6F09A);
                break;
            case GameIcon.LessPerson:
                Person(c, 6, 5, Blue);
                c.Box(10, 4, 5, 2, Red[0]);
                break;
            case GameIcon.NextEra:
                c.Taper(8, 1, 6, 0.6, 6.5, (_, j) => j < 3 ? 0xFFF0B0u : 0xF2B33Du); c.Box(6, 7, 4, 7, 0xC08428); c.Box(6, 7, 1, 7, 0xF2B33D);
                break;
            case GameIcon.Fish:
                c.Ball(6.5, 8, 5, 3.4, 0xF7C98A, 0xE3A15B, 0xB56B35);
                for (var i = 0; i < 4; i++) c.Box(11 + i, 8 - i, 1, i * 2 + 1, i < 2 ? 0xE3A15Bu : 0xB56B35u);
                c.Dot(4, 7, 0x2A1B22); c.Box(7, 7, 1, 3, 0xB56B35);
                break;
            case GameIcon.Mine:
                for (var i = 0; i < 10; i++) { c.Dot(3 + i, 13 - i, 0x8E5A36); c.Dot(4 + i, 13 - i, 0xB98050); }
                for (var i = 0; i < 7; i++) { c.Dot(5 + i, 2 + i * i / 12, 0xD9DCE0); c.Dot(13 - i * i / 12, 4 + i, 0xA9AFB8); c.Dot(5 + i, 3 + i * i / 12, 0xA9AFB8); c.Dot(12 - i * i / 12, 4 + i, 0x7B828F); }
                break;
            case GameIcon.Soil:
                c.Box(2, 8, 12, 6, 0x7A4E33); c.Box(2, 8, 12, 1, 0x63B03E); c.Box(4, 10, 2, 1, 0x94633F); c.Box(9, 12, 2, 1, 0x94633F);
                c.Box(7, 4, 1, 4, 0x3C8A38); c.Box(4, 3, 3, 2, 0x9BD655); c.Box(8, 2, 3, 2, 0x63B03E);
                break;
            case GameIcon.Ore:
                c.Ball(8, 9, 6, 5, 0xD9DCE0, 0xA9AFB8, 0x7B828F, 0x565C6B);
                foreach (var (x, y) in ((int, int)[])[(5, 7), (9, 6), (8, 10), (11, 9)]) { c.Box(x, y, 2, 2, 0xF2B33D); c.Dot(x, y, 0xFFF0B0); }
                break;
            case GameIcon.Grow:
                c.Box(2, 11, 12, 3, 0x7A4E33); c.Box(2, 11, 12, 1, 0x94633F);
                foreach (var x in (int[])[4, 8, 12]) { c.Box(x, 5, 1, 6, 0xD9A94C); c.Box(x - 1, 2, 2, 4, 0xF7DE7E); c.Box(x, 3, 1, 3, 0xD9A94C); }
                break;
            case GameIcon.Chop:
                for (var i = 0; i < 10; i++) { c.Dot(3 + i, 13 - i, 0x8E5A36); c.Dot(4 + i, 13 - i, 0xB98050); }
                c.Ball(9.5, 4.5, 3.6, 3, 0xD9DCE0, 0xA9AFB8, 0x7B828F);
                break;
            case GameIcon.Build:
                c.Box(7, 6, 2, 8, 0xB98050); c.Box(8, 6, 1, 8, 0x8E5A36);
                c.Box(3, 2, 9, 4, 0xA9AFB8); c.Box(3, 2, 9, 1, 0xD9DCE0); c.Box(12, 3, 2, 2, 0x7B828F);
                break;
            case GameIcon.Erase:
                for (var i = 0; i < 10; i++) { c.Box(3 + i, 3 + i, 2, 1, Red[1]); c.Box(3 + i, 12 - i, 2, 1, Red[0]); }
                break;
            case GameIcon.Areas:
                c.Box(2, 3, 12, 10, 0x63B03E); c.Box(3, 4, 10, 8, 0x9BD655);
                for (var i = 0; i < 12; i += 4) { c.Box(2 + i, 3, 2, 1, 0xFFFFFF); c.Box(2 + i, 12, 2, 1, 0xFFFFFF); }
                for (var i = 0; i < 10; i += 4) { c.Box(2, 3 + i, 1, 2, 0xFFFFFF); c.Box(13, 3 + i, 1, 2, 0xFFFFFF); }
                break;
            case GameIcon.Study:
                c.Box(1, 4, 14, 9, 0x8E5A36); c.Box(2, 3, 6, 9, 0xFFFFFF); c.Box(8, 3, 6, 9, 0xE6E2D6); c.Box(8, 3, 1, 9, 0xA9AFB8);
                for (var i = 0; i < 3; i++) { c.Box(3, 5 + i * 2, 4, 1, 0x7B828F); c.Box(10, 5 + i * 2, 3, 1, 0x7B828F); }
                break;
            case GameIcon.Basket:
                c.Box(4, 2, 8, 1, 0x8E5A36); c.Box(3, 3, 1, 4, 0x8E5A36); c.Box(12, 3, 1, 4, 0x8E5A36);
                c.Taper(8, 7, 7, 6.5, 5, (x, j) => (x + j) % 2 == 0 ? 0xD9A94Cu : 0xB5823Au); c.Box(2, 7, 12, 1, 0xF0CE7A);
                break;
            case GameIcon.Water:
                c.Taper(8, 1, 7, 0.6, 4.5, (x, _) => x < 8 ? 0x9AD0E4u : 0x4C98C4u); c.Ball(8, 9.5, 4.6, 4.5, 0x9AD0E4, 0x4C98C4, 0x2F6C9F);
                break;
            case GameIcon.Cart:
                c.Box(2, 5, 9, 5, 0xB98050); c.Box(2, 5, 9, 1, 0xE5C08E); c.Box(11, 6, 4, 1, 0x8E5A36); c.Box(2, 9, 9, 1, 0x643C28);
                c.Ball(6, 11.5, 2.6, 2.6, 0xA9AFB8, 0x565C6B); c.Dot(6, 11, 0xFFFFFF);
                break;
            case GameIcon.House:
                c.Box(3, 7, 10, 7, 0xEFE3C8); c.Box(7, 10, 3, 4, 0x8E5A36); c.Taper(8, 2, 6, 1, 7, (x, j) => j == 5 ? 0x8E2520u : x < 8 ? 0xFF9A8Au : 0xD9463Au);
                break;
            case GameIcon.Cow:
                c.Ball(8, 8, 4.5, 5, 0xFFFFFF, 0xEDE6DA, 0xC9BEB0); c.Ball(5.5, 6, 1.8, 2.2, 0x5A474B, 0x3E3035); c.Ball(8, 11.5, 3.4, 2.4, 0xF7C4BC, 0xE59A92);
                c.Box(2, 2, 2, 3, 0xE8DCC0); c.Box(12, 2, 2, 3, 0xE8DCC0); c.Dot(6, 7, 0xFFFFFF); c.Dot(10, 7, 0x2A1B22); c.Dot(7, 12, 0x8E3230); c.Dot(9, 12, 0x8E3230);
                break;
            case GameIcon.Rope:
                c.Ball(8, 6, 5.5, 4.5, 0xF3D9A0, 0xD9A94C, 0xA67A30); c.Ball(8, 6, 3, 2.2, 0x3A2C36); c.Box(11, 9, 2, 3, 0xD9A94C); c.Box(12, 11, 2, 3, 0xA67A30);
                break;
            case GameIcon.Bow:
                for (var i = 0; i < 13; i++) { c.Box(4 + (6 - Math.Abs(i - 6)) * (12 - Math.Abs(i - 6)) / 8, 1 + i, 2, 1, i < 6 ? 0xB98050u : 0x8E5A36u); c.Dot(4, 1 + i, 0xE6E2D6); }
                c.Box(2, 7, 11, 1, 0xE5C08E); c.Box(12, 6, 2, 3, 0xD9DCE0);
                break;
            case GameIcon.Fence:
                foreach (var x in (int[])[2, 7, 12]) { c.Box(x, 3, 2, 11, 0xB98050); c.Box(x + 1, 4, 1, 10, 0x8E5A36); }
                c.Box(1, 6, 14, 1, 0xE5C08E); c.Box(1, 10, 14, 1, 0xB98050);
                break;
            case GameIcon.Pasture:
                c.Box(1, 11, 14, 3, 0x7A4E33);
                foreach (var x in (int[])[2, 5, 8, 11]) { c.Box(x, 6, 1, 5, 0x3C8A38); c.Box(x + 1, 4, 1, 7, 0x63B03E); c.Box(x + 2, 7, 1, 4, 0x9BD655); }
                break;
            case GameIcon.Net:
                for (var i = 0; i < 12; i++) for (var j = 0; j < 12; j++) if ((i + j) % 4 == 0 || (i - j + 12) % 4 == 0) c.Dot(2 + i, 2 + j, i < 6 ? 0xF3D9A0u : 0xD9A94Cu);
                break;
            case GameIcon.Shirt:
                c.Box(4, 3, 8, 11, 0xD9463A); c.Box(1, 3, 3, 5, 0xFF9A8A); c.Box(12, 3, 3, 5, 0x8E2520); c.Box(6, 3, 4, 2, 0xF2C49B); c.Box(4, 11, 8, 2, 0xFFFDF4); c.Box(4, 5, 1, 6, 0xFF9A8A);
                break;
            case GameIcon.Travel:
                c.Ball(8, 6, 4.4, 4.4, 0xFF9A8A, 0xD9463A, 0x8E2520); c.Ball(8, 6, 1.6, 1.6, 0xFFFFFF); c.Taper(8, 9, 6, 2.6, 0.5, (_, _) => 0xB8362C);
                break;
            case GameIcon.View:
                c.Ball(8, 8, 6.6, 6.6, 0x7FC0E0, 0x4C98C4, 0x2F6C9F); c.Box(4, 5, 4, 3, 0x8FBF6A); c.Box(6, 8, 3, 3, 0x6FA24E); c.Box(10, 7, 3, 2, 0x8FBF6A);
                break;
            case GameIcon.Boat:
                c.Box(8, 1, 1, 9, 0x8E5A36); c.Taper(11, 2, 7, 0.6, 3.5, (_, _) => 0xFFFFFF); for (var i = 0; i < 4; i++) c.Box(1 + i, 10 + i, 14 - 2 * i, 1, i < 2 ? 0xB98050u : 0x8E5A36u);
                break;
            case GameIcon.Bridge:
                c.Box(1, 11, 14, 3, 0x4C98C4); c.Box(1, 6, 14, 3, 0xB98050); for (var i = 3; i < 15; i += 4) c.Box(i, 6, 1, 3, 0x8E5A36);
                c.Box(1, 3, 14, 1, 0xE5C08E); c.Box(2, 3, 1, 9, 0x8E5A36); c.Box(13, 3, 1, 9, 0x8E5A36);
                break;
            case GameIcon.Shield:
                c.Taper(8, 2, 12, 6, 0.6, (x, j) => j == 0 || x == 2 ? 0xD9DCE0u : x < 8 ? 0x3B7DE0u : 0x24509Eu); c.Box(7, 4, 2, 7, 0xF2B33D); c.Box(5, 6, 6, 2, 0xF2B33D);
                break;
            case GameIcon.Heart:
                // Desenhado linha a linha: redondo em cima, ponta no meio e um brilho só.
                string[] heart = ["..aaa..bbb..", ".awwaaabbbb.", "awwaaaabbbbc", "awaaaaabbbbc", "aaaaaabbbbbc", ".aaaaabbbbc.", "..aaabbbbc..", "...abbbbc...", "....bbbc....", ".....bc....."];
                c.Text(2, 3, heart, letter => letter switch { 'w' => 0xFFE3DCu, 'a' => 0xF07A6Au, 'b' => 0xD9463Au, _ => 0x9C2B24u });
                break;
            case GameIcon.Star:
                c.Taper(8, 1, 6, 0.6, 2, (_, _) => 0xFFE98A); c.Taper(8, 6, 4, 7, 3.4, (x, _) => x < 8 ? 0xFFE98Au : 0xF2B33Du); c.Box(4, 10, 3, 4, 0xF2B33D); c.Box(9, 10, 3, 4, 0xC08428);
                break;
            case GameIcon.Bolt:
                c.Box(8, 1, 4, 3, 0xFFF0B0); c.Box(6, 4, 4, 3, 0xFFE98A); c.Box(4, 7, 8, 2, 0xF2B33D); c.Box(7, 9, 3, 3, 0xF2B33D); c.Box(6, 12, 2, 3, 0xC08428);
                break;
            case GameIcon.Halo:
                Person(c, 8, 7, Blue); c.Box(4, 1, 8, 1, 0xFFE98A); c.Box(3, 2, 2, 1, 0xF2B33D); c.Box(11, 2, 2, 1, 0xF2B33D); c.Box(4, 3, 8, 1, 0xF2B33D);
                break;
            case GameIcon.Scroll:
                c.Box(3, 2, 10, 12, 0xF4EAD2); c.Box(2, 1, 12, 2, 0xD6B983); c.Box(2, 13, 12, 2, 0xD6B983); for (var i = 5; i < 12; i += 2) c.Box(5, i, i == 11 ? 4 : 6, 1, 0x8E5A36);
                break;
            case GameIcon.Moon:
                for (var y = 1; y < 15; y++) for (var x = 1; x < 15; x++) if ((x - 7.5) * (x - 7.5) + (y - 7.5) * (y - 7.5) < 42 && (x - 11) * (x - 11) + (y - 5.5) * (y - 5.5) > 30) c.Dot(x, y, x < 5 ? 0xFFF0B0u : 0xF2D27Au);
                break;
            case GameIcon.Sapling:
                c.Box(3, 12, 10, 2, 0x7A4E33); c.Box(3, 12, 10, 1, 0x94633F); c.Box(7, 6, 1, 6, 0x8E5A36); c.Ball(5, 5.5, 2.6, 2, 0x9BD655, 0x63B03E); c.Ball(10, 4, 3, 2.4, 0x9BD655, 0x63B03E, 0x3C8A38);
                break;
            case GameIcon.Clear:
                c.Box(5, 8, 6, 5, 0x8E5A36); c.Box(5, 8, 2, 5, 0xB98050); c.Ball(8, 8, 3.4, 1.8, 0xF0D2A4, 0xD9A94C); c.Box(3, 12, 3, 2, 0x8E5A36); c.Box(10, 12, 3, 2, 0x643C28);
                break;
            case GameIcon.Club:
                for (var i = 0; i < 6; i++) c.Box(3 + i, 12 - i, 2, 2, i < 2 ? 0x643C28u : 0x8E5A36u);
                c.Ball(10.5, 5.5, 3.6, 3.6, 0xC79A6B, 0x8E5A36, 0x643C28);
                break;
            case GameIcon.Knife:
                for (var i = 0; i < 4; i++) c.Box(3 + i, 12 - i, 2, 2, 0x8E5A36);
                for (var i = 0; i < 6; i++) { c.Box(7 + i, 8 - i, 3, 1, 0xD9DCE0); c.Dot(9 + i, 9 - i, 0x7B828F); }
                break;
            case GameIcon.Crown:
                c.Box(3, 9, 10, 4, 0xF2B33D); c.Box(3, 12, 10, 1, 0xB97A1E); c.Box(3, 9, 10, 1, 0xFFE98A);
                foreach (var x in (int[])[3, 7, 11]) { c.Box(x, 5, 2, 4, 0xF2B33D); c.Dot(x, 5, 0xFFE98A); c.Box(x, 3, 2, 2, x == 7 ? 0xD9463Au : 0x7FB8FFu); }
                break;
            case GameIcon.Mood:
                c.Ball(8, 8, 6, 6, 0xFFE98A, 0xF2B33D, 0xB97A1E); c.Box(5, 6, 1, 2, 0x5A3A28); c.Box(10, 6, 1, 2, 0x5A3A28); c.Dot(4, 9, 0x5A3A28); c.Dot(11, 9, 0x5A3A28); c.Dot(5, 10, 0x5A3A28); c.Dot(10, 10, 0x5A3A28); c.Box(6, 11, 4, 1, 0x5A3A28);
                break;
            case GameIcon.Priority:
                for (var i = 0; i < 3; i++) c.Box(3 + i * 4, 10 - i * 4, 3, 4 + i * 4, i == 0 ? 0xD9463Au : i == 1 ? 0xF2B33Du : 0x8CE36Bu);
                break;
        }
        return c.Outline().Done().ToBitmap();

        void Zed(int x, int y, int size)
        {
            c.Box(x, y, size, 1, 0xFFFFFF); c.Box(x, y + size - 1, size, 1, 0xFFFFFF);
            for (var i = 0; i < size; i++) c.Dot(x + size - 1 - i, y + i, 0xFFFFFF);
        }
    }
}
