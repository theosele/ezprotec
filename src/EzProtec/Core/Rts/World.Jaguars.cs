namespace EzProtec.Core.Rts;

/// <summary>
/// Onças: solitárias, vivem longe das vilas e comem qualquer animal. Só com muita fome vão atrás de gente, e aí vão até o fim.
/// Quem está acompanhado se defende melhor: todos os adultos ao lado batem juntos.
/// Atacada, fica furiosa e luta com qualquer um que esteja a pé, em qualquer lugar.
/// </summary>
public sealed partial class World
{
    internal const int MaxJaguars = 3, HungryJaguar = 7200, PeckishJaguar = 2400, DenDistance = 450, JaguarApart = 500;
    private const int SafeDistance = 120, HuntTicks = 1500, BiteEvery = 40, Bite = 3, CompanyRange = 3, PreyRange = 700, RageTicks = 300, RageBiteEvery = 20, Patience = 7;

    public bool IsAngry(Animal a) => a.Rage > Time;

    /// <summary>Quem anda no chão sem entrar na água nem pular cerca, mas passa pela mata.</summary>
    private bool _prowling;

    private bool FarFromPeople(int tile, int distance) =>
        !Buildings.Exists(b => PathFinder.Distance(b.X - tile % Size, b.Y - tile / Size) < distance);

    /// <summary>Um canto afastado das vilas e das outras onças, ou -1 se não houver.</summary>
    private int FindDen(Animal? of, bool border)
    {
        var den = -1;
        for (var attempt = 0; attempt < 60 && den < 0; attempt++)
        {
            var dice = Dice(Time + 7_000_001 + (of?.Id ?? 0), attempt);
            int x = (int)(dice % Size), y = (int)(dice / Size % Size);
            if (border) (x, y) = (dice >> 20 & 3) switch { 0 => (x, 1), 1 => (x, Size - 2), 2 => (1, y), _ => (Size - 2, y) };
            if (!CanGraze(x, y) || !FarFromPeople(At(x, y), DenDistance)) continue;
            if (Animals.Exists(a => a != of && a is { Kind: AnimalKind.Jaguar, Dead: false } && PathFinder.Distance(a.Home % Size - x, a.Home / Size - y) < JaguarApart)) continue;
            _penRound++;
            if (!Closed(At(x, y))) den = At(x, y);
        }
        CheckPens();
        return den;
    }

    private void NewJaguar(bool border)
    {
        if (Animals.Count(a => a is { Kind: AnimalKind.Jaguar, Dead: false }) >= Rules.Jaguars(Level) || FindDen(null, border) is not (>= 0 and var den)) return;
        var a = Put(AnimalKind.Jaguar, 0, 0, tile: den);
        (a.Herd, a.Appetite) = (a.Id, (int)(Dice(a.Id, 9) % (PeckishJaguar / 2)));
    }

    /// <summary>De tempos em tempos: a fome cresce, as feridas fecham e a toca muda de lugar.</summary>
    private void TendJaguar(Animal a)
    {
        a.Appetite = Math.Min(HungryJaguar, a.Appetite + (IsNight ? HerdPass * 3 / 2 : HerdPass));
        if (Time % 300 == 0) a.Health = Math.Min(a.Spec.Health, a.Health + 1);
        // A vila cresceu até perto da toca: procura outra.
        if (!FarFromPeople(a.Home, DenDistance) && FindDen(a, false) is >= 0 and var den) { a.Home = den; a.Path.Clear(); }
    }

    private void Prowl(Animal a)
    {
        _prowling = _throughWoods = true;
        try
        {
            if (Time < a.FleeUntil) Flee(a);
            else if (a.Prey != 0) Stalk(a);
            else if (Time < a.NextMove) return;
            else if (a.Appetite >= PeckishJaguar && FindPrey(a) is > 0 and var prey) { (a.Prey, a.GiveUpAt, a.Warned) = (prey, Time + HuntTicks, false); a.Path.Clear(); }
            else if (PathFinder.Distance(a.Home % Size - a.X, a.Home / Size - a.Y) <= 80) { a.Path.Clear(); Wander(a); }
            else if (!Walk(a, a.Home, 6))
            {
                // Sem caminho de volta: fica por aqui, se for longe o bastante.
                a.NextMove = Time + 100;
                if (FarFromPeople(a.Tile, DenDistance)) a.Home = a.Tile;
            }
        }
        finally { _prowling = _throughWoods = false; }
    }

    /// <summary>Um animal solto; com muita fome, também uma pessoa, de preferência sozinha e no escuro.</summary>
    private int FindPrey(Animal a)
    {
        int best = 0, least = int.MaxValue;
        foreach (var b in Animals)
            if (IsPrey(b) && PathFinder.Distance(b.X - a.X, b.Y - a.Y) is var d && d < PreyRange && d < least) (best, least) = (b.Id, d);
        if (a.Appetite >= HungryJaguar && (best == 0 || least > 120))
            foreach (var u in Units)
                if (IsPrey(u) && PathFinder.Distance(u.X - a.X, u.Y - a.Y) + (HasCompany(u) ? 300 : 0) + (IsNight && LightAt(u.X, u.Y) > 0 ? 300 : 0) is var d && d < least) (best, least) = (u.Id, d);
        if (best == 0) a.NextMove = Time + 200;
        return best;
    }

