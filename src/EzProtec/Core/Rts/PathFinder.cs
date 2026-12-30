namespace EzProtec.Core.Rts;

internal interface IGoal
{
    bool Reached(int x, int y);
    /// <summary>Custo mínimo que falta; 0 se o destino não é conhecido.</summary>
    int Estimate(int x, int y);
}

/// <summary>
/// Busca A* na grade. As tabelas são criadas uma vez e marcadas por busca, então procurar caminho não gera lixo na memória.
/// </summary>
internal sealed class PathFinder(World world)
{
    private const int Size = World.Size;
    private readonly int[] _cost = new int[Size * Size], _from = new int[Size * Size], _stamp = new int[Size * Size];
    private readonly PriorityQueue<int, int> _open = new(1024);
    private int _search;

    /// <summary>Casas examinadas desde a última vez que foi zerado; limita o trabalho por passo.</summary>
    public int Spent { get; set; }

    /// <summary>As mesmas marcas, para quem só quer saber por onde já passou.</summary>
    public int NewMark() => ++_search;
    /// <returns>Falso se a casa já tinha essa marca.</returns>
    public bool Mark(int tile, int mark) { if (_stamp[tile] == mark) return false; _stamp[tile] = mark; return true; }

    /// <param name="path">Recebe as casas até o destino ou, se for inalcançável, até a mais próxima dele.</param>
    public bool Find<TGoal>(int start, ref TGoal goal, List<int> path, int maxCost = int.MaxValue) where TGoal : struct, IGoal
    {
        path.Clear();
        _open.Clear();
        _search++;
        _stamp[start] = _search;
        _cost[start] = 0;
        _from[start] = -1;
        int best = start, bestLeft = int.MaxValue, end = -1;
        _open.Enqueue(start, 0);
        while (_open.TryDequeue(out var tile, out var priority))
        {
            int x = tile % Size, y = tile / Size, cost = _cost[tile], left = goal.Estimate(x, y);
            if (priority > cost + left) continue; // já saiu da fila por um caminho melhor
            Spent++;
            if (goal.Reached(x, y) && world.CanStop(tile, start)) { end = tile; break; }
            if (left < bestLeft && world.CanStop(tile, start)) (best, bestLeft) = (tile, left);
            if (cost >= maxCost) continue;
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if ((dx | dy) == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    var brush = !world.CanWalk(nx, ny, start);
                    if (brush && (dx != 0 && dy != 0 || !World.Inside(nx, ny) || !world.CanBrush(tile, World.At(nx, ny)))) continue;
                    // Na diagonal, não atravessa a quina de um obstáculo.
                    if (dx != 0 && dy != 0 && (!world.CanWalk(nx, y, start) || !world.CanWalk(x, ny, start))) continue;
                    int next = ny * Size + nx, total = cost + (dx != 0 && dy != 0 ? 14 : 10) * (world.IsWading(next) ? Rules.WadeSlowdown : brush ? 2 : 1);
                    if (_stamp[next] == _search && _cost[next] <= total) continue;
                    _stamp[next] = _search;
                    _cost[next] = total;
                    _from[next] = tile;
                    _open.Enqueue(next, total + goal.Estimate(nx, ny));
                }
        }
        for (var tile = end >= 0 ? end : best; tile != start && tile >= 0; tile = _from[tile]) path.Add(tile);
        path.Reverse();
        return end >= 0;
    }

    public static int Distance(int dx, int dy)
    {
        dx = Math.Abs(dx); dy = Math.Abs(dy);
        return 10 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy);
    }
}

/// <summary>Chegar a no máximo <paramref name="Reach"/> casas de um retângulo (0 é dentro dele).</summary>
internal readonly record struct NearRect(int X, int Y, int Size, int Reach) : IGoal
{
    public static int Gap(int v, int start, int size) => v < start ? start - v : v >= start + size ? v - start - size + 1 : 0;
    public bool Reached(int x, int y) => Math.Max(Gap(x, X, Size), Gap(y, Y, Size)) <= Reach;
    public int Estimate(int x, int y) => PathFinder.Distance(Math.Max(0, Gap(x, X, Size) - Reach), Math.Max(0, Gap(y, Y, Size) - Reach));
}

/// <summary>Encostar no recurso mais próximo de um tipo; <see cref="Found"/> diz em qual.</summary>
internal struct NearNode(World world, NodeKind kind, int owner) : IGoal
{
    public int Found = -1;

    public bool Reached(int x, int y)
    {
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if (World.Inside(x + dx, y + dy) && (Rules.Job(world.NodeAt(x + dx, y + dy)) == kind || kind == NodeKind.Tree && world.HasPile(World.At(x + dx, y + dy), owner)))
                {
                    Found = World.At(x + dx, y + dy);
                    return true;
                }
        return false;
    }

    public readonly int Estimate(int x, int y) => 0;
}

/// <summary>Encostar em qualquer das construções dadas (as que recebem recursos).</summary>
internal readonly struct NearAny(List<Building> places) : IGoal
{
    public bool Reached(int x, int y) => Estimate(x, y) == 0;

    public int Estimate(int x, int y)
    {
        var best = int.MaxValue;
        foreach (var b in places) best = Math.Min(best, new NearRect(b.X, b.Y, b.Spec.Size, 1).Estimate(x, y));
        return best;
    }
}
