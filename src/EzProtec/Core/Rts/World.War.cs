using System.IO;

namespace EzProtec.Core.Rts;

/// <summary>Como o mundo com amigos pode acabar.</summary>
public enum Ending : byte { Free, OneGod }

/// <summary>O que fazer com o alvo de um ataque.</summary>
public enum WarAim : byte { Kill, Plunder, Convert }

/// <summary>
/// Guerra entre vilas. Só começa com a ordem de alguém; daí em diante os dois lados são inimigos até passarem um tempo sem se atacar.
/// Em combate (<see cref="Unit.Drafted"/>) a pessoa só segue ordens e, parada, ataca quem entrar no alcance.
/// </summary>
public sealed partial class World
{
    internal const int WarTicks = 3000, ShieldTicks = 9000, ConvertWork = 600;
    public const int BowReach = 5, TowerReach = 8;
    private const int AssailWork = 20, GrabWork = 40, TowerEvery = 20, TowerHit = 3, ChaseSight = 100, HomeSight = 400, VillageEdge = 150, KeptStock = 30, ShotTicks = 4;

    /// <summary>O dono está fora do jogo; os dois seguem o mesmo deus. É o <see cref="Planet"/> que sabe.</summary>
    internal Func<string, bool>? Absent { get; set; }
    internal Func<string, string, bool>? Allied { get; set; }
    internal Ending Ending { get; set; }
    /// <summary>Vilas que passaram a seguir outro deus; o <see cref="Planet"/> as recolhe.</summary>
    internal List<(string Winner, string Loser)> Converted { get; } = [];
    /// <summary>Quem morreu em combate neste passo: sai do mapa depois que todos agirem.</summary>
    private readonly List<Unit> _slain = [];
    /// <summary>Tiros de agora há pouco, só para a tela; não vão para o save.</summary>
    public List<(int From, int To, int When, bool High)> Shots { get; } = [];

    // ---------- Quem é inimigo ----------

    public bool AtWar(int a, int b) => a != b && Players[a].War[b] > Time && !Truce(a, b);
    private bool Truce(int a, int b) => Absent?.Invoke(Players[a].Key) == true || Absent?.Invoke(Players[b].Key) == true || Allied?.Invoke(Players[a].Key, Players[b].Key) == true;

    /// <summary>Quem aparece como inimigo para o jogador.</summary>
    public bool IsEnemy(int player, Unit u) => player >= 0 && AtWar(player, u.Owner);
    public bool IsEnemy(Animal a) => a is { Fierce: true, Dead: false } && IsAngry(a);

    /// <returns>Null se pode atacar; senão, o motivo.</returns>
    public string? WhyNotAttack(int player, int owner)
    {
        if (player == owner) return "É da sua vila.";
        if (Absent?.Invoke(Players[owner].Key) == true) return $"{Players[owner].Name} está fora do jogo: a vila fica protegida.";
        if (Allied?.Invoke(Players[player].Key, Players[owner].Key) == true) return "Vocês seguem o mesmo deus.";
        if (!AtWar(player, owner) && CenterOf(owner) is not null && ShieldLeft > 0) return $"Vila nova: protegida por mais {(ShieldLeft + 599) / 600} min.";
        return null;
    }

    /// <summary>Passos que faltam para a vila daqui poder ser atacada.</summary>
    public int ShieldLeft => Math.Max(0, ShieldTicks - Time);

    /// <returns>Null se a vila já pode ser convertida; senão, o motivo.</returns>
    public string? WhyNotConvert(int player, int owner)
    {
        if (Ending != Ending.OneGod) return "Só no modo Um só deus.";
        if (WhyNotAttack(player, owner) is { } reason) return reason;
        if (Players[player].Faith.Level == 0) return "Você precisa de um santuário.";
        return Buildings.Exists(b => b.Owner == owner && b.Done && b.Spec.Group == BuildingGroup.Faith) ? "Derrube antes os santuários e templos." : null;
    }

    private void Clash(int a, int b)
    {
        var news = Players[a].War[b] <= Time;
        Players[a].War[b] = Players[b].War[a] = Time + WarTicks;
        _atWar = true;
        if (!news) return;
        Offers.RemoveAll(o => o.From == a && o.To == b || o.From == b && o.To == a);
        var where = Units.Find(u => u.Owner == a)?.Tile ?? -1;
        Notices.Add(new(b, $"{Players[a].Name} está atacando!", NewsKind.Bad, where));
        Notices.Add((a, $"Guerra com {Players[b].Name}."));
    }

