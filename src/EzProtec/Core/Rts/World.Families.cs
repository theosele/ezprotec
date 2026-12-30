namespace EzProtec.Core.Rts;

/// <summary>Famílias: um casal entra em uma moradia, e a criança nasce parecida com os dois.</summary>
public sealed partial class World
{
    private const int HomeTicks = 60;

    /// <summary>Com casa, espaço e comida sobrando, um casal que esteja livre vai para casa.</summary>
    private void CheckFamilies()
    {
        for (var i = 0; i < Players.Count; i++)
        {
            if (!HasRoomForChild(i) || Units.Exists(u => u.Owner == i && u.Order == Order.Home)) continue;
            var homes = Buildings.FindAll(b => b.Owner == i && b.Done && b.Spec.Group == BuildingGroup.Housing);
            if (homes.Count == 0) continue;
            var home = homes[(int)(Dice(Time, i) % homes.Count)];
            var free = Units.FindAll(u => u.Owner == i && u is { Child: false, Boat: 0, Mounted: false, Halted: false, Hungry: false } && (u.Order is Order.Idle or Order.Stroll or Order.Lounge || u.Auto) && u.Order is not (Order.Fight or Order.Attack or Order.Capture or Order.Flee or Order.Treat) && u.Bleed == 0);
            free.Sort((a, b) => (PathFinder.Distance(a.X - home.X, a.Y - home.Y), a.Id).CompareTo((PathFinder.Distance(b.X - home.X, b.Y - home.Y), b.Id)));
            foreach (var woman in free.Where(u => PersonOf(u).Woman))
            {
                if (free.Find(u => !PersonOf(u).Woman && !Related(u, woman)) is not { } man) continue;
                foreach (var (u, other) in ((Unit, Unit)[])[(woman, man), (man, woman)])
                {
                    Give(u, Order.Home, home.Id);
                    (u.Wants, u.Auto, u.Partner) = (NodeKind.None, true, other.Id);
                }
                break;
            }
        }
    }

    private bool HasRoomForChild(int player)
    {
        var p = Players[player];
        var children = Units.Count(u => u.Owner == player && u.Child);
        return !p.Starving && p.Stock[(int)Resource.Food] >= Rules.BirthFood * 3 && p.Units + QueueOf(player) < p.Room && children < (p.Units - children) / 4;
    }

    /// <summary>Pais, filhos e irmãos.</summary>
    private static bool Related(Unit a, Unit b) => a.Mother != 0 && (a.Mother == b.Mother || a.Father == b.Father || a.Mother == b.Face || a.Father == b.Face) || b.Mother != 0 && (b.Mother == a.Face || b.Father == a.Face);

    private void StayHome(Unit u)
    {
        var partner = Units.Find(o => o.Id == u.Partner);
        if (FindBuilding(u.Target) is not { Done: true } home || partner is not { Order: Order.Home } || partner.Partner != u.Id) { Rest(u); return; }
        if (u.Work == 0)
        {
            var door = new NearRect(home.X, home.Y, home.Spec.Size, 1);
            if (door.Reached(u.X, u.Y)) u.Work = 1; else if (u.Tried) GiveUp(u); else GoTo(u, door);
            return;
        }
        if (partner.Work == 0 || u.Id > partner.Id || ++u.Work < HomeTicks) return;
        if (HasRoomForChild(u.Owner) && Spawn(home)) Bear(Units[^1], PersonOf(u).Woman ? u : partner, PersonOf(u).Woman ? partner : u);
        Rest(u);
        Rest(partner);
    }

