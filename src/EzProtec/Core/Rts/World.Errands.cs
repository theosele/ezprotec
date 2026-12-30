namespace EzProtec.Core.Rts;

/// <summary>O que uma expedição foi buscar. Sem objetivo, faz só o que o jogador mandar.</summary>
public enum Errand : byte { Free, Ruins, Hunt, Wood, Ore, Food }

/// <summary>Expedições: vão, juntam o que foram buscar e voltam sozinhas. O acampamento se desfaz quando saem.</summary>
public sealed partial class World
{
    public static readonly string[] ErrandNames = ["Livre", "Ruínas", "Caça", "Madeira", "Minério", "Comida"];

    /// <summary>Segundos sem ninguém achar trabalho até voltarem.</summary>
    private const int GiveUpAfter = 10;

    private bool OnErrand(int player) => Players[player].Errand != Errand.Free && CenterOf(player) is null;

    private static bool Seeks(Errand errand, NodeKind node) => errand switch
    {
        Errand.Ruins => node == NodeKind.Ruin,
        Errand.Wood => node == NodeKind.Tree,
        Errand.Ore => node is NodeKind.Stone or NodeKind.Metal,
        Errand.Food => node is NodeKind.Berry or NodeKind.Fruit or NodeKind.Fish,
        _ => false,
    };

    private static bool IsGame(Animal a) => a is { Owner: < 0, LedBy: 0, Kind: < AnimalKind.Horse } && (a.Dead ? a.Meat + a.Hide > 0 : a.Adult);

    /// <returns>Se achou o que fazer pelo objetivo da expedição. Os guardas vigiam, a não ser que só haja guardas.</returns>
    private bool RunErrand(Unit u)
    {
        if (u.Child || !OnErrand(u.Owner) || u.Job == Duty.Guard && Units.Exists(o => o.Owner == u.Owner && !o.Child && o.Job != Duty.Guard)) return false;
        var errand = Players[u.Owner].Errand;
        int best = -1, nearest = int.MaxValue;
        if (errand == Errand.Hunt)
        {
            if (Players[u.Owner].Faith.Follows(Doctrine.Mercy) || IsFull(u.Owner, Resource.Food)) return false;
            foreach (var a in Animals)
            {
                // Juntos na mesma presa só se não houver outra.
                if (!IsGame(a) || Time < a.AvoidUntil) continue;
                var d = PathFinder.Distance(a.X - u.X, a.Y - u.Y) + (_claimed.Contains(-a.Id) ? 1000 : 0);
                if (d < nearest) (best, nearest) = (a.Id, d);
            }
            if (best < 0) return false;
            var prey = FindAnimal(best)!;
            (prey.Task, prey.MarkedBy) = (AnimalTask.Hunt, u.Owner);
            Start(u, Duty.Hunt, best);
            return true;
        }
        if (errand == Errand.Wood && !IsFull(u.Owner, Resource.Wood) && FindPile(u) is >= 0 and var pile) { Take(u, Duty.Chop, pile); return true; }
        for (var tile = 0; tile < Size * Size; tile++)
        {
            if (_amounts[tile] <= 0 || !Seeks(errand, _kinds[tile])) continue;
            var d = PathFinder.Distance(tile % Size - u.X, tile / Size - u.Y);
            if (d >= nearest || !Free(tile)) continue;
            // O que já não cabe no acampamento não adianta juntar.
            if (IsFull(u.Owner, errand == Errand.Ruins ? Items.Of(RuinYield(tile)) : Rules.Yields(_kinds[tile]))) continue;
            (best, nearest) = (tile, d);
        }
        if (best < 0) return false;
        var item = errand == Errand.Ruins ? RuinYield(best) : Items.From(_kinds[best]);
        if (u.Amount > 0 && u.Carries != item) { BringHome(u); return true; }
        Give(u, Order.Gather, best);
        (u.Wants, u.Auto) = (Rules.Job(_kinds[best]), true);
        return true;
    }

    /// <summary>Quanto o grupo leva de volta, contando os cavalos soltos no acampamento.</summary>
    public int LoadRoom(int player)
    {
        var mine = Units.FindAll(u => u.Owner == player);
        return CargoRoom(mine) + Rules.HorseLoad * Math.Min(mine.Count(u => u is { Child: false, Mounted: false }), Animals.Count(a => Rideable(a, player)));
    }

    /// <summary>O que já se juntou, fora a comida do caminho quando ela não é o objetivo.</summary>
    public int LoadOf(int player)
    {
        var p = Players[player];
        return Enumerable.Range(0, Rules.ResourceNames.Length).Where(i => i != (int)Resource.Food || p.Errand is Errand.Hunt or Errand.Food).Sum(i => p.Stock[i]);
    }

    private int RoadFood(int player, int people)
    {
        var p = Players[player];
        return people * (Planet.TravelTicks(Math.Max(1, Planet.Distance(RegionX, RegionY, p.BaseX, p.BaseY)), false, false) / Rules.MealEvery(Level) + 1);
    }

