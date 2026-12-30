namespace EzProtec.Core.Rts;

/// <summary>Leva uma pessoa. Fica onde foi deixado, e qualquer um da vila pode pegá-lo ali.</summary>
public sealed class Boat
{
    public int Id { get; init; }
    public int Owner { get; init; }
    public int X { get; internal set; }
    public int Y { get; internal set; }
    /// <summary>Id de quem está nele, ou 0. Sai das unidades; não vai para o save.</summary>
    public int Captain { get; internal set; }
    internal int Tile => World.At(X, Y);
}

/// <summary>Pontes, cais e barcos.</summary>
public sealed partial class World
{
    public List<Boat> Boats { get; } = [];
    public Boat? FindBoat(int id) => Boats.Find(b => b.Id == id);
    public Boat? BoatAt(int x, int y) => Boats.Find(b => b.X == x && b.Y == y);

    /// <summary>Somado ao id de um barco a pegar, na escolha de trabalho.</summary>
    private const int BoatTask = 1 << 29;
    private const int SmallestLake = 40;

    /// <summary>A busca de caminho é de quem está em um barco: anda na água, e não em terra.</summary>
    private bool _afloat;
    /// <summary>Por casa: o número do pedaço de água em que está, a partir de 1, ou 0 em terra e no vau.</summary>
    private int[]? _lakes;
    private readonly List<int> _lakeSizes = [0];

    // ---------- Lagos ----------

    /// <summary>A água não muda, então a divisão é feita uma vez, quando a vila começa a navegar.</summary>
    private int LakeOf(int tile)
    {
        if (_lakes is null)
        {
            _lakes = new int[Size * Size];
            var open = new Queue<int>();
            for (var start = 0; start < _lakes.Length; start++)
            {
                if (_lakes[start] != 0 || _ground[start] < Ground.Shallow) continue;
                var (lake, size) = (_lakeSizes.Count, 0);
                _lakes[start] = lake;
                open.Enqueue(start);
                while (open.TryDequeue(out var at))
                {
                    size++;
                    for (var side = 0; side < 4; side++)
                    {
                        int x = at % Size + (side == 0 ? -1 : side == 1 ? 1 : 0), y = at / Size + (side == 2 ? -1 : side == 3 ? 1 : 0);
                        if (!Inside(x, y) || _lakes[At(x, y)] != 0 || _ground[At(x, y)] < Ground.Shallow) continue;
                        _lakes[At(x, y)] = lake;
                        open.Enqueue(At(x, y));
                    }
                }
                _lakeSizes.Add(size);
            }
        }
        return _lakes[tile];
    }

    /// <summary>Casa de água encostada na construção, no maior lago dela, ou -1.</summary>
    private int WaterBeside(int x, int y, int size)
    {
        int best = -1, most = SmallestLake - 1;
        for (var ty = y - 1; ty <= y + size; ty++)
            for (var tx = x - 1; tx <= x + size; tx++)
            {
                if (tx >= x && ty >= y && tx < x + size && ty < y + size || !Inside(tx, ty) || _ground[At(tx, ty)] < Ground.Shallow) continue;
                if (_lakeSizes[LakeOf(At(tx, ty))] is var lake && lake <= most) continue;
                (best, most) = (At(tx, ty), lake);
            }
        return best;
    }

    /// <summary>Terra encostada no lago do barco, para os testes.</summary>
    internal bool Inland(int x, int y, Boat boat) => Enumerable.Range(0, 9).Any(i => Inside(x + i % 3 - 1, y + i / 3 - 1) && LakeOf(At(x + i % 3 - 1, y + i / 3 - 1)) == LakeOf(boat.Tile));

    // ---------- Pontes ----------

    /// <returns>0 sem ponte; 1 planejada; 2 pronta. Usa o mesmo registro das cercas, que só existem em terra.</returns>
    public int BridgeAt(int x, int y) => Inside(x, y) && _ground[At(x, y)] >= Ground.Shallow ? FenceAt(x, y) : 0;

