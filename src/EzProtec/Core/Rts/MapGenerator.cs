namespace EzProtec.Core.Rts;

/// <summary>
/// Gera o mapa a partir da seed, só com contas inteiras: todos os computadores chegam ao mesmo resultado.
/// Mudar qualquer coisa aqui ou em <see cref="Geography"/> muda os mapas já salvos; nesse caso, aumente <see cref="World.FormatVersion"/>.
/// </summary>
internal sealed class MapGenerator
{
    private const int Size = World.Size;

    private readonly uint _seed;
    private readonly Dice _dice;

    public readonly NodeKind[] Nodes = new NodeKind[Size * Size];
    public readonly Ground[] Ground = new Ground[Size * Size];
    /// <summary>O melhor lugar da região para uma vila.</summary>
    public readonly (int X, int Y) Home;

    /// <summary>Recorte do relevo do mundo (<see cref="Geography"/>), com o que se espalha por cima dele.</summary>
    public MapGenerator(Geography land, uint realm, int regionX, int regionY, uint seed, int ruins)
    {
        _seed = realm; // tudo o que é sorteado casa a casa usa a posição no mundo
        _dice = new Dice(seed);
        (_left, _top) = (land.OriginX + regionX * Size, land.OriginY + regionY * Size);

        // Com sobra em volta, para as margens saberem o que há do outro lado da borda.
        var wide = new Ground[Wide * Wide];
        var bank = new bool[(Wide + 2) * (Wide + 2)];
        for (var y = 0; y < Wide + 2; y++) for (var x = 0; x < Wide + 2; x++) bank[y * (Wide + 2) + x] = land.Bank(_left + x - Rim - 1, _top + y - Rim - 1);
        for (var y = 0; y < Wide; y++)
            for (var x = 0; x < Wide; x++)
            {
                int gx = _left + x - Rim, gy = _top + y - Rim, at = (y + 1) * (Wide + 2) + x + 1;
                var river = bank[at] != bank[at + 1] || bank[at] != bank[at - 1] || bank[at] != bank[at + Wide + 2] || bank[at] != bank[at - Wide - 2];
                wide[y * Wide + x] = land.IsSea(gx, gy) || land.IsPond(gx, gy) ? Rts.Ground.Shallow
                    : !river ? land.Soil(gx, gy)
                    : Noise(_seed + 24, gx, gy, 6) > 205 && Hash(_seed + 25, gx, gy) % 4 > 0 ? Rts.Ground.Ford : Rts.Ground.Shallow; // um banco de pedra aqui e ali
            }
        // Laguinhos, um por quadrado do mundo.
        EachCell(46, 6, (dice, x, y) =>
        {
            int rx = 1 + dice.Next(3), ry = 1 + dice.Next(2);
            for (var j = -ry; j <= ry; j++)
                for (var i = -rx; i <= rx; i++)
                {
                    int u = i * 100 / (rx + 1), v = j * 100 / (ry + 1), px = x + i + Rim, py = y + j + Rim;
                    if ((uint)px < Wide && (uint)py < Wide && u * u + v * v < 5000 + Hash(_seed + 21, _left + x + i, _top + y + j) % 2500) wide[py * Wide + px] = Rts.Ground.Shallow;
                }
        });
        for (var y = 0; y < Size; y++) for (var x = 0; x < Size; x++) Ground[y * Size + x] = wide[(y + Rim) * Wide + x + Rim];

        Home = BestSpot();
        StartGround(Home.X, Home.Y);
        for (var y = 0; y < Size; y++) for (var x = 0; x < Size; x++) wide[(y + Rim) * Wide + x + Rim] = Ground[y * Size + x];
        Shores((x, y) => IsWater(wide[(y + Rim) * Wide + x + Rim]));

        for (var y = 0; y < Size; y++) for (var x = 0; x < Size; x++) Plant(x, y, land.Forest(_left + x, _top + y));
        EachCell(26, 3, (dice, x, y) => { var kind = dice.Next(3); Cluster(dice, x, y, kind switch { 0 => NodeKind.Metal, 1 => NodeKind.Stone, _ => NodeKind.Berry }, 5 + dice.Next(4)); });
        EachCell(22, 3, (dice, x, y) => { if (land.Soil(_left + x, _top + y) == Rts.Ground.Fertile) Cluster(dice, x, y, NodeKind.Fruit, 3 + dice.Next(4), true); });
        StartNodes(Home.X, Home.Y);
        for (var i = 0; i < ruins; i++) Settlement();
        Fish();
    }

