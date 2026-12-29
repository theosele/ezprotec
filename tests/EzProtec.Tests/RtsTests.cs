using System.IO;
using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

public sealed class RtsTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static World Start(uint seed = 7, int players = 1)
    {
        var world = new World(seed);
        for (var i = 0; i < players; i++) Assert.Equal(i, world.Join("p" + i, "Jogador " + i));
        return world;
    }

    private static void Run(World world, int ticks) { for (var i = 0; i < ticks; i++) world.Tick(); }

    private static int[] Ids(World world, int player = 0) => [.. world.Units.Where(u => u.Owner == player).Select(u => u.Id)];

    private static (int X, int Y) Nearest(World world, NodeKind kind, int player = 0)
    {
        var p = world.Players[player];
        var best = (X: -1, Y: -1);
        var distance = int.MaxValue;
        for (var y = 0; y < World.Size; y++)
            for (var x = 0; x < World.Size; x++)
                if (world.NodeAt(x, y) == kind && Math.Abs(x - p.SpotX) + Math.Abs(y - p.SpotY) is var d && d < distance) (best, distance) = ((x, y), d);
        Assert.True(best.X >= 0, $"Não há mais {kind}");
        return best;
    }

    private static string? Place(World world, BuildingKind kind, int[] builders, int player = 0)
    {
        var p = world.Players[player];
        for (var ring = 3; ring < 20; ring++)
            for (var y = -ring; y <= ring; y++)
                for (var x = -ring; x <= ring; x++)
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) == ring && world.CanPlace(player, kind, p.SpotX + x, p.SpotY + y))
                        return world.Apply(player, new RtsCommand(CommandKind.Place, builders, p.SpotX + x, p.SpotY + y, (int)kind));
        return "sem lugar";
    }

    /// <summary>Um jogador razoável: divide os aldeões, faz moradias e avança.</summary>
    private static void Play(World world, int player, int ticks)
    {
        for (var i = 0; i < ticks; i++)
        {
            if (i % 20 == 0) Decide(world, player);
            world.Tick();
        }
    }

    private static void Decide(World world, int player)
    {
        var p = world.Players[player];
        var mine = world.Units.Where(u => u.Owner == player).ToArray();
        var center = world.CenterOf(player)!;
        if (center.Queue == 0) world.Apply(player, new RtsCommand(CommandKind.Train, Arg: center.Id));
        var kinds = p.Stock[2] < 60 && mine.Length > 5
            ? new[] { NodeKind.Berry, NodeKind.Tree, NodeKind.Stone, NodeKind.Tree, NodeKind.Berry, NodeKind.Metal } : [NodeKind.Berry, NodeKind.Tree];
        if (p.Era == 1 && !mine.Any(u => u.Wants == NodeKind.Metal))
        {
            var (x, y) = Nearest(world, NodeKind.Metal, player);
            world.Apply(player, new RtsCommand(CommandKind.Order, [mine[^1].Id], x, y));
        }
        foreach (var u in mine.Where(u => u.Order == Order.Idle))
        {
            var (x, y) = Nearest(world, kinds[u.Id % kinds.Length], player);
            world.Apply(player, new RtsCommand(CommandKind.Order, [u.Id], x, y));
        }
        if (p.Research is null)
            foreach (var tech in Enum.GetValues<Tech>()) if (world.WhyNotResearch(player, tech) is null) { world.Apply(player, new RtsCommand(CommandKind.Research, Arg: (int)tech)); break; }
        if (p.Research is not null && world.Buildings.Find(b => b.Owner == player && b.Done && b.Kind == BuildingKind.School) is { } school && world.WorkersOf(school) < 2)
            world.Apply(player, new RtsCommand(CommandKind.Order, [mine.First(u => u.Order != Order.Study).Id], school.X, school.Y));
        if (world.Buildings.Exists(b => b.Owner == player && !b.Done)) return;
        int[] builders = [.. mine.Where(u => u.Order is not (Order.Tend or Order.Study)).Take(2).Select(u => u.Id)];
        if (p.Units >= p.Room - 1) Place(world, BuildingKind.Hut, builders, player);
        else if (p.Units >= 5 && !world.Buildings.Exists(b => b.Owner == player && b.Kind == BuildingKind.School)) Place(world, BuildingKind.School, builders, player);
        else if (p.Era == 1)
        {
            if (p.Zones[(int)ZoneKind.Grow].Count == 0) Mark(world, ZoneKind.Grow, 10, 9, player);
            foreach (var kind in (BuildingKind[])[BuildingKind.House, BuildingKind.Workshop])
                if (!world.Buildings.Exists(b => b.Owner == player && b.Kind == kind)) { Place(world, kind, builders, player); break; }
        }
    }

    [Fact]
    public void Mesma_seed_gera_o_mesmo_mapa_e_todo_inicio_tem_recursos_alcancaveis()
    {
        for (uint seed = 0; seed < 25; seed++)
        {
            World a = Start(seed, World.MaxPlayers), b = new(seed);
            for (var y = 0; y < World.Size; y++)
                for (var x = 0; x < World.Size; x++)
                    if (a.NodeAt(x, y) != b.NodeAt(x, y) || a.GroundAt(x, y) != b.GroundAt(x, y)) Assert.Fail($"Seed {seed} diferente em {x},{y}");
            Assert.Equal(-1, a.Join("outro", "Sem vaga"));
            for (var i = 0; i < World.MaxPlayers; i++)
            {
                var p = a.Players[i];
                bool Near(Func<int, int, bool> what) => Enumerable.Range(p.SpotX - 17, 35).Any(x => Enumerable.Range(p.SpotY - 14, 29).Any(y => World.Inside(x, y) && what(x, y)));
                Assert.True(Near((x, y) => a.CanPlace(i, BuildingKind.Mine, x, y)), $"Seed {seed}: sem lugar para mina");
                foreach (var kind in (NodeKind[])[NodeKind.Fish, NodeKind.Fruit, NodeKind.Metal]) Assert.True(Near((x, y) => a.NodeAt(x, y) == kind), $"Seed {seed}: sem {kind}");
                Assert.True(Near((x, y) => a.GroundAt(x, y) == Ground.Fertile), $"Seed {seed}: sem solo fértil");
            }
            // Um aldeão de cada jogador para cada recurso, e todos têm de conseguir entregar.
            for (var p = 0; p < World.MaxPlayers; p++)
                foreach (var (id, kind) in Ids(a, p).Zip((NodeKind[])[NodeKind.Berry, NodeKind.Tree, NodeKind.Stone]))
                {
                    var (x, y) = Nearest(a, kind, p);
                    Assert.Null(a.Apply(p, new RtsCommand(CommandKind.Order, [id], x, y)));
                }
            Run(a, 500);
            Assert.All(a.Players, p => Assert.True(p.Stock[0] > 60 && p.Stock[1] > 60 && p.Stock[2] > 0, $"Seed {seed}: {string.Join(",", p.Stock)}"));
        }
    }

    [Fact]
    public void Da_para_chegar_a_aldeia_e_construir_tudo()
    {
        var world = Start();
        Play(world, 0, 60 * Rules.TicksPerSecond * 15);
        var p = world.Players[0];
        Assert.Equal(1, p.Era);
        foreach (var kind in (BuildingKind[])[BuildingKind.Hut, BuildingKind.House, BuildingKind.Workshop])
            Assert.True(world.Buildings.Exists(b => b.Kind == kind && b.Done), $"Faltou {kind}; estoque {string.Join(",", p.Stock)}, {p.Units}/{p.Room}");
        Assert.True(p.Workshop);
        Assert.InRange(p.Units, Rules.AdvanceUnits, p.Room);
        Assert.NotEmpty(p.Zones[(int)ZoneKind.Grow]);
        Assert.False(p.Starving);
        Assert.True(p.Knows(Tech.Village));
        // Ninguém preso entre as construções: à toa, só por um instante entre duas tarefas.
        var stuck = world.Units.ToHashSet();
        for (var i = 0; i < 60; i++) { Play(world, 0, 1); stuck.RemoveWhere(u => u.Order != Order.Idle); }
        Assert.Empty(stuck);
    }

    [Fact]
    public void Mundo_cheio_simula_com_folga()
    {
        var world = Start(11, World.MaxPlayers);
        for (var p = 0; p < World.MaxPlayers; p++)
        {
            for (var i = 0; i < 14; i++) { world.Players[p].Stock[1] = 1000; Place(world, BuildingKind.Hut, Ids(world, p), p); Run(world, 60); }
            for (var i = 0; i < 60; i++) { world.Players[p].Stock[0] = 1000; world.Apply(p, new RtsCommand(CommandKind.Train, Arg: world.CenterOf(p)!.Id)); }
        }
        for (var i = 0; i < 6000; i++)
        {
            if (i % 100 == 0)
                for (var p = 0; p < World.MaxPlayers; p++)
                {
                    world.Players[p].Stock[0] = 1000;
                    for (var n = 0; n < 5; n++) world.Apply(p, new RtsCommand(CommandKind.Train, Arg: world.CenterOf(p)!.Id));
                    var (x, y) = Nearest(world, (NodeKind)(1 + i / 100 % 4), p);
                    world.Apply(p, new RtsCommand(CommandKind.Order, [.. world.Units.Where(u => u.Owner == p && u.Order == Order.Idle).Select(u => u.Id)], x, y));
                }
            world.Tick();
        }
        Assert.True(world.Units.Count > 300, $"{world.Units.Count} aldeões");
        var memory = GC.GetAllocatedBytesForCurrentThread();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Run(world, 1000);
        var perTick = clock.Elapsed.TotalMilliseconds / 1000;
        memory = (GC.GetAllocatedBytesForCurrentThread() - memory) / 1000;
        output.WriteLine($"{world.Units.Count} aldeões: {perTick:n3} ms e {memory} bytes por passo");
        Assert.True(perTick < 20, $"{perTick:n2} ms por passo"); // há 100 ms para cada um
        Assert.True(memory < 20_000, $"{memory} bytes por passo");
    }

    [Fact]
    public void Arvore_acaba_e_renasce()
    {
        var world = Start();
        var (x, y) = Nearest(world, NodeKind.Tree);
        world.Apply(0, new RtsCommand(CommandKind.Order, Ids(world), x, y));
        for (var i = 0; i < 2000 && world.NodeAt(x, y) != NodeKind.None; i++) world.Tick();
        Assert.Equal(NodeKind.None, world.NodeAt(x, y));
        Run(world, 200);
        Assert.All(world.Units, u => Assert.Equal(Order.Gather, u.Order)); // seguiram para outra árvore
        world = World.Load(world.Save());
        Run(world, Rules.RegrowTicks(NodeKind.Tree) - 400);
        Assert.Equal(NodeKind.None, world.NodeAt(x, y));
        Assert.Equal(NodeKind.Tree, world.SproutAt(x, y));
        Run(world, 600);
        Assert.Equal(NodeKind.Tree, world.NodeAt(x, y));
    }

    [Fact]
    public void Todos_os_inicios_se_alcancam_a_pe()
    {
        for (uint seed = 0; seed < 60; seed++)
        {
            var world = Start(seed, World.MaxPlayers);
            var seen = new bool[World.Size, World.Size];
            Queue<(int X, int Y)> open = new([(world.Units[0].X, world.Units[0].Y)]);
            while (open.TryDequeue(out var t))
                foreach (var (dx, dy) in ((int, int)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
                {
                    var (x, y) = (t.X + dx, t.Y + dy);
                    // Mato e pedra se abrem trabalhando; água funda, não.
                    if (!World.Inside(x, y) || seen[x, y] || world.GroundAt(x, y) >= Ground.Deep) continue;
                    seen[x, y] = true;
                    open.Enqueue((x, y));
                }
            Assert.All(world.Units, u => Assert.True(seen[u.X, u.Y], $"Seed {seed}: jogador {u.Owner} ilhado"));
        }
    }

    [Fact]
    public void Mina_so_em_rocha_aceita_quatro_e_nao_acaba()
    {
        var world = Start();
        var p = world.Players[0];
        Assert.Contains("rochoso", world.Apply(0, new RtsCommand(CommandKind.Place, Ids(world), p.SpotX + 4, p.SpotY, (int)BuildingKind.Mine)));
        Assert.Null(Place(world, BuildingKind.Mine, Ids(world)));
        Run(world, 700);
        var mine = world.Buildings.Single(b => b.Kind == BuildingKind.Mine);
        Assert.True(mine.Done);
        Assert.Equal(Ground.Rock, world.GroundAt(mine.X, mine.Y));
        p.Stock[1] = 200;
        Assert.Null(Place(world, BuildingKind.Hut, Ids(world)));
        Run(world, 500);
        p.Stock[0] = 500;
        for (var i = 0; i < 3; i++) world.Apply(0, new RtsCommand(CommandKind.Train, Arg: world.CenterOf(0)!.Id));
        Run(world, 500);
        Assert.True(world.Units.Count > world.RoomFor(mine));
        world.Apply(0, new RtsCommand(CommandKind.Order, Ids(world), mine.X, mine.Y));
        Assert.Equal(world.RoomFor(mine), world.WorkersOf(mine));
        var (stone, metal) = (p.Stock[2], p.Stock[3]);
        Run(world, 4000);
        Assert.True(p.Stock[2] > stone && p.Stock[3] > metal, string.Join(",", p.Stock));
        Assert.Equal(world.RoomFor(mine), world.WorkersOf(mine));
        var copy = World.Load(world.Save());
        Assert.Equal(world.RoomFor(mine), copy.WorkersOf(copy.FindBuilding(mine.Id)!));
        world.Apply(0, new RtsCommand(CommandKind.Demolish, Arg: mine.Id));
        Run(world, 200);
        Assert.DoesNotContain(world.Units, u => u.Order == Order.Mine);
    }

    [Theory]
    [InlineData(NodeKind.Fish)]
    [InlineData(NodeKind.Fruit)]
    public void Pesca_e_pomar_dao_comida_acabam_e_voltam(NodeKind kind)
    {
        var world = Start();
        var (x, y) = Nearest(world, kind);
        var food = world.Players[0].Stock[0];
        world.Apply(0, new RtsCommand(CommandKind.Order, Ids(world), x, y));
        for (var i = 0; i < 4000 && world.NodeAt(x, y) == kind; i++) world.Tick();
        Assert.Equal(NodeKind.None, world.NodeAt(x, y));
        Assert.Equal(kind == NodeKind.Fruit, world.IsBareFruitTree(x, y));
        Assert.False(world.CanPlace(0, BuildingKind.Hut, x, y));
        Run(world, 200);
        Assert.True(world.Players[0].Stock[0] > food);
        world.Apply(0, new RtsCommand(CommandKind.Stop, Ids(world)));
        Run(world, Rules.RegrowTicks(kind) + 50);
        Assert.Equal(kind, world.NodeAt(x, y));
    }

    /// <summary>Marca uma área em volta do centro da vila.</summary>
    private static string? Mark(World world, ZoneKind kind, int dx, int dy, int player = 0)
    {
        var p = world.Players[player];
        return world.Apply(player, new RtsCommand(CommandKind.Zone, X: Math.Max(0, p.SpotX - dx), Y: Math.Max(0, p.SpotY - dy), Arg: (int)kind,
            X2: Math.Min(World.Size - 1, p.SpotX + dx), Y2: Math.Min(World.Size - 1, p.SpotY + dy)));
    }

    private static World Village()
    {
        var world = Start();
        Play(world, 0, 5000);
        foreach (var tech in (Tech[])[Tech.Axes, Tech.Baskets, Tech.Rods, Tech.Sowing, Tech.Village]) world.Learn(0, tech);
        Assert.Equal(1, world.Players[0].Era);
        world.Apply(0, new RtsCommand(CommandKind.Zone, X: 0, Y: 0, X2: World.Size - 1, Y2: World.Size - 1));
        world.Apply(0, new RtsCommand(CommandKind.Release, Ids(world)));
        return world;
    }

    private static void Prefer(World world, Duty only)
    {
        for (var duty = 0; duty < Rules.DutyCount; duty++)
            Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Priority, Ids(world), X: duty, Arg: duty == (int)only ? 3 : 0)));
    }

    [Theory]
    [InlineData(ZoneKind.Fruit, NodeKind.Berry, Resource.Food)]
    [InlineData(ZoneKind.Chop, NodeKind.Tree, Resource.Wood)]
    [InlineData(ZoneKind.Fish, NodeKind.Fish, Resource.Food)]
    public void Quem_esta_livre_trabalha_na_area_sozinho(ZoneKind zone, NodeKind wants, Resource resource)
    {
        var world = Start();
        Run(world, 50);
        Assert.All(world.Units, u => Assert.Equal(Order.Idle, u.Order)); // sem área, ninguém inventa trabalho
        Assert.Null(Mark(world, zone, 16, 13));
        var before = world.Players[0].Stock[(int)resource];
        Run(world, 60);
        Assert.Contains(world.Units, u => u.Auto && u.Wants == wants);
        var targets = world.Units.Where(u => u.Order == Order.Gather && !u.Returning).Select(u => u.Target).ToArray();
        Assert.Equal(targets.Length, targets.Distinct().Count()); // um por casa
        Run(world, 1200);
        Assert.True(world.Players[0].Stock[(int)resource] > before);

        // A ordem direta vence, e ele não volta à área enquanto a cumpre.
        var u = world.Units[0];
        world.Apply(0, new RtsCommand(CommandKind.Work, [u.Id], Arg: (int)NodeKind.Stone));
        Run(world, 600);
        Assert.Equal((false, NodeKind.Stone), (u.Auto, u.Wants));
        world.Apply(0, new RtsCommand(CommandKind.Stop, [u.Id]));
        Run(world, 200);
        Assert.Equal((Order.Idle, true), (u.Order, u.Holding));
        world.Apply(0, new RtsCommand(CommandKind.Release, [u.Id]));
        Run(world, 100);
        Assert.False(u.Holding);
        if (zone != ZoneKind.Fish) Assert.True(u.Auto); // os peixes ao alcance podem ter acabado
    }

    [Fact]
    public void Plantacao_e_semeada_cresce_e_e_colhida()
    {
        var world = Start();
        Assert.Contains("Semeadura", Mark(world, ZoneKind.Grow, 10, 9));
        world = Village();
        var p = world.Players[0];
        Prefer(world, Duty.Grow);
        Assert.Null(Mark(world, ZoneKind.Grow, 7, 6));
        var tiles = p.Zones[(int)ZoneKind.Grow];
        Assert.InRange(tiles.Count, 10, 200);
        Assert.All(tiles, t => Assert.True(Rules.Fertility(world.GroundAt(t % World.Size, t / World.Size)) > 0));
        Run(world, 700);
        Assert.Contains(tiles, t => world.CropAt(t % World.Size, t / World.Size) is 0 or 1 or 2);
        var food = p.Stock[0];
        Run(world, 2500);
        Assert.True(p.Stock[0] > food, $"{food} -> {p.Stock[0]}");
        var copy = World.Load(world.Save());
        Assert.Equal(world.Save(), copy.Save());
        Assert.Equal(tiles, copy.Players[0].Zones[(int)ZoneKind.Grow]);

        // Construir em cima tira a marcação; apagar tira o resto.
        var count = tiles.Count;
        p.Stock[1] = 500;
        for (var i = 0; i < tiles.Count; i++)
            if (world.CanPlace(0, BuildingKind.Hut, tiles[i] % World.Size, tiles[i] / World.Size))
            {
                Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Place, [world.Units[0].Id], tiles[i] % World.Size, tiles[i] / World.Size, (int)BuildingKind.Hut)));
                break;
            }
        Assert.True(tiles.Count < count);
        world.Apply(0, new RtsCommand(CommandKind.Zone, X: 0, Y: 0, X2: World.Size - 1, Y2: World.Size - 1));
        Assert.Empty(tiles);
        Run(world, 100);
        Assert.DoesNotContain(world.Units, u => u.Order == Order.Tend);
    }

    [Fact]
    public void Prioridade_decide_a_tarefa_e_empate_divide_a_vila()
    {
        var world = Village();
        Mark(world, ZoneKind.Chop, 16, 13);
        world.Apply(0, new RtsCommand(CommandKind.Zone, X: world.Players[0].SpotX - 6, Y: world.Players[0].SpotY - 5, Arg: (int)ZoneKind.Grow, X2: world.Players[0].SpotX + 6, Y2: world.Players[0].SpotY + 5));
        Run(world, 80);
        int On(Duty duty) => world.Units.Count(u => World.DutyOf(u) == duty);
        Assert.True(On(Duty.Grow) >= 2 && On(Duty.Chop) >= 2, $"{On(Duty.Grow)} plantando, {On(Duty.Chop)} cortando");
        Prefer(world, Duty.Chop);
        var told = Ids(world); // quem nascer depois vem com as prioridades de sempre
        Run(world, 600);
        Assert.DoesNotContain(world.Units, u => told.Contains(u.Id) && World.DutyOf(u) == Duty.Grow);
        Assert.True(On(Duty.Chop) >= 2);
        Prefer(world, Duty.Fish); // sem área de pesca, sobra ninguém trabalhando
        told = Ids(world);
        Run(world, 900);
        Assert.All(world.Units.Where(u => told.Contains(u.Id)), u => Assert.Equal((Order.Idle, 0), (u.Order, u.Amount)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Priority, Ids(world), X: Rules.DutyCount, Arg: 1)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Priority, Ids(world), X: 0, Arg: 4)));
    }

    [Fact]
    public void Livres_constroem_e_enchem_a_mina_sozinhos()
    {
        var world = Village();
        var p = world.Players[0];
        p.Stock[1] = 500;
        Assert.Null(Place(world, BuildingKind.Mine, [world.Units[0].Id]));
        Run(world, 60);
        var mine = world.Buildings.Single(b => b.Kind == BuildingKind.Mine);
        Assert.InRange(world.Units.Count(u => u.Order == Order.Build), 2, Rules.Builders);
        Run(world, 1000);
        Assert.Equal(world.RoomFor(mine), world.WorkersOf(mine));
    }

    [Fact]
    public void Sem_comida_trabalham_pela_metade_e_ninguem_morre()
    {
        World[] worlds = [Start(), Start()];
        for (var i = 0; i < 2; i++)
        {
            worlds[i].Players[0].Stock[0] = i == 0 ? 0 : 5000;
            worlds[i].Apply(0, new RtsCommand(CommandKind.Work, Ids(worlds[i]), Arg: (int)NodeKind.Tree));
            Run(worlds[i], 4000);
        }
        Assert.True(worlds[0].Players[0].Starving && worlds[0].Units.TrueForAll(u => u.Hungry));
        Assert.Contains(worlds[0].Notices, n => n.Text.Contains("comida"));
        Assert.False(worlds[1].Players[0].Starving);
        Assert.InRange(5000 - worlds[1].Players[0].Stock[0], 55, 65); // três pessoas, uma refeição a cada 20 s
        Assert.Equal(3, worlds[0].Units.Count);
        int hungry = worlds[0].Players[0].Stock[1] - 60, fed = worlds[1].Players[0].Stock[1] - 60;
        Assert.InRange(hungry * 100 / fed, 45, 85); // andar não fica mais lento
        worlds[0].Players[0].Stock[0] = 100;
        Run(worlds[0], 20);
        Assert.False(worlds[0].Players[0].Starving);
    }

    [Fact]
    public void Area_inalcancavel_nao_pesa_nem_prende_ninguem()
    {
        var world = Start();
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: 0, Y: 0, Arg: (int)ZoneKind.Fish, X2: 60, Y2: World.Size - 1)));
        Assert.True(world.Players[0].Zones[(int)ZoneKind.Fish].Count <= Rules.MaxZoneTiles);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Run(world, 2000);
        Assert.True(clock.Elapsed.TotalMilliseconds / 2000 < 10, $"{clock.Elapsed.TotalMilliseconds / 2000:n2} ms por passo");
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Zone, X: 0, Y: 0, Arg: 99, X2: 3, Y2: 3)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Zone, X: 0, Y: 0, Arg: 1, X2: 3, Y2: World.Size)));
    }

    [Fact]
    public void Quem_fica_cercado_por_arvores_abre_caminho()
    {
        var world = Start();
        // Fecha um aldeão: derruba uma árvore no meio da mata, entra e espera renascer em volta.
        var u = world.Units[0];
        var p = world.Players[0];
        var (x, y) = (from ty in Enumerable.Range(2, World.Size - 4) from tx in Enumerable.Range(2, World.Size - 4)
                      where Enumerable.Range(0, 9).All(i => world.NodeAt(tx + i % 3 - 1, ty + i / 3 - 1) == NodeKind.Tree)
                      orderby Math.Abs(tx - p.SpotX) + Math.Abs(ty - p.SpotY) select (tx, ty)).First();
        for (var cy = Math.Min(y, p.SpotY); cy <= Math.Max(y, p.SpotY); cy++)
            for (var cx = Math.Min(x, p.SpotX); cx <= Math.Max(x, p.SpotX); cx++) world.Empty(cx, cy);
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], x, y));
        Run(world, 400);
        Assert.Equal((x, y), (u.X, u.Y));
        Run(world, Rules.RegrowTicks(NodeKind.Tree));
        Assert.All(Enumerable.Range(0, 9).Where(i => i != 4), i => Assert.False(world.CanWalk(x + i % 3 - 1, y + i / 3 - 1)));
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], p.SpotX, p.SpotY + 3));
        Run(world, 400);
        Assert.True(Math.Abs(u.X - p.SpotX) + Math.Abs(u.Y - p.SpotY - 3) <= 2, $"parou em {u.X},{u.Y}");
    }

    [Fact]
    public void Casa_isolada_nao_tira_o_resto_da_area()
    {
        var world = Start();
        var p = world.Players[0];
        // Uma clareira fechada no meio da mata, dentro da mesma área que a mata da borda.
        var (x, y) = (from ty in Enumerable.Range(3, World.Size - 6) from tx in Enumerable.Range(3, World.Size - 6)
                      where Enumerable.Range(0, 25).All(i => world.NodeAt(tx + i % 5 - 2, ty + i / 5 - 2) == NodeKind.Tree)
                      orderby Math.Abs(tx - p.SpotX) + Math.Abs(ty - p.SpotY) select (tx, ty)).First();
        world.Empty(x, y);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: x - 12, Y: y - 12, Arg: (int)ZoneKind.Chop, X2: x + 12, Y2: y + 12)));
        world.Isolate(World.At(x + 1, y));
        var lost = Enumerable.Range(0, World.Size * World.Size).Where(world.IsUnreachable).ToArray();
        Assert.Equal(9, lost.Length); // a clareira e as árvores que só ela alcança
        Assert.All(lost, t => Assert.True(Math.Abs(t % World.Size - x) <= 1 && Math.Abs(t / World.Size - y) <= 1));
    }

    [Fact]
    public void Pescar_demais_faz_os_peixes_demorarem_mais()
    {
        int Wait(bool emptyLake)
        {
            var world = Start();
            var (x, y) = Nearest(world, NodeKind.Fish);
            if (emptyLake)
                for (var ty = y - 6; ty <= y + 6; ty++)
                    for (var tx = x - 6; tx <= x + 6; tx++) if ((tx, ty) != (x, y) && world.NodeAt(tx, ty) == NodeKind.Fish) world.Empty(tx, ty);
            world.Empty(x, y);
            var start = world.Time;
            while (world.NodeAt(x, y) == NodeKind.None && world.Time < 20000) world.Tick();
            return world.Time - start;
        }
        Assert.True(Wait(true) > Wait(false));
    }

    [Fact]
    public void Aldeoes_sao_diferentes_e_iguais_em_todo_computador()
    {
        var world = Village();
        var people = world.Units.Select(world.PersonOf).ToArray();
        Assert.True(people.Distinct().Count() > people.Length / 2);
        Assert.Contains(people, p => p.Woman);
        Assert.Contains(people, p => !p.Woman);
        Assert.True(people.Select(p => p.Skin).Distinct().Count() > 2 && people.Select(p => p.Hair).Distinct().Count() > 2);
        var copy = World.Load(world.Save());
        Assert.Equal(people, copy.Units.Select(copy.PersonOf));
    }

    [Fact]
    public void Pesquisa_exige_as_anteriores_e_leva_a_proxima_era()
    {
        var world = Start();
        var p = world.Players[0];
        Assert.Contains("Machados", world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)Tech.Village)));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)Tech.Axes)));
        Run(world, 200);
        Assert.Equal(Tech.Axes, p.Research);
        Assert.Equal(1, p.Progress[(int)Tech.Axes]); // sem a Casa do saber, não anda
        Assert.Null(Place(world, BuildingKind.School, Ids(world)));
        Run(world, 400);
        Assert.Contains(world.Units, u => u.Order == Order.Study); // vão estudar por conta própria
        Run(world, 1200);
        Assert.True(p.Knows(Tech.Axes));
        Assert.Null(p.Research);
        Assert.DoesNotContain(world.Units, u => u.Order == Order.Study);
        Assert.Contains(world.Units, u => u.SkillIn(Duty.Study) > 0);

        // Trocar no meio guarda o que foi feito, e o save também.
        world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)Tech.Baskets));
        Run(world, 150);
        var done = p.Progress[(int)Tech.Baskets];
        Assert.True(done > 1);
        world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)Tech.Rods));
        Run(world, 100);
        Assert.Equal(done, p.Progress[(int)Tech.Baskets]);
        world = World.Load(world.Save());
        p = world.Players[0];
        Assert.Equal((Tech.Rods, done, true), (p.Research, p.Progress[(int)Tech.Baskets], p.Knows(Tech.Axes)));

        world.Learn(0, Tech.Baskets);
        world.Learn(0, Tech.Sowing);
        Assert.Contains("8", world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)Tech.Village)));
        Assert.Equal(0, p.Era);
        world.Learn(0, Tech.Village);
        Assert.Equal(1, p.Era);
    }

    [Fact]
    public void Tecnologia_e_experiencia_deixam_mais_rapido()
    {
        int Wood(Action<World> prepare)
        {
            var world = Start();
            world.Players[0].Stock[0] = 1000;
            prepare(world);
            world.Apply(0, new RtsCommand(CommandKind.Work, Ids(world), Arg: (int)NodeKind.Tree));
            Run(world, 3000);
            return world.Players[0].Stock[1];
        }
        var plain = Wood(_ => { });
        Assert.True(Wood(w => w.Learn(0, Tech.Axes)) > plain);
        Assert.True(Wood(w => w.Learn(0, Tech.Carts)) > plain);
        Assert.True(Wood(w => w.Units.ForEach(u => u.Experience[(int)Duty.Chop] = Unit.MaxExperience)) > plain * 11 / 10);
    }

    [Fact]
    public void Gostos_aceleram_o_aprendizado_e_pesam_na_escolha()
    {
        var world = Start();
        world.Players[0].Stock[0] = 1000;
        Assert.All(world.Units, u => Assert.Contains(Enumerable.Range(0, Rules.DutyCount), d => u.InterestIn((Duty)d) > 0));
        foreach (var u in world.Units) u.Interests = 0;
        var (fan, other) = (world.Units[0], world.Units[1]);
        fan.SetInterest(Duty.Chop, 2);
        world.Apply(0, new RtsCommand(CommandKind.Work, Ids(world), Arg: (int)NodeKind.Tree));
        Run(world, 2000);
        Assert.True(fan.Experience[(int)Duty.Chop] > other.Experience[(int)Duty.Chop] * 3 / 2);
        Assert.Equal(0, fan.SkillIn(Duty.Mine));

        // Livres e com duas áreas à disposição, cada um pende para o que gosta.
        other.SetInterest(Duty.Fruit, 2);
        Mark(world, ZoneKind.Chop, 16, 13);
        world.Apply(0, new RtsCommand(CommandKind.Zone, X: world.Players[0].SpotX - 10, Y: world.Players[0].SpotY - 9, Arg: (int)ZoneKind.Fruit, X2: world.Players[0].SpotX + 10, Y2: world.Players[0].SpotY + 9));
        world.Apply(0, new RtsCommand(CommandKind.Stop, [world.Units[2].Id]));
        world.Apply(0, new RtsCommand(CommandKind.Release, [fan.Id, other.Id]));
        Run(world, 100);
        Assert.Equal(Duty.Fruit, World.DutyOf(other));
    }

    /// <summary>Gravada antes da pesquisa, já na Aldeia e com uma área de cultivo.</summary>
    private const string VillageWithoutTechs = "BAcAAADiEwAAEgAAAAEAAAACcDAJSm9nYWRvciAwAXgCAAC4AQAAbAIAABwCAAAAAAAAbgAAALoZAQAAAAC7GQEAAAAAvBkBAAAAAL0ZAQAAAAC+GQEAAAAAvxkBAAAAAMAZAQAAAADBGQEAAAAAwhkBAAAAAMMZAQAAAADEGQEAAAAAxRkBAAAAAHkaAQAAAAB6GgEAAAAAexoBAAAAAHwaAQAAAAB9GgEAAAAAfhoBAAAAAH8aAQAAAACAGgEAAAAAgRoBAAAAAIIaAQAAAACDGgEAAAAAhBoBAAAAAIUaAVgXAAA5GwEAAAAAOhsBAAAAADsbAQAAAAA8GwEAAAAAPRsBAAAAAD4bAQAAAAA/GwEAAAAAQBsBAAAAAEEbAQAAAABEGwEAAAAARRsBOxcAAPkbAQAAAAD6GwEAAAAA+xsBAAAAAPwbAQAAAAD9GwEAAAAA/hsBAAAAAP8bAQAAAAAAHAEAAAAAARwBZBcAAAQcATgXAAAFHAEiFwAAuRwBAAAAALocAQAAAAC7HAEAAAAAvBwBAAAAAL0cAQAAAADBHAFfFwAAwhwBXBcAAMMcAVEXAADEHAEfFwAAxRwBCRcAAHkdAQAAAAB6HQEAAAAAex0BAAAAAHwdAQAAAAB9HQEAAAAAgR0BRxcAAIQdAQYXAACFHQHwFgAAOR4BAAAAADoeAQAAAAA7HgEAAAAAPB4BAAAAAD0eAQAAAABBHgFEFwAARB4B8BYAAEUeAesWAAD5HgEAAAAA+h4BAAAAAPseAQAAAAD8HgEAAAAA/R4BAAAAAP4eAWUXAAD/HgFNFwAAAB8BQhcAAAEfATsXAAACHwEiFwAAAx8BCRcAAAQfAfAWAAAFHwHrFgAAuR8BAAAAALofAQAAAAC7HwEAAAAAvh8BZhcAAMIfASMXAADDHwEJFwAAxB8B8BYAAMUfAesWAAB5IAEAAAAAeiABAAAAAHsgAQAAAAB+IAEAAAAAgiABJBcAAIMgAQsXAACEIAEGFwAAhSABBBcAADkhAQAAAAA6IQEAAAAAOyEBAAAAADwhAQAAAAA9IQEAAAAAPiEBAAAAAEIhASYXAABDIQEjFwAABgAAAAEAAAAAAD4mAQAAAAAAAP////8FAAAAAAFCJHgAAAAAAAD/////BgAAAAABQid4AAAAAAAA/////w8AAAAAAzwqyAAAAAAAAP////8QAAAAAAQ/KiwBAAAAAAD/////EQAAAAAFRyf6AAAAAAAA/////wsAAAACAAAAAEEmQScEBAMAHAAAAAAAAAUBAKsJAQADAAAAAEUkRSUEBAOEGgAAAAAAAA4mAKsJAQAEAAAAAEElQSYABANBGwAAAAAAAABLAKsJAQAHAAAAAEYpRSkEBAURAAAAAAIHAAtVAKsJAAAIAAAAAEYpRSkEBAURAAAAAAIHAAvAAKsJAAAJAAAAAEYpRSkEBAURAAAAAAMHAAtjAKsJAAAKAAAAAD8pQCkEBAM9HgAAAAAAAAAGAKsJAQALAAAAAEYpRSkEBAURAAAAAAIHAApxAKsJAAAMAAAAAD8pQCkEBAP9HgAAAAAAAAAUAKsJAQANAAAAAEQlRCYEBANEGwAAAAAAABB/AKsJAQAOAAAAAEElQSYBBAP/GwAAAAAAAAAiAKsJAQA=";

    [Fact]
    public void Vila_sem_pesquisa_abre_sabendo_o_que_leva_a_era_dela()
    {
        var world = World.Load(Convert.FromBase64String(VillageWithoutTechs));
        var p = world.Players[0];
        Assert.True(p.Era == 1 && p.Knows(Tech.Village) && p.Knows(Tech.Sowing) && !p.Knows(Tech.Irrigation));
        Assert.True(p.Zones[(int)ZoneKind.Grow].Count > 20);
        Assert.All(world.Units, u => Assert.Equal((1, 2, 3), (u.PriorityOf(Duty.Chop), u.PriorityOf(Duty.Study), u.PriorityOf(Duty.Build))));
        Assert.Contains(world.Units, u => u.Order == Order.Tend);
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        Run(world, 1000);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)Tech.Irrigation)));
    }

    /// <summary>Gravada pela versão que tinha a construção Roça.</summary>
    private const string OldVillage = "AwcAAABsFgAAEwAAAAEAAAACcDAJSm9nYWRvciAwAT4DAADCAQAA9AEAAPQBAAAAAAAABwAAAAEAAAAAAD4mAQAAAAAAAP////8FAAAAAAFCJHgAAAAAAAD/////BgAAAAABQid4AAAAAAAA/////w8AAAAABDwqyAAAAAAAAP////8QAAAAAAU/KiwBAAAAAAD/////EQAAAAAGRyf6AAAAAAAA/////xIAAAAAAzsjZAAAAAAAAP////8LAAAAAgAAAAA9JT4lBAQA/////wAAAAAAAwAAAAA9JT4lBAQA/////wAAAAAABAAAAAA9JT4lBAQA/////wAAAAAABwAAAAA9JT4lBAQA/////wACCQAACAAAAAA9JT4lBAQA/////wACCQAACQAAAAA9JT4lBAQA/////wADCQAACgAAAAA8JDskBAQDEgAAAAAACAADCwAAAAA9JT4lBAQA/////wADCQAADAAAAAA9JT4lBAQA/////wAAAAAADQAAAAA9JT4lBAQA/////wAAAAAADgAAAAA9JT4lBAQA/////wAAAAAA";

    [Fact]
    public void Vila_da_versao_anterior_abre_e_a_roca_vira_area_de_cultivo()
    {
        var world = World.Load(Convert.FromBase64String(OldVillage));
        Assert.Equal([BuildingKind.Center, BuildingKind.Hut, BuildingKind.Hut, BuildingKind.House, BuildingKind.Workshop, BuildingKind.Mine], world.Buildings.Select(b => b.Kind));
        Assert.Equal(4, world.Players[0].Zones[(int)ZoneKind.Grow].Count);
        Assert.Equal(11, world.Units.Count);
        Assert.Equal(3, world.Units[0].PriorityOf(Duty.Build));
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        Run(world, 300);
        Assert.Contains(world.Units, u => u.Order == Order.Tend || u.Order == Order.Mine);
    }

    [Fact]
    public void Tarefa_acha_o_recurso_mais_proximo_e_avisa_quando_acaba()
    {
        var world = Start();
        var kinds = (NodeKind[])[NodeKind.Berry, NodeKind.Tree, NodeKind.Stone];
        foreach (var (id, kind) in Ids(world).Zip(kinds)) Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Work, [id], Arg: (int)kind)));
        Run(world, 600);
        Assert.Equal(kinds, world.Units.Select(u => u.Wants));
        Assert.All(world.Players[0].Stock.Take(3).Zip(Rules.StartStock), s => Assert.True(s.First > s.Second));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Work, Ids(world), Arg: 99)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Work, [], Arg: 1)));
        // Pedra não renasce: com todos nela, uma hora acaba.
        world.Notices.Clear();
        world.Apply(0, new RtsCommand(CommandKind.Work, Ids(world), Arg: (int)NodeKind.Stone));
        for (var y = 0; y < World.Size; y++)
            for (var x = 0; x < World.Size; x++) if (world.NodeAt(x, y) == NodeKind.Stone) world.Empty(x, y);
        Run(world, 300);
        Assert.Contains(world.Notices, n => n.Text.StartsWith("Pedra"));
        Assert.All(world.Units, u => Assert.Equal(Order.Idle, u.Order));
    }

    [Fact]
    public void Comandos_invalidos_nao_mudam_nada()
    {
        var world = Start(players: 2);
        var before = world.Save();
        var (hers, mine) = (world.CenterOf(1)!, Ids(world));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: hers.Id)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Demolish, Arg: world.CenterOf(0)!.Id)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Place, mine, hers.X, hers.Y, (int)BuildingKind.Hut)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Place, mine, -5, 9999, (int)BuildingKind.Hut)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Place, mine, 5, 5, 99)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Order, mine, -1, 0)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)Tech.Village)));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Research, Arg: Techs.Count)));
        Assert.NotNull(world.Apply(0, new RtsCommand((CommandKind)77)));
        Assert.NotNull(world.Apply(9, new RtsCommand(CommandKind.Stop)));
        world.Apply(0, new RtsCommand(CommandKind.Order, Ids(world, 1), 10, 10)); // tropas de outra pessoa
        Assert.Equal(before, world.Save());
    }

    [Fact]
    public void Cancelar_obra_devolve_e_falta_de_moradia_impede_aldeoes()
    {
        var world = Start();
        var p = world.Players[0];
        Assert.Null(Place(world, BuildingKind.Hut, Ids(world)));
        Assert.Equal(30, p.Stock[1]);
        Run(world, 20);
        var site = world.Buildings.Single(b => b.Kind == BuildingKind.Hut);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Demolish, Arg: site.Id)));
        Assert.Equal(60, p.Stock[1]);

        p.Stock[0] = 1000;
        var train = new RtsCommand(CommandKind.Train, Arg: world.CenterOf(0)!.Id);
        Assert.Null(world.Apply(0, train));
        Assert.Null(world.Apply(0, train));
        Assert.Contains("moradia", world.Apply(0, train));
        Run(world, 250);
        Assert.Equal((5, 5), (p.Units, world.Units.Count));
    }

    [Fact]
    public void Quem_fica_dentro_da_obra_sai_e_ordem_inalcancavel_termina()
    {
        var world = Start();
        var u = world.Units[0];
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], world.Players[0].SpotX, world.Players[0].SpotY + 5));
        Run(world, 60);
        Assert.Equal(Order.Idle, u.Order);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Place, [world.Units[1].Id], u.X - 1, u.Y, (int)BuildingKind.Hut)));
        Run(world, 30);
        Assert.False(world.Buildings[^1].Contains(u.X, u.Y));

        // Mira o recurso mais cercado do mapa: vai até onde der e trabalha no que alcançar.
        var (x, y) = (from ty in Enumerable.Range(1, World.Size - 2) from tx in Enumerable.Range(1, World.Size - 2)
                      where world.NodeAt(tx, ty) == NodeKind.Tree
                      orderby Enumerable.Range(0, 9).Count(i => world.NodeAt(tx + i % 3 - 1, ty + i / 3 - 1) != NodeKind.None) descending,
                          Math.Abs(tx - u.X) + Math.Abs(ty - u.Y)
                      select (tx, ty)).First();
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], x, y));
        Run(world, 1500);
        Assert.Equal(Order.Gather, u.Order);
        Assert.True(world.Players[0].Stock[1] > 30 || u.Amount > 0);
    }

    [Fact]
    public void Save_guarda_tudo_e_a_partida_continua_em_outro_computador()
    {
        var world = Start(3, 3);
        Play(world, 1, 4000);
        var saved = world.Save();
        var copy = World.Load(saved);
        Assert.Equal(saved, copy.Save());
        Assert.InRange(saved.Length, 100, 60_000);
        var stock = copy.Players[1].Stock.Sum();
        var buildings = copy.Buildings.Count;
        Play(copy, 1, 3000);
        Assert.True(copy.Buildings.Count > buildings || copy.Players[1].Stock.Sum() > stock);
        Assert.Equal(1, copy.Join("p1", "Nome novo"));
        Assert.Equal("Nome novo", copy.Players[1].Name);
    }

    [Fact]
    public void Save_estragado_e_recusado_sem_travar()
    {
        var world = Start(3, 2);
        Play(world, 0, 1500);
        var good = world.Save();
        var cores = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        Parallel.For(0, (good.Length + 6) / 7, cores, i => Assert.Throws<InvalidDataException>(() => World.Load(good[..(i * 7)])));
        var random = new Random(5);
        var broken = Enumerable.Range(0, 600).Select(_ =>
        {
            var bad = (byte[])good.Clone();
            for (var n = random.Next(1, 4); n > 0; n--) bad[random.Next(bad.Length)] = (byte)random.Next(256);
            return bad;
        }).ToArray();
        Parallel.ForEach(broken, cores, bad =>
        {
            World loaded;
            try { loaded = World.Load(bad); }
            catch (InvalidDataException) { return; }
            Run(loaded, 30); // valores estranhos mas aceitos não podem derrubar a simulação
        });
    }

    [Fact]
    public void Vila_e_gravada_cifrada_e_some_ao_redefinir_o_pin()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ezprotec-vila-" + Guid.NewGuid().ToString("N"));
        try
        {
            var world = Start();
            var store = EzProtec.Core.ChatStore.Open(dir, "1234");
            store.VillageFade = 40;
            Assert.Equal(40, EzProtec.Core.ChatStore.Open(dir, "1234").VillageFade);
            Assert.Null(store.LoadVillage());
            store.SaveVillage(world.Save());
            Assert.Equal(world.Save(), EzProtec.Core.ChatStore.Open(dir, "1234").LoadVillage());
            var path = Path.Combine(dir, "vila.dat");
            Assert.Equal(-1, File.ReadAllBytes(path).AsSpan().IndexOf("Jogador"u8));

            File.WriteAllBytes(path, [1, 2, 3]);
            Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => store.LoadVillage());
            store.SetVillageAside();
            Assert.Null(store.LoadVillage());
            EzProtec.Core.Vault.Erase(dir);
            Assert.Empty(Directory.GetFiles(dir, "vila*"));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---------- Animais ----------

    /// <summary>Um cercado em campo aberto perto da vila, com árvores ou não, já com as cercas prontas se <paramref name="built"/>.</summary>
    private static (int X, int Y) MakePen(World world, bool built = true)
    {
        var p = world.Players[0];
        for (var ring = 4; ring < 40; ring++)
            for (var y = p.SpotY - ring; y <= p.SpotY + ring; y++)
                for (var x = p.SpotX - ring; x <= p.SpotX + ring; x++)
                {
                    if (!Enumerable.Range(0, 64).All(i => i % 8 + x is var tx && i / 8 + y is var ty && World.Inside(tx, ty) && world.GroundAt(tx, ty) <= Ground.Fertile && world.BuildingAt(tx, ty) is null
                        && world.NodeAt(tx, ty) is NodeKind.None or NodeKind.Tree or NodeKind.Berry && !world.IsBareFruitTree(tx, ty) && (Math.Abs(tx - x - 3) > 1 || Math.Abs(ty - y - 3) > 1 || world.CanWalk(tx, ty)))) continue;
                    p.Stock[1] += 40;
                    Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: x, Y: y, Arg: (int)ZoneKind.Pen, X2: x + 7, Y2: y + 7)));
                    Assert.Equal(28, p.Planned.Count);
                    Assert.Equal(36, p.Zones[(int)ZoneKind.Pasture].Count);
                    for (var i = 0; built && p.Planned.Count > 0 && i < 6000; i++) world.Tick();
                    if (built) { Assert.Empty(p.Planned); Assert.True(p.Pen >= 0); }
                    return (x + 3, y + 3);
                }
        throw new InvalidOperationException("sem campo aberto");
    }

    [Theory, InlineData(AnimalKind.Chicken), InlineData(AnimalKind.Cow), InlineData(AnimalKind.Sheep), InlineData(AnimalKind.Goat)]
    public void Animal_selvagem_e_atraido_com_comida_e_levado_pela_corda_ao_cercado(AnimalKind kind)
    {
        var world = Start();
        var (x, y) = MakePen(world);
        var p = world.Players[0];
        p.Stock[0] = 500;
        var animal = world.Put(kind, p.SpotX + 4, p.SpotY + 4);
        Assert.False(world.IsPenned(animal.X, animal.Y));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: animal.X - 1, Y: animal.Y - 1, Arg: (int)ZoneKind.Capture, X2: animal.X + 1, Y2: animal.Y + 1)));
        var led = false;
        for (var i = 0; i < 6000 && !(animal.Owner == 0 && animal.LedBy == 0); i++) { world.Tick(); led |= animal.LedBy != 0; }
        Run(world, 100);
        Assert.True(led && world.IsPenned(animal.X, animal.Y));
        Assert.Equal(AnimalTask.None, animal.Task);
        Assert.InRange(p.Stock[0], 0, 500 - animal.Spec.Price);
        for (var i = 0; i < 3000; i++) { world.Tick(); Assert.True(world.IsPenned(animal.X, animal.Y)); }
        Assert.Equal(0, animal.Owner);
        Assert.InRange(animal.X, x - 3, x + 4);
        Assert.InRange(animal.Y, y - 3, y + 4);
    }

    [Fact]
    public void Sem_cercado_fechado_ninguem_captura_e_o_animal_foge()
    {
        var world = Start();
        var p = world.Players[0];
        var wild = world.Put(AnimalKind.Cow, p.SpotX + 3, p.SpotY + 4);
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Animal, Ids(world), X: (int)AnimalTask.Capture, Arg: wild.Id)));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Animal, X: (int)AnimalTask.Capture, Arg: wild.Id)));
        Assert.Contains(world.Notices, n => n.Text.Contains("cercado"));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Animal, X: (int)AnimalTask.None, Arg: wild.Id)));
        var (x, y) = MakePen(world);
        var hen = world.Put(AnimalKind.Chicken, x, y, 0);
        Run(world, 200);
        Assert.Equal(0, hen.Owner);
        // Tirar um lado da cerca abre o cercado; as marcas e o pasto continuam.
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: x - 3, Y: y - 3, Arg: 0, X2: x + 4, Y2: y - 3)));
        Assert.Equal(20, p.Fences.Count);
        // Do lado de fora pode haver mata fechada segurando: abre os outros lados também.
        foreach (var (x1, y1, x2, y2) in ((int, int, int, int)[])[(-3, 4, 4, 4), (-3, -3, -3, 4), (4, -3, 4, 4)])
            if (p.Pen >= 0) Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: x + x1, Y: y + y1, Arg: 0, X2: x + x2, Y2: y + y2)));
        Assert.Equal(-1, p.Pen);
        Run(world, 1500);
        Assert.Equal(-1, hen.Owner);
        Assert.Contains(world.Notices, n => n.Text.Contains("fugiu"));
    }

    [Fact]
    public void Cerca_segura_os_animais_mas_nao_as_pessoas()
    {
        var world = Start();
        var (x, y) = MakePen(world);
        Assert.False(world.CanGraze(x - 3, y));
        Assert.True(world.CanWalk(x - 3, y));
        var u = world.Units[0];
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], x, y));
        for (var i = 0; i < 600 && (u.X, u.Y) != (x, y); i++) world.Tick();
        Assert.Equal((x, y), (u.X, u.Y));
        Assert.False(world.CanPlace(0, BuildingKind.Hut, x - 3, y));
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Zone, X: x, Y: y, Arg: (int)ZoneKind.Pen, X2: x + 1, Y2: y + 1)));
        world.Players[0].Stock[1] = 0;
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Zone, X: x, Y: y, Arg: (int)ZoneKind.Fence, X2: x + 1, Y2: y)));
        // O planejado e apagado devolve a madeira.
        world.Players[0].Stock[1] = 5;
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: x, Y: y, Arg: (int)ZoneKind.Fence, X2: x + 1, Y2: y)));
        Assert.Equal(3, world.Players[0].Stock[1]);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: x, Y: y, Arg: 0, X2: x + 1, Y2: y)));
        Assert.Equal(5, world.Players[0].Stock[1]);
    }

    [Theory, InlineData(AnimalKind.Chicken, Resource.Food), InlineData(AnimalKind.Cow, Resource.Food), InlineData(AnimalKind.Sheep, Resource.Hide), InlineData(AnimalKind.Goat, Resource.Food)]
    public void Cada_animal_do_cercado_da_o_seu_recurso(AnimalKind kind, Resource gives)
    {
        var world = Start();
        var (x, y) = MakePen(world);
        var animal = world.Put(kind, x, y, 0);
        var p = world.Players[0];
        Run(world, 100);
        Assert.Equal(kind == AnimalKind.Goat ? 1 : 0, p.Goats);
        for (var i = 0; i < 4 * animal.Spec.Every && !world.Units.Exists(u => u.Amount > 0 && u.Carrying == gives); i++) world.Tick();
        var arrived = false;
        for (var i = 0; i < 400; i++) { var before = p.Stock[(int)gives]; world.Tick(); arrived |= p.Stock[(int)gives] > before; }
        Assert.True(arrived);
    }

    [Fact]
    public void Rebanho_cresce_ate_onde_o_pasto_alimenta()
    {
        var world = Start();
        var (x, y) = MakePen(world);
        for (var i = 0; i < 2; i++) world.Put(AnimalKind.Chicken, x + i, y, 0);
        Run(world, 40_000);
        var hens = world.Animals.Where(a => a.Owner == 0).ToArray();
        output.WriteLine($"{hens.Length} galinhas, pasto {world.Players[0].Fed}%");
        Assert.InRange(hens.Length, 10, 41);
        Assert.True(world.Players[0].Fed < 100);
    }

    [Fact]
    public void Caca_da_carne_e_couro_e_crianca_nao_caca()
    {
        var world = Start();
        var p = world.Players[0];
        var cow = world.Put(AnimalKind.Cow, p.SpotX + 3, p.SpotY + 4);
        Array.Clear(p.Stock);
        world.Units[0].Growth = 100_000;
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Animal, [world.Units[0].Id], X: (int)AnimalTask.Hunt, Arg: cow.Id)));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Animal, X: (int)AnimalTask.Hunt, Arg: cow.Id)));
        for (var i = 0; i < 6000 && world.Animals.Contains(cow); i++) { world.Tick(); Assert.NotEqual(Order.Hunt, world.Units[0].Order); }
        Run(world, 300);
        Assert.Equal(cow.Spec.Hide, p.Stock[(int)Resource.Hide]);
        Assert.InRange(p.Stock[0], cow.Spec.Meat - 30, cow.Spec.Meat); // comeram um pouco
    }

    [Fact]
    public void Bandos_variam_e_nunca_enchem_o_mapa()
    {
        HashSet<string> mixes = [];
        for (uint seed = 0; seed < 8; seed++)
        {
            var world = Start(seed);
            world.Tick();
            Assert.InRange(world.Animals.Count, 8, 40);
            mixes.Add(string.Join(",", world.Animals.GroupBy(a => a.Kind).OrderBy(g => g.Key).Select(g => g.Key + "" + g.Count())));
            var before = world.Animals.Select(a => (a.X, a.Y)).ToArray();
            var most = 0;
            for (var i = 0; i < 20_000; i++)
            {
                world.Tick();
                most = Math.Max(most, world.Animals.Count);
                if (i % 50 == 0) Assert.All(world.Animals, a => Assert.True(world.CanGraze(a.X, a.Y)));
            }
            Assert.InRange(most, 8, 45);
            Assert.NotEqual(before, world.Animals.Select(a => (a.X, a.Y)).Take(before.Length));
        }
        Assert.True(mixes.Count > 5);
    }

    [Fact]
    public void Crianca_nasce_em_casa_e_cresce_gostando_do_que_fez()
    {
        var world = Start();
        var p = world.Players[0];
        Place(world, BuildingKind.Hut, Ids(world));
        Run(world, 700);
        for (var i = 0; i < 4; i++) { p.Stock[0] = 500; world.Apply(0, new RtsCommand(CommandKind.Train, Arg: world.CenterOf(0)!.Id)); Run(world, 130); }
        for (var i = 0; i < 4000 && !world.Units.Exists(u => u.Child); i++) { p.Stock[0] = 500; world.Tick(); }
        var child = world.Units.Single(u => u.Child);
        Assert.Equal(0, child.Interests);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Work, [child.Id], Arg: (int)NodeKind.Tree)));
        for (var i = 0; i < Rules.ChildTicks; i++) { p.Stock[0] = 500; world.Tick(); }
        Assert.False(child.Child);
        Assert.True(child.InterestIn(Duty.Chop) > 0);
        Assert.Contains(world.Notices, n => n.Text.Contains("cresceu") && n.Text.Contains("cortar"));
    }

    [Fact]
    public void Cercado_animais_e_criancas_continuam_depois_de_salvar()
    {
        var world = Start();
        var (x, y) = MakePen(world);
        world.Put(AnimalKind.Goat, x, y, 0);
        var sheep = world.Put(AnimalKind.Sheep, world.Players[0].SpotX + 4, world.Players[0].SpotY + 4);
        world.Players[0].Stock[0] = 500;
        world.Units[1].Growth = 900;
        world.Apply(0, new RtsCommand(CommandKind.Animal, X: (int)AnimalTask.Capture, Arg: sheep.Id));
        for (var i = 0; i < 3000 && sheep.LedBy == 0; i++) world.Tick();
        Assert.NotEqual(0, sheep.LedBy);
        var copy = World.Load(world.Save());
        Assert.Equal(world.Save(), copy.Save());
        Assert.Equal(world.Players[0].Pen, copy.Players[0].Pen);
        Run(copy, 1200);
        Assert.False(copy.Units[1].Child);
        Assert.Equal(2, copy.Animals.Count(a => a.Owner == 0 && copy.IsPenned(a.X, a.Y)));
    }

    [Fact]
    public void Cada_regiao_do_mundo_sai_da_mesma_seed_e_as_pessoas_levam_o_rosto()
    {
        Assert.Equal(7u, new World(7).Seed);
        World near = new(7, 3, -2), again = new(7, 3, -2), other = new(7, -2, 3);
        Assert.Equal(near.Seed, again.Seed);
        Assert.Equal(4, new[] { 7u, near.Seed, other.Seed, new World(8, 3, -2).Seed }.Distinct().Count());
        near.Join("p0", "Jogador 0");
        Run(near, 50);
        var copy = World.Load(near.Save());
        Assert.Equal((7u, 3, -2, near.Seed), (copy.Realm, copy.RegionX, copy.RegionY, copy.Seed));
        Assert.Equal(near.Units.Select(near.PersonOf), copy.Units.Select(other.PersonOf)); // iguais mesmo vistas de outra região
    }

    /// <summary>Gravada antes dos animais, estudando e com uma área de cultivo.</summary>
    private const string VillageWithoutAnimals = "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";

    [Fact]
    public void Vila_sem_animais_abre_e_eles_aparecem()
    {
        var world = World.Load(Convert.FromBase64String(VillageWithoutAnimals));
        var p = world.Players[0];
        Assert.True(p.Knows(Tech.Sowing) && !p.Knows(Tech.Ropes) && p.Research == Tech.Rods);
        Assert.Equal(119, p.Zones[(int)ZoneKind.Grow].Count);
        Assert.All(world.Units, u => Assert.Equal((1, 2, 2, 3), (u.PriorityOf(Duty.Chop), u.PriorityOf(Duty.Animals), u.PriorityOf(Duty.Hunt), u.PriorityOf(Duty.Build))));
        Assert.Contains(world.Units, u => u.SkillIn(Duty.Study) > 0);
        Assert.Empty(world.Animals);
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        Run(world, 200);
        Assert.NotEmpty(world.Animals);
    }

    // ---------- Água ----------

    /// <summary>Um cais pronto no lugar mais perto da vila, com o primeiro barco na água.</summary>
    private static Building MakeDock(World world)
    {
        var p = world.Players[0];
        world.Learn(0, Tech.Boats);
        for (var ring = 3; ring < 90; ring++)
            for (var y = p.SpotY - ring; y <= p.SpotY + ring; y++)
                for (var x = p.SpotX - ring; x <= p.SpotX + ring; x++)
                {
                    if (Math.Max(Math.Abs(x - p.SpotX), Math.Abs(y - p.SpotY)) != ring || !world.CanPlace(0, BuildingKind.Dock, x, y)) continue;
                    p.Stock[1] = 500;
                    Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Place, Ids(world), x, y, (int)BuildingKind.Dock)));
                    var dock = world.BuildingAt(x, y)!;
                    for (var i = 0; i < 3000 && !dock.Done; i++) world.Tick();
                    Assert.True(dock.Done);
                    Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: dock.Id)));
                    Run(world, Rules.TrainTicks + 5);
                    Assert.Single(world.Boats);
                    return dock;
                }
        throw new InvalidOperationException("sem margem");
    }

    [Fact]
    public void Cais_so_na_margem_com_pesquisa_e_ate_tres_barcos()
    {
        var world = Start();
        var p = world.Players[0];
        p.Stock[1] = 1000;
        for (var i = 0; i < World.Size * World.Size; i++) Assert.False(world.CanPlace(0, BuildingKind.Dock, i % World.Size, i / World.Size));
        var dock = MakeDock(world);
        p.Stock[1] = 1000;
        for (var i = 0; i < 2; i++) Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: dock.Id)));
        Assert.Equal(1000 - 2 * Rules.BoatCost[1], p.Stock[1]);
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: dock.Id)));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.CancelTrain, Arg: dock.Id)));
        Assert.Equal(1000 - Rules.BoatCost[1], p.Stock[1]);
        Run(world, 300);
        Assert.Equal(2, world.Boats.Count);
        Assert.All(world.Boats, b => Assert.True(world.GroundAt(b.X, b.Y) >= Ground.Shallow));
        Assert.Equal(2, world.Boats.Select(b => (b.X, b.Y)).Distinct().Count());
    }

    [Fact]
    public void Quem_esta_livre_pesca_de_barco_no_fundo_e_entrega_no_cais()
    {
        var world = Start();
        var dock = MakeDock(world);
        var p = world.Players[0];
        var boat = world.Boats[0];
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: Math.Max(0, boat.X - 18), Y: Math.Max(0, boat.Y - 18), Arg: (int)ZoneKind.Fish, X2: Math.Min(World.Size - 1, boat.X + 18), Y2: Math.Min(World.Size - 1, boat.Y + 18))));
        world.Apply(0, new RtsCommand(CommandKind.Release, Ids(world)));
        bool deep = false, delivered = false;
        for (var i = 0; i < 6000; i++)
        {
            var food = p.Stock[0];
            var sailors = world.Units.Where(u => u.Boat != 0).Select(u => (u, u.Amount)).ToArray();
            world.Tick();
            foreach (var (u, amount) in sailors)
            {
                if (u.Boat != 0) Assert.True((u.X, u.Y) == (boat.X, boat.Y) && world.GroundAt(u.X, u.Y) >= Ground.Shallow && boat.Captain == u.Id);
                deep |= u.Working && u.Boat != 0 && Enumerable.Range(0, 9).All(k => !world.CanWalk(u.X + k % 3 - 1, u.Y + k / 3 - 1));
                delivered |= u.Boat != 0 && amount >= 20 && u.Amount == 0 && p.Stock[0] >= food + 15;
            }
        }
        Assert.True(deep && delivered, $"fundo {deep}, entregou {delivered}");
        // Sem ter mais o que pescar, volta à terra.
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: 0, Y: 0, Arg: 0, X2: World.Size - 1, Y2: World.Size - 1)));
        Run(world, 1500);
        Assert.All(world.Units, u => Assert.Equal(0, u.Boat));
        Assert.Equal(0, boat.Captain);
    }

    [Fact]
    public void Barco_atravessa_a_agua_e_deixa_a_pessoa_do_outro_lado()
    {
        var world = Start();
        MakeDock(world);
        var boat = world.Boats[0];
        var u = world.Units[0];
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], boat.X, boat.Y)));
        for (var i = 0; i < 1500 && u.Boat == 0; i++) world.Tick();
        Assert.Equal(boat.Id, u.Boat);
        Run(world, 200);
        Assert.Equal(boat.Id, u.Boat); // espera ordens
        // A margem mais distante deste lago.
        var goal = (from y in Enumerable.Range(0, World.Size) from x in Enumerable.Range(0, World.Size)
                    where world.CanWalk(x, y) && Math.Abs(x - boat.X) + Math.Abs(y - boat.Y) is > 12 and < 40 && world.Inland(x, y, boat) orderby -Math.Abs(x - boat.X) - Math.Abs(y - boat.Y) select (x, y)).First();
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], goal.x, goal.y)));
        var copy = World.Load(world.Save()); // salvar com alguém embarcado
        Assert.Equal(world.Save(), copy.Save());
        for (var i = 0; i < 3000 && (u.X, u.Y) != goal; i++) world.Tick();
        Assert.Equal((goal, 0, 0), ((u.X, u.Y), u.Boat, boat.Captain));
        Assert.InRange(Math.Max(Math.Abs(boat.X - goal.x), Math.Abs(boat.Y - goal.y)), 0, 3);
    }

    [Fact]
    public void Ponte_atravessa_a_agua_so_para_pessoas()
    {
        var world = Start();
        var p = world.Players[0];
        // O trecho reto de água mais perto da vila, com terra dos dois lados.
        var (x, y, length) = (from cy in Enumerable.Range(p.SpotY - 40, 80) from cx in Enumerable.Range(p.SpotX - 40, 80)
                              where World.Inside(cx, cy) && World.Inside(cx + 12, cy) && world.CanWalk(cx, cy) && world.GroundAt(cx + 1, cy) >= Ground.Shallow
                              let wide = Enumerable.Range(1, 11).TakeWhile(i => world.GroundAt(cx + i, cy) >= Ground.Shallow).Count()
                              where wide is > 1 and < 9 && world.CanWalk(cx + wide + 1, cy)
                              orderby Math.Abs(cx - p.SpotX) + Math.Abs(cy - p.SpotY) select (cx, cy, wide)).First();
        var command = new RtsCommand(CommandKind.Zone, X: x + 1, Y: y, Arg: (int)ZoneKind.Bridge, X2: x + length, Y2: y);
        p.Stock[1] = 100;
        Assert.NotNull(world.Apply(0, command));
        world.Learn(0, Tech.Bridges);
        p.Stock[1] = 1;
        Assert.NotNull(world.Apply(0, command));
        Assert.NotNull(world.Apply(0, command with { X = p.SpotX, Y = p.SpotY + 3, X2 = p.SpotX, Y2 = p.SpotY + 3 }));
        p.Stock[1] = 100;
        Assert.Null(world.Apply(0, command));
        Assert.Equal(100 - length * Rules.BridgeWood, p.Stock[1]);
        Assert.False(world.CanGraze(x + 1, y));
        for (var i = 0; i < 4000 && p.Planned.Count > 0; i++) world.Tick();
        Assert.Empty(p.Planned);
        for (var i = 1; i <= length; i++) Assert.True(world.CanWalk(x + i, y) && !world.CanGraze(x + i, y) && world.BridgeAt(x + i, y) == 2);
        // Com alguém em cima, não some.
        var u = world.Units[0];
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], x + 1, y));
        for (var i = 0; i < 2000 && (u.X, u.Y) != (x + 1, y); i++) world.Tick();
        Assert.Equal((x + 1, y), (u.X, u.Y));
        world.Apply(0, new RtsCommand(CommandKind.Stop, [u.Id]));
        var erase = command with { Arg = 0 };
        Assert.Null(world.Apply(0, erase));
        Assert.Equal(2, world.BridgeAt(x + 1, y));
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        world.Apply(0, new RtsCommand(CommandKind.Order, Ids(world), p.SpotX, p.SpotY + 3));
        Run(world, 1500);
        Assert.Null(world.Apply(0, erase));
        Assert.Equal(0, world.BridgeAt(x + 1, y));
    }

    /// <summary>Gravada antes dos barcos, com cercado, animais e uma pesquisa em curso.</summary>
    private const string VillageWithoutBoats = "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";

    [Fact]
    public void Vila_sem_barcos_abre_com_cercado_e_animais()
    {
        var world = World.Load(Convert.FromBase64String(VillageWithoutBoats));
        var p = world.Players[0];
        Assert.True(p.Knows(Tech.Ropes) && !p.Knows(Tech.Boats) && p.Research == Tech.Bows);
        Assert.Equal((26, 24, 3), (p.Fences.Count, world.Animals.Count, world.Units.Count));
        Assert.Empty(world.Boats);
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        Run(world, 500);
    }

    // ---------- Trajeto ----------

    [Fact]
    public void Trajeto_termina_no_destino_e_a_coleta_mostra_os_proximos_do_mesmo_tipo()
    {
        var world = Start();
        var p = world.Players[0];
        var u = world.Units[0];
        List<int> route = [];
        HashSet<int> harvest = [];
        world.RouteOf(u, route);
        Assert.Empty(route);

        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], p.SpotX, p.SpotY + 5));
        var goal = u.Target;
        world.RouteOf(u, route);
        Assert.Equal([goal], route); // antes de achar o caminho, já se sabe aonde vai
        for (var i = 0; i < 200 && u.Order == Order.Move; i++)
        {
            world.Tick();
            world.RouteOf(u, route);
            if (u.Order == Order.Move && u.Tile != goal) Assert.Equal(goal, route[^1]);
            var at = u.Tile;
            foreach (var tile in route) { Assert.InRange(Math.Max(Math.Abs(tile % World.Size - at % World.Size), Math.Abs(tile / World.Size - at / World.Size)), 0, 1); at = tile; }
        }
        Assert.Equal(goal, u.Tile);
        world.HarvestOf(u, harvest);
        Assert.Empty(harvest);

        var node = Enumerable.Range(0, World.Size * World.Size).Where(t => world.NodeAt(t % World.Size, t / World.Size) == NodeKind.Berry && world.Units.All(o => o.Tile != t))
            .MinBy(t => PathFinder.Distance(t % World.Size - u.X, t / World.Size - u.Y));
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], node % World.Size, node / World.Size));
        var before = world.Save();
        world.HarvestOf(u, harvest);
        world.RouteOf(u, route);
        Assert.Equal(before, world.Save()); // olhar não muda nada
        Assert.Equal(node, route[^1]);
        Assert.Contains(node, harvest);
        Assert.InRange(harvest.Count, 2, 8);
        Assert.All(harvest, t => Assert.Equal(NodeKind.Berry, Rules.Job(world.NodeAt(t % World.Size, t / World.Size))));
        for (var i = 0; i < 1500 && !u.Returning; i++) world.Tick();
        Assert.True(u.Returning);
        harvest.Clear();
        world.HarvestOf(u, harvest);
        Assert.NotEmpty(harvest); // levando para a vila, ainda vai voltar a eles
    }

    [Fact]
    public void Na_agua_rasa_se_anda_a_um_terco_da_velocidade_e_na_funda_nao()
    {
        var world = Start();
        var p = world.Players[0];
        var u = world.Units[0];
        // Duas casas de água rasa em linha, perto da vila.
        var (x, y) = (from cy in Enumerable.Range(p.SpotY - 30, 60) from cx in Enumerable.Range(p.SpotX - 30, 60)
                      where World.Inside(cx, cy) && World.Inside(cx + 1, cy) && world.GroundAt(cx, cy) == Ground.Shallow && world.GroundAt(cx + 1, cy) == Ground.Shallow && world.NodeAt(cx, cy) == NodeKind.None && world.NodeAt(cx + 1, cy) == NodeKind.None
                      orderby Math.Abs(cx - p.SpotX) + Math.Abs(cy - p.SpotY) select (cx, cy)).First();
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], x, y));
        for (var i = 0; i < 1500 && u.Order == Order.Move; i++) world.Tick();
        Assert.Equal((x, y), (u.X, u.Y));
        Assert.True(world.IsWading(u) && !world.CanGraze(x, y));
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], x + 1, y));
        for (var i = 0; i < 40 && u.X == x; i++) world.Tick();
        Assert.Equal((x + 1, 3 * Rules.StraightStep), (u.X, u.StepLength));
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        for (var tile = 0; tile < World.Size * World.Size; tile++)
            if (world.GroundAt(tile % World.Size, tile / World.Size) == Ground.Deep) Assert.False(world.CanWalk(tile % World.Size, tile / World.Size));
    }

    [Fact]
    public void Vaus_sao_poucos_e_nunca_uma_faixa_inteira()
    {
        for (uint seed = 1; seed <= 12; seed++)
        {
            var world = new World(seed);
            int fords = 0, water = 0;
            for (var tile = 0; tile < World.Size * World.Size; tile++)
            {
                var ground = world.GroundAt(tile % World.Size, tile / World.Size);
                if (ground == Ground.Ford) fords++; else if (ground > Ground.Ford) water++;
            }
            Assert.InRange(fords, 0, water / 40);
        }
    }
}