    private void CheckErrands()
    {
        for (var i = 0; i < Players.Count; i++)
        {
            var p = Players[i];
            if (p.Units == 0 || !OnErrand(i) || Resting(i)) continue;
            var mine = Units.FindAll(u => u.Owner == i);
            if (mine.Exists(u => u.Order == Order.Leave)) continue;
            // Quem o jogador mandou fazer outra coisa segura o grupo. A ronda dos guardas, não.
            var guards = !mine.Exists(u => !u.Child && u.Job != Duty.Guard);
            var bored = !mine.Exists(u => !u.Child && (u.Halted || (u.Job != Duty.Guard || guards && u is not { Order: Order.Move, Auto: true }) && u.Order is not (Order.Idle or Order.Stroll or Order.Lounge)));
            p.Waiting = bored ? Math.Min(GiveUpAfter, p.Waiting + 1) : 0;
            var full = LoadOf(i) + RoadFood(i, mine.Count) >= LoadRoom(i);
            if (!full && !p.Starving && p.Waiting < GiveUpAfter) continue;
            if (mine.Exists(u => u.Bleed > 0 || u.Boat != 0 || u.Alarm > Time || u.Order is Order.Treat or Order.Fight or Order.Attack or Order.Flee)) continue;
            if (Homeward(i) is null) Notices.Add((i, full ? "Carga cheia: a expedição está voltando." : p.Starving ? "Sem comida, a expedição está voltando." : "Nada mais a fazer: a expedição está voltando."));
        }
    }

    /// <summary>Todos montam, juntam o que cabe, do mais raro ao mais comum, e tomam o caminho da vila.</summary>
    private string? Homeward(int player)
    {
        if (CenterOf(player) is not null) return "Já estão na vila.";
        var p = Players[player];
        var units = Units.FindAll(u => u.Owner == player);
        if (units.Count == 0) return "Ninguém disponível.";
        if (units.Exists(u => u.Boat != 0)) return "Quem está em um barco precisa desembarcar antes.";
        if (units.Exists(u => u.Bleed > 0)) return "Há alguém sangrando no grupo.";
        foreach (var u in units)
            if (u is { Child: false, Mounted: false } && Animals.Find(a => Rideable(a, player)) is { } horse) { Animals.Remove(horse); u.Mounted = true; }
        var room = CargoRoom(units);
        var cargo = new int[5];
        void Load(Resource resource, int most) { var n = Math.Min(Math.Min(most, room), p.Stock[(int)resource] - cargo[(int)resource]); cargo[(int)resource] += n; room -= n; }
        Load(Resource.Food, RoadFood(player, units.Count));
        foreach (var resource in (Resource[])[Resource.Metal, Resource.Hide, Resource.Stone, Resource.Wood, Resource.Food]) Load(resource, int.MaxValue);
        return Travel(player, units, p.BaseX, p.BaseY, Math.Min(HerdToTake(player), units.Count * Rules.HerdPerTraveler), cargo, Errand.Free);
    }

    /// <summary>Sem ninguém, o acampamento some. O que não coube fica ali, para a próxima visita.</summary>
    internal void BreakCamps()
    {
        for (var i = 0; i < Players.Count; i++)
        {
            if (Buildings.Find(b => b.Owner == i && b.Kind == BuildingKind.Camp) is null || CenterOf(i) is not null) continue;
            if (Units.Exists(u => u.Owner == i) || Parties.Exists(p => p.Owner == i)) continue;
            foreach (var b in Buildings.Where(b => b.Owner == i).ToArray()) RemoveBuilding(b);
            foreach (var a in Animals) if (a.Owner == i) a.Owner = -1;
            (Players[i].Errand, Players[i].Waiting, Players[i].Pen) = (Errand.Free, 0, -1);
        }
    }

    /// <summary>Lugar para acampar perto do que vieram buscar; sem nada disso ali, perto de onde entraram.</summary>
    private int CampFor(Errand errand, List<int> piece, int[] byDistance)
    {
        var members = piece.ToHashSet();
        bool Near(int tile)
        {
            for (var i = 0; i < 9; i++) if (Inside(tile % Size + i % 3 - 1, tile / Size + i / 3 - 1) && members.Contains(At(tile % Size + i % 3 - 1, tile / Size + i / 3 - 1))) return true;
            return false;
        }
        var goal = -1;
        if (errand != Errand.Free && byDistance.Length > 0)
        {
            int nearest = int.MaxValue, ex = byDistance[0] % Size, ey = byDistance[0] / Size;
            void Try(int tile) { var d = PathFinder.Distance(tile % Size - ex, tile / Size - ey); if (d < nearest && Near(tile)) (goal, nearest) = (tile, d); }
            if (errand == Errand.Hunt) { foreach (var a in Animals) if (IsGame(a)) Try(a.Tile); }
            else for (var t = 0; t < Size * Size; t++) if (_amounts[t] > 0 && Seeks(errand, _kinds[t])) Try(t);
        }
        IEnumerable<int> order = goal < 0 ? byDistance : piece.OrderBy(t => PathFinder.Distance(t % Size - goal % Size, t / Size - goal / Size)).ThenBy(t => t);
        foreach (var margin in (int[])[goal < 0 ? 3 : 2, 1])
            foreach (var t in order) if (members.Contains(t) && FitsCamp(t % Size, t / Size, margin)) return t;
        return -1;
    }
}
