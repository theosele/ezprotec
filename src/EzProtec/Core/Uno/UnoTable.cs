namespace EzProtec.Core.Uno;

public enum UnoPhase { Waiting, Playing, Finished, Closed }

/// <param name="Said">Está com uma carta e avisou.</param>
/// <param name="Away">A conexão caiu; espera-se um pouco antes de tirar da partida.</param>
public sealed record UnoPerson(string Id, string Name, int Cards = 0, bool Said = false, bool Away = false);

/// <summary>O que uma pessoa pode ver da partida: a própria mão e, dos outros, só quantas cartas têm.</summary>
/// <param name="Number">Aumenta a cada envio; um mais antigo é ignorado.</param>
/// <param name="Hand">Códigos das cartas de quem recebe.</param>
/// <param name="Drawn">Código da carta recém-comprada que ainda se pode jogar, ou -1.</param>
/// <param name="Seconds">Quanto falta para a vez passar sozinha.</param>
public sealed record UnoView(long Number, UnoPhase Phase, UnoPerson[] People, string Winner = "", string WinnerName = "", int[]? Hand = null, int Top = 0,
    UnoColor Color = UnoColor.None, int Way = 1, string Turn = "", int Drawn = -1, string Exposed = "", int Pile = 0, int Move = 0, int Seconds = 0,
    string NewsWho = "", string News = "")
{
    public bool Has(string id) => Array.Exists(People, p => p.Id == id);

    /// <summary>O pacote vem de outro computador: confere antes de usar.</summary>
    internal bool IsValid => Enum.IsDefined(Phase) && People is { Length: <= UnoGame.MaxPlayers } && Array.TrueForAll(People, p => p is { Id.Length: 64, Name: not null, Cards: >= 0 })
        && Winner is not null && WinnerName is not null && Turn is not null && Exposed is not null && NewsWho is not null && News is { Length: <= 60 }
        && Hand is null or { Length: <= 108 } && (Hand is null || Array.TrueForAll(Hand, UnoCard.IsCode) && UnoCard.IsCode(Top) && Color < UnoColor.None);
}

/// <summary>Pedido de um jogador. <paramref name="Seen"/> é o <see cref="UnoView.Move"/> da mesa que ele via.</summary>
public sealed record UnoMove(int Seen = 0, int Card = 0, UnoColor Color = UnoColor.None, string Target = "");

/// <summary>
/// A mesa, só no computador de quem criou a partida: quem está nela, o tempo de cada vez e o que cada um pode ver.
/// Não conhece a rede; continua valendo mesmo que quem criou saia do jogo, enquanto o EzProtec dele estiver aberto.
/// </summary>
public sealed class UnoTable(string host, Func<string, string> nameOf, Func<long> now, Random? random = null)
{
    public const int TurnLimit = 60_000, AwayLimit = 20_000;
    /// <summary>Vezes seguidas sem jogar até sair da partida.</summary>
    private const int MaxSlow = 3;

    private sealed class Person(string id)
    {
        public readonly string Id = id;
        public long? Away;
        public int Slow;
    }

    private readonly List<Person> _people = [new(host)];
    private UnoGame? _game;
    private long _turnStart, _number;
    private (string Id, string Name) _winner = ("", "");

    public UnoPhase Phase { get; private set; } = UnoPhase.Waiting;
    /// <summary>Algo mudou e todos precisam de um <see cref="UnoView"/> novo.</summary>
    public event Action? Changed;

    public IEnumerable<string> People => _people.Select(p => p.Id);

    /// <summary>Ações: join, leave, start, play, draw, pass, uno, catch.</summary>
    public void Do(string from, string action, UnoMove move)
    {
        if (Phase == UnoPhase.Closed) return;
        var person = _people.Find(p => p.Id == from);
        if (action == "join") { Join(from, person); return; }
        if (person is null) return;
        if (action == "leave") { Leave(person); return; }
        if (action == "start") { if (from == host) Start(); return; }
        if (Phase != UnoPhase.Playing || _game is not { } game) return;
        var before = game.Move;
        var current = move.Seen == game.Move;
        var done = action switch
        {
            "play" => current && UnoCard.IsCode(move.Card) && game.Play(from, UnoCard.FromCode(move.Card), move.Color),
            "draw" => current && game.Draw(from),
            "pass" => current && game.Pass(from),
            "uno" => game.CallUno(from),
            "catch" => game.Catch(from, move.Target),
            _ => false,
        };
        if (!done) return;
        if (before != game.Move) person.Slow = 0;
        AfterMove(before);
    }

