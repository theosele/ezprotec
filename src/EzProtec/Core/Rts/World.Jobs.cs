namespace EzProtec.Core.Rts;

/// <summary>Áreas marcadas no mapa, plantação, fome e a escolha de trabalho de quem está livre.</summary>
public sealed partial class World
{
    private const int LookEvery = 10, WaitAfterMove = 80;

    private readonly byte[] _zone = new byte[Size * Size]; // dono * 8 + ZoneKind, ou 0
    /// <summary>Casa plantada -> passo em que fica madura.</summary>
    private readonly Dictionary<int, int> _crops = [];
    /// <summary>Casas (ou -id de construção) a que ninguém conseguiu chegar; esquecidas de tempos em tempos.</summary>
    private readonly HashSet<int> _unreachable = [];
    private readonly HashSet<int> _claimed = [];
    private readonly int[] _onDuty = new int[Rules.DutyCount];

    // ---------- Áreas ----------

    public ZoneKind ZoneAt(int x, int y) => (ZoneKind)(_zone[At(x, y)] & 7);
    public int ZoneOwnerAt(int x, int y) => _zone[At(x, y)] >> 3;

    /// <returns>-1 sem nada plantado; 0 semeada; 3 madura.</returns>
    public int CropAt(int x, int y)
    {
        if (!_crops.TryGetValue(At(x, y), out var ripe)) return -1;
        var total = GrowTicks(ZoneOwnerAt(x, y), At(x, y));
        return ripe <= Time ? 3 : Math.Max(0, 2 - (ripe - Time) * 3 / (total + 1));
    }

    private int GrowTicks(int owner, int tile) => Rules.GrowTicks(Rules.Fertility(_ground[tile])) * 100 / (Players[owner].Knows(Tech.Irrigation) ? 130 : 100);

    private bool Suits(ZoneKind kind, int tile) => _occupied[tile] == 0 && kind switch
    {
        ZoneKind.Fish => _ground[tile] >= Ground.Shallow,
        ZoneKind.Pasture => _ground[tile] < Ground.Ford && _fence[tile] == 0,
        ZoneKind.Grow => Rules.Fertility(_ground[tile]) > 0 && _amounts[tile] == 0 && _fence[tile] == 0 && _kinds[tile] != NodeKind.Fruit,
        _ => _ground[tile] < Ground.Ford,
    };

    private void SetZone(int tile, int owner, ZoneKind kind)
    {
        if (_zone[tile] is > 0 and var old)
        {
            Players[old >> 3].Zones[old & 7].Remove(tile);
            _crops.Remove(tile);
        }
        _zone[tile] = kind == ZoneKind.None ? (byte)0 : (byte)(owner << 3 | (int)kind);
        if (kind != ZoneKind.None) Players[owner].Zones[(int)kind].Add(tile);
    }

    private string? DrawZone(int player, ZoneKind kind, int x1, int y1, int x2, int y2)
    {
        if (kind == ZoneKind.Grow && !Players[player].Knows(Tech.Sowing)) return "Plantar precisa da pesquisa Semeadura.";
        if (x1 > x2) (x1, x2) = (x2, x1);
        if (y1 > y2) (y1, y2) = (y2, y1);
        int marked = Players[player].Zones.Sum(z => z.Count), fits = 0;
        for (var y = y1; y <= y2; y++)
            for (var x = x1; x <= x2; x++)
            {
                var tile = At(x, y);
                var mine = _zone[tile] != 0 && _zone[tile] >> 3 == player;
                if (_zone[tile] != 0 && !mine) continue;
                if (kind == ZoneKind.None) { if (mine) SetZone(tile, player, kind); continue; }
                if (!Suits(kind, tile)) continue;
                fits++;
                if (mine && ZoneAt(x, y) == kind) continue;
                if (!mine && ++marked > Rules.MaxZoneTiles) { MapVersion++; return $"A vila pode marcar até {Rules.MaxZoneTiles} casas."; }
                SetZone(tile, player, kind);
            }
        if (kind == ZoneKind.None) EraseFences(player, x1, y1, x2, y2);
        MapVersion++;
        _unreachable.Clear();
        CheckPens();
        return kind == ZoneKind.None || fits > 0 ? null : kind == ZoneKind.Fish ? "A área de pesca precisa ficar na água." : "Nada aí serve para essa área.";
    }

