using System.Security.Cryptography;

namespace EzProtec.Core.Uno;

public enum UnoColor : byte { Red, Yellow, Green, Blue, None }

/// <summary>De 0 a 9 são os números.</summary>
public enum UnoKind : byte { Skip = 10, Reverse, DrawTwo, Wild, WildFour }

public readonly record struct UnoCard(UnoColor Color, UnoKind Kind)
{
    public bool IsWild => Kind is UnoKind.Wild or UnoKind.WildFour;
    /// <summary>Como a carta vai na rede.</summary>
    public int Code => (int)Color * 16 + (int)Kind;
    public static UnoCard FromCode(int code) => new((UnoColor)(code / 16), (UnoKind)(code % 16));
    public static bool IsCode(int code) => code >= 0 && FromCode(code) is var card && card.Kind <= UnoKind.WildFour
        && (card.IsWild ? card.Color == UnoColor.None : card.Color < UnoColor.None);

    /// <param name="color">A cor que vale na mesa: a da carta ou a escolhida no coringa.</param>
    public bool Fits(UnoCard top, UnoColor color) => IsWild || Color == color || Kind == top.Kind;
}

/// <summary>
/// Regras do UNO clássico, sem interface nem rede. Só existe em quem criou a partida; os outros recebem um <see cref="UnoView"/>.
/// Não se acumula +2 nem +4, e o +4 pode ser jogado sempre. Quem compra uma carta que serve pode jogá-la ou passar.
/// </summary>
public sealed class UnoGame
{
    public const int HandSize = 7, MaxPlayers = 10;

    private sealed class Seat(string id)
    {
        public readonly string Id = id;
        public readonly List<UnoCard> Hand = [];
        public bool Called;
    }

    private readonly Random? _random;
    private readonly List<Seat> _seats;
    private List<UnoCard> _pile; // compra-se do fim
    private readonly List<UnoCard> _used = [];
    private int _turn;

    public UnoCard Top => _used[^1];
    public UnoColor Color { get; private set; }
    /// <summary>1 ou -1, na ordem dos jogadores.</summary>
    public int Way { get; private set; } = 1;
    public string Current => _seats[_turn].Id;
    /// <summary>A carta que o jogador da vez acabou de comprar e ainda pode jogar.</summary>
    public UnoCard? Drawn { get; private set; }
    /// <summary>Quem ficou com uma carta sem avisar; vale até a próxima jogada.</summary>
    public string? Exposed { get; private set; }
    public string? Winner { get; private set; }
    public int PileCount => _pile.Count;
    /// <summary>Muda a cada jogada: um pedido feito sobre uma mesa que já mudou não vale.</summary>
    public int Move { get; private set; } = 1;
    /// <summary>A última coisa que aconteceu e com quem.</summary>
    public (string Who, string What) News { get; private set; } = ("", "");
    public IReadOnlyList<string> Players => [.. _seats.Select(s => s.Id)];

    public UnoGame(IEnumerable<string> players, Random? random = null)
    {
        _random = random;
        _seats = [.. players.Select(p => new Seat(p))];
        if (_seats.Count is < 2 or > MaxPlayers) throw new ArgumentException("Número de jogadores inválido.");
        _pile = Deck();
        Shuffle();
        foreach (var seat in _seats) for (var i = 0; i < HandSize; i++) Give(seat);
        // A partida começa sempre por um número.
        var first = _pile.FindLastIndex(c => c.Kind < UnoKind.Skip);
        _used.Add(_pile[first]);
        _pile.RemoveAt(first);
        Color = Top.Color;
        _turn = _random?.Next(_seats.Count) ?? RandomNumberGenerator.GetInt32(_seats.Count);
    }

    /// <summary>Mesa montada à mão, para os testes. A vez é do primeiro.</summary>
    internal UnoGame((string Id, UnoCard[] Hand)[] seats, UnoCard top, UnoCard[] pile)
    {
        _random = new Random(1);
        _seats = [.. seats.Select(s => { var seat = new Seat(s.Id); seat.Hand.AddRange(s.Hand); return seat; })];
        _pile = [.. pile];
        _used.Add(top);
        Color = top.Color;
    }

    /// <summary>As 108 cartas: por cor, um 0 e dois de cada um dos outros; quatro coringas de cada tipo.</summary>
    public static List<UnoCard> Deck()
    {
        var deck = new List<UnoCard>(108);
        for (var color = UnoColor.Red; color < UnoColor.None; color++)
            for (var kind = 0; kind <= (int)UnoKind.DrawTwo; kind++)
                for (var copy = kind == 0 ? 1 : 0; copy < 2; copy++) deck.Add(new UnoCard(color, (UnoKind)kind));
        for (var i = 0; i < 4; i++) deck.AddRange([new(UnoColor.None, UnoKind.Wild), new(UnoColor.None, UnoKind.WildFour)]);
        return deck;
    }

    public UnoCard[] HandOf(string id) => Find(id) is { } seat ? [.. seat.Hand] : [];
    public int CountOf(string id) => Find(id)?.Hand.Count ?? 0;
    public bool HasCalled(string id) => Find(id) is { Called: true, Hand.Count: 1 };

