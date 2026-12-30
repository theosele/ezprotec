using System.IO;

namespace EzProtec.Core.Rts;

public enum Miracle : byte { Harvest, Heal, Calm, Bless, Chase, Bolt, Revive, Consecrate }
public enum Doctrine : byte { Greens, Flesh, Mercy, Rest, Offering, Devotion }

/// <param name="Level">Nível da religião que o libera.</param>
/// <param name="Reach">Casas em volta do ponto clicado; -1 para os que não pedem um lugar.</param>
public sealed record MiracleSpec(string Name, string Help, int Cost, int Level, int Reach);

/// <param name="Bonus">Quanto a fé cresce a mais, em porcentagem.</param>
/// <param name="Helps">O milagre que ela barateia.</param>
public sealed record DoctrineSpec(string Name, string Help, int Bonus, Miracle Helps);

/// <summary>Números da religião. As duas listas seguem a ordem dos enums, que vai para o save: novos entram no fim.</summary>
public static class Beliefs
{
    private static readonly MiracleSpec[] Miracles =
    [
        new("Colheita", "Amadurece as plantações dali.", 25, 1, 3),
        new("Curar", "Cura as pessoas dali.", 20, 1, 3),
        new("Acalmar", "Tira a fome e a fúria das onças dali.", 20, 1, 8),
        new("Bênção", "Um dom por 3 minutos.", 30, 1, -1),
        new("Boa caçada", "Caçadores e guardas agem no dobro da velocidade por 3 minutos.", 35, 2, -1),
        new("Raio", "Fere quem estiver ali.", 40, 2, 1),
        new("Reviver", "Até 5 minutos depois da morte. Cada vez custa mais.", 100, 2, -1),
        new("Consagrar", "Um dom para sempre, que os filhos podem herdar.", 150, 3, -1),
    ];
    private static readonly DoctrineSpec[] Doctrines =
    [
        new("Só vegetais", "Ninguém come carne nem peixe.", 30, Miracle.Harvest),
        new("Só carne e peixe", "Ninguém come mais nada.", 40, Miracle.Chase),
        new("Não caçar", "Animais selvagens não podem ser caçados.", 20, Miracle.Calm),
        new("Dia de descanso", "A cada 6 minutos, 1 sem trabalho.", 25, Miracle.Heal),
        new("Oferendas", "Todos comem 50% mais.", 20, Miracle.Bless),
        new("Fé acima da razão", "Estudar leva o dobro do tempo.", 30, Miracle.Revive),
    ];

    public static MiracleSpec Of(Miracle miracle) => Miracles[(int)miracle];
    public static DoctrineSpec Of(Doctrine doctrine) => Doctrines[(int)doctrine];
    public static int MiracleCount => Miracles.Length;
    public static int DoctrineCount => Doctrines.Length;

    /// <summary>Fé ganha ao todo para chegar a cada nível, a partir do 1.</summary>
    public static readonly int[] Levels = [0, 100, 400, 1000];
    public const int LookLevel = 2, Symbols = 6, Colors = 6;
    public static readonly string[] Omens = ["Borboletas", "Brilhos", "Passarinhos", "Folhas"];
    public const int DropCost = 50, DoctrineSaving = 30, ProphetSaving = 15, ProphetBonus = 25, RevivePenalty = 50;
    /// <summary>Em passos.</summary>
    public const int BlessTicks = 1800, ChaseTicks = 1800, GraveTicks = 3000, RestCycle = 3600, RestTicks = 600;
    public const int MaxRoom = 500;

    /// <summary>Quantos fiéis cada construção atende e quanta fé ela guarda.</summary>
    public static (int Reach, int Room) Of(BuildingKind kind) => kind switch { BuildingKind.Shrine => (10, 100), BuildingKind.Temple => (30, 200), _ => (0, 0) };
}

/// <summary>A fé de um jogador.</summary>
public sealed class Religion
{
    /// <summary>A fé é contada em milésimos, para as porcentagens não se perderem nas contas com inteiros.</summary>
    internal const int Part = 1000;
    internal const int MaxEarned = 1_000_000 * Part;
    internal int Parts, Earned;
    public int Points => Parts / Part;

