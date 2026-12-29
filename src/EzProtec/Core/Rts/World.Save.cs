using System.IO;
using System.Text;

namespace EzProtec.Core.Rts;

public sealed partial class World
{
    public const byte FormatVersion = 9;

    /// <summary>
    /// O estado completo, pequeno: o mapa sai da seed e aqui vai só o que mudou.
    /// Os caminhos não são guardados; cada unidade procura o seu de novo.
    /// </summary>
    public byte[] Save()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(FormatVersion);
        w.Write(Realm); w.Write((short)RegionX); w.Write((short)RegionY); w.Write((byte)Kind);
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
            w.Write(p.Known);
            w.Write((sbyte)(p.Research is { } tech ? (int)tech : -1));
            foreach (var done in p.Progress) w.Write(done);
        }
        w.Write(_changed.Count);
        foreach (var (tile, when) in _changed) { w.Write((ushort)tile); w.Write(_amounts[tile]); w.Write(when); }
        w.Write(Players.Sum(p => p.Zones.Sum(z => z.Count)));
        foreach (var p in Players)
            foreach (var zone in p.Zones)
                foreach (var tile in zone) { w.Write((ushort)tile); w.Write(_zone[tile]); w.Write(_crops.GetValueOrDefault(tile)); }
        w.Write(Players.Sum(p => p.Fences.Count));
        foreach (var p in Players) foreach (var tile in p.Fences) { w.Write((ushort)tile); w.Write(_fence[tile]); }
        w.Write(Buildings.Count);
        foreach (var b in Buildings)
        {
            w.Write(b.Id); w.Write((byte)b.Owner); w.Write((byte)b.Kind); w.Write((byte)b.X); w.Write((byte)b.Y);
            w.Write((short)b.Work); w.Write((byte)b.Queue); w.Write((short)b.Training); w.Write(b.Rally);
        }
        w.Write(Units.Count);
        foreach (var u in Units)
        {
            w.Write(u.Id); w.Write((byte)u.Owner); w.Write((byte)u.X); w.Write((byte)u.Y); w.Write((byte)u.FromX); w.Write((byte)u.FromY);
            w.Write((byte)u.Step); w.Write((byte)u.StepLength); w.Write((byte)u.Order); w.Write(u.Target); w.Write((byte)u.Wants);
            w.Write((byte)u.Carries); w.Write((byte)u.Amount); w.Write(u.Returning); w.Write((byte)u.Work);
            w.Write((short)u.Hunger); w.Write(u.Priorities); w.Write(u.Auto); w.Write(u.Holding);
            w.Write((byte)u.Spare); w.Write(u.Interests); w.Write((short)u.Growth); w.Write(u.Face); w.Write(u.Boat); w.Write(u.Mounted);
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
        }
        w.Write(Boats.Count);
        foreach (var b in Boats) { w.Write(b.Id); w.Write((byte)b.Owner); w.Write((byte)b.X); w.Write((byte)b.Y); }
        w.Write((byte)Parties.Count);
        foreach (var p in Parties) { w.Write(p.Id); w.Write((byte)p.Owner); p.Write(w); }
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
            Check(version == FormatVersion);
            var realm = r.ReadUInt32();
            var (regionX, regionY) = (Range(r.ReadInt16(), -MaxRegion, MaxRegion), Range(r.ReadInt16(), -MaxRegion, MaxRegion));
            var world = new World(realm, regionX, regionY, (WorldKind)Range(r.ReadByte(), 0, (int)WorldKind.Oceans)) { Time = Range(r.ReadInt32(), 0, int.MaxValue) };
            world._nextId = Range(r.ReadInt32(), 1, int.MaxValue);

            for (var n = Range(r.ReadInt32(), 0, MaxPlayers); n > 0; n--)
            {
                var (key, name) = (r.ReadString(), r.ReadString());
                var (x, y) = (Range(r.ReadByte(), 0, Size - 1), Range(r.ReadByte(), 0, Size - 1));
                var p = new Player(key, name, x, y) { Era = Range(r.ReadByte(), 0, Rules.Eras.Length - 1) };
                p.Stock.Read(r);
                Check(p.Key.Length <= 64 && p.Name.Length <= 64);
                p.Known = Range(r.ReadInt32(), 0, (1 << Techs.Count) - 1);
                p.Research = Range(r.ReadSByte(), -1, Techs.Count - 1) is >= 0 and var tech ? (Tech)tech : null;
                for (var i = 0; i < Techs.Count; i++) p.Progress[i] = Range(r.ReadInt32(), 0, Techs.Of((Tech)i).Work);
                Check(p.Research is not { } current || !p.Knows(current));
                world.Players.Add(p);
            }
            for (var n = Range(r.ReadInt32(), 0, Size * Size); n > 0; n--)
            {
                var tile = Range(r.ReadUInt16(), 0, Size * Size - 1);
                world._amounts[tile] = (short)Range(r.ReadInt16(), 0, Rules.FullAmount(world._kinds[tile]));
                world._changed[tile] = Range(r.ReadInt32(), 0, int.MaxValue);
            }
            for (var n = Range(r.ReadInt32(), 0, MaxPlayers * Rules.MaxZoneTiles); n > 0; n--)
            {
                int tile = Range(r.ReadUInt16(), 0, Size * Size - 1), zone = r.ReadByte(), ripe = Range(r.ReadInt32(), 0, int.MaxValue);
                var kind = (ZoneKind)Range(zone & 7, 1, (int)ZoneKind.Pasture);
                Check(world._zone[tile] == 0 && world.Suits(kind, tile) && (ripe == 0 || kind == ZoneKind.Grow));
                world.SetZone(tile, Range(zone >> 3, 0, world.Players.Count - 1), kind);
                if (ripe > 0) world._crops[tile] = ripe;
            }
            for (var n = Range(r.ReadInt32(), 0, MaxPlayers * Rules.MaxFences); n > 0; n--)
            {
                int tile = Range(r.ReadUInt16(), 0, Size * Size - 1), fence = r.ReadByte();
                Check(world._fence[tile] == 0 && world._zone[tile] == 0);
                world.SetFence(tile, Range(fence >> 2, 0, world.Players.Count - 1), Range(fence & 3, 1, 2));
            }
            for (var n = Range(r.ReadInt32(), 0, Size * Size); n > 0; n--)
            {
                var b = new Building
                {
                    Id = Range(r.ReadInt32(), 1, world._nextId - 1), Owner = Range(r.ReadByte(), 0, world.Players.Count - 1),
                    Kind = (BuildingKind)Range(r.ReadByte(), 0, Rules.BuildingCount - 1), X = r.ReadByte(), Y = r.ReadByte(),
                    Work = r.ReadInt16(), Queue = Range(r.ReadByte(), 0, Rules.MaxQueue), Training = Range(r.ReadInt16(), 0, Rules.TrainTicks),
                    Rally = Range(r.ReadInt32(), -1, Size * Size - 1),
                };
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
                    Order = (Order)Range(r.ReadByte(), 0, (int)Order.Leave), Target = r.ReadInt32(),
                    Wants = (NodeKind)Range(r.ReadByte(), 0, (int)NodeKind.Ruin),
                    Carries = (Item)Range(r.ReadByte(), 0, Items.Count - 1), Amount = Range(r.ReadByte(), 0, Rules.MaxCapacity),
                    Returning = r.ReadBoolean(), Work = r.ReadByte(),
                };
                (u.Hunger, u.Priorities) = (Range(r.ReadInt16(), 0, Rules.HungryTicks), ReadLevels());
                (u.Auto, u.Holding) = (r.ReadBoolean(), r.ReadBoolean());
                (u.Spare, u.Interests) = (Range(r.ReadByte(), 0, 99), ReadLevels());
                (u.Growth, u.Face) = (Range(r.ReadInt16(), 0, Rules.ChildTicks), r.ReadUInt32());
                (u.Boat, u.Mounted) = (r.ReadInt32(), r.ReadBoolean());
                for (var i = 0; i < u.Experience.Length; i++) u.Experience[i] = Range(r.ReadInt32(), 0, Unit.MaxExperience);
                Check(ids.Add(u.Id) && Math.Abs(u.X - u.FromX) <= 1 && Math.Abs(u.Y - u.FromY) <= 1);
                if (u.Order is Order.Move or Order.Gather or Order.Tend or Order.Fence) Range(u.Target, u.Order == Order.Gather ? -1 : 0, Size * Size - 1);
                world.Units.Add(u);
            }
            world._stocked = r.ReadBoolean();
            for (var n = Range(r.ReadInt32(), 0, 2000); n > 0; n--)
            {
                var a = new Animal
                {
                    Id = Range(r.ReadInt32(), 1, world._nextId - 1), Kind = (AnimalKind)Range(r.ReadByte(), 0, AnimalSpec.Count - 1),
                    X = Range(r.ReadByte(), 0, Size - 1), Y = Range(r.ReadByte(), 0, Size - 1), FromX = Range(r.ReadByte(), 0, Size - 1), FromY = Range(r.ReadByte(), 0, Size - 1),
                    Step = r.ReadByte(), StepLength = Range(r.ReadByte(), 0, 14), Owner = Range(r.ReadSByte(), -1, world.Players.Count - 1), LedBy = r.ReadInt32(),
                    Task = (AnimalTask)Range(r.ReadByte(), 0, (int)AnimalTask.Hunt), MarkedBy = Range(r.ReadByte(), 0, world.Players.Count - 1), Health = r.ReadByte(), Meat = r.ReadByte(), Hide = r.ReadByte(),
                    Age = r.ReadInt16(), Product = r.ReadInt16(), Loose = Range(r.ReadInt16(), 0, EscapeTicks), Home = Range(r.ReadUInt16(), 0, Size * Size - 1), Herd = r.ReadInt32(), NextMove = r.ReadInt32(),
                    FleeUntil = r.ReadInt32(), FleeFrom = Range(r.ReadUInt16(), 0, Size * Size - 1), AvoidUntil = r.ReadInt32(),
                };
                Range(a.Health, 0, a.Spec.Health); Range(a.Meat, 0, a.Spec.Meat); Range(a.Hide, 0, a.Spec.Hide); Range(a.Age, 0, a.Spec.Grow); Range(a.Product, 0, a.Spec.Every);
                Check(ids.Add(a.Id) && Math.Abs(a.X - a.FromX) <= 1 && Math.Abs(a.Y - a.FromY) <= 1);
                world.Animals.Add(a);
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
            for (var i = 0; i < world.Players.Count; i++) Check(world.HomeOf(i) is not null);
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

    internal static int Range(int value, int min, int max)
    {
        Check(value >= min && value <= max);
        return value;
    }
}
