using System.IO;

namespace EzProtec.Core.Rts;

public enum WorldKind : byte { Normal, Oceans }

/// <summary>O que se sabe de uma região sem precisar gerá-la.</summary>
/// <param name="Sea">0 terra; 1 litoral; 2 ilhas.</param>
/// <param name="Ruins">Assentamentos abandonados.</param>
/// <param name="Likes">O animal mais comum ali.</param>
public sealed record RegionInfo(string Name, int Sea, int Ruins, AnimalKind Likes);

/// <summary>Uma pessoa entre uma região e outra: tudo o que faz dela a mesma ao chegar.</summary>
public sealed class Traveler
{
    public uint Face { get; init; }
    public int[] Experience { get; } = new int[Rules.DutyCount];
    public int Interests { get; init; }
    public int Priorities { get; init; }
    public int Growth { get; init; }
    public int Hunger { get; internal set; }
    public bool Mounted { get; init; }
    public Duty? Job { get; init; }
    public Gift Gift { get; init; }
    public Weapon Weapon { get; init; }
    public string? Name { get; init; }
    public uint Mother { get; init; }
    public uint Father { get; init; }
    public int Health { get; init; } = Unit.MaxHealth;
    public bool Prophet { get; init; }
    public bool Ruler { get; internal set; }
    public Gift Blessing { get; init; }
    public int BlessLeft { get; init; }

    internal void Write(BinaryWriter w)
    {
        w.Write(Face); w.Write(Interests); w.Write(Priorities); w.Write((short)Growth); w.Write((short)Hunger); w.Write(Mounted); w.Write((byte)Health);
        w.Write((sbyte)(Job is { } job ? (int)job : -1)); w.Write((byte)Gift); w.Write((byte)Weapon); w.Write(Name ?? ""); w.Write(Mother); w.Write(Father); w.Write(Prophet); w.Write(Ruler); w.Write((byte)Blessing); w.Write((short)BlessLeft);
        foreach (var done in Experience) w.Write(done);
    }

    internal static Traveler Read(BinaryReader r)
    {
        const int levels = (1 << Rules.DutyCount * 2) - 1;
        var t = new Traveler
        {
            Face = r.ReadUInt32(), Interests = World.Range(r.ReadInt32(), 0, levels), Priorities = World.Range(r.ReadInt32(), 0, levels),
            Growth = World.Range(r.ReadInt16(), 0, Rules.ChildTicks), Hunger = World.Range(r.ReadInt16(), 0, Rules.HungryTicks), Mounted = r.ReadBoolean(), Health = World.Range(r.ReadByte(), 1, Unit.MaxHealth),
            Job = World.ReadJob(r), Gift = (Gift)World.Range(r.ReadByte(), 0, (int)Gift.Genius), Weapon = (Weapon)World.Range(r.ReadByte(), 0, Weapons.Count - 1), Name = World.ReadName(r), Mother = r.ReadUInt32(), Father = r.ReadUInt32(),
            Prophet = r.ReadBoolean(), Ruler = r.ReadBoolean(), Blessing = (Gift)World.Range(r.ReadByte(), 0, (int)Gift.Genius), BlessLeft = World.Range(r.ReadInt16(), 0, Beliefs.BlessTicks),
        };
        for (var i = 0; i < t.Experience.Length; i++) t.Experience[i] = World.Range(r.ReadInt32(), 0, Unit.MaxExperience);
        return t;
    }
}

/// <summary>Quem está saindo junto para outra região. Parte quando o último chega à borda do mapa.</summary>
public sealed class Party
{
    public int Id { get; init; }
    public int Owner { get; init; }
    public int ToX { get; internal set; }
    public int ToY { get; internal set; }
    public Errand Errand { get; internal set; }
    public Stock Cargo { get; } = new();
    /// <summary>Por onde o último saiu: é ali que se entra na região vizinha.</summary>
    public int ExitX { get; internal set; } = World.Size / 2;
    public int ExitY { get; internal set; } = World.Size / 2;
    public List<Traveler> People { get; } = [];
    public List<AnimalKind> Herd { get; } = [];
    /// <summary>Sem caminho até a borda, saíram de jangada, que demora o dobro.</summary>
    public bool Rafts { get; internal set; }

    internal void Write(BinaryWriter w)
    {
        w.Write((sbyte)ToX); w.Write((sbyte)ToY); w.Write((byte)Errand); w.Write(Rafts); w.Write((byte)ExitX); w.Write((byte)ExitY);
        Cargo.Write(w);
        w.Write((byte)People.Count);
        foreach (var t in People) t.Write(w);
        w.Write((byte)Herd.Count);
        foreach (var kind in Herd) w.Write((byte)kind);
    }

