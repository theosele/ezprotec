using EzProtec.Core.Rts;
using Xunit;
using Xunit.Abstractions;

namespace EzProtec.Tests;

/// <summary>Perigo, estoque, árvores e construções coladas, no nível normal e com o espaço de verdade.</summary>
public class DifficultyTests(ITestOutputHelper output)
{
    private static World Start(uint seed = 7, Difficulty level = Difficulty.Normal)
    {
        var world = new World(seed, level: level);
        world.Join("p0", "Ana");
        world.Tick();
        world.Animals.Clear();
        return world;
    }

    private static void Run(World world, int ticks) { for (var i = 0; i < ticks; i++) world.Tick(); }
    private static void Move(Unit u, int x, int y) { (u.X, u.Y) = (u.FromX, u.FromY) = (x, y); u.Step = u.StepLength; }

    /// <summary>Pessoas lado a lado e uma onça sem fome ali perto, longe da vila.</summary>
    private static (World World, Animal Jaguar) Scene(int people, uint seed)
    {
        var world = Start(seed);
        var home = world.HomeOf(0)!;
        while (world.Units.Count > people) world.Units.RemoveAt(world.Units.Count - 1);
        var (x, y) = (from ty in Enumerable.Range(4, World.Size - 8) from tx in Enumerable.Range(4, World.Size - 8)
                      where Enumerable.Range(0, 49).All(i => world.CanGraze(tx + i % 7 - 3, ty + i / 7 - 3)) && PathFinder.Distance(tx - home.X, ty - home.Y) >= 300
                      orderby PathFinder.Distance(tx - home.X, ty - home.Y), ty, tx select (tx, ty)).First();
        for (var i = 0; i < world.Units.Count; i++) { Move(world.Units[i], x + i, y); (world.Units[i].Gift, world.Units[i].Interests) = (Gift.None, 0); }
        world.Players[0].Stock[0] = 200;
        return (world, world.Put(AnimalKind.Jaguar, x + 3, y + 3));
    }