    private static bool IsPrey(Unit u) => u is { Child: false, Mounted: false, Boat: 0, Inside: false };
    private bool IsPrey(Animal b) => b is { Dead: false, LedBy: 0 } && !b.Fierce && !(b.Owner >= 0 && IsKept(b));

    /// <summary>Há outro adulto ao lado.</summary>
    public bool HasCompany(Unit u) => Units.Exists(o => o != u && !o.Child && Math.Max(Math.Abs(o.X - u.X), Math.Abs(o.Y - u.Y)) <= CompanyRange);

    private void Stalk(Animal a)
    {
        var u = Units.Find(o => o.Id == a.Prey);
        var b = u is null ? FindAnimal(a.Prey) : null;
        if (u is null ? b is null || !IsPrey(b) : !IsPrey(u)) { a.Prey = IsAngry(a) ? NextFoe(a) : 0; a.Path.Clear(); return; }
        var (x, y) = u is null ? (b!.X, b.Y) : (u.X, u.Y);
        var distance = PathFinder.Distance(x - a.X, y - a.Y);
        if (Time >= a.GiveUpAt) { Retreat(a, a.Tile); return; }
        if (u is not null && distance < 200 && !a.Warned)
        {
            a.Warned = true;
            Notices.Add((u.Owner, $"Uma onça faminta se aproxima de {PersonOf(u).Name}."));
        }
        if (Math.Max(Math.Abs(x - a.X), Math.Abs(y - a.Y)) > 1)
        {
            // Chega devagar e dispara no fim.
            if (!Walk(a, At(x, y), distance < 80 || IsAngry(a) ? 3 : 7)) Retreat(a, a.Tile);
            return;
        }
        if (Time < a.BiteAt) return;
        a.BiteAt = Time + (IsAngry(a) ? RageBiteEvery : BiteEvery);
        a.Path.Clear();
        if (u is not null) Attack(a, u); else Pounce(a, b!);
    }

    private void Pounce(Animal a, Animal b)
    {
        b.Health = Math.Max(0, b.Health - 2 * Bite);
        Spill(b.Tile, 2);
        if (!b.Dead) { Scare(b, a.Tile); return; }
        (b.Task, b.Meat, b.Hide, b.NextMove) = (AnimalTask.None, 0, 0, Time + 600);
        if (b.Owner >= 0) Notices.Add(new(b.Owner, $"Uma onça matou um animal solto da vila: {b.Spec.Name.ToLowerInvariant()}.", NewsKind.Bad, b.Tile));
        Feed(a);
    }

    /// <summary>Golpe de uma onça ou de alguém de fora. A pessoa e os adultos ao lado revidam; se machucarem bastante, o atacante desiste.</summary>
    private void Attack(Animal a, Unit u)
    {
        var name = PersonOf(u).Name;
        u.Experience[(int)Duty.Hunt] = Math.Min(Unit.MaxExperience, u.Experience[(int)Duty.Hunt] + 60);
        // Quem veio lutar já bate por conta própria.
        var back = Units.Where(o => o.Owner == u.Owner && (o == u || !o.Child && !o.Inside && Math.Max(Math.Abs(o.X - u.X), Math.Abs(o.Y - u.Y)) <= CompanyRange) && o.Order is not (Order.Hunt or Order.Fight))
            .Sum(o => Strike(o) + (Players[o.Owner].Knows(Tech.Bows) ? 1 : 0));
        if (back > 0 && Hurt(a, u, back))
        {
            if (a is { Dead: false, Human: false }) Notices.Add((u.Owner, $"{name} enfrentou uma onça e ela fugiu."));
            return;
        }
        var mild = a.Kind == AnimalKind.Madman;
        u.Health = Math.Max(mild ? 1 : 0, u.Health - (a.Human ? 2 : IsAngry(a) && u.Job != Duty.Guard ? Bite + 1 : Bite));
        Wound(u, mild ? 0 : a.Human ? 15 : 25);
        if (u.Health == 0)
        {
            Notices.Add(new(u.Owner, a.Human ? $"Um saqueador matou {name}." : IsAngry(a) ? $"Uma onça furiosa matou {name}." : $"Uma onça matou {name}.", NewsKind.Bad, u.Tile));
            Die(u);
            a.Path.Clear();
            if (a.Human) a.Prey = 0;
            else if (!IsAngry(a)) Feed(a);
            else if ((a.Prey = NextFoe(a)) == 0) { a.Rage = 0; Feed(a); }
            return;
        }
        if (mild && u.Health == 1) { a.Rage = a.Prey = 0; Notices.Add((u.Owner, $"O maluco derrubou {name} e foi embora rindo.")); }
        u.Alarm = Time + 3 * LookEvery;
        // Quem não recebeu ordem direta foge; os outros ficam onde foram mandados.
        if (MayFlee(u)) StartFleeing(u);
    }

