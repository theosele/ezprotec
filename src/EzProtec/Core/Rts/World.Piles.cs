namespace EzProtec.Core.Rts;

/// <summary>Uma árvore só dá madeira depois de cair. O que ninguém consegue carregar fica no chão, para ser buscado depois.</summary>
public sealed partial class World
{
    private readonly record struct Pile(int Owner, int Amount);

    /// <summary>Casa -> madeira no chão, de quem derrubou a árvore.</summary>
    private readonly Dictionary<int, Pile> _piles = [];
    /// <summary>Casa -> trabalho já feito em uma árvore que ainda está de pé.</summary>
    private readonly Dictionary<int, int> _cuts = [];

    /// <summary>Madeira no chão da casa.</summary>
    public int PileAt(int x, int y) => _piles.TryGetValue(At(x, y), out var pile) ? pile.Amount : 0;
    public int PiledBy(int player) => _piles.Values.Sum(p => p.Owner == player ? p.Amount : 0);
    /// <summary>Quanto da derrubada já foi feito, em porcentagem.</summary>
    public int CutAt(int x, int y) => _cuts.TryGetValue(At(x, y), out var done) ? 100 * done / Math.Max(1, FellWork(At(x, y))) : 0;

    private int FellWork(int tile) => _amounts[tile] * Rules.FellTicks;
    internal bool HasPile(int tile, int owner) => _piles.TryGetValue(tile, out var pile) && pile.Owner == owner;

    /// <summary>Ao lado de uma árvore ou da madeira dela.</summary>
    private void Chop(Unit u)
    {
        var tile = u.Target;
        if (u.Amount > 0 && u.Carries != Item.Wood || u.Amount >= CapacityOf(u)) { u.Returning = true; u.ClearPath(); return; }
        if (_piles.TryGetValue(tile, out var pile))
        {
            if ((u.Auto || u.Single) && IsFull(u.Owner, Resource.Wood)) { Rest(u); return; } // não cabe: fica no chão
            u.Working = true;
            u.Tried = false;
            u.Carries = Item.Wood;
            if ((u.Work += Effort(u, Duty.Chop)) < Rules.PickTicks) return;
            u.Work = 0;
            u.Amount++;
            if (pile.Amount > 1) _piles[tile] = pile with { Amount = pile.Amount - 1 }; else _piles.Remove(tile);
            if (u.Amount >= CapacityOf(u)) { u.Returning = true; u.ClearPath(); }
            return;
        }
        u.Working = true;
        u.Tried = false;
        var done = _cuts.GetValueOrDefault(tile) + Effort(u, Duty.Chop);
        if (done < FellWork(tile)) { _cuts[tile] = done; return; }
        var wood = _amounts[tile];
        _amounts[tile] = 1;
        Take(tile);
        Drop(tile, u.Owner, wood);
    }