    private string? DrawBridge(int player, int x1, int y1, int x2, int y2)
    {
        if (x1 > x2) (x1, x2) = (x2, x1);
        if (y1 > y2) (y1, y2) = (y2, y1);
        var p = Players[player];
        if (!p.Knows(Tech.Bridges)) return "Fazer pontes precisa da pesquisa Pontes.";
        List<int> tiles = [];
        for (var y = y1; y <= y2; y++)
            for (var x = x1; x <= x2; x++)
                if (_ground[At(x, y)] >= Ground.Shallow && _fence[At(x, y)] == 0 && (_zone[At(x, y)] == 0 || _zone[At(x, y)] >> 3 == player)) tiles.Add(At(x, y));
        if (tiles.Count == 0) return "A ponte precisa passar por cima da água.";
        if (p.Fences.Count + tiles.Count > Rules.MaxFences) return $"A vila pode ter até {Rules.MaxFences} casas de cerca e ponte.";
        if (p.Stock[(int)Resource.Wood] < tiles.Count * Rules.BridgeWood) return $"Faltam recursos: a ponte precisa de {tiles.Count * Rules.BridgeWood} de madeira.";
        p.Stock[(int)Resource.Wood] -= tiles.Count * Rules.BridgeWood;
        foreach (var tile in tiles) { SetZone(tile, player, ZoneKind.None); SetFence(tile, player, 1); }
        _unreachable.Clear();
        MapVersion++;
        return null;
    }

    // ---------- Barcos ----------

    public int DocksOf(int player) => Buildings.Count(b => b.Owner == player && b.Done && b.Kind == BuildingKind.Dock);
    public int BoatsOf(int player) => Boats.Count(b => b.Owner == player);

    private string? OrderBoat(Building dock)
    {
        var p = Players[dock.Owner];
        if (!dock.Done) return "O cais ainda está em obras.";
        if (BoatsOf(dock.Owner) + Buildings.Where(b => b.Owner == dock.Owner && b.Kind == BuildingKind.Dock).Sum(b => b.Queue) >= DocksOf(dock.Owner) * Rules.BoatsPerDock) return $"Cada cais comporta {Rules.BoatsPerDock} barcos.";
        if (dock.Queue >= Rules.MaxQueue) return "A fila está cheia.";
        if (!p.CanPay(Rules.BoatCost)) return "Faltam recursos.";
        p.Pay(Rules.BoatCost);
        dock.Queue++;
        return null;
    }

    private bool Launch(Building dock)
    {
        var beside = WaterBeside(dock.X, dock.Y, dock.Spec.Size);
        int tile = -1, nearest = 60;
        // Os outros barcos ficam ao lado, sempre onde dá para embarcar a pé.
        for (var y = Math.Max(0, dock.Y - 7); beside >= 0 && y < Math.Min(Size, dock.Y + 9); y++)
            for (var x = Math.Max(0, dock.X - 7); x < Math.Min(Size, dock.X + 9); x++)
                if (PathFinder.Distance(x - beside % Size, y - beside / Size) is var d && d < nearest && LakeOf(At(x, y)) == LakeOf(beside) && BoatAt(x, y) is null && Approachable(At(x, y))) (tile, nearest) = (At(x, y), d);
        if (tile < 0) return false;
        Boats.Add(new Boat { Id = _nextId++, Owner = dock.Owner, X = tile % Size, Y = tile / Size });
        Notices.Add((dock.Owner, "Barco pronto."));
        return true;
    }

    /// <summary>O barco sem ninguém mais perto, que não esteja prometido.</summary>
    private Boat? FreeBoat(Unit u)
    {
        Boat? best = null;
        var nearest = int.MaxValue;
        foreach (var b in Boats)
        {
            if (b.Owner != u.Owner || b.Captain != 0 || _unreachable.Contains(-b.Id) || Units.Exists(o => o != u && o.Order == Order.Board && o.Target == b.Id)) continue;
            if (PathFinder.Distance(b.X - u.X, b.Y - u.Y) is var d && d < nearest) (best, nearest) = (b, d);
        }
        return best;
    }

    /// <summary>Cardume de uma área de pesca alcançável por um barco daquele lago, ou -1.</summary>
    private int ShoalFor(Unit u, int from)
    {
        int best = -1, nearest = int.MaxValue, lake = LakeOf(from);
        var only = u.Job == Duty.Fish && AreaOf(u) is { Level: > AreaLevel.Preferred } own ? own.Id : 0;
        foreach (var tile in Players[u.Owner].Zones[(int)ZoneKind.Fish])
        {
            if (only != 0 && _area[tile] != only) continue;
            // O barco fica com o fundo; o que se alcança a pé é o último a ser buscado.
            var d = PathFinder.Distance(tile % Size - from % Size, tile / Size - from / Size);
            if (d < nearest && NodeAt(tile) == NodeKind.Fish && Approachable(tile)) d += 4000;
            if (d < nearest && NodeAt(tile) == NodeKind.Fish && LakeOf(tile) == lake && !_claimed.Contains(tile) && !_unreachable.Contains(tile)) (best, nearest) = (tile, d);
        }
        return best;
    }

