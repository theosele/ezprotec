using EzProtec.Core;
using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Árvores que caem antes de dar madeira, tarefas de uma casa só, vielas entre construções e presságios.</summary>
public class TaskTests
{
    private static World Start()
    {
        var world = new World(7, level: Difficulty.Easy) { SpareSpace = 1_000_000, Lively = false };
        world.Join("p0", "Ana");
        world.Tick();
        world.Animals.Clear();
        return world;
    }

    private static void Run(World w, int ticks, Func<bool>? done = null)
    {
        for (var i = 0; i < ticks && done?.Invoke() != true; i++) { w.Players[0].Stock[0] = 500; w.Animals.Clear(); w.Tick(); }
        if (done is not null) Assert.True(done(), "não terminou a tempo");
    }

    private static (int X, int Y) Tree(World w)
    {
        var p = w.Players[0];
        return (from y in Enumerable.Range(2, World.Size - 4) from x in Enumerable.Range(2, World.Size - 4)
                where w.NodeAt(x, y) == NodeKind.Tree && Enumerable.Range(0, 9).Count(i => w.CanWalk(x + i % 3 - 1, y + i / 3 - 1)) >= 4
                orderby PathFinder.Distance(x - p.SpotX, y - p.SpotY) select (x, y)).First();
    }

    private static void Same(World w) => Assert.Equal(w.Save(), World.Load(w.Save()).Save());
    private static void Teleport(Unit u, int x, int y) => (u.X, u.Y, u.FromX, u.FromY, u.Step, u.StepLength) = (x, y, x, y, 0, 0);

    [Fact]
    public void Arvore_so_da_madeira_depois_de_cair_e_o_resto_fica_no_chao()
    {
        var w = Start();
        var (x, y) = Tree(w);
        int all = w.AmountAt(x, y), before = w.Players[0].Stock[1];
        var u = w.Units[0];
        Assert.Null(w.Apply(0, new RtsCommand(CommandKind.Task, [u.Id], x, y)));
        Run(w, 2000, () => w.CutAt(x, y) > 30);
        Same(w);
        Assert.Equal((0, all, 0), (u.Amount, w.AmountAt(x, y), w.PiledBy(0)));
        Run(w, 2000, () => w.NodeAt(x, y) == NodeKind.None);
        Assert.Equal((0, all), (u.Amount, w.PileAt(x, y)));
        Run(w, 2000, () => u.Returning);
        Assert.Equal(all, u.Amount + w.PileAt(x, y));
        Assert.True(w.PileAt(x, y) > 0);
        Same(w);
        // Largado ali, alguém livre busca o que sobrou.
        w.Apply(0, new RtsCommand(CommandKind.Release, [u.Id]));
        Run(w, 4000, () => w.PiledBy(0) == 0 && w.Units.TrueForAll(o => o.Amount == 0));
        Assert.Equal(before + all, w.Players[0].Stock[1]);
    }

    [Fact]
    public void Tarefa_unica_nao_passa_para_a_arvore_do_lado()
    {
        var w = Start();
        var (x, y) = Tree(w);
        var trees = Count(w);
        Assert.Null(w.Apply(0, new RtsCommand(CommandKind.Task, [w.Units[0].Id], x, y)));
        Run(w, 5000);
        Assert.Equal(trees - 1, Count(w));
        Assert.All(w.Units, u => Assert.False(u.Single));
        static int Count(World w) => Enumerable.Range(0, World.Size * World.Size).Count(t => w.NodeAt(t % World.Size, t / World.Size) == NodeKind.Tree);
    }

    [Fact]
    public void Com_o_estoque_cheio_a_madeira_espera_no_chao()
    {
        var w = Start();
        var (x, y) = Tree(w);
        w.Apply(0, new RtsCommand(CommandKind.Task, [w.Units[0].Id], x, y));
        Run(w, 2000, () => w.PiledBy(0) > 0);
        w.Players[0].Stock[1] = 50_000_000;
        var left = w.PiledBy(0);
        Run(w, 1000);
        Assert.Equal(left, w.PiledBy(0) + w.Units.Sum(u => u.Amount));
    }

    [Fact]
    public void Construir_em_cima_empurra_a_madeira()
    {
        var w = Start();
        var (x, y) = Tree(w);
        w.Apply(0, new RtsCommand(CommandKind.Task, [w.Units[0].Id], x, y));
        Run(w, 2000, () => w.PileAt(x, y) > 0);
        foreach (var u in w.Units) w.Apply(0, new RtsCommand(CommandKind.Stop, [u.Id]));
        var wood = w.PiledBy(0);
        for (var i = 1; i < 5; i++) w.Players[0].Stock[i] = 500;
        Assert.Null(w.Apply(0, new RtsCommand(CommandKind.Place, [w.Units[0].Id], x, y, (int)BuildingKind.Torch)));
        Assert.Equal((0, wood), (w.PileAt(x, y), w.PiledBy(0)));
    }

