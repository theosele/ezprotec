using System.IO;
using System.Text;

namespace EzProtec.Core.Rts;

/// <summary>
/// Um período do mundo sob o mesmo anfitrião. A sequência deles diz se uma cópia é só mais antiga que outra ou se as duas
/// seguiram caminhos diferentes.
/// </summary>
/// <param name="Start">Passo em que começou.</param>
/// <param name="Players">Quantos chegaram a jogar juntos nele.</param>
public readonly record struct Epoch(ulong Id, int Start, int Players);

/// <summary>O que se sabe de um mundo salvo sem abrir as regiões.</summary>
/// <param name="Members">Quem já tem vila, a começar por quem criou o mundo.</param>
/// <param name="Invited">Quem foi convidado e ainda não entrou.</param>
/// <param name="Present">Quantos estavam no jogo.</param>
public sealed record PlanetCard(string Id, int Time, int Present, List<Epoch> Story, List<string> Members, List<string> Invited)
{
    /// <summary>Quem conduzia está sempre alguns passos à frente quando cai: um avanço destes não é outro caminho.</summary>
    private const int Slack = 10 * Rules.TicksPerSecond;

    /// <summary>Maior que zero se esta cópia vale mais que a outra, menor que zero se vale menos.</summary>
    /// <param name="lost">Passos que só existem na que vale menos: zero quando ela é apenas mais antiga.</param>
    public int Compare(PlanetCard other, out int lost)
    {
        lost = 0;
        int mine = Story.Count - 1, theirs = -1;
        for (; mine >= 0 && (theirs = other.Story.FindIndex(e => e.Id == Story[mine].Id)) < 0; mine--) { }
        // Passo até onde as duas foram a mesma.
        int Leaves(PlanetCard c, int last) => last + 1 < c.Story.Count ? c.Story[last + 1].Start : c.Time;
        var split = mine < 0 ? 0 : Math.Min(Leaves(this, mine), Leaves(other, theirs));
        int here = Time - split, there = other.Time - split;
        if (here <= 0 && there <= 0) return Later(Story, mine).CompareTo(Later(other.Story, theirs));
        if (here <= 0) return -1;
        if (there <= 0) return 1;
        bool stayed = mine + 1 == Story.Count, stayedThere = theirs + 1 == other.Story.Count; // o mesmo anfitrião desde a separação
        if (stayed != stayedThere && (stayed ? here : there) <= Slack) { lost = stayed ? here : there; return stayed ? -1 : 1; }
        // Seguiram separadas: vale a que juntou mais gente e, no empate, a que avançou mais.
        static int Crowd(PlanetCard c, int last) => c.Story.Skip(last + 1).Select(e => e.Players).DefaultIfEmpty(c.Present).Max();
        var order = (Crowd(this, mine), Time, Story[^1].Id).CompareTo((Crowd(other, theirs), other.Time, other.Story[^1].Id));
        lost = order > 0 ? there : here;
        return order;
        static ulong Later(List<Epoch> story, int last) => last + 1 < story.Count ? story[^1].Id : 0;
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(Id); w.Write(Time); w.Write((byte)Present);
        w.Write((byte)Story.Count);
        foreach (var e in Story) { w.Write(e.Id); w.Write(e.Start); w.Write((byte)e.Players); }
        foreach (var list in (List<string>[])[Members, Invited]) { w.Write((byte)list.Count); foreach (var key in list) w.Write(key); }
    }

    internal static PlanetCard Read(BinaryReader r)
    {
        var (id, time) = (r.ReadString(), World.Range(r.ReadInt32(), 0, int.MaxValue));
        World.Check(IsId(id));
        int present = World.Range(r.ReadByte(), 0, World.MaxPlayers);
        List<Epoch> story = [];
        for (var n = World.Range(r.ReadByte(), 1, Planet.MaxStory); n > 0; n--) story.Add(new Epoch(r.ReadUInt64(), World.Range(r.ReadInt32(), 0, int.MaxValue), World.Range(r.ReadByte(), 1, World.MaxPlayers)));
        List<string> Keys(int most) { List<string> keys = []; for (var n = World.Range(r.ReadByte(), 0, most); n > 0; n--) keys.Add(Planet.ReadKey(r)); return keys; }
        return new PlanetCard(id, time, present, story, Keys(World.MaxPlayers), Keys(Planet.MaxInvited));
    }

