namespace EzProtec.Core.Rts;

/// <summary>Quanto uma área prende quem trabalha nela.</summary>
public enum AreaLevel : byte
{
    /// <summary>Vem primeiro; sem nada a fazer nela, trabalha em outro lugar.</summary>
    Preferred,
    /// <summary>Só sai se a vila precisar: uma obra ou, para os guardas, um ataque.</summary>
    Important,
    /// <summary>Não sai.</summary>
    Exclusive,
}

/// <summary>Quando os lenhadores plantam de novo em uma área de derrubada.</summary>
public enum Replant : byte { Always, WhenEmpty, Never }

/// <summary>Casas marcadas para um mesmo trabalho. As que se encostam são uma área só.</summary>
public sealed class Area
{
    public int Id { get; init; }
    public int Owner { get; init; }
    public ZoneKind Kind { get; init; }
    public AreaLevel Level { get; internal set; }
    public int Count { get; internal set; }
    public Replant Replant { get; internal set; }
}

/// <summary>Áreas de trabalho e de guarda. As de guarda ficam em uma camada à parte e podem cobrir as outras.</summary>
public sealed partial class World
{
    private readonly byte[] _zone = new byte[Size * Size]; // dono * 8 + ZoneKind, ou 0; sem as de guarda
    private readonly int[] _area = new int[Size * Size], _watch = new int[Size * Size]; // id da área, ou 0
    private readonly Dictionary<int, Area> _areas = [];

    public IEnumerable<Area> Areas => _areas.Values;
    public Area? FindArea(int id) => _areas.GetValueOrDefault(id);
    public Area? AreaAt(int x, int y) => Inside(x, y) ? FindArea(_area[At(x, y)]) : null;
    public Area? WatchAt(int x, int y) => Inside(x, y) ? FindArea(_watch[At(x, y)]) : null;

    public ZoneKind ZoneAt(int x, int y) => (ZoneKind)(_zone[At(x, y)] & 7);
    public int ZoneOwnerAt(int x, int y) => _zone[At(x, y)] >> 3;

    /// <summary>A área em que cada profissão trabalha, ou None.</summary>
    public static ZoneKind KindOf(Duty? duty) => duty switch
    {
        Duty.Grow => ZoneKind.Grow, Duty.Fruit => ZoneKind.Fruit, Duty.Fish => ZoneKind.Fish, Duty.Chop => ZoneKind.Chop, Duty.Mine => ZoneKind.Mine, Duty.Guard => ZoneKind.Guard, _ => ZoneKind.None,
    };

    public static Duty? TradeOf(ZoneKind kind) => kind switch
    {
        ZoneKind.Grow => Duty.Grow, ZoneKind.Fruit => Duty.Fruit, ZoneKind.Fish => Duty.Fish, ZoneKind.Chop => Duty.Chop, ZoneKind.Mine => Duty.Mine, ZoneKind.Guard => Duty.Guard, _ => null,
    };

    private bool Suits(ZoneKind kind, int tile) => kind == ZoneKind.Guard || _occupied[tile] == 0 && kind switch
    {
        ZoneKind.Fish => _ground[tile] >= Ground.Shallow,
        ZoneKind.Pasture => _ground[tile] < Ground.Ford && _fence[tile] == 0,
        ZoneKind.Grow => Rules.Fertility(_ground[tile]) > 0 && _amounts[tile] == 0 && _fence[tile] == 0 && _kinds[tile] != NodeKind.Fruit,
        _ => _ground[tile] < Ground.Ford,
    };

    /// <param name="area">De que área a casa passa a ser; 0 para pasto.</param>
    private void SetZone(int tile, int owner, ZoneKind kind, int area = 0)
    {
        if (kind == ZoneKind.Guard)
        {
            LeaveWatch(tile);
            _watch[tile] = area;
        }
        else
        {
            if (_zone[tile] is > 0 and var old)
            {
                Players[old >> 3].Zones[old & 7].Remove(tile);
                _crops.Remove(tile);
                Shrink(_area[tile]);
            }
            _zone[tile] = kind == ZoneKind.None ? (byte)0 : (byte)(owner << 3 | (int)kind);
            _area[tile] = area;
        }
        if (kind == ZoneKind.None) return;
        Players[owner].Zones[(int)kind].Add(tile);
        if (area != 0) _areas[area].Count++;
    }

    private void LeaveWatch(int tile)
    {
        if (FindArea(_watch[tile]) is not { } old) return;
        Players[old.Owner].Zones[(int)ZoneKind.Guard].Remove(tile);
        _watch[tile] = 0;
        Shrink(old.Id);
    }

    private void Shrink(int area)
    {
        if (FindArea(area) is not { } old || --old.Count > 0) return;
        _areas.Remove(area);
        foreach (var u in Units) if (u.Area == area) u.Area = 0;
    }

