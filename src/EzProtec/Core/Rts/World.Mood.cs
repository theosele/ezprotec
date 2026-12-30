namespace EzProtec.Core.Rts;

/// <summary>Satisfação: uma só para a vila toda, de 0 a 100. Anda devagar até o que comida, moradia, diversão, fé e rei permitem.</summary>
public static class Moods
{
    public const int Start = 70, Great = 80, Low = 35, Strike = 15, CheckEvery = 100, Pace = 2, GriefTicks = 3000;
    public static string NameOf(int mood) => mood >= Great ? "Ótima" : mood >= 55 ? "Boa" : mood >= Low ? "Razoável" : mood >= Strike ? "Ruim" : "Péssima";
}

public sealed partial class World
{
    /// <summary>De onde vem a satisfação, para mostrar ao jogador. A soma, limitada de 0 a 100, é para onde ela caminha.</summary>
    public List<(string Name, int Value)> MoodOf(int player)
    {
        var p = Players[player];
        var mine = Buildings.FindAll(b => b.Owner == player && b.Done);
        List<(string Name, int Value)> parts = [("Vila", 50), p.Starving ? ("Fome", -40) : ("Comida", 15), p.Units > p.Room ? ("Falta moradia", -25) : ("Moradia", 10)];
        if (p.Units > 8) parts.Add(("Vila maior quer mais", -Math.Min(20, p.Units - 8)));
        if (mine.Exists(b => b.Kind == BuildingKind.Hall)) parts.Add(p.Amused ? ("Festas", 15) : ("Festas sem comida", 0));
        if (mine.Exists(b => b.Kind == BuildingKind.Temple)) parts.Add(("Templo", 10));
        else if (mine.Exists(b => b.Kind == BuildingKind.Shrine)) parts.Add(("Santuário", 5));
        if (Units.Find(u => u.Owner == player && u.Ruler) is { } ruler) parts.Add((PersonOf(ruler).Woman ? "Rainha" : "Rei", 10));
        if (p.Grief > 0) parts.Add(("Luto sem herdeiro", -15));
        return parts;
    }

    /// <summary>Quanto o ânimo muda o ritmo do trabalho, em porcentagem.</summary>
    private int Zeal(Player p) => p.Mood >= Moods.Great ? 110 : p.Mood >= Moods.Low ? 100 : p.Mood >= Moods.Strike ? 75 : 50;

    /// <summary>No fundo do poço, só se trabalha pela comida e por ordem direta.</summary>
    private bool OnStrike(int player, Duty duty) => Players[player].Mood < Moods.Strike && duty is (Duty.Build or Duty.Study or Duty.Mine or Duty.Chop);

    private void CheckMoods()
    {
        for (var i = 0; i < Players.Count; i++)
        {
            var p = Players[i];
            if (CenterOf(i) is null || p.Units == 0) continue;
            p.Grief = Math.Max(0, p.Grief - Moods.CheckEvery);
            // As festas só usam o que sobra da comida.
            var feast = (p.Units + 9) / 10;
            p.Amused = Buildings.Exists(b => b.Owner == i && b is { Done: true, Kind: BuildingKind.Hall }) && p.Stock[(int)Resource.Food] >= p.Units * 5 + feast;
            if (p.Amused) p.Stock[(int)Resource.Food] -= feast;
            var before = p.Mood;
            p.Mood += Math.Clamp(Math.Clamp(MoodOf(i).Sum(part => part.Value), 0, 100) - p.Mood, -Moods.Pace, Moods.Pace);
            if (before >= Moods.Low && p.Mood < Moods.Low) Notices.Add(new(i, "A vila está insatisfeita e trabalha mais devagar.", NewsKind.Bad));
            else if (before >= Moods.Strike && p.Mood < Moods.Strike) Notices.Add(new(i, "A vila parou de trabalhar: só cuida da comida.", NewsKind.Bad));
            else if (before < Moods.Low && p.Mood >= Moods.Low) Notices.Add(new(i, "A vila voltou a trabalhar no ritmo normal.", NewsKind.Good));
        }
    }

    // ---------- Rei ----------

    private string? Crown(int player, List<Unit> units, bool on)
    {
        if (CenterOf(player) is null) return "Só na sua vila.";
        if (units.Count != 1) return "Escolha uma pessoa.";
        if (units[0].Child) return "Precisa ser um adulto.";
        foreach (var u in Units) if (u.Owner == player) u.Ruler = on && u == units[0];
        return null;
    }

    /// <summary>Morreu quem governava: herda o filho mais velho. Sem filhos, a vila fica de luto e o jogador escolhe outro.</summary>
    private void PassCrown(Unit dead)
    {
        if (!dead.Ruler) return;
        // Longe da vila, quem herda está lá: o Planet leva a notícia.
        if (CenterOf(dead.Owner) is null) Fallen.Add((Players[dead.Owner].Key, dead.Face, PersonOf(dead).Name)); else PassCrown(dead.Owner, dead.Face, PersonOf(dead).Name, dead);
    }

    internal List<(string Key, uint Face, string Name)> Fallen { get; } = [];

    /// <summary>Coroa um filho que está em outra região ou viajando e diz o nome dele. É o Planet que sabe procurar.</summary>
    internal Func<string, uint, string?>? CrownAway { get; set; }

    internal void PassCrown(int player, uint face, string name, Unit? dead = null)
    {
        if (Units.Exists(u => u != dead && u.Owner == player && u.Ruler)) return; // já escolheram outro
        // Os adultos têm crescimento zero; entre eles, o de id menor chegou antes.
        var heir = Units.Where(u => u != dead && u.Owner == player && (u.Mother == face || u.Father == face)).MinBy(u => (u.Growth, u.Id));
        if (heir is not null)
        {
            heir.Ruler = true;
            Notices.Add(new(player, $"{name} morreu. {PersonOf(heir).Name} herdou a coroa.", NewsKind.Passing, heir.Tile));
            return;
        }
        if (CrownAway?.Invoke(Players[player].Key, face) is { } away)
        {
            Notices.Add(new(player, $"{name} morreu. {away} herdou a coroa e está em expedição.", NewsKind.Passing, dead?.Tile ?? -1));
            return;
        }
        Players[player].Grief = Moods.GriefTicks;
        Notices.Add(new(player, $"{name} morreu sem herdeiros. Escolha quem vai governar.", NewsKind.Bad, dead?.Tile ?? -1));
    }
}