    [Fact]
    public void Tres_sem_preparo_arriscam_a_vida_e_com_arcos_e_pratica_vencem()
    {
        (int Lost, int Won) Fight(bool ready)
        {
            var (lost, won) = (0, 0);
            for (uint seed = 0; seed < 12; seed++)
            {
                var (world, jaguar) = Scene(3, seed);
                if (ready) { world.Learn(0, Tech.Bows); foreach (var u in world.Units) { u.Job = Duty.Guard; u.Experience[(int)Duty.Hunt] = Unit.MaxExperience / 2; } }
                Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Animal, [.. world.Units.Select(u => u.Id)], X: (int)AnimalTask.Hunt, Arg: jaguar.Id)));
                for (var i = 0; i < 2500 && !jaguar.Dead && world.Units.Count > 0; i++) { world.Players[0].Stock[0] = 200; world.Tick(); }
                lost += 3 - world.Units.Count;
                if (jaguar.Dead) won++;
            }
            return (lost, won);
        }
        var (raw, trained) = (Fight(false), Fight(true));
        output.WriteLine($"Despreparados: {raw}; com arcos e prática: {trained}");
        Assert.True(raw.Lost >= 12, $"{raw}");
        Assert.True(trained.Won >= 9 && trained.Lost * 3 < raw.Lost, $"{trained}");
    }

    [Fact]
    public void Quem_ve_a_onca_larga_tudo_e_corre_mas_nao_na_area_exclusiva()
    {
        foreach (var bound in (bool[])[false, true])
        {
            var world = Start();
            var p = world.Players[0];
            var (x, y) = (from ty in Enumerable.Range(p.SpotY - 25, 50) from tx in Enumerable.Range(p.SpotX - 25, 50)
                          where World.Inside(tx, ty) && world.NodeAt(tx, ty) == NodeKind.Tree && PathFinder.Distance(tx - p.SpotX, ty - p.SpotY) > 110
                          && Enumerable.Range(-1, 3).Any(d => world.CanGraze(tx + d, ty + 1)) orderby PathFinder.Distance(tx - p.SpotX, ty - p.SpotY), ty, tx select (tx, ty)).First();
            world.Apply(0, new RtsCommand(CommandKind.Zone, X: x - 2, Y: y - 2, Arg: (int)ZoneKind.Chop, X2: x + 2, Y2: y + 2, Level: bound ? AreaLevel.Exclusive : AreaLevel.Preferred));
            var u = world.Units[0];
            world.Units.RemoveAll(o => o != u);
            world.Apply(0, new RtsCommand(CommandKind.Employ, [u.Id], X: 1, Arg: (int)Duty.Chop));
            for (var i = 0; i < 1500 && !u.Working; i++) world.Tick();
            Assert.True(u.Working);
            var jaguar = world.Put(AnimalKind.Jaguar, u.X, u.Y);
            (jaguar.Appetite, jaguar.Prey, jaguar.GiveUpAt, jaguar.BiteAt) = (World.HungryJaguar, u.Id, world.Time + 900, world.Time + 500);
            Run(world, 12);
            Assert.Equal(!bound, world.InDanger(u)); // o "!" é de quem foge ou luta
            Assert.Equal(bound, u.Order == Order.Gather);
            Assert.Equal(bound, world.Alerts(0).Exists(a => a.Text.Contains("área exclusiva")));
        }
    }

    [Fact]
    public void Estoque_tem_limite_e_o_deposito_aumenta()
    {
        var world = Start();
        var p = world.Players[0];
        Assert.Equal(250, p.Space);
        p.Stock[1] = 245;
        world.Apply(0, new RtsCommand(CommandKind.Work, [.. world.Units.Select(u => u.Id)], Arg: (int)NodeKind.Tree));
        for (var i = 0; i < 1500; i++) { p.Stock[0] = 100; world.Tick(); }
        Assert.Equal(250, p.Stock[1]);
        Assert.All(world.Units, u => Assert.NotEqual(Order.Gather, u.Order)); // pararam
        Assert.Contains(world.Alerts(0), a => a.Text.Contains("Sem espaço: madeira"));
        for (var ring = 3; world.Buildings.Count == 1; ring++)
            for (var x = -ring; x <= ring && world.Buildings.Count == 1; x++) world.Apply(0, new RtsCommand(CommandKind.Place, [world.Units[0].Id], p.SpotX + x, p.SpotY + ring, (int)BuildingKind.Storage));
        for (var i = 0; i < 800; i++) { p.Stock[0] = 100; world.Tick(); }
        Assert.Equal(500, p.Space);
        Assert.DoesNotContain(world.Alerts(0), a => a.Text.Contains("Sem espaço"));
    }

    [Fact]
    public void Arvore_limpa_nao_volta_e_a_plantada_cresce()
    {
        var world = Start();
        var p = world.Players[0];
        var trees = (from ty in Enumerable.Range(0, World.Size) from tx in Enumerable.Range(0, World.Size) where world.NodeAt(tx, ty) == NodeKind.Tree
                     orderby PathFinder.Distance(tx - p.SpotX, ty - p.SpotY), ty, tx select (X: tx, Y: ty)).Take(2).ToArray();
        var free = (from ty in Enumerable.Range(p.SpotY - 9, 18) from tx in Enumerable.Range(p.SpotX - 9, 18)
                    where world.CanWalk(tx, ty) && world.GroundAt(tx, ty) <= Ground.Fertile && world.NodeAt(tx, ty) == NodeKind.None && PathFinder.Distance(tx - p.SpotX, ty - p.SpotY) > 50 select (X: tx, Y: ty)).First();
        foreach (var t in trees) Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: t.X, Y: t.Y, Arg: (int)ZoneKind.Clear, X2: t.X, Y2: t.Y)));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: free.X, Y: free.Y, Arg: (int)ZoneKind.Plant, X2: free.X, Y2: free.Y)));
        Assert.True(world.HasTreeMarks);
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        world.Apply(0, new RtsCommand(CommandKind.Employ, [.. world.Units.Select(u => u.Id)], X: 1, Arg: (int)Duty.Chop));
        for (var i = 0; i < 4000 && world.HasTreeMarks; i++) { p.Stock[0] = 100; p.Stock[1] = 60; world.Tick(); }
        Assert.False(world.HasTreeMarks);
        Assert.Equal(NodeKind.Tree, world.SproutAt(free.X, free.Y));
        world.Apply(0, new RtsCommand(CommandKind.Stop, [.. world.Units.Select(u => u.Id)]));
        world = World.Load(world.Save());
        for (var i = 0; i < Rules.RegrowTicks(NodeKind.Tree) * 2 + 100; i++) { world.Players[0].Stock[0] = 100; world.Tick(); }
        Assert.Equal(NodeKind.Tree, world.NodeAt(free.X, free.Y));
        foreach (var t in trees) Assert.Equal(NodeKind.None, world.NodeAt(t.X, t.Y));
    }

    [Fact]
    public void Construcoes_coladas_nao_prendem_ninguem_nem_a_vila()
    {
        var world = Start();
        var p = world.Players[0];
        var center = world.CenterOf(0)!;
        for (var y = center.Y - 5; y <= center.Y + 8; y++) for (var x = center.X - 5; x <= center.X + 8; x++) world.Empty(x, y);
        // Um anel fechado de cabanas em volta do centro, com uma pessoa dentro e as outras fora.
        Move(world.Units[0], center.X - 1, center.Y - 1);
        for (var i = 1; i < 3; i++) Move(world.Units[i], center.X + 7, center.Y + 4 + i);
        for (var y = center.Y - 3; y <= center.Y + center.Spec.Size + 1; y += 2)
            for (var x = center.X - 3; x <= center.X + center.Spec.Size + 1; x += 2)
                if (world.CanPlace(0, BuildingKind.Hut, x, y) && (x == center.X - 3 || y == center.Y - 3 || x >= center.X + center.Spec.Size || y >= center.Y + center.Spec.Size))
                { p.Stock[1] = 250; Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Place, [world.Units[1].Id], x, y, (int)BuildingKind.Hut))); }
        foreach (var b in world.Buildings) b.Work = b.Spec.Work;
        var inside = world.Units[0];
        world.Apply(0, new RtsCommand(CommandKind.Order, [inside.Id], center.X + 7, center.Y + 5));
        Run(world, 300);
        Assert.True(PathFinder.Distance(inside.X - center.X - 7, inside.Y - center.Y - 5) <= 20);
        p.Stock[1] = 0;
        world.Apply(0, new RtsCommand(CommandKind.Work, [.. world.Units.Select(u => u.Id)], Arg: (int)NodeKind.Tree));
        for (var i = 0; i < 1500; i++) { p.Stock[0] = 100; world.Tick(); }
        Assert.True(p.Stock[1] > 0); // conseguem entregar no centro fechado
    }

    [Fact]
    public void Redesenhar_com_outra_prioridade_muda_so_aquelas_casas()
    {
        var world = Start();
        var p = world.Players[0];
        string? Mark(int x1, int x2, AreaLevel level) => world.Apply(0, new RtsCommand(CommandKind.Zone, X: p.SpotX + x1, Y: p.SpotY - 9, Arg: (int)ZoneKind.Guard, X2: p.SpotX + x2, Y2: p.SpotY - 6, Level: level));
        Assert.Null(Mark(-8, 8, AreaLevel.Preferred));
        Assert.Null(Mark(0, 8, AreaLevel.Exclusive));
        var levels = p.Zones[(int)ZoneKind.Guard].Select(t => world.WatchAt(t % World.Size, t / World.Size)!).Distinct().ToArray();
        Assert.Equal([AreaLevel.Preferred, AreaLevel.Exclusive], levels.Select(a => a.Level).Order());
        Assert.Null(Mark(-8, 8, AreaLevel.Important));
        Assert.Single(p.Zones[(int)ZoneKind.Guard].Select(t => world.WatchAt(t % World.Size, t / World.Size)!).Distinct());
        World.Load(world.Save());
    }

    [Fact]
    public void A_vila_nasce_perto_do_centro()
    {
        var far = Enumerable.Range(0, 25).Select(seed => Start((uint)seed).Players[0]).Select(p => Math.Max(Math.Abs(p.SpotX - World.Size / 2), Math.Abs(p.SpotY - World.Size / 2))).ToArray();
        output.WriteLine($"Distância do centro: média {far.Average():n0}, maior {far.Max()}, de {World.Size / 2}");
        Assert.True(far.Average() < World.Size / 8.0, string.Join(",", far));
    }
}
