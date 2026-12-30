using System.IO;
using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Casos que já fizeram a vila salva não abrir, a expedição desistir ou a fila sumir.</summary>
public sealed class ReviewTests
{
    private static World Village(bool lively = false)
    {
        var world = new World(7, level: Difficulty.Easy) { SpareSpace = 1_000_000, Lively = lively };
        world.Join("p0", "Ana");
        world.Tick();
        for (var i = 0; i < 5; i++) world.Players[0].Stock[i] = 500;
        return world;
    }

    private static void Reopens(World world) => Assert.Equal(world.Save(), World.Load(world.Save()).Save());

    private static string? Mark(World world, ZoneKind kind, int x1, int y1, int x2, int y2) => world.Apply(0, new RtsCommand(CommandKind.Zone, X: x1, Y: y1, X2: x2, Y2: y2, Arg: (int)kind));

    [Theory, InlineData(ZoneKind.Chop), InlineData(ZoneKind.Fruit), InlineData(ZoneKind.Mine), InlineData(ZoneKind.Pasture), InlineData(ZoneKind.Guard)]
    public void Area_por_cima_de_cerca_nao_estraga_a_vila_salva(ZoneKind kind)
    {
        var world = Village();
        var p = world.Players[0];
        Assert.Null(Mark(world, ZoneKind.Fence, p.SpotX - 8, p.SpotY + 6, p.SpotX + 8, p.SpotY + 6));
        var fences = p.Fences.Count;
        Mark(world, kind, p.SpotX - 9, p.SpotY + 4, p.SpotX + 9, p.SpotY + 8);
        Assert.Equal(fences, p.Fences.Count);
        Reopens(world);
    }

    [Fact]
    public void Area_recusada_pelo_limite_nao_fica_vazia()
    {
        var world = Village();
        Assert.StartsWith("Limite", Mark(world, ZoneKind.Chop, 0, 0, World.Size - 1, World.Size - 1));
        var areas = world.Areas.Count();
        Assert.StartsWith("Limite", Mark(world, ZoneKind.Chop, World.Size - 6, World.Size - 30, World.Size - 1, World.Size - 1));
        Assert.Equal(areas, world.Areas.Count());
        Reopens(world);
    }

    [Fact]
    public void Animal_puxado_pela_agua_rasa_nao_estraga_a_vila_salva()
    {
        var world = Village(lively: true);
        world.Animals[0].StepLength = Rules.DiagonalStep * Rules.WadeSlowdown;
        Reopens(world);
    }

