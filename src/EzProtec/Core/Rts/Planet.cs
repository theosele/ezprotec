using System.IO;
using System.Text;

namespace EzProtec.Core.Rts;

/// <summary>Um grupo a caminho de outra região.</summary>
public sealed class Caravan
{
    public string Key { get; init; } = "";
    public int FromX { get; init; }
    public int FromY { get; init; }
    public Party Group { get; init; } = null!;
    public int Total { get; init; }
    public int Left { get; internal set; }
}

/// <summary>
/// O mundo inteiro: uma grade de regiões, cada uma um <see cref="World"/>. Só as que têm gente andam no tempo; as outras
/// ficam guardadas como foram deixadas, e as nunca visitadas nem existem: saem da seed quando alguém chega.
/// </summary>
public sealed class Planet(uint realm, WorldKind kind, Difficulty level = Difficulty.Normal)
{
    /// <summary>Até onde vai o mundo, em regiões, a partir da primeira.</summary>
    public const int ReachX = 6, ReachY = 4;
    /// <summary>Distância máxima entre duas vilas quaisquer.</summary>
    public const int HomeRange = 3;
    private const byte Marker = 0xC0, FormatVersion = 7;

    private readonly Dictionary<(int X, int Y), World> _live = [];
    private readonly Dictionary<(int X, int Y), byte[]> _stored = [];
    private readonly Dictionary<string, (int X, int Y)> _homes = [];

    public uint Realm => realm;
    public WorldKind Kind => kind;
    public Difficulty Level => level;
    /// <summary>Repassado a cada região: <see cref="World.Lively"/>.</summary>
    public bool Lively { get; init; } = true;
    public int Time { get; private set; }
    public List<Caravan> Caravans { get; } = [];
    /// <summary>Avisos sobre viagens, pela identidade de quem os recebe; quem lê, esvazia.</summary>
    /// <summary>Com região, é notícia para guardar.</summary>
    public List<(string Key, string Text, (int X, int Y)? Region)> Notices { get; } = [];
    /// <summary>A região na tela não é guardada, mesmo vazia.</summary>
    public (int X, int Y)? Viewed { get; set; }

