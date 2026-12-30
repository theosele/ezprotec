namespace EzProtec.Core.Rts;

public sealed partial class World
{
    /// <summary>Avança um décimo de segundo.</summary>
    public void Tick()
    {
        Time++;
        _paths.Spent = 0;
        FindWars();
        // Cada passo começa por uma unidade diferente, para o limite de buscas não prejudicar sempre as mesmas.
        for (int i = 0, n = Units.Count; i < n; i++) Advance(Units[(i + Time) % n]);
        BuryTheSlain();
        CheckParties();
        for (var i = 0; i < Buildings.Count; i++) Advance(Buildings[i]);
        AdvanceAnimals();
        FireTowers();
        if (Time % LookEvery == 0) { SpreadAlarm(); CheckWar(); BleedAll(); }
        if (Time % Rules.BirthEvery == 0) CheckFamilies();
        if (Time % Rules.TicksPerSecond == 0) { Regrow(); CheckHunger(); HandOutArms(); Worship(); FollowPlans(); CheckEvents(); CheckErrands(); CheckOffers(); }
        if (Time % 100 == 0) CheckStumps();
        if (Time % Moods.CheckEvery == 0) CheckMoods();
        if (Time % 600 == 0) _unreachable.Clear();
    }

    private void Regrow()
    {
        _regrown.Clear();
        foreach (var (tile, when) in _changed)
            if (when > 0 && when <= Time && CanRegrow(tile) && !_piles.ContainsKey(tile) && !Units.Exists(u => u.Tile == tile || (u.Walking && At(u.FromX, u.FromY) == tile)) && !Animals.Exists(a => a.Tile == tile))
                _regrown.Add(tile);
        if (_regrown.Count == 0) return;
        foreach (var tile in _regrown)
        {
            _amounts[tile] = (short)Rules.FullAmount(_kinds[tile]);
            _changed.Remove(tile);
        }
        MapVersion++;
    }

    private void Advance(Building b)
    {
        if (b is { Kind: BuildingKind.Dock, Queue: > 0 })
        {
            if (b.Training < Rules.TrainTicks) b.Training++;
            else if (Launch(b)) { b.Queue--; b.Training = 0; }
        }
        if (!Trains(b)) return;
        var p = Players[b.Owner];
        if (b.Queue > 0)
        {
            if (b.Training < Rules.TrainTicks) b.Training++;
            // Sem moradia (uma cabana foi demolida) ou sem espaço em volta, espera.
            else if (p.Units < p.Room && Spawn(b)) { b.Queue--; b.Training = 0; b.Gifted = false; }
        }
    }

    // ---------- Colonos ----------

