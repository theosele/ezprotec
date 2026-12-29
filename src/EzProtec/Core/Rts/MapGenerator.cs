namespace EzProtec.Core.Rts;

/// <summary>
/// Gera o mapa a partir da seed, só com contas inteiras: todos os computadores chegam ao mesmo resultado.
/// Mudar qualquer coisa aqui muda os mapas já salvos; nesse caso, aumente <see cref="World.FormatVersion"/>.
/// </summary>
internal sealed class MapGenerator
{
    private const int Size = World.Size;

    // Lugares de início, relativos ao centro do mapa e longe uns dos outros. Os rios passam entre eles.
    private static readonly (int X, int Y)[] Ring = [(66, 0), (33, 57), (-33, 57), (-66, 0), (-33, -57), (33, -57)];

    private readonly uint _seed;
    private readonly int _sea;
    private readonly Dice _dice;

    public readonly NodeKind[] Nodes = new NodeKind[Size * Size];
    public readonly Ground[] Ground = new Ground[Size * Size];
    public readonly (int X, int Y)[] Spots;

    /// <param name="sea">0 terra; 1 litoral; 2 ilhas.</param>
    /// <param name="ruins">Assentamentos abandonados.</param>
    public MapGenerator(uint seed, int sea = 0, int ruins = 0)
    {
        (_seed, _sea) = (seed, sea);
        _dice = new Dice(seed);
        Spots = [.. Ring.Select(p => (Size / 2 + p.X, Size / 2 + p.Y))];
        for (var i = Spots.Length - 1; i > 0; i--)
        {
            var other = _dice.Next(i + 1);
            (Spots[i], Spots[other]) = (Spots[other], Spots[i]);
        }
        if (sea == 1)
        {
            // O primeiro lugar fica longe do mar, em terra firme.
            var inland = Array.FindIndex(Spots, s => Offshore(s.X, s.Y) == Spots.Max(o => Offshore(o.X, o.Y)));
            (Spots[0], Spots[inland]) = (Spots[inland], Spots[0]);
        }
        Soils();
        if (sea > 0) Ocean();
        Water();
        if (sea == 2) Patch(Spots[0].X, Spots[0].Y, 30, 24, Rts.Ground.Common);
        foreach (var spot in Spots) StartGround(spot.X, spot.Y);
        if (sea == 0) Connect();
        Shores();
        Plants();
        foreach (var spot in Spots) StartNodes(spot.X, spot.Y);
        for (var i = 0; i < ruins; i++) Settlement();
        Fish();
        DropFords();
    }

    private static bool IsWater(Ground g) => g is Rts.Ground.Shallow or Rts.Ground.Deep;
    private Ground At(int x, int y) => World.Inside(x, y) ? Ground[y * Size + x] : Rts.Ground.Common;

    // ---------- Chão ----------