    // ---------- Ordens ----------

    private string? Draft(List<Unit> units, bool on)
    {
        units = units.FindAll(u => !u.Child && u.Order is not Order.Leave);
        if (units.Count == 0) return "Escolha um adulto.";
        foreach (var u in units)
        {
            if (u.Drafted == on) continue;
            if (!on) { SetFree(u); continue; }
            if (u.Inside) SetFree(u);
            Obey(u);
            Give(u, Order.Idle, -1);
            (u.Wants, u.Drafted) = (NodeKind.None, true);
        }
        return null;
    }

    private string? OrderAttack(int player, List<Unit> units, int target, WarAim how)
    {
        var foe = Units.Find(u => u.Id == target);
        var site = foe is null ? FindBuilding(target) : null;
        if (foe is null && site is null) return "O alvo sumiu.";
        var owner = foe?.Owner ?? site!.Owner;
        if (WhyNotAttack(player, owner) is { } reason) return reason;
        if (how == WarAim.Kill && site is { Kind: BuildingKind.Center or BuildingKind.Camp }) return "Isso não se derruba, só se saqueia.";
        if (how == WarAim.Plunder && site is not { Done: true, Spec.DropOff: true }) return "Não há nada guardado aí.";
        if (how == WarAim.Convert && (site is not { Kind: BuildingKind.Center } ? "Só no centro da vila." : WhyNotConvert(player, owner)) is { } missing) return missing;
        units = units.FindAll(u => u is { Child: false, Boat: 0 } && u.Order != Order.Leave);
        if (units.Count == 0) return "Escolha um adulto em terra.";
        foreach (var u in units)
        {
            Obey(u);
            Give(u, how switch { WarAim.Plunder => Order.Plunder, WarAim.Convert => Order.Convert, _ => Order.Attack }, target);
            (u.Wants, u.Post, u.Drafted) = (NodeKind.None, -1, true);
        }
        Clash(player, owner);
        return null;
    }

    /// <summary>
    /// Os lugares de uma formação, na ordem das pessoas dadas: uma fila de um ponto ao outro e, se não couberem, outras atrás.
    /// Quem luta de perto fica na frente.
    /// </summary>
    public List<(Unit Who, int Tile)> FormationOf(List<Unit> units, int x1, int y1, int x2, int y2)
    {
        List<(Unit, int)> places = [];
        if (units.Count == 0 || !Inside(x1, y1) || !Inside(x2, y2)) return places;
        int dx = x2 - x1, dy = y2 - y1, steps = Math.Max(Math.Abs(dx), Math.Abs(dy)), perRank = Math.Min(units.Count, steps + 1);
        // As filas de trás ficam do lado de onde a tropa vem.
        int cx = units.Sum(u => u.X) / units.Count, cy = units.Sum(u => u.Y) / units.Count;
        int bx = Math.Abs(dx) >= Math.Abs(dy) ? 0 : 1, by = 1 - bx, side = (cx - (x1 + x2) / 2) * bx + (cy - (y1 + y2) / 2) * by;
        if (side < 0) (bx, by) = (-bx, -by);
        HashSet<int> used = [];
        var waiting = units.OrderBy(u => u.Weapon == Weapon.Club ? 0 : u.Job == Duty.Guard ? 1 : u.Job == Duty.Hunt ? 3 : 2).ThenBy(u => u.Id).ToList();
        for (var rank = 0; waiting.Count > 0; rank++)
        {
            var count = Math.Min(perRank, waiting.Count);
            // Dentro da fila, cada um vai para o lado em que já está, para ninguém se cruzar.
            var line = waiting.Take(count).OrderBy(u => u.X * dx + u.Y * dy).ThenBy(u => u.Id).ToArray();
            waiting.RemoveRange(0, count);
            for (var i = 0; i < count; i++)
            {
                var part = count == 1 ? steps == 0 ? 0 : steps / 2 : i * steps / (count - 1);
                int x = x1 + (steps == 0 ? 0 : dx * part / steps) + bx * rank, y = y1 + (steps == 0 ? 0 : dy * part / steps) + by * rank, tile = -1;
                for (var n = 0; n < 60 && tile < 0; n++) if (FreeNear(x, y, n) is var free && used.Add(free)) tile = free;
                places.Add((line[i], tile < 0 ? line[i].Tile : tile));
            }
        }
        return places;
    }