    private void Advance(Unit u)
    {
        u.Working = false;
        Eat(u);
        if (u.Child && --u.Growth == 0) GrowUp(u);
        if (u.Walking && ++u.Step < u.StepLength) return;
        Watch(u);
        if (u.Order is Order.Stroll or Order.Lounge && Time >= u.NextLook) LookForWork(u); // passeando, continua de olho
        if (u.PathAt < u.Path.Count)
        {
            var next = u.Path[u.PathAt];
            _throughWoods = _throughWalls = u.Squeezing;
            _afloat = u.Boat != 0;
            var open = CanWalk(next % Size, next / Size, u.Tile) || (next % Size == u.X || next / Size == u.Y) && CanBrush(u.Tile, next);
            _throughWoods = _throughWalls = _afloat = false;
            if (open) { StepTo(u, next); u.PathAt++; if (u.Boat != 0) Sail(u); if (u.Order == Order.Capture) Pull(u); return; }
            u.ClearPath(); // algo surgiu no caminho
        }
        if (u.Boat != 0 && AshoreFor(u) is >= 0 and var land) { GoAshore(u, land); return; }
        switch (u.Order)
        {
            case Order.Board: Board(u); break;
            case Order.Mount: Mount(u); break;
            case Order.Leave: Leave(u); break;
            case Order.Idle when u.Drafted: HoldGround(u); break;
            case Order.Idle: LookForWork(u); break;
            case Order.Attack: Assail(u); break;
            case Order.Plunder or Order.Convert when u.Returning: Deliver(u); break;
            case Order.Plunder: Plunder(u); break;
            case Order.Convert: Convert(u); break;
            case Order.Move:
                // Depois de andar, espera um pouco antes de procurar o que fazer: pode vir outra ordem.
                if (u.Tried || u.Tile == u.Target) { Give(u, Order.Idle, -1); u.Auto = false; u.NextLook = Time + WaitAfterMove; }
                else GoTo(u, new NearRect(u.Target % Size, u.Target / Size, 1, 0));
                break;
            case Order.Gather when u.Returning: Deliver(u); break;
            case Order.Gather: Gather(u); break;
            case Order.Tend: Tend(u); break;
            case Order.Mine when u.Returning: Deliver(u); break;
            case Order.Mine: Mine(u); break;
            case Order.Build: Build(u); break;
            case Order.Study: Study(u); break;
            case Order.Craft: Craft(u); break;
            case Order.Fence: RaiseFence(u); break;
            case Order.Capture: Capture(u); break;
            case Order.Hunt when u.Returning: Deliver(u); break;
            case Order.Hunt: Hunt(u); break;
            case Order.Care: Care(u); break;
            case Order.Fight: Fight(u); break;
            case Order.Home: StayHome(u); break;
            case Order.Plant: PlantTree(u); break;
            case Order.Flee: Flee(u); break;
            case Order.Stroll: Stroll(u); break;
            case Order.Lounge: Lounge(u); break;
            case Order.Treat: Treat(u); break;
            case Order.Clean: Clean(u); break;
        }
    }

    private void StepTo(Unit u, int tile)
    {
        (u.FromX, u.FromY) = (u.X, u.Y);
        (u.X, u.Y) = (tile % Size, tile / Size);
        u.Step = 0;
        u.StepLength = u.X != u.FromX && u.Y != u.FromY ? Rules.DiagonalStep : Rules.StraightStep;
        if (u.Has(Gift.Swift)) u.StepLength--;
        if (u is { Order: Order.Attack, Boat: 0 }) u.StepLength--; // a carga alcança quem foge
        if (IsWading(u)) u.StepLength *= Rules.WadeSlowdown;
        else if (u.Order == Order.Stroll) u.StepLength *= 2;
        if (u.Mounted) u.StepLength /= 2;
    }

    private void Sail(Unit u)
    {
        var boat = FindBoat(u.Boat)!;
        (boat.X, boat.Y) = (u.X, u.Y);
        u.StepLength--; // mais rápido que a pé
    }

    /// <summary>Procura o caminho uma vez por objetivo; se o limite do passo acabou, tenta no próximo.</summary>
    private void GoTo(Unit u, NearRect goal)
    {
        if (_paths.Spent >= SearchBudget) return;
        // Um recurso no miolo da mata não vale abrir caminho; o resto, sim.
        (_throughWoods, _throughWalls) = (u.Order != Order.Gather, true);
        var hopeless = u.Boat == 0 && IsClosed(goal.X, goal.Y, goal.Size, u.Tile);
        _throughWoods = _throughWalls = false;
        var found = false;
        if (!hopeless) found = Route(u, ref goal, closed: u.Boat == 0 && IsClosed(goal.X, goal.Y, goal.Size, u.Tile));
        else if (u.Order == Order.Move) { u.Squeezing = false; _paths.Find(u.Tile, ref goal, u.Path); } // chega o mais perto que der
        else u.ClearPath();
        u.PathAt = 0;
        u.Tried = true;
        if (!found && u.Auto) GiveUp(u); // numa ordem direta, vai até onde der
    }

    private bool _throughWoods, _throughWalls;