    /// <summary>0 antes da primeira fé. Conta o que já se ganhou: gastar não faz perder nível.</summary>
    public int Level => Earned == 0 ? 0 : Array.FindLastIndex(Beliefs.Levels, need => Earned >= need * Part) + 1;
    /// <summary>Do caminho até o próximo nível, em porcentagem.</summary>
    public int Progress => Level == 0 ? 0 : Level == Beliefs.Levels.Length ? 100 : (int)((Earned - Beliefs.Levels[Level - 1] * (long)Part) * 100 / ((Beliefs.Levels[Level] - Beliefs.Levels[Level - 1]) * (long)Part));

    public string? Name { get; internal set; }
    public int Symbol { get; internal set; }
    public int Color { get; internal set; }
    /// <summary>Como os presságios aparecem.</summary>
    public int Omen { get; internal set; }

    internal int Doctrines;
    public bool Follows(Doctrine doctrine) => (Doctrines >> (int)doctrine & 1) != 0;
    public int Count => System.Numerics.BitOperations.PopCount((uint)Doctrines);
    public int Slots => Math.Max(0, Level - 1);

    /// <summary>Quantos já reviveu.</summary>
    internal int Revived;
    /// <summary>Passos que restam da boa caçada.</summary>
    public int ChaseLeft { get; internal set; }

    // Contados a partir das construções e das pessoas; não vão para o save.
    public bool Prophet { get; internal set; }
    public int Reach { get; internal set; }
    public int Room { get; internal set; }

    public int Bonus => (Prophet ? Beliefs.ProphetBonus : 0) + Enumerable.Range(0, Beliefs.DoctrineCount).Sum(d => Follows((Doctrine)d) ? Beliefs.Of((Doctrine)d).Bonus : 0);

    public int CostOf(Miracle miracle)
    {
        var helped = Enumerable.Range(0, Beliefs.DoctrineCount).Any(d => Follows((Doctrine)d) && Beliefs.Of((Doctrine)d).Helps == miracle);
        var cost = Beliefs.Of(miracle).Cost + (miracle == Miracle.Revive ? Math.Min(6, Revived) * Beliefs.RevivePenalty : 0);
        return cost * (100 - (helped ? Beliefs.DoctrineSaving : 0) - (Prophet ? Beliefs.ProphetSaving : 0)) / 100;
    }

    /// <summary>A comida que a vila aceita, um bit por <see cref="Item"/>.</summary>
    internal int Diet { get { var diet = 0; for (var i = 0; i < Items.End(0); i++) if (Allows((Item)i)) diet |= 1 << i; return diet; } }

    /// <summary>Mantimentos, que já vêm com a vila, servem para todos.</summary>
    public bool Allows(Item food) => food == Item.Provisions || !(Follows(Doctrine.Greens) && food is (Item.Meat or Item.Fish)) && !(Follows(Doctrine.Flesh) && food is not (Item.Meat or Item.Fish));

    /// <summary>Quem está fora segue o que a vila segue.</summary>
    internal void Follow(Religion home) => (Earned, Name, Symbol, Color, Omen, Doctrines) = (home.Earned, home.Name, home.Symbol, home.Color, home.Omen, home.Doctrines);

    internal void Write(BinaryWriter w)
    {
        w.Write(Parts); w.Write(Earned); w.Write(Name ?? ""); w.Write((byte)Symbol); w.Write((byte)Color); w.Write((byte)Omen); w.Write((byte)Doctrines); w.Write(Revived); w.Write((short)ChaseLeft);
    }

    internal void Read(BinaryReader r)
    {
        (Parts, Earned) = (World.Range(r.ReadInt32(), 0, Beliefs.MaxRoom * Part), World.Range(r.ReadInt32(), 0, MaxEarned));
        (Name, Symbol, Color, Omen) = (World.ReadName(r), World.Range(r.ReadByte(), 0, Beliefs.Symbols - 1), World.Range(r.ReadByte(), 0, Beliefs.Colors - 1), World.Range(r.ReadByte(), 0, Beliefs.Omens.Length - 1));
        (Doctrines, Revived, ChaseLeft) = (World.Range(r.ReadByte(), 0, (1 << Beliefs.DoctrineCount) - 1), World.Range(r.ReadInt32(), 0, int.MaxValue), World.Range(r.ReadInt16(), 0, Beliefs.ChaseTicks));
        World.Check(Count <= Slots && !(Follows(Doctrine.Greens) && Follows(Doctrine.Flesh)));
    }
}