    private void Soils()
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                var edge = (int)(Hash(_seed + 20, x, y) % 14); // bordas irregulares
                Ground[y * Size + x] = Noise(_seed + 5, x, y, 13) > 176 + edge ? Rts.Ground.Rock
                    : Noise(_seed + 6, x, y, 15) > 158 + edge ? Rts.Ground.Fertile : Rts.Ground.Common;
            }
    }

    /// <summary>Distância até a borda por onde entra o mar.</summary>
    private int Offshore(int x, int y) => (_seed >> 3 & 3) switch { 0 => x, 1 => Size - 1 - x, 2 => y, _ => Size - 1 - y };

    private void Ocean()
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                if (_sea == 1 ? Offshore(x, y) + (Noise(_seed + 26, x, y, 17) - 128) * 28 / 128 < 62 : (Noise(_seed + 26, x, y, 23) * 3 + Noise(_seed + 27, x, y, 9)) / 4 < 150) Ground[y * Size + x] = Rts.Ground.Shallow;
    }

    /// <summary>Casas de um povo que foi embora: paredes quebradas de onde ainda se tira alguma coisa.</summary>
    private void Settlement()
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            int cx = 16 + _dice.Next(Size - 32), cy = 14 + _dice.Next(Size - 28), dry = 0;
            if (Spots.Any(s => Math.Abs(s.X - cx) + Math.Abs(s.Y - cy) < 34)) continue;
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

    private void Water()
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                if ((Noise(_seed + 7, x, y, 21) * 3 + Noise(_seed + 8, x, y, 7)) / 4 > 183) Ground[y * Size + x] = Rts.Ground.Shallow;
        for (var i = 0; i < 16; i++) Patch(_dice.Next(Size), _dice.Next(Size), 1 + _dice.Next(3), 1 + _dice.Next(2), Rts.Ground.Shallow);

        // Um rio de cima a baixo e um afluente de cada lado, em alturas opostas.
        const int middle = Size / 2;
        if (_sea == 2) return;
        for (var y = 0; y < Size; y++) River(middle + Bend(30, y, 14), y, true, y);
        var side = _dice.Next(2) == 0 ? 28 : -28;
        for (var x = middle; x < Size; x++) River(x, middle + side + Bend(31, x, 7), false, x);
        for (var x = 0; x < middle; x++) River(x, middle - side + Bend(32, x, 7), false, x);
    }

    private int Bend(uint salt, int along, int reach) => (Noise(_seed + salt, along, 0, 19) - 128) * reach / 128;

    /// <summary>Um trecho do rio, com um trecho interrompido a cada tanto; <see cref="DropFords"/> desfaz a maioria.</summary>
    private void River(int x, int y, bool down, int along)
    {
        var ground = (along + (int)(_seed % 24)) % 27 < 3 ? Rts.Ground.Ford : Rts.Ground.Shallow;
        for (var i = -1; i <= 1; i++)
            for (var j = 0; j <= 1; j++) // a mais no sentido do rio, para as curvas não abrirem
            {
                int px = down ? x + i : x + j, py = down ? y + j : y + i;
                if (World.Inside(px, py) && (j == 0 || At(px, py) != Rts.Ground.Ford)) Ground[py * Size + px] = ground;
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

    /// <summary>Nenhum início pode ficar ilhado: abre um vau em linha reta para quem não alcança o primeiro.</summary>
    private void Connect()
    {
        for (var i = 1; i < Spots.Length; i++)
        {
            if (Reachable(Spots[0]).Contains(Spots[i].Y * Size + Spots[i].X)) continue;
            var (x, y) = Spots[i];
            while ((x, y) != Spots[0])
            {
                if (Math.Abs(Spots[0].X - x) >= Math.Abs(Spots[0].Y - y)) x += Math.Sign(Spots[0].X - x); else y += Math.Sign(Spots[0].Y - y);
                if (IsWater(At(x, y))) Ground[y * Size + x] = Rts.Ground.Ford;
            }
        }
    }

    private HashSet<int> Reachable((int X, int Y) from)
    {
        HashSet<int> seen = [from.Y * Size + from.X];
        Queue<int> open = new(seen);
        while (open.TryDequeue(out var tile))
            foreach (var (dx, dy) in ((int, int)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
            {
                int x = tile % Size + dx, y = tile / Size + dy;
                if (World.Inside(x, y) && !IsWater(At(x, y)) && seen.Add(y * Size + x)) open.Enqueue(y * Size + x);
            }
        return seen;
    }

    /// <summary>Areia em volta da água, e fundo onde a margem está longe.</summary>
    private void Shores()
    {
        var before = (Ground[])Ground.Clone();
        bool Wet(int x, int y) => World.Inside(x, y) && IsWater(before[y * Size + x]);
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                int near = 0, far = 0;
                for (var dy = -2; dy <= 2; dy++)
                    for (var dx = -2; dx <= 2; dx++)
                        if (Wet(x + dx, y + dy)) { far++; if (Math.Max(Math.Abs(dx), Math.Abs(dy)) <= 1) near++; }
                var tile = y * Size + x;
                if (Wet(x, y)) { if (far == 25) Ground[tile] = Rts.Ground.Deep; }
                else if (before[tile] is Rts.Ground.Common or Rts.Ground.Fertile && (near > 0 ? Hash(_seed + 22, x, y) % 5 > 0 : far > 3 && Hash(_seed + 22, x, y) % 3 == 0))
                    Ground[tile] = Rts.Ground.Sand;
            }
    }

    // ---------- Recursos ----------

    private void Plants()
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                var forest = (Noise(_seed, x, y, 11) * 2 + Noise(_seed + 1, x, y, 5)) / 3;
                var dice = Hash(_seed + 2, x, y) % 100;
                var (dense, sparse) = At(x, y) switch { Rts.Ground.Fertile => (78, 3), Rts.Ground.Common => (72, 2), Rts.Ground.Sand => (12, 1), Rts.Ground.Rock => (16, 1), _ => (0, 0) };
                if (dice < (forest > 146 ? dense : sparse)) Nodes[y * Size + x] = NodeKind.Tree;
            }
        for (var i = 0; i < 54; i++)
            Cluster(_dice.Next(Size), _dice.Next(Size), (i % 3) switch { 0 => NodeKind.Metal, 1 => NodeKind.Stone, _ => NodeKind.Berry }, 5 + _dice.Next(4));
        // Pomares só em solo fértil.
        for (int i = 0, made = 0; i < 400 && made < 22; i++)
        {
            int x = _dice.Next(Size), y = _dice.Next(Size);
            if (At(x, y) != Rts.Ground.Fertile) continue;
            Cluster(x, y, NodeKind.Fruit, 3 + _dice.Next(4), true);
            made++;
        }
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
            Cluster(cx + dx, cy + dy, kinds[i], kinds[i] == NodeKind.Tree ? 12 : 6);
        }
        // A rocha fica de um dos lados; o metal vai para a ponta dela, deixando lugar para a mina.
        var side = At(cx + 12, cy) == Rts.Ground.Rock ? 1 : -1;
        for (var y = cy - 3; y <= cy + 3; y++)
            for (var x = 8; x <= 16; x++)
                if (At(cx + x * side, y) == Rts.Ground.Rock) Nodes[y * Size + cx + x * side] = NodeKind.None;
        Cluster(cx + 16 * side, cy, NodeKind.Metal, 5);
        Cluster(cx - 12 * side, cy, NodeKind.Fruit, 4, true);
    }

    /// <summary>Cardumes perto da margem, ao alcance de quem está em terra, e mais no fundo dos lagos.</summary>
    private void Fish()
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                var dice = Hash(_seed + 23, x, y) % 100;
                if (At(x, y) == Rts.Ground.Deep ? dice < 14 : At(x, y) == Rts.Ground.Shallow && dice < 9) Nodes[y * Size + x] = NodeKind.Fish;
            }
        // Todo laguinho de início tem pelo menos dois.
        foreach (var (cx, cy) in Spots)
        {
            var left = 2;
            for (var y = cy - 13; y <= cy + 13 && left > 0; y++)
                for (var x = cx - 7; x <= cx + 7 && left > 0; x += 2)
                    if (At(x, y) == Rts.Ground.Shallow) { Nodes[y * Size + x] = NodeKind.Fish; left--; }
        }
    }

    /// <summary>Passeia a partir do ponto, deixando recursos no caminho; na água, nada.</summary>
    /// <param name="loose">Deixa vãos, para se andar entre as árvores do pomar.</param>
    private void Cluster(int x, int y, NodeKind kind, int count, bool loose = false)
    {
        int startX = x, startY = y;
        for (var tries = 0; count > 0 && tries < 200; tries++)
        {
            if (World.Inside(x, y) && Nodes[y * Size + x] != kind && At(x, y) < Rts.Ground.Ford && (!loose || (x + y) % 2 == 0))
            {
                Nodes[y * Size + x] = kind;
                count--;
            }
            if (_dice.Next(2) == 0) x += _dice.Next(3) - 1; else y += _dice.Next(3) - 1;
            if (Math.Abs(x - startX) > 2 || Math.Abs(y - startY) > 2) (x, y) = (startX, startY);
        }
    }

    /// <summary>
    /// Os vaus em linha viram água rasa; sobram só uns bancos de pedra aqui e ali. Fica por último para não mudar
    /// mais nada nos mapas já salvos.
    /// </summary>
    private void DropFords()
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                if (At(x, y) == Rts.Ground.Ford && (Noise(_seed + 24, x, y, 6) < 160 || Hash(_seed + 25, x, y) % 4 == 0)) Ground[y * Size + x] = Rts.Ground.Shallow;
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
