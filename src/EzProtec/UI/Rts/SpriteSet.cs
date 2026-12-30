using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>
/// Todos os desenhos do jogo, feitos por código para não pesar no executável. Uma casa do mapa tem 16 x 12 pixels:
/// mais baixa que larga, como se vista de cima e um pouco de frente.
/// </summary>
internal sealed partial class SpriteSet
{
    public const int TileWidth = 16, TileHeight = 12;

    /// <summary>Uma cor por jogador: clara, média e escura.</summary>
    public static readonly uint[][] Teams =
    [
        [0x7FB8FF, 0x3B7DE0, 0x24509E], [0xFF9A8A, 0xD9463A, 0x8E2520], [0xFFE07A, 0xE0A81E, 0x96690B],
        [0xC9A0FF, 0x8C53D6, 0x57308F], [0x8FE9D5, 0x2FAE93, 0x1A6B5B], [0xFFB6E0, 0xD95BA5, 0x8E3269],
    ];

    public readonly int Scale;
    public readonly Sprite[] Trees, Sprouts, Berries, Stones, Metals, Fire, Tufts, Fruits, Fish, Logs;
    private readonly Sprite[] _soils, _water, _bases = [], _fringes = [];
    /// <summary>Paredes quebradas dos assentamentos abandonados.</summary>
    public readonly Sprite[] Ruins;
    public readonly Sprite Bush, Ring, FoeRing, TroopRing, AimRing, SoftRing, Ripple;
    /// <summary>[jogador][tipo]; a fogueira é o tipo 0 e o centro da aldeia, o último.</summary>
    private readonly Sprite?[,] _buildings;
    /// <summary>Criados quando aparecem; esvaziado se passar do limite, para o zoom de perto não encher a memória.</summary>
    private readonly Dictionary<int, Sprite> _villagers = [];
    private const int VillagerBytes = 16 << 20;
    public readonly Sprite Hungry, Alarm;
    private readonly Sprite[] _sites;
    private readonly Sprite[] _crops;

    /// <param name="solid">Chão desenhado por inteiro, de fora do Overlay. Senão ele é quase invisível, para não brigar com o print.</param>
    public SpriteSet(int scale, bool solid = false)
    {
        Scale = scale;
        Sprite[] Big(params Sprite[] sprites) => [.. sprites.Select(s => s.Enlarge(scale))];
        Trees = Big(Oak(0), Pine(0), Oak(1), Pine(1));
        Sprouts = Big(Sprout());
        Logs = Big(LogPile(1), LogPile(3));
        Berries = Big(BerryBush(true));
        Bush = BerryBush(false).Enlarge(scale);
        Stones = Big(Rocks(0, false), Rocks(1, false));
        Metals = Big(Rocks(0, true), Rocks(1, true));
        Fire = Big(Flames(0), Flames(1), Flames(2));
        Tufts = Big([.. from i in Enumerable.Range(0, 3) select solid ? Tuft(i) : Faint(Tuft(i), 0x50)]);
        Fruits = Big(FruitTree(false), FruitTree(true));
        Fish = solid ? Big(Shoal(0), Shoal(1)) : Big(Faint(Shoal(0), 0xA0), Faint(Shoal(1), 0xA0));
        _soils = Big([.. from ground in Enumerable.Range((int)Ground.Fertile, 4) from i in Enumerable.Range(0, 4) select solid ? Soil((Ground)ground, i) : Faint(Soil((Ground)ground, i), 0x38)]);
        _water = Big([.. from deep in (bool[])[false, true] from i in Enumerable.Range(0, 4) from edges in Enumerable.Range(0, 16) select Faint(Water(deep, i, edges), solid ? 0xF0u : 0x78u)]);
        if (solid)
        {
            _bases = Big([.. from ground in Enumerable.Range(0, 4) from i in Enumerable.Range(0, 4) select Base((Ground)ground, i)]);
            _fringes = Big([.. from ground in Enumerable.Range(0, 3) from side in Enumerable.Range(0, 4) from i in Enumerable.Range(0, 4) select Fringe((Ground)ground, side, i)]);
        }
        Ring = SelectionRing(0x8CFF6B).Enlarge(scale);
        FoeRing = SelectionRing(0xFF3B30).Enlarge(scale);
        TroopRing = SelectionRing(0xF2B33D).Enlarge(scale);
        Ruins = Big([.. from i in Enumerable.Range(0, 4) select Ruin(i)]);
        Ripple = Faint(Wake(), 0xC8).Enlarge(scale);
        AimRing = Target(0x8CFF6B).Enlarge(scale);
        SoftRing = Faint(Target(0xC8F59A), 0xD0).Enlarge(scale);
        _sites = Big(SmallSite(), Site(2), Site(3));
        _crops = Big([.. from stage in Enumerable.Range(0, 4) select Crop(stage)]);
        Hungry = HungerMark().Enlarge(scale);
        Alarm = AlarmMark().Enlarge(scale);
        _buildings = new Sprite?[Teams.Length, Rules.BuildingCount + 1];
    }

    // Os que dependem da cor do jogador são criados só quando aparecem.
    public Sprite Building(int owner, BuildingKind kind, int era)
    {
        var index = kind == BuildingKind.Center && era > 0 ? Rules.BuildingCount : (int)kind;
        return _buildings[owner, index] ??= Draw(kind, era, Teams[owner]).Enlarge(Scale);
    }

    /// <summary>Textura discreta do chão, do fértil ao vau. O comum não tem: mostra só o fundo.</summary>
    public Sprite SoilAt(Ground ground, int look) => _soils[((int)ground - 1) * 4 + look % 4];
    /// <param name="edges">Lados onde essa água termina: 1 cima, 2 baixo, 4 esquerda, 8 direita.</param>
    public Sprite WaterAt(bool deep, int look, int edges) => _water[(deep ? 64 : 0) + look % 4 * 16 + edges];

    /// <summary>Chão inteiro de uma casa; só no Modo Janela.</summary>
    public Sprite BaseAt(Ground ground, int look) => _bases[(int)ground * 4 + look % 4];
    /// <param name="side">De onde o solo vizinho avança: 0 cima, 1 baixo, 2 esquerda, 3 direita.</param>
    public Sprite FringeOf(Ground ground, int side, int look) => _fringes[((int)ground * 4 + side) * 4 + look / 4 % 4];

    public Sprite Site(BuildingKind kind) => _sites[Rules.Of(kind).Size - 1];
    /// <param name="stage">0 semeado, 3 maduro.</param>
    public Sprite CropOf(int stage) => _crops[stage];

    private readonly Dictionary<int, Sprite> _animals = [];
    private readonly Sprite?[] _fences = new Sprite?[32];
    private readonly Sprite?[] _signs = new Sprite?[3];

    /// <param name="step">0 parado; 1 e 2 andando; 3 e 4, só de gente, batendo.</param>
    public Sprite AnimalOf(AnimalKind kind, bool adult, int step, bool left, bool dead)
    {
        var key = (((int)kind * 2 + (adult ? 1 : 0)) * 5 + step) * 4 + (left ? 1 : 0) + (dead ? 2 : 0);
        if (_animals.TryGetValue(key, out var sprite)) return sprite;
        var drawn = kind > AnimalKind.Jaguar ? Foe(kind, step, dead) : dead ? Carcass(kind) : Beast(kind, adult, step);
        return _animals[key] = (left ? drawn.Flip() : drawn).Enlarge(Scale);
    }

    /// <param name="links">Lados com outra cerca: 1 cima, 2 baixo, 4 esquerda, 8 direita.</param>
    public Sprite FenceOf(int links, bool done) => _fences[links + (done ? 16 : 0)] ??= (done ? Fence(links) : Faint(Fence(links), 0x70)).Enlarge(Scale);

    private readonly Sprite?[] _bridges = new Sprite?[8];
    private Sprite? _boatRight, _boatLeft;

    /// <param name="ends">Lados onde a ponte termina na água e leva corrimão: 1 cima, 2 baixo.</param>
    public Sprite BridgeOf(int ends, bool done) => _bridges[ends + (done ? 4 : 0)] ??= (done ? Bridge(ends) : Faint(Bridge(ends), 0x70)).Enlarge(Scale);
    public Sprite BoatOf(bool left) => left ? _boatLeft ??= Boat().Flip().Enlarge(Scale) : _boatRight ??= Boat().Enlarge(Scale);

    /// <summary>Em cima do animal: 0 a capturar, 1 a caçar, 2 pronto para colher.</summary>
    public Sprite SignOf(int sign) => _signs[sign] ??= Sign(sign).Enlarge(Scale);

    public enum Pose { Stand, WalkA, WalkB, WorkA, WorkB, LoadStand, LoadA, LoadB }

    public Sprite Villager(int owner, Person who, Pose pose, bool left, bool child = false, Tool tool = Tool.None, Tip tip = Tip.Wood)
    {
        if (pose is not (Pose.WorkA or Pose.WorkB)) (tool, tip) = (Tool.None, Tip.Wood);
        var key = 0;
        foreach (var (value, limit) in ((int, int)[])[((int)tool, 14), ((int)tip, 3), (owner, Teams.Length), ((int)pose, 8), (left ? 1 : 0, 2), (who.Skin, Person.Skins), (who.Hair, Person.Hairs), (who.Length, 3), (who.Woman ? 1 : 0, 2), (who.Beard ? 1 : 0, 2), (child ? 1 : 0, 2)])
            key = key * limit + value;
        if (_villagers.TryGetValue(key, out var sprite)) return sprite;
        var drawn = Villager(Teams[owner], who, pose, child, tool, tip);
        sprite = (left ? drawn.Flip() : drawn).Enlarge(Scale);
        if (_villagers.Count * sprite.Pixels.Length * 4 > VillagerBytes) _villagers.Clear();
        return _villagers[key] = sprite;
    }

