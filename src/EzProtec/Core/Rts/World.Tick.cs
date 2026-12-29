namespace EzProtec.Core.Rts;

public sealed partial class World
{
    /// <summary>Avança um décimo de segundo.</summary>
    public void Tick()
    {
        Time++;
        _paths.Spent = 0;
        // Cada passo começa por uma unidade diferente, para o limite de buscas não prejudicar sempre as mesmas.
        for (int i = 0, n = Units.Count; i < n; i++) Advance(Units[(i + Time) % n]);
        CheckParties();
        for (var i = 0; i < Buildings.Count; i++) Advance(Buildings[i]);
        AdvanceAnimals();
        if (Time % Rules.BirthEvery == 0) CheckFamilies();
        if (Time % Rules.TicksPerSecond == 0) { Regrow(); CheckHunger(); }
        if (Time % 600 == 0) _unreachable.Clear();
    }

    private void Regrow()
    {
        _regrown.Clear();
        foreach (var (tile, when) in _changed)
            if (when > 0 && when <= Time && CanRegrow(tile) && !Units.Exists(u => u.Tile == tile || (u.Walking && At(u.FromX, u.FromY) == tile)) && !Animals.Exists(a => a.Tile == tile))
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
        if (b.Kind != BuildingKind.Center) return;
        var p = Players[b.Owner];
        if (b.Queue > 0)
        {
            if (b.Training < Rules.TrainTicks) b.Training++;
            // Sem moradia (uma cabana foi demolida) ou sem espaço em volta, espera.
            else if (p.Units < p.Room && Spawn(b)) { b.Queue--; b.Training = 0; }
        }
    }

    // ---------- Aldeões ----------

    private void Advance(Unit u)
    {
        u.Working = false;
        Eat(u);
        if (u.Child && --u.Growth == 0) GrowUp(u);
        if (u.Walking && ++u.Step < u.StepLength) return;
        if (u.PathAt < u.Path.Count)
        {
            var next = u.Path[u.PathAt];
            _throughWoods = u.Squeezing;
            _afloat = u.Boat != 0;
            var open = CanWalk(next % Size, next / Size, u.Tile);
            _throughWoods = _afloat = false;
            if (open) { StepTo(u, next); u.PathAt++; if (u.Boat != 0) Sail(u); if (u.Order == Order.Capture) Pull(u); return; }
            u.ClearPath(); // algo surgiu no caminho
        }
        if (u.Boat != 0 && AshoreFor(u) is >= 0 and var land) { GoAshore(u, land); return; }
        switch (u.Order)
        {
            case Order.Board: Board(u); break;
            case Order.Mount: Mount(u); break;
            case Order.Leave: Leave(u); break;
            case Order.Idle: LookForWork(u); break;
            case Order.Move:
                // Depois de andar, espera um pouco antes de procurar o que fazer: pode vir outra ordem.
                if (u.Tried || u.Tile == u.Target) { Give(u, Order.Idle, -1); u.NextLook = Time + WaitAfterMove; }
                else GoTo(u, new NearRect(u.Target % Size, u.Target / Size, 1, 0));
                break;
            case Order.Gather when u.Returning: Deliver(u); break;
            case Order.Gather: Gather(u); break;
            case Order.Tend: Tend(u); break;
            case Order.Mine when u.Returning: Deliver(u); break;
            case Order.Mine: Mine(u); break;
            case Order.Build: Build(u); break;
            case Order.Study: Study(u); break;
            case Order.Fence: RaiseFence(u); break;
            case Order.Capture: Capture(u); break;
            case Order.Hunt when u.Returning: Deliver(u); break;
            case Order.Hunt: Hunt(u); break;
            case Order.Care: Care(u); break;
        }
    }

    private void StepTo(Unit u, int tile)
    {
        (u.FromX, u.FromY) = (u.X, u.Y);
        (u.X, u.Y) = (tile % Size, tile / Size);
        u.Step = 0;
        u.StepLength = u.X != u.FromX && u.Y != u.FromY ? Rules.DiagonalStep : Rules.StraightStep;
        if (IsWading(u)) u.StepLength *= Rules.WadeSlowdown;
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
        var found = Route(u, ref goal);
        u.PathAt = 0;
        u.Tried = true;
        if (!found && u.Auto) GiveUp(u); // numa ordem direta, vai até onde der
    }

