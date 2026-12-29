using System.IO;
using System.Text;

namespace EzProtec.Core.Rts;

public sealed partial class World
{
    public const byte FormatVersion = 2;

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
        }
        w.Write(_changed.Count);
        foreach (var (tile, when) in _changed) { w.Write((ushort)tile); w.Write(_amounts[tile]); w.Write(when); }
        w.Write(Buildings.Count);
        foreach (var b in Buildings)
        {
            w.Write(b.Id); w.Write((byte)b.Owner); w.Write((byte)b.Kind); w.Write((byte)b.X); w.Write((byte)b.Y);
            w.Write((short)b.Work); w.Write((byte)b.Queue); w.Write((short)b.Training); w.Write((short)b.Advancing); w.Write(b.Rally);
        }
        w.Write(Units.Count);
        foreach (var u in Units)
        {
            w.Write(u.Id); w.Write((byte)u.Owner); w.Write((byte)u.X); w.Write((byte)u.Y); w.Write((byte)u.FromX); w.Write((byte)u.FromY);
            w.Write((byte)u.Step); w.Write((byte)u.StepLength); w.Write((byte)u.Order); w.Write(u.Target); w.Write((byte)u.Wants);
            w.Write((byte)u.Carrying); w.Write((byte)u.Amount); w.Write(u.Returning); w.Write((byte)u.Work);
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
            Check(r.ReadByte() == FormatVersion);
            var world = new World(r.ReadUInt32()) { Time = Range(r.ReadInt32(), 0, int.MaxValue) };
            world._nextId = Range(r.ReadInt32(), 1, int.MaxValue);

            for (var n = Range(r.ReadInt32(), 0, MaxPlayers); n > 0; n--)
            {
                var (x, y) = world._spots[world.Players.Count];
                var p = new Player(r.ReadString(), r.ReadString(), x, y) { Era = Range(r.ReadByte(), 0, Rules.Eras.Length - 1) };
                for (var i = 0; i < p.Stock.Length; i++) p.Stock[i] = Range(r.ReadInt32(), 0, int.MaxValue);
                Check(p.Key.Length <= 64 && p.Name.Length <= 64);
                world.Players.Add(p);
            }
            for (var n = Range(r.ReadInt32(), 0, Size * Size); n > 0; n--)
            {
                var tile = Range(r.ReadUInt16(), 0, Size * Size - 1);
                world._amounts[tile] = (short)Range(r.ReadInt16(), 0, Rules.FullAmount(world._kinds[tile]));
                world._changed[tile] = Range(r.ReadInt32(), 0, int.MaxValue);
            }
            for (var n = Range(r.ReadInt32(), 0, Size * Size); n > 0; n--)
            {
                var b = new Building
                {
                    Id = Range(r.ReadInt32(), 1, world._nextId - 1), Owner = Range(r.ReadByte(), 0, world.Players.Count - 1),
                    Kind = (BuildingKind)Range(r.ReadByte(), 0, Rules.BuildingCount - 1), X = r.ReadByte(), Y = r.ReadByte(),
                    Work = r.ReadInt16(), Queue = Range(r.ReadByte(), 0, Rules.MaxQueue), Training = Range(r.ReadInt16(), 0, Rules.TrainTicks),
                    Advancing = Range(r.ReadInt16(), 0, Rules.AdvanceTicks), Rally = Range(r.ReadInt32(), -1, Size * Size - 1),
                };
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
                    Order = (Order)Range(r.ReadByte(), 0, (int)Order.Build), Target = r.ReadInt32(),
                    Wants = (NodeKind)Range(r.ReadByte(), 0, (int)NodeKind.Metal),
                    Carrying = (Resource)Range(r.ReadByte(), 0, 3), Amount = Range(r.ReadByte(), 0, Rules.Capacity),
                    Returning = r.ReadBoolean(), Work = r.ReadByte(),
                };
                Check(ids.Add(u.Id) && Math.Abs(u.X - u.FromX) <= 1 && Math.Abs(u.Y - u.FromY) <= 1);
                if (u.Order is Order.Move or Order.Gather) Range(u.Target, u.Order == Order.Move ? 0 : -1, Size * Size - 1);
                world.Units.Add(u);
            }
            for (var i = 0; i < world.Players.Count; i++) Check(world.CenterOf(i) is not null);
            world.Recount();
            return world;
        }
        catch (Exception e) when (e is EndOfStreamException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("O mundo salvo está incompleto.", e);
        }
    }

    private static void Check(bool valid) { if (!valid) throw new InvalidDataException("O mundo salvo não é válido."); }

    private static int Range(int value, int min, int max)
    {
        Check(value >= min && value <= max);
        return value;
    }
}
