using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

public sealed class JaguarTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static World Start(uint seed = 7)
    {
        var world = new World(seed, level: Difficulty.Easy) { SpareSpace = 1_000_000 };
        world.Join("p0", "Ana");
        world.Tick();
        return world;
    }

    private static Animal[] Jaguars(World world) => [.. world.Animals.Where(a => a is { Kind: AnimalKind.Jaguar, Dead: false })];
    private static int ToVillage(World world, int x, int y) => world.Buildings.Min(b => PathFinder.Distance(b.X - x, b.Y - y));

    /// <summary>Só uma onça no mapa, faminta, e as pessoas dadas paradas em volta de um ponto a certa distância da vila.</summary>
    private static (World World, Animal Jaguar, Unit[] People) Scene(int people, int away, uint seed = 7)
    {
        var world = Start(seed);
        world.Animals.Clear();
        var p = world.Players[0];
        while (world.Units.Count > people) world.Units.RemoveAt(world.Units.Count - 1);
        var spot = (from y in Enumerable.Range(4, World.Size - 8) from x in Enumerable.Range(4, World.Size - 8)
                    where Enumerable.Range(0, 49).All(i => world.CanGraze(x + i % 7 - 3, y + i / 7 - 3)) && ToVillage(world, x, y) >= away
                    orderby ToVillage(world, x, y), y, x select (x, y)).First();
        for (var i = 0; i < people; i++)
        {
            var u = world.Units[i];
            (u.X, u.Y) = (u.FromX, u.FromY) = (spot.x + i, spot.y);
            u.Step = u.StepLength;
        }
        world.Apply(0, new RtsCommand(CommandKind.Stop, [.. world.Units.Select(u => u.Id)]));
        p.Stock[0] = 5000;
        var jaguar = world.Put(AnimalKind.Jaguar, spot.x + 3, spot.y + 3);
        jaguar.Appetite = World.HungryJaguar;
        return (world, jaguar, [.. world.Units]);
    }

    [Theory, InlineData(0u, 5u), InlineData(5u, 10u), InlineData(10u, 15u), InlineData(15u, 20u)]
    public void Vivem_sozinhas_e_so_chegam_perto_da_vila_com_fome(uint from, uint to)
    {
        var (seen, hunts) = (0, 0);
        for (var seed = from; seed < to; seed++)
        {
            var world = Start(seed);
            seen += Jaguars(world).Length;
            for (var i = 0; i < 12_000; i++)
            {
                world.Players[0].Stock[0] = 500;
                world.Tick();
                if (i % 20 != 0) continue;
                var all = Jaguars(world);
                Assert.True(all.Length <= World.MaxJaguars);
                foreach (var a in all)
                {
                    Assert.True(world.GroundAt(a.X, a.Y) < Ground.Shallow && world.BuildingAt(a.X, a.Y) is null);
                    // A toca fica longe, e longe das outras.
                    Assert.True(ToVillage(world, a.Home % World.Size, a.Home / World.Size) >= World.DenDistance);
                    if (a.Prey != 0) { hunts++; Assert.True(a.Appetite >= (world.Units.Exists(u => u.Id == a.Prey) ? World.HungryJaguar : World.PeckishJaguar)); }
                }
            }
        }
        output.WriteLine($"{seen} onças no começo; {hunts} amostras em caçada");
        Assert.True(seen >= 3 && hunts > 0);
    }

    [Fact]
    public void Sem_fome_nao_ataca_quem_passa()
    {
        var (world, jaguar, people) = Scene(1, 300);
        jaguar.Appetite = 0;
        for (var i = 0; i < 1000; i++) world.Tick();
        Assert.Equal(0, jaguar.Prey);
        Assert.Equal(Unit.MaxHealth, people[0].Health);
    }

    [Fact]
    public void Com_fome_mata_quem_esta_sozinho_e_longe()
    {
        var (world, jaguar, people) = Scene(1, 300);
        var ticks = 0;
        for (; ticks < 1500 && world.Units.Count > 0; ticks++) world.Tick();
        Assert.DoesNotContain(people[0], world.Units);
        Assert.InRange(ticks, 100, 400); // dá tempo de reagir
        Assert.Equal(0, world.Players[0].Units);
        Assert.InRange(jaguar.Appetite, 0, 300);
        Assert.Contains(world.Notices, n => n.Text.Contains("se aproxima"));
        Assert.Contains(world.Notices, n => n.Text.Contains("matou"));
        World.Load(world.Save());
    }

    [Fact]
    public void Quem_sabe_cacar_se_defende()
    {
        var (world, jaguar, people) = Scene(1, 300);
        people[0].Experience[(int)Duty.Hunt] = Unit.MaxExperience;
        for (var i = 0; i < 800; i++) world.Tick();
        Assert.Contains(people[0], world.Units);
        Assert.Contains(world.Notices, n => n.Text.Contains("enfrentou"));
        Assert.True(jaguar.Appetite < World.HungryJaguar);
    }

    [Fact]
    public void Quem_esta_junto_ajuda_a_se_defender()
    {
        var (alone, together) = (0, 0);
        for (uint seed = 0; seed < 8; seed++)
        {
            foreach (var people in (int[])[1, 3])
            {
                var (world, _, _) = Scene(people, 300, seed);
                for (var i = 0; i < 1500; i++) { world.Players[0].Stock[0] = 500; world.Tick(); }
                if (people == 1) alone += world.Units.Count; else together += world.Units.Count;
            }
        }
        output.WriteLine($"Sobraram {alone}/8 sozinhos e {together}/24 em trio");
        Assert.True(together > 3 * alone);
    }

    [Fact]
    public void Com_pouca_fome_caca_animais_e_deixa_as_pessoas()
    {
        var (world, jaguar, people) = Scene(1, 300);
        jaguar.Appetite = World.PeckishJaguar;
        var goat = world.Put(AnimalKind.Goat, jaguar.X + 4, jaguar.Y);
        for (var i = 0; i < 1500 && !goat.Dead && world.Animals.Contains(goat); i++) world.Tick();
        Assert.True(goat.Dead || !world.Animals.Contains(goat));
        Assert.Equal(Unit.MaxHealth, people[0].Health);
        Assert.True(jaguar.Appetite < World.PeckishJaguar);
    }

    [Fact]
    public void Nao_se_doma_e_um_grupo_com_arcos_consegue_cacar()
    {
        var (world, jaguar, people) = Scene(3, 300);
        world.Learn(0, Tech.Bows);
        foreach (var u in people) { u.Job = Duty.Guard; u.Experience[(int)Duty.Hunt] = Unit.MaxExperience; }
        jaguar.Appetite = 0;
        int[] ids = [.. people.Select(u => u.Id)];
        Assert.Contains("domadas", world.Apply(0, new RtsCommand(CommandKind.Animal, ids, X: (int)AnimalTask.Capture, Arg: jaguar.Id)));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Animal, ids, X: (int)AnimalTask.Hunt, Arg: jaguar.Id)));
        for (var i = 0; i < 6000 && !jaguar.Dead; i++) world.Tick();
        Assert.True(jaguar.Dead);
        Assert.Equal(0, jaguar.Meat + jaguar.Hide);
        Assert.Equal(3, world.Units.Count);
        for (var i = 0; i < 700; i++) world.Tick();
        Assert.DoesNotContain(jaguar, world.Animals);
    }

    [Fact]
    public void Cacada_continua_depois_de_salvar()
    {
        var (world, jaguar, _) = Scene(1, 300);
        for (var i = 0; i < 300 && world.Units[0].Health == Unit.MaxHealth; i++) world.Tick();
        Assert.NotEqual(0, jaguar.Prey);
        var copy = World.Load(world.Save());
        Assert.Equal(world.Save(), copy.Save());
        for (var i = 0; i < 1500 && copy.Units.Count > 0; i++) copy.Tick();
        Assert.Empty(copy.Units);
    }

    [Fact]
    public void Vila_que_perdeu_todos_recomeca_mesmo_sem_comida()
    {
        var planet = new Planet(7, WorldKind.Normal);
        var world = planet.Join("p0", "Ana")!;
        world.Units.Clear();
        var p = world.Players[0];
        p.Units = 0;
        p.Stock[0] = 0;
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: world.CenterOf(0)!.Id)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: world.CenterOf(0)!.Id)));
        for (var i = 0; i < Rules.TrainTicks + 5; i++) planet.Tick();
        Assert.Single(world.Units);
    }
}
