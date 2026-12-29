using System.IO;
using System.Text;

namespace EzProtec.Core.Rts;

public sealed partial class World
{
    public const byte FormatVersion = 5;
    /// <summary>Mesmo mapa, mas com a construção Roça e sem áreas, fome e prioridades.</summary>
    private const byte WithFarms = 3;
    /// <summary>Ainda sem pesquisa, habilidades e interesses; a era avançava por um botão.</summary>
    private const byte WithoutTechs = 4;

    /// <summary>
    /// O estado completo, pequeno: o mapa sai da seed e aqui vai só o que mudou.
    /// Os caminhos não são guardados; cada unidade procura o seu de novo.
    /// </summary>
    public byte[] Save()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(FormatVersion);
        w.Write(Seed);
        w.Write(Time);
        w.Write(_nextId);
        w.Write(Players.Count);
        foreach (var p in Players)
        {
            w.Write(p.Key);
            w.Write(p.Name);
            w.Write((byte)p.Era);
            foreach (var amount in p.Stock) w.Write(amount);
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
            w.Write((byte)u.Carrying); w.Write((byte)u.Amount); w.Write(u.Returning); w.Write((byte)u.Work);
            w.Write((short)u.Hunger); w.Write((short)u.Priorities); w.Write(u.Auto); w.Write(u.Holding);
            w.Write((byte)u.Spare); w.Write((short)u.Interests);
            foreach (var done in u.Experience) w.Write(done);
        }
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
            Check(version is FormatVersion or WithoutTechs or WithFarms);
            var world = new World(r.ReadUInt32()) { Time = Range(r.ReadInt32(), 0, int.MaxValue) };
            world._nextId = Range(r.ReadInt32(), 1, int.MaxValue);

