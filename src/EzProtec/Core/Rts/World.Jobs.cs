namespace EzProtec.Core.Rts;

/// <summary>Plantação, fome e a escolha de trabalho de quem está livre.</summary>
public sealed partial class World
{
    private const int LookEvery = 10, WaitAfterMove = 80;

    /// <summary>Casa plantada -> passo em que fica madura.</summary>
    private readonly Dictionary<int, int> _crops = [];
    /// <summary>Casas (ou -id de construção) a que ninguém conseguiu chegar; esquecidas de tempos em tempos.</summary>
    private readonly HashSet<int> _unreachable = [];
    private readonly HashSet<int> _claimed = [];
    private readonly int[] _onDuty = new int[Rules.DutyCount];

    // ---------- Plantação ----------

    /// <returns>-1 sem nada plantado; 0 semeada; 3 madura.</returns>
    public int CropAt(int x, int y)
    {
        if (!_crops.TryGetValue(At(x, y), out var ripe)) return -1;
        var total = GrowTicks(ZoneOwnerAt(x, y), At(x, y));
        return ripe <= Time ? 3 : Math.Max(0, 2 - (ripe - Time) * 3 / (total + 1));
    }

    private int GrowTicks(int owner, int tile) => Rules.GrowTicks(Rules.Fertility(_ground[tile])) * 100 / (Players[owner].Knows(Tech.Irrigation) ? 130 : 100);

    // ---------- Fome ----------

    private void Eat(Unit u)
    {
        if (++u.Hunger < Players[u.Owner].MealTicks) return;
        var p = Players[u.Owner];
        if (p.Stock.Eat(p.Faith.Doctrines == 0 ? -1 : p.Faith.Diet)) u.Hunger = 0;
        else u.Hunger = Math.Min(u.Hunger, Rules.HungryTicks);
    }

    private void CheckHunger()
    {
        for (var i = 0; i < Players.Count; i++)
        {
            var starving = Units.Exists(u => u.Owner == i && u.Hungry);
            if (starving && !Players[i].Starving) Notices.Add((i, Players[i].Stock[(int)Resource.Food] > 0 ? "Falta comida que a sua religião permita!" : "Faltou comida! Com fome, todos trabalham na metade da velocidade."));
            Players[i].Starving = starving;
        }
    }

    // ---------- Escolha de trabalho ----------

    public static Duty? DutyOf(Unit u) => u.Order switch
    {
        Order.Build or Order.Fence or Order.Craft => Duty.Build, Order.Plant => Duty.Chop, Order.Capture or Order.Care => Duty.Animals, Order.Hunt => Duty.Hunt, Order.Fight => Duty.Guard, Order.Tend => Duty.Grow, Order.Mine => Duty.Mine, Order.Study => Duty.Study,
        Order.Board when u.Wants == NodeKind.Fish => Duty.Fish, Order.Gather => u.Wants switch { NodeKind.Berry => Duty.Fruit, NodeKind.Fish => Duty.Fish, NodeKind.Tree => Duty.Chop, NodeKind.Stone or NodeKind.Metal => Duty.Mine, _ => null },
        _ => null,
    };

    /// <summary>
    /// Trabalho para quem está livre: primeiro a maior prioridade dele; entre iguais, a tarefa com menos gente, pendendo para o que ele gosta.
    /// </summary>
    private void LookForWork(Unit u)
    {
        if (u.Holding || u.Gushing || Time < u.NextLook || _paths.Spent >= SearchBudget) return;
        u.NextLook = Time + LookEvery;
        if (u.Job != Duty.Guard && Resting(u.Owner)) { if (u.Amount > 0 && u.Boat == 0) BringHome(u); else Loiter(u); return; }
        _claimed.Clear();
        for (var d = 0; d < Rules.DutyCount; d++) _onDuty[d] = -3 * u.InterestIn((Duty)d);
        foreach (var other in Units)
        {
            if (other == u || other.Owner != u.Owner) continue;
            if (DutyOf(other) is { } duty) _onDuty[(int)duty] += 2;
            if (other.Order is Order.Gather or Order.Tend or Order.Fence or Order.Plant or Order.Clean && other.Target >= 0) _claimed.Add(other.Target);
            else if (other.Order is Order.Capture or Order.Care or Order.Hunt) _claimed.Add(-other.Target);
        }
        if (u.Boat != 0)
        {
            // Quem já está no barco segue pescando; quando não há mais o que pescar, volta para casa.
            if (u.PriorityOf(Duty.Fish) > 0 && ShoalFor(u, u.Tile) is >= 0 and var shoal && (u.Amount == 0 || u.Carries == Item.Fish)) Start(u, Duty.Fish, shoal);
            else if (u.Amount > 0) BringHome(u);
            else Give(u, Order.Move, FreeNear(Players[u.Owner].SpotX, Players[u.Owner].SpotY + 2, 0));
            return;
        }
        if (RunErrand(u)) return;
        if (u.Job is { } job && Practice(u, job)) return;
        for (var level = 3; level > 0; level--)
        {
            var tried = 0;
            while (true)
            {
                var best = -1;
                for (var d = 0; d < Rules.DutyCount; d++)
                    if ((tried >> d & 1) == 0 && u.PriorityOf((Duty)d) == level && (best < 0 || _onDuty[d] < _onDuty[best]) && (!u.Mounted || (Duty)d is Duty.Animals or Duty.Hunt)) best = d;
                if (best < 0) break;
                tried |= 1 << best;
                var target = FindWork(u, (Duty)best);
                if (target < 0) continue;
                Take(u, (Duty)best, target);
                return;
            }
        }
        if (u.Amount > 0) BringHome(u);
        else if (!Volunteer(u)) Loiter(u);
    }