/// <summary>Quem morreu e ainda pode voltar.</summary>
public sealed class Grave
{
    public int Id { get; init; }
    public int Owner { get; init; }
    public int Left { get; internal set; }
    public Traveler Person { get; init; } = null!;
    public string Name => EzProtec.Core.Rts.Person.From(Person.Face, Person.Name).Name;
}

/// <summary>Fé: cresce sozinha com fiéis e construções, e paga os milagres.</summary>
public sealed partial class World
{
    public List<Grave> Graves { get; } = [];
    /// <summary>Milagres de agora há pouco, só para a tela mostrar; não vão para o save.</summary>
    public List<(Miracle Kind, int X, int Y, int When, int Owner)> Signs { get; } = [];
    public const int SignTicks = 25;

    // ---------- Ganhar ----------

    /// <summary>Uma vez por segundo.</summary>
    private void Worship()
    {
        for (var i = 0; i < Players.Count; i++)
        {
            var (p, faith) = (Players[i], Players[i].Faith);
            faith.ChaseLeft = Math.Max(0, faith.ChaseLeft - Rules.TicksPerSecond);
            if (faith.Follows(Doctrine.Rest) && Clock % Beliefs.RestCycle - (Beliefs.RestCycle - Beliefs.RestTicks) is >= 0 and < Rules.TicksPerSecond) StopWork(i);
            if (faith.Reach == 0 || CenterOf(i) is null) continue;
            var gain = Math.Min(GainOf(i), faith.Room * Religion.Part - faith.Parts);
            if (gain <= 0) continue;
            var level = faith.Level;
            faith.Parts += gain;
            faith.Earned = Math.Min(Religion.MaxEarned, faith.Earned + gain);
            if (level > 0 && faith.Level > level) Notices.Add(new(i, $"Sua religião chegou ao nível {faith.Level}.", NewsKind.Faith, -1));
        }
        foreach (var u in Units) if (u.BlessLeft > 0 && (u.BlessLeft = Math.Max(0, u.BlessLeft - Rules.TicksPerSecond)) == 0) u.Blessing = Gift.None;
        foreach (var g in Graves) g.Left -= Rules.TicksPerSecond;
        Graves.RemoveAll(g => g.Left <= 0);
        Signs.RemoveAll(s => Time - s.When > SignTicks);
    }

    /// <summary>Milésimos de fé por segundo.</summary>
    private int GainOf(int player) => CenterOf(player) is null ? 0 : Math.Min(Players[player].Faith.Reach, Units.Count(u => u.Owner == player && !u.Child)) * 10 * (100 + Players[player].Faith.Bonus) / (Players[player].Starving ? 200 : 100) * (IsNight ? 3 : 2) / 2;
    /// <summary>Quanta fé a vila junta em um minuto.</summary>
    public int FaithPerMinute(int player) => GainOf(player) * 60 / Religion.Part;

    public bool Resting(int player) => Players[player].Faith.Follows(Doctrine.Rest) && Clock % Beliefs.RestCycle >= Beliefs.RestCycle - Beliefs.RestTicks;

    private void StopWork(int player)
    {
        foreach (var u in Units)
        {
            if (u.Owner != player || u.Job == Duty.Guard || u.Boat != 0 || u.Order == Order.Capture || DutyOf(u) is null or Duty.Guard) continue;
            Give(u, Order.Idle, -1);
            (u.Wants, u.Auto, u.NextLook) = (NodeKind.None, false, 0);
        }
        Notices.Add((player, "Dia de descanso."));
    }

    /// <summary>Pessoas da vila em perigo, antes do aviso: na mira de alguém de outra vila ou de uma fera, saqueador ou maluco. Só quem tem fé vê; com profeta, vê as feras de mais longe.</summary>
    public IEnumerable<Unit> Omens(int player)
    {
        var faith = Players[player].Faith;
        if (faith.Level == 0) yield break;
        HashSet<int> seen = [];
        foreach (var a in Animals)
            if (a is { Fierce: true, Dead: false, Prey: not 0 } && Units.Find(u => u.Id == a.Prey) is { } u && u.Owner == player && PathFinder.Distance(u.X - a.X, u.Y - a.Y) < (faith.Prophet ? 800 : 400) && seen.Add(u.Id)) yield return u;
        // De outra vila, basta terem escolhido o alvo, por mais longe que estejam.
        foreach (var foe in Units)
            if (foe.Order == Order.Attack && foe.Owner != player && Units.Find(u => u.Id == foe.Target) is { } u && u.Owner == player && seen.Add(u.Id)) yield return u;
    }

