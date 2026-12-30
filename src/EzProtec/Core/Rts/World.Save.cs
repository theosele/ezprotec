using System.IO;
using System.Text;

namespace EzProtec.Core.Rts;

public sealed partial class World
{
    public const byte FormatVersion = 17;

    /// <summary>
    /// O estado completo, pequeno: o mapa sai da seed e aqui vai só o que mudou.
    /// Os caminhos não são guardados; cada unidade procura o seu de novo.
    /// </summary>
    public byte[] Save()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(FormatVersion);
        w.Write(Realm); w.Write((short)RegionX); w.Write((short)RegionY); w.Write((byte)Kind); w.Write((byte)Level);
        w.Write(Time);
        w.Write(_nextId);
        w.Write(Players.Count);
        foreach (var p in Players)
        {
            w.Write(p.Key);
            w.Write(p.Name);
            w.Write((byte)p.SpotX); w.Write((byte)p.SpotY);
            w.Write((byte)p.Era);
            p.Stock.Write(w);
            foreach (var kept in p.Arms) w.Write((short)kept);
            w.Write((byte)p.Errand); w.Write((byte)p.Waiting); w.Write((sbyte)p.BaseX); w.Write((sbyte)p.BaseY);
            w.Write((byte)p.Mood); w.Write((short)p.Grief); w.Write(p.Amused);
            w.Write(p.Known);
            w.Write((sbyte)(p.Research is { } tech ? (int)tech : -1));
            foreach (var done in p.Progress) w.Write(done);
            p.Faith.Write(w);
            w.Write((byte)p.Plan.Count);
            foreach (var next in p.Plan) w.Write((byte)next);
            w.Write((byte)p.Goal); w.Write(p.Travelled); w.Write(p.GuestUntil); w.Write(p.Guest is not null);
            p.Guest?.Write(w);
        }
        w.Write(_remade.Count);
        foreach (var tile in _remade) { w.Write((ushort)tile); w.Write((byte)_kinds[tile]); }
        w.Write(_changed.Count);
        foreach (var (tile, when) in _changed) { w.Write((ushort)tile); w.Write(_amounts[tile]); w.Write(when); }
        w.Write(_areas.Count);
        foreach (var a in _areas.Values.OrderBy(a => a.Id)) { w.Write(a.Id); w.Write((byte)a.Owner); w.Write((byte)a.Kind); w.Write((byte)a.Level); w.Write((byte)a.Replant); }
        w.Write(Players.Sum(p => p.Zones.Sum(z => z.Count)));
        for (var i = 0; i < Players.Count; i++)
            for (var kind = 0; kind < Players[i].Zones.Length; kind++)
                foreach (var tile in Players[i].Zones[kind])
                {
                    var watch = kind == (int)ZoneKind.Guard;
                    w.Write((ushort)tile); w.Write((byte)(i << 3 | kind)); w.Write((watch ? _watch : _area)[tile]); w.Write(watch ? 0 : _crops.GetValueOrDefault(tile));
                }
        w.Write(Players.Sum(p => p.Fences.Count));
        foreach (var p in Players) foreach (var tile in p.Fences) { w.Write((ushort)tile); w.Write(_fence[tile]); }
        w.Write(Buildings.Count);
        foreach (var b in Buildings)
        {
            w.Write(b.Id); w.Write((byte)b.Owner); w.Write((byte)b.Kind); w.Write((byte)b.X); w.Write((byte)b.Y);
            w.Write((short)b.Work); w.Write((byte)(b.Queue | (b.Gifted ? 0x80 : 0))); w.Write((short)b.Training); w.Write(b.Rally);
            foreach (var ordered in b.Orders) w.Write((byte)ordered);
        }
        w.Write(Units.Count);
        foreach (var u in Units)
        {
            w.Write(u.Id); w.Write((byte)u.Owner); w.Write((byte)u.X); w.Write((byte)u.Y); w.Write((byte)u.FromX); w.Write((byte)u.FromY);
            w.Write((byte)u.Step); w.Write((byte)u.StepLength); w.Write((byte)u.Order); w.Write(u.Target); w.Write((byte)u.Wants);
            w.Write((byte)u.Carries); w.Write((byte)u.Amount); w.Write(u.Returning); w.Write((byte)u.Work);
            w.Write((short)u.Hunger); w.Write(u.Priorities); w.Write(u.Auto); w.Write(u.Holding);
            w.Write((byte)u.Spare); w.Write(u.Interests); w.Write((short)u.Growth); w.Write(u.Face); w.Write(u.Boat); w.Write(u.Mounted); w.Write((byte)u.Health);
            w.Write((sbyte)(u.Job is { } job ? (int)job : -1)); w.Write((byte)u.Gift); w.Write((byte)u.Weapon); w.Write(u.Name ?? ""); w.Write(u.Area); w.Write(u.Post); w.Write(u.Mother); w.Write(u.Father); w.Write(u.Partner); w.Write(u.Prophet); w.Write(u.Ruler); w.Write((byte)u.Blessing); w.Write((short)u.BlessLeft); w.Write((short)u.Bleed);
            foreach (var done in u.Experience) w.Write(done);
        }
        w.Write(_stocked);
        w.Write(Animals.Count);
        foreach (var a in Animals)
        {
            w.Write(a.Id); w.Write((byte)a.Kind); w.Write((byte)a.X); w.Write((byte)a.Y); w.Write((byte)a.FromX); w.Write((byte)a.FromY); w.Write((byte)a.Step); w.Write((byte)a.StepLength);
            w.Write((sbyte)a.Owner); w.Write(a.LedBy); w.Write((byte)a.Task); w.Write((byte)a.MarkedBy); w.Write((byte)a.Health); w.Write((byte)a.Meat); w.Write((byte)a.Hide);
            w.Write((short)a.Age); w.Write((short)a.Product); w.Write((short)a.Loose); w.Write((ushort)a.Home); w.Write(a.Herd); w.Write(a.NextMove);
            w.Write(a.FleeUntil); w.Write((ushort)a.FleeFrom); w.Write(a.AvoidUntil);
            if (a.Fierce) { w.Write(a.Prey); w.Write(a.Warned); w.Write((short)a.Appetite); w.Write(a.GiveUpAt); w.Write(a.BiteAt); w.Write(a.Rage); }
        }
        w.Write(Boats.Count);
        foreach (var b in Boats) { w.Write(b.Id); w.Write((byte)b.Owner); w.Write((byte)b.X); w.Write((byte)b.Y); }
        w.Write((byte)Parties.Count);
        foreach (var p in Parties) { w.Write(p.Id); w.Write((byte)p.Owner); p.Write(w); }
        w.Write((short)Graves.Count);
        foreach (var g in Graves) { w.Write(g.Id); w.Write((byte)g.Owner); w.Write((short)g.Left); g.Person.Write(w); }
        w.Write((short)_treeMarks.Count);
        foreach (var (tile, mark) in _treeMarks) { w.Write((ushort)tile); w.Write((byte)mark); }
        w.Write((short)_stumps.Count);
        foreach (var tile in _stumps) w.Write((ushort)tile);
        w.Write((short)_blood.Count);
        foreach (var (tile, until) in _blood) { w.Write((ushort)tile); w.Write(until); }
        w.Write(_nextEvent); w.Write(_metMadman);
        WriteWar(w);
        WritePiles(w);
        w.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// Lança <see cref="InvalidDataException"/> se algo não fizer sentido: o estado também virá de outros computadores.
    /// </summary>
    public static World Load(byte[] data)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            var version = r.ReadByte();
            Check(version is 15 or 16 or FormatVersion);
            var realm = r.ReadUInt32();
            var (regionX, regionY) = (Range(r.ReadInt16(), -MaxRegion, MaxRegion), Range(r.ReadInt16(), -MaxRegion, MaxRegion));
            var world = new World(realm, regionX, regionY, (WorldKind)Range(r.ReadByte(), 0, (int)WorldKind.Oceans), (Difficulty)Range(r.ReadByte(), 0, (int)Difficulty.Hard)) { Time = Range(r.ReadInt32(), 0, int.MaxValue) };
            world._nextId = Range(r.ReadInt32(), 1, int.MaxValue);