    /// <summary>O que carrega se perderia ao começar a juntar outra coisa: entrega antes.</summary>
    private void Take(Unit u, Duty duty, int target)
    {
        var keeps = duty switch { Duty.Build or Duty.Study or Duty.Animals or Duty.Hunt => true, Duty.Grow => u.Carries == Item.Crops, Duty.Fruit => u.Carries is Item.Berries or Item.Fruit, Duty.Fish => u.Carries == Item.Fish, Duty.Chop => u.Carries == Item.Wood, _ => false };
        if (u.Amount > 0 && !keeps) BringHome(u); else Start(u, duty, target);
    }

    private static void BringHome(Unit u)
    {
        Give(u, Order.Gather, -1);
        u.Wants = NodeKind.None;
        u.Returning = u.Auto = true;
    }

    private void Start(Unit u, Duty duty, int target)
    {
        var node = duty == Duty.Mine && target >= NodeTask;
        if (node) Give(u, Order.Gather, target -= NodeTask);
        else if (duty == Duty.Chop && target >= PlantTask) { Give(u, Order.Plant, target - PlantTask); (u.Wants, u.Auto) = (NodeKind.None, true); return; }
        else if (target >= FenceTask) Give(u, Order.Fence, target - FenceTask);
        else if (target >= BoatTask) Give(u, Order.Board, target - BoatTask);
        else Give(u, duty switch { Duty.Animals => FindAnimal(target)!.Task == AnimalTask.Capture ? Order.Capture : Order.Care, Duty.Hunt => Order.Hunt, Duty.Build => FindBuilding(target)!.Done ? Order.Craft : Order.Build, Duty.Grow => Order.Tend, Duty.Mine => Order.Mine, Duty.Study => Order.Study, _ => Order.Gather }, target);
        u.Wants = duty switch { Duty.Fruit => NodeKind.Berry, Duty.Fish => NodeKind.Fish, Duty.Chop => NodeKind.Tree, _ => node ? NodeAt(target) : NodeKind.None };
        u.Auto = true;
    }

    /// <summary>Somado à casa de uma cerca a fazer, para não se confundir com o id de uma construção.</summary>
    private const int FenceTask = 1 << 30;

    /// <returns>A casa ou o id da construção, ou -1 se não há o que fazer.</returns>
    private int FindWork(Unit u, Duty duty)
    {
        int best = -1, nearest = int.MaxValue;
        if (u.Child && duty is Duty.Hunt or Duty.Mine || duty == Duty.Guard) return -1;
        if (duty == Duty.Chop && FindMarkedTree(u) is >= 0 and var tree) return tree;
        if (NoSpaceFor(u.Owner, duty) || OnStrike(u.Owner, duty)) return -1;
        if (duty == Duty.Chop && FindPile(u) is >= 0 and var pile) return pile;
        if (duty == Duty.Fish && FreeBoat(u) is { } boat && ShoalFor(u, boat.Tile) >= 0) return BoatTask + boat.Id;
        if (duty is Duty.Animals or Duty.Hunt) return FindAnimalWork(u, duty) is >= 0 and var marked ? marked : duty == Duty.Hunt && u.Job == Duty.Hunt ? FindGame(u) : -1;
        if (duty is Duty.Build or Duty.Mine or Duty.Study)
        {
            var tied = duty == Duty.Mine && u.Job == Duty.Mine && LevelFor(u) > AreaLevel.Preferred;
            if (duty == Duty.Study && Players[u.Owner].Research is null) return -1;
            foreach (var b in Buildings)
            {
                if (b.Owner != u.Owner || _unreachable.Contains(-b.Id) || PathFinder.Distance(b.X - u.X, b.Y - u.Y) is var d && d >= nearest) continue;
                if (duty == Duty.Build ? (b.Done ? NextOf(b) == Weapon.None || Units.Exists(o => o.Order == Order.Craft && o.Target == b.Id) : Units.Count(o => o.Order == Order.Build && o.Target == b.Id) >= Rules.Builders) : b.Kind != (duty == Duty.Mine ? BuildingKind.Mine : BuildingKind.School) || !b.Done || !HasRoom(b, u) || tied && !InMineArea(u, b)) continue;
                (best, nearest) = (b.Id, d);
            }
            if (duty == Duty.Build)
                foreach (var tile in Players[u.Owner].Planned)
                {
                    var d = PathFinder.Distance(tile % Size - u.X, tile / Size - u.Y);
                    if (d < nearest && !_claimed.Contains(tile) && !_unreachable.Contains(tile) && Approachable(tile)) (best, nearest) = (FenceTask + tile, d);
                }
            // Pedras e jazidas: na área em que foi posto vêm antes das minas; soltas pelo mapa, só sem mina.
            if (duty != Duty.Mine || best >= 0 && (u.Job != Duty.Mine || AreaOf(u) is null)) return best;
            var rock = FindInAreas(u, ZoneKind.Mine);
            if (rock < 0 && best < 0 && u.Job == Duty.Mine && !tied) rock = FindAround(u, ZoneKind.Mine);
            return rock >= 0 ? NodeTask + rock : best;
        }
        var kind = duty switch { Duty.Grow => ZoneKind.Grow, Duty.Fruit => ZoneKind.Fruit, Duty.Fish => ZoneKind.Fish, _ => ZoneKind.Chop };
        var found = FindInAreas(u, kind);
        // Só quem tem a profissão procura fora das áreas, e só se elas deixarem.
        return found < 0 && kind != ZoneKind.Grow && u.Job == duty && LevelFor(u) == AreaLevel.Preferred ? FindAround(u, kind) : found;
    }

