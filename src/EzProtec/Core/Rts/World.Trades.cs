namespace EzProtec.Core.Rts;

/// <summary>Um talento de nascença, raro e sempre bom.</summary>
public enum Gift : byte { None, Strong, Swift, Brave, Genius }

/// <summary>Profissões: quem tem uma trabalha nela por conta própria, com ou sem área marcada. Ninguém fica impedido de fazer o resto.</summary>
public sealed partial class World
{
    /// <summary>Até onde se procura trabalho fora das áreas, a partir do lugar de entrega mais próximo; e os olhos de um guarda.</summary>
    private const int TradeRange = 300, Sight = 100, WideEvery = 100;

    /// <summary>Somado à casa de uma pedra ou jazida, para não se confundir com o id de uma mina.</summary>
    private const int NodeTask = 1 << 27;

    // ---------- Contratar ----------

    /// <summary>Quanto a pessoa serve para a tarefa: prática, gosto e dom.</summary>
    private static int Aptitude(Unit u, Duty duty) => 4 * u.SkillIn(duty) + 6 * u.InterestIn(duty) + (u.Gift, duty) switch
    {
        (Gift.Brave, Duty.Guard) or (Gift.Genius, Duty.Study) => 16,
        (Gift.Brave, Duty.Hunt) or (Gift.Strong, Duty.Mine or Duty.Chop) or (Gift.Swift, Duty.Hunt or Duty.Guard) => 8,
        _ => 0,
    };

    private static bool Employable(Unit u) => !u.Child && u.Order is not (Order.Leave or Order.Home);

    /// <summary>Com pessoas escolhidas, dá a profissão a elas; sem, a vila põe o melhor sem profissão ou dispensa o pior.</summary>
    private string? Employ(int player, List<Unit> units, Duty? job, bool more)
    {
        if (units.Count > 0)
        {
            if (units.RemoveAll(u => u.Child) > 0 && units.Count == 0) return "Crianças não têm profissão.";
            foreach (var u in units) SetJob(u, job);
            return null;
        }
        if (job is not { } duty) return "Ninguém escolhido.";
        var chosen = more ? Units.Where(u => u.Owner == player && u.Job is null && Employable(u)).MaxBy(u => Aptitude(u, duty))
            : Units.Where(u => u.Owner == player && u.Job == duty).OrderBy(u => u.Area != 0).ThenBy(u => Aptitude(u, duty)).FirstOrDefault();
        if (chosen is null) return more ? "Todos já têm profissão." : "Ninguém nessa profissão.";
        SetJob(chosen, more ? duty : null);
        return null;
    }

    private void SetJob(Unit u, Duty? job)
    {
        if (u.Job != job) (u.Job, u.Area) = (job, 0);
        SetFree(u);
    }

    /// <summary>Larga o que fazia e já escolhe o próximo trabalho.</summary>
    private static void SetFree(Unit u)
    {
        if (u.Order is Order.Leave) return;
        Give(u, Order.Idle, -1);
        (u.Wants, u.Post, u.Auto, u.Holding, u.Drafted, u.NextLook, u.NextWide) = (NodeKind.None, -1, false, false, false, 0, 0);
    }

    /// <summary>Põe gente em uma área: os escolhidos ou, sem ninguém escolhido, o melhor disponível.</summary>
    private string? Assign(int player, List<Unit> units, Area area, bool more)
    {
        var duty = TradeOf(area.Kind)!.Value;
        if (units.Count == 0)
        {
            var chosen = more ? Units.Where(u => u.Owner == player && Employable(u) && (u.Job is null || u.Job == duty && u.Area == 0)).OrderBy(u => u.Job is null).ThenByDescending(u => Aptitude(u, duty)).FirstOrDefault()
                : Units.Where(u => u.Owner == player && u.Area == area.Id).MinBy(u => Aptitude(u, duty));
            if (chosen is null) return more ? "Todos já têm profissão." : "Ninguém nesta área.";
            units = [chosen];
        }
        foreach (var u in units)
        {
            if (u.Child) continue;
            SetJob(u, duty);
            u.Area = more ? area.Id : 0;
        }
        return null;
    }

