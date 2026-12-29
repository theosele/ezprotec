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
        if (world.Buildings.Exists(b => b.Owner == player && !b.Done)) return;
        int[] builders = [.. mine.Where(u => u.Order != Order.Farm).Take(2).Select(u => u.Id)];
        if (p.Units >= p.Room - 1) Place(world, BuildingKind.Hut, builders, player);
        else if (p.Era == 0 && p.Units >= Rules.AdvanceUnits) world.Apply(player, new RtsCommand(CommandKind.Advance));
        else if (p.Era == 1)
            foreach (var kind in (BuildingKind[])[BuildingKind.Farm, BuildingKind.House, BuildingKind.Workshop])
                if (!world.Buildings.Exists(b => b.Owner == player && b.Kind == kind)) { Place(world, kind, builders, player); break; }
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
        foreach (var kind in (BuildingKind[])[BuildingKind.Hut, BuildingKind.Farm, BuildingKind.House, BuildingKind.Workshop])
            Assert.True(world.Buildings.Exists(b => b.Kind == kind && b.Done), $"Faltou {kind}; estoque {string.Join(",", p.Stock)}, {p.Units}/{p.Room}");
        Assert.True(p.Workshop);
        Assert.InRange(p.Units, Rules.AdvanceUnits, p.Room);
        Assert.Contains(world.Units, u => u.Order == Order.Farm);
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Advance)));
        Assert.DoesNotContain(world.Units, u => u.Order == Order.Idle); // ninguém preso entre as construções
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
                    // Mato e pedra se abrem trabalhando; água, não.
                    if (!World.Inside(x, y) || seen[x, y] || world.GroundAt(x, y) >= Ground.Shallow) continue;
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
        Assert.True(world.Units.Count > Rules.MineWorkers);
        world.Apply(0, new RtsCommand(CommandKind.Order, Ids(world), mine.X, mine.Y));
        Assert.Equal(Rules.MineWorkers, world.WorkersOf(mine));
        var (stone, metal) = (p.Stock[2], p.Stock[3]);
        Run(world, 4000);
        Assert.True(p.Stock[2] > stone && p.Stock[3] > metal, string.Join(",", p.Stock));
        Assert.Equal(Rules.MineWorkers, world.WorkersOf(mine));
        var copy = World.Load(world.Save());
        Assert.Equal(Rules.MineWorkers, copy.WorkersOf(copy.FindBuilding(mine.Id)!));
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

    [Fact]
    public void Solo_fertil_rende_mais()
    {
        Assert.True(Rules.FarmTicks(false, 150) < Rules.FarmTicks(false, 100) && Rules.FarmTicks(false, 100) < Rules.FarmTicks(false, 50));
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
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Advance)));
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
        for (var i = 0; i < good.Length; i += 7) Assert.Throws<InvalidDataException>(() => World.Load(good[..i]));
        var random = new Random(5);
        for (var i = 0; i < 600; i++)
        {
            var bad = (byte[])good.Clone();
            for (var n = random.Next(1, 4); n > 0; n--) bad[random.Next(bad.Length)] = (byte)random.Next(256);
            World loaded;
            try { loaded = World.Load(bad); }
            catch (InvalidDataException) { continue; }
            Run(loaded, 30); // valores estranhos mas aceitos não podem derrubar a simulação
        }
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
}