    private void Join(string id, Person? already)
    {
        if (already is null && Phase == UnoPhase.Waiting && _people.Count < UnoGame.MaxPlayers) _people.Add(new Person(id));
        Changed?.Invoke(); // mesmo sem lugar: quem pediu precisa ver como está
    }

    private void Start()
    {
        if (Phase == UnoPhase.Playing || _people.Count(p => p.Away is null) < 2) return;
        _people.RemoveAll(p => p.Away is not null);
        foreach (var person in _people) person.Slow = 0;
        _game = new UnoGame(People, random);
        _winner = ("", "");
        Phase = UnoPhase.Playing;
        _turnStart = now();
        Changed?.Invoke();
    }

    /// <summary>Quem criou, ao sair antes de começar ou depois de terminar, encerra; no meio, os outros continuam.</summary>
    private void Leave(Person person)
    {
        _people.Remove(person);
        if (Phase == UnoPhase.Playing)
        {
            var before = _game!.Move;
            _game.Remove(person.Id);
            AfterMove(before);
            return;
        }
        if (person.Id == host) Phase = UnoPhase.Closed;
        Changed?.Invoke();
    }

    private void AfterMove(int before)
    {
        if (before != _game!.Move) _turnStart = now();
        if (_game.Winner is { } winner)
        {
            _winner = (winner, nameOf(winner));
            Phase = _people.Exists(p => p.Id == host) ? UnoPhase.Finished : UnoPhase.Closed;
        }
        Changed?.Invoke();
    }

    public void OnContact(string id, bool online)
    {
        if (_people.Find(p => p.Id == id) is not { } person || online == person.Away is null) return;
        person.Away = online ? null : now();
        Changed?.Invoke();
    }

    /// <summary>Tira quem não voltou e passa a vez de quem demora. Chamar algumas vezes por segundo.</summary>
    public void Step()
    {
        foreach (var gone in _people.Where(p => now() - p.Away > AwayLimit).ToArray())
            if (Phase != UnoPhase.Closed) Leave(gone);
        if (Phase != UnoPhase.Playing || now() - _turnStart < TurnLimit) return;
        var slow = _people.Find(p => p.Id == _game!.Current)!;
        if (++slow.Slow >= MaxSlow) { Leave(slow); return; }
        var before = _game!.Move;
        _game.TimeOut();
        AfterMove(before);
    }

    public UnoView ViewFor(string id)
    {
        var playing = Phase == UnoPhase.Playing;
        UnoPerson[] people = [.. _people.Select(p => new UnoPerson(p.Id, nameOf(p.Id), playing ? _game!.CountOf(p.Id) : 0, playing && _game!.HasCalled(p.Id), p.Away is not null))];
        var view = new UnoView(++_number, Phase, people, _winner.Id, _winner.Name);
        if (!playing) return view;
        // Quem só foi convidado sabe quem joga, e mais nada.
        if (!_people.Exists(p => p.Id == id)) return view with { People = [.. people.Select(p => p with { Cards = 0, Said = false })] };
        var game = _game!;
        return view with
        {
            Hand = [.. game.HandOf(id).OrderBy(c => c.Color).ThenBy(c => c.Kind).Select(c => c.Code)], Top = game.Top.Code, Color = game.Color, Way = game.Way, Turn = game.Current,
            Drawn = game.Current == id && game.Drawn is { } drawn ? drawn.Code : -1, Exposed = game.Exposed ?? "", Pile = game.PileCount, Move = game.Move,
            Seconds = (int)Math.Clamp((TurnLimit - (now() - _turnStart)) / 1000, 0, TurnLimit / 1000), NewsWho = game.News.Who, News = game.News.What,
        };
    }
}