    // ---------- Natureza ----------

    private static readonly uint[] Leaves = [0x9BD655, 0x63B03E, 0x3C8A38, 0x256436], Needles = [0x6FBF73, 0x3F9159, 0x27694A, 0x184A3C];
    private static readonly uint[] Wood = [0xB98050, 0x8E5A36, 0x643C28], Grey = [0xD9DCE0, 0xA9AFB8, 0x7B828F, 0x565C6B];

    private static Sprite Oak(int variant)
    {
        var c = new PixelCanvas(20, 27);
        c.Box(8, 18, 4, 6, Wood[1]); c.Box(8, 18, 1, 6, Wood[0]); c.Box(11, 18, 1, 6, Wood[2]);
        if (variant == 0)
        {
            c.Ball(10, 13, 8.5, 6.5, Leaves[1], Leaves[2], Leaves[3]);
            c.Ball(6.5, 9.5, 5, 4.5, Leaves);
            c.Ball(13, 8.5, 5.5, 5, Leaves);
            c.Ball(9.5, 5.5, 5, 4, Leaves[0], Leaves[0], Leaves[1], Leaves[2]);
        }
        else
        {
            c.Ball(10, 12.5, 7.5, 7, Leaves[1], Leaves[2], Leaves[3]);
            c.Ball(12.5, 11, 5.5, 4.5, Leaves);
            c.Ball(8, 7, 5.5, 5, Leaves);
        }
        return c.Outline().Shadow(10, 23.5, 8, 3).Done(2, 14);
    }

    private static Sprite Pine(int variant)
    {
        var c = new PixelCanvas(20, 30);
        c.Box(9, 22, 3, 5, Wood[1]); c.Box(11, 22, 1, 5, Wood[2]);
        uint Tone(int x, int j) => Needles[Math.Clamp((x - 5 + j / 2 + (x * 5 + j * 3) % 3) / 4, 0, 3)];
        c.Taper(10, 13, 10, 3, variant == 0 ? 8 : 7, Tone);
        c.Taper(10, 7, 9, 2, variant == 0 ? 6.5 : 6, Tone);
        c.Taper(10, variant == 0 ? 1 : 3, 9, 0.6, 4.5, Tone);
        for (var x = 4; x < 17; x += 3) { c.Dot(x, 22, Needles[3]); c.Dot(x + 1, 15, Needles[3]); }
        return c.Outline().Shadow(10, 26.5, 7, 2.5).Done(2, 17);
    }

    /// <summary>Madeira cortada, à espera de alguém que a leve.</summary>
    private static Sprite LogPile(int count)
    {
        var c = new PixelCanvas(16, 12);
        foreach (var (x, y) in (((int, int)[])[(3, 7), (4, 4), (2, 5)])[..count])
        {
            c.Box(x, y, 9, 1, Wood[0]); c.Box(x, y + 1, 9, 1, Wood[1]); c.Box(x, y + 2, 9, 1, Wood[2]);
            c.Box(x + 8, y, 2, 3, 0xD9B27C); c.Dot(x + 8, y + 1, 0xA87B48);
        }
        return c.Outline().Shadow(8, 10, 6, 1.5).Done();
    }

    private static Sprite Sprout()
    {
        var c = new PixelCanvas(16, 12);
        c.Box(7, 6, 1, 4, Wood[1]);
        c.Ball(5.5, 5.5, 2.4, 1.8, Leaves[0], Leaves[1]); c.Ball(9.5, 4.5, 2.4, 1.8, Leaves[0], Leaves[1]);
        return c.Outline().Shadow(8, 10, 4, 1.5).Done();
    }

    /// <summary>Capim e flores no chão vazio: sem eles não se percebe a câmera andar, porque o fundo é fixo.</summary>
    private static Sprite Tuft(int variant)
    {
        var c = new PixelCanvas(16, 12);
        foreach (var (x, y) in variant == 1 ? [(4, 5), (10, 8)] : ((int, int)[])[(6 + variant, 6)])
        {
            c.Box(x, y, 1, 3, Leaves[2]); c.Box(x + 2, y - 1, 1, 4, Leaves[1]); c.Box(x + 4, y, 1, 3, Leaves[2]); c.Dot(x + 1, y + 2, Leaves[3]); c.Dot(x + 3, y + 2, Leaves[3]);
        }
        if (variant == 2) { c.Dot(9, 4, 0xFFFFFF); c.Dot(11, 4, 0xFFFFFF); c.Dot(10, 3, 0xFFFFFF); c.Dot(10, 5, 0xFFFFFF); c.Dot(10, 4, 0xF2B33D); }
        return c.Done();
    }

    /// <summary>O mesmo desenho, com no máximo esta opacidade.</summary>
    private static Sprite Faint(Sprite s, uint alpha) =>
        new(s.Width, s.Height, [.. s.Pixels.Select(p => p == 0 ? 0 : (p >> 24) * alpha / 255 << 24 | p & 0xFFFFFF)], s.AnchorX, s.AnchorY);

    // Tom principal, mais claro e mais escuro; apagados, para as peças se destacarem. Na ordem de Ground.
    private static readonly uint[][] Earth = [[0x8DA866, 0x99B472, 0x809B5B], [0x74964C, 0x82A457, 0x7A7548], [0xDCC794, 0xE6D4A6, 0xCDB680], [0x9FA19C, 0xABADA8, 0x8F918E]];

    private static uint EarthAt(Ground ground, int x, int y, int salt) =>
        PixelCanvas.Soften(0xFF000000 | Earth[(int)ground][Chance(x, y, salt, 7) ? 1 : Chance(y, x, salt + 1, 6) ? 2 : 0]);

    private static Sprite Base(Ground ground, int variant)
    {
        var p = new uint[TileWidth * TileHeight];
        for (var i = 0; i < p.Length; i++) p[i] = EarthAt(ground, i % TileWidth, i / TileWidth, 200 + (int)ground * 10 + variant);
        return new Sprite(TileWidth, TileHeight, p);
    }

    /// <summary>Beirada irregular de um solo sobre o vizinho, para o encontro não ser uma linha reta.</summary>
    private static Sprite Fringe(Ground ground, int side, int variant)
    {
        var p = new uint[TileWidth * TileHeight];
        var salt = 300 + (int)ground * 16 + side * 4 + variant;
        for (var y = 0; y < TileHeight; y++)
            for (var x = 0; x < TileWidth; x++)
            {
                var (along, depth) = side switch { 0 => (x, y), 1 => (x, TileHeight - 1 - y), 2 => (y, x), _ => (y, TileWidth - 1 - x) };
                if (depth < 1 + MapGenerator.Hash((uint)salt, along / 2, 0) % 4) p[y * TileWidth + x] = EarthAt(ground, x, y, salt);
            }
        return new Sprite(TileWidth, TileHeight, p);
    }

    private static bool Chance(int x, int y, int salt, int percent) => MapGenerator.Hash((uint)salt, x, y) % 100 < percent;

    private static Sprite Soil(Ground ground, int variant)
    {
        const uint alpha = 0xB0000000;
        var p = new uint[TileWidth * TileHeight];
        void Dot(int x, int y, uint color) => p[y * TileWidth + x] = PixelCanvas.Soften(color);
        var salt = (int)ground * 10 + variant;
        for (var y = 0; y < TileHeight; y++)
            for (var x = 0; x < TileWidth; x++)
                if (ground == Ground.Ford) Dot(x, y, 0x70000000 | (Chance(x, y, salt, 8) ? 0xBFE3EEu : 0x5FA9CCu));
                else if (ground == Ground.Sand && Chance(x, y, salt, 26)) Dot(x, y, alpha | (Chance(y, x, salt, 60) ? 0xEBD59Au : 0xC9AE6Eu));
                else if (ground == Ground.Fertile && Chance(x, y, salt, 9)) Dot(x, y, alpha | (Chance(y, x, salt, 65) ? 0x5E3F2Au : 0x5E9A3Eu));
                else if (ground == Ground.Rock && Chance(x, y, salt, 9)) Dot(x, y, alpha | (Chance(y, x, salt, 50) ? 0x8E95A2u : 0x646B7Au));
        // Pedrinhas: soltas na rocha, de apoio no vau.
        if (ground is Ground.Rock or Ground.Ford)
            for (var i = 0; i < (ground == Ground.Ford ? 3 : variant % 3); i++)
            {
                int x = 1 + i * 5 + (int)(MapGenerator.Hash(77, salt, i) % 3), y = 1 + (int)(MapGenerator.Hash(78, salt, i) % 8);
                Dot(x, y, 0xFFD0D4DA); Dot(x + 1, y, 0xFFA9AFB8); Dot(x + 2, y, 0xFFA9AFB8);
                Dot(x, y + 1, 0xFFA9AFB8); Dot(x + 1, y + 1, 0xFF7B828F); Dot(x + 2, y + 1, 0xFF565C6B);
            }
        return new Sprite(TileWidth, TileHeight, p);
    }