    public IReadOnlyCollection<World> Live => _live.Values;
    public RegionInfo InfoOf(int x, int y) => World.InfoOf(realm, kind, x, y);
    public (int X, int Y)? HomeOf(string key) => _homes.TryGetValue(key, out var home) ? home : null;
    public IReadOnlyDictionary<string, (int X, int Y)> Homes => _homes;
    /// <summary>Alguém já pisou ali.</summary>
    public bool Visited(int x, int y) => _live.ContainsKey((x, y)) || _stored.ContainsKey((x, y));
    public static int Distance(int x1, int y1, int x2, int y2) => Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2));
    public static bool Inside(int x, int y) => Math.Abs(x) <= ReachX && Math.Abs(y) <= ReachY;

    public World Region(int x, int y)
    {
        if (_live.TryGetValue((x, y), out var world)) return world;
        world = _stored.Remove((x, y), out var data) ? World.Load(data) : new World(realm, x, y, kind, level);
        _left.Remove((x, y));
        return _live[(x, y)] = Adopt(world);
    }

    private World Adopt(World world)
    {
        (world.Lively, world.Clock, world.CrownAway) = (Lively, Time, CrownHeir);
        return world;
    }

    /// <summary>O filho mais velho entre os que estão fora da vila, em outra região ou a caminho.</summary>
    private string? CrownHeir(string key, uint face)
    {
        var found = (from world in _live.Values from u in world.Units
                     where world.Players[u.Owner].Key == key && (u.Mother == face || u.Father == face)
                     select (u.Growth, Name: world.PersonOf(u).Name, Crown: (Action)(() => u.Ruler = true)))
            .Concat(from t in Caravans.Where(c => c.Key == key).SelectMany(c => c.Group.People).Concat(_live.Values.SelectMany(w => w.Parties.Where(p => w.Players[p.Owner].Key == key).SelectMany(p => p.People)))
                    where t.Mother == face || t.Father == face
                    select (t.Growth, Name: Person.From(t.Face, t.Name).Name, Crown: (Action)(() => t.Ruler = true)))
            .OrderBy(h => h.Growth).FirstOrDefault();
        found.Crown?.Invoke();
        return found.Name;
    }

    /// <summary>A vila do jogador, fundada agora se ele for novo; null se não cabe mais ninguém.</summary>
    public World? Join(string key, string name)
    {
        if (_homes.TryGetValue(key, out var home)) { Region(home.X, home.Y).Join(key, name); return Region(home.X, home.Y); }
        if (Settle(key) is not { } place) return null;
        var world = Region(place.X, place.Y);
        world.Join(key, name);
        return world;
    }

    /// <summary>Só reserva a região da vila nova.</summary>
    internal (int X, int Y)? Settle(string key)
    {
        if (_homes.Count >= World.MaxPlayers || FindHome() is not { } place) return null;
        return _homes[key] = place;
    }

    /// <summary>Perto de todas as outras vilas, mas sem encostar, se der; em terra firme e onde ninguém esteve.</summary>
    private (int X, int Y)? FindHome()
    {
        if (_homes.Count == 0) return (0, 0);
        (int X, int Y)? best = null;
        var least = long.MaxValue;
        for (var y = -ReachY; y <= ReachY; y++)
            for (var x = -ReachX; x <= ReachX; x++)
            {
                if (_homes.Values.Any(h => Distance(h.X, h.Y, x, y) is 0 or > HomeRange)) continue;
                // As já escolhidas limitam as próximas: fica dentro do bloco de 4 x 4 em que todas cabem.
                if ((uint)x > HomeRange || (uint)y > HomeRange) continue;
                var cost = (Visited(x, y) ? 1L << 40 : 0) + (InfoOf(x, y).Sea > 1 ? 1L << 36 : 0) + (_homes.Values.Any(h => Distance(h.X, h.Y, x, y) == 1) ? 1L << 34 : 0) + MapGenerator.Hash(realm + 93, x, y);
                if (cost < least) (best, least) = ((x, y), cost);
            }
        return best;
    }

    public static int TravelTicks(int cells, bool mounted, bool rafts) => (Rules.BorderTicks + (cells - 1) * (mounted ? Rules.RideTicks : Rules.WalkTicks)) * (rafts ? 2 : 1);

    public void Tick()
    {
        Time++;
        foreach (var world in _live.Values.ToArray())
        {
            // Uma vila que perdeu todos ainda pode estar criando alguém.
            if (world.Units.Count == 0 && world.Parties.Count == 0 && !world.Buildings.Exists(b => World.Trains(b) && b.Queue > 0)) { world.Clock = Time; world.BreakCamps(); continue; }
            world.Clock = Time - 1; // o passo soma um
            world.Tick();
            foreach (var group in world.Departed) Depart(world, group);
            world.Departed.Clear();
            foreach (var (key, face, name) in world.Fallen)
                if (_homes.TryGetValue(key, out var home) && Region(home.X, home.Y) is var village && village.Players.FindIndex(p => p.Key == key) is >= 0 and var index) village.PassCrown(index, face, name);
            world.Fallen.Clear();
        }
        for (var i = Caravans.Count - 1; i >= 0; i--)
        {
            var c = Caravans[i];
            if (--c.Left > 0) { if (c.Left % Rules.MealEvery(level) == 0) Eat(c.Group, Rules.MealEvery(level)); continue; }
            Caravans.RemoveAt(i);
            Arrive(c);
        }
        if (Time % 20 == 0) ShareKnowledge();
        if (Time % 100 == 0) StoreEmpty();
    }

    private void Depart(World from, Party group)
    {
        var ticks = TravelTicks(Distance(from.RegionX, from.RegionY, group.ToX, group.ToY), group.People.TrueForAll(t => t.Mounted), group.Rafts);
        var key = from.Players[group.Owner].Key;
        Caravans.Add(new Caravan { Key = key, FromX = from.RegionX, FromY = from.RegionY, Group = group, Total = ticks, Left = ticks });
        Notices.Add((key, $"A expedição {(HomeOf(key) == (group.ToX, group.ToY) ? "tomou o caminho de casa" : $"partiu para {InfoOf(group.ToX, group.ToY).Name}")}{(group.Rafts ? ", de jangada" : "")}.", null));
    }

    private static void Eat(Party group, int passed)
    {
        foreach (var t in group.People)
            if (group.Cargo[(int)Resource.Food] > 0) { group.Cargo[(int)Resource.Food]--; t.Hunger = 0; }
            else t.Hunger = Math.Min(Rules.HungryTicks, t.Hunger + passed);
    }

    private void Arrive(Caravan c)
    {
        var world = Region(c.Group.ToX, c.Group.ToY);
        // Dito antes de descarregar: o que trouxeram.
        var brought = string.Join(", ", Enumerable.Range(0, Rules.ResourceNames.Length).Where(i => c.Group.Cargo[i] > 0).Select(i => $"{c.Group.Cargo[i]} {Rules.ResourceNames[i].ToLowerInvariant()}"));
        var home = _homes.TryGetValue(c.Key, out var at) ? Region(at.X, at.Y).Players.Find(p => p.Key == c.Key) : null;
        world.Welcome(c.Key, home?.Name ?? "", c.Group, c.FromX, c.FromY);
        if (world.Players.Find(p => p.Key == c.Key) is { } there) (there.BaseX, there.BaseY) = at;
        ShareKnowledge();
        Notices.Add((c.Key, at == (world.RegionX, world.RegionY) ? $"A expedição voltou{(brought == "" ? "" : " com " + brought)}." : $"A expedição chegou a {world.Info.Name}.", (world.RegionX, world.RegionY)));
    }

    /// <summary>Só a vila pesquisa; quem está fora sabe o mesmo que ela.</summary>
    private void ShareKnowledge()
    {
        foreach (var (place, world) in _live)
            for (var i = 0; i < world.Players.Count; i++)
                if (_homes.TryGetValue(world.Players[i].Key, out var home) && home != place && _live.TryGetValue(home, out var village) && village.Players.Find(p => p.Key == world.Players[i].Key) is { } me) world.Teach(i, me);
    }

    private void StoreEmpty()
    {
        foreach (var (place, world) in _live.ToArray())
            if (world.Units.Count == 0 && world.Parties.Count == 0 && place != Viewed && !_homes.ContainsValue(place)) { world.BreakCamps(); Store(place, world, world.Save()); }
    }

    // O que ficou guardado nas regiões paradas, para dizer sem ter de abri-las.
    private readonly Dictionary<(int X, int Y), (string Key, int[] Stock)[]> _left = [];

    private void Store((int X, int Y) place, World world, byte[] data)
    {
        _stored[place] = data;
        _live.Remove(place);
        _left[place] = [.. world.Players.Select(p => (p.Key, p.Stock.ToArray()))];
    }

    /// <summary>Onde mais a pessoa tem um recurso, fora da região dada: outras regiões e expedições.</summary>
    public IEnumerable<(string Where, int Amount)> Elsewhere(string key, int x, int y, int resource)
    {
        foreach (var world in _live.Values)
            if ((world.RegionX, world.RegionY) != (x, y) && world.Players.Find(p => p.Key == key) is { } me && me.Stock[resource] is > 0 and var amount) yield return (world.Info.Name, amount);
        foreach (var (place, left) in _left)
            foreach (var (owner, stock) in left) if (owner == key && stock[resource] > 0) yield return (InfoOf(place.X, place.Y).Name, stock[resource]);
        var moving = Caravans.Where(c => c.Key == key).Sum(c => c.Group.Cargo[resource]);
        if (moving > 0) yield return ("Em viagem", moving);
    }

    // ---------- Save ----------

    public byte[] Save()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(Marker); w.Write(FormatVersion); w.Write(realm); w.Write((byte)kind); w.Write((byte)level); w.Write(Time);
        w.Write((byte)_homes.Count);
        foreach (var (key, (x, y)) in _homes) { w.Write(key); w.Write((sbyte)x); w.Write((sbyte)y); }
        w.Write((byte)(_live.Count + _stored.Count));
        foreach (var ((x, y), data) in _live.Select(r => (r.Key, r.Value.Save())).Concat(_stored.Select(r => (r.Key, r.Value)))) { w.Write((sbyte)x); w.Write((sbyte)y); w.Write(data.Length); w.Write(data); }
        w.Write((short)Caravans.Count);
        foreach (var c in Caravans) { w.Write(c.Key); w.Write((sbyte)c.FromX); w.Write((sbyte)c.FromY); w.Write(c.Total); w.Write(c.Left); c.Group.Write(w); }
        w.Flush();
        return stream.ToArray();
    }

    /// <summary>Lança <see cref="InvalidDataException"/> se algo não fizer sentido.</summary>
    public static Planet Load(byte[] data)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            World.Check(r.ReadByte() == Marker && r.ReadByte() == FormatVersion);
            (int X, int Y) Place() => (World.Range(r.ReadSByte(), -ReachX, ReachX), World.Range(r.ReadSByte(), -ReachY, ReachY));
            string Key() { var key = r.ReadString(); World.Check(key.Length is > 0 and <= 64); return key; }
            var planet = new Planet(r.ReadUInt32(), (WorldKind)World.Range(r.ReadByte(), 0, (int)WorldKind.Oceans), (Difficulty)World.Range(r.ReadByte(), 0, (int)Difficulty.Hard)) { Time = World.Range(r.ReadInt32(), 0, int.MaxValue) };
            for (var n = World.Range(r.ReadByte(), 0, World.MaxPlayers); n > 0; n--) { var key = Key(); World.Check(planet._homes.TryAdd(key, Place())); }
            for (var n = (int)r.ReadByte(); n > 0; n--)
            {
                var place = Place();
                var bytes = r.ReadBytes(World.Range(r.ReadInt32(), 1, 1 << 24));
                var world = World.Load(bytes);
                planet.Adopt(world);
                World.Check(world.Realm == planet.Realm && world.Kind == planet.Kind && world.Level == planet.Level && (world.RegionX, world.RegionY) == place && !planet.Visited(place.X, place.Y));
                if (world.Units.Count + world.Parties.Count > 0 || planet._homes.ContainsValue(place)) planet._live[place] = world; else planet.Store(place, world, bytes);
            }
            foreach (var (key, home) in planet._homes) World.Check(planet._live[home].Players.FindIndex(p => p.Key == key) is >= 0 and var i && planet._live[home].CenterOf(i) is not null);
            for (var n = World.Range(r.ReadInt16(), 0, 500); n > 0; n--)
            {
                var key = Key();
                var (x, y) = Place();
                var total = World.Range(r.ReadInt32(), 1, 1 << 20);
                var c = new Caravan { Key = key, FromX = x, FromY = y, Total = total, Left = World.Range(r.ReadInt32(), 1, total), Group = Party.Read(r, 0, 0) };
                World.Check(planet._homes.ContainsKey(key) && c.Group.People.Count > 0);
                planet.Caravans.Add(c);
            }
            return planet;
        }
        catch (Exception e) when (e is EndOfStreamException or FormatException or ArgumentException or KeyNotFoundException)
        {
            throw new InvalidDataException("O mundo salvo está incompleto.", e);
        }
    }
}
