namespace EzProtec.Core.Rts;

public enum AnimalKind : byte { Chicken, Cow, Sheep, Goat, Horse, Jaguar, Madman, Raider }
public enum AnimalTask : byte { None, Capture, Hunt }

/// <param name="Price">Comida para atrair um selvagem.</param>
/// <param name="Chance">De ele aceitar, em porcentagem, só com comida: quanto mais veloz, menor.</param>
/// <param name="Needs">Pasto de que precisa, em casas de solo comum.</param>
/// <param name="Every">Passos entre uma colheita e outra, bem alimentado.</param>
/// <param name="Grow">Passos até ficar adulto.</param>
/// <param name="Breed">Passos entre ninhadas do grupo.</param>
public sealed record AnimalSpec(string Name, string Plural, string Help, int Health, int Price, int Chance, int Meat, int Hide, int Needs, Resource Gives, int Amount, int Every, int Grow, int Breed, int Herd)
{
    private static readonly AnimalSpec[] All =
    [
        new("Galinha", "galinhas", "Dá ovos. Mansa, come pouco e cresce rápido.", 2, 3, 90, 8, 0, 2, Resource.Food, 3, 400, 1800, 1800, 5),
        new("Vaca", "vacas", "Dá leite e muita carne e couro, mas precisa de muito pasto bom.", 12, 15, 45, 60, 8, 12, Resource.Food, 10, 900, 6000, 6000, 3),
        new("Ovelha", "ovelhas", "Dá lã sempre, sem abater.", 6, 10, 65, 20, 4, 6, Resource.Hide, 4, 1200, 4800, 4800, 4),
        new("Bode", "bodes", "Dá leite, pasta até em areia e rocha e ajuda a vila a carregar peso.", 6, 8, 55, 18, 3, 4, Resource.Food, 5, 900, 4800, 4800, 4),
        new("Cavalo", "cavalos", "Muito veloz: a pé é difícil de laçar. Domado, serve de montaria e anda o dobro.", 8, 12, 12, 30, 5, 10, Resource.Food, 0, 30000, 6000, 6000, 4),
        new("Onça", "onças", "Solitária. Atacada, luta até a morte: vá com guardas ou arcos.", 36, 0, 0, 0, 0, 0, Resource.Food, 0, 1, 1, 1, 1),
        new("Maluco da clava", "malucos", "Bate, mas não mata.", 12, 0, 0, 0, 0, 0, Resource.Food, 0, 1, 1, 1, 1),
        new("Saqueador", "saqueadores", "Mata e leva comida.", 18, 0, 0, 0, 0, 0, Resource.Food, 0, 1, 1, 1, 1),
    ];
    public static AnimalSpec Of(AnimalKind kind) => All[(int)kind];
    public static int Count => All.Length;
    /// <summary>Os que se pode ter na vila; as onças vêm depois deles.</summary>
    public static int Tame => (int)AnimalKind.Jaguar;
}

public sealed class Animal
{
    public int Id { get; init; }
    public AnimalKind Kind { get; init; }
    public AnimalSpec Spec => AnimalSpec.Of(Kind);
    /// <summary>Ataca pessoas: onças e gente de fora.</summary>
    public bool Fierce => Kind >= AnimalKind.Jaguar;
    /// <summary>Gente que ataca a vila; anda pelo mapa com as mesmas regras das feras.</summary>
    public bool Human => Kind > AnimalKind.Jaguar;
    public int X { get; internal set; }
    public int Y { get; internal set; }
    public int FromX { get; internal set; }
    public int FromY { get; internal set; }
    public int Step { get; internal set; }
    public int StepLength { get; internal set; }
    public bool Walking => Step < StepLength;

    /// <summary>Dono, ou -1 se é selvagem.</summary>
    public int Owner { get; internal set; } = -1;
    /// <summary>Id do colono que o leva pela corda, ou 0.</summary>
    public int LedBy { get; internal set; }
    public AnimalTask Task { get; internal set; }
    /// <summary>Quem deu a tarefa.</summary>
    public int MarkedBy { get; internal set; }

    public int Health { get; internal set; }
    public bool Dead => Health <= 0;
    /// <summary>O que resta para levar depois de abatido.</summary>
    public int Meat { get; internal set; }
    public int Hide { get; internal set; }
    public int Age { get; internal set; }
    public bool Adult => Age >= Spec.Grow;
    /// <summary>Passos bem alimentado desde a última colheita.</summary>
    public int Product { get; internal set; }
    public bool Ready => !Dead && Owner >= 0 && Spec.Amount > 0 && Product >= Spec.Every;
    /// <summary>Passos fora de um cercado fechado; passando do limite, vai embora.</summary>
    public int Loose { get; internal set; }