    private string? DrawZone(int player, ZoneKind kind, int x1, int y1, int x2, int y2, AreaLevel level, Replant replant = Replant.Always)
    {
        if (kind == ZoneKind.Grow && !Players[player].Knows(Tech.Sowing)) return "Precisa da pesquisa Semeadura.";
        if (x1 > x2) (x1, x2) = (x2, x1);
        if (y1 > y2) (y1, y2) = (y2, y1);
        var zones = Players[player].Zones;
        var watch = kind == ZoneKind.Guard;
        int limit = watch ? Rules.MaxWatchTiles : Rules.MaxZoneTiles, fits = 0, area = 0;
        var marked = watch ? zones[(int)kind].Count : zones.Sum(z => z.Count) - zones[(int)ZoneKind.Guard].Count;
        string? problem = null;
        for (var y = y1; y <= y2 && problem is null; y++)
            for (var x = x1; x <= x2; x++)
            {
                var tile = At(x, y);
                var mine = watch ? FindArea(_watch[tile])?.Owner == player : _zone[tile] != 0 && _zone[tile] >> 3 == player;
                if (kind == ZoneKind.None)
                {
                    if (mine) SetZone(tile, player, kind);
                    if (FindArea(_watch[tile])?.Owner == player) LeaveWatch(tile);
                    continue;
                }
                if (!mine && (watch ? _watch[tile] : _zone[tile]) != 0 || !Suits(kind, tile)) continue;
                fits++;
                var same = mine && (watch || ZoneAt(x, y) == kind);
                if (same && (kind == ZoneKind.Pasture || FindArea((watch ? _watch : _area)[tile]) is { } old && old.Level == level && (kind != ZoneKind.Chop || old.Replant == replant))) continue;
                if (!mine && ++marked > limit) { problem = $"Limite: {limit} casas."; break; }
                if (area == 0 && kind != ZoneKind.Pasture) area = JoinAreas(player, kind, x1, y1, x2, y2, level, kind == ZoneKind.Chop ? replant : Replant.Always);
                var crop = same ? _crops.GetValueOrDefault(tile) : 0; // mudar só a prioridade não arranca o que foi plantado
                SetZone(tile, player, kind, area);
                if (crop != 0) _crops[tile] = crop;
            }
        if (area == 0 && fits > 0 && TradeOf(kind) is not null) JoinAreas(player, kind, x1, y1, x2, y2, level, kind == ZoneKind.Chop ? replant : Replant.Always);
        if (kind == ZoneKind.None) EraseFences(player, x1, y1, x2, y2);
        MapVersion++;
        _unreachable.Clear();
        CheckPens();
        return problem ?? (kind == ZoneKind.None || fits > 0 ? null : kind == ZoneKind.Fish ? "Só na água." : "Nada aí serve.");
    }

    /// <summary>A área a que o retângulo pertence: a que já está ali ou encostada, unindo as que ele emenda, ou uma nova.</summary>
    /// <param name="level">Só se unem áreas com a mesma prioridade.</param>
    private int JoinAreas(int player, ZoneKind kind, int x1, int y1, int x2, int y2, AreaLevel level, Replant replant)
    {
        var layer = kind == ZoneKind.Guard ? _watch : _area;
        SortedSet<int> near = [];
        for (var y = Math.Max(0, y1 - 1); y <= Math.Min(Size - 1, y2 + 1); y++)
            for (var x = Math.Max(0, x1 - 1); x <= Math.Min(Size - 1, x2 + 1); x++)
                if (FindArea(layer[At(x, y)]) is { } found && found.Owner == player && found.Kind == kind && found.Level == level && found.Replant == replant) near.Add(found.Id);
        if (near.Count == 0)
        {
            var area = new Area { Id = _nextId++, Owner = player, Kind = kind, Level = level, Replant = replant };
            _areas.Add(area.Id, area);
            return area.Id;
        }
        var first = _areas[near.Min];
        near.Remove(first.Id);
        if (near.Count == 0) return first.Id;
        foreach (var tile in Players[player].Zones[(int)kind])
            if (near.Contains(layer[tile])) { layer[tile] = first.Id; first.Count++; }
        foreach (var u in Units) if (near.Contains(u.Area)) u.Area = first.Id;
        foreach (var id in near) _areas.Remove(id);
        return first.Id;
    }

    private void EraseArea(Area area)
    {
        var watch = area.Kind == ZoneKind.Guard;
        foreach (var tile in Players[area.Owner].Zones[(int)area.Kind].Where(t => (watch ? _watch : _area)[t] == area.Id).ToArray())
            if (watch) LeaveWatch(tile); else SetZone(tile, area.Owner, ZoneKind.None);
        MapVersion++;
    }

    /// <summary>A área a que a pessoa foi designada, se ainda é da profissão dela.</summary>
    private Area? AreaOf(Unit u) => u.Area != 0 && FindArea(u.Area) is { } area && area.Kind == KindOf(u.Job) ? area : null;

    /// <summary>Quem não tem área própria segue a mais exigente da vila.</summary>
    private AreaLevel LevelFor(Unit u)
    {
        if (AreaOf(u) is { } own) return own.Level;
        var (kind, level) = (KindOf(u.Job), AreaLevel.Preferred);
        foreach (var area in _areas.Values) if (area.Owner == u.Owner && area.Kind == kind && area.Level > level) level = area.Level;
        return level;
    }

    /// <summary>A casa mais próxima entre as áreas em que ele trabalha, ou -1.</summary>
    private int NearestIn(Unit u, int tile, out int distance)
    {
        var kind = KindOf(u.Job);
        var own = AreaOf(u);
        var layer = kind == ZoneKind.Guard ? _watch : _area;
        var best = -1;
        distance = int.MaxValue;
        foreach (var t in Players[u.Owner].Zones[(int)kind])
        {
            if (own is not null && layer[t] != own.Id) continue;
            if (PathFinder.Distance(t % Size - tile % Size, t / Size - tile / Size) is var d && d < distance) (best, distance) = (t, d);
        }
        return best;
    }
}