    /// <summary>Põe a madeira na casa ou, se ela estiver ocupada, na mais próxima que estiver livre.</summary>
    private void Drop(int tile, int owner, int amount)
    {
        for (var ring = 0; ring < 12; ring++)
            for (var dy = -ring; dy <= ring; dy++)
                for (var dx = -ring; dx <= ring; dx++)
                {
                    int x = tile % Size + dx, y = tile / Size + dy;
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring || !CanWalk(x, y) || _ground[At(x, y)] >= Ground.Shallow || _piles.ContainsKey(At(x, y)) || _treeMarks.ContainsKey(At(x, y))) continue;
                    _piles[At(x, y)] = new Pile(owner, amount);
                    return;
                }
    }

    /// <summary>A madeira da vila mais próxima que ninguém está buscando, ou -1.</summary>
    private int FindPile(Unit u)
    {
        if (_piles.Count == 0) return -1;
        var tied = u.Job == Duty.Chop && LevelFor(u) > AreaLevel.Preferred;
        int best = -1, nearest = int.MaxValue;
        foreach (var (tile, pile) in _piles)
        {
            if (pile.Owner != u.Owner || tied && AreaAt(tile % Size, tile / Size)?.Kind != ZoneKind.Chop) continue;
            var d = PathFinder.Distance(tile % Size - u.X, tile / Size - u.Y);
            if (d > nearest || d == nearest && tile > best || !Free(tile)) continue;
            (best, nearest) = (tile, d);
        }
        return best;
    }

    /// <summary>Uma tarefa só, naquela casa: ao terminar, ninguém passa para a próxima.</summary>
    private string? Perform(int player, List<Unit> units, int x, int y)
    {
        if (units.Count == 0) return "Ninguém disponível.";
        var tile = At(x, y);
        var node = _piles.ContainsKey(tile) ? NodeKind.Tree : NodeAt(tile);
        var field = _zone[tile] == (player << 3 | (int)ZoneKind.Grow);
        if (node == NodeKind.None && field && _crops.TryGetValue(tile, out var ripe) && ripe > Time) return "Ainda está crescendo.";
        foreach (var u in units)
        {
            if (u.Boat != 0 || node == NodeKind.Fish && !Approachable(tile) || node == NodeKind.None && !field && !_blood.ContainsKey(tile)) { OrderTo([u], x, y); continue; }
            u.Post = -1;
            Give(u, node != NodeKind.None ? Order.Gather : field ? Order.Tend : Order.Clean, tile);
            u.Wants = Rules.Job(node);
            u.Single = true;
        }
        return null;
    }

    private void WritePiles(System.IO.BinaryWriter w)
    {
        w.Write((ushort)_piles.Count);
        foreach (var (tile, pile) in _piles.OrderBy(p => p.Key)) { w.Write((ushort)tile); w.Write((byte)pile.Owner); w.Write((short)pile.Amount); }
        w.Write((ushort)_cuts.Count);
        foreach (var (tile, done) in _cuts.OrderBy(c => c.Key)) { w.Write((ushort)tile); w.Write(done); }
        var single = Units.FindAll(u => u.Single);
        w.Write((ushort)single.Count);
        foreach (var u in single) w.Write(u.Id);
    }

    private void ReadPiles(System.IO.BinaryReader r)
    {
        for (var n = (int)r.ReadUInt16(); n > 0; n--)
            Check(_piles.TryAdd(Range(r.ReadUInt16(), 0, Size * Size - 1), new Pile(Range(r.ReadByte(), 0, Players.Count - 1), Range(r.ReadInt16(), 1, Rules.FullAmount(NodeKind.Tree)))));
        for (var n = (int)r.ReadUInt16(); n > 0; n--)
        {
            var tile = Range(r.ReadUInt16(), 0, Size * Size - 1);
            Check(NodeAt(tile) == NodeKind.Tree && _cuts.TryAdd(tile, Range(r.ReadInt32(), 0, FellWork(tile))));
        }
        for (var n = (int)r.ReadUInt16(); n > 0; n--) { var id = r.ReadInt32(); var u = Units.Find(o => o.Id == id); Check(u is not null); u!.Single = true; }
    }

    // ---------- Vielas ----------

    /// <summary>Construções em que dá para passar rente às laterais, como nas vielas entre duas casas.</summary>
    private static bool HasAlley(BuildingKind kind) => kind is not (BuildingKind.Center or BuildingKind.Mine or BuildingKind.Dock or BuildingKind.Barricade);

    /// <summary>Uma pessoa passa pela coluna da esquerda ou da direita da construção, sem atravessá-la de um lado ao outro. As feras e o gado, não.</summary>
    internal bool CanBrush(int from, int to)
    {
        if (_afloat || _prowling || _occupied[to] == 0) return false;
        var b = _byId[_occupied[to]];
        var x = to % Size;
        return HasAlley(b.Kind) && (x == b.X || x == b.X + b.Spec.Size - 1) && (_occupied[from] != b.Id || x == from % Size);
    }

    /// <summary>Ninguém para em uma viela: só passa.</summary>
    internal bool CanStop(int tile, int start) => tile == start || _throughWalls || _afloat || _occupied[tile] == 0;

    /// <summary>Para que lado da casa é desenhado quem passa rente a uma construção: -1, 1 ou 0.</summary>
    public int LeanAt(int x, int y) => BuildingAt(x, y) is not { } b || !HasAlley(b.Kind) ? 0 : x == b.X + b.Spec.Size - 1 ? 1 : x == b.X ? -1 : 0;
}