    // ---------- Milagres ----------

    /// <returns>Null se pode ser feito agora; senão, o que falta.</returns>
    public string? WhyNotCast(int player, Miracle miracle)
    {
        var faith = Players[player].Faith;
        if (CenterOf(player) is null) return "Só na sua vila.";
        if (faith.Level == 0) return "Precisa de um santuário.";
        if (faith.Level < Beliefs.Of(miracle).Level) return $"Religião nível {Beliefs.Of(miracle).Level}.";
        if (faith.Points < faith.CostOf(miracle)) return "Falta fé.";
        return miracle == Miracle.Revive && !Graves.Exists(g => g.Owner == player) ? "Ninguém para reviver." : null;
    }

    /// <param name="choice">O <see cref="Gift"/> da bênção ou o id de quem volta.</param>
    private string? Cast(int player, Miracle miracle, List<Unit> units, int x, int y, int choice)
    {
        if (WhyNotCast(player, miracle) is { } missing) return missing;
        var faith = Players[player].Faith;
        var cost = faith.CostOf(miracle);
        var reach = Beliefs.Of(miracle).Reach;
        bool Near(int ox, int oy) => Math.Max(Math.Abs(ox - x), Math.Abs(oy - y)) <= reach;
        switch (miracle)
        {
            case Miracle.Harvest:
                var ripened = 0;
                for (var ty = Math.Max(0, y - reach); ty <= Math.Min(Size - 1, y + reach); ty++)
                    for (var tx = Math.Max(0, x - reach); tx <= Math.Min(Size - 1, x + reach); tx++)
                        if (_crops.TryGetValue(At(tx, ty), out var ripe) && ripe > Time && ZoneOwnerAt(tx, ty) == player) { _crops[At(tx, ty)] = Time; ripened++; }
                if (ripened == 0) return "Nada crescendo aí.";
                break;
            case Miracle.Heal:
                var hurt = Units.FindAll(u => u.Owner == player && (u.Health < Unit.MaxHealth || u.Bleed > 0) && Near(u.X, u.Y));
                if (hurt.Count == 0) return "Ninguém ferido aí.";
                foreach (var u in hurt) (u.Health, u.Bleed) = (Unit.MaxHealth, 0);
                break;
            case Miracle.Calm:
                var wild = Animals.FindAll(a => a is { Kind: AnimalKind.Jaguar, Dead: false } && Near(a.X, a.Y));
                if (wild.Count == 0) return "Nenhuma onça aí.";
                foreach (var a in wild) { Feed(a); a.FleeUntil = a.Rage = 0; }
                break;
            case Miracle.Bless or Miracle.Consecrate:
                if (units.Count != 1) return "Escolha uma pessoa.";
                if (choice is < 1 or > (int)Gift.Genius) return "Comando inválido.";
                var (chosen, gift) = (units[0], (Gift)choice);
                if (miracle == Miracle.Consecrate)
                {
                    if (chosen.Gift != Gift.None) return "Já tem um dom.";
                    chosen.Gift = gift;
                }
                else
                {
                    if (chosen.Has(gift)) return "Já tem esse dom.";
                    (chosen.Blessing, chosen.BlessLeft) = (gift, Beliefs.BlessTicks);
                }
                (x, y) = (chosen.X, chosen.Y);
                break;
            case Miracle.Chase:
                if (faith.ChaseLeft > 0) return "Já está valendo.";
                faith.ChaseLeft = Beliefs.ChaseTicks;
                (x, y) = (Players[player].SpotX, Players[player].SpotY);
                break;
            case Miracle.Bolt:
                Thunder(player, x, y, reach);
                break;
            case Miracle.Revive:
                if (Graves.Find(g => g.Id == choice && g.Owner == player) is not { } grave) return "Ninguém para reviver.";
                var p = Players[player];
                if (p.Units + QueueOf(player) >= p.Room) return "Falta moradia.";
                var back = Unpack(grave.Person, player, FreeNear(p.SpotX, p.SpotY + 1, 0));
                (back.Health, back.Hunger) = (Unit.MaxHealth, 0);
                Graves.Remove(grave);
                faith.Revived++;
                Recount();
                (x, y) = (back.X, back.Y);
                Notices.Add(new(player, $"{grave.Name} voltou à vida.", NewsKind.Good, back.Tile));
                break;
        }
        faith.Parts -= cost * Religion.Part;
        Signs.Add((miracle, x, y, Time, player));
        return null;
    }

