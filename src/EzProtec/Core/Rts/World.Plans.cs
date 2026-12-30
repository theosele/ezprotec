namespace EzProtec.Core.Rts;

/// <summary>O que cada colono pretende fazer, para a tela mostrar. Só consulta: não muda nada.</summary>
public sealed partial class World
{
    private const int NearbyRange = 6, NearbyCount = 8;

    /// <summary>As casas por onde ainda vai passar, na ordem, terminando no destino. Vazio se já está nele.</summary>
    public void RouteOf(Unit u, List<int> route)
    {
        route.Clear();
        for (var i = u.PathAt; i < u.Path.Count; i++) route.Add(u.Path[i]);
        var goal = GoalOf(u);
        if (goal >= 0 && goal != (route.Count > 0 ? route[^1] : u.Tile)) route.Add(goal);
    }

    /// <summary>O recurso, a casa, o animal ou a construção a que vai; -1 quando é só o fim do caminho.</summary>
    private int GoalOf(Unit u)
    {
        if (u.Returning || u.Target < 0) return -1;
        switch (u.Order)
        {
            case Order.Move or Order.Gather or Order.Tend or Order.Fence: return u.Target;
            // Quem já está ao lado da obra não tem mais para onde ir.
            case Order.Build or Order.Mine or Order.Study or Order.Craft when FindBuilding(u.Target) is { } b && u.PathAt >= u.Path.Count:
                var inside = At(Math.Clamp(u.X, b.X, b.X + b.Spec.Size - 1), Math.Clamp(u.Y, b.Y, b.Y + b.Spec.Size - 1));
                return PathFinder.Distance(inside % Size - u.X, inside / Size - u.Y) > PathFinder.Distance(1, 1) ? inside : -1;
            case Order.Capture or Order.Hunt or Order.Fight or Order.Care or Order.Mount when FindAnimal(u.Target) is { } a && a.LedBy != u.Id: return a.Tile;
            case Order.Attack when Units.Find(o => o.Id == u.Target) is { } foe: return foe.Tile;
            case Order.Attack or Order.Plunder or Order.Convert when FindBuilding(u.Target) is { } site && u.PathAt < u.Path.Count: return At(site.X, site.Y);
            case Order.Board when FindBoat(u.Target) is { } boat: return boat.Tile;
            default: return -1;
        }
    }

    /// <summary>
    /// Junta o que ele está coletando e o que deve coletar em seguida: o mais próximo do mesmo tipo e, para quem escolheu o trabalho, só dentro da área.
    /// </summary>
    public void HarvestOf(Unit u, HashSet<int> tiles)
    {
        if (u.Order is not (Order.Gather or Order.Tend) || u.Target < 0) return;
        var zone = u.Order == Order.Tend ? ZoneKind.Grow : u.Wants switch { NodeKind.Berry => ZoneKind.Fruit, NodeKind.Fish => ZoneKind.Fish, NodeKind.Stone or NodeKind.Metal => ZoneKind.Mine, _ => ZoneKind.Chop };
        if (u.Single) { tiles.Add(u.Target); return; }
        int cx = u.Target % Size, cy = u.Target / Size;
        List<(int Distance, int Tile)> found = [];
        for (var y = Math.Max(0, cy - NearbyRange); y <= Math.Min(Size - 1, cy + NearbyRange); y++)
            for (var x = Math.Max(0, cx - NearbyRange); x <= Math.Min(Size - 1, cx + NearbyRange); x++)
            {
                var tile = At(x, y);
                if (u.Order == Order.Tend ? _crops.TryGetValue(tile, out var ripe) && ripe > Time : u.Wants == NodeKind.None || Rules.Job(NodeAt(tile)) != u.Wants && !(u.Wants == NodeKind.Tree && HasPile(tile, u.Owner))) continue;
                if ((u.Auto || u.Order == Order.Tend) && _zone[tile] != (u.Owner << 3 | (int)zone) && _zone[u.Target] == (u.Owner << 3 | (int)zone)) continue;
                if (tile == u.Target || (u.Boat != 0 ? _ground[tile] >= Ground.Shallow : Approachable(tile))) found.Add((tile == u.Target ? -1 : PathFinder.Distance(x - cx, y - cy), tile));
            }
        found.Sort();
        for (var i = 0; i < Math.Min(NearbyCount, found.Count); i++) tiles.Add(found[i].Tile);
    }
}