    /// <summary>Cor de pele entre as dos pais, cabelo de um deles, um gosto de cada e, com sorte, um dom.</summary>
    private void Bear(Unit child, Unit mother, Unit father)
    {
        var dice = Dice(child.Id, 77);
        bool Toss(int bit) => (dice >> bit & 1) != 0;
        Person her = PersonOf(mother), him = PersonOf(father), own = PersonOf(child);
        child.Face = Person.Mix(own.Woman, dice % 10, (her.Skin + him.Skin + (Toss(4) ? 1 : 0)) / 2, Toss(5) ? her.Hair : him.Hair, child.Face);
        KeepNameNew(child);
        (child.Growth, child.Mother, child.Father, child.Interests) = (Rules.ChildTicks, mother.Face, father.Face, 0);
        foreach (var parent in (Unit[])[mother, father]) child.SetInterest((Duty)Enumerable.Range(0, Rules.DutyCount).MaxBy(d => parent.InterestIn((Duty)d) * 100 + parent.SkillIn((Duty)d)), 1);
        child.Gift = (dice >> 8) % 3 == 0 && mother.Gift != Gift.None ? mother.Gift : (dice >> 12) % 3 == 0 && father.Gift != Gift.None ? father.Gift : child.Gift;
        Players[child.Owner].Stock[(int)Resource.Food] -= Rules.BirthFood;
        Notices.Add(new(child.Owner, $"{PersonOf(child).Name} nasceu, de {PersonOf(mother).Name} e {PersonOf(father).Name}.", NewsKind.Good, child.Tile));
    }

    /// <summary>Evita repetir o nome de alguém da vila enquanto houver outros.</summary>
    private void KeepNameNew(Unit u)
    {
        for (var i = 0; i < 12 && Units.Exists(o => o != u && o.Owner == u.Owner && PersonOf(o).Name == PersonOf(u).Name); i++) u.Face = Person.Rename(u.Face, Dice(u.Id, 200 + i));
    }

    /// <summary>O que mais fez na infância vira gosto, somado ao que herdou.</summary>
    private void GrowUp(Unit u)
    {
        var done = Enumerable.Range(0, Rules.DutyCount).Where(d => u.Experience[d] >= 200).OrderByDescending(d => u.Experience[d]).Take(2).ToArray();
        if (done.Length > 0) u.SetInterest((Duty)done[0], u.Experience[done[0]] >= 2000 ? 2 : 1);
        if (done.Length > 1) u.SetInterest((Duty)done[1], 1);
        if (u.Interests == 0) GiveInterests(u);
        var best = done.Length > 0 ? done[0] : Enumerable.Range(0, Rules.DutyCount).MaxBy(d => u.InterestIn((Duty)d));
        Notices.Add((u.Owner, $"{PersonOf(u).Name} cresceu e gosta de {Rules.DutyNames[best]}."));
    }

    // ---------- Aparência ----------

    /// <summary>Aparência e nome saem de um número só, igual em todos os computadores. O jogador pode trocar o nome.</summary>
    public Person PersonOf(Unit u) => Person.From(u.Face, u.Name);
}

/// <param name="Length">Cabelo: 0 curto, 1 médio, 2 comprido.</param>
public readonly record struct Person(bool Woman, int Skin, int Hair, int Length, bool Beard, string Name)
{
    public const int Skins = 6, Hairs = 6;
    private const uint Looks = 2 * 10 * Skins * Hairs;

    public static Person From(uint face, string? name)
    {
        int Next(int limit) { var value = (int)(face % (uint)limit); face /= (uint)limit; return value; }
        var woman = Next(2) == 1;
        // Cabelo comprido é mais comum nelas, mas não exclusivo.
        var length = Next(10) is var l && woman ? l < 2 ? 0 : l < 5 ? 1 : 2 : l < 5 ? 0 : l < 8 ? 1 : 2;
        int skin = Next(Skins), hair = Next(Hairs);
        var beard = Next(3) == 0 && !woman;
        var names = woman ? Rules.WomenNames : Rules.MenNames;
        var own = names[Next(names.Length)];
        return new Person(woman, skin, hair, length, beard, name ?? own);
    }

    /// <summary>Um rosto com essas feições; o resto sai do sorteio.</summary>
    internal static uint Mix(bool woman, uint length, int skin, int hair, uint dice) =>
        (woman ? 1u : 0) + 2 * (length + 10 * ((uint)skin + Skins * ((uint)hair + Hairs * (dice / 7 % (uint.MaxValue / Looks)))));

    /// <summary>O mesmo rosto com outro nome.</summary>
    internal static uint Rename(uint face, uint dice) => face % (Looks * 3) + Looks * 3 * (dice % (uint.MaxValue / (Looks * 3)));
}
