namespace EzProtec.Core.Rts;

public enum AlertLevel : byte { Notice, Warning, Danger }

/// <summary>Algo que pede atenção agora. Some sozinho quando se resolve.</summary>
/// <param name="Tile">Para onde olhar, ou -1.</param>
public readonly record struct Alert(AlertLevel Level, string Text, int Tile = -1)
{
    /// <summary>Em vez de um lugar: o viajante que espera resposta.</summary>
    public const int Guest = -2, Trade = -3;
}

/// <summary>Quem foge do perigo, e o que a vila precisa saber.</summary>
public sealed partial class World
{
    private const int FearRange = 70, PreyFear = 150, SafeFrom = 170;

    /// <summary>Mostra o "!": percebeu o perigo e está fugindo ou lutando.</summary>
    public bool InDanger(Unit u) => u.Order is Order.Flee or Order.Fight or Order.Attack || u.Struck > Time || u.Alarm > Time && u.Order == Order.Hunt && FindAnimal(u.Target) is { Fierce: true };

    /// <summary>Quem enfrenta em vez de fugir: guardas, caçadores com arco e quem foi mandado atrás da fera.</summary>
    private bool Stands(Unit u) => u.Job == Duty.Guard || u.Job == Duty.Hunt && Players[u.Owner].Knows(Tech.Bows) || u.Order is Order.Hunt or Order.Fight && FindAnimal(u.Target) is { Fierce: true };

    /// <summary>Preso à área exclusiva, não larga o trabalho nem para se salvar.</summary>
    public bool IsBound(Unit u) => u.Job is not null && KindOf(u.Job) != ZoneKind.None && Players[u.Owner].Zones[(int)KindOf(u.Job)].Count > 0 && LevelFor(u) == AreaLevel.Exclusive;

    /// <summary>Uma ordem direta de ficar ou de ir a algum lugar vale mais que o medo.</summary>
    private bool MayFlee(Unit u) => !(Stands(u) || u.Halted || IsBound(u) || u.Boat != 0 || !u.Auto && u.Order is Order.Move or Order.Board or Order.Mount || u.Order == Order.Leave);

    /// <summary>Está atrás de gente agora.</summary>
    private bool Menaces(Animal a) => a is { Fierce: true, Dead: false } && (IsAngry(a) ? !a.Human || Time >= a.NextMove : a.Kind == AnimalKind.Jaguar && a.Prey != 0 && Units.Exists(u => u.Id == a.Prey));

    private void SpreadAlarm()
    {
        foreach (var a in Animals)
        {
            if (!Menaces(a)) continue;
            foreach (var u in Units)
            {
                if (u.Boat != 0 || u.Mounted || u.Inside || u.Order is Order.Leave or Order.Flee) continue;
                var d = PathFinder.Distance(u.X - a.X, u.Y - a.Y);
                if (d > (u.Id == a.Prey ? PreyFear : FearRange)) continue;
                u.Alarm = Time + 3 * LookEvery;
                if (!MayFlee(u)) continue;
                // De um maluco sozinho, um adulto inteiro não corre.
                if (a.Kind != AnimalKind.Madman || u.Child || u.Health <= Unit.MaxHealth / 2) StartFleeing(u);
                else if (d <= 50) Charge(u, a);
            }
        }
    }

    private static void StartFleeing(Unit u)
    {
        if (u.Order == Order.Flee) return;
        var (wants, auto) = (u.Wants, u.Auto);
        Give(u, Order.Flee, -1);
        // Coletava por ordem: volta a isso depois.
        if (auto) (u.Wants, u.Auto) = (NodeKind.None, false); else u.Wants = wants;
    }

    /// <summary>Corre para longe do perigo, de preferência para perto de um guarda, até ele passar ou ficar longe.</summary>
    private void Flee(Unit u)
    {
        (int X, int Y)? found = null;
        var near = SafeFrom;
        foreach (var a in Animals) if (Menaces(a) && PathFinder.Distance(a.X - u.X, a.Y - u.Y) is var d && d < near) (found, near) = ((a.X, a.Y), d);
        if (_atWar) foreach (var o in Units) if (Menaces(o, u) && PathFinder.Distance(o.X - u.X, o.Y - u.Y) is var d && d < near) (found, near) = ((o.X, o.Y), d);
        if (found is not { } threat) { Rest(u); return; }
        u.Alarm = Time + 3 * LookEvery;
        if (_paths.Spent >= SearchBudget || Time < u.NextLook) return;
        const int run = 9;
        var guard = Units.Where(o => o.Owner == u.Owner && o.Job == Duty.Guard).MinBy(o => (PathFinder.Distance(o.X - u.X, o.Y - u.Y), o.Id));
        Span<int> tried = stackalloc int[3];
        for (var attempt = 0; attempt < 3; attempt++)
        {
            int best = -1, top = near;
            for (var i = 0; i < 24; i++)
            {
                // A borda de um quadrado em volta: 24 rumos.
                var (dx, dy) = (i / 6) switch { 0 => (-run + i % 6 * 3, -run), 1 => (run, -run + i % 6 * 3), 2 => (run - i % 6 * 3, run), _ => (-run, run - i % 6 * 3) };
                int x = u.X + dx, y = u.Y + dy;
                if (!Inside(x, y) || !CanWalk(x, y) || _ground[At(x, y)] >= Ground.Shallow || tried[..attempt].Contains(At(x, y) + 1)) continue;
                if (PathFinder.Distance(u.X + dx / 3 - threat.X, u.Y + dy / 3 - threat.Y) < near) continue; // passaria por ele
                var score = PathFinder.Distance(x - threat.X, y - threat.Y) - (guard is null ? 0 : (PathFinder.Distance(x - guard.X, y - guard.Y) - PathFinder.Distance(u.X - guard.X, u.Y - guard.Y)) / 2);
                if (score > top) (best, top) = (At(x, y), score);
            }
            if (best < 0) break;
            tried[attempt] = best + 1;
            var goal = new NearRect(best % Size, best / Size, 1, 1);
            if (!Route(u, ref goal, 250)) continue;
            u.PathAt = 0;
            if (u.Path.Count > 6) u.Path.RemoveRange(6, u.Path.Count - 6); // olha de novo logo adiante
            return;
        }
        u.ClearPath();
        u.NextLook = Time + 5; // encurralado
    }