    /// <summary>Em volta de onde o grupo pasta, quando selvagem.</summary>
    internal int Home, Herd;
    /// <summary>Próximo passo ou, depois de morto, quando some.</summary>
    internal int NextMove;
    internal int FleeUntil, FleeFrom;
    /// <summary>Ninguém conseguiu chegar nele: esquecido até este passo.</summary>
    internal int AvoidUntil;

    /// <summary>Da onça: quem ela persegue, ou 0.</summary>
    public int Prey { get; internal set; }
    /// <summary>A vila já foi avisada desta caçada.</summary>
    public bool Warned { get; internal set; }
    internal int Appetite, GiveUpAt, BiteAt;
    /// <summary>Furiosa até este passo.</summary>
    internal int Rage;
    internal readonly List<int> Path = [];
    internal int PathAt;

    internal int Tile => World.At(X, Y);
}

/// <summary>Animais: bandos selvagens, captura, cercas, pasto e caça.</summary>
public sealed partial class World
{
    private const int HerdPass = 100, PenLimit = 1500, MaxWild = 24, MaxHerd = 40, EscapeTicks = 1200, AnimalRange = 3000;

    public List<Animal> Animals { get; } = [];
    private bool _stocked, _grazed;

    /// <summary>Os primeiros bandos da região.</summary>
    private void Graze()
    {
        if (_grazed) return;
        _grazed = true;
        for (var i = 0; i < 8; i++) NewHerd(i, border: false);
    }
    private readonly byte[] _fence = new byte[Size * Size]; // dono * 4 + 1 planejada ou 2 pronta
    private readonly int[] _pen = new int[Size * Size]; // rodada * 4 + 1 em exame, 2 aberta, 3 fechada
    private readonly List<int> _flood = [];
    private int _penRound;

    public Animal? FindAnimal(int id) => Animals.Find(a => a.Id == id);

    // ---------- Cercas ----------

    /// <returns>0 sem cerca; 1 planejada; 2 pronta.</returns>
    public int FenceAt(int x, int y) => Inside(x, y) ? _fence[At(x, y)] & 3 : 0;

    /// <summary>As pessoas pulam a cerca e entram na água; os animais, não.</summary>
    internal bool CanGraze(int x, int y) => CanWalk(x, y) && _ground[At(x, y)] < Ground.Shallow && (_fence[At(x, y)] & 3) != 2;

    private void SetFence(int tile, int owner, int state)
    {
        if (_fence[tile] != 0) { Players[_fence[tile] >> 2].Fences.Remove(tile); Players[_fence[tile] >> 2].Planned.Remove(tile); }
        _fence[tile] = state == 0 ? (byte)0 : (byte)(owner << 2 | state);
        if (state == 0) return;
        Players[owner].Fences.Add(tile);
        if (state == 1) Players[owner].Planned.Add(tile);
    }

    /// <summary>Cerca na borda do retângulo ou, se ele tiver uma casa de largura, em linha.</summary>
    private string? DrawFence(int player, bool pasture, int x1, int y1, int x2, int y2)
    {
        if (x1 > x2) (x1, x2) = (x2, x1);
        if (y1 > y2) (y1, y2) = (y2, y1);
        var p = Players[player];
        if (pasture && (x2 - x1 < 4 || y2 - y1 < 4)) return "Mínimo de 5 casas de lado.";
        List<int> tiles = [];
        for (var y = y1; y <= y2; y++)
            for (var x = x1; x <= x2; x += y == y1 || y == y2 || x2 == x1 ? 1 : x2 - x1)
            {
                var tile = At(x, y);
                // Pedra, água e parede já seguram os animais; árvore e arbusto são tirados para a cerca passar.
                if (_fence[tile] == 0 && _occupied[tile] == 0 && (_amounts[tile] == 0 || _kinds[tile] is NodeKind.Tree or NodeKind.Berry) && _kinds[tile] != NodeKind.Fruit && _ground[tile] <= Ground.Ford
                    && (_zone[tile] == 0 || _zone[tile] >> 3 == player)) tiles.Add(tile);
            }
        if (tiles.Count == 0 && !pasture) return "Não dá para cercar aí.";
        if (p.Fences.Count + tiles.Count > Rules.MaxFences) return $"Limite: {Rules.MaxFences} casas de cerca.";
        if (p.Stock[(int)Resource.Wood] < tiles.Count) return $"Falta madeira: {tiles.Count}.";
        if (pasture && DrawZone(player, ZoneKind.Pasture, x1 + 1, y1 + 1, x2 - 1, y2 - 1, AreaLevel.Preferred) is { } problem) return problem;
        p.Stock[(int)Resource.Wood] -= tiles.Count;
        foreach (var tile in tiles) { SetZone(tile, player, ZoneKind.None); SetFence(tile, player, 1); }
        MapVersion++;
        return null;
    }