    /// <summary>Vira nome de arquivo, então só vale o formato exato.</summary>
    public static bool IsId(string id) => id.Length == 32 && id.All(char.IsAsciiHexDigitLower);
}

/// <summary>
/// O mundo com amigos. Cada um tem o mundo inteiro e roda os mesmos passos; só as ordens passam pela rede. A vila de quem
/// está fora do jogo fica parada e fechada.
/// </summary>
public sealed partial class Planet
{
    internal const int MaxStory = 64, MaxInvited = 32;
    /// <summary>Quem caiu tem este tempo para voltar antes de as visitas na vila dele, e a gente dele na dos outros, irem para casa.</summary>
    internal const int ReturnTicks = 20 * Rules.TicksPerSecond;

    public string Id { get; private set; } = Guid.NewGuid().ToString("N");
    private readonly List<Epoch> _story = [new Epoch(NewEpoch(), 0, 1)];
    private readonly List<string> _invited = [];
    private readonly Dictionary<string, int> _away = []; // quem está fora do jogo -> desde que passo

    public PlanetCard Card => new(Id, Time, _homes.Count - _away.Count, [.. _story], [.. _homes.Keys], [.. _invited]);
    public IReadOnlyList<string> Invited => _invited;
    public bool IsAway(string key) => _away.ContainsKey(key);
    public bool Admits(string key) => _homes.ContainsKey(key) || _invited.Contains(key);
    public bool IsFull => _homes.Count >= World.MaxPlayers;
    /// <summary>De quem é a vila da região, ou null.</summary>
    public string? OwnerOf(int x, int y) { foreach (var (key, home) in _homes) if (home == (x, y)) return key; return null; }
    /// <summary>O lugar do jogador na ordem de chegada ao mundo; dá a cor dele em todas as regiões.</summary>
    public int NumberOf(string key) { var i = 0; foreach (var home in _homes.Keys) { if (home == key) return i; i++; } return 0; }
    public string NameOf(string key) => _homes.TryGetValue(key, out var home) && _live.TryGetValue(home, out var world) ? world.Players.Find(p => p.Key == key)?.Name ?? "" : "";

    private static ulong NewEpoch() => BitConverter.ToUInt64(Guid.NewGuid().ToByteArray());

    /// <summary>Marca que alguém passou a conduzir o mundo a partir daqui.</summary>
    internal void StartEpoch(int players)
    {
        _story.Add(new Epoch(NewEpoch(), Time, Math.Clamp(players, 1, World.MaxPlayers)));
        if (_story.Count > MaxStory) _story.RemoveAt(0);
    }

    internal void CountPlayers(int players) { if (players > _story[^1].Players) _story[^1] = _story[^1] with { Players = Math.Min(players, World.MaxPlayers) }; }

    internal void SetAway(string key, bool away)
    {
        if (!_homes.ContainsKey(key)) return;
        if (!away) _away.Remove(key); else _away.TryAdd(key, Time);
    }

    internal void Invite(string key) { if (!Admits(key) && _invited.Count < MaxInvited) _invited.Add(key); }

    /// <summary>Alguém que está no jogo tem o que fazer ali. Uma vila que perdeu todos ainda pode estar criando alguém.</summary>
    private bool IsAwake(World world)
    {
        if (_away.Count == 0) return world.Units.Count > 0 || world.Parties.Count > 0 || world.Buildings.Exists(b => World.Trains(b) && b.Queue > 0);
        if (OwnerOf(world.RegionX, world.RegionY) is { } owner && _away.ContainsKey(owner)) return false;
        bool Here(int player) => !_away.ContainsKey(world.Players[player].Key);
        return world.Units.Exists(u => Here(u.Owner)) || world.Parties.Exists(p => Here(p.Owner)) || world.Buildings.Exists(b => World.Trains(b) && b.Queue > 0 && Here(b.Owner));
    }

