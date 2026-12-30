using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Fé: pontos, níveis, milagres, doutrinas e profeta.</summary>
public sealed class FaithTests
{
    private static World Start(int points = 0, int earned = 0, uint seed = 7)
    {
        var world = new World(seed, level: Difficulty.Easy) { SpareSpace = 1_000_000 };
        world.Join("p0", "Ana");
        world.Tick();
        world.Animals.Clear();
        foreach (var u in world.Units) (u.Gift, u.Interests) = (Gift.None, 0);
        (world.Players[0].Faith.Parts, world.Players[0].Faith.Earned) = (points * Religion.Part, earned * Religion.Part);
        return world;
    }

    /// <summary>Uma construção pronta, no primeiro lugar em que couber.</summary>
    private static Building Build(World world, BuildingKind kind)
    {
        var p = world.Players[0];
        for (var i = 0; i < 4; i++) p.Stock[i] = 1000;
        var (x, y) = (from dy in Enumerable.Range(-15, 31) from dx in Enumerable.Range(-15, 31) where world.CanPlace(0, kind, p.SpotX + dx, p.SpotY + dy) orderby PathFinder.Distance(dx, dy) select (p.SpotX + dx, p.SpotY + dy)).First();
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Place, [.. world.Units.Select(u => u.Id)], x, y, (int)kind)));
        var b = world.Buildings[^1];
        for (var i = 0; i < 3000 && !b.Done; i++) world.Tick();
        Assert.True(b.Done);
        return b;
    }

    private static string? Cast(World world, Miracle miracle, int x = 0, int y = 0, int choice = 0, params int[] ids) => world.Apply(0, new RtsCommand(CommandKind.Miracle, ids, x, y, (int)miracle, X2: choice));
    private static string? Follow(World world, Doctrine doctrine, int on = 1) => world.Apply(0, new RtsCommand(CommandKind.Doctrine, X: on, Arg: (int)doctrine));

    [Fact]
    public void Santuario_junta_fe_ate_encher_e_gastar_nao_perde_nivel()
    {
        var world = Start();
        var faith = world.Players[0].Faith;
        for (var i = 0; i < 300; i++) world.Tick();
        Assert.Equal((0, 0), (faith.Parts, faith.Level));
        Build(world, BuildingKind.Shrine);
        for (var i = 0; i < 600; i++) world.Tick();
        Assert.InRange(faith.Parts, 1, 100 * Religion.Part);
        Assert.Equal(1, faith.Level);
        (faith.Parts, faith.Earned) = (faith.Room * Religion.Part - 5, 99_999);
        for (var i = 0; i < 20; i++) world.Tick();
        Assert.Equal(faith.Room, faith.Points);
        Assert.Equal(2, faith.Level);
        Assert.Null(Cast(world, Miracle.Bless, choice: (int)Gift.Strong, ids: world.Units[0].Id));
        Assert.Equal((70, 2), (faith.Points, faith.Level));
    }

    [Fact]
    public void Milagre_recusado_nao_gasta()
    {
        var world = Start(500, 5000);
        int x = world.Players[0].SpotX, y = world.Players[0].SpotY;
        foreach (var miracle in (Miracle[])[Miracle.Harvest, Miracle.Heal, Miracle.Calm, Miracle.Bless, Miracle.Revive, Miracle.Consecrate]) Assert.NotNull(Cast(world, miracle, x, y));
        Assert.Equal("Comando inválido.", world.Apply(0, new RtsCommand(CommandKind.Miracle, X: x, Y: y, Arg: 99)));
        Assert.Equal(500, world.Players[0].Faith.Points);
        world = Start(10, 5000);
        Assert.Equal("Falta fé.", Cast(world, Miracle.Bolt, x, y));
        world = Start(500, 50);
        Assert.Equal("Religião nível 2.", Cast(world, Miracle.Bolt, x, y));
    }

    [Fact]
    public void Colheita_amadurece_e_cura_restaura()
    {
        var world = Start(500, 5000);
        world.Learn(0, Tech.Sowing);
        var p = world.Players[0];
        world.Apply(0, new RtsCommand(CommandKind.Zone, X: p.SpotX - 8, Y: p.SpotY - 8, X2: p.SpotX + 8, Y2: p.SpotY + 8, Arg: (int)ZoneKind.Grow));
        int tile = -1;
        for (var i = 0; i < 1500 && tile < 0; i++) { world.Tick(); tile = p.Zones[(int)ZoneKind.Grow].FindIndex(t => world.CropAt(t % World.Size, t / World.Size) is >= 0 and < 3); }
        tile = p.Zones[(int)ZoneKind.Grow][tile];
        Assert.Null(Cast(world, Miracle.Harvest, tile % World.Size, tile / World.Size));
        Assert.Equal(3, world.CropAt(tile % World.Size, tile / World.Size));
        var u = world.Units[0];
        u.Health = 2;
        Assert.Null(Cast(world, Miracle.Heal, u.X, u.Y));
        Assert.Equal(Unit.MaxHealth, u.Health);
    }

    [Fact]
    public void Bencao_passa_e_consagracao_fica()
    {
        var world = Start(500, 5000);
        var (u, other) = (world.Units[0], world.Units[1]);
        Assert.Null(Cast(world, Miracle.Bless, choice: (int)Gift.Swift, ids: u.Id));
        Assert.Null(Cast(world, Miracle.Consecrate, choice: (int)Gift.Brave, ids: other.Id));
        Assert.True(u.Has(Gift.Swift) && other.Has(Gift.Brave));
        Assert.NotNull(Cast(world, Miracle.Consecrate, choice: (int)Gift.Strong, ids: other.Id));
        for (var i = 0; i < Beliefs.BlessTicks + 10; i++) { world.Players[0].Stock[0] = 300; world.Tick(); }
        Assert.False(u.Has(Gift.Swift));
        Assert.Equal((Gift.None, Gift.Brave), (u.Gift, other.Gift));
    }

    [Fact]
    public void Raio_mata_a_onca_e_poupa_as_pessoas()
    {
        var world = Start(500, 5000);
        var u = world.Units[0];
        var jaguar = world.Put(AnimalKind.Jaguar, u.X, u.Y);
        var cow = world.Put(AnimalKind.Cow, u.X, u.Y);
        Assert.Null(Cast(world, Miracle.Bolt, jaguar.X, jaguar.Y));
        Assert.True(jaguar.Dead);
        Assert.InRange(u.Health, 1, Unit.MaxHealth - 1);
        Assert.True(cow.Tile != jaguar.Tile || cow.Dead && cow.Meat > 0);
    }

    [Fact]
    public void Calmaria_tira_a_fome_da_onca()
    {
        var world = Start(500, 5000);
        var u = world.Units[0];
        var jaguar = world.Put(AnimalKind.Jaguar, u.X + 5, u.Y);
        (jaguar.Appetite, jaguar.Prey) = (World.HungryJaguar, u.Id);
        Assert.Equal(u, Assert.Single(world.Omens(0))); // borboletas antes do aviso
        Assert.Null(Cast(world, Miracle.Calm, jaguar.X, jaguar.Y));
        Assert.Equal((0, 0), (jaguar.Appetite, jaguar.Prey));
        Assert.Empty(world.Omens(0));
    }

    [Fact]
    public void Morto_por_onca_volta_igual_e_custa_mais_na_proxima()
    {
        var world = Start(500, 5000);
        var u = world.Units[0];
        (u.Gift, u.Name, u.Experience[(int)Duty.Chop], u.Health) = (Gift.Genius, "Zito", 5000, 1);
        world.Units.RemoveAll(o => o != u);
        (u.X, u.Y) = (u.FromX, u.FromY) = (from y in Enumerable.Range(4, 180) from x in Enumerable.Range(4, 180) where world.CanWalk(x, y) && world.CanWalk(x + 1, y) && world.GroundAt(x, y) < Ground.Ford orderby -PathFinder.Distance(x - world.Players[0].SpotX, y - world.Players[0].SpotY) select (x, y)).First();
        u.Holding = true;
        var jaguar = world.Put(AnimalKind.Jaguar, u.X + 1, u.Y);
        (jaguar.Prey, jaguar.GiveUpAt, jaguar.Warned) = (u.Id, int.MaxValue, true);
        for (var i = 0; i < 400 && world.Units.Count > 0; i++) world.Tick();
        Assert.Empty(world.Units);
        var grave = Assert.Single(world.Graves);
        world = World.Load(world.Save());
        var cost = world.Players[0].Faith.CostOf(Miracle.Revive);
        Assert.Null(Cast(world, Miracle.Revive, choice: grave.Id));
        var back = Assert.Single(world.Units);
        Assert.Equal(("Zito", Gift.Genius, Unit.MaxHealth), (back.Name, back.Gift, back.Health));
        Assert.True(back.Experience[(int)Duty.Chop] >= 5000);
        Assert.Empty(world.Graves);
        Assert.Equal(cost + Beliefs.RevivePenalty, world.Players[0].Faith.CostOf(Miracle.Revive));
    }

    [Fact]
    public void Depois_do_prazo_ninguem_volta()
    {
        var world = Start(500, 5000);
        world.Graves.Add(new Grave { Id = 1, Owner = 0, Left = 20, Person = new Traveler() });
        for (var i = 0; i < 30; i++) world.Tick();
        Assert.Empty(world.Graves);
        Assert.Equal("Ninguém para reviver.", Cast(world, Miracle.Revive, choice: 1));
    }

    [Fact]
    public void Doutrinas_tem_vagas_conflitos_e_preco_para_largar()
    {
        var world = Start(200, 50);
        var faith = world.Players[0].Faith;
        Assert.Equal("Religião nível 2.", Follow(world, Doctrine.Greens));
        faith.Earned = 400 * Religion.Part; // nível 3: duas vagas
        var full = faith.CostOf(Miracle.Harvest);
        Assert.Null(Follow(world, Doctrine.Greens));
        Assert.True(faith.CostOf(Miracle.Harvest) < full);
        Assert.Equal("Contraria outra doutrina.", Follow(world, Doctrine.Flesh));
        Assert.Null(Follow(world, Doctrine.Mercy));
        Assert.Equal("Religião nível 4.", Follow(world, Doctrine.Rest));
        Assert.Equal(50, faith.Bonus);
        Assert.Null(Follow(world, Doctrine.Mercy, -1));
        Assert.Equal((150, 1), (faith.Points, faith.Count));
    }

    [Fact]
    public void So_vegetais_passa_fome_com_o_estoque_cheio_de_carne()
    {
        var world = Start(200, 100);
        var p = world.Players[0];
        Assert.Null(Follow(world, Doctrine.Greens));
        p.Stock.Clear();
        p.Stock.Add(Item.Meat, 500);
        foreach (var u in world.Units) world.Apply(0, new RtsCommand(CommandKind.Stop, [u.Id]));
        for (var i = 0; i < 700; i++) world.Tick();
        Assert.Equal(500, p.Stock[Item.Meat]);
        Assert.True(p.Starving);
        p.Stock.Add(Item.Crops, 50);
        for (var i = 0; i < 20; i++) world.Tick();
        Assert.False(p.Starving);
        Assert.True(p.Stock[Item.Crops] < 50);
    }

    [Fact]
    public void Nao_cacar_vale_para_selvagens_mas_nao_para_os_da_vila()
    {
        var world = Start(200, 100);
        var wild = world.Put(AnimalKind.Cow, world.Units[0].X, world.Units[0].Y);
        var own = world.Put(AnimalKind.Cow, world.Units[0].X, world.Units[0].Y, 0);
        string? Hunt(Animal a) => world.Apply(0, new RtsCommand(CommandKind.Animal, Arg: a.Id, X: (int)AnimalTask.Hunt));
        Assert.Null(Hunt(wild));
        Assert.Null(Follow(world, Doctrine.Mercy));
        Assert.Equal(AnimalTask.None, wild.Task);
        Assert.NotNull(Hunt(wild));
        Assert.Null(Hunt(own));
    }

    [Fact]
    public void No_dia_de_descanso_so_os_guardas_seguem()
    {
        var world = Start(200, 100);
        Assert.Null(Follow(world, Doctrine.Rest));
        world.Apply(0, new RtsCommand(CommandKind.Employ, [world.Units[0].Id], X: 1, Arg: (int)Duty.Chop));
        var u = world.Units[0];
        for (var i = 0; i < 500; i++) world.Tick();
        Assert.NotEqual(Order.Idle, u.Order);
        while (!world.Resting(0)) { world.Players[0].Stock[0] = 300; world.Tick(); }
        for (var i = 0; i < 300; i++) world.Tick();
        var wood = world.Players[0].Stock[1];
        Assert.Equal(Order.Idle, u.Order);
        for (var i = 0; i < 200; i++) world.Tick();
        Assert.Equal(wood, world.Players[0].Stock[1]);
        while (world.Resting(0)) world.Tick();
        for (var i = 0; i < 100; i++) world.Tick();
        Assert.NotEqual(Order.Idle, u.Order);
    }

    [Fact]
    public void Profeta_e_um_so_e_ajuda_a_fe()
    {
        var world = Start(200, 50);
        var faith = world.Players[0].Faith;
        string? Anoint(int i, int on = 1) => world.Apply(0, new RtsCommand(CommandKind.Anoint, [world.Units[i].Id], X: on));
        Assert.NotNull(Anoint(0));
        faith.Earned = 100 * Religion.Part;
        var cost = faith.CostOf(Miracle.Bolt);
        Assert.Null(Anoint(0));
        Assert.Null(Anoint(1));
        Assert.Equal(world.Units[1], Assert.Single(world.Units, u => u.Prophet));
        Assert.Equal(Beliefs.ProphetBonus, faith.Bonus);
        Assert.True(faith.CostOf(Miracle.Bolt) < cost);
        Assert.Null(Anoint(1, -1));
        Assert.Equal(0, faith.Bonus);
    }

    [Fact]
    public void Religiao_vai_para_o_save()
    {
        var world = Start(200, 400);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Religion, X: 3, Y: 2, Text: "Luz")));
        Assert.Null(Follow(world, Doctrine.Offering));
        Assert.Null(Cast(world, Miracle.Chase));
        Assert.Null(Cast(world, Miracle.Bless, choice: (int)Gift.Brave, ids: world.Units[0].Id));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Anoint, [world.Units[2].Id], X: 1)));
        var data = world.Save();
        var copy = World.Load(data);
        Assert.Equal(data, copy.Save());
        var faith = copy.Players[0].Faith;
        Assert.Equal(("Luz", 3, 2, true), (faith.Name, faith.Symbol, faith.Color, faith.Follows(Doctrine.Offering)));
        Assert.True(copy.Units[0].Has(Gift.Brave) && copy.Units[2].Prophet && faith.Prophet);
        for (var i = 0; i < 1500; i++) { world.Tick(); copy.Tick(); }
        Assert.Equal(world.Players[0].Faith.Parts, copy.Players[0].Faith.Parts);
    }

    [Fact]
    public void Comida_proibida_nao_tira_o_lugar_da_permitida()
    {
        var world = Start(points: 500, earned: 1000);
        Assert.Null(Follow(world, Doctrine.Greens));
        var p = world.Players[0];
        p.Stock[(int)Resource.Food] = 0;
        p.Stock.Add(Item.Fish, p.Space);
        Assert.False(world.IsFull(0, Resource.Food));
        p.Stock.Add(Item.Berries, p.Space);
        Assert.True(world.IsFull(0, Resource.Food));
    }
}