    private static string? CleanName(string? text)
    {
        var name = (text ?? "").Trim();
        return name.Length is > 0 and <= Rules.MaxName && !name.Any(char.IsControl) ? name : null;
    }

    // ---------- Trabalhar ----------

    /// <returns>Falso se não há nada da profissão e ele pode ajudar no resto.</returns>
    private bool Practice(Unit u, Duty job)
    {
        if (job == Duty.Guard) { Patrol(u); return true; }
        if (u.Mounted && job is not (Duty.Animals or Duty.Hunt)) return false;
        if (FindWork(u, job) is >= 0 and var target) { Take(u, job, target); return true; }
        var level = LevelFor(u);
        if (level == AreaLevel.Preferred) return false;
        if (level == AreaLevel.Important && FindWork(u, Duty.Build) is >= 0 and var site) { Take(u, Duty.Build, site); return true; }
        if (u.Amount > 0) { BringHome(u); return true; }
        // Espera ali perto até haver o que fazer.
        if (NearestIn(u, u.Tile, out var distance) is >= 0 and var tile && distance > 40) WalkTo(u, FreeNear(tile % Size, tile / Size, 0));
        return true;
    }

    private static void WalkTo(Unit u, int tile)
    {
        Give(u, Order.Move, tile);
        u.Wants = NodeKind.None;
        u.Auto = true;
    }

    private bool NearDropOff(Unit u, int tile, int range)
    {
        foreach (var b in Players[u.Owner].DropOffs) if (PathFinder.Distance(b.X - tile % Size, b.Y - tile / Size) <= range) return true;
        return false;
    }

    private bool Fits(ZoneKind kind, int tile, int owner) => kind switch
    {
        ZoneKind.Grow => !_crops.TryGetValue(tile, out var ripe) || ripe <= Time,
        ZoneKind.Fruit => Rules.Job(NodeAt(tile)) == NodeKind.Berry,
        ZoneKind.Fish => NodeAt(tile) == NodeKind.Fish,
        ZoneKind.Mine => NodeAt(tile) is NodeKind.Stone or NodeKind.Metal && !IsFull(owner, Rules.Yields(NodeAt(tile))),
        _ => NodeAt(tile) == NodeKind.Tree,
    };

    private bool Free(int tile) => !_claimed.Contains(tile) && !_unreachable.Contains(tile) && Approachable(tile);

    /// <summary>Nas áreas marcadas: a mais próxima e, para quem tem a profissão, antes na própria área e nas mais importantes.</summary>
    private int FindInAreas(Unit u, ZoneKind kind)
    {
        var trade = KindOf(u.Job) == kind;
        var own = trade ? AreaOf(u) : null;
        int best = -1, top = -1, nearest = int.MaxValue;
        foreach (var tile in Players[u.Owner].Zones[(int)kind])
        {
            var rank = !trade ? 0 : _area[tile] == own?.Id ? 9 : own is { Level: > AreaLevel.Preferred } ? -1 : (int)_areas[_area[tile]].Level;
            if (rank < 0 || rank < top) continue;
            var d = PathFinder.Distance(tile % Size - u.X, tile / Size - u.Y);
            if (rank == top && d >= nearest || !Fits(kind, tile, u.Owner) || !Free(tile)) continue;
            (best, top, nearest) = (tile, rank, d);
        }
        return best;
    }

    /// <summary>Fora das áreas: o primeiro que vê, abrindo em volta dele, sem se afastar demais da vila.</summary>
    private int FindAround(Unit u, ZoneKind kind)
    {
        if (Time < u.NextWide) return -1;
        int best = -1, nearest = int.MaxValue;
        for (var ring = 0; ring <= 45 && ring * 10 < nearest; ring++)
            for (var dy = -ring; dy <= ring; dy++)
                for (var dx = -ring; dx <= ring; dx += Math.Abs(dy) == ring || ring == 0 ? 1 : 2 * ring)
                {
                    int x = u.X + dx, y = u.Y + dy;
                    if (!Inside(x, y) || !Fits(kind, At(x, y), u.Owner) || PathFinder.Distance(dx, dy) is var d && d >= nearest) continue;
                    if (Free(At(x, y)) && NearDropOff(u, At(x, y), TradeRange)) (best, nearest) = (At(x, y), d);
                }
        if (best < 0) u.NextWide = Time + WideEvery;
        return best;
    }