    private const int Rim = 3, Wide = Size + 2 * Rim;
    private readonly int _left, _top; // posição no mundo da casa 0, 0

    /// <summary>Um ponto por quadrado do mundo, igual em todas as regiões que o quadrado alcança.</summary>
    private void EachCell(int cell, int reach, Action<Dice, int, int> each)
    {
        for (var cy = (_top - reach) / cell; cy <= (_top + Size + reach) / cell; cy++)
            for (var cx = (_left - reach) / cell; cx <= (_left + Size + reach) / cell; cx++)
            {
                var dice = new Dice(Hash(_seed + 620 + (uint)cell, cx, cy));
                int x = cx * cell + dice.Next(cell) - _left, y = cy * cell + dice.Next(cell) - _top;
                if (x >= -reach && y >= -reach && x < Size + reach && y < Size + reach) each(dice, x, y);
            }
    }

    /// <summary>O mais perto possível do centro, desde que haja bastante terra seca em volta.</summary>
    private (int X, int Y) BestSpot()
    {
        var (best, spot) = (int.MinValue, (Size / 2, Size / 2));
        for (var y = 42; y <= Size - 42; y += 9)
            for (var x = 42; x <= Size - 42; x += 9)
            {
                var dry = 0;
                for (var j = -32; j <= 32; j += 4)
                    for (var i = -32; i <= 32; i += 4)
                        if (At(x + i, y + j) < Rts.Ground.Ford) dry += Math.Abs(i) <= 16 && Math.Abs(j) <= 12 ? 5 : 1;
                dry = dry * 8 + (int)(Hash(_seed + 27, x, y) % 24) - 4 * PathFinder.Distance(x - Size / 2, y - Size / 2);
                if (dry > best) (best, spot) = (dry, (x, y));
            }
        return spot;
    }

    private static bool IsWater(Ground g) => g is Rts.Ground.Shallow or Rts.Ground.Deep;
    private Ground At(int x, int y) => World.Inside(x, y) ? Ground[y * Size + x] : Rts.Ground.Common;