    internal static Party Read(BinaryReader r, int id, int owner)
    {
        var p = new Party { Id = id, Owner = owner, ToX = World.Range(r.ReadSByte(), -Planet.ReachX, Planet.ReachX), ToY = World.Range(r.ReadSByte(), -Planet.ReachY, Planet.ReachY), Errand = (Errand)World.Range(r.ReadByte(), 0, World.ErrandNames.Length - 1), Rafts = r.ReadBoolean() };
        (p.ExitX, p.ExitY) = (World.Range(r.ReadByte(), 0, World.Size - 1), World.Range(r.ReadByte(), 0, World.Size - 1));
        p.Cargo.Read(r);
        for (var n = World.Range(r.ReadByte(), 0, 250); n > 0; n--) p.People.Add(Traveler.Read(r));
        for (var n = World.Range(r.ReadByte(), 0, 250); n > 0; n--) p.Herd.Add((AnimalKind)World.Range(r.ReadByte(), 0, AnimalSpec.Tame - 1));
        return p;
    }
}

/// <summary>Montaria, partida e chegada de viajantes.</summary>
public sealed partial class World
{
    public List<Party> Parties { get; } = [];
    /// <summary>Grupos que já saíram; o <see cref="Planet"/> os recolhe.</summary>
    internal List<Party> Departed { get; } = [];
    private readonly List<Unit> _left = [];

    // ---------- Regiões ----------

    private static readonly string[] LandNames = ["Vale", "Serra", "Campo", "Mata", "Várzea", "Morro", "Chapada"], CoastNames = ["Baía", "Costa", "Praia", "Enseada"], IsleNames = ["Ilhas", "Arquipélago", "Recifes"], SeaNames = ["Mar", "Golfo", "Estreito"];
    private static readonly string[] Endings = ["do Sol", "da Garça", "do Vento", "da Pedra", "do Lobo", "das Flores", "do Trovão", "da Neblina", "do Ipê", "da Lua", "do Falcão", "das Cinzas", "do Orvalho", "da Onça", "do Silêncio", "das Abelhas"];

    public static RegionInfo InfoOf(uint realm, WorldKind kind, int x, int y)
    {
        var start = (x | y) == 0;
        uint dice = MapGenerator.Hash(realm + 91, x, y), more = MapGenerator.Hash(realm + 92, x, y);
        var share = Geography.Of(realm, kind).SeaShare(x, y);
        var sea = share < 6 ? 0 : share < 55 ? 1 : 2;
        var names = share > 90 ? SeaNames : sea == 0 ? LandNames : sea == 1 ? CoastNames : IsleNames;
        // Na primeira região não há cavalos de sobra: é um motivo para viajar.
        var likes = (AnimalKind)((dice >> 8) % (uint)(start ? AnimalSpec.Tame - 1 : AnimalSpec.Tame));
        return new RegionInfo($"{names[more % names.Length]} {Endings[(more >> 8) % Endings.Length]}", sea, start || share > 80 ? 0 : (int)((dice >> 16) % 3), likes);
    }

    public WorldKind Kind { get; }
    public RegionInfo Info { get; }

    /// <summary>O centro da vila ou, em uma região visitada, o acampamento.</summary>
    public Building? HomeOf(int player) => CenterOf(player) ?? Buildings.Find(b => b.Owner == player && b.Kind == BuildingKind.Camp);

    /// <summary>Ruínas dão o que sobrou em cada canto delas.</summary>
    internal Item RuinYield(int tile) => (MapGenerator.Hash(Seed + 28, tile % Size, tile / Size) % 10) switch { < 3 => Item.Wood, < 5 => Item.Stone, < 8 => Item.Metal, _ => Item.Leather };

    // ---------- Montaria ----------

    private string? OrderMount(int player, List<Unit> units, Animal? first)
    {
        if (first is null) return "Escolha um cavalo.";
        units = units.FindAll(u => u is { Child: false, Mounted: false, Boat: 0 });
        if (units.Count == 0) return "Escolha um adulto que esteja a pé.";
        if (!Rideable(first, player)) return first.Kind != AnimalKind.Horse ? "Só dá para montar cavalos." : first.Owner != player ? "Esse cavalo não é da sua vila. Capture-o antes." : "Esse cavalo não pode ser montado agora.";
        var near = Animals.FindAll(a => a != first && Rideable(a, player) && PathFinder.Distance(a.X - first.X, a.Y - first.Y) < 200);
        near.Insert(0, first);
        for (var i = 0; i < Math.Min(units.Count, near.Count); i++) { Obey(units[i]); Give(units[i], Order.Mount, near[i].Id); units[i].Wants = NodeKind.None; }
        return null;
    }

