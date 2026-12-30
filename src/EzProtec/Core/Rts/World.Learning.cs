namespace EzProtec.Core.Rts;

public enum Tech : byte { Axes, Baskets, Rods, Sowing, Village, MetalTools, Irrigation, Granary, Carts, Masonry, DeepMines, Ropes, Bows, Nets, Clothes, Boats, Bridges }

/// <param name="Work">Passos de um estudioso sem experiência.</param>
/// <param name="Cost">Recursos pagos ao começar; só os saltos de era cobram.</param>
public sealed record TechSpec(string Name, string Help, int Work, int Era, Tech[] Needs, int[] Cost)
{
    /// <summary>A era a que esta pesquisa leva, ou 0.</summary>
    public int Leads { get; init; }
}

public static class Techs
{
    private static readonly int[] Free = [0, 0, 0, 0];

    /// <summary>Na ordem de <see cref="Tech"/>, que vai para o save: novas entram no fim.</summary>
    private static readonly TechSpec[] All =
    [
        new("Machados melhores", "Cortar árvores fica 25% mais rápido.", 1500, 0, [], Free),
        new("Cestos", "Cada colono carrega 5 a mais.", 1500, 0, [], Free),
        new("Vara de pesca", "Pescar fica 75% mais rápido.", 1500, 0, [], Free),
        new("Semeadura", "Libera as áreas de cultivo.", 2000, 0, [], Free),
        new("Vida em aldeia", "Salto de era: libera casa, oficina e novas pesquisas.", 5000, 0, [Tech.Axes, Tech.Baskets, Tech.Sowing], [120, 120, 40, 0]) { Leads = 1 },
        new("Ferramentas de metal", "Cortar e minerar ficam 25% mais rápidos.", 5000, 1, [Tech.Village], [0, 0, 0, 40]),
        new("Irrigação", "A plantação cresce 30% mais rápido.", 4500, 1, [Tech.Village], Free),
        new("Celeiro", "A comida guardada rende 50% mais.", 4500, 1, [Tech.Village], Free),
        new("Carrinho de mão", "Cada colono carrega mais 10.", 5000, 1, [Tech.Village], Free),
        new("Alvenaria", "Cada casa abriga mais 4 colonos.", 5000, 1, [Tech.Village], Free),
        new("Mina profunda", "Cada mina aceita 6 colonos e rende 30% mais.", 6500, 1, [Tech.MetalTools], Free),
        new("Cordas", "Capturar animais falha menos e gasta metade da comida.", 1500, 0, [], Free),
        new("Arcos", "Caçar de longe e 50% mais rápido.", 2000, 0, [Tech.Ropes], Free),
        new("Redes", "Pescar rende mais 50%.", 5000, 1, [Tech.Rods, Tech.Granary], [0, 0, 0, 0, 10]),
        new("Roupas quentes", "Todos trabalham 10% mais rápido.", 6000, 1, [Tech.Ropes, Tech.MetalTools], [0, 0, 0, 0, 20]),
        new("Barcos", "Libera o cais. De barco se pesca no fundo dos lagos e se atravessa a água.", 2500, 0, [Tech.Rods], Free),
        new("Pontes", "Pontes de madeira sobre rios e lagos.", 2500, 0, [Tech.Axes], Free),
    ];

    public static TechSpec Of(Tech tech) => All[(int)tech];
    public static int Count => All.Length;
}

/// <summary>Pesquisa da vila e experiência de cada colono.</summary>
public sealed partial class World
{
    // ---------- Pesquisa ----------

    /// <returns>Null se pode ser pesquisada; senão, o que falta.</returns>
    public string? WhyNotResearch(int player, Tech tech)
    {
        var p = Players[player];
        var spec = Techs.Of(tech);
        if (CenterOf(player) is null) return p.Knows(tech) ? "Já pesquisada." : "A pesquisa é feita na sua vila.";
        if (p.Knows(tech)) return "Já pesquisada.";
        var missing = spec.Needs.Where(n => !p.Knows(n)).Select(n => Techs.Of(n).Name).ToArray();
        if (missing.Length > 0) return "Falta: " + string.Join(", ", missing) + ".";
        if (spec.Leads > 0 && p.Units < Rules.AdvanceUnits) return $"Precisa de {Rules.AdvanceUnits} colonos.";
        return p.Progress[(int)tech] > 0 || p.CanPay(spec.Cost) ? null : "Faltam recursos.";
    }

    private string? Research(int player, Tech tech)
    {
        var p = Players[player];
        if (WhyNotResearch(player, tech) is { } reason)
        {
            if (CenterOf(player) is null || p.Knows(tech) || Techs.Of(tech).Needs.All(p.Knows)) return reason;
            p.Plan.Clear();
            // Falta algo antes: tudo o que ela pede entra na fila, com ela no fim.
            p.Plan.AddRange(NeedsOf(player, tech));
            p.Research = null;
            FollowPlan(player);
            return null;
        }
        p.Plan.Clear();
        // Trocar de pesquisa não perde o que já foi feito nem cobra de novo.
        if (p.Progress[(int)tech] == 0) { p.Pay(Techs.Of(tech).Cost); p.Progress[(int)tech] = 1; }
        p.Research = tech;
        if (!Buildings.Exists(b => b.Owner == player && b.Done && b.Kind == BuildingKind.School)) Notices.Add((player, "Falta uma Casa do saber pronta para alguém estudar."));
        return null;
    }