    /// <summary>Casas de um povo que foi embora: paredes quebradas de onde ainda se tira alguma coisa.</summary>
    private void Settlement()
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            int cx = 16 + _dice.Next(Size - 32), cy = 14 + _dice.Next(Size - 28), dry = 0;
            if (Math.Abs(Home.X - cx) + Math.Abs(Home.Y - cy) < 34) continue;
            for (var y = cy - 7; y <= cy + 7; y++) for (var x = cx - 10; x <= cx + 10; x++) if (At(x, y) < Rts.Ground.Ford) dry++;
            if (dry < 260 && attempt < 50) continue;
            for (var y = cy - 7; y <= cy + 7; y++)
                for (var x = cx - 10; x <= cx + 10; x++)
                    if (At(x, y) < Rts.Ground.Ford && Hash(_seed + 29, x, y) % 10 < 8) Nodes[y * Size + x] = NodeKind.None;
            foreach (var (dx, dy) in ((int, int)[])[(-9, -6), (3, -6), (-8, 2), (4, 3)])
            {
                int left = cx + dx + _dice.Next(2), top = cy + dy + _dice.Next(2), w = 4 + _dice.Next(2), h = 3 + _dice.Next(2);
                for (var y = top; y < top + h; y++)
                    for (var x = left; x < left + w; x++)
                        if (World.Inside(x, y) && At(x, y) < Rts.Ground.Ford)
                            Nodes[y * Size + x] = (y == top || y == top + h - 1 || x == left || x == left + w - 1) && Hash(_seed + 30, x, y) % 3 > 0 ? NodeKind.Ruin : NodeKind.None;
            }
            return;
        }
    }

    /// <summary>Todo início é seco e tem, por perto, solo fértil, rocha para uma mina e um laguinho com peixes.</summary>
    private void StartGround(int cx, int cy)
    {
        for (var y = cy - 11; y <= cy + 11; y++)
            for (var x = cx - 16; x <= cx + 16; x++)
                if (World.Inside(x, y) && (x - cx) * (x - cx) + (y - cy) * (y - cy) * 2 < 230) Ground[y * Size + x] = Rts.Ground.Common;
        int side = _dice.Next(2) == 0 ? 1 : -1, up = _dice.Next(2) == 0 ? 1 : -1;
        Patch(cx + 12 * side, cy, 4, 3, Rts.Ground.Rock);
        Patch(cx, cy + 8 * up, 5, 2, Rts.Ground.Fertile);
        Patch(cx + 3 * side, cy - 10 * up, 3, 2, Rts.Ground.Shallow);
    }

    private void Patch(int cx, int cy, int rx, int ry, Ground ground)
    {
        for (var y = cy - ry; y <= cy + ry; y++)
            for (var x = cx - rx; x <= cx + rx; x++)
            {
                int u = (x - cx) * 100 / (rx + 1), v = (y - cy) * 100 / (ry + 1);
                if (World.Inside(x, y) && u * u + v * v < 6500 + Hash(_seed + 21, x, y) % 2500) Ground[y * Size + x] = ground;
            }
    }

    /// <summary>Areia em volta da água, e fundo onde a margem está longe.</summary>
    private void Shores(Func<int, int, bool> Wet)
    {
        var before = (Ground[])Ground.Clone();
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                int near = 0, far = 0;
                for (var dy = -2; dy <= 2; dy++)
                    for (var dx = -2; dx <= 2; dx++)
                        if (Wet(x + dx, y + dy)) { far++; if (Math.Max(Math.Abs(dx), Math.Abs(dy)) <= 1) near++; }
                var tile = y * Size + x;
                if (Wet(x, y)) { if (far == 25) Ground[tile] = Rts.Ground.Deep; }
                else if (before[tile] is Rts.Ground.Common or Rts.Ground.Fertile && (near > 0 ? Hash(_seed + 22, _left + x, _top + y) % 5 > 0 : far > 3 && Hash(_seed + 22, _left + x, _top + y) % 3 == 0))
                    Ground[tile] = Rts.Ground.Sand;
            }
    }

    // ---------- Recursos ----------

    private void Plant(int x, int y, int forest)
    {
        var (dense, sparse) = At(x, y) switch { Rts.Ground.Fertile => (78, 3), Rts.Ground.Common => (72, 2), Rts.Ground.Sand => (12, 1), Rts.Ground.Rock => (16, 1), _ => (0, 0) };
        if (Hash(_seed + 2, _left + x, _top + y) % 100 < (forest > 146 ? dense : sparse)) Nodes[y * Size + x] = NodeKind.Tree;
    }

    /// <summary>A mesma fartura para todos, seja qual for a seed.</summary>
    private void StartNodes(int cx, int cy)
    {
        for (var y = cy - 9; y <= cy + 9; y++)
            for (var x = cx - 11; x <= cx + 11; x++)
                if ((x - cx) * (x - cx) * 2 + (y - cy) * (y - cy) * 3 < 230 && World.Inside(x, y)) Nodes[y * Size + x] = NodeKind.None;
        var turn = _dice.Next(4);
        NodeKind[] kinds = [NodeKind.Berry, NodeKind.Tree, NodeKind.Stone, NodeKind.Tree];
        for (var i = 0; i < 4; i++)
        {
            var (dx, dy) = ((i + turn) % 4) switch { 0 => (8, -4), 1 => (7, 6), 2 => (-8, 5), _ => (-7, -6) };
            Cluster(_dice, cx + dx, cy + dy, kinds[i], kinds[i] == NodeKind.Tree ? 12 : 6);
        }
        // A rocha fica de um dos lados; o metal vai para a ponta dela, deixando lugar para a mina.
        var side = At(cx + 12, cy) == Rts.Ground.Rock ? 1 : -1;
        for (var y = cy - 3; y <= cy + 3; y++)
            for (var x = 8; x <= 16; x++)
                if (At(cx + x * side, y) == Rts.Ground.Rock) Nodes[y * Size + cx + x * side] = NodeKind.None;
        Cluster(_dice, cx + 16 * side, cy, NodeKind.Metal, 5);
        Cluster(_dice, cx - 12 * side, cy, NodeKind.Fruit, 4, true);
    }

    /// <summary>Cardumes perto da margem, ao alcance de quem está em terra, e mais no fundo dos lagos.</summary>
    private void Fish()
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                var dice = Hash(_seed + 23, _left + x, _top + y) % 100;
                if (At(x, y) == Rts.Ground.Deep ? dice < 14 : At(x, y) == Rts.Ground.Shallow && dice < 9) Nodes[y * Size + x] = NodeKind.Fish;
            }
        // O laguinho do início tem pelo menos dois.
        var left = 2;
        for (var y = Home.Y - 13; y <= Home.Y + 13 && left > 0; y++)
            for (var x = Home.X - 7; x <= Home.X + 7 && left > 0; x += 2)
                if (At(x, y) == Rts.Ground.Shallow) { Nodes[y * Size + x] = NodeKind.Fish; left--; }
    }

    /// <summary>Passeia a partir do ponto, deixando recursos no caminho; na água, nada.</summary>
    /// <param name="loose">Deixa vãos, para se andar entre as árvores do pomar.</param>
    private void Cluster(Dice dice, int x, int y, NodeKind kind, int count, bool loose = false)
    {
        int startX = x, startY = y;
        HashSet<(int, int)> outside = [];
        for (var tries = 0; count > 0 && tries < 200; tries++)
        {
            if (!World.Inside(x, y)) { if (outside.Add((x, y))) count--; } // continua na região vizinha
            else if (Nodes[y * Size + x] != kind && At(x, y) < Rts.Ground.Ford && (!loose || (x + y) % 2 == 0))
            {
                Nodes[y * Size + x] = kind;
                count--;
            }
            if (dice.Next(2) == 0) x += dice.Next(3) - 1; else y += dice.Next(3) - 1;
            if (Math.Abs(x - startX) > 2 || Math.Abs(y - startY) > 2) (x, y) = (startX, startY);
        }
    }

    // ---------- Sorteio ----------

    /// <summary>De 0 a 255, variando devagar: pontos sorteados a cada <paramref name="cell"/> casas, ligados suavemente.</summary>
    public static int Noise(uint seed, int x, int y, int cell)
    {
        int cx = x / cell, cy = y / cell, fx = x % cell, fy = y % cell;
        int Corner(int px, int py) => (int)(Hash(seed, px, py) & 255);
        var top = Corner(cx, cy) * (cell - fx) + Corner(cx + 1, cy) * fx;
        var bottom = Corner(cx, cy + 1) * (cell - fx) + Corner(cx + 1, cy + 1) * fx;
        return (top * (cell - fy) + bottom * fy) / (cell * cell);
    }

    public static uint Hash(uint seed, int x, int y)
    {
        unchecked
        {
            var h = seed * 0x9E3779B1 + (uint)x * 0x85EBCA77 + (uint)y * 0xC2B2AE3D;
            h = (h ^ (h >> 15)) * 0x2C1B3C6D;
            h = (h ^ (h >> 12)) * 0x297A2D39;
            return h ^ (h >> 15);
        }
    }

    // System.Random não promete a mesma sequência entre versões do .NET.
    private sealed class Dice(uint seed)
    {
        private int _count;
        public int Next(int limit) => (int)(Hash(seed ^ 0xA5A5A5A5, ++_count, 7) % (uint)limit);
    }
}
