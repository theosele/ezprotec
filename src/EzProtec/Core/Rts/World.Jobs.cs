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
        var total = Rules.GrowTicks(Rules.Fertility(GroundAt(x, y)));
        return ripe <= Time ? 3 : Math.Max(0, 2 - (ripe - Time) * 3 / (total + 1));
    }

    private bool Suits(ZoneKind kind, int tile) => _occupied[tile] == 0 && kind switch
    {
        ZoneKind.Fish => _ground[tile] >= Ground.Shallow,
        ZoneKind.Grow => Rules.Fertility(_ground[tile]) > 0 && _amounts[tile] == 0 && _kinds[tile] != NodeKind.Fruit,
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
        if (kind == ZoneKind.Grow && Players[player].Era < Rules.GrowEra) return $"Plantar precisa da era {Rules.Eras[Rules.GrowEra]}.";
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
        MapVersion++;
        _unreachable.Clear();
        return kind == ZoneKind.None || fits > 0 ? null : kind == ZoneKind.Fish ? "A área de pesca precisa ficar na água." : "Nada aí serve para essa área.";
    }

    // ---------- Fome ----------

    private void Eat(Unit u)
    {
        if (++u.Hunger < Rules.MealTicks) return;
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

    /// <summary>Se o trabalho rende neste passo: com fome, só metade deles.</summary>
    private bool Toils(Unit u) => !u.Hungry || (Time + u.Id) % 2 == 0;

    // ---------- Escolha de trabalho ----------

    public static Duty? DutyOf(Unit u) => u.Order switch
    {
        Order.Build => Duty.Build, Order.Tend => Duty.Grow, Order.Mine => Duty.Mine,
        Order.Gather => u.Wants switch { NodeKind.Berry => Duty.Fruit, NodeKind.Fish => Duty.Fish, NodeKind.Tree => Duty.Chop, _ => null },
        _ => null,
    };

    /// <summary>
    /// Trabalho para quem está livre: primeiro a maior prioridade dele; entre iguais, a tarefa com menos gente.
    /// </summary>
    private void LookForWork(Unit u)
    {
        if (u.Holding || Time < u.NextLook || _paths.Spent >= SearchBudget) return;
        u.NextLook = Time + LookEvery;
        _claimed.Clear();
        Array.Clear(_onDuty);
        foreach (var other in Units)
        {
            if (other == u || other.Owner != u.Owner) continue;
            if (DutyOf(other) is { } duty) _onDuty[(int)duty]++;
            if (other.Order is Order.Gather or Order.Tend && other.Target >= 0) _claimed.Add(other.Target);
        }
        for (var level = 3; level > 0; level--)
        {
            var tried = 0;
            while (true)
            {
                var best = -1;
                for (var d = 0; d < Rules.DutyCount; d++)
                    if ((tried >> d & 1) == 0 && u.PriorityOf((Duty)d) == level && (best < 0 || _onDuty[d] < _onDuty[best])) best = d;
                if (best < 0) break;
                tried |= 1 << best;
                var target = FindWork(u, (Duty)best);
                if (target < 0) continue;
                // O que carrega se perderia ao começar a juntar outra coisa: entrega antes.
                var keeps = (Duty)best is Duty.Build || (u.Carrying == Resource.Food ? (Duty)best is Duty.Grow or Duty.Fruit or Duty.Fish : u.Carrying == Resource.Wood && (Duty)best is Duty.Chop);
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

    private static void Start(Unit u, Duty duty, int target)
    {
        Give(u, duty switch { Duty.Build => Order.Build, Duty.Grow => Order.Tend, Duty.Mine => Order.Mine, _ => Order.Gather }, target);
        u.Wants = duty switch { Duty.Fruit => NodeKind.Berry, Duty.Fish => NodeKind.Fish, Duty.Chop => NodeKind.Tree, _ => NodeKind.None };
        u.Auto = true;
    }

    /// <returns>A casa ou o id da construção, ou -1 se não há o que fazer.</returns>
    private int FindWork(Unit u, Duty duty)
    {
        int best = -1, nearest = int.MaxValue;
        if (duty is Duty.Build or Duty.Mine)
        {
            foreach (var b in Buildings)
            {
                if (b.Owner != u.Owner || _unreachable.Contains(-b.Id) || PathFinder.Distance(b.X - u.X, b.Y - u.Y) is var d && d >= nearest) continue;
                if (duty == Duty.Build ? b.Done || Units.Count(o => o.Order == Order.Build && o.Target == b.Id) >= Rules.Builders : b.Kind != BuildingKind.Mine || !b.Done || !HasRoom(b, u)) continue;
                (best, nearest) = (b.Id, d);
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

    /// <summary>Não há caminho: ninguém tenta de novo por um tempo, nem os vizinhos, que devem estar igualmente isolados.</summary>
    private void GiveUp(Unit u)
    {
        if (u.Order is Order.Build or Order.Mine) _unreachable.Add(-u.Target);
        else if (u.Target >= 0)
            for (var dy = -6; dy <= 6; dy++)
                for (var dx = -6; dx <= 6; dx++)
                    if (Inside(u.Target % Size + dx, u.Target / Size + dy) && At(u.Target % Size + dx, u.Target / Size + dy) is var tile && _zone[tile] == _zone[u.Target]) _unreachable.Add(tile);
        Rest(u);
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
        if (planted && u.Amount > Rules.Capacity - Rules.CropYield) { BringHome(u); return; }
        u.Working = true;
        u.Tried = false;
        if (!Toils(u) || ++u.Work < (planted ? Rules.HarvestTicks : Rules.SowTicks)) return;
        if (planted)
        {
            u.Amount = (u.Carrying == Resource.Food ? u.Amount : 0) + Rules.CropYield;
            u.Carrying = Resource.Food;
            _crops.Remove(tile);
        }
        else _crops[tile] = Time + Rules.GrowTicks(Rules.Fertility(_ground[tile]));
        Rest(u);
    }

    // ---------- Pessoas ----------

    /// <summary>Aparência e nome saem da seed e do id: não ocupam o save e são iguais em todos os computadores.</summary>
    public Person PersonOf(Unit u)
    {
        var dice = MapGenerator.Hash(Seed + 40, u.Id, 11);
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