    /// <summary>O que só foi planejado devolve a madeira.</summary>
    private void EraseFences(int player, int x1, int y1, int x2, int y2)
    {
        var crossing = Units.Exists(u => u.Boat == 0 && BridgeAt(u.X, u.Y) == 2);
        foreach (var tile in Players[player].Fences.Where(t => t % Size >= x1 && t % Size <= x2 && t / Size >= y1 && t / Size <= y2).ToArray())
        {
            var bridge = _ground[tile] >= Ground.Shallow;
            if (bridge && crossing && (_fence[tile] & 3) == 2)
            {
                Notices.Add((player, "Há gente em uma ponte. Espere atravessarem para tirar."));
                return;
            }
            if ((_fence[tile] & 3) == 1) Players[player].Stock[(int)Resource.Wood] += bridge ? Rules.BridgeWood : 1;
            SetFence(tile, player, 0);
        }
    }

    private void RaiseFence(Unit u)
    {
        var tile = u.Target;
        if (_fence[tile] != (u.Owner << 2 | 1)) { NextFence(u); return; }
        var goal = new NearRect(tile % Size, tile / Size, 1, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            if (!u.Tried) GoTo(u, goal);
            else if (u.Auto) GiveUp(u);
            else Rest(u);
            return;
        }
        u.Working = true;
        u.Tried = false;
        var bridge = _ground[tile] >= Ground.Shallow;
        if ((u.Work += Effort(u, Duty.Build)) < (bridge ? Rules.BridgeWork : _amounts[tile] > 0 ? 3 * Rules.FenceWork : Rules.FenceWork)) return;
        if (_amounts[tile] > 0) { _amounts[tile] = 1; Take(tile); }
        SetFence(tile, u.Owner, 2);
        if (bridge) _unreachable.Clear(); // abriu caminho
        MapVersion++;
        if (Players[u.Owner].Planned.Count == 0) CheckPens();
        NextFence(u);
    }

    /// <summary>Quem foi mandado fazer a cerca segue por ela; quem está livre escolhe de novo.</summary>
    private void NextFence(Unit u)
    {
        var near = Players[u.Owner].Planned.Where(t => Approachable(t) && PathFinder.Distance(t % Size - u.X, t / Size - u.Y) < 150).DefaultIfEmpty(-1)
            .MinBy(t => t < 0 ? 0 : PathFinder.Distance(t % Size - u.X, t / Size - u.Y));
        if (u.Auto || near < 0) Rest(u); else Give(u, Order.Fence, near);
    }

    // ---------- Cercados ----------

    /// <summary>A casa fica em um pedaço de onde nenhum animal sai.</summary>
    public bool IsPenned(int x, int y) => _pen[At(x, y)] == _penRound * 4 + 3;

    private bool Closed(int start)
    {
        int open = _penRound * 4 + 2, closed = open + 1, looking = open - 1;
        if (_pen[start] == open || _pen[start] == closed) return _pen[start] == closed;
        _flood.Clear();
        _flood.Add(start);
        _pen[start] = looking;
        var shut = true;
        for (var i = 0; i < _flood.Count && shut; i++)
        {
            int x = _flood[i] % Size, y = _flood[i] / Size;
            for (var side = 0; side < 4; side++)
            {
                int nx = x + (side == 0 ? -1 : side == 1 ? 1 : 0), ny = y + (side == 2 ? -1 : side == 3 ? 1 : 0);
                if (!Inside(nx, ny) || !CanGraze(nx, ny)) continue;
                var tile = At(nx, ny);
                if (_pen[tile] == looking) continue;
                if (_pen[tile] == open || _flood.Count >= PenLimit) { shut = false; break; }
                _pen[tile] = looking;
                _flood.Add(tile);
            }
        }
        foreach (var tile in _flood) _pen[tile] = shut ? closed : open;
        return shut;
    }

