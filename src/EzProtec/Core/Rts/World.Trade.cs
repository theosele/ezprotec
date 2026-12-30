namespace EzProtec.Core.Rts;

/// <summary>Uma troca proposta a outro jogador que está na mesma região: primeiro os recursos, depois os animais por espécie.</summary>
public sealed class Offer
{
    public const int Most = 1_000_000, Ticks = 1200;
    /// <summary>Cinco recursos e os animais que se criam.</summary>
    public static int Goods => 5 + AnimalSpec.Tame;

    public int Id { get; init; }
    public int From { get; init; }
    public int To { get; init; }
    public int Until { get; init; }
    /// <summary>O que quem propôs entrega e o que pede.</summary>
    public int[] Give { get; } = new int[Goods];
    public int[] Want { get; } = new int[Goods];

    /// <summary>"20 madeira, 1 vaca", ou "nada".</summary>
    public static string Name(int[] goods) => string.Join(", ", goods.Select((n, i) => (n, i)).Where(g => g.n > 0).Select(g => g.i < 5 ? $"{g.n} {Rules.ResourceNames[g.i].ToLowerInvariant()}"
        : $"{g.n} {(g.n == 1 ? AnimalSpec.Of((AnimalKind)(g.i - 5)).Name.ToLowerInvariant() : AnimalSpec.Of((AnimalKind)(g.i - 5)).Plural)}")) is { Length: > 0 } text ? text : "nada";
}

/// <summary>Trocas: é preciso que os dois tenham gente na mesma região. O que se troca sai do que cada um tem ali.</summary>
public sealed partial class World
{
    public List<Offer> Offers { get; } = [];

    /// <summary>Quanto o jogador pode trocar de cada coisa nesta região.</summary>
    public int[] GoodsOf(int player)
    {
        var goods = new int[Offer.Goods];
        for (var i = 0; i < 5; i++) goods[i] = Players[player].Stock[i];
        foreach (var a in Animals) if (a.Owner == player && a is { Dead: false, LedBy: 0 } && (int)a.Kind < AnimalSpec.Tame) goods[5 + (int)a.Kind]++;
        return goods;
    }

    /// <returns>Null se os dois podem trocar aqui; senão, o motivo.</returns>
    public string? WhyNotTrade(int player, int other)
    {
        if (player == other || (uint)other >= Players.Count) return "Escolha outra vila.";
        if (Absent?.Invoke(Players[other].Key) == true) return $"{Players[other].Name} está fora do jogo.";
        if (HomeOf(player) is null || HomeOf(other) is null || !Units.Exists(u => u.Owner == player)) return "É preciso ter gente aqui.";
        return AtWar(player, other) ? "Vocês estão em guerra." : null;
    }

    private bool Has(int player, int[] goods) { var have = GoodsOf(player); for (var i = 0; i < goods.Length; i++) if (goods[i] > have[i]) return false; return true; }

    private string? Propose(int player, int other, int[]? goods)
    {
        if (WhyNotTrade(player, other) is { } reason) return reason;
        if (goods is null || goods.Length != 2 * Offer.Goods || goods.Any(n => n is < 0 or > Offer.Most) || goods.All(n => n == 0)) return "Escolha o que trocar.";
        var offer = new Offer { Id = _nextId++, From = player, To = other, Until = Time + Offer.Ticks };
        Array.Copy(goods, offer.Give, Offer.Goods);
        Array.Copy(goods, Offer.Goods, offer.Want, 0, Offer.Goods);
        if (!Has(player, offer.Give)) return "Você não tem tudo isso aqui.";
        Offers.RemoveAll(o => o.From == player && o.To == other);
        Offers.Add(offer);
        Notices.Add((other, $"{Players[player].Name} propõe uma troca."));
        return null;
    }

    private string? Answer(int player, int id, bool accept)
    {
        if (Offers.Find(o => o.Id == id && (o.To == player || o.From == player && !accept)) is not { } offer) return "Essa proposta não vale mais.";
        var other = offer.From == player ? offer.To : offer.From;
        if (!accept)
        {
            Offers.Remove(offer);
            if (offer.To == player) Notices.Add((other, $"{Players[player].Name} recusou a troca."));
            return null;
        }
        if (WhyNotTrade(player, other) is { } reason) return reason;
        if (!Has(player, offer.Want)) return "Você não tem o que foi pedido.";
        if (!Has(other, offer.Give)) { Offers.Remove(offer); return $"{Players[other].Name} não tem mais o que ofereceu."; }
        Offers.Remove(offer);
        // Os dois lados saem antes de chegar, para o mesmo animal não ir e voltar.
        var (fromThem, fromMe) = (Hand(other, player, offer.Give), Hand(player, other, offer.Want));
        Unload(player, fromThem);
        Unload(other, fromMe);
        Notices.Add(new(other, $"{Players[player].Name} aceitou a troca: chegou {Offer.Name(offer.Want)}.", NewsKind.Good, HomeOf(other)!.Y * Size + HomeOf(other)!.X));
        Notices.Add((player, $"Troca feita: chegou {Offer.Name(offer.Give)}."));
        return null;
    }

    private List<AnimalKind> Hand(int from, int to, int[] goods)
    {
        for (var i = 0; i < 5; i++) Players[from].Stock.Take(i, goods[i], Players[to].Stock);
        List<AnimalKind> herd = [];
        for (var k = 0; k < AnimalSpec.Tame; k++)
            foreach (var a in Animals.Where(a => a.Owner == from && a is { Dead: false, LedBy: 0 } && (int)a.Kind == k).OrderBy(a => a.Adult ? 0 : 1).ThenBy(a => a.Id).Take(goods[5 + k]).ToArray()) { herd.Add(a.Kind); Animals.Remove(a); }
        return herd;
    }

    private void CheckOffers()
    {
        foreach (var b in Buildings) if (b.Claim > 0 && Time - b.ClaimedAt > 20) b.Claim = Math.Max(0, b.Claim - 20);
        if (Offers.Count > 0) Offers.RemoveAll(o => Time >= o.Until || WhyNotTrade(o.From, o.To) is not null);
    }
}