    /// <summary>Outro adulto a pé ali perto, ou 0.</summary>
    private int NextFoe(Animal a)
    {
        int best = 0, least = 120;
        foreach (var u in Units)
            if (IsPrey(u) && PathFinder.Distance(u.X - a.X, u.Y - a.Y) is var d && d < least) (best, least) = (u.Id, d);
        return best;
    }

    private void Enrage(Animal a, Unit by)
    {
        if (a.Human) return; // já veio brigar
        if (!IsPrey(by)) { Retreat(a, by.Tile); return; }
        if (!IsAngry(a)) { (a.Prey, a.BiteAt) = (by.Id, 0); a.Path.Clear(); }
        (a.Rage, a.GiveUpAt, a.FleeUntil, a.Warned) = (Time + RageTicks, Time + RageTicks, 0, true);
        if (a.Prey == 0) a.Prey = by.Id;
    }

    /// <returns>Se a onça morreu ou desistiu.</returns>
    private bool Hurt(Animal a, Unit by, int damage)
    {
        a.Health = Math.Max(0, a.Health - damage);
        Spill(a.Tile);
        if (a.Dead)
        {
            (a.Prey, a.Task, a.NextMove) = (0, AnimalTask.None, Time + 600);
            Notices.Add(new(by.Owner, a.Human ? $"{PersonOf(by).Name} derrubou: {a.Spec.Name.ToLowerInvariant()}." : $"{PersonOf(by).Name} matou uma onça.", NewsKind.Good, a.Tile));
            return true;
        }
        // Com fome, desiste no primeiro sinal de que vai dar trabalho; furiosa, só quase morta.
        if (a.Health > (IsAngry(a) ? a.Spec.Health / 4 : a.Spec.Health - Patience)) return false;
        if (a.Human)
        {
            if (IsAngry(a)) Notices.Add((by.Owner, $"{PersonOf(by).Name} pôs para correr: {a.Spec.Name.ToLowerInvariant()}."));
            a.Rage = a.Prey = 0;
            a.Path.Clear();
            return true;
        }
        Retreat(a, by.Tile);
        return true;
    }

    /// <summary>A onça se esconde na mata, e os caçadores a seguem por ela.</summary>
    private bool RouteThroughWoods(Unit u, ref NearRect goal)
    {
        _throughWoods = true;
        u.Squeezing = _paths.Find(u.Tile, ref goal, u.Path, AnimalRange);
        _throughWoods = false;
        return u.Squeezing;
    }

    /// <summary>Atingida por um caçador ou guarda: revida, a menos que já esteja quase morta.</summary>
    private void Provoke(Animal a, Unit u, int damage)
    {
        if (a.Health > a.Spec.Health / 4) Enrage(a, u);
        Hurt(a, u, damage);
    }

    /// <summary>Desiste e volta para a toca; tenta de novo só depois de um tempo.</summary>
    private void Retreat(Animal a, int from)
    {
        a.Prey = a.Rage = 0;
        a.Path.Clear();
        a.Appetite = Math.Min(a.Appetite, HungryJaguar - 1200);
        if (from != a.Tile) { Scare(a, from); a.FleeUntil = Time + 60; }
    }

    private void Feed(Animal a)
    {
        (a.Prey, a.Appetite, a.NextMove) = (0, 0, Time + 60);
        a.Path.Clear();
    }

    /// <summary>Um passo na direção da casa. O caminho só é refeito quando acaba ou quando o alvo se afasta do fim dele.</summary>
    /// <returns>Falso se não há como chegar.</returns>
    private bool Walk(Animal a, int goal, int length)
    {
        var left = PathFinder.Distance(goal % Size - a.X, goal / Size - a.Y);
        if (a.PathAt >= a.Path.Count || PathFinder.Distance(a.Path[^1] % Size - goal % Size, a.Path[^1] / Size - goal / Size) > Math.Max(20, left / 4))
        {
            if (_paths.Spent >= SearchBudget) return true;
            var near = new NearRect(goal % Size, goal / Size, 1, 1);
            a.PathAt = 0;
            if (!_paths.Find(a.Tile, ref near, a.Path, AnimalRange)) { a.Path.Clear(); return false; }
            if (a.Path.Count == 0) return true;
        }
        var next = a.Path[a.PathAt];
        int dx = next % Size - a.X, dy = next / Size - a.Y;
        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1 || !CanStep(a, dx, dy)) { a.Path.Clear(); return true; } // algo surgiu no caminho
        a.PathAt++;
        StepTo(a, next % Size, next / Size, dx != 0 && dy != 0 ? length * 7 / 5 : length);
        return true;
    }
}