    // ---------- Fome ----------

    private void Eat(Unit u)
    {
        if (++u.Hunger < Players[u.Owner].MealTicks) return;
        var stock = Players[u.Owner].Stock;
        if (stock[(int)Resource.Food] > 0) { stock[(int)Resource.Food]--; u.Hunger = 0; }
        else u.Hunger = Math.Min(u.Hunger, Rules.HungryTicks);
    }

    private void CheckHunger()
    {
        for (var i = 0; i < Players.Count; i++)
        {
            var starving = Units.Exists(u => u.Owner == i && u.Hungry);
            if (starving && !Players[i].Starving) Notices.Add((i, "Faltou comida! Com fome, os aldeões trabalham na metade da velocidade."));
            Players[i].Starving = starving;
        }
    }

    // ---------- Escolha de trabalho ----------

    public static Duty? DutyOf(Unit u) => u.Order switch
    {
        Order.Build or Order.Fence => Duty.Build, Order.Capture or Order.Care => Duty.Animals, Order.Hunt => Duty.Hunt, Order.Tend => Duty.Grow, Order.Mine => Duty.Mine, Order.Study => Duty.Study,
        Order.Board when u.Wants == NodeKind.Fish => Duty.Fish, Order.Gather => u.Wants switch { NodeKind.Berry => Duty.Fruit, NodeKind.Fish => Duty.Fish, NodeKind.Tree => Duty.Chop, NodeKind.Stone or NodeKind.Metal => Duty.Mine, _ => null },
        _ => null,
    };