    /// <summary>
    /// As árvores renascem e podem fechar alguém na mata. Se a busca falha dentro de um espaço pequeno, tenta de novo abrindo caminho por elas
    /// e, por fim, entre as construções. O mesmo se é o objetivo que está fechado.
    /// </summary>
    private bool Route<TGoal>(Unit u, ref TGoal goal, int maxCost = int.MaxValue, bool closed = false) where TGoal : struct, IGoal
    {
        if (u.Boat != 0)
        {
            _afloat = true;
            var sailed = _paths.Find(u.Tile, ref goal, u.Path, maxCost);
            _afloat = false;
            return sailed;
        }
        const int pocket = 300;
        var before = _paths.Spent;
        u.Squeezing = false;
        if (closed)
        {
            // Já se sabe que só entre as construções: poupa uma busca pelo mapa inteiro.
            _throughWoods = _throughWalls = true;
            u.Squeezing = _paths.Find(u.Tile, ref goal, u.Path, maxCost);
            _throughWoods = _throughWalls = false;
            return u.Squeezing;
        }
        if (_paths.Find(u.Tile, ref goal, u.Path, maxCost)) return true;
        if (_paths.Spent - before > pocket)
        {
            // Quem procura está solto; o lugar é que pode estar fechado por construções coladas.
            if (maxCost < int.MaxValue || _paths.Spent >= SearchBudget) return false;
            _throughWalls = true;
            u.Squeezing = _paths.Find(u.Tile, ref goal, u.Path, maxCost);
            _throughWalls = false;
            return u.Squeezing;
        }
        _throughWoods = true;
        u.Squeezing = _paths.Find(u.Tile, ref goal, u.Path, maxCost);
        if (!u.Squeezing)
        {
            _throughWalls = true;
            u.Squeezing = _paths.Find(u.Tile, ref goal, u.Path, maxCost);
            _throughWalls = false;
        }
        _throughWoods = false;
        if (!u.Squeezing) _paths.Find(u.Tile, ref goal, u.Path, maxCost); // fica com o caminho até onde dá
        return u.Squeezing;
    }

    private readonly int[] _ring = new int[300];

    /// <summary>O lugar está em um pedaço pequeno sem saída, e quem quer chegar nele está fora.</summary>
    private bool IsClosed(int x, int y, int size, int from)
    {
        int count = 0, first = _paths.NewMark();
        for (var ty = y - 1; ty <= y + size; ty++)
            for (var tx = x - 1; tx <= x + size; tx++) if (!Visit(tx, ty, -1)) return false;
        for (var i = 0; i < count; i++)
            for (var side = 0; side < 4; side++)
                if (!Visit(_ring[i] % Size + (side == 0 ? -1 : side == 1 ? 1 : 0), _ring[i] / Size + (side == 2 ? -1 : side == 3 ? 1 : 0), _ring[i])) return false;
        return true;

        bool Visit(int tx, int ty, int beside)
        {
            if (!CanWalk(tx, ty) && !(beside >= 0 && Inside(tx, ty) && CanBrush(beside, At(tx, ty))) || !_paths.Mark(At(tx, ty), first)) return true;
            if (count == _ring.Length || At(tx, ty) == from) return false;
            _ring[count++] = At(tx, ty);
            return true;
        }
    }