    /// <summary>Acha os cercados fechados, o melhor de cada vila e quanto o pasto dá conta dos animais.</summary>
    private void CheckPens()
    {
        _penRound++;
        for (var i = 0; i < Players.Count; i++)
        {
            var p = Players[i];
            int good = 0, poor = 0, most = 5; // menos que isso é só uma clareira entre árvores
            p.Pen = -1;
            foreach (var start in p.Zones[(int)ZoneKind.Pasture])
            {
                if (!CanGraze(start % Size, start / Size)) continue;
                var known = _pen[start] >= _penRound * 4;
                if (!Closed(start)) continue;
                if (_ground[start] is Ground.Sand or Ground.Rock) poor++; else good += Rules.Fertility(_ground[start]);
                if (known) continue;
                // Pedaço novo: guarda o meio do pasto do maior deles.
                var pasture = _flood.FindAll(t => _zone[t] == (i << 3 | (int)ZoneKind.Pasture));
                if (pasture.Count > most) (most, p.Pen) = (pasture.Count, pasture[pasture.Count / 2]);
            }
            // Sem cercado em um acampamento, os animais ficam amarrados ao lado dele.
            if (p.Pen < 0 && CenterOf(i) is null && HomeOf(i) is not null) p.Pen = FreeNear(p.SpotX, p.SpotY + 1, 0);
            int goats = 0, need = 0;
            p.Herd = p.Goats = 0;
            foreach (var a in Animals)
            {
                if (a.Owner != i || a.Dead) continue;
                p.Herd++;
                if (!Closed(a.Tile)) continue;
                if (a.Kind == AnimalKind.Goat) { goats += a.Spec.Needs; if (a.Adult) p.Goats++; }
                else need += a.Spec.Needs;
            }
            // O bode aproveita primeiro a areia e a rocha.
            need = need * 100 + Math.Max(0, goats - poor) * 100;
            p.Fed = need == 0 ? 100 : Math.Min(100, good * 100 / need);
        }
    }

    public string? WhyNoPen(int player) => Players[player].Pen >= 0 ? null
        : Players[player].Zones[(int)ZoneKind.Pasture].Count == 0 ? "Falta um cercado."
        : Players[player].Planned.Count > 0 ? "O cercado ainda está em obras." : "O cercado está aberto em algum lugar ou é pequeno demais.";

    // ---------- Vida dos animais ----------

    private uint Dice(int a, int b) => MapGenerator.Hash(Seed + 50, a, b);

    private void AdvanceAnimals()
    {
        if (!_stocked) { _stocked = true; Graze(); NewJaguar(border: false); if (Dice(3, 9) % 100 < 40) NewJaguar(border: false); }
        for (var i = Animals.Count - 1; i >= 0; i--)
        {
            var a = Animals[i];
            if (a.Walking) a.Step++;
            if (a.Walking) continue;
            if (a.Dead) { if (Time >= a.NextMove) Animals.RemoveAt(i); continue; }
            if (a.Kind == AnimalKind.Jaguar) { Prowl(a); continue; }
            if (a.Human) { Assault(a); continue; }
            if (a.LedBy != 0)
            {
                if (Units.Find(u => u.Id == a.LedBy) is { Order: Order.Capture } u && u.Target == a.Id) continue;
                a.LedBy = 0; // largaram a corda no meio do caminho
            }
            if (Time < a.FleeUntil) Flee(a);
            else if (Time >= a.NextMove) Wander(a);
        }
        if (Time % HerdPass == 0) Tend();
    }

    private bool CanStep(Animal a, int dx, int dy) => CanGraze(a.X + dx, a.Y + dy) && (dx == 0 || dy == 0 || (CanGraze(a.X + dx, a.Y) && CanGraze(a.X, a.Y + dy)));

    private static void StepTo(Animal a, int x, int y, int length)
    {
        (a.FromX, a.FromY, a.X, a.Y) = (a.X, a.Y, x, y);
        (a.Step, a.StepLength) = (0, length);
    }

    /// <summary>Não foge: está no cercado ou amarrado ao acampamento.</summary>
    public bool IsKept(Animal a) => a.Owner >= 0 && (IsPenned(a.X, a.Y) || IsTied(a));
    private bool IsTied(Animal a) => CenterOf(a.Owner) is null && HomeOf(a.Owner) is { } camp && PathFinder.Distance(a.X - camp.X, a.Y - camp.Y) < 100;

    private void Wander(Animal a)
    {
        var dice = Dice(a.Id, Time);
        a.NextMove = Time + 15 + (int)(dice >> 8) % 60;
        int dx = (int)(dice % 3) - 1, dy = (int)(dice / 3 % 3) - 1;
        if (a.Owner >= 0 && !IsPenned(a.X, a.Y) && IsTied(a)) return;
        if (a.Owner < 0 && PathFinder.Distance(a.Home % Size - a.X, a.Home / Size - a.Y) > 50)
        {
            // Longe do bando: volta sem demora.
            (dx, dy) = (Math.Sign(a.Home % Size - a.X), Math.Sign(a.Home / Size - a.Y));
            if (!CanStep(a, dx, dy)) (dx, dy) = dice % 2 == 0 ? (dx, 0) : (0, dy);
            a.NextMove = Time + 12;
        }
        if ((dx | dy) != 0 && CanStep(a, dx, dy)) StepTo(a, a.X + dx, a.Y + dy, dx != 0 && dy != 0 ? 14 : 10);
    }