    private string? FormUp(List<Unit> units, int x1, int y1, int x2, int y2)
    {
        units = units.FindAll(u => u is { Child: false, Boat: 0 } && u.Order != Order.Leave);
        if (units.Count == 0) return "Escolha um adulto em terra.";
        foreach (var (u, tile) in FormationOf(units, x1, y1, x2, y2))
        {
            Obey(u);
            Give(u, Order.Move, tile);
            (u.Wants, u.Post, u.Drafted) = (NodeKind.None, -1, true);
        }
        return null;
    }

    // ---------- Lutar ----------

    public int ReachOf(Unit u) => Players[u.Owner].Knows(Tech.Bows) ? BowReach : 1;
    private static int Gap(int x1, int y1, int x2, int y2) => Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2));
    private static bool Hittable(Unit u) => u is { Inside: false, Health: > 0 };

    /// <summary>Parado em combate: ataca o inimigo mais próximo que estiver no alcance, sem sair do lugar.</summary>
    private void HoldGround(Unit u)
    {
        if (Time < u.NextWatch || u.Boat != 0) return;
        u.NextWatch = Time + 3;
        var reach = ReachOf(u);
        var target = 0;
        var beast = false;
        var least = int.MaxValue;
        if (_atWar)
            foreach (var o in Units)
                if (o.Owner != u.Owner && !o.Child && Hittable(o) && Gap(o.X, o.Y, u.X, u.Y) <= reach && AtWar(u.Owner, o.Owner) && PathFinder.Distance(o.X - u.X, o.Y - u.Y) is var d && d < least) (target, least) = (o.Id, d);
        foreach (var a in Animals)
            if (IsEnemy(a) && Gap(a.X, a.Y, u.X, u.Y) <= reach && PathFinder.Distance(a.X - u.X, a.Y - u.Y) is var d && d < least) (target, least, beast) = (a.Id, d, true);
        if (target == 0) return;
        Give(u, beast ? Order.Fight : Order.Attack, target);
        u.Auto = true;
    }

    /// <summary>Há dois lados em guerra nesta região. Refeito a cada instante.</summary>
    private bool _atWar;

    /// <summary>Quem está atacando ou roubando.</summary>
    private bool Menaces(Unit o, Unit u) => o.Owner != u.Owner && o.Order is Order.Attack or Order.Plunder or Order.Convert && Hittable(o) && o.Owner != u.Owner && AtWar(u.Owner, o.Owner);

    /// <summary>Quem defende por conta própria: na vila, contra qualquer inimigo por perto; fora dela, só contra quem está atacando.</summary>
    private Unit? FindFoe(Unit u)
    {
        if (!_atWar) return null;
        var home = CenterOf(u.Owner) is not null;
        var sight = u.Halted ? 40 : ChaseSight;
        Unit? best = null;
        var least = int.MaxValue;
        foreach (var o in Units)
        {
            if (o.Owner == u.Owner || o.Child || o.Boat != 0 || !Hittable(o) || !AtWar(u.Owner, o.Owner)) continue;
            var d = PathFinder.Distance(o.X - u.X, o.Y - u.Y);
            if (d >= least || d > sight && !(home && !u.Halted && d <= HomeSight && Buildings.Exists(b => b.Owner == u.Owner && PathFinder.Distance(b.X - o.X, b.Y - o.Y) <= VillageEdge))) continue;
            if (home || Menaces(o, u)) (best, least) = (o, d);
        }
        return best;
    }

    private static void Engage(Unit u, Unit foe)
    {
        Give(u, Order.Attack, foe.Id);
        (u.Wants, u.Auto) = (NodeKind.None, true);
    }

    /// <summary>Acabou o alvo: em combate, espera ali; um guarda procura outro.</summary>
    private void NextFoe(Unit u)
    {
        if (u.Drafted) { Give(u, Order.Idle, -1); u.Auto = false; }
        else if (FindFoe(u) is { } foe && foe.Id != u.Target) Engage(u, foe);
        else Rest(u);
    }

    private void Assail(Unit u)
    {
        var foe = Units.Find(o => o.Id == u.Target);
        var site = foe is null ? FindBuilding(u.Target) : null;
        var owner = foe?.Owner ?? site?.Owner ?? u.Owner;
        if (owner == u.Owner || !AtWar(u.Owner, owner) || foe is not null && !Hittable(foe)) { NextFoe(u); return; }
        var goal = foe is not null ? new NearRect(foe.X, foe.Y, 1, ReachOf(u)) : new NearRect(site!.X, site.Y, site.Spec.Size, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            // Quem só guardava o lugar não persegue; quem recebeu a ordem vai até o alcance da arma.
            if (u is { Drafted: true, Auto: true }) { NextFoe(u); return; }
            if (_paths.Spent >= SearchBudget) return;
            if (!Route(u, ref goal)) { u.ClearPath(); if (u.Drafted) NextFoe(u); else { Rest(u); u.NextLook = u.NextWatch = Time + WideEvery; } return; }
            u.PathAt = 0;
            if (foe is not null && u.Path.Count > 6) u.Path.RemoveRange(6, u.Path.Count - 6); // o alvo anda: olha de novo logo adiante
            return;
        }
        u.Working = true;
        if ((u.Work += Effort(u, Duty.Guard)) < AssailWork) return;
        u.Work = 0;
        Clash(u.Owner, owner);
        if (foe is null) { Raze(site!, u); return; }
        if (ReachOf(u) > 1) Shots.Add((u.Tile, foe.Tile, Time, false));
        Harm(foe, (Strike(u) + 1) / 2, u.Owner, u);
    }

    /// <summary>Encostado em uma barricada da própria vila: metade dos golpes não acerta.</summary>
    public bool InCover(Unit u)
    {
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if (BuildingAt(u.X + dx, u.Y + dy) is { Kind: BuildingKind.Barricade, Done: true } b && b.Owner == u.Owner) return true;
        return false;
    }

    private bool Dodges(Unit u) => InCover(u) && Dice(u.Id + 6_000_011, Time) % 2 == 0;

    private void Harm(Unit foe, int damage, int by, Unit? striker)
    {
        if (foe.Health <= 0) return;
        foe.Alarm = Time + 3 * LookEvery;
        if (Dodges(foe)) return;
        foe.Health = Math.Max(0, foe.Health - Math.Max(1, damage));
        Wound(foe, 15);
        if (foe.Health == 0)
        {
            Notices.Add(new(foe.Owner, $"{PersonOf(foe).Name} morreu na guerra com {Players[by].Name}.", NewsKind.Bad, foe.Tile));
            Notices.Add((by, striker is null ? "A torre derrubou um inimigo." : $"{PersonOf(striker).Name} derrubou um inimigo."));
            _slain.Add(foe);
            return;
        }
        if (MayFlee(foe)) StartFleeing(foe);
        else if (striker is not null && !foe.Drafted && foe is { Child: false, Boat: 0 } && Stands(foe) && foe.Order is not (Order.Attack or Order.Leave)) Engage(foe, striker);
    }

    private void BuryTheSlain()
    {
        if (_slain.Count == 0) return;
        foreach (var u in _slain) if (Units.Contains(u) && !_left.Contains(u)) Die(u);
        _slain.Clear();
    }

    private void Raze(Building site, Unit by)
    {
        var stood = site.Done;
        site.Work = Math.Max(0, site.Work - Strike(by));
        site.Damaged = true;
        if (site.Work == 0)
        {
            Notices.Add(new(site.Owner, $"{Players[by.Owner].Name} destruiu: {site.Spec.Name}.", NewsKind.Bad, At(site.X, site.Y)));
            Notices.Add((by.Owner, $"Destruído: {site.Spec.Name}."));
            RemoveBuilding(site);
            NextFoe(by);
        }
        else if (stood) { MapVersion++; Recount(); }
    }

    // ---------- Saque ----------

    private void Plunder(Unit u)
    {
        if (FindBuilding(u.Target) is not { Done: true, Spec.DropOff: true } site || site.Owner == u.Owner || !AtWar(u.Owner, site.Owner)) { NextFoe(u); return; }
        if (!Beside(u, site)) return;
        u.Working = true;
        if (++u.Work < GrabWork) return;
        u.Work = 0;
        Clash(u.Owner, site.Owner);
        var (mine, theirs) = (Players[u.Owner], Players[site.Owner]);
        // Uma vila nunca fica sem nada; um acampamento, sim.
        var kept = CenterOf(site.Owner) is null ? 0 : KeptStock;
        foreach (var resource in (Resource[])[Resource.Metal, Resource.Hide, Resource.Stone, Resource.Food, Resource.Wood])
        {
            var spare = theirs.Stock[(int)resource] - kept;
            if (spare <= 0 || IsFull(u.Owner, resource)) continue;
            var item = Enumerable.Range(Items.First((int)resource), Items.End((int)resource) - Items.First((int)resource)).Select(i => (Item)i).MaxBy(i => theirs.Stock[i]);
            if (u.Amount > 0 && u.Carries != item) { u.Returning = true; u.ClearPath(); return; }
            var n = Math.Min(CapacityOf(u) - u.Amount, Math.Min(spare, theirs.Stock[item]));
            if (n > 0)
            {
                theirs.Stock.Add(item, -n);
                (u.Carries, u.Amount) = (item, u.Amount + n);
                Notices.Add((site.Owner, $"{mine.Name} está levando {Rules.ResourceNames[(int)resource].ToLowerInvariant()}!"));
            }
            u.Returning = true;
            u.ClearPath();
            return;
        }
        if (u.Amount > 0) { u.Returning = true; u.ClearPath(); return; }
        Notices.Add((u.Owner, "Nada mais para levar."));
        NextFoe(u);
    }

    /// <summary>Chega ao lado da construção; falso enquanto anda ou se não há caminho.</summary>
    private bool Beside(Unit u, Building b)
    {
        var goal = new NearRect(b.X, b.Y, b.Spec.Size, 1);
        if (goal.Reached(u.X, u.Y)) return true;
        if (_paths.Spent >= SearchBudget) return false;
        if (Route(u, ref goal)) u.PathAt = 0; else { u.ClearPath(); NextFoe(u); }
        return false;
    }

    // ---------- Conversão ----------

    private void Convert(Unit u)
    {
        if (FindBuilding(u.Target) is not { Kind: BuildingKind.Center } site || site.Owner == u.Owner || !AtWar(u.Owner, site.Owner) || WhyNotConvert(u.Owner, site.Owner) is not null) { NextFoe(u); return; }
        if (!Beside(u, site)) return;
        u.Working = true;
        Clash(u.Owner, site.Owner);
        // Com um defensor de pé ali, ninguém escuta.
        if (Units.Exists(o => o.Owner == site.Owner && o is { Child: false, Gushing: false } && Hittable(o) && o.Order != Order.Flee && PathFinder.Distance(o.X - site.X, o.Y - site.Y) < 60)) return;
        if (site.Claim == 0) Notices.Add(new(site.Owner, $"{Players[u.Owner].Name} está convertendo a vila!", NewsKind.Bad, At(site.X, site.Y)));
        site.Claim++;
        site.ClaimedAt = Time;
        if (site.Claim < ConvertWork) return;
        site.Claim = 0;
        Converted.Add((Players[u.Owner].Key, Players[site.Owner].Key));
        Players[u.Owner].War[site.Owner] = Players[site.Owner].War[u.Owner] = 0;
        NextFoe(u);
    }

    // ---------- A cada instante ----------

    private void FindWars()
    {
        _atWar = false;
        for (var a = 0; a < Players.Count; a++) for (var b = a + 1; b < Players.Count; b++) _atWar |= AtWar(a, b);
    }

    private void CheckWar()
    {
        if (!_atWar) return;
        foreach (var o in Units)
        {
            if (o.Order is not (Order.Attack or Order.Plunder or Order.Convert)) continue;
            foreach (var u in Units)
            {
                if (u.Drafted || u.Boat != 0 || u.Inside || u.Order is Order.Leave or Order.Flee or Order.Attack || !Menaces(o, u) || PathFinder.Distance(u.X - o.X, u.Y - o.Y) > FearRange) continue;
                u.Alarm = Time + 3 * LookEvery;
                if (MayFlee(u)) StartFleeing(u);
                else if (!u.Child && Stands(u) && (u.Auto || u.Order == Order.Idle)) Engage(u, o);
            }
        }
    }

    private void FireTowers()
    {
        Shots.RemoveAll(s => Time - s.When > ShotTicks);
        if (Time % TowerEvery != 0) return;
        foreach (var b in Buildings)
        {
            if (b is not { Kind: BuildingKind.Tower, Done: true }) continue;
            Unit? foe = null;
            Animal? beast = null;
            var least = int.MaxValue;
            if (_atWar)
                foreach (var u in Units)
                    if (u.Owner != b.Owner && !u.Child && Hittable(u) && Gap(u.X, u.Y, b.X, b.Y) <= TowerReach && AtWar(b.Owner, u.Owner) && PathFinder.Distance(u.X - b.X, u.Y - b.Y) is var d && d < least) (foe, least) = (u, d);
            foreach (var a in Animals)
                if (Menaces(a) && Gap(a.X, a.Y, b.X, b.Y) <= TowerReach && PathFinder.Distance(a.X - b.X, a.Y - b.Y) is var d && d < least) (beast, foe, least) = (a, null, d);
            if (foe is not null) { Shots.Add((At(b.X, b.Y), foe.Tile, Time, true)); Clash(b.Owner, foe.Owner); Harm(foe, TowerHit, b.Owner, null); }
            else if (beast is not null) { Shots.Add((At(b.X, b.Y), beast.Tile, Time, true)); Pelt(beast, b); }
        }
        BuryTheSlain();
    }

    private void Pelt(Animal a, Building tower)
    {
        a.Health = Math.Max(0, a.Health - TowerHit);
        Spill(a.Tile);
        if (a.Dead)
        {
            (a.Prey, a.Task, a.NextMove) = (0, AnimalTask.None, Time + 600);
            Notices.Add(new(tower.Owner, $"A torre derrubou: {a.Spec.Name.ToLowerInvariant()}.", NewsKind.Good, a.Tile));
        }
        else if (a.Health > a.Spec.Health / 4) return;
        else if (a.Human) { a.Rage = a.Prey = 0; a.Path.Clear(); }
        else Retreat(a, a.Tile);
    }

    // ---------- Save ----------

    private void WriteWar(BinaryWriter w)
    {
        foreach (var p in Players) for (var i = 0; i < MaxPlayers; i++) w.Write(p.War[i]);
        var drafted = Units.FindAll(u => u.Drafted);
        w.Write((short)drafted.Count);
        foreach (var u in drafted) w.Write(u.Id);
        var struck = Buildings.FindAll(b => b.Damaged || b.Claim > 0);
        w.Write((short)struck.Count);
        foreach (var b in struck) { w.Write(b.Id); w.Write(b.Damaged); w.Write((short)b.Claim); w.Write(b.ClaimedAt); }
        w.Write((byte)Offers.Count);
        foreach (var o in Offers)
        {
            w.Write(o.Id); w.Write((byte)o.From); w.Write((byte)o.To); w.Write(o.Until);
            foreach (var n in o.Give) w.Write(n);
            foreach (var n in o.Want) w.Write(n);
        }
    }

    private void ReadWar(BinaryReader r)
    {
        foreach (var p in Players) for (var i = 0; i < MaxPlayers; i++) p.War[i] = Range(r.ReadInt32(), 0, int.MaxValue);
        for (var n = Range(r.ReadInt16(), 0, MaxPlayers * Rules.MaxUnits); n > 0; n--) { var id = r.ReadInt32(); if (Units.Find(u => u.Id == id) is { } u) u.Drafted = true; else Check(false); }
        for (var n = Range(r.ReadInt16(), 0, Size * Size); n > 0; n--)
        {
            if (FindBuilding(r.ReadInt32()) is not { } b) { Check(false); return; }
            (b.Damaged, b.Claim, b.ClaimedAt) = (r.ReadBoolean(), Range(r.ReadInt16(), 0, ConvertWork), r.ReadInt32());
        }
        for (var n = Range(r.ReadByte(), 0, MaxPlayers * MaxPlayers); n > 0; n--)
        {
            var o = new Offer { Id = Range(r.ReadInt32(), 1, _nextId - 1), From = Range(r.ReadByte(), 0, Players.Count - 1), To = Range(r.ReadByte(), 0, Players.Count - 1), Until = r.ReadInt32() };
            for (var i = 0; i < Offer.Goods; i++) o.Give[i] = Range(r.ReadInt32(), 0, Offer.Most);
            for (var i = 0; i < Offer.Goods; i++) o.Want[i] = Range(r.ReadInt32(), 0, Offer.Most);
            Offers.Add(o);
        }
    }
}