    /// <summary>O que falta saber para chegar a uma pesquisa, terminando nela.</summary>
    public List<Tech> NeedsOf(int player, Tech tech)
    {
        List<Tech> all = [];
        void Visit(Tech t)
        {
            if (Players[player].Knows(t) || all.Contains(t)) return;
            foreach (var need in Techs.Of(t).Needs) Visit(need);
            all.Add(t);
        }
        Visit(tech);
        return all;
    }

    private void FollowPlans() { for (var i = 0; i < Players.Count; i++) if (Players[i] is { Research: null, Plan.Count: > 0 }) FollowPlan(i); }

    /// <summary>Começa a da fila que já dá para estudar e está mais adiantada; se nenhuma dá, espera.</summary>
    private void FollowPlan(int player)
    {
        var p = Players[player];
        p.Plan.RemoveAll(p.Knows);
        var next = p.Plan.Where(t => WhyNotResearch(player, t) is null).OrderByDescending(t => (long)p.Progress[(int)t] * 1000 / Techs.Of(t).Work).Select(t => (Tech?)t).FirstOrDefault();
        if (next is not { } tech) return;
        p.Plan.Remove(tech);
        if (p.Progress[(int)tech] == 0) { p.Pay(Techs.Of(tech).Cost); p.Progress[(int)tech] = 1; }
        p.Research = tech;
    }

    internal void Learn(int player, Tech tech)
    {
        var p = Players[player];
        p.Known |= 1 << (int)tech;
        p.Progress[(int)tech] = Techs.Of(tech).Work;
        if (p.Research == tech) p.Research = null;
        if (Techs.Of(tech).Leads is > 0 and var era) { p.Era = Math.Max(p.Era, era); MapVersion++; }
        Recount();
    }

    private void Study(Unit u)
    {
        var p = Players[u.Owner];
        if (FindBuilding(u.Target) is not { Done: true } school || p.Research is not { } tech) { u.Wants = NodeKind.None; Rest(u); return; }
        var goal = new NearRect(school.X, school.Y, school.Spec.Size, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            if (u.Tried) Rest(u); else GoTo(u, goal);
            return;
        }
        u.Working = true;
        u.Tried = false;
        p.Progress[(int)tech] += Effort(u, Duty.Study);
        if (p.Progress[(int)tech] < Techs.Of(tech).Work) return;
        Learn(u.Owner, tech);
        Notices.Add(new(u.Owner, Techs.Of(tech).Leads is > 0 and var era ? $"Sua vila chegou à era {Rules.Eras[era]}!" : $"Pesquisa pronta: {Techs.Of(tech).Name}.{(p.Plan.Count > 0 ? "" : " Escolha a próxima.")}", NewsKind.Research, -1));
    }

    // ---------- Habilidades ----------

    /// <summary>
    /// Quantos passos de trabalho este passo valeu, contando experiência, tecnologias e fome. As sobras ficam para o próximo.
    /// </summary>
    private int Effort(Unit u, Duty duty)
    {
        var p = Players[u.Owner];
        if (duty != Duty.Guard && Resting(u.Owner)) return 0;
        u.Experience[(int)duty] = Math.Min(Unit.MaxExperience, u.Experience[(int)duty] + (2 + u.InterestIn(duty)) * (u.Has(Gift.Genius) ? 2 : 1));
        var speed = 100 + 5 * u.SkillIn(duty) + duty switch
        {
            Duty.Chop => (p.Knows(Tech.Axes) ? 25 : 0) + (p.Knows(Tech.MetalTools) ? 25 : 0),
            Duty.Fish => (p.Knows(Tech.Rods) ? 75 : 0) + (p.Knows(Tech.Nets) ? 50 : 0),
            Duty.Hunt or Duty.Guard => p.Knows(Tech.Bows) ? 50 : 0,
            Duty.Mine => (p.Knows(Tech.MetalTools) ? 25 : 0) + (p.Knows(Tech.DeepMines) && u.Order == Order.Mine ? 30 : 0),
            _ => 0,
        } + (p.Workshop && duty is not (Duty.Build or Duty.Study or Duty.Animals or Duty.Hunt or Duty.Guard) ? 40 : 0) + (p.Knows(Tech.Clothes) ? 10 : 0) + (p.Faith.ChaseLeft > 0 && duty is (Duty.Hunt or Duty.Guard) ? 100 : 0);
        if (duty != Duty.Guard && IsDark(u.X, u.Y)) speed = speed * 3 / 4;
        if (u.Child || duty == Duty.Study && p.Faith.Follows(Doctrine.Devotion)) speed /= 2;
        if (duty != Duty.Guard) speed = speed * Zeal(p) / 100;
        u.Spare += u.Hungry ? speed / 2 : speed;
        var steps = u.Spare / 100;
        u.Spare %= 100;
        return steps;
    }

    /// <summary>Gostos de quem chega adulto à vila: uma ou duas tarefas preferidas, uma delas às vezes uma paixão.</summary>
    private void GiveInterests(Unit u)
    {
        var dice = MapGenerator.Hash(Seed + 41, u.Id, 5);
        u.Interests = 0;
        u.SetInterest((Duty)(dice % Rules.DutyCount), dice / 7 % 3 == 0 ? 2 : 1);
        var second = (Duty)(dice / 64 % Rules.DutyCount);
        if (dice / 1024 % 3 > 0 && u.InterestIn(second) == 0) u.SetInterest(second, 1);
    }
}