            for (var n = Range(r.ReadInt32(), 0, MaxPlayers); n > 0; n--)
            {
                var (key, name) = (r.ReadString(), r.ReadString());
                var (x, y) = (Range(r.ReadByte(), 0, Size - 1), Range(r.ReadByte(), 0, Size - 1));
                var p = new Player(key, name, x, y) { Era = Range(r.ReadByte(), 0, Rules.Eras.Length - 1) };
                p.Stock.Read(r);
                for (var i = 0; i < Weapons.Count; i++) p.Arms[i] = Range(r.ReadInt16(), 0, i == 0 ? 0 : short.MaxValue);
                (p.Errand, p.Waiting, p.BaseX, p.BaseY) = ((Errand)Range(r.ReadByte(), 0, ErrandNames.Length - 1), Range(r.ReadByte(), 0, GiveUpAfter), Range(r.ReadSByte(), -Planet.ReachX, Planet.ReachX), Range(r.ReadSByte(), -Planet.ReachY, Planet.ReachY));
                (p.Mood, p.Grief, p.Amused) = (Range(r.ReadByte(), 0, 100), Range(r.ReadInt16(), 0, Moods.GriefTicks), r.ReadBoolean());
                Check(p.Key.Length <= 64 && p.Name.Length <= 64);
                p.Known = Range(r.ReadInt32(), 0, (1 << Techs.Count) - 1);
                p.Research = Range(r.ReadSByte(), -1, Techs.Count - 1) is >= 0 and var tech ? (Tech)tech : null;
                for (var i = 0; i < Techs.Count; i++) p.Progress[i] = Range(r.ReadInt32(), 0, Techs.Of((Tech)i).Work);
                Check(p.Research is not { } current || !p.Knows(current));
                p.Faith.Read(r);
                for (var i = (int)r.ReadByte(); i > 0; i--) { var next = (Tech)Range(r.ReadByte(), 0, Techs.Count - 1); Check(!p.Plan.Contains(next)); p.Plan.Add(next); }
                (p.Goal, p.Travelled, p.GuestUntil) = (Range(r.ReadByte(), 0, Goals.Count), r.ReadBoolean(), r.ReadInt32());
                if (r.ReadBoolean()) p.Guest = Traveler.Read(r);
                world.Players.Add(p);
            }
            for (var n = Range(r.ReadInt32(), 0, Size * Size); n > 0; n--)
            {
                var tile = Range(r.ReadUInt16(), 0, Size * Size - 1);
                world._kinds[tile] = (NodeKind)Range(r.ReadByte(), 0, (int)NodeKind.Tree);
                world._amounts[tile] = (short)Rules.FullAmount(world._kinds[tile]);
                Check(world._remade.Add(tile) && world._ground[tile] < Ground.Ford);
            }
            for (var n = Range(r.ReadInt32(), 0, Size * Size); n > 0; n--)
            {
                var tile = Range(r.ReadUInt16(), 0, Size * Size - 1);
                world._amounts[tile] = (short)Range(r.ReadInt16(), 0, Rules.FullAmount(world._kinds[tile]));
                world._changed[tile] = Range(r.ReadInt32(), 0, int.MaxValue);
            }
            for (var n = Range(r.ReadInt32(), 0, MaxPlayers * (Rules.MaxZoneTiles + Rules.MaxWatchTiles)); n > 0; n--)
            {
                var a = new Area
                {
                    Id = Range(r.ReadInt32(), 1, world._nextId - 1), Owner = Range(r.ReadByte(), 0, world.Players.Count - 1),
                    Kind = (ZoneKind)Range(r.ReadByte(), 1, (int)ZoneKind.Guard), Level = (AreaLevel)Range(r.ReadByte(), 0, (int)AreaLevel.Exclusive), Replant = (Replant)Range(r.ReadByte(), 0, (int)Replant.Never),
                };
                Check(TradeOf(a.Kind) is not null && world._areas.TryAdd(a.Id, a));
            }
            for (var n = Range(r.ReadInt32(), 0, MaxPlayers * (Rules.MaxZoneTiles + Rules.MaxWatchTiles)); n > 0; n--)
            {
                int tile = Range(r.ReadUInt16(), 0, Size * Size - 1), zone = r.ReadByte(), area = r.ReadInt32(), ripe = Range(r.ReadInt32(), 0, int.MaxValue);
                var (kind, owner) = ((ZoneKind)Range(zone & 7, 1, (int)ZoneKind.Guard), Range(zone >> 3, 0, world.Players.Count - 1));
                Check((kind == ZoneKind.Guard ? world._watch[tile] : world._zone[tile]) == 0 && world.Suits(kind, tile) && (ripe == 0 || kind == ZoneKind.Grow));
                Check(kind == ZoneKind.Pasture ? area == 0 : world.FindArea(area) is { } of && of.Owner == owner && of.Kind == kind);
                world.SetZone(tile, owner, kind, area);
                if (ripe > 0) world._crops[tile] = ripe;
            }
            // Versões anteriores deixavam áreas vazias e áreas por cima de cercas.
            foreach (var empty in world._areas.Values.Where(a => a.Count == 0).ToArray()) world._areas.Remove(empty.Id);
            for (var n = Range(r.ReadInt32(), 0, MaxPlayers * Rules.MaxFences); n > 0; n--)
            {
                int tile = Range(r.ReadUInt16(), 0, Size * Size - 1), fence = r.ReadByte();
                Check(world._fence[tile] == 0);
                if (world._zone[tile] != 0) world.SetZone(tile, 0, ZoneKind.None);
                world.SetFence(tile, Range(fence >> 2, 0, world.Players.Count - 1), Range(fence & 3, 1, 2));
            }
            for (var n = Range(r.ReadInt32(), 0, Size * Size); n > 0; n--)
            {
                var b = new Building
                {
                    Id = Range(r.ReadInt32(), 1, world._nextId - 1), Owner = Range(r.ReadByte(), 0, world.Players.Count - 1),
                    Kind = (BuildingKind)Range(r.ReadByte(), 0, Rules.BuildingCount - 1), X = r.ReadByte(), Y = r.ReadByte(),
                    Work = r.ReadInt16(), Queue = r.ReadByte(), Training = Range(r.ReadInt16(), 0, Rules.TrainTicks),
                    Rally = Range(r.ReadInt32(), -1, Size * Size - 1),
                };
                for (var i = 0; i < Weapons.Count; i++) b.Orders[i] = Range(r.ReadByte(), 0, i > 0 && b.Kind == BuildingKind.Bench ? Weapons.MaxOrders : 0);
                // Até a 0.9.1, um cais aceitava mais barcos na fila que o limite.
                (b.Gifted, b.Queue) = (b.Queue > 0x80, Range(b.Queue & 0x7F, 0, b.Kind == BuildingKind.Dock ? 0x7F : Rules.MaxQueue));
                Range(b.Work, 0, b.Spec.Work);
                Check(!world._byId.ContainsKey(b.Id) && Inside(b.X + b.Spec.Size - 1, b.Y + b.Spec.Size - 1));
                for (var y = b.Y; y < b.Y + b.Spec.Size; y++)
                    for (var x = b.X; x < b.X + b.Spec.Size; x++) Check(world._occupied[At(x, y)] == 0 && world._fence[At(x, y)] == 0);
                world.AddBuilding(b);
            }
            HashSet<int> ids = [];
            int ReadLevels() => Range(r.ReadInt32(), 0, (1 << Rules.DutyCount * 2) - 1);
            for (var n = Range(r.ReadInt32(), 0, MaxPlayers * Rules.MaxUnits); n > 0; n--)
            {
                var u = new Unit
                {
                    Id = Range(r.ReadInt32(), 1, world._nextId - 1), Owner = Range(r.ReadByte(), 0, world.Players.Count - 1),
                    X = Range(r.ReadByte(), 0, Size - 1), Y = Range(r.ReadByte(), 0, Size - 1),
                    FromX = Range(r.ReadByte(), 0, Size - 1), FromY = Range(r.ReadByte(), 0, Size - 1),
                    Step = r.ReadByte(), StepLength = Range(r.ReadByte(), 0, Rules.DiagonalStep * Rules.WadeSlowdown),
                    Order = (Order)Range(r.ReadByte(), 0, (int)Order.Convert), Target = r.ReadInt32(),
                    Wants = (NodeKind)Range(r.ReadByte(), 0, (int)NodeKind.Ruin),
                    Carries = (Item)Range(r.ReadByte(), 0, Items.Count - 1), Amount = Range(r.ReadByte(), 0, Rules.MaxCapacity),
                    Returning = r.ReadBoolean(), Work = r.ReadByte(),
                };
                (u.Hunger, u.Priorities) = (Range(r.ReadInt16(), 0, Rules.HungryTicks), ReadLevels());
                (u.Auto, u.Holding) = (r.ReadBoolean(), r.ReadBoolean());
                (u.Spare, u.Interests) = (Range(r.ReadByte(), 0, 99), ReadLevels());
                (u.Growth, u.Face) = (Range(r.ReadInt16(), 0, Rules.ChildTicks), r.ReadUInt32());
                (u.Boat, u.Mounted, u.Health) = (r.ReadInt32(), r.ReadBoolean(), Range(r.ReadByte(), 1, Unit.MaxHealth));
                (u.Job, u.Gift, u.Weapon, u.Name) = (ReadJob(r), (Gift)Range(r.ReadByte(), 0, (int)Gift.Genius), (Weapon)Range(r.ReadByte(), 0, Weapons.Count - 1), ReadName(r));
                (u.Area, u.Post, u.Mother, u.Father, u.Partner) = (r.ReadInt32(), Range(r.ReadInt32(), -1, Size * Size - 1), r.ReadUInt32(), r.ReadUInt32(), r.ReadInt32());
                (u.Prophet, u.Ruler, u.Blessing, u.BlessLeft) = (r.ReadBoolean(), r.ReadBoolean(), (Gift)Range(r.ReadByte(), 0, (int)Gift.Genius), Range(r.ReadInt16(), 0, Beliefs.BlessTicks));
                u.Bleed = Range(r.ReadInt16(), 0, Unit.Gush);
                if (world.FindArea(u.Area) is not { } place) u.Area = 0; else Check(place.Owner == u.Owner);
                for (var i = 0; i < u.Experience.Length; i++) u.Experience[i] = Range(r.ReadInt32(), 0, Unit.MaxExperience);
                Check(ids.Add(u.Id) && Math.Abs(u.X - u.FromX) <= 1 && Math.Abs(u.Y - u.FromY) <= 1);
                if (u.Order is Order.Move or Order.Gather or Order.Tend or Order.Fence or Order.Plant or Order.Stroll or Order.Clean) Range(u.Target, u.Order == Order.Gather ? -1 : 0, Size * Size - 1);
                world.Units.Add(u);
            }
            world._stocked = world._grazed = r.ReadBoolean();
            for (var n = Range(r.ReadInt32(), 0, 2000); n > 0; n--)
            {
                var a = new Animal
                {
                    Id = Range(r.ReadInt32(), 1, world._nextId - 1), Kind = (AnimalKind)Range(r.ReadByte(), 0, AnimalSpec.Count - 1),
                    X = Range(r.ReadByte(), 0, Size - 1), Y = Range(r.ReadByte(), 0, Size - 1), FromX = Range(r.ReadByte(), 0, Size - 1), FromY = Range(r.ReadByte(), 0, Size - 1),
                    Step = r.ReadByte(), StepLength = Range(r.ReadByte(), 0, Rules.DiagonalStep * Rules.WadeSlowdown), Owner = Range(r.ReadSByte(), -1, world.Players.Count - 1), LedBy = r.ReadInt32(),
                    Task = (AnimalTask)Range(r.ReadByte(), 0, (int)AnimalTask.Hunt), MarkedBy = Range(r.ReadByte(), 0, world.Players.Count - 1), Health = r.ReadByte(), Meat = r.ReadByte(), Hide = r.ReadByte(),
                    Age = r.ReadInt16(), Product = r.ReadInt16(), Loose = Range(r.ReadInt16(), 0, EscapeTicks), Home = Range(r.ReadUInt16(), 0, Size * Size - 1), Herd = r.ReadInt32(), NextMove = r.ReadInt32(),
                    FleeUntil = r.ReadInt32(), FleeFrom = Range(r.ReadUInt16(), 0, Size * Size - 1), AvoidUntil = r.ReadInt32(),
                };
                if (a.Fierce)
                {
                    Check(a.Owner < 0 && a.LedBy == 0 && a.Task != AnimalTask.Capture);
                    (a.Prey, a.Warned, a.Appetite, a.GiveUpAt, a.BiteAt, a.Rage) = (r.ReadInt32(), r.ReadBoolean(), Range(r.ReadInt16(), 0, HungryJaguar), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                }
                Range(a.Health, 0, a.Spec.Health); Range(a.Meat, 0, a.Spec.Meat); Range(a.Hide, 0, a.Spec.Hide); Range(a.Age, 0, a.Spec.Grow); Range(a.Product, 0, a.Spec.Every);
                Check(ids.Add(a.Id) && Math.Abs(a.X - a.FromX) <= 1 && Math.Abs(a.Y - a.FromY) <= 1);
                world.Animals.Add(a);
                world._grazed |= a.Owner < 0;
            }
            for (var n = Range(r.ReadInt32(), 0, 2000); n > 0; n--)
            {
                var b = new Boat { Id = Range(r.ReadInt32(), 1, world._nextId - 1), Owner = Range(r.ReadByte(), 0, world.Players.Count - 1), X = Range(r.ReadByte(), 0, Size - 1), Y = Range(r.ReadByte(), 0, Size - 1) };
                Check(ids.Add(b.Id) && world._ground[b.Tile] >= Ground.Shallow);
                world.Boats.Add(b);
            }
            foreach (var u in world.Units.Where(u => u.Boat != 0))
            {
                var boat = world.FindBoat(u.Boat);
                Check(boat is { Captain: 0 } && boat.Owner == u.Owner && boat.Tile == u.Tile);
                boat!.Captain = u.Id;
            }
            for (var n = (int)r.ReadByte(); n > 0; n--)
            {
                int id = Range(r.ReadInt32(), 1, world._nextId - 1), owner = Range(r.ReadByte(), 0, world.Players.Count - 1);
                Check(ids.Add(id));
                world.Parties.Add(Party.Read(r, id, owner));
            }
            for (var n = Range(r.ReadInt16(), 0, 1000); n > 0; n--)
            {
                var g = new Grave { Id = Range(r.ReadInt32(), 1, world._nextId - 1), Owner = Range(r.ReadByte(), 0, world.Players.Count - 1), Left = Range(r.ReadInt16(), 1, Beliefs.GraveTicks), Person = Traveler.Read(r) };
                Check(ids.Add(g.Id));
                world.Graves.Add(g);
            }
            for (var n = Range(r.ReadInt16(), 0, MaxTreeMarks); n > 0; n--) world._treeMarks[Range(r.ReadUInt16(), 0, Size * Size - 1)] = Range(r.ReadByte(), 0, 2 * world.Players.Count - 1);
            for (var n = Range(r.ReadInt16(), 0, Size * Size); n > 0; n--) world._stumps.Add(Range(r.ReadUInt16(), 0, Size * Size - 1));
            for (var n = Range(r.ReadInt16(), 0, MaxBlood); n > 0; n--) world._blood[Range(r.ReadUInt16(), 0, Size * Size - 1)] = r.ReadInt32();
            (world._nextEvent, world._metMadman) = (r.ReadInt32(), r.ReadBoolean());
            if (version > 15) world.ReadWar(r);
            if (version > 16) world.ReadPiles(r);
            for (var i = 0; i < world.Players.Count; i++) Check(world.HomeOf(i) is not null || !world.Units.Exists(u => u.Owner == i));
            world.Recount();
            world.CheckPens();
            return world;
        }
        catch (Exception e) when (e is EndOfStreamException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("O mundo salvo está incompleto.", e);
        }
    }

    internal static void Check(bool valid) { if (!valid) throw new InvalidDataException("O mundo salvo não é válido."); }

    internal static Duty? ReadJob(BinaryReader r) => Range(r.ReadSByte(), -1, Rules.DutyCount - 1) is >= 0 and var job ? (Duty)job : null;

    internal static string? ReadName(BinaryReader r)
    {
        var name = r.ReadString();
        Check(name == "" || CleanName(name) == name);
        return name == "" ? null : name;
    }

    internal static int Range(int value, int min, int max)
    {
        Check(value >= min && value <= max);
        return value;
    }
}