    private void Gather(Unit u)
    {
        if (u.Target < 0) { Rest(u); return; }
        int tx = u.Target % Size, ty = u.Target / Size;
        var beside = Math.Max(Math.Abs(tx - u.X), Math.Abs(ty - u.Y)) <= 1;
        if (beside && u.Wants == NodeKind.Tree && _kinds[u.Target] == NodeKind.Fruit && _treeMarks.TryGetValue(u.Target, out var mark) && (mark & 1) == 0)
        {
            // Uma árvore frutífera a tirar vira lenha.
            Remake(u.Target, NodeKind.Tree);
            _changed[u.Target] = 0;
            _amounts[u.Target] = (short)(Rules.FullAmount(NodeKind.Tree) / 2);
            _treeMarks[u.Target] = mark;
        }
        if (beside && u.Wants == NodeKind.Tree && (NodeAt(u.Target) == NodeKind.Tree || _piles.ContainsKey(u.Target))) { Chop(u); return; }
        if (beside && Rules.Job(NodeAt(u.Target)) == u.Wants && u.Wants != NodeKind.None)
        {
            Collect(u, u.Wants == NodeKind.Ruin ? RuinYield(u.Target) : Items.From(NodeAt(u.Target)), DutyOf(u) ?? Duty.Mine, Rules.GatherTicks(u.Wants), u.Target);
            return;
        }
        if (!beside && !u.Tried) { GoTo(u, new NearRect(tx, ty, 1, 1)); return; }
        if (u.Auto || u.Single) { Rest(u); return; }
        // Acabou, ou não dá para chegar nele: passa para o mais próximo do mesmo tipo.
        if (_paths.Spent >= SearchBudget) return;
        var goal = new NearNode(this, u.Wants, u.Owner);
        if (u.Wants != NodeKind.None && Route(u, ref goal, AutoGatherRange))
        {
            u.Target = goal.Found;
            u.PathAt = 0;
            u.Tried = true;
            u.Work = 0;
            return;
        }
        if (u.Wants != NodeKind.None) Notices.Add((u.Owner, $"{(u.Wants == NodeKind.Fish ? "Peixe" : u.Wants == NodeKind.Ruin ? "Ruínas" : Rules.ResourceNames[(int)Rules.Yields(u.Wants)])}: não há mais por perto."));
        u.ClearPath();
        u.Target = -1;
        u.Wants = NodeKind.None;
        if (u.Amount > 0) u.Returning = true; else Rest(u);
    }

    private void Mine(Unit u)
    {
        if (FindBuilding(u.Target) is not { Done: true } mine) { Rest(u); return; }
        var goal = new NearRect(mine.X, mine.Y, mine.Spec.Size, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            if (u.Tried) Rest(u); else GoTo(u, goal);
            return;
        }
        // Cada viagem traz uma coisa só, sorteada conforme o veio.
        var item = u.Amount > 0 && u.Carries is (Item.Stone or Item.Metal) ? u.Carries
            : IsFull(u.Owner, Resource.Metal) || !IsFull(u.Owner, Resource.Stone) && MapGenerator.Hash(Seed, u.Id, Time) % 100 >= MetalAt(mine.X, mine.Y) ? Item.Stone : Item.Metal;
        if (u.Amount == 0 && u.Work > 0 && u.Carries is Item.Stone or Item.Metal) item = u.Carries; // já começou a tirar
        Collect(u, item, Duty.Mine, Rules.MineTicks, -1);
    }

    /// <param name="node">Casa de onde sai o recurso, ou -1 se não acaba.</param>
    private void Collect(Unit u, Item item, Duty duty, int ticks, int node)
    {
        // Cada um carrega uma coisa por vez: entrega a que tem antes de juntar outra.
        if (u.Amount > 0 && u.Carries != item) { u.Returning = true; u.ClearPath(); return; }
        u.Working = true;
        u.Tried = false;
        u.Carries = item;
        if (u.Amount < CapacityOf(u))
        {
            if ((u.Work += Effort(u, duty)) < ticks) return;
            u.Work = 0;
            u.Amount++;
            if (node >= 0) Take(node);
        }
        if (u.Amount >= CapacityOf(u)) { u.Returning = true; u.ClearPath(); }
    }

    private void Take(int tile)
    {
        _changed[tile] = 0;
        if (--_amounts[tile] > 0) return;
        _cuts.Remove(tile);
        if (_treeMarks.ContainsKey(tile)) { Remake(tile, NodeKind.None); return; }
        if (_kinds[tile] == NodeKind.Tree && FindArea(_area[tile]) is { Kind: ZoneKind.Chop }) { Remake(tile, NodeKind.None); _stumps.Add(tile); return; }
        if (RegrowTicks(_kinds[tile]) is > 0 and var wait) _changed[tile] = Time + (_kinds[tile] == NodeKind.Fish ? wait * (4 + Math.Min(12, EmptyShoals(tile))) / 4 : wait);
        MapVersion++;
    }

