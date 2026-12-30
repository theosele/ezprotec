using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Profissões, áreas com prioridade, guardas e famílias.</summary>
public sealed class ColonistTests
{
    private static World Start(uint seed = 7)
    {
        var world = new World(seed, level: Difficulty.Easy) { SpareSpace = 1_000_000 };
        world.Join("p0", "Ana");
        world.Tick();
        world.Animals.Clear();
        return world;
    }

    private static void Run(World world, int ticks) { for (var i = 0; i < ticks; i++) { world.Players[0].Stock[0] = Math.Max(world.Players[0].Stock[0], 300); world.Tick(); } }
    private static string? Employ(World world, Duty duty, params int[] ids) => world.Apply(0, new RtsCommand(CommandKind.Employ, ids, X: 1, Arg: (int)duty));

    /// <summary>Um retângulo da vila com esse tanto de casas do recurso, e a área que ficou marcada nele.</summary>
    private static Area Mark(World world, ZoneKind kind, int x1, int y1, int x2, int y2)
    {
        var before = world.Areas.Select(a => a.Id).ToHashSet();
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Zone, X: x1, Y: y1, X2: x2, Y2: y2, Arg: (int)kind)));
        return world.Areas.Single(a => !before.Contains(a.Id));
    }

    /// <summary>Um bloco 5 por 5 com poucas árvores, todas ao alcance, não muito longe da vila.</summary>
    private static (int X, int Y) FewTrees(World world)
    {
        var p = world.Players[0];
        return (from y in Enumerable.Range(6, World.Size - 12) from x in Enumerable.Range(6, World.Size - 12)
                let trees = Enumerable.Range(0, 25).Where(i => world.NodeAt(x + i % 5, y + i / 5) == NodeKind.Tree).ToArray()
                where trees.Length is >= 1 and <= 3 && Enumerable.Range(0, 25).All(i => world.GroundAt(x + i % 5, y + i / 5) < Ground.Ford)
                    && trees.All(i => Enumerable.Range(0, 9).Count(n => world.CanWalk(x + i % 5 + n % 3 - 1, y + i / 5 + n / 3 - 1)) >= 6)
                orderby PathFinder.Distance(x - p.SpotX, y - p.SpotY) select (x, y)).First();
    }

    [Theory, InlineData(Duty.Chop, Resource.Wood), InlineData(Duty.Fruit, Resource.Food), InlineData(Duty.Mine, Resource.Stone)]
    public void Quem_tem_profissao_trabalha_sem_area_nenhuma(Duty duty, Resource resource)
    {
        var world = Start();
        var u = world.Units[0];
        Assert.Null(Employ(world, duty, u.Id));
        var p = world.Players[0];
        int Have() => duty == Duty.Mine ? p.Stock[2] + p.Stock[3] : p.Stock[(int)resource];
        var before = Have();
        for (var i = 0; i < 1500 && Have() <= before; i++) world.Tick();
        Assert.True(Have() > before);
        Assert.True(u.SkillIn(duty) > 0 || u.Experience[(int)duty] > 0);
        Assert.All(world.Units.Skip(1), o => Assert.Equal(Order.Idle, o.Order)); // os outros seguem esperando áreas
    }

    [Theory, InlineData(AreaLevel.Preferred), InlineData(AreaLevel.Important), InlineData(AreaLevel.Exclusive)]
    public void Lenhador_so_sai_da_area_se_ela_deixar(AreaLevel level)
    {
        var world = Start();
        var (x, y) = FewTrees(world);
        var area = Mark(world, ZoneKind.Chop, x, y, x + 4, y + 4);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.AreaLevel, Arg: area.Id, X: (int)level)));
        var u = world.Units[0];
        Employ(world, Duty.Chop, u.Id);
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Assign, [u.Id], Arg: area.Id, X: 1)));
        Assert.Equal(area.Id, u.Area);
        var (inside, outside) = (0, 0);
        for (var i = 0; i < 2300; i++)
        {
            Run(world, 1);
            if (u is not { Order: Order.Gather, Returning: false, Target: >= 0 }) continue;
            if (world.AreaAt(u.Target % World.Size, u.Target / World.Size) == area) inside++; else outside++;
            if (outside > 0 && level == AreaLevel.Preferred) break;
        }
        Assert.True(inside > 0);
        Assert.Equal(level == AreaLevel.Preferred, outside > 0);

        // Uma obra tira de lá quem está na importante, mas não quem está na exclusiva.
        if (level == AreaLevel.Preferred) return;
        world.Players[0].Stock[1] = 500;
        var builder = world.Units[1];
        var p = world.Players[0];
        var spot = (from dy in Enumerable.Range(-12, 24) from dx in Enumerable.Range(-12, 24) where world.CanPlace(0, BuildingKind.Hut, p.SpotX + dx, p.SpotY + dy) select (p.SpotX + dx, p.SpotY + dy)).First();
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Place, [builder.Id], spot.Item1, spot.Item2, (int)BuildingKind.Hut)));
        world.Apply(0, new RtsCommand(CommandKind.Stop, [.. world.Units.Skip(1).Select(o => o.Id)]));
        var helped = false;
        for (var i = 0; i < 600; i++) { Run(world, 1); helped |= u.Order == Order.Build; }
        Assert.Equal(level == AreaLevel.Important, helped);
    }

    [Fact]
    public void Areas_encostadas_viram_uma_e_somem_quando_apagadas()
    {
        var world = Start();
        var p = world.Players[0];
        var first = Mark(world, ZoneKind.Guard, p.SpotX - 10, p.SpotY - 5, p.SpotX - 6, p.SpotY + 5);
        var second = Mark(world, ZoneKind.Guard, p.SpotX + 6, p.SpotY - 5, p.SpotX + 10, p.SpotY + 5);
        var u = world.Units[0];
        world.Apply(0, new RtsCommand(CommandKind.Assign, [u.Id], Arg: second.Id, X: 1));
        Assert.Equal((Duty.Guard, second.Id), (u.Job!.Value, u.Area));
        world.Apply(0, new RtsCommand(CommandKind.Zone, X: p.SpotX - 5, Y: p.SpotY, X2: p.SpotX + 5, Y2: p.SpotY, Arg: (int)ZoneKind.Guard));
        Assert.Same(first, Assert.Single(world.Areas));
        Assert.Equal((first.Id, 55 + 55 + 11), (u.Area, first.Count));
        Assert.Equal(first.Count, p.Zones[(int)ZoneKind.Guard].Count);
        Assert.NotNull(world.WatchAt(p.SpotX, p.SpotY)); // por cima da fogueira

        // As de trabalho ficam em outra camada.
        world.Apply(0, new RtsCommand(CommandKind.Zone, X: p.SpotX - 10, Y: p.SpotY - 5, X2: p.SpotX + 10, Y2: p.SpotY + 5, Arg: (int)ZoneKind.Chop));
        Assert.Equal(2, world.Areas.Count());

        var copy = World.Load(world.Save());
        Assert.Equal(world.Save(), copy.Save());
        Assert.Equal((Duty.Guard, first.Id), (copy.Units[0].Job!.Value, copy.Units[0].Area));

        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.EraseArea, Arg: first.Id)));
        Assert.Equal((0, ZoneKind.Chop), (u.Area, Assert.Single(world.Areas).Kind));
        world.Apply(0, new RtsCommand(CommandKind.Zone, X: 0, Y: 0, X2: World.Size - 1, Y2: World.Size - 1));
        Assert.Empty(world.Areas);
    }

    [Fact]
    public void A_vila_escolhe_o_melhor_e_dispensa_o_pior()
    {
        var world = Start();
        world.Units[1].Experience[(int)Duty.Chop] = 30_000;
        foreach (var u in world.Units) (u.Interests, u.Gift) = (0, Gift.None);
        Assert.Null(Employ(world, Duty.Chop));
        Assert.Equal(Duty.Chop, world.Units[1].Job);
        Assert.Null(Employ(world, Duty.Chop));
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Employ, X: -1, Arg: (int)Duty.Chop)));
        Assert.Equal(world.Units[1], Assert.Single(world.Units, u => u.Job == Duty.Chop));
        Employ(world, Duty.Guard);
        Employ(world, Duty.Guard);
        Assert.NotNull(Employ(world, Duty.Guard)); // todos já têm
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Employ, [world.Units[1].Id], X: 1, Arg: -1)));
        Assert.Null(world.Units[1].Job);
    }

    [Fact]
    public void Nome_pode_ser_trocado_e_nao_se_repete()
    {
        var world = Start();
        var u = world.Units[0];
        Assert.Null(world.Apply(0, new RtsCommand(CommandKind.Rename, [u.Id], Text: "  Zé  ")));
        Assert.Equal("Zé", world.PersonOf(u).Name);
        foreach (var bad in (string?[])[null, "", "   ", "nome comprido demais", "a\nb"]) Assert.NotNull(world.Apply(0, new RtsCommand(CommandKind.Rename, [u.Id], Text: bad)));
        Assert.Equal("Zé", world.PersonOf(World.Load(world.Save()).Units[0]).Name);
        for (uint seed = 0; seed < 30; seed++) Assert.Equal(3, Start(seed).Units.Select(world.PersonOf).Select(p => p.Name).Distinct().Count());
    }

    // ---------- Guardas ----------

    /// <summary>Um guarda junto da vila e uma onça a certa distância dela.</summary>
    private static (World World, Unit Guard, Animal Jaguar) Post(int away)
    {
        var world = Start();
        var p = world.Players[0];
        Employ(world, Duty.Guard, world.Units[0].Id);
        var (x, y) = (from ty in Enumerable.Range(4, World.Size - 8) from tx in Enumerable.Range(4, World.Size - 8)
                      where Enumerable.Range(0, 25).All(i => world.CanGraze(tx + i % 5 - 2, ty + i / 5 - 2)) && PathFinder.Distance(tx - p.SpotX, ty - p.SpotY) >= away
                      orderby PathFinder.Distance(tx - p.SpotX, ty - p.SpotY), ty, tx select (tx, ty)).First();
        return (world, world.Units[0], world.Put(AnimalKind.Jaguar, x, y));
    }

    [Fact]
    public void Guarda_ronda_a_vila_sem_se_afastar()
    {
        var world = Start();
        var u = world.Units[0];
        Employ(world, Duty.Guard, u.Id);
        HashSet<int> places = [];
        for (var i = 0; i < 1500; i++)
        {
            Run(world, 1);
            places.Add(World.At(u.X, u.Y));
            Assert.True(world.Buildings.Min(b => PathFinder.Distance(b.X - u.X, b.Y - u.Y)) < 250);
        }
        Assert.True(places.Count > 30);
        Assert.False(u.Loafing);
    }

    [Theory, InlineData(AreaLevel.Preferred, true, true), InlineData(AreaLevel.Important, false, true), InlineData(AreaLevel.Exclusive, false, false)]
    public void Guarda_sai_da_area_conforme_a_prioridade(AreaLevel level, bool forSight, bool forAttack)
    {
        foreach (var attack in (bool[])[false, true])
        {
            var (world, guard, jaguar) = Post(170);
            var (x, y) = (jaguar.X, jaguar.Y);
            var p = world.Players[0];
            var area = Mark(world, ZoneKind.Guard, p.SpotX - 4, p.SpotY - 4, p.SpotX + 4, p.SpotY + 4);
            world.Apply(0, new RtsCommand(CommandKind.AreaLevel, Arg: area.Id, X: (int)level));
            world.Apply(0, new RtsCommand(CommandKind.Assign, [guard.Id], Arg: area.Id, X: 1));
            jaguar.AvoidUntil = world.Time + 200; // só interessa o que o guarda decide depois
            Run(world, 200);
            Assert.NotNull(world.WatchAt(guard.X, guard.Y));
            (jaguar.X, jaguar.Y) = (jaguar.FromX, jaguar.FromY) = (x, y); // ela já ia embora para a toca
            jaguar.StepLength = jaguar.Step = 0;
            jaguar.Path.Clear();
            // Sem ataque, só um guarda que a vê se mexe; com ataque, a distância não importa.
            if (!attack) { (guard.X, guard.Y) = (guard.FromX, guard.FromY) = (jaguar.X - 2, jaguar.Y); guard.StepLength = guard.Step = 0; world.Apply(0, new RtsCommand(CommandKind.Release, [guard.Id])); }
            else (jaguar.Prey, jaguar.Warned, jaguar.GiveUpAt) = (world.Units[1].Id, true, world.Time + 900);
            var fought = false;
            for (var i = 0; i < 25 && !fought; i++) { world.Tick(); fought = guard.Order == Order.Fight; }
            Assert.True((attack ? forAttack : forSight) == fought, $"{level}, ataque {attack}: onça em {jaguar.X},{jaguar.Y}, guarda {guard.X},{guard.Y}, centro {p.SpotX},{p.SpotY}, área {area.Count}, {world.FindArea(guard.Area)?.Level}");
        }
    }

    [Fact]
    public void Guarda_expulsa_a_onca_e_volta()
    {
        var (world, guard, jaguar) = Post(140);
        (guard.X, guard.Y) = (guard.FromX, guard.FromY) = (jaguar.X - 2, jaguar.Y);
        guard.StepLength = guard.Step = 0;
        Run(world, 600);
        Assert.Contains(world.Notices, n => n.Text.Contains("espantou") || n.Text.Contains("irritou"));
        Assert.True(jaguar.Dead || PathFinder.Distance(jaguar.X - guard.X, jaguar.Y - guard.Y) > 60 || !world.Units.Contains(guard));
        guard = world.Units.Find(u => u == guard) ?? world.Units[0];
        Run(world, 900);
        Assert.NotEqual(Order.Fight, guard.Order);
    }

    [Fact]
    public void Guarda_fica_onde_o_jogador_manda()
    {
        var world = Start();
        var p = world.Players[0];
        var u = world.Units[0];
        Employ(world, Duty.Guard, u.Id);
        var (x, y) = (from dy in Enumerable.Range(-14, 28) from dx in Enumerable.Range(-14, 28)
                      where Enumerable.Range(0, 9).All(i => world.CanGraze(p.SpotX + dx + i % 3 - 1, p.SpotY + dy + i / 3 - 1)) orderby PathFinder.Distance(dx, dy) descending select (p.SpotX + dx, p.SpotY + dy)).First();
        world.Apply(0, new RtsCommand(CommandKind.Order, [u.Id], x, y));
        Run(world, 400);
        for (var i = 0; i < 500; i++) { Run(world, 1); Assert.True(PathFinder.Distance(u.X - x, u.Y - y) <= 20); }
        world.Apply(0, new RtsCommand(CommandKind.Release, [u.Id]));
        Assert.Equal(-1, u.Post);
    }

    [Fact]
    public void Cacador_escolhe_a_presa_mas_nunca_cavalo_nem_onca()
    {
        var world = Start();
        var p = world.Players[0];
        Employ(world, Duty.Hunt, world.Units[0].Id);
        var goal = (from dy in Enumerable.Range(-12, 24) from dx in Enumerable.Range(-12, 24) where world.CanGraze(p.SpotX + dx, p.SpotY + dy) && PathFinder.Distance(dx, dy) > 60 select (p.SpotX + dx, p.SpotY + dy)).First();
        var horse = world.Put(AnimalKind.Horse, goal.Item1, goal.Item2);
        horse.Age = horse.Spec.Grow;
        Run(world, 300);
        Assert.NotEqual(Order.Hunt, world.Units[0].Order);
        Assert.Equal(horse.Spec.Health, horse.Health);
        var sheep = world.Put(AnimalKind.Sheep, goal.Item1, goal.Item2);
        sheep.Age = sheep.Spec.Grow;
        for (var i = 0; i < 2500 && !sheep.Dead; i++) Run(world, 1);
        Assert.True(sheep.Dead);
        for (var i = 0; i < 1500 && p.Stock[Item.Meat] == 0; i++) Run(world, 1);
        Assert.True(p.Stock[Item.Meat] > 0);
    }

    // ---------- Famílias ----------

    [Fact]
    public void Bebe_nasce_depois_que_o_casal_entra_na_cabana_e_parece_com_os_dois()
    {
        var born = 0;
        for (uint seed = 0; seed < 8; seed++)
        {
            var world = Start(seed);
            var p = world.Players[0];
            for (var i = 0; i < 5; i++) { p.Stock[0] = 500; world.Apply(0, new RtsCommand(CommandKind.Train, Arg: world.CenterOf(0)!.Id)); Run(world, 130); }
            p.Stock[1] = 500;
            var spot = (from dy in Enumerable.Range(-9, 18) from dx in Enumerable.Range(-9, 18) where world.CanPlace(0, BuildingKind.Hut, p.SpotX + dx, p.SpotY + dy) select (p.SpotX + dx, p.SpotY + dy)).First();
            world.Apply(0, new RtsCommand(CommandKind.Place, [world.Units[0].Id], spot.Item1, spot.Item2, (int)BuildingKind.Hut));
            Unit[] inside = [];
            for (var i = 0; i < 4500 && !world.Units.Exists(u => u.Child); i++)
            {
                Run(world, 1);
                if (world.Units.FindAll(u => u.Inside) is { Count: 2 } couple) inside = [.. couple];
                if (i == 2000) Assert.Equal(world.Save(), World.Load(world.Save()).Save());
            }
            if (world.Units.Find(u => u.Child) is not { } child) continue; // pode não haver casal
            born++;
            Assert.Equal(2, inside.Length);
            var (kid, a, b) = (world.PersonOf(child), world.PersonOf(inside[0]), world.PersonOf(inside[1]));
            Assert.NotEqual(a.Woman, b.Woman);
            Assert.InRange(kid.Skin, Math.Min(a.Skin, b.Skin), Math.Max(a.Skin, b.Skin));
            Assert.Contains(kid.Hair, (int[])[a.Hair, b.Hair]);
            Assert.Equal((a.Woman ? inside[0] : inside[1]).Face, child.Mother);
            Assert.All(inside, u => Assert.False(u.Inside));
        }
        Assert.True(born >= 4);
    }
}
