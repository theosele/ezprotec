using EzProtec.Core.Rts;
using Xunit;
using Xunit.Abstractions;

namespace EzProtec.Tests;

/// <summary>Sangue, noite, tempo livre, acontecimentos e fila de pesquisa.</summary>
public class LivingTests(ITestOutputHelper output)
{
    private static World Start(uint seed = 7, bool lively = true)
    {
        var world = new World(seed, level: Difficulty.Easy) { SpareSpace = 1_000_000, Lively = lively };
        world.Join("p0", "Ana");
        world.Tick();
        world.Animals.Clear();
        return world;
    }

    private static void Run(World world, int ticks, bool feed = true)
    {
        for (var i = 0; i < ticks; i++) { if (feed) world.Players[0].Stock[0] = 500; world.Tick(); }
    }

    private static Building Build(World world, BuildingKind kind)
    {
        var p = world.Players[0];
        for (var i = 0; i < p.Stock.Length; i++) p.Stock[i] = 1000;
        var had = world.Buildings.Count;
        for (var ring = 4; world.Buildings.Count == had && ring < 20; ring++)
            for (var x = -ring; x <= ring && world.Buildings.Count == had; x++)
                foreach (var y in (int[])[-ring, ring])
                    if (world.Buildings.Count == had) world.Apply(0, new RtsCommand(CommandKind.Place, [.. world.Units.Select(u => u.Id)], p.SpotX + x, p.SpotY + y, (int)kind));
        var b = world.Buildings[^1];
        Assert.Equal(kind, b.Kind);
        for (var i = 0; i < 3000 && !b.Done; i++) { p.Stock[0] = 500; world.Tick(); }
        Assert.True(b.Done);
        return b;
    }

    [Fact]
    public void Ferida_grave_e_tratada_e_sozinha_a_pessoa_se_cuida()
    {
        foreach (var alone in (bool[])[false, true])
        {
            var world = Start(lively: false);
            if (alone) world.Units.RemoveRange(1, world.Units.Count - 1);
            var u = world.Units[0];
            u.Bleed = Unit.Gush;
            Run(world, 400);
            Assert.Contains(u, world.Units);
            Assert.Equal(0, u.Bleed);
        }
    }

    [Fact]
    public void Sangue_some_na_natureza_e_na_vila_alguem_limpa()
    {
        var world = Start();
        var u = world.Units[0];
        u.Bleed = Unit.Gush;
        for (var i = 0; i < 60 && !world.HasBlood; i++) world.Tick();
        Assert.True(world.HasBlood);
        World.Load(world.Save());
        Run(world, 2500);
        Assert.False(world.HasBlood);
    }

    [Fact]
    public void A_noite_escurece_e_a_tocha_ilumina()
    {
        var world = Start();
        var torch = Build(world, BuildingKind.Torch);
        Assert.False(world.IsNight);
        while (!world.IsNight) Run(world, 10);
        Run(world, 300);
        Assert.Equal(100, world.Darkness);
        Assert.False(world.IsDark(torch.X + 3, torch.Y));
        Assert.True(world.IsDark(1, 1) || world.IsDark(World.Size - 2, World.Size - 2));
        while (world.IsNight) Run(world, 10);
        Assert.Equal(2, world.Day);
    }

    [Fact]
    public void Quem_esta_a_toa_procura_o_que_fazer()
    {
        var world = Start();
        world.Players[0].Stock[1] = 0;
        int busy = 0, all = 0;
        for (var i = 0; i < 3000; i++)
        {
            world.Tick();
            if (i > 200) foreach (var u in world.Units) { all++; if (!u.Loafing) busy++; }
        }
        output.WriteLine($"Ocupados {busy * 100 / all}% do tempo");
        Assert.True(busy * 100 / all >= 70);
    }