    /// <summary>Uma fila de cabanas coladas, de fora a fora em um corredor fechado por água, mata ou o próprio tamanho dela.</summary>
    private static (World World, Building[] Row) Street(BuildingKind kind)
    {
        var w = Start();
        var p = w.Players[0];
        for (var i = 1; i < 5; i++) p.Stock[i] = 100_000;
        const int count = 9;
        var (x, y) = (from ty in Enumerable.Range(4, World.Size - 12) from tx in Enumerable.Range(4, World.Size - 30)
                      where Enumerable.Range(0, (2 * count + 2) * 8).All(i => w.CanWalk(tx - 1 + i % (2 * count + 2), ty - 3 + i / (2 * count + 2)) && w.GroundAt(tx - 1 + i % (2 * count + 2), ty - 3 + i / (2 * count + 2)) < Ground.Ford)
                      orderby PathFinder.Distance(tx - p.SpotX, ty - p.SpotY) select (tx, ty)).First();
        for (var i = 0; i < count; i++) Assert.Null(w.Apply(0, new RtsCommand(CommandKind.Place, [w.Units[0].Id], x + 2 * i, y, (int)kind)));
        var row = w.Buildings.Where(b => b.Kind == kind).ToArray();
        foreach (var b in row) b.Work = b.Spec.Work;
        return (w, row);
    }

    [Fact]
    public void Gente_passa_entre_as_casas_e_nunca_para_ali()
    {
        var (w, row) = Street(BuildingKind.Hut);
        var (middle, u) = (row[4], w.Units[0]);
        Teleport(u, middle.X, middle.Y + 3);
        Assert.Null(w.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], middle.X, middle.Y - 2)));
        var through = 0;
        Run(w, 200, () =>
        {
            if (w.BuildingAt(u.X, u.Y) is not { } b) return u.Order == Order.Idle;
            through++;
            Assert.False(u.Squeezing);
            Assert.True(u.Walking);
            Assert.NotEqual(0, w.LeanAt(u.X, u.Y));
            Assert.False(w.BuildingAt(u.FromX, u.FromY) == b && u.FromX != u.X); // nunca de um lado ao outro da casa
            return false;
        });
        Assert.True(through > 0);
        Assert.Equal((middle.X, middle.Y - 2), (u.X, u.Y));
        Assert.False(w.CanGraze(middle.X, middle.Y)); // o gado continua barrado
    }

    [Fact]
    public void Barricada_continua_fechando_o_caminho()
    {
        var w = Start();
        w.Players[0].Stock[1] = 500;
        var p = w.Players[0];
        var (x, y) = (from ty in Enumerable.Range(4, 180) from tx in Enumerable.Range(4, 180) where w.CanPlace(0, BuildingKind.Barricade, tx, ty) && w.CanWalk(tx, ty + 1) orderby PathFinder.Distance(tx - p.SpotX, ty - p.SpotY) select (tx, ty)).First();
        Assert.Null(w.Apply(0, new RtsCommand(CommandKind.Place, [w.Units[0].Id], x, y, (int)BuildingKind.Barricade)));
        Assert.False(w.CanBrush(World.At(x, y + 1), World.At(x, y)));
    }

    [Fact]
    public void Pressagio_mostra_quem_o_inimigo_escolheu_atacar()
    {
        var w = Start();
        while (w.ShieldLeft > 0) Run(w, 50);
        var group = new Party();
        group.People.Add(new Traveler { Face = 9000 });
        w.Welcome("p1", "Bia", group, 1, 0);
        w.Tick();
        int foe = w.Units.First(u => u.Owner == 1).Id, prey = w.Units.First(u => u.Owner == 0).Id;
        Assert.Null(w.Apply(1, new RtsCommand(CommandKind.Attack, [foe], Arg: prey)));
        Assert.Empty(w.Omens(0)); // sem fé, ninguém vê
        w.Players[0].Faith.Room = 1000;
        w.Players[0].Faith.Earned = 5000;
        w.Players[0].Faith.Reach = 10;
        Assert.True(w.Players[0].Faith.Level > 0);
        Assert.Equal(prey, Assert.Single(w.Omens(0)).Id);
        Assert.Empty(w.Omens(1));
    }

    [Fact]
    public void Vila_da_versao_anterior_continua_abrindo()
    {
        var w = Start();
        var old = w.Save()[..^6]; // sem madeira no chão, o que é novo ocupa seis zeros no fim
        old[0] = 16;
        Assert.Equal(w.Save(), World.Load(old).Save());
    }

    [Fact]
    public void Apagar_um_mundo_leva_as_copias_e_deixa_os_outros()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ezprotec-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = ChatStore.Open(dir, "1234");
            var planet = new Planet(7, WorldKind.Normal, Difficulty.Easy);
            planet.Join("a", "Ana");
            store.SaveVillage(planet.Save());
            store.SaveVillage(planet.Save(), planet.Id);
            store.KeepVillageCopy(planet.Save(), planet.Id);
            store.VillageLast = planet.Id;
            store.DeleteVillage(planet.Id);
            Assert.Equal(["vila.dat"], Directory.GetFiles(dir, "vila*").Select(f => Path.GetFileName(f)!));
            Assert.Equal("", store.VillageLast);
            store.DeleteVillage("");
            Assert.False(store.HasSoloVillage);
        }
        finally { Directory.Delete(dir, true); }
    }
}