    private Seat? Find(string id) => _seats.Find(s => s.Id == id);
    private bool IsTurnOf(string id) => Winner is null && Current == id;

    // ---------- Jogadas: retornam false, sem mudar nada, se não valem ----------

    /// <param name="color">A cor escolhida, só nos coringas.</param>
    public bool Play(string id, UnoCard card, UnoColor color = UnoColor.None)
    {
        if (!IsTurnOf(id) || Drawn is { } drawn && card != drawn || !card.Fits(Top, Color)) return false;
        if (card.IsWild && color >= UnoColor.None) return false;
        var seat = _seats[_turn];
        if (!seat.Hand.Remove(card)) return false;

        _used.Add(card);
        Color = card.IsWild ? color : card.Color;
        News = (id, "");
        Exposed = seat.Hand.Count == 1 && !seat.Called ? id : null;
        if (seat.Hand.Count == 0)
        {
            Winner = id;
            Move++;
            return true;
        }
        var skip = card.Kind is UnoKind.Skip or UnoKind.DrawTwo or UnoKind.WildFour;
        if (card.Kind == UnoKind.Reverse)
        {
            Way = -Way;
            News = (id, "inverteu");
            skip = _seats.Count == 2;
        }
        if (skip)
        {
            var next = _seats[After(1)];
            var count = card.Kind switch { UnoKind.DrawTwo => 2, UnoKind.WildFour => 4, _ => 0 };
            for (var i = 0; i < count; i++) Give(next);
            News = (next.Id, count > 0 ? $"comprou {count}" : "perdeu a vez");
        }
        Advance(skip ? 2 : 1);
        return true;
    }

    /// <summary>Compra uma carta. Se ela não servir, a vez já passa.</summary>
    public bool Draw(string id)
    {
        if (!IsTurnOf(id) || Drawn is not null) return false;
        Exposed = null;
        var card = Give(_seats[_turn]);
        News = (id, card is null ? "passou" : "comprou 1");
        if (card is { } got && got.Fits(Top, Color)) { Drawn = got; Move++; }
        else Advance(1);
        return true;
    }

    /// <summary>Fica com a carta que comprou.</summary>
    public bool Pass(string id)
    {
        if (!IsTurnOf(id) || Drawn is null) return false;
        Advance(1);
        return true;
    }

    /// <summary>Quem demorou demais compra e passa.</summary>
    public void TimeOut()
    {
        if (Winner is not null) return;
        var id = Current;
        if (Drawn is null) Draw(id);
        if (Drawn is not null) Pass(id);
        News = (id, "demorou");
    }

    /// <summary>Avisa UNO: na própria vez, antes de jogar a penúltima carta, ou logo depois de ficar com uma.</summary>
    public bool CallUno(string id)
    {
        if (Winner is not null || Find(id) is not { Called: false } seat) return false;
        if (seat.Hand.Count != 1 && !(seat.Hand.Count == 2 && Current == id)) return false;
        seat.Called = true;
        if (Exposed == id) Exposed = null;
        News = (id, "disse UNO!");
        return true;
    }

    /// <summary>Pega quem ficou com uma carta e não avisou: compra duas.</summary>
    public bool Catch(string id, string target)
    {
        if (Winner is not null || Exposed != target || id == target || Find(id) is null) return false;
        var seat = Find(target)!;
        Give(seat);
        Give(seat);
        Exposed = null;
        News = (target, "não disse UNO: comprou 2");
        return true;
    }

    /// <summary>Tira alguém no meio da partida; as cartas voltam para o monte. Se sobrar um, ele vence.</summary>
    public void Remove(string id)
    {
        var at = _seats.FindIndex(s => s.Id == id);
        if (at < 0 || Winner is not null) return;
        _pile.AddRange(_seats[at].Hand);
        _seats.RemoveAt(at);
        Shuffle();
        if (Exposed == id) Exposed = null;
        if (at < _turn) _turn--;
        else if (at == _turn)
        {
            Drawn = null;
            _turn = (Way == 1 ? at : at - 1 + _seats.Count) % _seats.Count;
        }
        Move++;
        News = (id, "saiu");
        if (_seats.Count == 1) Winner = _seats[0].Id;
    }

    // ---------- Apoio ----------

    private int After(int steps) => ((_turn + Way * steps) % _seats.Count + _seats.Count) % _seats.Count;

    private void Advance(int steps)
    {
        if (_seats[_turn].Hand.Count > 1) _seats[_turn].Called = false; // avisou, mas não jogou
        _turn = After(steps);
        Drawn = null;
        Move++;
    }

    private UnoCard? Give(Seat seat)
    {
        if (_pile.Count == 0 && _used.Count > 1)
        {
            _pile = _used[..^1];
            _used.RemoveRange(0, _used.Count - 1);
            Shuffle();
        }
        if (_pile.Count == 0) return null; // está tudo nas mãos
        var card = _pile[^1];
        _pile.RemoveAt(_pile.Count - 1);
        seat.Hand.Add(card);
        seat.Called = false;
        return card;
    }

    private void Shuffle()
    {
        var cards = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_pile);
        if (_random is { } random) random.Shuffle(cards);
        else RandomNumberGenerator.Shuffle(cards);
    }
}