    private void SendGuestsHome(World world)
    {
        if (_away.Count == 0) return;
        var owner = OwnerOf(world.RegionX, world.RegionY);
        if (owner is not null && _away.TryGetValue(owner, out var since))
        {
            if (Time - since < ReturnTicks) return;
            for (var i = 0; i < world.Players.Count; i++)
                if (world.Players[i].Key != owner && _homes.TryGetValue(world.Players[i].Key, out var home)) world.SendHome(i, home);
            return;
        }
        // Onde só há gente de quem está fora, tudo espera por eles.
        if (!IsAwake(world)) return;
        for (var i = 0; i < world.Players.Count; i++)
            if (world.Players[i].Key != owner && _away.TryGetValue(world.Players[i].Key, out var gone) && Time - gone >= ReturnTicks && _homes.TryGetValue(world.Players[i].Key, out var home)) world.SendHome(i, home);
    }

    private string? WhyClosed(int x, int y) => OwnerOf(x, y) is { } owner && _away.ContainsKey(owner) ? $"{NameOf(owner)} está fora do jogo, e a vila fica fechada." : null;

    /// <summary>O dono saiu do jogo com eles no caminho: voltam dali.</summary>
    private bool TurnBack(Caravan c)
    {
        var (x, y) = (c.Group.ToX, c.Group.ToY);
        if (WhyClosed(x, y) is not { } reason || !_homes.TryGetValue(c.Key, out var home) || home == (x, y)) return false;
        (c.Group.ToX, c.Group.ToY, c.Group.Errand) = (home.X, home.Y, Errand.Free);
        var ticks = TravelTicks(Distance(x, y, home.X, home.Y), c.Group.People.TrueForAll(t => t.Mounted), c.Group.Rafts);
        Caravans.Add(new Caravan { Key = c.Key, FromX = x, FromY = y, Group = c.Group, Total = ticks, Left = ticks });
        Notices.Add((c.Key, reason + " A expedição está voltando.", null));
        return true;
    }

    // ---------- Acontecimentos ----------

    /// <summary>Aplica o que veio pela rede. Tem de dar o mesmo resultado em todos os computadores.</summary>
    /// <returns>Null se foi aceito; senão, o motivo.</returns>
    internal string? Apply(PlanetEvent e)
    {
        switch (e.Kind)
        {
            case PlanetEventKind.Order when e.Command is not null && _live.TryGetValue((e.X, e.Y), out var world):
                return IsAway(e.Key) ? "Fora do jogo." : world.Apply(world.Players.FindIndex(p => p.Key == e.Key), e.Command);
            case PlanetEventKind.Enter when Admits(e.Key):
                if (Join(e.Key, e.Text) is null) return "Não cabe mais ninguém neste mundo.";
                _invited.Remove(e.Key);
                SetAway(e.Key, false);
                return null;
            case PlanetEventKind.Exit: SetAway(e.Key, true); return null;
            case PlanetEventKind.Invite: Invite(e.Key); return null;
            case PlanetEventKind.Refuse: _invited.Remove(e.Key); return null;
            default: return "Pedido inválido.";
        }
    }

    /// <summary>Um número que só é igual se os dois mundos também forem. Rápido o bastante para conferir a cada poucos segundos.</summary>
    internal ulong Digest()
    {
        var sum = 14695981039346656037UL;
        void Add(int value) => sum = (sum ^ (uint)value) * 1099511628211UL;
        Add(Time); Add(_away.Count); Add(_stored.Count + _live.Count);
        foreach (var c in Caravans) { Add(c.Left); Add(c.Group.People.Count); Add(c.Group.ToX * 100 + c.Group.ToY); }
        foreach (var lord in _homes.Keys.Select(LordOf)) Add(NumberOf(lord));
        foreach (var home in _homes.Values) _live[home].AddTo(Add);
        foreach (var world in _live.Values.Where(w => w.Units.Count > 0).OrderBy(w => w.RegionY * 100 + w.RegionX)) world.AddTo(Add);
        return sum;
    }

