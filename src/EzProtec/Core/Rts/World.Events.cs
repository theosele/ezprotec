namespace EzProtec.Core.Rts;

/// <summary>Visitas, sorte e ataques: um acontecimento por dia, mais ou menos. Ataques crescem com a vila e sempre avisam antes.</summary>
public sealed partial class World
{
    private const int GuestTicks = 1200, RaidTicks = 3000, GatherBefore = 300, RaidBite = 25, FirstRaid = DayTicks + NightAt, LootPerRaider = 15;

    private int _nextEvent = FirstRaid + 1800;
    /// <summary>O maluco da clava já veio.</summary>
    private bool _metMadman;

    private void CheckEvents()
    {
        if (!Lively || Units.Count == 0) return;
        for (var i = 0; i < Players.Count; i++)
        {
            var p = Players[i];
            if (p.Guest is not null && Time >= p.GuestUntil) p.Guest = null;
            if (CenterOf(i) is null) continue;
            CheckGoal(i);
            if (!_metMadman && (Time >= FirstRaid || p.Goal == Goals.Last && IsNight && Hour < DayTicks - 600))
            {
                _metMadman = true;
                Raid(i, AnimalKind.Madman, 1);
                return;
            }
            if (Time < _nextEvent) continue;
            var dice = Dice(8_000_009, Time);
            _nextEvent = Time + 3000 + (int)(dice >> 10) % 3000;
            Happen(i, dice % 100);
        }
    }

    internal void Happen(int player, uint luck)
    {
        var p = Players[player];
        if (luck < 40 && p.Units >= 6 && Raid(player, AnimalKind.Raider, Math.Min(6, (p.Units - 2) / (Level == Difficulty.Hard ? 4 : Level == Difficulty.Normal ? 6 : 9) + p.Era))) return;
        if (luck < 70)
        {
            Visit(player);
            return;
        }
        if (luck < 85)
        {
            var before = Animals.Count;
            NewHerd(7, border: true);
            if (Animals.Count > before) Notices.Add(new(player, $"Um bando chegou à região: {Animals[^1].Spec.Plural}.", NewsKind.Good, Animals[^1].Tile));
            return;
        }
        foreach (var tile in _changed.Where(c => c.Value > Time && _kinds[c.Key] is NodeKind.Berry or NodeKind.Fruit).Select(c => c.Key).ToArray()) _changed[tile] = Time;
        Notices.Add(new(player, "Safra boa: as frutas voltaram.", NewsKind.Good, -1));
    }

    // ---------- Viajante ----------

    internal void Visit(int player)
    {
        var u = new Unit { Id = _nextId++, Owner = player, X = 1, Y = 1 };
        u.Face = MapGenerator.Hash(Seed + 40, u.Id, 11);
        GiveInterests(u);
        KeepNameNew(u);
        var dice = Dice(u.Id, 31);
        if (dice % 2 == 0) u.Gift = (Gift)(1 + dice / 2 % 4);
        u.Experience[(int)(dice >> 8) % Rules.DutyCount] = 8000 + (int)(dice >> 12) % 20000;
        u.Job = (Duty)((dice >> 8) % Rules.DutyCount);
        (Players[player].Guest, Players[player].GuestUntil) = (Pack(u), Time + GuestTicks);
    }

    private string? Receive(int player, bool stay)
    {
        var p = Players[player];
        if (p.Guest is not { } guest) return "Já foi embora.";
        if (stay)
        {
            if (p.Units + QueueOf(player) >= p.Room) return "Falta moradia.";
            // Entra pela beira do mapa mais próxima que dê caminho; senão, aparece na vila.
            Unpack(guest, player, FreeNear(p.SpotX, p.SpotY + 3, 0));
            Recount();
        }
        p.Guest = null;
        return null;
    }

    // ---------- Ataques ----------

    /// <summary>Junta o bando na beira do mapa, de onde haja caminho até a vila.</summary>
    internal bool Raid(int player, AnimalKind kind, int count)
    {
        var home = CenterOf(player)!;
        List<int> path = [];
        for (var attempt = 0; attempt < 24; attempt++)
        {
            var dice = Dice(Time + 9_000_011, attempt);
            var along = 4 + (int)(dice % (Size - 8));
            var side = (int)(dice >> 20 & 3);
            var (x, y) = side switch { 0 => (along, 1), 1 => (along, Size - 2), 2 => (1, along), _ => (Size - 2, along) };
            if (!CanGraze(x, y)) continue;
            _prowling = _throughWoods = true;
            var goal = new NearRect(home.X, home.Y, home.Spec.Size, 2);
            var open = _paths.Find(At(x, y), ref goal, path, AnimalRange);
            _prowling = _throughWoods = false;
            if (!open) continue;
            for (var i = 0; i < count; i++)
            {
                var a = Put(kind, 0, 0, tile: FreeNear(x, y, i));
                (a.Herd, a.Rage, a.GiveUpAt, a.NextMove) = (a.Id, int.MaxValue, Time + RaidTicks, Time + GatherBefore + i * 5);
            }
            Notices.Add(new(player, kind == AnimalKind.Madman ? $"Um maluco com uma clava vem do {Sides[side]}!" : $"Ataque! {(count == 1 ? "1 saqueador vem" : $"{count} saqueadores vêm")} do {Sides[side]}.", NewsKind.Bad, Animals[^1].Tile));
            return true;
        }
        return false;
    }