    // ---------- Estoque ----------

    /// <summary>Não cabe mais nada desse recurso.</summary>
    public bool IsFull(int player, Resource resource) => Players[player].Held((int)resource) >= Players[player].Space;

    private bool NoSpaceFor(int player, Duty duty) => duty switch
    {
        Duty.Grow or Duty.Fruit or Duty.Fish => IsFull(player, Resource.Food),
        Duty.Chop => IsFull(player, Resource.Wood),
        Duty.Mine => IsFull(player, Resource.Stone) && IsFull(player, Resource.Metal),
        _ => false,
    };

    // ---------- Avisos ----------

    public List<Alert> Alerts(int player)
    {
        List<Alert> alerts = [];
        var p = Players[player];
        var mine = Units.FindAll(u => u.Owner == player);
        foreach (var a in Animals)
        {
            if (a is not { Kind: AnimalKind.Jaguar, Dead: false }) continue;
            if (IsAngry(a) && mine.Exists(u => PathFinder.Distance(u.X - a.X, u.Y - a.Y) < 300)) alerts.Add(new(AlertLevel.Danger, "Onça furiosa", a.Tile));
            else if (a.Warned && mine.Find(u => u.Id == a.Prey) is { } prey) alerts.Add(new(AlertLevel.Danger, $"Onça atrás de {PersonOf(prey).Name}", prey.Tile));
            else if (a.Appetite >= HungryJaguar && !FarFromPeople(a.Tile, SafeDistance + Sight)) alerts.Add(new(AlertLevel.Warning, "Onça faminta por perto", a.Tile));
        }
        if (Animals.FindAll(a => a is { Human: true, Dead: false } && IsAngry(a)) is { Count: > 0 } raid && CenterOf(player) is not null)
            alerts.Add(new(AlertLevel.Danger, raid[0].Kind == AnimalKind.Madman ? "Maluco da clava" : raid.Count == 1 ? "Saqueador" : $"Ataque: {raid.Count} saqueadores", raid[0].Tile));
        for (var i = 0; i < Players.Count; i++)
            if (AtWar(player, i)) alerts.Add(new(AlertLevel.Danger, $"Guerra com {Players[i].Name}", (Units.Find(u => u.Owner == i && u.Order is Order.Attack or Order.Plunder or Order.Convert && u.Owner == i) ?? Units.Find(u => u.Owner == i))?.Tile ?? -1));
        foreach (var o in Offers) if (o.To == player) alerts.Add(new(AlertLevel.Warning, $"{Players[o.From].Name} propõe uma troca", Alert.Trade));
        var gushing = mine.FindAll(u => u.Gushing);
        if (gushing.Count > 0) alerts.Add(new(AlertLevel.Danger, gushing.Count == 1 ? $"{PersonOf(gushing[0]).Name} está sangrando muito" : $"{gushing.Count} sangrando muito", gushing[0].Tile));
        if (p.Guest is { } guest) alerts.Add(new(AlertLevel.Warning, $"{Person.From(guest.Face, guest.Name).Name} quer morar aqui", Alert.Guest));
        if (mine.Find(u => u.Alarm > Time && IsBound(u)) is { } stuck) alerts.Add(new(AlertLevel.Danger, $"{PersonOf(stuck).Name} não vai fugir: área exclusiva", stuck.Tile));
        var hurt = mine.FindAll(u => u.Health <= Unit.MaxHealth / 2);
        if (hurt.Count > 0) alerts.Add(new(AlertLevel.Warning, hurt.Count == 1 ? $"{PersonOf(hurt[0]).Name}: ferimento grave" : $"{hurt.Count} feridos", hurt[0].Tile));
        if (p.Starving) alerts.Add(new(AlertLevel.Danger, "Passando fome", mine.Find(u => u.Hungry)?.Tile ?? -1));
        else if (mine.Count > 0 && p.Stock[(int)Resource.Food] < mine.Count * Math.Max(1, 1200 / p.MealTicks)) alerts.Add(new(AlertLevel.Warning, "Pouca comida"));
        string[] full = [.. Enumerable.Range(0, Rules.ResourceNames.Length).Where(i => IsFull(player, (Resource)i)).Select(i => Rules.ResourceNames[i].ToLowerInvariant())];
        if (full.Length > 0) alerts.Add(new(AlertLevel.Notice, "Sem espaço: " + string.Join(", ", full)));
        if (Animals.Find(a => a.Owner == player && !a.Dead && a.LedBy == 0 && a.Loose >= 2 * HerdPass) is { } loose) alerts.Add(new(AlertLevel.Notice, $"{loose.Spec.Name} fora do cercado", loose.Tile));
        if (CenterOf(player) is not null)
        {
            if (p.Mood < Moods.Strike) alerts.Add(new(AlertLevel.Danger, "A vila parou de trabalhar"));
            else if (p.Mood < Moods.Low) alerts.Add(new(AlertLevel.Warning, "Vila insatisfeita"));
            if (p.Grief > 0 && !mine.Exists(u => u.Ruler)) alerts.Add(new(AlertLevel.Warning, "Vila sem rei"));
        }
        alerts.Sort((a, b) => b.Level.CompareTo(a.Level));
        return alerts;
    }
}
