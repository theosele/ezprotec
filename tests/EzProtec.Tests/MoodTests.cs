using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Satisfação da vila e quem a governa.</summary>
public class MoodTests
{
    private static World Start()
    {
        var world = new World(7, level: Difficulty.Easy) { SpareSpace = 1_000_000 };
        world.Join("p0", "Ana");
        world.Tick();
        world.Animals.Clear();
        return world;
    }

    private static void Run(World world, int ticks, int food = 500)
    {
        for (var i = 0; i < ticks; i++) { world.Players[0].Stock[0] = food; world.Tick(); }
    }

    private static int Goal(World world) => world.MoodOf(0).Sum(part => part.Value);
    private static string? Crown(World world, Unit u, int on = 1) => world.Apply(0, new RtsCommand(CommandKind.Crown, [u.Id], X: on));

    [Fact]
    public void Fome_derruba_a_satisfacao_aos_poucos_e_a_vila_para()
    {
        var world = Start();
        var p = world.Players[0];
        Run(world, 1000);
        Assert.Equal(75, p.Mood);
        // Muita gente, sem casa e com fome.
        var crowd = new Party();
        for (var i = 0; i < 20; i++) crowd.People.Add(new Traveler { Face = (uint)i + 1 });
        world.Welcome("p0", "Ana", crowd, 0, 0);
        var least = p.Mood;
        for (var i = 0; i < 6000; i++)
        {
            p.Stock.Clear();
            world.Tick();
            Assert.InRange(p.Mood, least - Moods.Pace, least + Moods.Pace); // nunca de uma vez
            least = p.Mood;
        }
        Assert.InRange(p.Mood, 0, Moods.Strike - 1);
        Assert.Contains(world.Alerts(0), a => a.Text == "A vila parou de trabalhar");
        Assert.Contains(world.Notices, n => n.Text.Contains("insatisfeita"));
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
    }

    [Fact]
    public void Salao_so_agrada_com_comida_sobrando()
    {
        var (world, _) = WeaponTests.Start();
        WeaponTests.Raise(world, BuildingKind.Hall);
        var p = world.Players[0];
        Run(world, 200);
        Assert.True(p.Amused);
        var with = Goal(world);
        Run(world, 200, 5);
        Assert.False(p.Amused);
        Assert.Equal(with - 15, Goal(world));
    }

    [Fact]
    public void Coroa_e_uma_so_passa_ao_filho_mais_velho_e_sem_filho_vem_o_luto()
    {
        var world = Start();
        var (king, next) = (world.Units[0], world.Units[1]);
        var before = Goal(world);
        Assert.Null(Crown(world, king));
        Assert.Equal(before + 10, Goal(world));
        Assert.Null(Crown(world, next));
        Assert.False(king.Ruler);
        Assert.Null(Crown(world, king));
        var kids = new Party();
        foreach (var growth in (int[])[900, 300]) kids.People.Add(new Traveler { Face = (uint)growth, Growth = growth, Mother = next.Face, Father = king.Face });
        world.Welcome("p0", "Ana", kids, 0, 0);
        var (younger, older) = (world.Units[^2], world.Units[^1]);
        Assert.NotNull(Crown(world, older)); // criança só herda
        Kill(world, king);
        Assert.True(older.Ruler && !younger.Ruler);
        Assert.Equal(0, world.Players[0].Grief);
        Assert.Equal(world.Save(), World.Load(world.Save()).Save());
        Kill(world, older);
        Assert.True(world.Players[0].Grief > 0);
        Assert.Contains(world.Alerts(0), a => a.Text == "Vila sem rei");
        Assert.Null(Crown(world, next));
        Assert.DoesNotContain(world.Alerts(0), a => a.Text == "Vila sem rei");
        Run(world, Moods.GriefTicks + 200);
        Assert.Equal(0, world.Players[0].Grief);
    }

    [Fact]
    public void Rei_que_morre_em_expedicao_deixa_a_coroa_na_vila()
    {
        var planet = new Planet(5, WorldKind.Normal, Difficulty.Easy) { Lively = false };
        planet.Join("p0", "Ana");
        var home = planet.Region(0, 0);
        planet.Tick();
        home.Players[0].Stock[0] = 200;
        var king = home.Units[0];
        var heir = new Unit { Id = 90_001, X = king.X, Y = king.Y, FromX = king.X, FromY = king.Y, Face = 77, Growth = 5000, Father = king.Face };
        home.Units.Add(heir);
        Assert.Null(Crown(home, king));
        Assert.Null(home.Apply(0, new RtsCommand(CommandKind.Travel, [king.Id], 1, 0, Cargo: [20, 0, 0, 0, 0])));
        for (var i = 0; i < 9000 && planet.Region(1, 0).Units.Count == 0; i++) planet.Tick();
        var away = planet.Region(1, 0);
        Assert.True(Assert.Single(away.Units).Ruler);
        (away.Units[0].Health, away.Units[0].Bleed) = (1, Unit.Gush);
        for (var i = 0; i < 400 && away.Units.Count > 0; i++) planet.Tick();
        Assert.Empty(away.Units);
        Assert.True(heir.Ruler);
    }

    private static void Kill(World world, Unit u)
    {
        for (var i = 0; i < 400 && world.Units.Contains(u); i++) 
        {
            (u.Health, u.Bleed) = (1, Unit.Gush);
            world.Apply(0, new RtsCommand(CommandKind.Stop, [.. world.Units.Select(o => o.Id)])); // ninguém o socorre
            Run(world, 1);
        }
        Assert.DoesNotContain(u, world.Units);
    }
}