    // ---------- Save ----------

    /// <summary>Vem antes de tudo no arquivo, para <see cref="Peek"/> ler só isto.</summary>
    private void WriteShared(BinaryWriter w)
    {
        Card.Write(w);
        w.Write((byte)_away.Count);
        foreach (var (key, since) in _away) { w.Write(key); w.Write(since); }
    }

    private sealed record Shared(PlanetCard Card, List<(string Key, int Since)> Away);

    private static Shared ReadShared(BinaryReader r)
    {
        var shared = new Shared(PlanetCard.Read(r), []);
        for (var n = World.Range(r.ReadByte(), 0, World.MaxPlayers); n > 0; n--) shared.Away.Add((ReadKey(r), World.Range(r.ReadInt32(), 0, int.MaxValue)));
        return shared;
    }

    private void Take(Shared shared)
    {
        World.Check(shared.Card.Time == Time && shared.Card.Members.SequenceEqual(_homes.Keys));
        Id = shared.Card.Id;
        _story.Clear();
        _story.AddRange(shared.Card.Story);
        _invited.AddRange(shared.Card.Invited);
        foreach (var (key, since) in shared.Away) World.Check(_homes.ContainsKey(key) && _away.TryAdd(key, since));
    }

    internal static string ReadKey(BinaryReader r) { var key = r.ReadString(); World.Check(key.Length is > 0 and <= 64); return key; }

    /// <summary>Lê só a identificação de um mundo salvo; null se ele é de antes de haver uma, ou não é válido.</summary>
    public static PlanetCard? Peek(byte[] data)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            return r.ReadByte() == Marker && r.ReadByte() is 8 or FormatVersion ? PlanetCard.Read(r) : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or ArgumentException) { return null; }
    }
}

internal enum PlanetEventKind : byte { Order, Enter, Exit, Invite, Refuse }

/// <summary>O que muda o mundo de fora da simulação: a ordem de alguém, ou alguém que entra, sai ou é convidado.</summary>
/// <param name="X">Região da ordem.</param>
/// <param name="Text">Nome de quem entra.</param>
internal sealed record PlanetEvent(PlanetEventKind Kind, string Key, int X = 0, int Y = 0, RtsCommand? Command = null, string Text = "")
{
    public void Write(BinaryWriter w)
    {
        w.Write((byte)Kind); w.Write(Key); w.Write((sbyte)X); w.Write((sbyte)Y); w.Write(Text);
        if (Kind != PlanetEventKind.Order) return;
        var c = Command!;
        w.Write((byte)c.Kind); w.Write(c.X); w.Write(c.Y); w.Write(c.Arg); w.Write(c.X2); w.Write(c.Y2); w.Write((byte)c.Level); w.Write((byte)c.Replant);
        foreach (var list in (int[]?[])[c.Units, c.Cargo]) { w.Write((short)(list?.Length ?? -1)); foreach (var n in list ?? []) w.Write(n); }
        w.Write(c.Text is not null); w.Write(c.Text ?? "");
    }

    public static PlanetEvent Read(BinaryReader r)
    {
        var kind = (PlanetEventKind)World.Range(r.ReadByte(), 0, (int)PlanetEventKind.Refuse);
        var (key, x, y, text) = (Planet.ReadKey(r), World.Range(r.ReadSByte(), -Planet.ReachX, Planet.ReachX), World.Range(r.ReadSByte(), -Planet.ReachY, Planet.ReachY), r.ReadString());
        World.Check(text.Length <= 64);
        if (kind != PlanetEventKind.Order) return new PlanetEvent(kind, key, x, y, null, text);
        var c = new RtsCommand((CommandKind)World.Range(r.ReadByte(), 0, (int)CommandKind.Task), null, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(),
            Level: (AreaLevel)World.Range(r.ReadByte(), 0, (int)AreaLevel.Exclusive), Replant: (Replant)World.Range(r.ReadByte(), 0, (int)Replant.Never));
        int[]? List() { var n = World.Range(r.ReadInt16(), -1, 256); if (n < 0) return null; var list = new int[n]; for (var i = 0; i < n; i++) list[i] = r.ReadInt32(); return list; }
        c = c with { Units = List(), Cargo = List() };
        var (has, words) = (r.ReadBoolean(), r.ReadString());
        World.Check(words.Length <= 200);
        return new PlanetEvent(kind, key, x, y, c with { Text = has ? words : null }, text);
    }
}