    /// <summary>Quantos cardumes vizinhos estão esgotados: quanto mais, mais os peixes demoram a voltar.</summary>
    private int EmptyShoals(int tile)
    {
        var empty = 0;
        for (var y = Math.Max(0, tile / Size - 6); y <= Math.Min(Size - 1, tile / Size + 6); y++)
            for (var x = Math.Max(0, tile % Size - 6); x <= Math.Min(Size - 1, tile % Size + 6); x++)
                if (At(x, y) != tile && _kinds[At(x, y)] == NodeKind.Fish && _amounts[At(x, y)] == 0) empty++;
        return empty;
    }

    /// <summary>Esgota a casa, para os testes.</summary>
    internal void Empty(int x, int y) { while (_amounts[At(x, y)] > 0) Take(At(x, y)); }

    private void Deliver(Unit u)
    {
        var goal = new NearAny(Players[u.Owner].DropOffs);
        if (goal.Reached(u.X, u.Y))
        {
            var p = Players[u.Owner];
            var left = p.Space - p.Held((int)u.Carrying);
            p.Stock.Add(u.Carries, Math.Clamp(left, 0, u.Amount));
            if (left <= u.Amount && !u.Auto) u.Target = -1; // cheio: para de juntar
            u.Amount = 0;
            u.Returning = false;
            u.ClearPath();
            if (u.Target < 0) u.Wants = NodeKind.None;
            if (u.Target < 0 || u.Auto) Rest(u);
            return;
        }
        if (_paths.Spent >= SearchBudget) return;
        if (u.Boat != 0 && !HasPort(u)) { var home = Players[u.Owner].DropOffs[0]; GoAshore(u, At(home.X, home.Y)); return; }
        if (!u.Tried && Route(u, ref goal, closed: u.Boat == 0 && Players[u.Owner].DropOffs.TrueForAll(b => IsClosed(b.X, b.Y, b.Spec.Size, u.Tile)))) { u.PathAt = 0; u.Tried = true; }
        else { Give(u, Order.Idle, -1); u.NextLook = Time + 10 * LookEvery; } // cercado, sem ter onde entregar
    }

    private void Build(Unit u)
    {
        if (FindBuilding(u.Target) is not { Done: false } site) { AfterBuilding(u); return; }
        var goal = new NearRect(site.X, site.Y, site.Spec.Size, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            if (u.Tried) { Give(u, Order.Idle, -1); u.NextLook = Time + WaitAfterMove; } else GoTo(u, goal);
            return;
        }
        u.Working = true;
        u.Tried = false;
        site.Work = Math.Min(site.Spec.Work, site.Work + Effort(u, Duty.Build));
        if (!site.Done) return;
        MapVersion++;
        Recount();
        Notices.Add((site.Owner, $"{site.Spec.Name}: construção pronta."));
    }

    /// <summary>Terminada a obra: trabalha na mina, ajuda em outra obra próxima ou volta ao que coletava.</summary>
    private void AfterBuilding(Unit u)
    {
        if (u.Auto) { Rest(u); return; }
        if (FindBuilding(u.Target) is { Kind: BuildingKind.Mine } mine && mine.Owner == u.Owner && HasRoom(mine, u))
        {
            Give(u, Order.Mine, mine.Id);
            return;
        }
        Building? next = null;
        var nearest = 15 * 10;
        foreach (var b in Buildings)
            if (b.Owner == u.Owner && !b.Done && PathFinder.Distance(b.X - u.X, b.Y - u.Y) is var d && d < nearest) (next, nearest) = (b, d);
        if (next is not null) Give(u, Order.Build, next.Id);
        else Rest(u);
    }

    /// <summary>Volta ao recurso que coletava por ordem, se houver; senão, fica livre e já procura o que fazer.</summary>
    private void Rest(Unit u)
    {
        if (u.Wants != NodeKind.None && !u.Auto && !u.Single) { Give(u, Order.Gather, u.Tile); return; }
        Give(u, Order.Idle, -1);
        u.Wants = NodeKind.None;
        u.Auto = false;
        u.NextLook = 0;
        LookForWork(u);
    }
}