    [Fact]
    public void Pesquisa_recusada_nao_apaga_a_fila()
    {
        var world = Village();
        var p = world.Players[0];
        foreach (var known in (Tech[])[Tech.Axes, Tech.Baskets, Tech.Sowing]) world.Learn(0, known); // a próxima é a era, e faltam colonos
        var far = Enumerable.Range(0, Techs.Count).Select(i => (Tech)i).MaxBy(t => world.NeedsOf(0, t).Count);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)far)));
        Assert.NotEmpty(p.Plan);
        var plan = p.Plan.ToArray();
        p.Stock.Clear();
        var refused = Enumerable.Range(0, Techs.Count).Select(i => (Tech)i).First(t => Techs.Of(t).Needs.All(p.Knows) && world.WhyNotResearch(0, t) is not null);
        Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Research, Arg: (int)refused)));
        Assert.Equal(plan, p.Plan);
    }

    [Fact]
    public void Colono_de_graca_cancelado_nao_devolve_comida()
    {
        var world = Village();
        var p = world.Players[0];
        world.Units.Clear();
        world.Tick();
        world.Apply(0, new RtsCommand(CommandKind.SkipGoals));
        p.Units = 0;
        p.Stock.Clear();
        var center = world.HomeOf(0)!;
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: center.Id)));
        Reopens(world);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.CancelTrain, Arg: center.Id)));
        Assert.Equal((0, 0), (p.Stock[0], center.Queue));
        // Pago depois do gratuito, só o pago volta.
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: center.Id)));
        p.Stock[0] = Rules.VillagerCost[0];
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Train, Arg: center.Id)));
        Assert.Equal(0, p.Stock[0]);
        for (var i = 0; i < 2; i++) Assert.Null(world.Apply(0, new RtsCommand(CommandKind.CancelTrain, Arg: center.Id)));
        Assert.Equal(Rules.VillagerCost[0], p.Stock[0]);
    }

    // ---------- Expedições ----------

    private static (Planet Planet, World Home) Start(uint seed = 5, bool lively = false)
    {
        var planet = new Planet(seed, WorldKind.Normal, Difficulty.Easy) { Lively = lively };
        planet.Join("p0", "Ana");
        planet.Tick();
        var home = planet.Region(0, 0);
        home.Players[0].Stock[0] = 300;
        return (planet, home);
    }

    private static World Send(Planet planet, World home, int x, int y, Errand errand, params Unit[] people)
    {
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Travel, [.. people.Select(u => u.Id)], x, y, X2: (int)errand, Cargo: [25, 0, 0, 0, 0])));
        for (var i = 0; i < 9000 && !planet.Visited(x, y); i++) planet.Tick();
        return planet.Region(x, y);
    }

    [Fact]
    public void Expedicao_so_de_guardas_trabalha_ate_encher()
    {
        var (planet, home) = Start();
        var guards = home.Units.Take(2).ToArray();
        foreach (var u in guards) u.Job = Duty.Guard;
        var away = Send(planet, home, 1, 0, Errand.Wood, guards);
        for (var i = 0; i < 20000 && away.Units.Count > 0; i++) planet.Tick();
        Assert.Empty(away.Units);
        Assert.Contains("Carga cheia", string.Join("\n", away.Notices.Select(n => n.Text)));
    }

    [Fact]
    public void Cacadores_acampam_perto_da_caca_em_regiao_nova()
    {
        var (planet, home) = Start();
        var away = Send(planet, home, 1, 0, Errand.Hunt, home.Units[0], home.Units[1]);
        Assert.NotEmpty(away.Animals);
        var p = away.Players[0];
        Assert.InRange(away.Animals.Min(a => PathFinder.Distance(a.X - p.SpotX, a.Y - p.SpotY)), 0, 250);
    }

    [Fact]
    public void Dia_e_noite_sao_os_mesmos_em_todo_o_mundo()
    {
        var (planet, home) = Start(lively: true);
        var away = Send(planet, home, 1, 0, Errand.Free, home.Units[0]);
        Assert.Equal((home.Day, home.Hour), (away.Day, away.Hour));
        Assert.NotEqual(home.Time, away.Time);
        var again = Planet.Load(planet.Save());
        Assert.Equal((home.Day, home.Hour), (again.Region(1, 0).Day, again.Region(1, 0).Hour));
    }

    [Fact]
    public void Acampamento_de_expedicao_morta_se_desfaz()
    {
        var (planet, home) = Start();
        var away = Send(planet, home, 1, 0, Errand.Free, home.Units[0]);
        Assert.NotNull(away.HomeOf(0));
        away.Units.Clear();
        planet.Tick();
        Assert.Null(away.HomeOf(0));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Filho_fora_da_vila_herda_a_coroa(bool arrived)
    {
        var (planet, home) = Start();
        var (king, son) = (home.Units[0], home.Units[1]);
        son.Father = king.Face;
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Crown, [king.Id], X: 1)));
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Travel, [son.Id], 1, 0, Cargo: [25, 0, 0, 0, 0])));
        for (var i = 0; i < 9000 && (arrived ? !planet.Visited(1, 0) : planet.Caravans.Count == 0); i++) planet.Tick();
        for (var i = 0; i < 400 && home.Units.Contains(king); i++)
        {
            (king.Health, king.Bleed) = (1, Unit.Gush);
            home.Apply(0, new RtsCommand(CommandKind.Stop, [.. home.Units.Select(u => u.Id)])); // ninguém o socorre
            planet.Tick();
        }
        Assert.DoesNotContain(king, home.Units);
        Assert.Equal(0, home.Players[0].Grief);
        Assert.True(planet.Caravans.SelectMany(c => c.Group.People).Any(t => t.Ruler) || planet.Region(1, 0).Units.Exists(u => u.Ruler));
    }

    [Fact]
    public void Quem_esta_de_barco_desembarca_para_ir_a_bancada()
    {
        var (world, bench) = WeaponTests.Start();
        var u = world.Units[0];
        (u.Order, u.Target) = (Order.Craft, bench.Id);
        Assert.True(world.AshoreFor(u) >= 0);
    }
}