    /// <summary>Água um pouco transparente, com espuma e cantos redondos na margem; a funda se mistura com a rasa.</summary>
    private static Sprite Water(bool deep, int variant, int edges)
    {
        const uint alpha = 0xC8000000;
        var p = new uint[TileWidth * TileHeight];
        for (var y = 0; y < TileHeight; y++)
            for (var x = 0; x < TileWidth; x++)
            {
                // Distância até a margem em cada direção; longe se não há margem ali.
                int v = Math.Min((edges & 1) != 0 ? y : 9, (edges & 2) != 0 ? TileHeight - 1 - y : 9);
                int h = Math.Min((edges & 4) != 0 ? x : 9, (edges & 8) != 0 ? TileWidth - 1 - x : 9);
                var near = v < 5 && h < 5 ? Math.Min(Math.Min(v, h), v + h - 3) : Math.Min(v, h);
                uint color;
                if (deep) color = near < 1 || near < 3 && (x + y) % 2 == 0 ? 0x4C98C4u : 0x2F6C9Fu;
                else if (near < 0) continue;
                else color = near == 0 ? 0xCBEAF0u : near == 1 && Chance(x, y, 5, 50) ? 0x86C3DBu : 0x4C98C4u;
                p[y * TileWidth + x] = PixelCanvas.Soften(alpha | color);
            }
        // Ondinhas em metade dos quadros: trocar de quadro faz a água cintilar.
        if (variant % 2 == 0)
            for (var i = 0; i < 4; i++) p[(3 + variant * 2) * TileWidth + 4 + variant * 2 + i] = PixelCanvas.Soften(alpha | (deep ? 0x5B9CC6u : 0x9AD0E4u));
        return new Sprite(TileWidth, TileHeight, p);
    }

    /// <summary>Peixes vistos de cima, logo abaixo da superfície.</summary>
    private static Sprite Shoal(int frame)
    {
        var c = new PixelCanvas(16, 12);
        void One(int x, int y, bool left)
        {
            for (var i = 0; i < 5; i++) c.Dot(left ? x + i : x + 4 - i, y, i == 0 ? 0xF4F8FAu : 0xE3A15Bu);
            for (var i = 1; i < 4; i++) c.Dot(left ? x + i : x + 4 - i, y + 1, 0xB56B35);
            c.Dot(left ? x + 6 : x - 2, y - 1 + frame, 0xE3A15B); c.Dot(left ? x + 5 : x - 1, y, 0xB56B35); c.Dot(left ? x + 6 : x - 2, y + 1, 0xB56B35);
        }
        One(2 + frame, 3, true); One(8 - frame, 8, false);
        return c.Done();
    }

    private static Sprite FruitTree(bool full)
    {
        var c = new PixelCanvas(20, 24);
        c.Box(9, 15, 3, 6, Wood[1]); c.Box(9, 15, 1, 6, Wood[0]); c.Box(11, 15, 1, 6, Wood[2]);
        c.Ball(10, 10, 8, 6, 0x8FCB62, 0x5BA34A, 0x377A3E); c.Ball(10, 6.5, 6, 4.5, 0xB4E07A, 0x8FCB62, 0x5BA34A);
        if (full)
            foreach (var (x, y) in ((int, int)[])[(5, 8), (9, 5), (13, 7), (7, 12), (11, 10), (15, 11), (3, 11), (12, 13)])
            {
                c.Dot(x, y, 0xFFC45A); c.Dot(x + 1, y, 0xF08A2C); c.Dot(x, y + 1, 0xF08A2C); c.Dot(x + 1, y + 1, 0xB4561C);
            }
        return c.Outline().Shadow(10, 20.5, 7, 2.5).Done(2, 11);
    }

    private static Sprite SelectionRing(uint color)
    {
        var c = new PixelCanvas(16, 9);
        for (var i = 0; i < 64; i++) c.Dot((int)(8 + Math.Cos(i * Math.PI / 32) * 6.9), (int)(4.5 + Math.Sin(i * Math.PI / 32) * 3.4), color);
        return c.Done(0, -4);
    }

    /// <summary>Marca um destino. Mais larga que a de seleção e com contorno, para aparecer em volta de uma árvore ou pedra.</summary>
    private static Sprite Target(uint color)
    {
        var c = new PixelCanvas(24, 14);
        for (var i = 0; i < 96; i++) foreach (var wide in (double[])[0, 0.9]) c.Dot((int)(12 + Math.Cos(i * Math.PI / 48) * (9.6 - wide)), (int)(7 + Math.Sin(i * Math.PI / 48) * (4.8 - wide)), color);
        return c.Outline().Done(4, -1);
    }

    /// <summary>Água em volta das pernas de quem atravessa a pé.</summary>
    private static Sprite Wake()
    {
        var c = new PixelCanvas(16, 7);
        c.Ball(8, 3.5, 6, 2.6, 0x6FB0D0, 0x5C9FC4); c.Box(3, 1, 4, 1, 0xDDF0F8); c.Box(10, 2, 3, 1, 0xDDF0F8); c.Box(5, 5, 6, 1, 0xBFE0EE);
        return c.Done(0, -4);
    }

    private static Sprite BerryBush(bool full)
    {
        var c = new PixelCanvas(18, 16);
        c.Ball(6, 9, 5, 4.5, Leaves); c.Ball(12, 9.5, 5, 4.5, Leaves); c.Ball(9, 6, 5, 4, Leaves[0], Leaves[1], Leaves[2]);
        if (full)
            foreach (var (x, y) in ((int, int)[])[(4, 8), (7, 5), (10, 7), (13, 8), (7, 10), (11, 11), (14, 11), (4, 11), (11, 4)])
            {
                c.Dot(x, y, 0xE8436A); c.Dot(x + 1, y, 0xB4244E); c.Dot(x, y + 1, 0xB4244E); c.Dot(x + 1, y + 1, 0x7E1539);
            }
        return c.Outline().Shadow(9, 13, 8, 2.5).Done(1, 4);
    }

    private static Sprite Rocks(int variant, bool metal)
    {
        var c = new PixelCanvas(18, 16);
        uint[] tones = metal ? [0xC2A08C, 0x8D6A60, 0x64484A, 0x432F38] : Grey;
        if (variant == 0) { c.Ball(11, 7.5, 5.5, 5.5, tones); c.Ball(5.5, 10, 4.5, 3.5, tones); c.Ball(12.5, 12, 3, 2, tones); }
        else { c.Ball(7, 7.5, 5.5, 5, tones); c.Ball(13, 10, 3.8, 3.8, tones); c.Ball(5, 12, 3, 2, tones); }
        if (metal)
            foreach (var (x, y) in ((int, int)[])[(6, 6), (10, 5), (12, 9), (5, 10), (9, 9), (13, 6)])
            {
                c.Dot(x, y, 0xFFF0B0); c.Dot(x + 1, y, 0xF2B33D); c.Dot(x, y + 1, 0xF2B33D); c.Dot(x + 1, y + 1, 0xA86A1C);
            }
        else { c.Dot(9, 6, Grey[3]); c.Dot(10, 7, Grey[3]); c.Dot(10, 8, Grey[3]); c.Dot(5, 9, Grey[3]); }
        return c.Outline().Shadow(9, 13, 8.5, 2.5).Done(1, 4);
    }

    // ---------- Construções ----------

