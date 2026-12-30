namespace EzProtec.Core.Rts;

public enum Weapon : byte { None, Club, Knife }

/// <param name="Fight">Somado a cada golpe contra feras e atacantes.</param>
/// <param name="Hunt">Somado a cada golpe em uma presa.</param>
public sealed record WeaponSpec(string Name, string Plural, string Help, int Fight, int Hunt, int[] Cost);

public static class Weapons
{
    public const int CraftWork = 150, MaxOrders = 20;

    private static readonly WeaponSpec[] All =
    [
        new("Mãos vazias", "", "", 0, 0, [0, 0, 0, 0]),
        new("Clava", "Clavas", "A melhor para guardas.", 2, 1, [0, 15, 0, 0]),
        new("Faca de pedra", "Facas de pedra", "A melhor para caçadores. Tira a carne mais rápido.", 1, 2, [0, 5, 10, 0]),
    ];
    public static WeaponSpec Of(Weapon weapon) => All[(int)weapon];
    public static int Count => All.Length;

    /// <summary>As que servem para a profissão, da melhor para a pior.</summary>
    internal static ReadOnlySpan<Weapon> For(Duty? job) => job switch { Duty.Guard => [Weapon.Club, Weapon.Knife], Duty.Hunt => [Weapon.Knife, Weapon.Club], _ => [] };
}

/// <summary>Armas: a bancada faz as encomendas, e guardas e caçadores pegam sozinhos a melhor que houver.</summary>
public sealed partial class World
{
    private const int ArmsReach = 100;

    /// <summary>Encomenda uma arma, já paga, ou desiste da última.</summary>
    private string? Forge(int player, Building? bench, Weapon weapon, bool more)
    {
        if (bench is not { Kind: BuildingKind.Bench, Done: true }) return "Escolha uma bancada pronta.";
        var p = Players[player];
        var cost = Weapons.Of(weapon).Cost;
        if (more)
        {
            if (bench.Orders[(int)weapon] >= Weapons.MaxOrders) return "A fila está cheia.";
            if (!p.CanPay(cost)) return "Faltam recursos.";
            p.Pay(cost);
            bench.Orders[(int)weapon]++;
            return null;
        }
        if (bench.Orders[(int)weapon] == 0) return "Nada encomendado.";
        p.Pay(cost, -1);
        if (--bench.Orders[(int)weapon] == 0 && NextOf(bench) == Weapon.None) bench.Training = 0;
        return null;
    }

    /// <summary>A arma que a bancada faz agora: uma de cada por vez, para os dois ofícios serem atendidos.</summary>
    public static Weapon NextOf(Building bench)
    {
        int clubs = bench.Orders[(int)Weapon.Club], knives = bench.Orders[(int)Weapon.Knife];
        return clubs + knives == 0 ? Weapon.None : clubs >= knives ? Weapon.Club : Weapon.Knife;
    }

    private void Craft(Unit u)
    {
        if (FindBuilding(u.Target) is not { Done: true } bench || NextOf(bench) == Weapon.None) { Rest(u); return; }
        var goal = new NearRect(bench.X, bench.Y, bench.Spec.Size, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            if (u.Tried) Rest(u); else GoTo(u, goal);
            return;
        }
        u.Working = true;
        u.Tried = false;
        if ((bench.Training += Effort(u, Duty.Build)) < Weapons.CraftWork) return;
        var weapon = NextOf(bench);
        bench.Training = 0;
        bench.Orders[(int)weapon]--;
        Players[bench.Owner].Arms[(int)weapon]++;
        Notices.Add((bench.Owner, $"{Weapons.Of(weapon).Name}: pronta."));
        if (NextOf(bench) == Weapon.None) Rest(u);
    }

    /// <summary>Quem passa pela vila troca de arma ou devolve a que não usa mais.</summary>
    private void HandOutArms()
    {
        foreach (var u in Units)
        {
            if (u.Child || u.Boat != 0 || CenterOf(u.Owner) is null || !NearDropOff(u, u.Tile, ArmsReach)) continue;
            var arms = Players[u.Owner].Arms;
            var wanted = Weapons.For(u.Job);
            var take = Weapon.None;
            foreach (var weapon in wanted) if (weapon == u.Weapon || arms[(int)weapon] > 0) { take = weapon; break; }
            if (take == u.Weapon) continue;
            if (u.Weapon != Weapon.None) arms[(int)u.Weapon]++;
            if (take != Weapon.None) arms[(int)take]--;
            u.Weapon = take;
        }
    }
}