    [Fact]
    public void Sem_nada_a_fazer_passeia_ou_entra_em_casa_e_sai_quando_mandado()
    {
        var world = Start();
        var hut = Build(world, BuildingKind.Hut);
        var p = world.Players[0];
        var (strolled, inside) = (false, false);
        for (var i = 0; i < 6000 && !(strolled && inside); i++)
        {
            for (var r = 0; r < p.Stock.Length; r++) p.Stock[r] = p.Space;
            world.Tick();
            strolled |= world.Units.Exists(u => u.Order == Order.Stroll);
            inside |= world.InsideOf(hut).Count > 0;
        }
        Assert.True(strolled && inside);
        var guest = world.InsideOf(hut)[0];
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Order, [guest.Id], p.SpotX, p.SpotY + 4)));
        Assert.False(guest.Inside);
    }

    [Fact]
    public void Cabana_tambem_cria_colono()
    {
        var world = Start();
        var hut = Build(world, BuildingKind.Hut);
        var before = world.Units.Count;
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: hut.Id)));
        Run(world, 400);
        Assert.Equal(before + 1, world.Units.Count);
    }

    [Fact]
    public void Pesquisa_distante_poe_as_que_faltam_na_fila_a_mais_adiantada_primeiro()
    {
        var world = Start(lively: false);
        var p = world.Players[0];
        p.Progress[(int)Tech.Sowing] = 1000;
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)Tech.Village)));
        Assert.Equal(Tech.Sowing, p.Research);
        Assert.Equal(3, p.Plan.Count);
        world.Learn(0, Tech.Sowing);
        Run(world, 60);
        Assert.Contains(p.Research, new Tech?[] { Tech.Axes, Tech.Baskets });
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        world.Learn(0, Tech.Axes);
        world.Learn(0, Tech.Baskets);
        Run(world, 60);
        Assert.Null(p.Research); // poucos colonos para o salto de era: espera
        Assert.Equal([Tech.Village], p.Plan);
    }

    [Theory, InlineData(Replant.Always), InlineData(Replant.WhenEmpty), InlineData(Replant.Never)]
    public void Area_de_derrubada_replanta_como_foi_pedido(Replant how)
    {
        var world = Start(lively: false);
        var p = world.Players[0];
        var (x, y) = (from ty in Enumerable.Range(3, World.Size - 6) from tx in Enumerable.Range(3, World.Size - 6)
                      where world.NodeAt(tx, ty) == NodeKind.Tree && world.CanGraze(tx, ty + 1)
                      orderby PathFinder.Distance(tx - p.SpotX, ty - p.SpotY), ty, tx select (tx, ty)).First();
        world.Apply(0, new RtsCommand(CommandKind.Zone, X: x - 2, Y: y - 2, Arg: (int)ZoneKind.Chop, X2: x + 2, Y2: y + 2, Level: AreaLevel.Exclusive, Replant: how));
        var area = world.AreaAt(x, y)!;
        Assert.Equal(how, area.Replant);
        world.Apply(0, new RtsCommand(CommandKind.Employ, [.. world.Units.Select(u => u.Id)], X: 1, Arg: (int)Duty.Chop));
        var marked = false;
        for (var i = 0; i < 6000; i++)
        {
            p.Stock[0] = 500;
            world.Tick();
            for (var t = 0; t < 25; t++) marked |= world.TreeMarkAt(x - 2 + t % 5, y - 2 + t / 5) == 2;
        }
        Assert.Equal(how != Replant.Never, marked);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Replant, X: (int)Replant.Never, Arg: area.Id)));
        Assert.Equal(Replant.Never, area.Replant);
    }

    [Fact]
    public void Maluco_da_clava_avisa_chega_e_a_vila_da_conta()
    {
        var won = 0;
        for (uint seed = 0; seed < 8; seed++)
        {
            var world = Start(seed);
            Assert.True(world.Raid(0, AnimalKind.Madman, 1));
            Assert.Contains(world.Notices, n => n.Text.Contains("clava"));
            Assert.Contains(world.Alerts(0), a => a.Text.Contains("clava"));
            World.Load(world.Save());
            Run(world, 4500);
            if (world.Units.Count > 0) won++;
            Assert.DoesNotContain(world.Animals, a => a is { Human: true, Dead: false });
        }
        output.WriteLine($"{won} de 8 vilas sobreviveram");
        Assert.True(won >= 7);
    }

    [Fact]
    public void Viajante_e_recebido_ou_recusado()
    {
        var world = Start();
        world.Visit(0);
        Assert.Contains(world.Alerts(0), a => a.Tile == Alert.Guest);
        var copy = World.Load(world.Save());
        Assert.Null(copy.Apply(0, new RtsCommand(CommandKind.Welcome, X: -1)));
        Assert.Null(copy.Players[0].Guest);
        Assert.NotNull(copy.Apply(0, new RtsCommand(CommandKind.Welcome, X: 1)));
        var before = world.Units.Count;
        Build(world, BuildingKind.Hut);
        world.Visit(0);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Welcome, X: 1)));
        Assert.True(world.Units.Count > before);
    }

    [Fact]
    public void Objetivos_andam_um_por_vez_e_dao_para_pular()
    {
        var world = Start();
        var p = world.Players[0];
        Assert.Equal(0, p.Goal);
        world.Apply(0, new RtsCommand(CommandKind.Employ, [world.Units[0].Id], X: 1, Arg: (int)Duty.Chop));
        Run(world, 60);
        Assert.Equal(1, p.Goal);
        world.Apply(0, new RtsCommand(CommandKind.SkipGoals));
        Assert.True(p.Goal >= Goals.Count);
    }

    [Fact]
    public void Dias_inteiros_com_tudo_ligado_sao_iguais_em_dois_computadores()
    {
        var planet = new Planet(11, WorldKind.Normal);
        var world = planet.Join("p0", "Ana")!;
        Assert.True(world.Lively);
        for (var i = 0; i < 9000; i++) { world.Players[0].Stock[0] = 200; planet.Tick(); }
        // Os dois partem do mesmo estado recebido.
        var (one, two) = (Planet.Load(planet.Save()), Planet.Load(planet.Save()));
        Assert.Equal(planet.Save(), one.Save());
        for (var i = 0; i < 4000; i++) { one.Tick(); two.Tick(); }
        Assert.Equal(one.Save(), two.Save());
    }
}
