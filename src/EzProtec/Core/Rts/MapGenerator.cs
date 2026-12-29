namespace EzProtec.Core.Rts;

/// <summary>
/// Gera o mapa a partir da seed, só com contas inteiras: todos os computadores chegam ao mesmo resultado.
/// Mudar qualquer coisa aqui muda os mapas já salvos; nesse caso, aumente <see cref="World.FormatVersion"/>.
/// </summary>
internal static class MapGenerator
{
    // Lugares de início, relativos ao centro do mapa e longe uns dos outros.
    private static readonly (int X, int Y)[] Ring = [(66, 0), (33, 57), (-33, 57), (-66, 0), (-33, -57), (33, -57)];

    public static (NodeKind[] Nodes, (int X, int Y)[] Spots) Generate(uint seed)
    {
        const int size = World.Size;
        var nodes = new NodeKind[size * size];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var forest = (Noise(seed, x, y, 11) * 2 + Noise(seed + 1, x, y, 5)) / 3;
                var dice = Hash(seed + 2, x, y) % 100;
                if (forest > 142 ? dice < 74 : dice < 2) nodes[y * size + x] = NodeKind.Tree;
            }

        var random = new Dice(seed);
        for (var i = 0; i < 58; i++)
            Cluster(nodes, random, random.Next(size), random.Next(size), i % 3 == 0 ? NodeKind.Metal : i % 3 == 1 ? NodeKind.Stone : NodeKind.Berry, 5 + random.Next(4));

        var spots = Ring.Select(p => (X: size / 2 + p.X, Y: size / 2 + p.Y)).ToArray();
        for (var i = spots.Length - 1; i > 0; i--)
        {
            var other = random.Next(i + 1);
            (spots[i], spots[other]) = (spots[other], spots[i]);
        }
        // Todo início tem a mesma fartura por perto, seja qual for a seed.
        foreach (var (cx, cy) in spots)
        {
            for (var y = cy - 9; y <= cy + 9; y++)
                for (var x = cx - 11; x <= cx + 11; x++)
                    if ((x - cx) * (x - cx) * 2 + (y - cy) * (y - cy) * 3 < 230 && World.Inside(x, y)) nodes[y * size + x] = NodeKind.None;
            var turn = random.Next(4);
            NodeKind[] kinds = [NodeKind.Berry, NodeKind.Tree, NodeKind.Stone, NodeKind.Tree];
            for (var i = 0; i < 4; i++)
            {
                var (dx, dy) = ((i + turn) % 4) switch { 0 => (8, -4), 1 => (7, 6), 2 => (-8, 5), _ => (-7, -6) };
                Cluster(nodes, random, cx + dx, cy + dy, kinds[i], kinds[i] == NodeKind.Tree ? 12 : 6);
            }
            Cluster(nodes, random, cx + (random.Next(2) == 0 ? -13 : 13), cy, NodeKind.Metal, 5);
        }
        return (nodes, spots);
    }

    /// <summary>Passeia a partir do ponto, deixando recursos no caminho.</summary>
    private static void Cluster(NodeKind[] nodes, Dice random, int x, int y, NodeKind kind, int count)
    {
        int startX = x, startY = y;
        for (var tries = 0; count > 0 && tries < 200; tries++)
        {
            if (World.Inside(x, y) && nodes[y * World.Size + x] != kind) { nodes[y * World.Size + x] = kind; count--; }
            if (random.Next(2) == 0) x += random.Next(3) - 1; else y += random.Next(3) - 1;
            if (Math.Abs(x - startX) > 2 || Math.Abs(y - startY) > 2) (x, y) = (startX, startY);
        }
    }

    /// <summary>De 0 a 255, variando devagar: pontos sorteados a cada <paramref name="cell"/> casas, ligados suavemente.</summary>
    private static int Noise(uint seed, int x, int y, int cell)
    {
        int cx = x / cell, cy = y / cell, fx = x % cell, fy = y % cell;
        int At(int px, int py) => (int)(Hash(seed, px, py) & 255);
        var top = At(cx, cy) * (cell - fx) + At(cx + 1, cy) * fx;
        var bottom = At(cx, cy + 1) * (cell - fx) + At(cx + 1, cy + 1) * fx;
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