    private void Board(Unit u)
    {
        if (FindBoat(u.Target) is not { Captain: 0 } boat || boat.Owner != u.Owner) { Rest(u); return; }
        var goal = new NearRect(boat.X, boat.Y, 1, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            if (!u.Tried) GoTo(u, goal);
            else if (u.Auto) GiveUp(u);
            else { u.Wants = NodeKind.None; Rest(u); }
            return;
        }
        boat.Captain = u.Id;
        u.Boat = boat.Id;
        StepTo(u, boat.Tile);
        if (u.Auto && ShoalFor(u, boat.Tile) is >= 0 and var shoal) Start(u, Duty.Fish, shoal);
        else if (u.Auto) Rest(u);
        else if (u.Wants == NodeKind.Fish) Give(u, Order.Gather, u.Tile);
        else { Give(u, Order.Idle, -1); u.Holding = true; }
    }

    /// <summary>Onde, em terra, fica o que ele vai fazer; -1 se dá para fazer do barco.</summary>
    internal int AshoreFor(Unit u)
    {
        switch (u.Order)
        {
            case Order.Move: return _ground[u.Target] >= Ground.Shallow && FenceAt(u.Target % Size, u.Target / Size) != 2 ? -1 : u.Target;
            case Order.Gather: return u.Returning || u.Target < 0 || u.Wants == NodeKind.Fish ? -1 : u.Target;
            case Order.Tend or Order.Fence: return u.Target;
            case Order.Build or Order.Mine or Order.Study or Order.Craft: return FindBuilding(u.Target) is { } b ? At(b.X, b.Y) : -1;
            case Order.Capture or Order.Hunt or Order.Care: return !u.Returning && FindAnimal(u.Target) is { } a ? a.Tile : -1;
            default: return -1;
        }
    }

    /// <summary>Navega até a margem mais próxima do destino e desce; o barco fica ali.</summary>
    private void GoAshore(Unit u, int target)
    {
        int lake = LakeOf(u.Tile), best = -1, step = -1, nearest = int.MaxValue;
        for (var tile = 0; tile < _ground.Length; tile++)
        {
            if (_lakes![tile] != lake) continue;
            // O caminho do barco pesa pouco: importa mais descer do lado certo.
            var d = 4 * PathFinder.Distance(tile % Size - target % Size, tile / Size - target / Size) + PathFinder.Distance(tile % Size - u.X, tile / Size - u.Y);
            if (d >= nearest || BoatAt(tile % Size, tile / Size) is { } other && other.Id != u.Boat) continue;
            for (var i = 0; i < 9; i++)
                if (i != 4 && CanWalk(tile % Size + i % 3 - 1, tile / Size + i / 3 - 1) && !IsWading(At(tile % Size + i % 3 - 1, tile / Size + i / 3 - 1))) { (best, step, nearest) = (tile, At(tile % Size + i % 3 - 1, tile / Size + i / 3 - 1), d); break; }
        }
        if (best < 0) { Give(u, Order.Idle, -1); u.Holding = true; return; }
        if (best != u.Tile)
        {
            if (_paths.Spent >= SearchBudget) return;
            var goal = new NearRect(best % Size, best / Size, 1, 0);
            if (Route(u, ref goal)) u.PathAt = 0; else { Give(u, Order.Idle, -1); u.Holding = true; }
            return;
        }
        FindBoat(u.Boat)!.Captain = 0;
        u.Boat = 0;
        StepTo(u, step);
        u.ClearPath();
    }

    /// <summary>Entrega o que pescou no cais ou em outro lugar encostado na água; sem um, desce e leva a pé.</summary>
    private bool HasPort(Unit u) => Players[u.Owner].DropOffs.Exists(b => PortOf(b) == LakeOf(u.Tile));

    private int PortOf(Building b)
    {
        var water = WaterBeside(b.X, b.Y, b.Spec.Size);
        return water < 0 ? -1 : LakeOf(water);
    }
}