public sealed partial class World
{
    /// <summary>Por que não se pode ir a uma região, ou null. É o <see cref="Planet"/> que sabe.</summary>
    internal Func<int, int, string?>? WhyClosed { get; set; }
    /// <summary>Está exatamente como foi carregada: nada andou desde então.</summary>
    internal bool Fresh;

    /// <summary>Tira daqui, de uma vez, todos os de um jogador, com o que cabe na bagagem e os animais que conseguem guiar.</summary>
    internal void SendHome(int player, (int X, int Y) home)
    {
        var p = Players[player];
        var units = Units.FindAll(u => u.Owner == player);
        var leaving = Parties.FindAll(g => g.Owner == player);
        if (units.Count == 0 && leaving.Count == 0) return;
        var group = new Party { Id = _nextId++, Owner = player, ToX = home.X, ToY = home.Y };
        foreach (var party in leaving) { group.People.AddRange(party.People); group.Herd.AddRange(party.Herd); group.Cargo.AddAll(party.Cargo); Parties.Remove(party); }
        var room = Math.Max(0, CargoRoom(units) - group.Cargo.Sum());
        foreach (var resource in (Resource[])[Resource.Metal, Resource.Hide, Resource.Stone, Resource.Food, Resource.Wood])
        {
            var n = Math.Min(room, p.Stock[(int)resource]);
            p.Stock.Take((int)resource, n, group.Cargo);
            room -= n;
        }
        foreach (var a in Animals.Where(a => a.Owner == player && a is { Dead: false, LedBy: 0 }).OrderBy(a => a.Kind == AnimalKind.Horse ? 0 : 1).ThenBy(a => a.Id).Take(units.Count * Rules.HerdPerTraveler).ToArray()) { group.Herd.Add(a.Kind); Animals.Remove(a); }
        foreach (var u in units)
        {
            if (u.Amount > 0) group.Cargo.Add(u.Carries, u.Amount);
            if (FindBoat(u.Boat) is { } boat) boat.Captain = 0;
            group.People.Add(Pack(u));
            Units.Remove(u);
        }
        if (group.People.Count > 0) Departed.Add(group); else p.Stock.AddAll(group.Cargo);
        Recount();
        BreakCamps();
    }

    /// <summary>O que basta para perceber que duas cópias da região ficaram diferentes.</summary>
    internal void AddTo(Action<int> add)
    {
        add(Time); add(_nextId); add(_changed.Count); add(_piles.Values.Sum(p => p.Amount)); add(_cuts.Values.Sum());
        foreach (var p in Players) { foreach (var n in p.Stock) add(n); foreach (var until in p.War) add(until); add(p.Known); add(p.Mood); add(p.Faith.Parts); }
        foreach (var u in Units) { add(u.Id); add(At(u.X, u.Y) * 32 + u.Step); add((int)u.Order); add(u.Target); add(u.Health * 1000 + u.Amount); add(u.Hunger * 2 + (u.Drafted ? 1 : 0)); }
        foreach (var a in Animals) { add(a.Id); add(At(a.X, a.Y)); add(a.Health * 1000 + a.Product); }
        foreach (var b in Buildings) { add(b.Id); add(b.Work); add(b.Training + b.Claim * 1000); }
        foreach (var o in Offers) add(o.Id);
    }
}