    /// <summary>
    /// Trabalho para quem está livre: primeiro a maior prioridade dele; entre iguais, a tarefa com menos gente, pendendo para o que ele gosta.
    /// </summary>
    private void LookForWork(Unit u)
    {
        if (u.Holding || Time < u.NextLook || _paths.Spent >= SearchBudget) return;
        u.NextLook = Time + LookEvery;
        _claimed.Clear();
        for (var d = 0; d < Rules.DutyCount; d++) _onDuty[d] = -3 * u.InterestIn((Duty)d);
        foreach (var other in Units)
        {
            if (other == u || other.Owner != u.Owner) continue;
            if (DutyOf(other) is { } duty) _onDuty[(int)duty] += 2;
            if (other.Order is Order.Gather or Order.Tend or Order.Fence && other.Target >= 0) _claimed.Add(other.Target);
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
                // O que carrega se perderia ao começar a juntar outra coisa: entrega antes.
                var keeps = (Duty)best switch { Duty.Build or Duty.Study or Duty.Animals or Duty.Hunt => true, Duty.Grow => u.Carries == Item.Crops, Duty.Fruit => u.Carries is Item.Berries or Item.Fruit, Duty.Fish => u.Carries == Item.Fish, Duty.Chop => u.Carries == Item.Wood, _ => false };
                if (u.Amount > 0 && !keeps) BringHome(u); else Start(u, (Duty)best, target);
                return;
            }
        }
        if (u.Amount > 0) BringHome(u);
    }

    private static void BringHome(Unit u)
    {
        Give(u, Order.Gather, -1);
        u.Wants = NodeKind.None;
        u.Returning = u.Auto = true;
    }

    private void Start(Unit u, Duty duty, int target)
    {
        if (target >= FenceTask) Give(u, Order.Fence, target - FenceTask);
        else if (target >= BoatTask) Give(u, Order.Board, target - BoatTask);
        else Give(u, duty switch { Duty.Animals => FindAnimal(target)!.Task == AnimalTask.Capture ? Order.Capture : Order.Care, Duty.Hunt => Order.Hunt, Duty.Build => Order.Build, Duty.Grow => Order.Tend, Duty.Mine => Order.Mine, Duty.Study => Order.Study, _ => Order.Gather }, target);
        u.Wants = duty switch { Duty.Fruit => NodeKind.Berry, Duty.Fish => NodeKind.Fish, Duty.Chop => NodeKind.Tree, _ => NodeKind.None };
        u.Auto = true;
    }

    /// <summary>Somado à casa de uma cerca a fazer, para não se confundir com o id de uma construção.</summary>
    private const int FenceTask = 1 << 30;

    /// <returns>A casa ou o id da construção, ou -1 se não há o que fazer.</returns>
    private int FindWork(Unit u, Duty duty)
    {
        int best = -1, nearest = int.MaxValue;
        if (u.Child && duty is Duty.Hunt or Duty.Mine) return -1;
        if (duty == Duty.Fish && FreeBoat(u) is { } boat && ShoalFor(u, boat.Tile) >= 0) return BoatTask + boat.Id;
        if (duty is Duty.Animals or Duty.Hunt) return FindAnimalWork(u, duty);
        if (duty is Duty.Build or Duty.Mine or Duty.Study)
        {
            if (duty == Duty.Study && Players[u.Owner].Research is null) return -1;
            foreach (var b in Buildings)
            {
                if (b.Owner != u.Owner || _unreachable.Contains(-b.Id) || PathFinder.Distance(b.X - u.X, b.Y - u.Y) is var d && d >= nearest) continue;
                if (duty == Duty.Build ? b.Done || Units.Count(o => o.Order == Order.Build && o.Target == b.Id) >= Rules.Builders : b.Kind != (duty == Duty.Mine ? BuildingKind.Mine : BuildingKind.School) || !b.Done || !HasRoom(b, u)) continue;
                (best, nearest) = (b.Id, d);
            }
            if (duty == Duty.Build)
                foreach (var tile in Players[u.Owner].Planned)
                {
                    var d = PathFinder.Distance(tile % Size - u.X, tile / Size - u.Y);
                    if (d < nearest && !_claimed.Contains(tile) && !_unreachable.Contains(tile) && Approachable(tile)) (best, nearest) = (FenceTask + tile, d);
                }
            return best;
        }
        var kind = duty switch { Duty.Grow => ZoneKind.Grow, Duty.Fruit => ZoneKind.Fruit, Duty.Fish => ZoneKind.Fish, _ => ZoneKind.Chop };
        var wanted = kind switch { ZoneKind.Fruit => NodeKind.Berry, ZoneKind.Fish => NodeKind.Fish, _ => NodeKind.Tree };
        foreach (var tile in Players[u.Owner].Zones[(int)kind])
        {
            var d = PathFinder.Distance(tile % Size - u.X, tile / Size - u.Y);
            if (d >= nearest || (kind == ZoneKind.Grow ? _crops.TryGetValue(tile, out var ripe) && ripe > Time : Rules.Job(NodeAt(tile)) != wanted)) continue;
            if (_claimed.Contains(tile) || _unreachable.Contains(tile) || !Approachable(tile)) continue;
            (best, nearest) = (tile, d);
        }
        return best;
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
        if (u.Boat != 0 && u.Target >= 0) _unreachable.Add(u.Target);
        else if (u.Order is Order.Build or Order.Mine or Order.Study or Order.Board) _unreachable.Add(-u.Target);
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

    // ---------- Pessoas ----------

    /// <summary>Aparência e nome saem de um número só, igual em todos os computadores.</summary>
    public Person PersonOf(Unit u)
    {
        var dice = u.Face;
        int Next(int limit) { var value = (int)(dice % (uint)limit); dice /= (uint)limit; return value; }
        var woman = Next(2) == 1;
        // Cabelo comprido é mais comum nelas, mas não exclusivo.
        var length = Next(10) is var l && woman ? l < 2 ? 0 : l < 5 ? 1 : 2 : l < 5 ? 0 : l < 8 ? 1 : 2;
        var names = woman ? Rules.WomenNames : Rules.MenNames;
        return new Person(woman, Next(Person.Skins), Next(Person.Hairs), length, !woman && Next(3) == 0, names[Next(names.Length)]);
    }
}

/// <param name="Length">Cabelo: 0 curto, 1 médio, 2 comprido.</param>
public readonly record struct Person(bool Woman, int Skin, int Hair, int Length, bool Beard, string Name)
{
    public const int Skins = 6, Hairs = 6;
}