    /// <summary>Uma área de mineração em volta da mina vale para ela.</summary>
    private bool InMineArea(Unit u, Building mine)
    {
        var own = AreaOf(u);
        for (var y = mine.Y - 1; y <= mine.Y + mine.Spec.Size; y++)
            for (var x = mine.X - 1; x <= mine.X + mine.Spec.Size; x++)
                if (AreaAt(x, y) is { Kind: ZoneKind.Mine } area && area.Owner == u.Owner && (own is null || area == own)) return true;
        return false;
    }

    /// <summary>O caçador escolhe sozinho entre os selvagens. Cavalos e onças, só quando o jogador marca.</summary>
    private int FindGame(Unit u)
    {
        if (Time < u.NextWide || Players[u.Owner].Faith.Follows(Doctrine.Mercy) || IsFull(u.Owner, Resource.Food)) return -1;
        int best = -1, nearest = int.MaxValue;
        foreach (var a in Animals)
        {
            if (a.Owner >= 0 || a.Dead || !a.Adult || a.LedBy != 0 || a.Task != AnimalTask.None || a.Kind >= AnimalKind.Horse) continue;
            if (Time < a.AvoidUntil || _claimed.Contains(-a.Id) || PathFinder.Distance(a.X - u.X, a.Y - u.Y) is var d && d >= nearest || !NearDropOff(u, a.Tile, 2 * TradeRange)) continue;
            (best, nearest) = (a.Id, d);
        }
        if (best < 0) u.NextWide = Time + WideEvery;
        return best;
    }

    // ---------- Guardas ----------

    /// <summary>O animal que o guarda deve enfrentar agora, conforme a área dele, ou null.</summary>
    private Animal? FindThreat(Unit u)
    {
        Animal? best = null;
        var least = int.MaxValue;
        foreach (var a in Animals)
            if (a is { Fierce: true, Dead: false } && (!a.Human || IsAngry(a)) && Time >= a.AvoidUntil && Threatens(u, a, 0) && PathFinder.Distance(a.X - u.X, a.Y - u.Y) is var d && d < least) (best, least) = (a, d);
        return best;
    }

    /// <param name="slack">Folga de quem já está perseguindo.</param>
    private bool Threatens(Unit u, Animal a, int slack)
    {
        var d = PathFinder.Distance(a.X - u.X, a.Y - u.Y);
        if (a.Human && !IsAngry(a)) return false; // já desistiu
        if (u.Drafted) return !u.Auto || Gap(a.X, a.Y, u.X, u.Y) <= ReachOf(u);
        if (a.Human && u.Job != Duty.Guard) return d <= 100;
        if (u.Holding) return d <= 40;
        var inside = NearestIn(u, a.Tile, out var away) >= 0 && away <= 40 + slack;
        var level = LevelFor(u);
        if (inside) return true;
        if (level == AreaLevel.Exclusive) return false;
        // Ataque de verdade: corre para socorrer.
        if (a.Prey != 0 && a.Warned && (Units.Find(o => o.Id == a.Prey)?.Owner ?? FindAnimal(a.Prey)?.Owner) == u.Owner) return true;
        if (a.Human && !FarFromPeople(a.Tile, SafeDistance + Sight + slack)) return true;
        if (level == AreaLevel.Important || d > (IsDark(a.X, a.Y) ? Sight * 3 / 5 : Sight) + slack) return false;
        return u.Post >= 0 || !FarFromPeople(a.Tile, SafeDistance + Sight + slack);
    }