    private static Sprite Draw(BuildingKind kind, int era, uint[] team) => kind switch
    {
        BuildingKind.Center => era == 0 ? Camp(team) : Hall(team),
        BuildingKind.Hut => Hut(team),
        BuildingKind.Storage => Storage(team),
        BuildingKind.House => House(team),
        BuildingKind.Workshop => Workshop(team),
        BuildingKind.Mine => Mine(team),
        BuildingKind.School => School(team),
        BuildingKind.Dock => Dock(team),
        BuildingKind.Camp => Tent(team),
        BuildingKind.Shrine => Shrine(team),
        BuildingKind.Temple => Temple(team),
        BuildingKind.Torch => Torch(),
        BuildingKind.Bench => Bench(team),
        BuildingKind.Hall => FeastHall(team),
        BuildingKind.Tower => Tower(team),
        BuildingKind.Barricade => Barricade(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static void Flag(PixelCanvas c, int x, int y, uint[] team)
    {
        c.Box(x, y, 1, 11, Wood[2]);
        c.Box(x + 1, y, 6, 4, team[1]); c.Box(x + 1, y, 6, 1, team[0]); c.Box(x + 5, y + 3, 2, 1, team[2]);
        c.Dot(x + 6, y + 4, team[2]);
    }

    private static uint Plank(int x, int y) => (x % 4 == 3 ? Wood[2] : (x / 4 + y / 3) % 3 == 0 ? Wood[0] : Wood[1]);
    private static uint Thatch(int x, int j) => ((uint[])[0xF0CE7A, 0xD9A94C, 0xB5823A, 0x8B5E2E])[Math.Clamp((j * 2 + (x * 7 + j * 5) % 7) / 8, 0, 3)];

    /// <summary>Acampamento de 3 x 3 casas: barraca, troncos em volta e o círculo de pedras onde fica o fogo.</summary>
    private static Sprite Camp(uint[] team)
    {
        var c = new PixelCanvas(48, 44);
        // Barraca de couro, atrás.
        c.Taper(13, 4, 17, 1, 11, (x, j) => x < 13 ? (j + x) % 6 == 0 ? 0xD9B88Au : 0xE8CFA0u : (j + x) % 6 == 0 ? 0xA87C54u : 0xBE9468u);
        c.Taper(13, 11, 10, 0.6, 3.5, (_, _) => 0x3A2630);
        c.Box(11, 1, 1, 4, Wood[2]); c.Box(15, 1, 1, 4, Wood[2]); c.Dot(12, 4, Wood[1]); c.Dot(14, 4, Wood[1]);
        c.Box(3, 18, 7, 2, team[1]); c.Box(17, 18, 7, 2, team[2]);
        Flag(c, 35, 6, team);
        // Lenha empilhada.
        for (var i = 0; i < 3; i++) { c.Box(35 - i, 19 + i * 3, 9, 3, Wood[i % 2]); c.Dot(35 - i, 20 + i * 3, 0xE5C08E); c.Dot(36 - i, 20 + i * 3, 0xE5C08E); }
        // Troncos para sentar.
        c.Box(4, 32, 8, 4, Wood[1]); c.Box(4, 32, 8, 1, Wood[0]); c.Box(4, 32, 2, 4, 0xE5C08E);
        c.Box(37, 34, 8, 4, Wood[1]); c.Box(37, 34, 8, 1, Wood[0]); c.Box(43, 34, 2, 4, 0xE5C08E);
        // Pedras em volta do fogo.
        for (var i = 0; i < 12; i++)
        {
            var angle = i * Math.PI / 6;
            c.Ball(24 + Math.Cos(angle) * 8, 34 + Math.Sin(angle) * 5, 2, 1.7, Grey[0], Grey[1], Grey[2]);
        }
        c.Ball(24, 34, 6, 3.2, 0x4A3436, 0x33232B);
        return c.Outline().Shadow(13, 21, 13, 3).Shadow(24, 36, 12, 6).Shadow(38, 28, 8, 2).Done(0, 8);
    }

    /// <summary>Fogo do acampamento, desenhado por cima dele; ancorado no mesmo canto.</summary>
    private static Sprite Flames(int frame)
    {
        var c = new PixelCanvas(14, 18);
        c.Box(2, 14, 10, 2, Wood[1]); c.Box(4, 13, 6, 1, Wood[0]);
        int sway = frame - 1, tall = frame == 1 ? 1 : 0;
        c.Taper(7, 4 - tall, 11 + tall, 0.6, 4.6, (_, _) => 0xE8552D);
        c.Box(7 + sway, 2 - tall, 1, 3, 0xE8552D); c.Dot(3 + frame * 3, 4, 0xE8552D);
        c.Taper(7 + sway, 7, 8, 0.6, 3.2, (_, _) => 0xF9A03F);
        c.Taper(7, 10, 5, 0.6, 2, (_, _) => 0xFFE98A);
        return c.Done(-17, -11);
    }

    private static Sprite Hut(uint[] team)
    {
        var c = new PixelCanvas(34, 34);
        for (var x = 7; x < 27; x++) c.Box(x, 19, 1, 11 - (Math.Abs(x - 17) > 8 ? 1 : 0), x < 11 ? 0xE2C79Bu : x < 20 ? 0xCDAA7Au : 0xA17F59u);
        for (var x = 9; x < 27; x += 4) c.Box(x, 20, 1, 9, 0x8D6A48);
        c.Box(14, 21, 6, 9, 0x3A2630); c.Box(14, 21, 6, 2, team[1]); c.Box(14, 21, 3, 1, team[0]);
        c.Taper(17, 3, 18, 1.5, 15, Thatch);
        for (var x = 3; x < 31; x += 3) c.Dot(x, 21, 0x8B5E2E);
        c.Box(15, 1, 4, 3, 0x8B5E2E); c.Box(15, 1, 2, 1, 0xF0CE7A);
        return c.Outline().Shadow(17, 30, 14, 3).Done(1, 9);
    }

    private static Sprite Storage(uint[] team)
    {
        var c = new PixelCanvas(34, 34);
        // Barracão aberto na frente.
        for (var x = 4; x < 30; x++) for (var y = 13; y < 30; y++) c.Dot(x, y, y < 24 ? 0x4A3436u : 0x6B4B3Au);
        c.Box(4, 13, 2, 17, Wood[0]); c.Box(28, 13, 2, 17, Wood[2]);
        // Caixote, saco e barril.
        c.Box(7, 21, 8, 8, Wood[0]); c.Box(7, 21, 8, 1, 0xDDAA74); c.Box(7, 28, 8, 1, Wood[2]); c.Box(10, 22, 2, 6, Wood[1]);
        c.Ball(18.5, 25.5, 3, 3.8, 0xF1DFB4, 0xD6B983, 0xA98A5A); c.Box(18, 21, 1, 2, 0xA98A5A);
        c.Box(23, 20, 5, 9, Wood[1]); c.Box(23, 20, 1, 9, Wood[0]); c.Box(23, 22, 5, 1, Grey[2]); c.Box(23, 26, 5, 1, Grey[2]);
        c.Taper(17, 4, 11, 12, 15.5, (x, j) => j % 4 == 3 ? Wood[2] : Plank(x, j));
        c.Box(3, 15, 28, 1, team[1]); c.Box(3, 16, 28, 1, team[2]);
        return c.Outline().Shadow(17, 30, 15, 3).Done(1, 9);
    }

    private static Sprite House(uint[] team)
    {
        var c = new PixelCanvas(34, 38);
        c.Box(5, 18, 24, 16, 0xEFE3C8); c.Box(23, 18, 6, 16, 0xCDBB9A);
        c.Box(5, 30, 24, 4, Grey[2]); for (var x = 5; x < 29; x += 5) { c.Box(x, 30, 4, 2, Grey[1]); c.Box(x + 2, 32, 2, 1, Grey[3]); }
        c.Box(5, 18, 1, 16, Wood[1]); c.Box(28, 18, 1, 16, Wood[2]); c.Box(5, 24, 24, 1, Wood[1]);
        c.Box(14, 23, 6, 11, Wood[1]); c.Box(14, 23, 1, 11, Wood[0]); c.Box(19, 23, 1, 11, Wood[2]); c.Dot(18, 29, 0xF2B33D);
        c.Box(7, 25, 5, 4, 0xFFD979); c.Box(9, 25, 1, 4, Wood[1]); c.Box(22, 25, 5, 4, 0xFFD979); c.Box(24, 25, 1, 4, Wood[1]);
        c.Box(24, 1, 4, 9, Grey[1]); c.Box(27, 1, 1, 9, Grey[3]); c.Box(24, 1, 4, 1, Grey[0]);
        c.Taper(17, 4, 16, 10, 15.5, (x, j) => j == 0 ? team[0] : j % 4 == 3 ? team[2] : (x + j / 4 * 2) % 4 == 0 ? team[2] : x < 12 ? team[0] : team[1]);
        return c.Outline().Shadow(17, 34, 15, 3).Done(1, 13);
    }

    /// <summary>Morro de pedra com a entrada escorada em madeira e um carrinho de minério.</summary>
    private static Sprite Mine(uint[] team)
    {
        var c = new PixelCanvas(34, 36);
        c.Ball(10, 22, 9, 10, Grey); c.Ball(24, 23, 9, 9.5, Grey); c.Ball(17, 15, 10.5, 11, Grey); c.Ball(17, 26, 14, 7, Grey[1], Grey[2], Grey[3]);
        foreach (var (x, y) in ((int, int)[])[(9, 13), (22, 10), (26, 20), (5, 22)]) { c.Box(x, y, 2, 2, 0xF2B33D); c.Dot(x, y, 0xFFF0B0); c.Dot(x + 1, y + 1, 0xA86A1C); }
        c.Box(11, 19, 12, 14, 0x241A22);
        c.Box(10, 18, 2, 15, Wood[0]); c.Box(22, 18, 2, 15, Wood[2]); c.Box(8, 16, 18, 3, Wood[1]); c.Box(8, 16, 18, 1, Wood[0]);
        c.Box(14, 19, 6, 3, team[1]); c.Box(14, 19, 6, 1, team[0]);
        c.Box(13, 27, 9, 4, Grey[2]); c.Box(13, 27, 9, 1, Grey[0]); c.Ball(17.5, 26, 3.6, 2, 0xF2C86B, 0xC08428);
        c.Box(14, 31, 2, 2, 0x35242A); c.Box(19, 31, 2, 2, 0x35242A);
        return c.Outline().Shadow(17, 32, 15.5, 3).Done(1, 11);
    }

    /// <summary>Casa do saber: pequena torre redonda, com um livro na placa e uma lanterna acesa no alto.</summary>
    private static Sprite School(uint[] team)
    {
        var c = new PixelCanvas(34, 42);
        for (var x = 7; x < 27; x++) c.Box(x, 17, 1, 20 - (Math.Abs(x - 17) > 8 ? 1 : 0), x < 11 ? 0xF4EAD2u : x < 21 ? 0xE2D2B0u : 0xBBA685u);
        for (var y = 20; y < 36; y += 5) for (var x = 8 + y % 2 * 3; x < 26; x += 6) c.Box(x, y, 3, 1, 0xC9B48E);
        c.Box(14, 28, 6, 9, Wood[1]); c.Box(14, 28, 1, 9, Wood[0]); c.Box(19, 28, 1, 9, Wood[2]); c.Dot(18, 33, 0xF2B33D);
        c.Box(9, 21, 3, 5, 0xFFD979); c.Box(22, 21, 3, 5, 0xFFD979);
        c.Box(12, 20, 10, 6, Wood[2]); c.Box(13, 21, 4, 4, 0xFFFFFF); c.Box(17, 21, 4, 4, 0xE6E2D6); c.Box(17, 21, 1, 4, 0xA9AFB8); c.Box(14, 22, 2, 1, 0x7B828F); c.Box(18, 22, 2, 1, 0x7B828F);
        c.Taper(17, 6, 12, 2, 12.5, (x, j) => j % 4 == 3 ? team[2] : (x + j / 4 * 2) % 5 == 0 ? team[2] : x < 14 ? team[0] : team[1]);
        c.Box(15, 2, 4, 4, 0xFFE98A); c.Box(15, 1, 4, 1, Wood[2]); c.Box(16, 0, 2, 1, Wood[1]);
        return c.Outline().Shadow(17, 37, 13, 3).Done(1, 16);
    }

    /// <summary>Barracão aberto: telhado de palha com bandeirinhas, mesa comprida e lanternas.</summary>
    private static Sprite FeastHall(uint[] team)
    {
        var c = new PixelCanvas(50, 52);
        c.Box(6, 24, 38, 21, 0x4A3436); c.Box(6, 40, 38, 5, 0x9C7A55);
        foreach (var x in (int[])[6, 24, 42]) { c.Box(x, 22, 3, 24, Wood[1]); c.Box(x, 22, 1, 24, Wood[0]); c.Box(x + 2, 22, 1, 24, Wood[2]); }
        c.Box(11, 36, 28, 3, Wood[0]); c.Box(11, 39, 28, 1, Wood[2]); c.Box(13, 40, 2, 4, Wood[2]); c.Box(35, 40, 2, 4, Wood[2]);
        foreach (var x in (int[])[13, 19, 31, 36]) { c.Box(x, 34, 3, 2, 0xD9463A); c.Dot(x, 34, 0xFF9A8A); }
        c.Ball(26, 34, 2.4, 1.8, 0xF0D2A4, 0xD9A94C);
        c.Taper(25, 4, 20, 34, 46, (x, j) => (x + j) % 5 == 0 ? 0xA9793Fu : j < 4 ? 0xF0D2A4u : j > 16 ? 0xB98A48u : 0xD9A94Cu);
        for (var x = 5; x < 45; x += 5) { var color = team[x / 5 % 3 == 0 ? 0 : x / 5 % 3 == 1 ? 1 : 2]; c.Box(x, 24, 3, 2, color); c.Dot(x + 1, 26, color); }
        foreach (var x in (int[])[15, 34]) { c.Box(x, 27, 2, 3, 0xFFD979); c.Dot(x, 27, 0xFFF0B0); }
        return c.Outline().Shadow(25, 45, 21, 4).Done(1, 9);
    }

    /// <summary>Tampo grosso sobre dois troncos, com uma clava e uma faca em cima e pedras no chão.</summary>
    private static Sprite Bench(uint[] team)
    {
        var c = new PixelCanvas(34, 34);
        c.Box(6, 20, 5, 9, Wood[1]); c.Box(6, 20, 1, 9, Wood[0]); c.Box(10, 20, 1, 9, Wood[2]); c.Box(23, 20, 5, 9, Wood[1]); c.Box(23, 20, 1, 9, Wood[0]); c.Box(27, 20, 1, 9, Wood[2]);
        for (var x = 3; x < 31; x++) c.Box(x, 12, 1, 7, x % 7 == 2 ? Wood[1] : Wood[0]);
        c.Box(3, 19, 28, 2, Wood[2]);
        c.Box(3, 12, 6, 7, team[1]); c.Box(3, 12, 6, 1, team[0]); c.Box(3, 19, 6, 4, team[2]);
        c.Box(11, 16, 5, 1, 0x643C28); c.Box(15, 14, 6, 3, 0x8E5A36); c.Box(15, 14, 6, 1, 0xC79A6B);
        c.Box(24, 13, 1, 3, 0x643C28); c.Box(25, 13, 4, 1, Grey[0]); c.Box(25, 14, 3, 1, Grey[2]);
        c.Ball(16, 28, 3.4, 2.2, Grey[0], Grey[1], Grey[2]); c.Ball(20, 29, 2, 1.4, Grey[1], Grey[2]);
        return c.Outline().Shadow(17, 29, 14, 3).Done(1, 9);
    }

    /// <summary>Quatro pernas altas de madeira, a plataforma e um telhado de palha.</summary>
    private static Sprite Tower(uint[] team)
    {
        var c = new PixelCanvas(34, 50);
        foreach (var x in (int[])[8, 23]) { c.Box(x, 20, 3, 25, Wood[1]); c.Box(x, 20, 1, 25, Wood[0]); c.Box(x + 2, 20, 1, 25, Wood[2]); }
        for (var i = 0; i < 12; i++) { c.Box(11 + i, 27 + i, 1, 2, Wood[2]); c.Box(22 - i, 27 + i, 1, 2, Wood[1]); }
        c.Box(5, 19, 24, 3, Wood[1]); c.Box(5, 19, 24, 1, Wood[0]); c.Box(5, 21, 24, 1, Wood[2]);
        for (var x = 6; x < 28; x++) c.Box(x, 14, 1, 5, Plank(x, 14));
        c.Box(12, 14, 9, 5, team[1]); c.Box(12, 14, 9, 1, team[0]);
        c.Box(7, 9, 2, 6, Wood[2]); c.Box(25, 9, 2, 6, Wood[2]); c.Box(9, 10, 16, 4, 0x3A2630);
        c.Taper(17, 2, 8, 2, 14, Thatch);
        foreach (var x in (int[])[9, 24]) c.Ball(x, 45, 3, 1.8, Grey[0], Grey[1], Grey[2]);
        return c.Outline().Shadow(17, 45, 14, 3).Done(1, 25);
    }

    /// <summary>Estacas cruzadas em cima de um tronco.</summary>
    private static Sprite Barricade()
    {
        var c = new PixelCanvas(18, 18);
        for (var i = 0; i < 4; i++)
        {
            var x = 2 + i * 4;
            c.Box(x, 4, 2, 10, Wood[i % 2]); c.Dot(x, 3, 0xE5C08E); c.Box(x + 1, 5, 1, 9, Wood[2]);
        }
        c.Box(1, 9, 16, 3, Wood[1]); c.Box(1, 9, 16, 1, Wood[0]); c.Box(1, 11, 16, 1, Wood[2]);
        return c.Outline().Shadow(9, 14, 8, 2).Done(1, 5);
    }

    private static Sprite Workshop(uint[] team)
    {
        var c = new PixelCanvas(50, 50);
        for (var x = 5; x < 45; x++) for (var y = 24; y < 46; y++) c.Dot(x, y, Plank(x, y));
        c.Box(5, 42, 40, 4, Grey[2]); for (var x = 5; x < 45; x += 6) c.Box(x, 42, 5, 2, Grey[1]);
        // Forja acesa à esquerda, porta larga à direita.
        c.Box(9, 30, 13, 14, Grey[1]); c.Box(9, 30, 13, 1, Grey[0]); c.Box(21, 30, 1, 14, Grey[3]);
        c.Box(12, 34, 7, 10, 0x3A2630); c.Box(13, 38, 5, 6, 0xE8552D); c.Box(14, 40, 3, 4, 0xFFE98A);
        c.Box(28, 29, 13, 17, 0x4A3436); c.Box(28, 29, 13, 1, Wood[0]); c.Box(27, 29, 1, 17, Wood[0]); c.Box(41, 29, 1, 17, Wood[2]);
        c.Box(31, 40, 8, 2, Grey[1]); c.Box(33, 42, 4, 2, Grey[2]); c.Box(32, 44, 6, 2, Grey[3]);
        c.Box(9, 2, 7, 14, Grey[1]); c.Box(9, 2, 2, 14, Grey[0]); c.Box(15, 2, 1, 14, Grey[3]); c.Box(8, 2, 9, 2, Grey[2]);
        c.Taper(25, 9, 17, 18, 23.5, (x, j) => j == 0 ? 0xC58A5Au : j % 5 == 4 ? 0x5A3A34u : (x + j / 5 * 3) % 6 == 0 ? 0x6E4538u : x < 18 ? 0xA8683Fu : 0x8B5237u);
        c.Box(30, 14, 11, 7, team[2]); c.Box(31, 15, 9, 5, team[1]); c.Box(34, 16, 4, 1, 0xFFFFFF); c.Box(35, 17, 1, 2, 0xFFFFFF);
        return c.Outline().Shadow(25, 46, 23, 3).Done(1, 13);
    }

    /// <summary>Centro da aldeia: salão de madeira e pedra, com torre e estandartes.</summary>
    private static Sprite Hall(uint[] team)
    {
        var c = new PixelCanvas(50, 60);
        c.Box(4, 32, 42, 24, 0xEFE3C8); c.Box(36, 32, 10, 24, 0xCDBB9A);
        for (var x = 4; x <= 45; x += 8) c.Box(x, 32, 2, 24, Wood[1]);
        c.Box(4, 40, 42, 1, Wood[1]);
        c.Box(4, 51, 42, 5, Grey[2]); for (var x = 4; x < 46; x += 6) { c.Box(x, 51, 5, 2, Grey[1]); c.Box(x + 3, 54, 3, 1, Grey[3]); }
        c.Box(20, 40, 11, 16, Wood[2]); c.Box(21, 41, 4, 15, Wood[1]); c.Box(26, 41, 4, 15, Wood[1]); c.Dot(24, 49, 0xF2B33D); c.Dot(26, 49, 0xF2B33D);
        foreach (var x in (int[])[8, 38]) { c.Box(x, 43, 4, 5, 0xFFD979); c.Box(x, 45, 4, 1, Wood[1]); }
        foreach (var x in (int[])[14, 33]) { c.Box(x, 34, 4, 11, team[1]); c.Box(x, 34, 1, 11, team[0]); c.Box(x + 1, 45, 2, 1, team[2]); c.Dot(x + 1, 38, 0xFFFFFF); c.Dot(x + 2, 38, 0xFFFFFF); }
        c.Taper(25, 16, 18, 18, 24, (x, j) => j == 0 ? 0xF0CE7Au : Thatch(x, j));
        // Torre no meio do telhado.
        c.Box(18, 9, 15, 13, 0xE2D2B0); c.Box(28, 9, 5, 13, 0xBBA685); c.Box(18, 21, 15, 1, Wood[2]);
        c.Box(23, 12, 5, 7, 0x3A2630); c.Box(24, 13, 3, 3, 0xF2B33D);
        c.Taper(25, 2, 9, 1, 10, (x, j) => j % 3 == 2 ? team[2] : x < 24 ? team[0] : team[1]);
        return c.Outline().Shadow(25, 56, 24, 3).Done(1, 23);
    }

    /// <summary>Santuário: pedra em pé sobre um altar, com pano da cor da religião e velas.</summary>
    private static Sprite Shrine(uint[] team)
    {
        var c = new PixelCanvas(34, 34);
        c.Ball(17, 27, 14, 5, Grey[1], Grey[2], Grey[3]);
        c.Box(9, 21, 16, 6, Grey[1]); c.Box(9, 21, 16, 1, Grey[0]); c.Box(22, 21, 3, 6, Grey[2]); c.Box(9, 26, 16, 1, Grey[3]);
        c.Taper(17, 3, 19, 4, 6.5, (x, j) => x < 14 ? Grey[0] : x < 20 ? Grey[1] : Grey[2]);
        c.Box(13, 20, 8, 7, team[1]); c.Box(13, 20, 2, 7, team[0]); c.Box(20, 20, 1, 7, team[2]); c.Box(13, 26, 8, 1, 0xF2B33D);
        foreach (var x in (int[])[5, 28]) { c.Box(x, 23, 2, 5, 0xF4EAD2); c.Box(x, 21, 2, 2, 0xFFD979); c.Dot(x, 20, 0xFFF0B0); }
        return c.Outline().Shadow(17, 30, 15, 3).Done(1, 9);
    }

    /// <summary>Templo: escada, colunas claras e frontão da cor da religião.</summary>
    private static Sprite Temple(uint[] team)
    {
        var c = new PixelCanvas(50, 56);
        c.Box(6, 24, 38, 24, 0xBBA685); c.Box(8, 26, 34, 20, 0x4A3436);
        c.Box(20, 30, 10, 18, Wood[2]); c.Box(21, 31, 4, 17, Wood[1]); c.Box(26, 31, 3, 17, Wood[1]); c.Box(23, 38, 1, 2, 0xF2B33D); c.Box(26, 38, 1, 2, 0xF2B33D);
        foreach (var x in (int[])[6, 14, 31, 39]) { c.Box(x, 25, 5, 23, 0xF4EAD2); c.Box(x + 3, 25, 2, 23, 0xD6C6A2); c.Box(x - 1, 24, 7, 2, 0xFFFDF4); c.Box(x - 1, 46, 7, 2, 0xE2D2B0); }
        for (var i = 0; i < 3; i++) { c.Box(4 - i, 48 + i * 2, 42 + 2 * i, 2, i % 2 == 0 ? Grey[1] : Grey[2]); c.Box(4 - i, 48 + i * 2, 42 + 2 * i, 1, Grey[0]); }
        c.Taper(25, 5, 17, 1, 23, (x, j) => j % 4 == 3 ? team[2] : x < 20 ? team[0] : team[1]);
        c.Taper(25, 10, 11, 1, 14, (_, _) => 0xF4EAD2);
        c.Box(2, 21, 46, 3, 0xF4EAD2); c.Box(2, 23, 46, 1, 0xBBA685);
        c.Box(24, 1, 2, 5, 0xF2B33D);
        return c.Outline().Shadow(25, 53, 24, 3).Done(1, 19);
    }

    /// <summary>Sol, lua, árvore, chama, olho e onda.</summary>
    private static readonly string[][] Emblems =
    [
        ["..a.a..", "a.aaa.a", ".aabaa.", "aabbbaa", ".aabaa.", "a.aaa.a", "..a.a.."], ["..aaa..", ".aab...", "aab....", "aab....", "aab...a", ".aaaaa.", "..aaa.."],
        ["..aaa..", ".aabaa.", "aabbbaa", ".aabaa.", "...b...", "...b...", "..bbb.."], ["...a...", "..aa...", "..aaa..", ".aabaa.", "aabbbaa", "aabbbaa", ".aaaaa."],
        [".......", "..aaa..", ".abbba.", "abbcbba", ".abbba.", "..aaa..", "......."], [".aa....", "abba..a", "a..abba", ".aa.aa.", "abba..a", "a..abba", "......."],
    ];
    private readonly Dictionary<int, Sprite> _emblems = [];

    /// <summary>Símbolo da religião, na cor dela.</summary>
    private Sprite? _crown;
    /// <summary>Sobre a cabeça de quem governa.</summary>
    public Sprite Crown => _crown ??= DrawCrown().Enlarge(Scale);

    private static Sprite DrawCrown()
    {
        var c = new PixelCanvas(9, 7);
        c.Box(1, 3, 7, 2, 0xF2B33D); c.Box(1, 3, 7, 1, 0xFFE98A);
        foreach (var x in (int[])[1, 4, 7]) c.Dot(x, 2, 0xFFE98A);
        c.Dot(4, 1, 0xD9463A); c.Dot(4, 4, 0xD9463A);
        return c.Outline().Done();
    }

    public Sprite EmblemOf(int symbol, int color)
    {
        if (_emblems.TryGetValue(symbol * 8 + color, out var sprite)) return sprite;
        var c = new PixelCanvas(9, 9);
        c.Text(1, 1, Emblems[symbol], letter => letter == 'a' ? Teams[color][1] : letter == 'b' ? Teams[color][0] : 0x1B1420);
        return _emblems[symbol * 8 + color] = c.Outline().Done().Enlarge(Scale);
    }

    /// <summary>Uma casa plantada: terra em sulcos e o que já cresceu nela.</summary>
    private static Sprite Crop(int stage)
    {
        var c = new PixelCanvas(16, 18);
        c.Box(0, 6, 16, 12, 0x7A4E33);
        for (var y = 7; y < 18; y += 4) { c.Box(0, y, 16, 1, 0x94633F); c.Box(0, y + 2, 16, 1, 0x5C3828); }
        for (var y = 9; y < 18; y += 4)
            for (var x = 1 + y % 8 / 4; x < 16; x += 3)
            {
                if (stage == 0) { c.Dot(x, y - 1, 0xD9C08A); continue; }
                c.Box(x, y - stage, 1, stage + 1, stage == 3 ? 0xD9A94Cu : Leaves[1]);
                c.Dot(x + 1, y - stage + 1, stage == 3 ? 0xF7DE7Eu : Leaves[0]);
                if (stage == 3) c.Dot(x, y - 4, 0xF7DE7E);
            }
        return c.Done(0, 6);
    }

    /// <summary>Balão com uma coxinha, sobre a cabeça de quem está com fome.</summary>
    private static Sprite AlarmMark()
    {
        var c = new PixelCanvas(11, 11);
        c.Box(4, 0, 3, 6, 0xFF5A48); c.Box(4, 0, 1, 6, 0xFF9A8A); c.Box(4, 7, 3, 2, 0xFF5A48);
        return c.Outline().Done(-3, 21);
    }

    private readonly Sprite?[] _treeMarks = new Sprite?[2];

    /// <summary>No pé da árvore a tirar, ou onde uma vai ser plantada.</summary>
    public Sprite TreeMark(bool plant)
    {
        if (_treeMarks[plant ? 1 : 0] is { } made) return made;
        var c = new PixelCanvas(16, 9);
        if (plant) { c.Box(7, 4, 1, 4, 0x8E5A36); c.Ball(6, 3, 2, 1.6, 0x9BD655, 0x63B03E); c.Ball(9.5, 2.5, 2, 1.8, 0x9BD655, 0x63B03E); }
        else for (var i = 0; i < 5; i++) { c.Box(5 + i, 2 + i, 2, 1, 0xFF6A5A); c.Box(5 + i, 6 - i, 2, 1, 0xFF6A5A); }
        return _treeMarks[plant ? 1 : 0] = c.Outline().Done(0, 0).Enlarge(Scale);
    }

    private static Sprite HungerMark()
    {
        var c = new PixelCanvas(11, 11);
        c.Ball(5.5, 5, 4.5, 4, 0xFFFFFF); c.Dot(5, 9, 0xFFFFFF);
        c.Ball(5, 4.5, 2.4, 2.2, 0xD98A4A, 0xA85A2A); c.Dot(7, 6, 0xF4E6D0); c.Dot(8, 7, 0xD8C8B0);
        return c.Outline().Done(-3, 21);
    }

    /// <summary>Canteiro de obras: terra batida, estacas e tábuas.</summary>
    private static Sprite Site(int size)
    {
        int w = size * TileWidth, h = size * TileHeight;
        var c = new PixelCanvas(w, h + 8);
        for (var y = 10; y < h + 6; y++) for (var x = 2; x < w - 2; x++) c.Dot(x, y, (x * 7 + y * 11) % 9 < 2 ? 0x7A5A40u : 0x94704Fu);
        foreach (var x in (int[])[2, w - 5]) foreach (var y in (int[])[2, h - 5]) { c.Box(x, y, 3, 11, Wood[0]); c.Box(x + 2, y, 1, 11, Wood[2]); }
        c.Box(3, 5, w - 6, 2, Wood[1]);
        for (var i = 0; i < 3; i++) c.Box(w / 2 - 7 + i, h / 2 + 3 + i * 2, 13, 2, Wood[i % 2]);
        return c.Outline().Done(0, 8);
    }

    // ---------- Colono ----------

    private static readonly uint[][] SkinTones = [[0xF7D3B0, 0xD6A07C], [0xF2C49B, 0xC98F6B], [0xDDA577, 0xB07A52], [0xB97F56, 0x8F5C3C], [0x8E5B3E, 0x6B4230], [0x6A4231, 0x4C2E24]];
    private static readonly uint[] HairTones = [0x2A2026, 0x4A2F24, 0x6B3F2A, 0xA5622F, 0xE0B45C, 0xB9B4B0];

    // De perfil, olhando para a direita: h cabelo, s pele, S pele na sombra, e olho.
    private static readonly string[][] Heads =
    [
        ["...hhhh...", "..hhhhhh..", "..hsssss..", "..ssesse..", "..sssssS..", "...ssSS..."],
        ["...hhhh...", "..hhhhhh..", "..hhsssh..", "..hsesse..", "..hssssS..", "...ssSS..."],
        ["...hhhh...", "..hhhhhhh.", ".hhhsssh..", ".hhsesse..", ".hhssssS..", ".hhssSS..."],
    ];
    private static readonly string[] Body =
    [
        "..attttb..",
        ".sattttbS.",
        ".sattttbS.",
        "..kkkkkk..",
        "..attttb..",
    ];

    /// <param name="armed">Leva a ferramenta também andando.</param>
    private static Sprite Villager(uint[] team, Person who, Pose pose, bool child, Tool tool = Tool.None, Tip tip = Tip.Wood, bool armed = false)
    {
        // Trabalhando, sobra espaço dos dois lados para a ferramenta; dos dois porque o desenho também aparece virado.
        var o = tool == Tool.None ? 0 : 8;
        var c = new PixelCanvas(18 + 2 * o, 20);
        var skin = SkinTones[who.Skin];
        var hair = HairTones[who.Hair];
        uint Tone(char ch) => ch switch
        {
            'h' => hair, 's' => skin[0], 'S' => skin[1], 'e' => 0x2A1B22, 'a' => team[0], 't' => team[1], 'b' => team[2], _ => 0x5A3A28,
        };
        void Box(int x, int y, int w, int h, uint color) => c.Box(x + o, y, w, h, color);
        var load = pose >= Pose.LoadStand;
        var step = pose switch { Pose.WalkA or Pose.LoadA => 1, Pose.WalkB or Pose.LoadB => 2, _ => 0 };
        var bob = step == 1 ? 1 : 0;
        // Pernas: juntas, ou uma à frente da outra.
        var low = child ? 3 : 0; // mais baixa, com a cabeça do mesmo tamanho
        Box(6 + (step == 2 ? -1 : 0), 15, 2, step == 1 ? 2 : 3, who.Woman ? skin[1] : 0x4A3428);
        Box(10 + (step == 1 ? 1 : 0), 15, 2, step == 2 ? 2 : 3, who.Woman ? skin[1] : 0x35242A);
        c.Text(4 + o, 10 + low - bob, child ? Body[..3] : Body, Tone);
        if (who.Woman && !child) { Box(5, 14 - bob, 8, 2, team[1]); Box(5, 14 - bob, 2, 2, team[0]); Box(11, 14 - bob, 2, 2, team[2]); } // vestido
        c.Text(4 + o, 4 + low - bob, Heads[who.Length], Tone);
        if (who.Length == 2) Box(5, 10 + low - bob, 2, child ? 2 : 3, hair);
        if (who.Beard && !child) { Box(7, 8 - bob, 5, 1, hair); Box(8, 9 - bob, 3, 1, hair); }
        if (load) { c.Ball(4.5 + o, 9.5 - bob, 3.2, 3.8, 0xF1DFB4, 0xD6B983, 0xA98A5A); c.Dot(4 + o, 6 - bob, 0x8D6A48); }
        if (pose is Pose.WorkA or Pose.WorkB || armed) Hold(c, o, tool, tip, pose == Pose.WorkB, skin[0]);
        c.Outline();
        if (tool is Tool.Line or Tool.Rod) FishingLine(c, o, tool, pose == Pose.WorkB);
        return c.Shadow(9 + o, 18, 5, 1.8).Done(1 + o, 9);
    }

    // ---------- Animais e cercas ----------

    private static readonly uint[] Wool = [0xFFFDF4, 0xEFE8D8, 0xD2C7B4, 0xA99C8C], Cream = [0xFFFFFF, 0xEDE6DA, 0xC9BEB0], Coat = [0xC79A6B, 0xA37548, 0x7A5232];

    /// <summary>Virado para a direita.</summary>
    private static Sprite Beast(AnimalKind kind, bool adult, int step)
    {
        var c = new PixelCanvas(20, 16);
        const uint eye = 0x2A1B22;
        var up = step == 1 ? 1 : 0;
        // Quatro patas, em pares que se alternam.
        void Legs(int back, int front, int top, int length, uint near, uint far)
        {
            c.Box(back + 2, top, 1, length - (step == 1 ? 1 : 0), far); c.Box(front + 2, top, 1, length - (step == 2 ? 1 : 0), far);
            c.Box(back, top, 2, length - (step == 2 ? 1 : 0), near); c.Box(front, top, 2, length - (step == 1 ? 1 : 0), near);
        }
        if (kind == AnimalKind.Chicken)
        {
            if (adult)
            {
                c.Box(8, 12, 1, step == 1 ? 1 : 2, 0xE0962E); c.Box(10, 12, 1, step == 2 ? 1 : 2, 0xE0962E);
                c.Ball(9, 9.5 - up, 3.4, 2.6, Cream); c.Box(5, 6 - up, 2, 3, 0xEDE6DA); c.Ball(12, 6.5 - up, 1.8, 2.2, Cream);
                c.Box(11, 3 - up, 2, 1, 0xD9463A); c.Dot(14, 7 - up, 0xF2B33D); c.Dot(12, 6 - up, eye); c.Dot(13, 8 - up, 0xD9463A);
            }
            else { c.Ball(9.5, 11, 2.2, 1.9, 0xFFE98A, 0xF2CB45, 0xC99A28); c.Dot(12, 11, 0xE0962E); c.Dot(10, 10, eye); }
            return c.Outline().Shadow(9.5, 13.5, 4, 1.3).Done(2, 3);
        }
        if (!adult)
        {
            var tones = kind switch { AnimalKind.Cow => Cream, AnimalKind.Sheep => Wool, _ => Coat };
            Legs(6, 10, 11, 3, tones[^1], tones[^1]);
            c.Ball(9, 9.5 - up, 3.8, 2.6, tones); c.Ball(13.5, 7.5 - up, 2, 2, kind == AnimalKind.Sheep ? [0x6B5A55] : tones); c.Dot(14, 7 - up, eye);
            if (kind == AnimalKind.Cow) c.Box(7, 8 - up, 3, 2, 0x4A3A3E);
            return c.Outline().Shadow(10, 13.8, 5.5, 1.5).Done(2, 3);
        }
        switch (kind)
        {
            case AnimalKind.Cow:
                Legs(4, 11, 11, 4, 0xEDE6DA, 0xA99C8C);
                c.Ball(8.5, 8 - up, 6, 4, Cream); c.Ball(6, 6.5 - up, 2.5, 2, 0x5A474B, 0x3E3035); c.Ball(11, 9 - up, 2, 1.6, 0x5A474B, 0x3E3035);
                c.Box(2, 6 - up, 1, 5, 0xC9BEB0); c.Box(6, 12, 3, 1, 0xF0A8A8);
                c.Ball(16, 5.5 - up, 2.4, 2.6, Cream); c.Box(16, 7 - up, 3, 2, 0xF0B8AE); c.Box(13, 2 - up, 1, 2, 0xE8DCC0); c.Box(17, 2 - up, 1, 2, 0xE8DCC0); c.Dot(16, 5 - up, eye);
                break;
            case AnimalKind.Sheep:
                Legs(5, 10, 11, 3, 0x6B5A55, 0x4C403D);
                c.Ball(8.5, 8 - up, 5.6, 4.2, Wool); c.Ball(5, 7 - up, 2.6, 2.6, Wool); c.Ball(11, 6.5 - up, 2.8, 2.8, Wool);
                c.Ball(15, 7 - up, 2, 2.4, 0x85736C, 0x6B5A55); c.Box(13, 4 - up, 3, 1, 0xEFE8D8); c.Dot(15, 6 - up, 0xFFFFFF);
                break;
            case AnimalKind.Jaguar:
                Legs(4, 11, 11, 3, 0xC98F45, 0x94642F);
                c.Box(1, 5 - up, 1, 4, 0xA8733A); c.Box(2, 8 - up, 2, 1, 0xC98F45); c.Dot(1, 4 - up, 0x3A2A26);
                c.Ball(8.5, 8.5 - up, 6, 3, 0xE0AC5C, 0xC98F45, 0x94642F); c.Box(6, 11 - up, 6, 1, 0xF0DDB8);
                foreach (var (x, y) in new[] { (4, 7), (6, 9), (7, 6), (9, 8), (11, 6), (12, 9) }) c.Box(x, y - up, x % 2 + 1, 1, 0x4A3228);
                c.Ball(15.5, 6.5 - up, 2.4, 2.2, 0xE0AC5C, 0xC98F45); c.Box(14, 4 - up, 1, 1, 0x4A3228); c.Box(17, 4 - up, 1, 1, 0x4A3228); c.Box(17, 7 - up, 2, 1, 0xF0DDB8); c.Dot(16, 6 - up, eye);
                break;
            case AnimalKind.Horse:
                Legs(4, 11, 10, 6, 0x6B4226, 0x4E2F1C);
                c.Box(1, 6 - up, 2, 6, 0x3E2618); c.Box(2, 5 - up, 2, 2, 0x3E2618);
                c.Box(3, 6 - up, 11, 4, 0x94602F); c.Box(4, 5 - up, 9, 2, 0xB5793F); c.Box(4, 10 - up, 9, 1, 0x6B4226);
                c.Box(11, 4 - up, 4, 3, 0x94602F); c.Box(12, 2 - up, 4, 3, 0xB5793F); c.Box(13, 1 - up, 5, 2, 0xB5793F); c.Box(16, 2 - up, 3, 2, 0x94602F); c.Box(18, 3 - up, 1, 1, 0x6B4226);
                c.Box(12, 1 - up, 1, 2, 0x3E2618); c.Box(11, 2 - up, 1, 2, 0x3E2618); c.Box(10, 4 - up, 1, 1, 0x3E2618); c.Dot(14, 1 - up, 0x6B4226); c.Dot(15, 2 - up, eye);
                break;
            default:
                Legs(5, 10, 10, 4, 0x7A5232, 0x5C3D26);
                c.Ball(8.5, 8 - up, 5, 3, Coat); c.Box(3, 5 - up, 1, 2, 0xC79A6B); c.Box(7, 6 - up, 3, 1, 0xEDE6DA);
                c.Ball(14.5, 5.5 - up, 2, 2.2, Coat); c.Box(14, 1 - up, 1, 3, 0xD9DCE0); c.Dot(13, 1 - up, 0xA9AFB8); c.Box(15, 8 - up, 1, 2, 0xEDE6DA); c.Dot(15, 5 - up, eye);
                break;
        }
        return c.Outline().Shadow(10, 14.2, 7, 1.7).Done(2, 4);
    }

    private static Sprite Carcass(AnimalKind kind)
    {
        var c = new PixelCanvas(20, 16);
        c.Ball(9, 11, kind == AnimalKind.Chicken ? 3 : 5.5, kind == AnimalKind.Chicken ? 1.6 : 2.4, 0xF0A090, 0xC7564C, 0x8E3230);
        c.Box(13, 9, 3, 1, 0xF3EEE2); c.Box(15, 8, 2, 1, 0xF3EEE2); c.Box(15, 10, 2, 1, 0xF3EEE2);
        return c.Outline().Shadow(9.5, 13, 6, 1.5).Done(2, 4);
    }

    private static Sprite Fence(int links)
    {
        var c = new PixelCanvas(18, 20); // uma folga de cada lado para o contorno
        if ((links & 1) != 0) { c.Box(8, 5, 1, 5, Wood[1]); c.Box(9, 5, 1, 5, Wood[2]); }
        if ((links & 2) != 0) { c.Box(8, 12, 1, 6, Wood[1]); c.Box(9, 12, 1, 6, Wood[2]); }
        if ((links & 4) != 0) { c.Box(1, 9, 7, 1, Wood[0]); c.Box(1, 12, 7, 1, Wood[1]); }
        if ((links & 8) != 0) { c.Box(10, 9, 7, 1, Wood[0]); c.Box(10, 12, 7, 1, Wood[1]); }
        c.Box(7, 6, 3, 9, Wood[1]); c.Box(7, 6, 1, 9, Wood[0]); c.Box(9, 7, 1, 8, Wood[2]); c.Box(7, 6, 3, 1, 0xE5C08E);
        return c.Outline().Done(1, 6);
    }

    private static Sprite Bridge(int ends)
    {
        var c = new PixelCanvas(TileWidth, TileHeight + 5);
        for (var x = 0; x < TileWidth; x++) c.Box(x, 4, 1, TileHeight, x % 4 == 3 ? Wood[2] : (x / 4) % 2 == 0 ? Wood[0] : Wood[1]);
        if ((ends & 1) != 0) { c.Box(0, 2, TileWidth, 1, Wood[0]); c.Box(0, 3, TileWidth, 1, 0x1B1420); c.Box(2, 0, 2, 5, Wood[1]); c.Box(10, 0, 2, 5, Wood[1]); }
        if ((ends & 2) != 0) { c.Box(0, 13, TileWidth, 1, 0xE5C08E); c.Box(0, 14, TileWidth, 2, Wood[2]); c.Box(0, 16, TileWidth, 1, 0x1B1420); c.Box(2, 11, 2, 5, Wood[1]); c.Box(10, 11, 2, 5, Wood[1]); }
        return c.Done(0, 4);
    }

    /// <summary>Visto de lado; cobre as pernas de quem está dentro.</summary>
    private static Sprite Boat()
    {
        var c = new PixelCanvas(26, 12);
        c.Box(2, 3, 22, 1, 0xE5C08E); c.Box(1, 1, 2, 3, Wood[1]); c.Box(23, 1, 2, 3, Wood[1]);
        for (var j = 0; j < 5; j++) c.Box(2 + j, 4 + j, 22 - 2 * j, 1, j < 2 ? Wood[0] : j < 4 ? Wood[1] : Wood[2]);
        c.Box(4, 5, 18, 1, Wood[2]);
        return c.Outline().Shadow(13, 9.5, 11, 1.8).Done(5, 0);
    }

    /// <summary>Barraca de viagem, com a bandeira e a carga ao lado.</summary>
    private static Sprite Tent(uint[] team)
    {
        var c = new PixelCanvas(34, 34);
        c.Taper(15, 9, 20, 1, 13, (x, j) => x < 15 ? (j + x) % 6 == 0 ? 0xD9B88Au : 0xE8CFA0u : (j + x) % 6 == 0 ? 0xA87C54u : 0xBE9468u);
        c.Taper(15, 17, 12, 0.6, 4, (_, _) => 0x3A2630);
        c.Box(13, 6, 1, 4, Wood[2]); c.Box(17, 6, 1, 4, Wood[2]); c.Box(4, 25, 7, 2, team[1]); c.Box(19, 25, 7, 2, team[2]);
        Flag(c, 27, 4, team);
        c.Box(26, 22, 6, 6, Wood[1]); c.Box(26, 22, 6, 1, Wood[0]); c.Box(28, 22, 1, 6, Wood[2]); c.Ball(24, 28, 2.4, 2.2, 0xE8CFA0, 0xBE9468);
        return c.Outline().Shadow(17, 30, 14, 3).Done(1, 9);
    }

    private static Sprite Ruin(int look)
    {
        var c = new PixelCanvas(18, 20);
        int tall = 4 + look * 3 % 7;
        for (var y = 16 - tall; y < 17; y++)
            for (var x = 2; x < 16; x++)
                if (y > 16 - tall + (x * 5 + look * 3) % 4) c.Dot(x, y, y % 4 == 0 || (x + y / 4 * 3) % 6 == 0 ? 0x6E6470u : x < 7 ? 0xB9AEA6u : 0x988D8Au);
        c.Ball(4 + look * 3, 16.5, 2, 1.4, 0xB9AEA6, 0x8A7F80); c.Box(3 + look * 2, 15 - tall / 2, 3, 1, 0x6F9A4E); c.Dot(12 - look, 16, 0x86B45E);
        if (look == 2) { c.Box(11, 5, 2, 11, Wood[2]); c.Box(11, 5, 1, 11, Wood[1]); }
        return c.Outline().Shadow(9, 17, 7, 1.8).Done(1, 7);
    }

    /// <summary>Casa de barcos: telhado de tábuas, rede secando e um barco virado.</summary>
    private static Sprite Dock(uint[] team)
    {
        var c = new PixelCanvas(34, 34);
        for (var x = 1; x < 33; x++) c.Box(x, 25, 1, 5, Plank(x, 25));
        for (var x = 7; x < 27; x++) c.Box(x, 15, 1, 11, x < 12 ? 0xB98050u : x < 20 ? 0xA06E44u : 0x8E5A36u);
        c.Box(13, 18, 8, 8, 0x3A2630); c.Box(14, 22, 6, 3, 0x643C28); c.Box(14, 22, 6, 1, Wood[0]);
        c.Taper(17, 5, 11, 7, 13, (x, j) => j % 4 == 3 ? team[2] : x < 17 ? team[0] : team[1]);
        for (var i = 0; i < 7; i++) for (var j = 0; j < 8; j++) if ((i + j) % 3 == 0) c.Dot(25 + i, 17 + j, 0xE6E2D6);
        c.Box(24, 16, 8, 1, Wood[1]); c.Box(31, 16, 1, 10, Wood[2]);
        c.Box(3, 18, 2, 8, Wood[1]); c.Ball(4, 18, 2, 1.6, 0xF3EEE2, 0xD9463A);
        return c.Outline().Shadow(17, 30, 15, 2.5).Done(1, 9);
    }

    private static Sprite Sign(int sign)
    {
        var c = new PixelCanvas(16, 9);
        if (sign == 0) { c.Ball(8, 3.5, 3, 2.6, 0xF3D9A0, 0xD9A94C); c.Box(7, 3, 2, 1, 0x1B1420); c.Box(10, 5, 1, 3, 0xD9A94C); }
        else if (sign == 1)
            // Uma mira: uma cruz cheia pareceria saúde.
            c.Text(4, 0, ["...r...", ".rrrrr.", ".r...r.", "rr.w.rr", ".r...r.", ".rrrrr.", "...r..."], letter => letter == 'w' ? 0xFFFFFFu : 0xFF6A5A);
        else c.Ball(8, 4, 2.2, 2.4, 0xFFF6CF, 0xFFD84A, 0xE0A81E);
        return c.Outline().Done(0, 12);
    }
}