    /// <summary>Descarta na hora o meio da mata e o fundo do lago, sem procurar caminho.</summary>
    private bool Approachable(int tile)
    {
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++) if (CanWalk(tile % Size + dx, tile / Size + dy)) return true;
        return false;
    }

    /// <summary>Não há caminho: ninguém tenta de novo por um tempo, nem o resto do mesmo pedaço isolado.</summary>
    private void GiveUp(Unit u)
    {
        if (u.Order == Order.Move)
        {
            Isolate(u.Target);
            Give(u, Order.Idle, -1);
            u.Auto = false;
            u.NextLook = Time + WideEvery;
            return;
        }
        if (u.Boat != 0 && u.Target >= 0) _unreachable.Add(u.Target);
        else if (u.Order is Order.Build or Order.Mine or Order.Study or Order.Craft or Order.Board or Order.Home) _unreachable.Add(-u.Target);
        else if (u.Target >= 0) Isolate(u.Target);
        Rest(u);
    }

    /// <summary>Espalha-se a partir da casa por onde dá para andar e descarta as casas de área que encostam nesse pedaço.</summary>
    internal bool IsUnreachable(int tile) => _unreachable.Contains(tile);

    internal void Isolate(int target)
    {
        const int most = 200;
        _unreachable.Add(target);
        var zone = _zone[target];
        var seen = new HashSet<int>();
        var open = new Queue<int>();
        Around(target, diagonals: true);
        while (open.Count > 0 && seen.Count < most) Around(open.Dequeue(), diagonals: false);
        foreach (var tile in seen)
            for (var i = 0; i < 9; i++)
                if (Inside(tile % Size + i % 3 - 1, tile / Size + i / 3 - 1) && At(tile % Size + i % 3 - 1, tile / Size + i / 3 - 1) is var near && _zone[near] == zone) _unreachable.Add(near);

        void Around(int tile, bool diagonals)
        {
            for (var i = 0; i < 9; i++)
            {
                if (!diagonals && i % 2 == 0) continue;
                int x = tile % Size + i % 3 - 1, y = tile / Size + i / 3 - 1;
                if (CanWalk(x, y) && seen.Add(At(x, y))) open.Enqueue(At(x, y));
            }
        }
    }

    // ---------- Plantação ----------

    /// <summary>Semeia ou colhe uma casa; entre uma coisa e outra ela cresce sozinha.</summary>
    private void Tend(Unit u)
    {
        var tile = u.Target;
        if ((ZoneKind)(_zone[tile] & 7) != ZoneKind.Grow || _zone[tile] >> 3 != u.Owner) { Rest(u); return; }
        var planted = _crops.TryGetValue(tile, out var ripe);
        if (planted && ripe > Time) { Rest(u); return; }
        var goal = new NearRect(tile % Size, tile / Size, 1, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            if (u.Tried) GiveUp(u); else GoTo(u, goal);
            return;
        }
        if (planted && u.Amount > 0 && (u.Carries != Item.Crops || u.Amount > CapacityOf(u) - Rules.CropYield)) { BringHome(u); return; }
        u.Working = true;
        u.Tried = false;
        if ((u.Work += Effort(u, Duty.Grow)) < (planted ? Rules.HarvestTicks : Rules.SowTicks)) return;
        if (planted)
        {
            u.Amount += Rules.CropYield;
            u.Carries = Item.Crops;
            _crops.Remove(tile);
        }
        else _crops[tile] = Time + GrowTicks(u.Owner, tile);
        Rest(u);
    }
}