    /// <summary>Força de quem enfrenta uma fera.</summary>
    private int Strike(Unit u) => 1 + Math.Max(u.SkillIn(Duty.Hunt), u.SkillIn(Duty.Guard)) / 3 + (u.Job == Duty.Guard ? 1 : 0) + (u.Has(Gift.Brave) ? 1 : 0) + Weapons.Of(u.Weapon).Fight;

    /// <summary>O guarda olha em volta também enquanto anda; ordens diretas não são interrompidas.</summary>
    private void Watch(Unit u)
    {
        if (u.Job != Duty.Guard || u.Drafted || u.Boat != 0 || Time < u.NextWatch || u.Order != Order.Idle && !(u.Auto && u.Order == Order.Move)) return;
        u.NextWatch = Time + LookEvery;
        if (FindFoe(u) is { } foe) { Engage(u, foe); return; }
        if (FindThreat(u) is not { } a) return;
        Charge(u, a);
    }

    private static void Charge(Unit u, Animal a)
    {
        Give(u, Order.Fight, a.Id);
        (u.Wants, u.Auto) = (NodeKind.None, true);
    }

    private void Fight(Unit u)
    {
        if (FindAnimal(u.Target) is not { Fierce: true, Dead: false } a || !Threatens(u, a, 60)) { Rest(u); return; }
        if (!Approach(u, a, Players[u.Owner].Knows(Tech.Bows) ? u.Drafted ? BowReach : 4 : 1))
        {
            // O alvo anda: segue só um trecho antes de olhar de novo.
            if (u.Order == Order.Fight && u.Path.Count > 8) u.Path.RemoveRange(8, u.Path.Count - 8);
            return;
        }
        if (!IsAngry(a))
        {
            // Primeiro espanta. Às vezes ela se irrita, menos quando os guardas são vários.
            var alone = !Units.Exists(o => o != u && o.Owner == u.Owner && o.Job == Duty.Guard && PathFinder.Distance(o.X - u.X, o.Y - u.Y) <= 60);
            if (Dice(a.Id, Time) % 100 < (alone ? 50 : 20)) { Enrage(a, u); Notices.Add((u.Owner, $"{PersonOf(u).Name} irritou uma onça!")); }
            else
            {
                Retreat(a, u.Tile);
                a.AvoidUntil = Time + 300;
                Notices.Add((u.Owner, $"{PersonOf(u).Name} espantou uma onça."));
                Rest(u);
            }
            return;
        }
        u.Working = true;
        if ((u.Work += Effort(u, Duty.Guard)) < Rules.HitWork) return;
        u.Work = 0;
        Provoke(a, u, Strike(u));
        if (a.Dead) Rest(u);
    }

    /// <summary>Sem perigo à vista: fica no posto em que foi posto, ronda a área ou dá a volta na vila.</summary>
    private void Patrol(Unit u)
    {
        if (u.Amount > 0) { BringHome(u); return; }
        if (u.Post >= 0)
        {
            if (PathFinder.Distance(u.X - u.Post % Size, u.Y - u.Post / Size) > 20) WalkTo(u, FreeNear(u.Post % Size, u.Post / Size, 0));
            return;
        }
        var dice = Dice(u.Id + 3_000_017, Time);
        var beat = Players[u.Owner].Zones[(int)ZoneKind.Guard];
        var own = AreaOf(u);
        for (var i = 0; i < 40; i++)
        {
            int x, y;
            var pick = MapGenerator.Hash(dice, i, 7);
            if (beat.Count > 0)
            {
                var tile = beat[(int)(pick % beat.Count)];
                if (own is not null && _watch[tile] != own.Id) continue;
                (x, y) = (tile % Size, tile / Size);
            }
            else
            {
                if (SpotAround(u, pick) is not (>= 0 and var spot)) return;
                (x, y) = (spot % Size, spot / Size);
            }
            if (!Inside(x, y) || !CanWalk(x, y) || _ground[At(x, y)] >= Ground.Shallow || _unreachable.Contains(At(x, y)) || At(x, y) == u.Tile) continue;
            WalkTo(u, At(x, y));
            return;
        }
    }
}
