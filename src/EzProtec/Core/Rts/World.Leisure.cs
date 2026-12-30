namespace EzProtec.Core.Rts;

/// <summary>Quem não tem trabalho marcado: ajuda no que falta e, só em último caso, passeia ou fica em casa.</summary>
public sealed partial class World
{
    /// <summary>
    /// O jogo completo: iniciativa, noite, visitas e ataques. O <see cref="Planet"/> liga; os testes de uma regra só deixam desligado.
    /// </summary>
    public bool Lively { get; set; }

    private static readonly (Duty Duty, ZoneKind Kind, Resource Gives)[] Help =
        [(Duty.Fruit, ZoneKind.Fruit, Resource.Food), (Duty.Fish, ZoneKind.Fish, Resource.Food), (Duty.Chop, ZoneKind.Chop, Resource.Wood), (Duty.Mine, ZoneKind.Mine, Resource.Stone)];

    /// <returns>Se achou alguma coisa útil para fazer.</returns>
    private bool Volunteer(Unit u)
    {
        if (!Lively || u.Boat != 0 || u.Mounted) return false;
        if (!u.Child && Units.Find(o => o.Owner == u.Owner && o != u && o is { Bleed: > 0, Boat: 0, Inside: false } && !Units.Exists(h => h.Order == Order.Treat && h.Target == o.Id) && PathFinder.Distance(o.X - u.X, o.Y - u.Y) < 300) is { } hurt)
        {
            Aid(u, hurt);
            return true;
        }
        int best = -1, nearest = 400;
        foreach (var tile in _blood.Keys)
            if (PathFinder.Distance(tile % Size - u.X, tile / Size - u.Y) is var d && (d < nearest || d == nearest && tile < best) && InBase(tile % Size, tile / Size) && Free(tile)) (best, nearest) = (tile, d);
        if (best >= 0)
        {
            Give(u, Order.Clean, best);
            (u.Wants, u.Auto) = (NodeKind.None, true);
            return true;
        }
        if (u.Child || Time < u.NextWide) return false;
        var p = Players[u.Owner];
        // O que a vila tem menos vem primeiro; ninguém enche o estoque sem ser mandado.
        foreach (var (duty, kind, gives) in Help.OrderBy(h => p.Held((int)h.Gives)))
        {
            if (u.PriorityOf(duty) == 0 || p.Held((int)gives) * 10 >= p.Space * 9 || gives == Resource.Food && p.Faith.Doctrines != 0 && !p.Faith.Allows(duty == Duty.Fish ? Item.Fish : Item.Berries)) continue;
            u.NextWide = 0;
            if (FindAround(u, kind) is not (>= 0 and var tile)) continue;
            Take(u, duty, duty == Duty.Mine ? NodeTask + tile : tile);
            return true;
        }
        return false;
    }

    /// <summary>Sem nada mesmo: um passeio devagar pela vila ou um tempo em casa.</summary>
    private void Loiter(Unit u)
    {
        if (!Lively || u.Order != Order.Idle || u.Holding || u.Gushing || u.Boat != 0 || u.Job == Duty.Guard || Time < u.NextStroll) return;
        var dice = Dice(u.Id + 4_000_037, Time);
        u.NextStroll = Time + 40 + (int)(dice >> 8) % 120;
        if (dice % 3 == 0 && !u.Mounted)
        {
            var homes = Buildings.FindAll(b => b.Owner == u.Owner && b.Done && b.Spec.Group == BuildingGroup.Housing && InsideOf(b).Count < b.Spec.Room);
            if (homes.Count > 0)
            {
                Give(u, Order.Lounge, homes[(int)(dice / 3 % homes.Count)].Id);
                u.Auto = false;
                return;
            }
        }
        if (SpotAround(u, dice) is not (>= 0 and var spot)) return;
        Give(u, Order.Stroll, spot);
        u.Auto = false;
    }

    /// <summary>Quem está dentro da casa agora.</summary>
    public List<Unit> InsideOf(Building b) => Units.FindAll(u => u.Inside && u.Target == b.Id);

    /// <summary>Uma casa livre na beira de alguma construção, ou -1.</summary>
    private int SpotAround(Unit u, uint dice)
    {
        var homes = Buildings.FindAll(b => b.Owner == u.Owner);
        for (var i = 0; i < 40 && homes.Count > 0; i++)
        {
            var pick = MapGenerator.Hash(dice, i, 7);
            var b = homes[(int)(pick % homes.Count)];
            int far = 5 + (int)(pick >> 8) % 4, along = (int)(pick >> 12) % (2 * far + 1) - far;
            var (x, y) = (pick >> 20 & 3) switch { 0 => (b.X + along, b.Y - far), 1 => (b.X + along, b.Y + far), 2 => (b.X - far, b.Y + along), _ => (b.X + far, b.Y + along) };
            if (Inside(x, y) && CanWalk(x, y) && _ground[At(x, y)] < Ground.Shallow && !_unreachable.Contains(At(x, y)) && At(x, y) != u.Tile) return At(x, y);
        }
        return -1;
    }

    private void Stroll(Unit u)
    {
        if (u.Tried || u.Tile == u.Target) Give(u, Order.Idle, -1);
        else GoTo(u, new NearRect(u.Target % Size, u.Target / Size, 1, 0));
    }

    private void Lounge(Unit u)
    {
        if (FindBuilding(u.Target) is not { Done: true } home) { Give(u, Order.Idle, -1); return; }
        if (u.Work == 0)
        {
            var door = new NearRect(home.X, home.Y, home.Spec.Size, 1);
            if (door.Reached(u.X, u.Y)) u.Work = 1; else if (u.Tried) Give(u, Order.Idle, -1); else GoTo(u, door);
        }
        else if (Time % 2 == 0 && ++u.Work > 150) Give(u, Order.Idle, -1);
    }
}