    private static bool Rideable(Animal a, int player) => a is { Kind: AnimalKind.Horse, Dead: false, Adult: true, LedBy: 0 } && a.Owner == player;

    private void Mount(Unit u)
    {
        if (u.Mounted || FindAnimal(u.Target) is not { } horse || !Rideable(horse, u.Owner)) { Rest(u); return; }
        if (!Approach(u, horse, 1)) return;
        Animals.Remove(horse);
        u.Mounted = true;
        Give(u, Order.Idle, -1);
        u.NextLook = Time + WaitAfterMove;
    }

    /// <summary>O cavalo fica na casa livre mais próxima; dentro do cercado, ele fica guardado.</summary>
    private bool Dismount(Unit u)
    {
        if (!u.Mounted) return true;
        for (var ring = 0; ring < 6; ring++)
            for (var dy = -ring; dy <= ring; dy++)
                for (var dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring || !CanGraze(u.X + dx, u.Y + dy)) continue;
                    var horse = NewAnimal(AnimalKind.Horse, At(u.X + dx, u.Y + dy));
                    (horse.Owner, horse.Age) = (u.Owner, horse.Spec.Grow);
                    u.Mounted = false;
                    return true;
                }
        return false;
    }

    /// <summary>A cavalo só se anda, captura, caça e cuida de animais; para o resto, desce ali mesmo.</summary>
    private static bool FitsRiding(Unit u) => u.Returning || u.Order is Order.Idle or Order.Move or Order.Capture or Order.Hunt or Order.Care or Order.Leave or Order.Mount or Order.Fight or Order.Flee or Order.Stroll;

    // ---------- Partida ----------

    public static int CargoRoom(IEnumerable<Unit> units) => units.Sum(u => Rules.TravelLoad * (u.Has(Gift.Strong) ? 3 : 2) / (u.Child ? 4 : 2) + (u.Mounted ? Rules.HorseLoad : 0));

    /// <summary>Animais da vila que podem ir junto, guiados por quem viaja.</summary>
    public int HerdToTake(int player) => Animals.Count(a => a.Owner == player && a is { Dead: false, LedBy: 0 });

    private string? Travel(int player, List<Unit> units, int toX, int toY, int animals, int[]? cargo, Errand errand)
    {
        if (Math.Abs(toX) > Planet.ReachX || Math.Abs(toY) > Planet.ReachY) return "Essa região fica fora do mundo.";
        if (toX == RegionX && toY == RegionY) return "Já estão nessa região.";
        if (WhyClosed?.Invoke(toX, toY) is { } closed) return closed;
        if (units.Exists(u => u.Boat != 0)) return "Quem está em um barco precisa desembarcar antes.";
        if (units.Count == 0) return "Escolha quem vai viajar.";
        if (units.Exists(u => u.Bleed > 0)) return "Há alguém sangrando no grupo.";
        var p = Players[player];
        cargo ??= new int[5];
        if (cargo.Length != 5 || cargo.Any(n => n < 0)) return "Carga inválida.";
        for (var i = 0; i < 5; i++) if (cargo[i] > p.Stock[i]) return "Faltam recursos para levar tudo isso.";
        if (cargo.Sum(n => (long)n) > CargoRoom(units)) return $"É carga demais: esse grupo leva até {CargoRoom(units)}.";
        if (animals < 0 || animals > units.Count * Rules.HerdPerTraveler) return $"Cada pessoa guia até {Rules.HerdPerTraveler} animais.";
        if (animals > HerdToTake(player)) return "Não há tantos animais na vila.";
        var party = new Party { Id = _nextId++, Owner = player, ToX = toX, ToY = toY, Errand = errand };
        for (var i = 0; i < 5; i++) p.Stock.Take(i, cargo[i], party.Cargo);
        // Cavalos primeiro: são os que mais servem em viagem.
        foreach (var a in Animals.Where(a => a.Owner == player && a is { Dead: false, LedBy: 0 }).OrderBy(a => a.Kind == AnimalKind.Horse ? 0 : 1).ThenBy(a => a.Id).Take(animals).ToArray()) { party.Herd.Add(a.Kind); Animals.Remove(a); }
        Parties.Add(party);
        p.Travelled = true;
        foreach (var u in units)
        {
            Obey(u);
            if (u.Amount > 0) { party.Cargo.Add(u.Carries, u.Amount); u.Amount = 0; }
            Give(u, Order.Leave, party.Id);
            u.Wants = NodeKind.None;
        }
        return null;
    }

    private void Leave(Unit u)
    {
        if (Parties.Find(p => p.Id == u.Target) is not { } party) { Rest(u); return; }
        var edge = new NearEdge(Math.Sign(party.ToX - RegionX), Math.Sign(party.ToY - RegionY));
        if (!edge.Reached(u.X, u.Y) && !new NearEdge(0, 0).Reached(u.X, u.Y))
        {
            if (_paths.Spent >= SearchBudget) return;
            if (Route(u, ref edge)) { u.PathAt = 0; return; }
            edge = new NearEdge(0, 0); // daquele lado não dá: por qualquer outro
            if (Route(u, ref edge)) { u.PathAt = 0; return; }
            u.ClearPath();
            party.Rafts = true;
        }
        party.People.Add(Pack(u));
        (party.ExitX, party.ExitY) = (u.X, u.Y);
        _left.Add(u);
    }

    private static Traveler Pack(Unit u)
    {
        var t = new Traveler
        {
            Face = u.Face, Interests = u.Interests, Priorities = u.Priorities, Growth = u.Growth, Hunger = Math.Min(u.Hunger, Rules.HungryTicks), Mounted = u.Mounted, Health = Math.Max(1, u.Health), Job = u.Job, Gift = u.Gift, Name = u.Name,
            Weapon = u.Weapon, Mother = u.Mother, Father = u.Father, Prophet = u.Prophet, Ruler = u.Ruler, Blessing = u.Blessing, BlessLeft = u.BlessLeft,
        };
        u.Experience.CopyTo(t.Experience, 0);
        return t;
    }

    private Unit Unpack(Traveler t, int owner, int tile)
    {
        var u = new Unit
        {
            Id = _nextId++, Owner = owner, X = tile % Size, Y = tile / Size, FromX = tile % Size, FromY = tile / Size, Face = t.Face, Growth = t.Growth, Hunger = t.Hunger, Mounted = t.Mounted, Health = t.Health, Job = t.Job, Gift = t.Gift, Name = t.Name,
            Weapon = t.Weapon, Mother = t.Mother, Father = t.Father, Blessing = t.Blessing, BlessLeft = t.BlessLeft,
            Ruler = t.Ruler && !Units.Exists(o => o.Owner == owner && o.Ruler),
            Prophet = t.Prophet && !Units.Exists(o => o.Owner == owner && o.Prophet), // escolheram outro enquanto isso
        };
        (u.Interests, u.Priorities) = (t.Interests, t.Priorities);
        t.Experience.CopyTo(u.Experience, 0);
        Units.Add(u);
        return u;
    }

    /// <summary>Tira do mapa quem saiu e despacha os grupos completos; se todos desistiram, a carga volta.</summary>
    private void CheckParties()
    {
        if (_left.Count > 0)
        {
            foreach (var u in _left) Units.Remove(u);
            _left.Clear();
            Recount();
        }
        for (var i = Parties.Count - 1; i >= 0; i--)
        {
            var party = Parties[i];
            if (Units.Exists(u => u.Order == Order.Leave && u.Target == party.Id)) continue;
            Parties.RemoveAt(i);
            if (party.People.Count > 0) { Departed.Add(party); continue; }
            var p = Players[party.Owner];
            p.Stock.AddAll(party.Cargo);
            Unload(party.Owner, party.Herd);
        }
        if (Time % Rules.TicksPerSecond == 0 || Departed.Count > 0) BreakCamps();
    }

    // ---------- Chegada ----------

    private void Unload(int player, List<AnimalKind> herd)
    {
        var p = Players[player];
        var penned = p.Pen >= 0 && IsPenned(p.Pen % Size, p.Pen / Size);
        for (var i = 0; i < herd.Count; i++) Put(herd[i], 0, 0, player, penned ? p.Pen : FreeNear(p.SpotX, p.SpotY + 2, i));
    }

    /// <summary>Tudo o que se alcança a pé a partir da casa.</summary>
    private List<int> Reachable(int start, bool[] seen)
    {
        List<int> found = [start];
        seen[start] = true;
        for (var i = 0; i < found.Count; i++)
            for (var side = 0; side < 4; side++)
            {
                int x = found[i] % Size + (side == 0 ? -1 : side == 1 ? 1 : 0), y = found[i] / Size + (side == 2 ? -1 : side == 3 ? 1 : 0);
                if (!CanWalk(x, y) || seen[At(x, y)]) continue;
                seen[At(x, y)] = true;
                found.Add(At(x, y));
            }
        return found;
    }

    /// <param name="margin">Casas de terra livres em volta.</param>
    private bool FitsCamp(int x, int y, int margin)
    {
        for (var ty = y - margin; ty <= y + 1 + margin; ty++)
            for (var tx = x - margin; tx <= x + 1 + margin; tx++)
                if (!Inside(tx, ty) || _ground[At(tx, ty)] >= Ground.Ford || !CanWalk(tx, ty) || _fence[At(tx, ty)] != 0) return false;
        return true;
    }

    /// <summary>Recebe um grupo vindo daquele lado. Sem acampamento ali, monta um.</summary>
    internal void Welcome(string key, string name, Party group, int fromX, int fromY)
    {
        Graze(); // antes de escolher o acampamento: a caça precisa estar lá
        int Side(int d, int exit) => d < 0 ? 3 : d > 0 ? Size - 4 : exit; // na mesma altura por onde saíram
        int ex = Side(Math.Sign(fromX - RegionX), group.ExitX), ey = Side(Math.Sign(fromY - RegionY), group.ExitY);
        var byDistance = Enumerable.Range(0, Size * Size).Where(t => CanWalk(t % Size, t / Size) && _ground[t] < Ground.Ford).OrderBy(t => PathFinder.Distance(t % Size - ex, t / Size - ey)).ThenBy(t => t).ToArray();
        var index = Players.FindIndex(p => p.Key == key);
        var seen = new bool[Size * Size];
        List<int> land;
        if (index < 0 || HomeOf(index) is null)
        {
            // O pedaço de terra mais perto da chegada em que caiba viver um pouco.
            List<int>? best = null;
            var camp = -1;
            foreach (var tile in byDistance)
            {
                if (seen[tile]) continue;
                var piece = Reachable(tile, seen);
                if (best is not null && piece.Count <= best.Count) continue;
                var place = CampFor(group.Errand, piece, byDistance);
                if (place < 0) continue;
                (best, camp) = (piece, place);
                if (piece.Count >= 400) break;
            }
            if (camp < 0) camp = At(_home.X, _home.Y); // todo mapa tem este lugar livre
            land = best ?? [camp];
            if (index < 0) { index = Players.Count; Players.Add(new Player(key, name, 0, 0)); }
            (Players[index].SpotX, Players[index].SpotY) = (camp % Size, camp / Size + 2);
            AddBuilding(new Building { Id = _nextId++, Owner = index, Kind = BuildingKind.Camp, X = camp % Size, Y = camp / Size, Work = 1 });
        }
        else land = Reachable(FreeNear(Players[index].SpotX, Players[index].SpotY, 0), seen);
        var player = Players[index];
        player.Name = name;
        (player.Errand, player.Waiting) = (group.Errand, 0);
        var reach = land.ToHashSet();
        var entry = byDistance.Where(t => reach.Contains(t) && CanWalk(t % Size, t / Size)).Take(group.People.Count).DefaultIfEmpty(FreeNear(player.SpotX, player.SpotY, 0)).ToArray();
        for (var i = 0; i < group.People.Count; i++)
        {
            var (t, tile) = (group.People[i], entry[i % entry.Length]);
            var u = Unpack(t, index, tile);
            Give(u, Order.Move, FreeNear(player.SpotX, player.SpotY + 1, i));
        }
        player.Stock.AddAll(group.Cargo);
        Recount();
        CheckPens();
        Unload(index, group.Herd);
    }

    /// <summary>O que a vila sabe vale onde quer que a sua gente esteja.</summary>
    internal void Teach(int player, Player home)
    {
        var p = Players[player];
        p.Faith.Follow(home.Faith);
        if (p.Known == home.Known && p.Era == home.Era) return;
        (p.Known, p.Era) = (home.Known, home.Era);
        home.Progress.CopyTo(p.Progress, 0);
        Recount();
        MapVersion++;
    }
}

/// <summary>Sair do mapa por um dos lados dados; com 0 e 0, por qualquer um.</summary>
internal readonly record struct NearEdge(int Dx, int Dy) : IGoal
{
    public bool Reached(int x, int y) => Estimate(x, y) == 0;

    public int Estimate(int x, int y)
    {
        var any = Dx == 0 && Dy == 0;
        var best = int.MaxValue;
        if (Dx < 0 || any) best = Math.Min(best, x);
        if (Dx > 0 || any) best = Math.Min(best, World.Size - 1 - x);
        if (Dy < 0 || any) best = Math.Min(best, y);
        if (Dy > 0 || any) best = Math.Min(best, World.Size - 1 - y);
        return best * 10;
    }
}