    private void Flee(Animal a)
    {
        int best = -1, far = PathFinder.Distance(a.X - a.FleeFrom % Size, a.Y - a.FleeFrom / Size);
        for (var i = 0; i < 9; i++)
        {
            int dx = i % 3 - 1, dy = i / 3 - 1;
            if (i == 4 || !CanStep(a, dx, dy) || PathFinder.Distance(a.X + dx - a.FleeFrom % Size, a.Y + dy - a.FleeFrom / Size) is var d && d <= far) continue;
            (best, far) = (i, d);
        }
        if (best < 0) { a.FleeUntil = 0; return; }
        // Um pouco mais devagar que uma pessoa, para a perseguição ter fim. O cavalo ganha de quem está a pé, mas não de outro cavalo.
        StepTo(a, a.X + best % 3 - 1, a.Y + best / 3 - 1, a.Kind == AnimalKind.Horse ? best % 2 == 0 ? 4 : 3 : best % 2 == 0 ? 8 : 6);
    }

    private void Scare(Animal a, int from) => (a.FleeFrom, a.FleeUntil) = (from, Time + 40);

    /// <summary>Um bando de um tipo sorteado. Não há garantia de aparecer o que a vila quer.</summary>
    private void NewHerd(int salt, bool border)
    {
        var herd = _nextId;
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var dice = Dice(Time + salt * 1000 + 1, attempt);
            int x = (int)(dice % Size), y = (int)(dice / Size % Size);
            if (border) (x, y) = (dice >> 20 & 3) switch { 0 => (x, 1), 1 => (x, Size - 2), 2 => (1, y), _ => (Size - 2, y) };
            if (!CanGraze(x, y) || Players.Exists(p => PathFinder.Distance(p.SpotX - x, p.SpotY - y) < 140)) continue;
            _penRound++;
            if (Closed(At(x, y))) continue; // ilha ou clareira fechada
            var kind = (dice >> 24) % 100 < 40 ? Info.Likes : (AnimalKind)((dice >> 8) % AnimalSpec.Tame);
            var count = 2 + (int)(dice >> 16 & 15) % (AnimalSpec.Of(kind).Herd - 1);
            for (var i = 0; i < count; i++)
            {
                var a = NewAnimal(kind, FreeNear(x, y, i * 2));
                (a.Home, a.Herd, a.Age) = (At(x, y), herd, i == count - 1 && count > 2 ? 0 : a.Spec.Grow);
            }
            break;
        }
        CheckPens();
    }

    private Animal NewAnimal(AnimalKind kind, int tile)
    {
        var a = new Animal { Id = _nextId++, Kind = kind, Health = AnimalSpec.Of(kind).Health };
        (a.X, a.Y) = (a.FromX, a.FromY) = (tile % Size, tile / Size);
        (a.Home, a.NextMove) = (tile, Time + a.Id * 7 % 40);
        Animals.Add(a);
        return a;
    }

    /// <summary>Posto no mapa já adulto, por quem viaja ou pelos testes.</summary>
    internal Animal Put(AnimalKind kind, int x, int y, int owner = -1, int tile = -1)
    {
        var a = NewAnimal(kind, tile >= 0 ? tile : At(x, y));
        (a.Owner, a.Age) = (owner, a.Spec.Grow);
        return a;
    }

    /// <summary>De tempos em tempos: crescimento, leite e ovos, crias, fugas e bandos novos.</summary>
    private void Tend()
    {
        CheckPens();
        foreach (var u in Units) if (!u.Hungry && u.Bleed == 0) u.Health = Math.Min(Unit.MaxHealth, u.Health + 1);
        foreach (var a in Animals)
        {
            if (a.Dead) continue;
            if (a.Kind == AnimalKind.Jaguar) { TendJaguar(a); continue; }
            if (a.Human) continue;
            a.Age = Math.Min(a.Spec.Grow, a.Age + HerdPass);
            if (a.Owner < 0)
            {
                if (Time % 900 == 0 && Dice(a.Herd, Time) is var way)
                {
                    int x = Math.Clamp(a.Home % Size + (int)(way % 17) - 8, 1, Size - 2), y = Math.Clamp(a.Home / Size + (int)(way / 17 % 17) - 8, 1, Size - 2);
                    if (CanGraze(x, y)) a.Home = At(x, y);
                }
                continue;
            }
            if (a.LedBy != 0) continue;
            var p = Players[a.Owner];
            if (IsPenned(a.X, a.Y))
            {
                a.Loose = 0;
                if (a.Task == AnimalTask.Capture) a.Task = AnimalTask.None;
                if (a.Adult) a.Product = Math.Min(a.Spec.Every, a.Product + HerdPass * p.Fed / 100);
            }
            else if (IsTied(a))
            {
                a.Loose = 0;
                if (a.Task == AnimalTask.Capture) a.Task = AnimalTask.None;
            }
            else if ((a.Loose += HerdPass) >= EscapeTicks)
            {
                Notices.Add((a.Owner, $"{a.Spec.Name}: fugiu. Animais só ficam em um cercado fechado."));
                (a.Owner, a.Loose, a.Product, a.Task, a.Home, a.Herd) = (-1, 0, 0, AnimalTask.None, a.Tile, a.Id);
            }
            else if (a.Task == AnimalTask.None) (a.Task, a.MarkedBy) = (AnimalTask.Capture, a.Owner); // alguém busca, assim que houver cercado
        }
        for (var i = 0; i < Players.Count; i++)
            for (var k = 0; k < AnimalSpec.Tame; k++)
            {
                if (Time % AnimalSpec.Of((AnimalKind)k).Breed != 0 || Players[i].Fed < 100 || Players[i].Herd >= MaxHerd) continue;
                var adults = Animals.FindAll(a => a.Owner == i && a.Kind == (AnimalKind)k && !a.Dead && a.Adult && a.LedBy == 0 && a.Task == AnimalTask.None && IsPenned(a.X, a.Y));
                for (var n = 0; n < adults.Count / 2 && n < 3; n++) NewAnimal((AnimalKind)k, adults[n].Tile).Owner = i;
                if (adults.Count > 1) Notices.Add((i, $"Nasceram filhotes: {adults[0].Spec.Plural}."));
            }
        if (Time % 1800 == 0 && Dice(Time, 3) % 100 < 65 && Animals.Count(a => a.Owner < 0 && !a.Dead && !a.Fierce) < MaxWild) NewHerd(0, border: true);
        if (Time % 3600 == 0 && Dice(Time, 4) % 100 < 50) NewJaguar(border: true);
    }

    // ---------- Ordens ----------

    /// <summary>Marca o animal e, se vierem colonos, já os manda.</summary>
    private string? OrderAnimal(int player, Animal a, AnimalTask task, List<Unit> units)
    {
        if (a.Owner >= 0 && a.Owner != player) return "Esse animal é de outra vila.";
        if (a.Dead) task = AnimalTask.Hunt;
        else if (task == AnimalTask.Hunt && a.Owner < 0 && !a.Human && Players[player].Faith.Follows(Doctrine.Mercy)) return NoHunting;
        if (a.Fierce && task == AnimalTask.Capture) return a.Human ? "Não dá para capturar." : "Onças não podem ser domadas.";
        if (task == AnimalTask.Capture)
        {
            if (a.Owner == player && IsKept(a)) return "Já está no cercado.";
            if (WhyNoPen(player) is { } missing) { if (units.Count > 0) return missing; Notices.Add((player, missing + " Fica marcado até lá.")); }
        }
        if (task == AnimalTask.None && a.Owner == player && units.Count > 0)
        {
            if (!a.Ready) return "Ainda não há o que colher dele.";
            Give(units[0], Order.Care, a.Id);
            return null;
        }
        if (a.Fierce && task == AnimalTask.Hunt && !a.Dead && units.TrueForAll(u => u.Child)) return "Ninguém disponível.";
        (a.Task, a.MarkedBy, a.AvoidUntil) = (task, player, 0);
        if (task == AnimalTask.None || units.Count == 0) return null;
        if (task == AnimalTask.Capture) units = [units.MinBy(u => PathFinder.Distance(u.X - a.X, u.Y - a.Y))!];
        else if (units.RemoveAll(u => u.Child) > 0 && units.Count == 0) return "Crianças não caçam.";
        foreach (var u in units) { Give(u, task == AnimalTask.Capture ? Order.Capture : Order.Hunt, a.Id); u.Wants = NodeKind.None; }
        return null;
    }

    private const string NoHunting = "Sua religião não permite caçar.";

    private string? MarkAnimals(int player, AnimalTask task, int x1, int y1, int x2, int y2)
    {
        if (task == AnimalTask.Hunt && Players[player].Faith.Follows(Doctrine.Mercy)) return NoHunting;
        if (x1 > x2) (x1, x2) = (x2, x1);
        if (y1 > y2) (y1, y2) = (y2, y1);
        var found = 0;
        foreach (var a in Animals)
        {
            // Os da vila só um a um, para ninguém abater o rebanho sem querer.
            if (a.Dead || a.Fierce && task != AnimalTask.None || a.X < x1 || a.X > x2 || a.Y < y1 || a.Y > y2 || a.Owner >= 0 && (a.Owner != player || task != AnimalTask.None)) continue;
            if (task == AnimalTask.None && a.MarkedBy != player) continue;
            (a.Task, a.MarkedBy, a.AvoidUntil) = (task, player, 0);
            found++;
        }
        if (task == AnimalTask.None) return null;
        if (found == 0) return "Nenhum animal selvagem aí.";
        if (task == AnimalTask.Capture && WhyNoPen(player) is { } missing) Notices.Add((player, missing + " Ficam marcados até lá."));
        return null;
    }

    private int FindAnimalWork(Unit u, Duty duty)
    {
        int best = -1, nearest = int.MaxValue;
        foreach (var a in Animals)
        {
            // Ninguém vai atrás de uma onça por conta própria: iriam um por um.
            var wanted = !a.Fierce && duty == Duty.Hunt ? a.Task == AnimalTask.Hunt && a.MarkedBy == u.Owner
                : !a.Dead && (a.Task == AnimalTask.Capture ? a.MarkedBy == u.Owner && a.LedBy == 0 && Players[u.Owner].Pen >= 0 : a.Task == AnimalTask.None && a.Owner == u.Owner && a.Ready);
            if (!wanted || Time < a.AvoidUntil || _claimed.Contains(-a.Id) || PathFinder.Distance(a.X - u.X, a.Y - u.Y) is var d && d >= nearest) continue;
            (best, nearest) = (a.Id, d);
        }
        return best;
    }

    // ---------- Colonos com os animais ----------

    /// <summary>Chega perto de um alvo que anda: refaz o caminho ao fim dele, se o animal já não está lá.</summary>
    private bool Approach(Unit u, Animal a, int reach)
    {
        var goal = new NearRect(a.X, a.Y, 1, reach);
        if (goal.Reached(u.X, u.Y)) return true;
        if (Time >= a.FleeUntil && goal.Estimate(u.X, u.Y) < 40) a.NextMove = Math.Max(a.NextMove, Time + 20); // olha quem chega
        if (_paths.Spent >= SearchBudget) return false;
        if (a.Fierce ? RouteThroughWoods(u, ref goal) : Route(u, ref goal, AnimalRange)) { u.PathAt = 0; return false; }
        LetGo(u, a);
        return false;
    }

    private void LetGo(Unit u, Animal a)
    {
        a.AvoidUntil = Time + 600;
        if (a.LedBy == u.Id) a.LedBy = 0;
        Rest(u);
    }

    /// <summary>A corda ajuda, mas não garante. A cavalo, com prática e boa mira (a de quem caça), é quase certo.</summary>
    public int CaptureChance(Unit u, Animal a) => Math.Min(u.Mounted ? 98 : 95, a.Spec.Chance + (Players[u.Owner].Knows(Tech.Ropes) ? 25 : 0) + 4 * u.SkillIn(Duty.Animals) + (u.Mounted ? 30 + 3 * u.SkillIn(Duty.Hunt) : 0));

    private void Capture(Unit u)
    {
        var p = Players[u.Owner];
        if (FindAnimal(u.Target) is not { Dead: false } a || a.Owner >= 0 && a.Owner != u.Owner || a.LedBy != 0 && a.LedBy != u.Id || p.Pen < 0) { Rest(u); return; }
        if (a.LedBy == u.Id)
        {
            if (u.Tile != p.Pen)
            {
                if (_paths.Spent >= SearchBudget) return;
                var pen = new NearRect(p.Pen % Size, p.Pen / Size, 1, 0);
                if (Route(u, ref pen)) u.PathAt = 0; else LetGo(u, a);
                return;
            }
            if (a.Walking) return;
            if (a.Tile != u.Tile) StepTo(a, u.X, u.Y, Rules.StraightStep);
            (a.LedBy, a.Loose, a.Task) = (0, 0, AnimalTask.None);
            Rest(u);
            return;
        }
        if (a.Owner == u.Owner && IsKept(a)) { Rest(u); return; }
        if (!Approach(u, a, 1)) return;
        a.NextMove = Time + 20;
        u.Working = true;
        if (a.Owner < 0)
        {
            var price = p.Knows(Tech.Ropes) ? (a.Spec.Price + 1) / 2 : a.Spec.Price;
            if (p.Stock[(int)Resource.Food] < price)
            {
                Notices.Add((u.Owner, $"Falta comida para atrair: {a.Spec.Name.ToLowerInvariant()} pede {price}."));
                LetGo(u, a);
                return;
            }
            if ((u.Work += Effort(u, Duty.Animals)) < Rules.TameWork) return;
            u.Work = 0;
            p.Stock[(int)Resource.Food] -= price;
            if (Dice(a.Id, Time) % 100 >= CaptureChance(u, a)) { Scare(a, u.Tile); return; }
            a.Owner = u.Owner;
            a.Product = 0;
        }
        (a.LedBy, a.FleeUntil) = (u.Id, 0);
    }

    /// <summary>O animal na corda ocupa a casa que o colono deixou.</summary>
    private void Pull(Unit u)
    {
        if (FindAnimal(u.Target) is { } a && a.LedBy == u.Id) StepTo(a, u.FromX, u.FromY, u.StepLength);
    }

    private void Hunt(Unit u)
    {
        if (u.Child || FindAnimal(u.Target) is not { } a || a.Owner >= 0 && a.Owner != u.Owner && !a.Dead) { Rest(u); return; }
        if (a.Dead) { Butcher(u, a); return; }
        if (a.Owner < 0 && !a.Human && Players[u.Owner].Faith.Follows(Doctrine.Mercy) || a.Task != AnimalTask.Hunt && !(u.Auto && u.Job == Duty.Hunt && a is { Owner: < 0, Task: AnimalTask.None })) { Rest(u); return; }
        if (!Approach(u, a, Players[u.Owner].Knows(Tech.Bows) ? 4 : 1)) return;
        u.Working = true;
        if ((u.Work += Effort(u, Duty.Hunt)) < Rules.HitWork) return;
        u.Work = 0;
        if (a.Fierce) { Provoke(a, u, Strike(u)); if (a.Dead) Rest(u); return; }
        a.Health -= 1 + u.SkillIn(Duty.Hunt) / 3 + Weapons.Of(u.Weapon).Hunt;
        Spill(a.Tile);
        if (!a.Dead) { Scare(a, u.Tile); return; }
        Fell(a, u.Owner);
    }

    private void Fell(Animal a, int player)
    {
        a.Health = a.LedBy = 0;
        (a.Task, a.MarkedBy) = (AnimalTask.Hunt, player); // o que sobrar, alguém busca
        (a.Meat, a.Hide) = a.Adult ? (a.Spec.Meat, a.Spec.Hide) : (a.Spec.Meat / 3, a.Spec.Hide / 3);
        a.NextMove = Time + 6000; // o que ninguém buscar se perde
    }

    private void Butcher(Unit u, Animal a)
    {
        if (a.Meat + a.Hide == 0) { Animals.Remove(a); Rest(u); return; }
        var item = a.Meat > 0 ? Item.Meat : Item.Leather;
        if (u.Amount > 0 && u.Carries != item || u.Amount >= CapacityOf(u)) { u.Returning = true; u.ClearPath(); return; }
        if (!Approach(u, a, 1)) return;
        u.Working = true;
        if ((u.Work += Effort(u, Duty.Hunt) * (u.Weapon == Weapon.Knife ? 2 : 1)) < Rules.ButcherWork) return;
        u.Work = 0;
        u.Carries = item;
        u.Amount++;
        if (item == Item.Meat) a.Meat--; else a.Hide--;
        if (a.Meat + a.Hide == 0) { Animals.Remove(a); u.Returning = true; u.ClearPath(); }
    }

    /// <summary>Ordenhar, tosquiar ou juntar os ovos.</summary>
    private void Care(Unit u)
    {
        if (FindAnimal(u.Target) is not { Ready: true } a || a.Owner != u.Owner) { Rest(u); return; }
        if (u.Amount > 0 && (u.Carries != Items.From(a.Kind) || u.Amount + a.Spec.Amount > CapacityOf(u))) { BringHome(u); return; }
        if (!Approach(u, a, 1)) return;
        a.NextMove = Time + 20;
        u.Working = true;
        if ((u.Work += Effort(u, Duty.Animals)) < Rules.CareWork) return;
        a.Product = 0;
        u.Carries = Items.From(a.Kind);
        u.Amount = Math.Min(CapacityOf(u), u.Amount + a.Spec.Amount);
        if (u.Auto) Rest(u); else BringHome(u);
    }

    private int CapacityOf(Unit u) => Players[u.Owner].Capacity * (u.Has(Gift.Strong) ? 3 : 2) / (u.Child ? 4 : 2) + (u.Boat != 0 ? Rules.BoatLoad : 0);
}
