using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Combate entre vilas, saque, defesas, trocas e o modo Um só deus.</summary>
public class WarTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>A vila de Ana, já fora da proteção, com gente de Bia acampada perto.</summary>
    private static World Start(int guests = 4, int residents = 3, bool shield = false)
    {
        var world = new World(7, level: Difficulty.Easy) { SpareSpace = 1_000_000, Lively = false };
        world.Join("p0", "Ana");
        world.Tick();
        if (!shield) while (world.ShieldLeft > 0) { world.Players[0].Stock[0] = 500; world.Tick(); }
        world.Welcome("p1", "Bia", Crowd(guests), 1, 0);
        if (residents > 3) world.Welcome("p0", "Ana", Crowd(residents - 3), 1, 0);
        foreach (var p in world.Players) for (var i = 0; i < 5; i++) p.Stock[i] = 500;
        world.Animals.Clear();
        world.Tick();
        return world;
    }

    private static Party Crowd(int n)
    {
        var group = new Party();
        for (var i = 0; i < n; i++) group.People.Add(new Traveler { Face = (uint)(9000 + i * 77) });
        return group;
    }

    private static int[] Of(World w, int player) => [.. w.Units.Where(u => u.Owner == player).Select(u => u.Id)];
    private static string? Do(World w, int player, CommandKind kind, int[]? who = null, int x = 0, int y = 0, int arg = 0, int x2 = 0, int y2 = 0, int[]? cargo = null) => w.Apply(player, new RtsCommand(kind, who, x, y, arg, x2, y2, cargo));

    private static void Run(World w, int ticks, Func<bool>? done = null)
    {
        for (var i = 0; i < ticks && done?.Invoke() != true; i++) { foreach (var p in w.Players) p.Stock[0] = 500; w.Animals.RemoveAll(a => a.Fierce); w.Tick(); }
        if (done is not null) Assert.True(done(), "não terminou a tempo");
    }

    private static void Same(World w) => Assert.Equal(w.Save(), World.Load(w.Save()).Save());

    private static void Teleport(Unit u, int x, int y) => (u.X, u.Y, u.FromX, u.FromY, u.Step, u.StepLength) = (x, y, x, y, 0, 0);

    [Fact]
    public void Vila_nova_fica_protegida_e_quem_esta_fora_do_jogo_tambem()
    {
        var w = Start(shield: true);
        Assert.Contains("protegida", Do(w, 1, CommandKind.Attack, Of(w, 1), arg: Of(w, 0)[0]));
        w = Start();
        w.Absent = key => key == "p0";
        Assert.Contains("fora do jogo", Do(w, 1, CommandKind.Attack, Of(w, 1), arg: Of(w, 0)[0]));
        w.Absent = null;
        Assert.Null(Do(w, 1, CommandKind.Attack, Of(w, 1), arg: Of(w, 0)[0]));
        Assert.True(w.AtWar(0, 1) && w.AtWar(1, 0));
        w.Absent = key => key == "p0";
        Assert.False(w.AtWar(0, 1));
        Run(w, 5);
        Assert.DoesNotContain(w.Units, u => u.Order == Order.Attack);
    }

    [Fact]
    public void Ataque_mata_e_a_guerra_acaba_com_o_tempo()
    {
        var w = Start(guests: 6);
        var prey = w.Units.First(u => u.Owner == 0);
        Assert.Null(Do(w, 1, CommandKind.Attack, Of(w, 1), arg: prey.Id));
        for (var i = 0; i < 3000 && w.Units.Contains(prey); i++)
        {
            Run(w, 1);
            if (i % 300 == 0) output.WriteLine($"{i}: vida {prey.Health}, {prey.Order}, {string.Join(' ', w.Units.Where(u => u.Owner == 1).Select(u => $"{u.Order}@{Math.Max(Math.Abs(u.X - prey.X), Math.Abs(u.Y - prey.Y))}"))}");
        }
        Assert.DoesNotContain(prey, w.Units);
        Assert.All(w.Units, u => Assert.InRange(u.Health, 1, Unit.MaxHealth));
        Same(w);
        Run(w, 1, () => true);
        Assert.Null(Do(w, 1, CommandKind.Draft, Of(w, 1), arg: 0));
        for (var i = 0; i < World.WarTicks + 100; i++) { w.Players[0].Stock[0] = w.Players[1].Stock[0] = 500; w.Tick(); }
        Assert.False(w.AtWar(0, 1));
    }

    [Fact]
    public void Em_combate_parado_so_ataca_quem_entra_no_alcance()
    {
        var w = Start(guests: 1, residents: 3);
        var guard = w.Units.First(u => u.Owner == 0);
        var foe = w.Units.First(u => u.Owner == 1);
        Assert.Null(Do(w, 0, CommandKind.Draft, [guard.Id], arg: 1));
        Assert.Null(Do(w, 0, CommandKind.Attack, [guard.Id], arg: foe.Id));
        Assert.Null(Do(w, 0, CommandKind.Order, [guard.Id], guard.X, guard.Y)); // desiste e fica
        Run(w, 100);
        Assert.Null(Do(w, 1, CommandKind.Draft, [foe.Id], arg: 1));
        int x = guard.X, y = guard.Y;
        // Fora do alcance não sai do lugar.
        var far = Enumerable.Range(3, 6).Select(d => (X: x + d, Y: y)).First(p => w.CanWalk(p.X, p.Y));
        Teleport(foe, far.X, far.Y);
        Run(w, 60);
        Assert.Equal((x, y, Order.Idle), (guard.X, guard.Y, guard.Order));
        var near = (from dy in Enumerable.Range(-1, 3) from dx in Enumerable.Range(-1, 3) where (dx, dy) != (0, 0) && w.CanWalk(x + dx, y + dy) select (X: x + dx, Y: y + dy)).First();
        Teleport(foe, near.X, near.Y);
        Run(w, 200, () => foe.Health < Unit.MaxHealth);
        Assert.Equal((x, y), (guard.X, guard.Y));
    }

    [Fact]
    public void Arqueiro_persegue_so_ate_o_alcance()
    {
        var w = Start(guests: 1);
        w.Players[1].Known |= 1 << (int)Tech.Bows;
        var archer = w.Units.First(u => u.Owner == 1);
        var center = w.CenterOf(0)!;
        var prey = w.Units.First(u => u.Owner == 0);
        Assert.Null(Do(w, 0, CommandKind.Draft, Of(w, 0), arg: 1));
        Assert.Null(Do(w, 1, CommandKind.Attack, [archer.Id], arg: prey.Id));
        Run(w, 3000, () => prey.Health < Unit.MaxHealth);
        Assert.InRange(Math.Max(Math.Abs(archer.X - prey.X), Math.Abs(archer.Y - prey.Y)), 3, World.BowReach);
        Assert.NotNull(center);
        Assert.NotEmpty(w.Shots);
    }

    [Fact]
    public void Fila_ocupa_a_linha_sem_dois_no_mesmo_lugar()
    {
        var w = Start(guests: 8);
        var who = w.Units.FindAll(u => u.Owner == 1);
        int x = who[0].X, y = who[0].Y;
        var places = w.FormationOf(who, Math.Max(0, x - 2), y, Math.Min(World.Size - 1, x + 2), y);
        Assert.Equal(8, places.Select(p => p.Tile).Distinct().Count());
        Assert.Equal(8, places.Select(p => p.Who).Distinct().Count());
        Assert.Null(Do(w, 1, CommandKind.Form, Of(w, 1), Math.Max(0, x - 2), y, x2: Math.Min(World.Size - 1, x + 2), y2: y));
        Assert.All(who, u => Assert.True(u.Drafted));
        Run(w, 400);
        Assert.Equal(8, who.Select(u => (u.X, u.Y)).Distinct().Count());
        Same(w);
        Assert.Null(Do(w, 1, CommandKind.Draft, Of(w, 1), arg: 0));
        Assert.All(who, u => Assert.False(u.Drafted));
    }

    [Fact]
    public void Saque_leva_ao_acampamento_e_deixa_um_pouco()
    {
        var w = Start(guests: 5);
        w.Players[1].Stock.Clear();
        foreach (var id in Of(w, 0)) { var u = w.Units.Find(o => o.Id == id)!; w.Units.Remove(u); } // ninguém defende
        Assert.NotNull(Do(w, 1, CommandKind.Attack, Of(w, 1), x: (int)WarAim.Kill, arg: w.CenterOf(0)!.Id));
        var metal = w.Players[0].Stock[3];
        Assert.Null(Do(w, 1, CommandKind.Attack, Of(w, 1), x: (int)WarAim.Plunder, arg: w.CenterOf(0)!.Id));
        Run(w, 6000, () => w.Players[1].Stock[3] >= 20);
        Assert.Equal(metal, w.Players[0].Stock[3] + w.Players[1].Stock[3] + w.Units.Sum(u => u.Carries == Item.Metal ? u.Amount : 0));
        Same(w);
        w.Players[0].Stock.Clear();
        for (var i = 0; i < 5; i++) w.Players[0].Stock[i] = 30;
        for (var i = 0; i < 300; i++) w.Tick();
        Assert.All(w.Players[0].Stock, n => Assert.Equal(30, n));
    }

    private static Building Raise(World w, int player, BuildingKind kind, int near = 4)
    {
        var p = w.Players[player];
        for (var ring = near; ring < 25; ring++)
            for (var y = -ring; y <= ring; y++)
                for (var x = -ring; x <= ring; x++)
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) == ring && w.CanPlace(player, kind, p.SpotX + x, p.SpotY + y))
                    {
                        Assert.Null(Do(w, player, CommandKind.Place, Of(w, player), p.SpotX + x, p.SpotY + y, (int)kind));
                        var made = w.Buildings[^1];
                        Run(w, 3000, () => made.Done);
                        return made;
                    }
        throw new InvalidOperationException("sem lugar");
    }

    [Fact]
    public void Construcao_atacada_para_de_funcionar_e_some_sem_devolver_nada()
    {
        var w = Start(guests: 6);
        var store = Raise(w, 0, BuildingKind.Storage);
        var space = w.Players[0].Space;
        foreach (var u in w.Units.Where(u => u.Owner == 0).ToArray()) w.Units.Remove(u);
        Assert.Null(Do(w, 1, CommandKind.Attack, Of(w, 1), arg: store.Id));
        Run(w, 4000, () => !store.Done);
        Assert.True(w.Players[0].Space < space);
        Same(w);
        var wood = w.Players[0].Stock[1];
        var copy = World.Load(w.Save());
        Assert.Null(Do(copy, 0, CommandKind.Demolish, arg: store.Id));
        Assert.Equal(wood, copy.Players[0].Stock[1]);
        Run(w, 20_000, () => !w.Buildings.Contains(store));
        Assert.Contains(w.Notices, n => n.Player == 0 && n.Text.Contains("destruiu"));
    }

    [Fact]
    public void Torre_atira_em_inimigo_e_barricada_pode_ir_no_acampamento()
    {
        var w = Start(guests: 3);
        var tower = Raise(w, 0, BuildingKind.Tower);
        var foe = w.Units.First(u => u.Owner == 1);
        var spot = (from d in Enumerable.Range(3, 5) from s in (int[])[-1, 1] select (X: tower.X + s * d, tower.Y)).First(p => w.CanWalk(p.X, p.Y));
        Teleport(foe, spot.X, spot.Y);
        Do(w, 1, CommandKind.Draft, [foe.Id], arg: 1);
        Do(w, 0, CommandKind.Draft, Of(w, 0), arg: 1);
        Run(w, 60);
        Assert.Equal(Unit.MaxHealth, foe.Health); // em paz, não atira
        Do(w, 1, CommandKind.Attack, [w.Units.Last(u => u.Owner == 1).Id], arg: tower.Id);
        Run(w, 600, () => foe.Health < Unit.MaxHealth || !w.Units.Contains(foe));
        Assert.False(w.CanPlace(1, BuildingKind.Tower, w.Players[1].SpotX, w.Players[1].SpotY));
        w = Start(guests: 3);
        Assert.True(w.InCover(w.Units[0]) == false);
        var wall = Raise(w, 1, BuildingKind.Barricade, 2);
        Assert.Equal(1, wall.Owner);
    }

    [Fact]
    public void Guarda_defende_e_os_outros_fogem()
    {
        var w = Start(guests: 2, residents: 6);
        var home = w.Units.FindAll(u => u.Owner == 0);
        Do(w, 0, CommandKind.Employ, [home[0].Id], x: 1, arg: (int)Duty.Guard);
        Assert.Null(Do(w, 1, CommandKind.Attack, Of(w, 1), arg: home[3].Id));
        bool fled = false, stood = false;
        Run(w, 3000, () => { fled |= home.Exists(u => u != home[0] && u.Order == Order.Flee); stood |= home[0].Order == Order.Attack; return fled && stood; });
    }

    [Fact]
    public void Troca_passa_recursos_e_animais_dos_dois_lados()
    {
        var w = Start(guests: 2);
        var p = w.Players[0];
        w.Put(AnimalKind.Cow, p.SpotX, p.SpotY + 3, 0);
        w.Put(AnimalKind.Cow, p.SpotX + 1, p.SpotY + 3, 0);
        var goods = new int[2 * Offer.Goods];
        goods[5 + (int)AnimalKind.Cow] = 1; // Ana dá uma vaca
        goods[Offer.Goods + (int)Resource.Metal] = 80; // e pede metal
        Assert.Null(Do(w, 0, CommandKind.Offer, arg: 1, cargo: goods));
        Same(w);
        Assert.Contains(w.Alerts(1), a => a.Tile == Alert.Trade);
        var id = w.Offers[0].Id;
        Assert.NotNull(Do(w, 0, CommandKind.Answer, x: 1, arg: id)); // não aceita a própria
        Assert.Null(Do(w, 1, CommandKind.Answer, x: 1, arg: id));
        Assert.Equal((580, 420), (w.Players[0].Stock[3], w.Players[1].Stock[3]));
        Assert.Equal((1, 1), (w.Animals.Count(a => a.Owner == 0), w.Animals.Count(a => a.Owner == 1)));
        Assert.Empty(w.Offers);
        goods[5 + (int)AnimalKind.Cow] = 2;
        Assert.NotNull(Do(w, 0, CommandKind.Offer, arg: 1, cargo: goods)); // só tem uma
        goods[5 + (int)AnimalKind.Cow] = 1;
        Assert.NotNull(Do(w, 0, CommandKind.Offer, arg: 1, cargo: [-5, .. goods[1..]]));
        Assert.NotNull(Do(w, 0, CommandKind.Offer, arg: 0, cargo: goods));
        Assert.Null(Do(w, 0, CommandKind.Offer, arg: 1, cargo: goods));
        w.Players[1].Stock[3] = 10; // já gastou o metal
        Assert.NotNull(Do(w, 1, CommandKind.Answer, x: 1, arg: w.Offers[0].Id));
        Assert.Null(Do(w, 0, CommandKind.Attack, Of(w, 0), arg: Of(w, 1)[0]));
        Assert.Empty(w.Offers);
        Assert.NotNull(Do(w, 0, CommandKind.Offer, arg: 1, cargo: goods)); // em guerra não se troca
    }

    [Fact]
    public void Um_so_deus_converte_a_vila_e_da_a_vitoria()
    {
        var planet = new Planet(7, WorldKind.Normal, Difficulty.Easy, Ending.OneGod) { Lively = false };
        planet.Join("p0", "Ana");
        var bia = planet.Join("p1", "Bia")!;
        var w = planet.Region(0, 0);
        while (w.ShieldLeft > 0) { foreach (var v in planet.Live) v.Players[0].Stock[0] = 500; planet.Tick(); }
        bia.Players[0].Faith.Earned = 1000;
        w.Welcome("p1", "Bia", Crowd(4), 1, 0);
        w.Players[1].Faith.Follow(bia.Players[0].Faith);
        var center = w.CenterOf(0)!;
        Assert.Null(Do(w, 1, CommandKind.Attack, Of(w, 1), x: (int)WarAim.Convert, arg: center.Id));
        foreach (var u in w.Units.Where(u => u.Owner == 0).ToArray()) w.Units.Remove(u);
        for (var i = 0; i < 6000 && planet.Champion is null; i++) { w.Animals.RemoveAll(a => a.Fierce); w.Players[1].Stock[0] = 500; planet.Tick(); }
        Assert.Equal("p1", planet.LordOf("p0"));
        Assert.Equal("p1", planet.Champion);
        Assert.Contains(planet.Notices, n => n.Text.Contains("vitória de Bia"));
        Assert.Contains("mesmo deus", Do(w, 1, CommandKind.Attack, Of(w, 1), x: 1, arg: center.Id));
        var copy = Planet.Load(planet.Save());
        Assert.Equal((Ending.OneGod, "p1"), (copy.Ending, copy.Champion));
        Assert.Equal(planet.Digest(), copy.Digest());
        Assert.NotNull(Planet.Peek(planet.Save()));
    }
}