    private static readonly string[] Sides = ["norte", "sul", "oeste", "leste"];

    /// <summary>Um passo de quem ataca a vila: vai até a pessoa mais próxima, bate e, vencido ou cansado, vai embora.</summary>
    private void Assault(Animal a)
    {
        if (Time < a.NextMove) return;
        _prowling = _throughWoods = true;
        try
        {
            if (IsAngry(a) && Time >= a.GiveUpAt)
            {
                a.Rage = a.Prey = 0;
                if (a.Kind == AnimalKind.Raider && Buildings.Find(b => b.Kind == BuildingKind.Center) is { } home && PathFinder.Distance(home.X - a.X, home.Y - a.Y) < 200)
                {
                    var stock = Players[home.Owner].Stock;
                    var loot = Math.Min(LootPerRaider, stock[(int)Resource.Food]);
                    stock[(int)Resource.Food] -= loot;
                    if (loot > 0) Notices.Add(new(home.Owner, $"Um saqueador levou {loot} de comida.", NewsKind.Bad, home.Y * Size + home.X));
                }
            }
            if (!IsAngry(a))
            {
                int left = a.X, up = a.Y, right = Size - 1 - a.X, down = Size - 1 - a.Y, least = Math.Min(Math.Min(left, right), Math.Min(up, down));
                if (least <= 2 || !Walk(a, least == left ? At(1, a.Y) : least == right ? At(Size - 2, a.Y) : least == up ? At(a.X, 1) : At(a.X, Size - 2), 4) && Time >= a.GiveUpAt + 600) { Animals.Remove(a); return; }
                if (a.Path.Count == 0) a.NextMove = Time + 20;
                return;
            }
            var u = Units.Find(o => o.Id == a.Prey);
            if (u is null || !IsPrey(u) || a.PathAt >= a.Path.Count)
            {
                u = Units.Where(IsPrey).MinBy(o => (PathFinder.Distance(o.X - a.X, o.Y - a.Y), o.Id));
                a.Prey = u?.Id ?? 0;
            }
            if (u is null) { a.NextMove = Time + 50; return; }
            if (Math.Max(Math.Abs(u.X - a.X), Math.Abs(u.Y - a.Y)) > 1)
            {
                if (!Walk(a, u.Tile, 5)) { a.Prey = 0; a.NextMove = Time + 50; }
                return;
            }
            if (Time < a.BiteAt) return;
            a.BiteAt = Time + RaidBite;
            a.Path.Clear();
            Attack(a, u);
        }
        finally { _prowling = _throughWoods = false; }
    }

    // ---------- Objetivos ----------

    private void CheckGoal(int player)
    {
        var p = Players[player];
        if (p.Goal < Goals.Count && Reached(player, p.Goal)) p.Goal++;
    }

    private bool Reached(int player, int goal)
    {
        var p = Players[player];
        bool Built(BuildingKind kind) => Buildings.Exists(b => b.Owner == player && b.Done && b.Kind == kind);
        return goal switch
        {
            0 => Units.Exists(u => u.Owner == player && u.Job is not null),
            1 => _areas.Values.Any(a => a.Owner == player),
            2 => Built(BuildingKind.Hut),
            3 => p.Units > Rules.StartUnits,
            4 => Built(BuildingKind.School),
            5 => p.Known != 0,
            6 => Built(BuildingKind.Torch),
            7 => Units.Exists(u => u.Owner == player && u.Job == Duty.Guard),
            8 => p.Faith.Level > 0,
            9 => p.Travelled,
            _ => _metMadman && !Animals.Exists(a => a is { Kind: AnimalKind.Madman, Dead: false }),
        };
    }
}

/// <summary>Os primeiros passos, um por vez. A tela mostra; o mundo diz quando foi cumprido.</summary>
public static class Goals
{
    public static readonly (string Title, string Where)[] All =
    [
        ("Dê uma profissão a alguém", "Colonos (C)"), ("Marque uma área de trabalho", "Áreas"), ("Construa uma cabana", "Construções > Moradia"), ("Crie um colono", "Clique na fogueira ou em uma cabana"),
        ("Construa a Casa do saber", "Construções > Conhecimento"), ("Conclua uma pesquisa", "Pesquisa"), ("Ilumine a noite com uma tocha", "Construções > Luz"), ("Nomeie um guarda", "Colonos (C)"),
        ("Construa um santuário", "Construções > Fé"), ("Mande uma expedição", "Mundo (M)"), ("Enfrente o maluco da clava", "Ele vem à noite"),
    ];
    public static int Count => All.Length;
    public static int Last => All.Length - 1;
}