    /// <summary>Onde cai, mata quase tudo; ao lado, só fere. As pessoas sempre escapam vivas.</summary>
    private void Thunder(int player, int x, int y, int reach)
    {
        foreach (var a in Animals)
        {
            if (a.Dead || Math.Max(Math.Abs(a.X - x), Math.Abs(a.Y - y)) is var d && d > reach) continue;
            a.Health = Math.Max(0, a.Health - (d == 0 ? 36 : 12));
            if (!a.Fierce) { if (a.Dead) Fell(a, player); else Scare(a, At(x, y)); }
            else if (a.Dead) { (a.Prey, a.Task, a.NextMove) = (0, AnimalTask.None, Time + 600); Notices.Add((player, a.Human ? $"O raio derrubou: {a.Spec.Name.ToLowerInvariant()}." : "O raio matou uma onça.")); }
            else { Retreat(a, a.Tile); Scare(a, At(x, y)); }
        }
        foreach (var u in Units) if (!u.Inside && Math.Max(Math.Abs(u.X - x), Math.Abs(u.Y - y)) <= reach) u.Health = Math.Max(1, u.Health - 5);
        if (NodeAt(x, y) == NodeKind.Tree) Empty(x, y);
    }

    private void Bury(Unit u) => Graves.Add(new Grave { Id = _nextId++, Owner = u.Owner, Left = Beliefs.GraveTicks, Person = Pack(u) });

    // ---------- Religião ----------

    /// <returns>Null se dá para adotar ou largar; senão, o motivo.</returns>
    public string? WhyNotDoctrine(int player, Doctrine doctrine)
    {
        var faith = Players[player].Faith;
        if (CenterOf(player) is null) return "Só na sua vila.";
        if (faith.Follows(doctrine)) return faith.Points < Beliefs.DropCost ? "Falta fé." : null;
        if (faith.Level < Beliefs.LookLevel) return $"Religião nível {Beliefs.LookLevel}.";
        if (doctrine == Doctrine.Greens && faith.Follows(Doctrine.Flesh) || doctrine == Doctrine.Flesh && faith.Follows(Doctrine.Greens)) return "Contraria outra doutrina.";
        return faith.Count < faith.Slots ? null : faith.Level < Beliefs.Levels.Length ? $"Religião nível {faith.Level + 1}." : "Limite de doutrinas.";
    }

    private string? SetDoctrine(int player, Doctrine doctrine, bool follow)
    {
        var faith = Players[player].Faith;
        if (faith.Follows(doctrine) == follow) return null;
        if (WhyNotDoctrine(player, doctrine) is { } reason) return reason;
        faith.Doctrines ^= 1 << (int)doctrine;
        if (!follow) faith.Parts -= Beliefs.DropCost * Religion.Part;
        else if (doctrine == Doctrine.Mercy)
            foreach (var a in Animals) if (a is { Owner: < 0, Dead: false, Task: AnimalTask.Hunt } && a.MarkedBy == player) a.Task = AnimalTask.None;
        return null;
    }

    private string? SetLook(int player, string? text, int symbol, int color, int omen)
    {
        var faith = Players[player].Faith;
        if (faith.Level < Beliefs.LookLevel) return $"Religião nível {Beliefs.LookLevel}.";
        if (symbol is < 0 or >= Beliefs.Symbols || color is < 0 or >= Beliefs.Colors || omen < 0 || omen >= Beliefs.Omens.Length) return "Comando inválido.";
        if (text is not null)
        {
            if (CleanName(text) is not { } name) return $"Até {Rules.MaxName} letras.";
            faith.Name = name;
        }
        (faith.Symbol, faith.Color, faith.Omen) = (symbol, color, omen);
        return null;
    }

    private string? Anoint(int player, List<Unit> units, bool on)
    {
        if (Players[player].Faith.Level < Beliefs.LookLevel) return $"Religião nível {Beliefs.LookLevel}.";
        if (CenterOf(player) is null) return "Só na sua vila.";
        if (units.Count != 1) return "Escolha uma pessoa.";
        if (units[0].Child) return "Precisa ser um adulto.";
        foreach (var u in Units) if (u.Owner == player) u.Prophet = on && u == units[0];
        Recount();
        return null;
    }
}
