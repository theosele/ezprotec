using System.IO;
using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

public sealed class PlanetTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static Planet Start(uint seed = 7, WorldKind kind = WorldKind.Normal)
    {
        var planet = new Planet(seed, kind);
        Assert.NotNull(planet.Join("p0", "Ana"));
        return planet;
    }

    private static int[] Ids(World world) => [.. world.Units.Select(u => u.Id)];

    private static void Until(Planet planet, Func<bool> done, int limit = 6000)
    {
        for (var i = 0; i < limit && !done(); i++) planet.Tick();
        Assert.True(done(), "não terminou a tempo");
    }

    /// <summary>A região mais próxima que serve.</summary>
    private static (int X, int Y) Find(Planet planet, Func<RegionInfo, bool> wanted) =>
        (from y in Enumerable.Range(-Planet.ReachY, 2 * Planet.ReachY + 1) from x in Enumerable.Range(-Planet.ReachX, 2 * Planet.ReachX + 1)
         where (x, y) != (0, 0) && wanted(planet.InfoOf(x, y)) orderby Planet.Distance(0, 0, x, y) select (x, y)).First();

    [Fact]
    public void Vilas_ficam_a_no_maximo_tres_regioes_umas_das_outras()
    {
        for (uint seed = 0; seed < 40; seed++)
        {
            var planet = new Planet(seed, (WorldKind)(seed % 2));
            // Só as escolhas: criar os mapas todos demoraria.
            for (var i = 0; i < World.MaxPlayers; i++)
            {
                if (seed < 2) Assert.NotNull(planet.Join("p" + i, "Jogador " + i)); else Assert.NotNull(planet.Settle("p" + i));
            }
            Assert.Equal(World.MaxPlayers, planet.Homes.Values.Distinct().Count());
            foreach (var a in planet.Homes.Values) foreach (var b in planet.Homes.Values) Assert.InRange(Planet.Distance(a.X, a.Y, b.X, b.Y), 0, Planet.HomeRange);
            Assert.Null(planet.Join("a mais", "Sétimo"));
        }
    }

    [Fact]
    public void Viagem_leva_pessoas_e_carga_monta_acampamento_e_volta()
    {
        var planet = Start();
        var home = planet.Region(0, 0);
        home.Learn(0, Tech.Axes);
        var u = home.Units[0];
        (u.Experience[(int)Duty.Fish], home.Players[0].Stock[1]) = (5000, 100);
        var (face, person) = (u.Face, home.PersonOf(u).Name);
        var (x, y) = Find(planet, i => i.Sea == 0);
        Assert.NotNull(home.Apply(0, new RtsCommand(CommandKind.Travel, [u.Id], 99, 0)));
        Assert.NotNull(home.Apply(0, new RtsCommand(CommandKind.Travel, [u.Id], 0, 0)));
        Assert.NotNull(home.Apply(0, new RtsCommand(CommandKind.Travel, [u.Id], x, y, Cargo: [0, 31, 0, 0, 0])));
        Assert.NotNull(home.Apply(0, new RtsCommand(CommandKind.Travel, [u.Id], x, y, Cargo: [0, -1, 0, 0, 0])));
        Assert.NotNull(home.Apply(0, new RtsCommand(CommandKind.Travel, [u.Id], x, y, Arg: 1)));
        Assert.Equal(100, home.Players[0].Stock[1]);
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Travel, [u.Id], x, y, Cargo: [10, 20, 0, 0, 0])));
        Assert.Equal(80, home.Players[0].Stock[1]);
        Assert.Equal(planet.Save(), Planet.Load(planet.Save()).Save()); // saindo
        Until(planet, () => planet.Caravans.Count == 1);
        Assert.DoesNotContain(u, home.Units);
        Assert.Equal(planet.Save(), Planet.Load(planet.Save()).Save()); // na estrada
        Until(planet, () => planet.Caravans.Count == 0, 5000);

        var away = planet.Region(x, y);
        var there = Assert.Single(away.Units);
        Assert.Equal((face, person), (there.Face, away.PersonOf(there).Name));
        Assert.Equal(5000, there.Experience[(int)Duty.Fish]);
        Assert.Equal(20, away.Players[0].Stock[1]);
        Assert.Equal(BuildingKind.Camp, away.HomeOf(0)!.Kind);
        Assert.Null(away.CenterOf(0));
        Assert.True(away.Players[0].Knows(Tech.Axes)); // sabe o que a vila sabe
        Assert.NotNull(away.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)Tech.Baskets)));
        Assert.False(away.Apply(0, new RtsCommand(CommandKind.Demolish, Arg: away.HomeOf(0)!.Id)) is null);
        Until(planet, () => there.Order == Order.Idle, 1500);

        // Coleta e guarda no acampamento.
        var tree = Enumerable.Range(0, World.Size * World.Size).Where(t => away.NodeAt(t % World.Size, t / World.Size) == NodeKind.Tree).MinBy(t => PathFinder.Distance(t % World.Size - there.X, t / World.Size - there.Y));
        away.Apply(0, new RtsCommand(CommandKind.Order, [there.Id], tree % World.Size, tree / World.Size));
        Until(planet, () => away.Players[0].Stock[1] > 20);
        Assert.Equal(planet.Save(), Planet.Load(planet.Save()).Save());

        Assert.Null(away.Apply(0, new RtsCommand(CommandKind.Travel, [there.Id], 0, 0, Cargo: [0, 25, 0, 0, 0])));
        var before = home.Players[0].Stock[1];
        Until(planet, () => home.Units.Exists(o => o.Face == face));
        Assert.InRange(home.Players[0].Stock[1], before + 25, before + 60); // e o que carregava nas mãos
        // Vazia, a região para no tempo e fica guardada.
        for (var i = 0; i < 120; i++) planet.Tick();
        Assert.DoesNotContain(away, planet.Live);
        Assert.True(planet.Visited(x, y));
        Assert.Equal(away.Time, planet.Region(x, y).Time);
        Assert.Equal(planet.Save(), Planet.Load(planet.Save()).Save());
    }

    [Theory]
    [InlineData(Errand.Ruins), InlineData(Errand.Wood), InlineData(Errand.Ore), InlineData(Errand.Food), InlineData(Errand.Hunt)]
    public void Expedicao_junta_o_que_foi_buscar_volta_sozinha_e_nao_deixa_acampamento(Errand errand)
    {
        var planet = Start(5);
        var home = planet.Region(0, 0);
        home.Players[0].Stock[0] = 100;
        var (x, y) = Find(planet, i => i is { Sea: 0, Ruins: > 0 });
        var before = home.Players[0].Stock.ToArray();
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Travel, [.. home.Units.Take(2).Select(u => u.Id)], x, y, X2: (int)errand, Cargo: [40, 0, 0, 0, 0])));
        Until(planet, () => planet.Visited(x, y), 9000);
        var away = planet.Region(x, y);
        Assert.Equal((BuildingKind.Camp, errand), (away.HomeOf(0)!.Kind, away.Players[0].Errand));
        Assert.NotNull(away.Apply(0, new RtsCommand(CommandKind.Place, Ids(away), away.Players[0].SpotX, away.Players[0].SpotY + 2, (int)BuildingKind.Hut)));
        Assert.Equal(planet.Save(), Planet.Load(planet.Save()).Save());
        Until(planet, () => away.Units.Count == 0, 20000);
        Assert.Null(away.HomeOf(0));
        Assert.Equal(planet.Save(), Planet.Load(planet.Save()).Save());
        Until(planet, () => planet.Caravans.Count == 0, 9000);
        Assert.Equal(3, home.Units.Count);
        var gained = Enumerable.Range(0, 5).Select(i => home.Players[0].Stock[i] - before[i]).ToArray();
        output.WriteLine($"{errand}: {string.Join(", ", gained)} em {planet.Time} passos");
        Assert.True(errand switch { Errand.Wood => gained[1] > 20, Errand.Ore => gained[2] + gained[3] > 20, Errand.Hunt => gained[4] > 0, Errand.Food => gained[0] > 0, _ => gained.Skip(1).Sum() > 20 });
        // A segunda viagem à mesma região acampa de novo.
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Travel, [home.Units[0].Id], x, y)));
        Until(planet, () => planet.Region(x, y).Units.Count == 1, 9000);
        Assert.NotNull(planet.Region(x, y).HomeOf(0));
        Assert.Null(planet.Region(x, y).Apply(0, new RtsCommand(CommandKind.Errand, X: -1)));
        Until(planet, () => home.Units.Count == 3, 9000);
    }

    [Fact]
    public void Outra_ordem_cancela_a_partida_e_devolve_a_carga()
    {
        var planet = Start();
        var home = planet.Region(0, 0);
        home.Players[0].Stock[1] = 50;
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Travel, Ids(home), 1, 0, Cargo: [0, 40, 0, 0, 0])));
        for (var i = 0; i < 20; i++) planet.Tick();
        home.Apply(0, new RtsCommand(CommandKind.Stop, Ids(home)));
        for (var i = 0; i < 5; i++) planet.Tick();
        Assert.Equal((50, 0, 3), (home.Players[0].Stock[1], home.Parties.Count, home.Units.Count));
    }

    [Fact]
    public void Chega_e_sai_de_qualquer_tipo_de_regiao()
    {
        foreach (var kind in Enum.GetValues<WorldKind>())
            for (uint seed = 20; seed < 23; seed++)
                for (var sea = 0; sea < 3; sea++)
                {
                    var planet = Start(seed, kind);
                    var (x, y) = Find(planet, i => i.Sea == sea);
                    var group = new Party { ToX = x, ToY = y };
                    for (var i = 0; i < 3; i++) group.People.Add(new Traveler { Face = (uint)i, Mounted = i == 0 });
                    group.Herd.Add(AnimalKind.Cow);
                    var world = planet.Region(x, y);
                    world.Welcome("p0", "Ana", group, 0, 0);
                    Assert.Equal((3, 1), (world.Units.Count, world.Animals.Count(a => a.Owner == 0)));
                    var camp = world.HomeOf(0)!;
                    // No instante em que cada um chega: depois, quem espera os outros passeia.
                    Dictionary<int, int> arrived = [];
                    Until(planet, () =>
                    {
                        foreach (var u in world.Units.Where(u => u.Order != Order.Move)) arrived.TryAdd(u.Id, Math.Max(Math.Abs(u.X - camp.X), Math.Abs(u.Y - camp.Y)));
                        return arrived.Count == 3;
                    }, 4000);
                    Assert.All(arrived.Values, d => Assert.InRange(d, 0, 6));
                    Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Travel, Ids(world), 0, 0)));
                    Until(planet, () => planet.Caravans.Count == 1, 9000);
                    Assert.Empty(world.Units);
                }
    }

    [Fact]
    public void Mundo_de_oceanos_tem_mais_mar_e_um_comeco_bom()
    {
        int Water(World w) => Enumerable.Range(0, World.Size * World.Size).Count(t => w.GroundAt(t % World.Size, t / World.Size) >= Ground.Shallow);
        for (uint seed = 1; seed < 9; seed++)
        {
            var (normal, oceans) = (Start(seed).Region(0, 0), Start(seed, WorldKind.Oceans).Region(0, 0));
            Assert.True(Water(oceans) > Water(normal) + 3000, $"seed {seed}: {Water(normal)} e {Water(oceans)}");
            Assert.Equal(oceans.Save(), World.Load(oceans.Save()).Save());
            // Dá para andar por um bom pedaço, com tudo o que a vila precisa por perto.
            var u = oceans.Units[0];
            var seen = new HashSet<int> { World.At(u.X, u.Y) };
            var open = new Queue<int>(seen);
            var found = new HashSet<NodeKind>();
            while (open.TryDequeue(out var t))
                foreach (var (dx, dy) in ((int, int)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
                {
                    var (x, y) = (t % World.Size + dx, t / World.Size + dy);
                    if (!World.Inside(x, y) || oceans.GroundAt(x, y) >= Ground.Deep || !seen.Add(World.At(x, y))) continue;
                    if (Math.Abs(x - u.X) + Math.Abs(y - u.Y) < 40) found.Add(oceans.NodeAt(x, y));
                    open.Enqueue(World.At(x, y));
                }
            Assert.True(seen.Count > 4000, $"seed {seed}: só {seen.Count} casas");
            Assert.Superset(new HashSet<NodeKind> { NodeKind.Tree, NodeKind.Berry, NodeKind.Stone, NodeKind.Metal, NodeKind.Fish }, found);
        }
    }

    [Fact]
    public void Ruinas_dao_recursos_variados_e_so_existem_fora_do_inicio()
    {
        var planet = Start();
        int Ruins(World w) => Enumerable.Range(0, World.Size * World.Size).Count(t => w.NodeAt(t % World.Size, t / World.Size) == NodeKind.Ruin);
        Assert.Equal(0, Ruins(planet.Region(0, 0)));
        var (x, y) = Find(planet, i => i is { Sea: 0, Ruins: > 0 });
        var world = planet.Region(x, y);
        Assert.InRange(Ruins(world), 15, 120);
        var group = new Party { ToX = x, ToY = y };
        for (var i = 0; i < 6; i++) group.People.Add(new Traveler { Face = (uint)i });
        group.Cargo[0] = 500;
        world.Welcome("p0", "Ana", group, 0, 0);
        var near = Enumerable.Range(0, World.Size * World.Size).Where(t => world.NodeAt(t % World.Size, t / World.Size) == NodeKind.Ruin).MinBy(t => PathFinder.Distance(t % World.Size - world.Units[0].X, t / World.Size - world.Units[0].Y));
        world.Apply(0, new RtsCommand(CommandKind.Order, Ids(world), near % World.Size, near / World.Size));
        Until(planet, () => world.Players[0].Stock.Skip(1).Count(n => n > 0) >= 3, 9000);
        output.WriteLine(string.Join(", ", world.Players[0].Stock));
    }

    [Fact]
    public void A_cavalo_anda_o_dobro_laca_melhor_e_desce_para_trabalhar()
    {
        var planet = Start();
        var world = planet.Region(0, 0);
        var p = world.Players[0];
        var u = world.Units[0];
        var horse = world.Put(AnimalKind.Horse, u.X, u.Y, 0);
        var wild = world.Put(AnimalKind.Horse, u.X, u.Y);
        world.Learn(0, Tech.Ropes);
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Mount, [u.Id], Arg: wild.Id)));
        var onFoot = world.CaptureChance(u, wild);
        Assert.InRange(onFoot, 10, 45); // a corda sozinha não garante
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Mount, [u.Id], Arg: horse.Id)));
        Until(planet, () => u.Mounted, 300);
        Assert.Null(world.FindAnimal(horse.Id));
        Assert.True(world.CaptureChance(u, wild) >= onFoot + 30);
        u.Experience[(int)Duty.Hunt] = u.Experience[(int)Duty.Animals] = Unit.MaxExperience;
        Assert.Equal(98, world.CaptureChance(u, wild));
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], p.SpotX, p.SpotY + 6));
        for (var i = 0; i < 4; i++) planet.Tick();
        Assert.InRange(u.StepLength, 2, 3);
        Assert.Equal(planet.Save(), Planet.Load(planet.Save()).Save());
        world.Apply(0, new RtsCommand(CommandKind.Work, [u.Id], Arg: (int)NodeKind.Tree));
        Assert.False(u.Mounted);
        Assert.Single(world.Animals, a => a.Owner == 0 && a.Kind == AnimalKind.Horse);
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Dismount, [u.Id])));
    }

    [Fact]
    public void No_acampamento_os_animais_ficam_amarrados_e_os_capturados_vao_para_la()
    {
        var planet = Start();
        var (x, y) = Find(planet, i => i.Sea == 0);
        var group = new Party { ToX = x, ToY = y };
        for (var i = 0; i < 2; i++) group.People.Add(new Traveler { Face = (uint)i, Mounted = true });
        group.Herd.Add(AnimalKind.Horse);
        group.Cargo[0] = 400;
        var world = planet.Region(x, y);
        world.Welcome("p0", "Ana", group, 0, 0);
        Until(planet, () => world.Units.TrueForAll(u => u.Order == Order.Idle), 3000);
        var mine = world.Animals.Single(a => a.Owner == 0);
        var wild = world.Put(AnimalKind.Cow, world.HomeOf(0)!.X + 5, world.HomeOf(0)!.Y - 3);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Animal, Ids(world), X: (int)AnimalTask.Capture, Arg: wild.Id)));
        Until(planet, () => wild.Owner == 0 && wild.LedBy == 0, 6000);
        for (var i = 0; i < 3000; i++) planet.Tick();
        Assert.Equal((0, 0), (mine.Owner, wild.Owner)); // ninguém fugiu
        Assert.True(world.IsKept(mine) && world.IsKept(wild));
        var before = world.HerdToTake(0);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Travel, Ids(world), 0, 0, Arg: before)));
        Until(planet, () => planet.Region(0, 0).Animals.Count(a => a.Owner == 0) >= before, 6000);
    }

    [Fact]
    public void O_terreno_continua_de_uma_regiao_para_a_outra()
    {
        // As duas beiradas de cada divisa seguem o mesmo relevo, que não sabe onde uma região acaba; fora dele, só um laguinho ou outro.
        foreach (var kind in Enum.GetValues<WorldKind>())
            for (uint seed = 1; seed < 6; seed++)
            {
                World a = new(seed, 0, 0, kind), right = new(seed, 1, 0, kind), below = new(seed, 0, 1, kind);
                var land = Geography.Of(seed, kind);
                var ponds = 0;
                void Same(World world, int x, int y)
                {
                    int gx = land.OriginX + world.RegionX * World.Size + x, gy = land.OriginY + world.RegionY * World.Size + y;
                    var bank = land.Bank(gx, gy);
                    var water = land.IsSea(gx, gy) || land.IsPond(gx, gy) || bank != land.Bank(gx + 1, gy) || bank != land.Bank(gx - 1, gy) || bank != land.Bank(gx, gy + 1) || bank != land.Bank(gx, gy - 1);
                    if (water) Assert.True(world.GroundAt(x, y) >= Ground.Ford, $"{kind} {seed}: secou em {gx},{gy}"); else if (world.GroundAt(x, y) >= Ground.Ford) ponds++;
                }
                for (var i = 0; i < World.Size; i++)
                {
                    foreach (var c in (int[])[0, 1]) { Same(a, World.Size - 1 - c, i); Same(right, c, i); Same(a, i, World.Size - 1 - c); Same(below, i, c); }
                    // Fundo só longe da margem, inclusive da margem que está do outro lado.
                    if (a.GroundAt(World.Size - 1, i) == Ground.Deep) Assert.True(right.GroundAt(0, i) >= Ground.Shallow && right.GroundAt(1, i) >= Ground.Shallow);
                    if (below.GroundAt(i, 0) == Ground.Deep) Assert.True(a.GroundAt(i, World.Size - 1) >= Ground.Shallow && a.GroundAt(i, World.Size - 2) >= Ground.Shallow);
                }
                Assert.InRange(ponds, 0, 150);
            }
    }

    [Fact]
    public void Quem_sai_por_um_lado_entra_na_vizinha_na_mesma_altura()
    {
        var planet = Start(3);
        var home = planet.Region(0, 0);
        var u = home.Units[0];
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Travel, [u.Id], 1, 0)));
        Until(planet, () => planet.Caravans.Count == 1);
        var group = planet.Caravans[0].Group;
        Assert.Equal(World.Size - 1, group.ExitX);
        Assert.Equal(Rules.BorderTicks, planet.Caravans[0].Total); // vizinha: é só cruzar
        Until(planet, () => planet.Caravans.Count == 0);
        var there = planet.Region(1, 0).Units[0];
        Assert.InRange(there.X, 0, 40);
        Assert.InRange(Math.Abs(there.Y - group.ExitY), 0, 40);
    }

    [Fact]
    public void Itens_contam_por_categoria_e_seguem_na_viagem()
    {
        var stock = new Stock();
        stock.Add(Item.Fish, 5); stock.Add(Item.Berries, 7); stock[0] += 10; stock.Add(Item.Wool, 3); stock.Add(Item.Leather, 2);
        Assert.Equal([22, 0, 0, 0, 5], stock);
        stock[0] -= 6; // o que estraga primeiro
        Assert.Equal((0, 6, 10), (stock[Item.Fish], stock[Item.Berries], stock[Item.Provisions]));
        var cargo = new Stock();
        stock.Take(4, 4, cargo);
        Assert.Equal((2, 2, 1), (cargo[Item.Leather], cargo[Item.Wool], stock[Item.Wool]));

        var planet = Start();
        var home = planet.Region(0, 0);
        home.Players[0].Stock.Clear();
        home.Players[0].Stock.Add(Item.Meat, 20);
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Travel, [home.Units[0].Id], 1, 0, Cargo: [15, 0, 0, 0, 0])));
        Until(planet, () => planet.Caravans.Count == 1);
        Assert.Equal(("Em viagem", 15), Assert.Single(planet.Elsewhere("p0", 0, 0, 0)));
        Until(planet, () => planet.Caravans.Count == 0);
        var away = planet.Region(1, 0);
        Assert.InRange(away.Players[0].Stock[Item.Meat], 13, 15);
        Assert.Equal(away.Info.Name, Assert.Single(planet.Elsewhere("p0", 0, 0, 0)).Where);
        // Continua sabendo depois que todos saem e a região para.
        away.Apply(0, new RtsCommand(CommandKind.Travel, Ids(away), 0, 0));
        Until(planet, () => !planet.Live.Contains(away));
        Assert.Equal(away.Info.Name, Assert.Single(planet.Elsewhere("p0", 0, 0, 0)).Where);
        Assert.Equal(away.Info.Name, Assert.Single(Planet.Load(planet.Save()).Elsewhere("p0", 0, 0, 0)).Where);
    }

    [Fact]
    public void Mundo_estragado_e_recusado()
    {
        var planet = Start();
        var home = planet.Region(0, 0);
        home.Apply(0, new RtsCommand(CommandKind.Travel, [home.Units[0].Id], 1, 0));
        Until(planet, () => planet.Caravans.Count == 1);
        var good = planet.Save();
        var random = new Random(3);
        var cores = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        Parallel.For(0, 40, cores, i => Assert.Throws<InvalidDataException>(() => Planet.Load(good[..(good.Length * i / 40)])));
        var broken = Enumerable.Range(0, 150).Select(_ => { var bad = (byte[])good.Clone(); bad[random.Next(bad.Length)] = (byte)random.Next(256); return bad; }).ToArray();
        Parallel.ForEach(broken, cores, bad =>
        {
            Planet loaded;
            try { loaded = Planet.Load(bad); }
            catch (InvalidDataException) { return; }
            for (var i = 0; i < 20; i++) loaded.Tick();
        });
    }

    [Fact]
    public void Seed_aceita_numero_ou_palavra()
    {
        Assert.Equal(123u, EzProtec.UI.Dialogs.SeedFrom(" 123 "));
        Assert.Equal(EzProtec.UI.Dialogs.SeedFrom("Cartório"), EzProtec.UI.Dialogs.SeedFrom("cartório"));
        Assert.NotEqual(EzProtec.UI.Dialogs.SeedFrom("a"), EzProtec.UI.Dialogs.SeedFrom("b"));
    }
}
