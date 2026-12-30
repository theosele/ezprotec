namespace EzProtec.Core.Rts;

/// <summary>Árvores tiradas de vez ou plantadas onde o jogador quer. Quem corta árvores cuida das duas coisas.</summary>
public sealed partial class World
{
    /// <summary>Somado à casa onde plantar uma árvore, para não se confundir com uma a cortar.</summary>
    private const int PlantTask = 1 << 26;
    private const int MaxTreeMarks = 600;

    /// <summary>Casa -> dono * 2, mais 1 se é para plantar.</summary>
    private readonly Dictionary<int, int> _treeMarks = [];
    /// <summary>Casas em que o que nasce não é mais o que a seed pôs.</summary>
    private readonly HashSet<int> _remade = [];

    /// <returns>0 sem marca; 1 para limpar; 2 para plantar.</returns>
    public int TreeMarkAt(int x, int y) => _treeMarks.TryGetValue(At(x, y), out var mark) ? 1 + (mark & 1) : 0;
    public bool HasTreeMarks => _treeMarks.Count > 0;

    private int RegrowTicks(NodeKind kind) => Rules.RegrowTicks(kind) * Rules.Scarcity(Level);

    private string? MarkTrees(int player, bool plant, int x1, int y1, int x2, int y2)
    {
        if (x1 > x2) (x1, x2) = (x2, x1);
        if (y1 > y2) (y1, y2) = (y2, y1);
        var found = false;
        for (var y = y1; y <= y2; y++)
            for (var x = x1; x <= x2; x++)
            {
                var tile = At(x, y);
                if (plant ? !CanPlant(tile) : _kinds[tile] is not (NodeKind.Tree or NodeKind.Fruit)) continue;
                found = true;
                if (!plant && _kinds[tile] == NodeKind.Tree && _amounts[tile] == 0) { Remake(tile, NodeKind.None); continue; } // só um toco
                if (_treeMarks.Count >= MaxTreeMarks && !_treeMarks.ContainsKey(tile)) return $"Limite: {MaxTreeMarks} casas.";
                _treeMarks[tile] = player << 1 | (plant ? 1 : 0);
            }
        MapVersion++;
        _unreachable.Clear();
        return found ? null : plant ? "Só em solo livre, comum ou fértil." : "Nenhuma árvore aí.";
    }

    private bool CanPlant(int tile) => _kinds[tile] == NodeKind.None && _ground[tile] <= Ground.Fertile && CanRegrow(tile) && !_piles.ContainsKey(tile);
    public bool CanPlantAt(int x, int y) => Inside(x, y) && CanPlant(At(x, y));

    private void EraseTreeMarks(int player, int x1, int y1, int x2, int y2)
    {
        foreach (var tile in _treeMarks.Where(m => m.Value >> 1 == player).Select(m => m.Key).ToArray())
            if (tile % Size >= Math.Min(x1, x2) && tile % Size <= Math.Max(x1, x2) && tile / Size >= Math.Min(y1, y2) && tile / Size <= Math.Max(y1, y2)) _treeMarks.Remove(tile);
    }

    private void Remake(int tile, NodeKind kind)
    {
        _kinds[tile] = kind;
        _amounts[tile] = 0;
        _remade.Add(tile);
        _changed.Remove(tile);
        _treeMarks.Remove(tile);
        _cuts.Remove(tile);
        // Uma muda bem cuidada leva metade do tempo.
        if (kind != NodeKind.None) _changed[tile] = Time + RegrowTicks(kind) / 2;
        MapVersion++;
    }

    /// <summary>Árvores derrubadas em áreas, à espera de serem plantadas de novo.</summary>
    private readonly HashSet<int> _stumps = [];

    /// <summary>Marca o replantio conforme cada área pede. Fora delas a mata volta sozinha.</summary>
    private void CheckStumps()
    {
        if (_stumps.Count == 0) return;
        Dictionary<int, bool> bare = [];
        foreach (var tile in _stumps.Order().ToArray())
        {
            if (_piles.ContainsKey(tile)) continue; // espera levarem a madeira
            if (_kinds[tile] != NodeKind.None || !CanPlant(tile) && FindArea(_area[tile]) is null) { _stumps.Remove(tile); continue; }
            if (FindArea(_area[tile]) is not { Kind: ZoneKind.Chop } area)
            {
                _stumps.Remove(tile);
                Remake(tile, NodeKind.Tree);
                _changed[tile] = Time + RegrowTicks(NodeKind.Tree);
                continue;
            }
            if (area.Replant == Replant.Never || _treeMarks.Count >= MaxTreeMarks || !CanPlant(tile)) continue;
            if (area.Replant == Replant.WhenEmpty)
            {
                if (!bare.TryGetValue(area.Id, out var empty)) bare[area.Id] = empty = !Players[area.Owner].Zones[(int)ZoneKind.Chop].Exists(t => _area[t] == area.Id && NodeAt(t) == NodeKind.Tree);
                if (!empty) continue;
            }
            _stumps.Remove(tile);
            _treeMarks[tile] = area.Owner << 1 | 1;
        }
    }

    private int FindMarkedTree(Unit u)
    {
        if (_treeMarks.Count == 0) return -1;
        var tied = u.Job == Duty.Chop && LevelFor(u) > AreaLevel.Preferred;
        int best = -1, nearest = int.MaxValue;
        foreach (var (tile, mark) in _treeMarks)
        {
            if (mark >> 1 != u.Owner || tied && AreaAt(tile % Size, tile / Size)?.Kind != ZoneKind.Chop) continue;
            var d = PathFinder.Distance(tile % Size - u.X, tile / Size - u.Y);
            if (d > nearest || d == nearest && tile > best || !Free(tile) || (mark & 1) != 0 && !CanPlant(tile)) continue;
            (best, nearest) = (tile, d);
        }
        return best < 0 ? -1 : (_treeMarks[best] & 1) != 0 ? PlantTask + best : best;
    }

    private void PlantTree(Unit u)
    {
        var tile = u.Target;
        if (!_treeMarks.TryGetValue(tile, out var mark) || mark != (u.Owner << 1 | 1) || !CanPlant(tile)) { _treeMarks.Remove(tile); Rest(u); return; }
        var goal = new NearRect(tile % Size, tile / Size, 1, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            if (u.Tried) GiveUp(u); else GoTo(u, goal);
            return;
        }
        u.Working = true;
        u.Tried = false;
        if ((u.Work += Effort(u, Duty.Chop)) < Rules.PlantTicks) return;
        Remake(tile, NodeKind.Tree);
        Rest(u);
    }
}