            for (var n = Range(r.ReadInt32(), 0, MaxPlayers); n > 0; n--)
            {
                var (x, y) = world._spots[world.Players.Count];
                var p = new Player(r.ReadString(), r.ReadString(), x, y) { Era = Range(r.ReadByte(), 0, Rules.Eras.Length - 1) };
                for (var i = 0; i < p.Stock.Length; i++) p.Stock[i] = Range(r.ReadInt32(), 0, int.MaxValue);
                Check(p.Key.Length <= 64 && p.Name.Length <= 64);
                if (version == FormatVersion)
                {
                    p.Known = Range(r.ReadInt32(), 0, (1 << Techs.Count) - 1);
                    p.Research = Range(r.ReadSByte(), -1, Techs.Count - 1) is >= 0 and var tech ? (Tech)tech : null;
                    for (var i = 0; i < p.Progress.Length; i++) p.Progress[i] = Range(r.ReadInt32(), 0, Techs.Of((Tech)i).Work);
                    Check(p.Research is not { } current || !p.Knows(current));
                }
                world.Players.Add(p);
            }
            for (var n = Range(r.ReadInt32(), 0, Size * Size); n > 0; n--)
            {
                var tile = Range(r.ReadUInt16(), 0, Size * Size - 1);
                world._amounts[tile] = (short)Range(r.ReadInt16(), 0, Rules.FullAmount(world._kinds[tile]));
                world._changed[tile] = Range(r.ReadInt32(), 0, int.MaxValue);
            }
            for (var n = version == WithFarms ? 0 : Range(r.ReadInt32(), 0, MaxPlayers * Rules.MaxZoneTiles); n > 0; n--)
            {
                int tile = Range(r.ReadUInt16(), 0, Size * Size - 1), zone = r.ReadByte(), ripe = Range(r.ReadInt32(), 0, int.MaxValue);
                var kind = (ZoneKind)Range(zone & 7, 1, (int)ZoneKind.Fish);
                Check(world._zone[tile] == 0 && world.Suits(kind, tile) && (ripe == 0 || kind == ZoneKind.Grow));
                world.SetZone(tile, Range(zone >> 3, 0, world.Players.Count - 1), kind);
                if (ripe > 0) world._crops[tile] = ripe;
            }
            for (var n = Range(r.ReadInt32(), 0, Size * Size); n > 0; n--)
            {
                if (version == WithFarms && ReadFarm(world, r)) continue;
                var b = new Building
                {
                    Id = Range(r.ReadInt32(), 1, world._nextId - 1), Owner = Range(r.ReadByte(), 0, world.Players.Count - 1),
                    Kind = (BuildingKind)Range(r.ReadByte() is var kind && version == WithFarms && kind > 3 ? kind - 1 : kind, 0, Rules.BuildingCount - 1), X = r.ReadByte(), Y = r.ReadByte(),
                    Work = r.ReadInt16(), Queue = Range(r.ReadByte(), 0, Rules.MaxQueue), Training = Range(r.ReadInt16(), 0, Rules.TrainTicks),
                    Rally = version == FormatVersion ? Range(r.ReadInt32(), -1, Size * Size - 1) : -1,
                };
                if (version != FormatVersion)
                {
                    if (r.ReadInt16() > 0) world.Players[b.Owner].Era = 1; // estava no meio da mudança
                    b.Rally = Range(r.ReadInt32(), -1, Size * Size - 1);
                }
                Range(b.Work, 0, b.Spec.Work);
                Check(!world._byId.ContainsKey(b.Id) && Inside(b.X + b.Spec.Size - 1, b.Y + b.Spec.Size - 1));
                for (var y = b.Y; y < b.Y + b.Spec.Size; y++)
                    for (var x = b.X; x < b.X + b.Spec.Size; x++) Check(world._occupied[At(x, y)] == 0);
                world.AddBuilding(b);
            }
            HashSet<int> ids = [];
            for (var n = Range(r.ReadInt32(), 0, MaxPlayers * Rules.MaxUnits); n > 0; n--)
            {
                var u = new Unit
                {
                    Id = Range(r.ReadInt32(), 1, world._nextId - 1), Owner = Range(r.ReadByte(), 0, world.Players.Count - 1),
                    X = Range(r.ReadByte(), 0, Size - 1), Y = Range(r.ReadByte(), 0, Size - 1),
                    FromX = Range(r.ReadByte(), 0, Size - 1), FromY = Range(r.ReadByte(), 0, Size - 1),
                    Step = r.ReadByte(), StepLength = Range(r.ReadByte(), 0, Rules.DiagonalStep),
                    Order = (Order)Range(r.ReadByte(), 0, (int)Order.Study), Target = r.ReadInt32(),
                    Wants = (NodeKind)Range(r.ReadByte(), 0, (int)NodeKind.Fish),
                    Carrying = (Resource)Range(r.ReadByte(), 0, 3), Amount = Range(r.ReadByte(), 0, Rules.MaxCapacity),
                    Returning = r.ReadBoolean(), Work = r.ReadByte(),
                };
                if (version != WithFarms)
                {
                    (u.Hunger, u.Priorities) = (Range(r.ReadInt16(), 0, Rules.HungryTicks), Range(r.ReadInt16(), 0, (1 << Rules.DutyCount * 2) - 1));
                    if (version == WithoutTechs) u.Priorities |= 2 << (int)Duty.Study * 2;
                    (u.Auto, u.Holding) = (r.ReadBoolean(), r.ReadBoolean());
                }
                if (version == FormatVersion)
                {
                    (u.Spare, u.Interests) = (Range(r.ReadByte(), 0, 99), Range(r.ReadInt16(), 0, (1 << Rules.DutyCount * 2) - 1));
                    for (var i = 0; i < u.Experience.Length; i++) u.Experience[i] = Range(r.ReadInt32(), 0, Unit.MaxExperience);
                }
                else world.GiveInterests(u);
                if (version == WithFarms && u.Order == Order.Tend) (u.Order, u.Target, u.Returning) = (Order.Idle, -1, false);
                Check(ids.Add(u.Id) && Math.Abs(u.X - u.FromX) <= 1 && Math.Abs(u.Y - u.FromY) <= 1);
                if (u.Order is Order.Move or Order.Gather or Order.Tend) Range(u.Target, u.Order == Order.Gather ? -1 : 0, Size * Size - 1);
                world.Units.Add(u);
            }
            for (var i = 0; i < world.Players.Count; i++) Check(world.CenterOf(i) is not null);
            if (version != FormatVersion)
                foreach (var p in world.Players.Where(p => p.Era > 0))
                    foreach (var tech in (Tech[])[Tech.Axes, Tech.Baskets, Tech.Rods, Tech.Sowing, Tech.Village])
                    {
                        p.Known |= 1 << (int)tech; // quem já era aldeia sabe o que hoje leva a ela
                        p.Progress[(int)tech] = Techs.Of(tech).Work;
                    }
            world.Recount();
            return world;
        }
        catch (Exception e) when (e is EndOfStreamException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("O mundo salvo está incompleto.", e);
        }
    }

    /// <summary>A antiga construção Roça vira uma área de cultivo no mesmo lugar. Só avança a leitura se for uma.</summary>
    private static bool ReadFarm(World world, BinaryReader r)
    {
        var at = r.BaseStream.Position;
        r.ReadInt32();
        int owner = r.ReadByte(), kind = r.ReadByte(), x = r.ReadByte(), y = r.ReadByte();
        if (kind != 3) { r.BaseStream.Position = at; return false; }
        r.ReadBytes(2 + 1 + 2 + 2 + 4);
        Range(owner, 0, world.Players.Count - 1);
        for (var i = 0; i < 4; i++)
            if (Inside(x + i % 2, y + i / 2) && At(x + i % 2, y + i / 2) is var tile && world._zone[tile] == 0 && world.Suits(ZoneKind.Grow, tile)) world.SetZone(tile, owner, ZoneKind.Grow);
        return true;
    }

    private static void Check(bool valid) { if (!valid) throw new InvalidDataException("O mundo salvo não é válido."); }

    private static int Range(int value, int min, int max)
    {
        Check(value >= min && value <= max);
        return value;
    }
}
