using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Bancada, encomendas e quem pega cada arma.</summary>
public class WeaponTests
{
    /// <summary>Uma vila com a bancada já pronta.</summary>
    internal static (World World, Building Bench) Start()
    {
        var world = new World(7, level: Difficulty.Easy) { SpareSpace = 1_000_000 };
        world.Join("p0", "Ana");
        world.Tick();
        world.Animals.Clear();
        return (world, Raise(world, BuildingKind.Bench));
    }

    internal static Building Raise(World world, BuildingKind kind)
    {
        var p = world.Players[0];
        for (var i = 0; i < p.Stock.Length; i++) p.Stock[i] = 1000;
        for (var ring = 4; ring < 25; ring++)
            for (var y = -ring; y <= ring; y++)
                for (var x = -ring; x <= ring; x++)
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) == ring && world.CanPlace(0, kind, p.SpotX + x, p.SpotY + y))
                    {
                        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Place, [.. world.Units.Select(u => u.Id)], p.SpotX + x, p.SpotY + y, (int)kind)));
                        var made = world.Buildings[^1];
                        for (var i = 0; i < 3000 && !made.Done; i++) { p.Stock[0] = 500; world.Tick(); }
                        Assert.True(made.Done);
                        return made;
                    }
        throw new InvalidOperationException("sem lugar");
    }

    private static void Until(World world, Func<bool> done, int limit = 6000)
    {
        for (var i = 0; i < limit && !done(); i++) { world.Players[0].Stock[0] = 500; world.Tick(); }
        Assert.True(done(), "não terminou a tempo");
    }

    private static string? Order(World world, Building bench, Weapon weapon, int by = 1) => world.Apply(0, new RtsCommand(CommandKind.Forge, X: (int)weapon, Y: by, Arg: bench.Id));

    [Fact]
    public void Encomenda_e_paga_desistir_e_demolir_devolvem()
    {
        var (world, bench) = Start();
        var p = world.Players[0];
        (p.Stock[1], p.Stock[2]) = (100, 10);
        Assert.Null(Order(world, bench, Weapon.Knife));
        Assert.NotNull(Order(world, bench, Weapon.Knife)); // acabou a pedra
        Assert.Null(Order(world, bench, Weapon.Club));
        Assert.Equal((80, 0), (p.Stock[1], p.Stock[2]));
        Assert.Null(Order(world, bench, Weapon.Knife, -1));
        Assert.NotNull(Order(world, bench, Weapon.Knife, -1));
        Assert.Equal((85, 10), (p.Stock[1], p.Stock[2]));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Forge, X: 0, Arg: bench.Id)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Forge, X: 1, Arg: world.CenterOf(0)!.Id)));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Demolish, Arg: bench.Id)));
        Assert.Equal(100, p.Stock[1]);
    }

    [Fact]
    public void Guarda_pega_a_clava_cacador_a_faca_e_quem_larga_a_profissao_devolve()
    {
        var (world, bench) = Start();
        var p = world.Players[0];
        Unit guard = world.Units[0], hunter = world.Units[1];
        foreach (var (u, job) in ((Unit, Duty)[])[(guard, Duty.Guard), (hunter, Duty.Hunt)]) world.Apply(0, new RtsCommand(CommandKind.Employ, [u.Id], X: 1, Arg: (int)job));
        Assert.Null(Order(world, bench, Weapon.Club));
        Until(world, () => p.Arms[1] == 1 || world.Units.Exists(u => u.Weapon == Weapon.Club)); // alguém livre faz sozinho
        Assert.Null(Order(world, bench, Weapon.Club));
        Assert.Null(Order(world, bench, Weapon.Knife));
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        Until(world, () => guard.Weapon == Weapon.Club && hunter.Weapon == Weapon.Knife);
        Assert.Equal(Weapon.None, world.Units[2].Weapon);
        Until(world, () => p.Arms.Sum() == 1 && World.NextOf(bench) == Weapon.None); // três feitas, duas em uso
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        world.Apply(0, new RtsCommand(CommandKind.Employ, [guard.Id], X: 1, Arg: (int)Duty.Chop));
        Until(world, () => guard.Weapon == Weapon.None);
        Assert.Equal(2, p.Arms[1]);
    }

    [Fact]
    public void Arma_aumenta_o_golpe_na_fera_e_na_caca()
    {
        int Hit(Weapon weapon, AnimalKind kind)
        {
            var (world, _) = Start();
            var u = world.Units[0];
            u.Weapon = weapon;
            world.Units.RemoveAll(o => o != u);
            world.Players[0].Arms[1] = world.Players[0].Arms[2] = 0;
            var prey = world.Put(kind, u.X + 1, u.Y);
            Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Animal, [u.Id], X: (int)AnimalTask.Hunt, Arg: prey.Id)));
            for (var i = 0; i < 9 || prey.Health == prey.Spec.Health; i++)
            {
                Assert.True(i < 600);
                (u.Health, u.Weapon) = (Unit.MaxHealth, weapon);
                world.Tick();
                if (prey.Health < prey.Spec.Health) break;
            }
            return prey.Spec.Health - prey.Health;
        }
        int[] Hits(AnimalKind kind) => [Hit(Weapon.None, kind), Hit(Weapon.Knife, kind), Hit(Weapon.Club, kind)];
        var cow = Hits(AnimalKind.Cow);
        Assert.True(cow[0] < cow[2] && cow[2] < cow[1], string.Join(", ", cow));
        var jaguar = Hits(AnimalKind.Jaguar);
        Assert.True(jaguar[0] < jaguar[1] && jaguar[1] < jaguar[2], string.Join(", ", jaguar));
    }
}