    private bool _throughWoods;

    /// <summary>
    /// As árvores renascem e podem fechar alguém na mata. Se a busca falha dentro de um espaço pequeno, tenta de novo abrindo caminho por elas.
    /// </summary>
    private bool Route<TGoal>(Unit u, ref TGoal goal, int maxCost = int.MaxValue) where TGoal : struct, IGoal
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
        if (_paths.Find(u.Tile, ref goal, u.Path, maxCost)) return true;
        if (_paths.Spent - before > pocket) return false;
        _throughWoods = true;
        u.Squeezing = _paths.Find(u.Tile, ref goal, u.Path, maxCost);
        _throughWoods = false;
        if (!u.Squeezing) _paths.Find(u.Tile, ref goal, u.Path, maxCost); // fica com o caminho até onde dá
        return u.Squeezing;
    }

    private void Gather(Unit u)
    {
        if (u.Target < 0) { Rest(u); return; }
        int tx = u.Target % Size, ty = u.Target / Size;
        var beside = Math.Max(Math.Abs(tx - u.X), Math.Abs(ty - u.Y)) <= 1;
        if (beside && Rules.Job(NodeAt(u.Target)) == u.Wants && u.Wants != NodeKind.None)
        {
            var found = u.Wants == NodeKind.Ruin ? RuinYield(u.Target) : Rules.Yields(u.Wants);
            // Nas ruínas cada canto tem uma coisa: entrega a que carrega antes de juntar outra.
            if (u.Wants == NodeKind.Ruin && u.Amount > 0 && u.Carrying != found) { u.Returning = true; u.ClearPath(); return; }
            Collect(u, found, DutyOf(u) ?? Duty.Mine, Rules.GatherTicks(u.Wants), u.Target);
            return;
        }
        if (!beside && !u.Tried) { GoTo(u, new NearRect(tx, ty, 1, 1)); return; }
        if (u.Auto) { Rest(u); return; }
        // Acabou, ou não dá para chegar nele: passa para o mais próximo do mesmo tipo.
        if (_paths.Spent >= SearchBudget) return;
        var goal = new NearNode(this, u.Wants);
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
        var resource = u.Amount > 0 && u.Carrying is (Resource.Stone or Resource.Metal) ? u.Carrying
            : MapGenerator.Hash(Seed, u.Id, Time) % 100 < MetalAt(mine.X, mine.Y) ? Resource.Metal : Resource.Stone;
        if (u.Amount == 0 && u.Work > 0) resource = u.Carrying; // já começou a tirar
        Collect(u, resource, Duty.Mine, Rules.MineTicks, -1);
    }

    /// <param name="node">Casa de onde sai o recurso, ou -1 se não acaba.</param>
    private void Collect(Unit u, Resource resource, Duty duty, int ticks, int node)
    {
        u.Working = true;
        u.Tried = false;
        if (u.Carrying != resource || u.Amount == 0) { u.Carrying = resource; u.Amount = 0; }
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
        if (Rules.RegrowTicks(_kinds[tile]) is > 0 and var wait) _changed[tile] = Time + (_kinds[tile] == NodeKind.Fish ? wait * (4 + Math.Min(12, EmptyShoals(tile))) / 4 : wait);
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
            Players[u.Owner].Stock[(int)u.Carrying] += u.Amount;
            u.Amount = 0;
            u.Returning = false;
            u.ClearPath();
            if (u.Target < 0 || u.Auto) Rest(u);
            return;
        }
        if (_paths.Spent >= SearchBudget) return;
        if (u.Boat != 0 && !HasPort(u)) { var home = Players[u.Owner].DropOffs[0]; GoAshore(u, At(home.X, home.Y)); return; }
        if (!u.Tried && Route(u, ref goal)) { u.PathAt = 0; u.Tried = true; }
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
        if (u.Wants != NodeKind.None && !u.Auto) { Give(u, Order.Gather, u.Tile); return; }
        Give(u, Order.Idle, -1);
        u.Wants = NodeKind.None;
        u.Auto = false;
        u.NextLook = 0;
        LookForWork(u);
    }
}
