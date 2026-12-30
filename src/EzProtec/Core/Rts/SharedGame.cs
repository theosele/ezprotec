using System.IO;
using System.Text;

namespace EzProtec.Core.Rts;

/// <summary>Pacote do jogo de vila. Não é gravado nem reenviado: só vale para quem está on-line.</summary>
/// <param name="World">O <see cref="Planet.Id"/> do mundo de que se fala.</param>
public sealed record GamePacket(string World, string Action, long Number = 0, byte[]? Data = null);

public enum GameRole { Joining, Hosting, Following, Seeking, Over }

/// <summary>
/// Uma partida, sozinho ou com amigos. O anfitrião numera os passos e repassa as ordens; todos rodam o mundo inteiro, então
/// quando ele cai o próximo na ordem de entrada continua dali. Roda toda em uma thread só e não conhece a rede nem o
/// relógio: quem a usa entrega os pacotes, o tempo e o modo de enviar.
/// Ações: open (estou conduzindo), join, no, yours (a sua cópia vale mais), refuse (recusa do convite), snap (mundo em pedaços), turn, do, sum, bye, go, pic.
/// </summary>
public sealed class SharedGame
{
    private const int CheckEvery = 50, ChunkSize = 60_000, MaxWorldBytes = 24 << 20, MaxPictureBytes = 4 << 20, MaxWaiting = 600;
    private const long OpenEvery = 5000, SilenceLimit = 6000, JoinLimit = 10_000, FirstWait = 2500, NextWait = 3500;
    /// <summary>Perder menos que isto ao juntar duas versões não merece aviso nem cópia.</summary>
    private const int SmallLoss = 60 * Rules.TicksPerSecond;

    private readonly string _me, _myName, _version;
    private readonly Action<string, GamePacket> _send;
    private readonly Func<string, bool> _online;
    private readonly Func<long> _now;
    private readonly List<string> _roster = []; // no jogo, por ordem de entrada: é a ordem de sucessão
    private readonly List<PlanetEvent> _pending = [];
    private readonly Dictionary<string, string> _joining = []; // quem espera o mundo -> nome
    private readonly Queue<(int Number, List<PlanetEvent> Events, bool Reload)> _turns = new();
    private readonly Dictionary<int, ulong> _sums = [];
    private readonly Dictionary<(string From, string Action), (byte[]?[] Parts, long Number, int Size)> _parts = [];
    private readonly Dictionary<string, byte[]> _pictures = [];
    private readonly HashSet<string> _showed = []; // quem já tem a minha imagem
    private byte[] _picture = [];
    private string _host;
    private int _queued;
    private double _owed;
    private long _since, _heard, _opened, _stepped;

    public string WorldId { get; }
    /// <summary>Null só enquanto se espera o mundo de quem conduz.</summary>
    public Planet? Planet { get; private set; }
    public GameRole Role { get; private set; }
    public string Host => _host;
    public IReadOnlyList<string> Roster => _roster;
    public string Me => _me;
    public bool IsShared => _roster.Count > 1 || Role is GameRole.Joining or GameRole.Seeking || _joining.Count > 0;
    /// <summary>Fração do próximo passo, para desenhar o movimento.</summary>
    public float Between => (float)Math.Clamp(_owed, 0, 1);
    /// <summary>Quantas vezes uma cópia diferente precisou ser corrigida.</summary>
    internal int Repairs { get; private set; }
    /// <summary>Repassado a cada mundo que chega; só os testes desligam.</summary>
    internal bool Lively { get; init; } = true;

    /// <summary>O mundo foi trocado por outro objeto, com o mesmo conteúdo ou o de quem conduz.</summary>
    public event Action? Replaced;
    public event Action? RosterChanged;
    public event Action<string>? Note;
    /// <summary>Resposta a uma ordem deste computador: null se foi aceita.</summary>
    public event Action<RtsCommand, string?>? Answered;
    /// <summary>A partida acabou para este computador, com o motivo.</summary>
    public event Action<string>? Ended;
    /// <summary>Esta cópia perdeu para a de outra pessoa; é a última chance de guardá-la.</summary>
    public event Action<byte[]>? Discarded;
    /// <summary>Quem recusou o convite.</summary>
    public event Action<string>? Refused;
    /// <summary>A imagem de fundo de alguém chegou, mudou ou foi retirada.</summary>
    public event Action<string>? PictureChanged;

    private SharedGame(string worldId, string me, string myName, string version, Action<string, GamePacket> send, Func<string, bool> online, Func<long> now)
    {
        (WorldId, _me, _myName, _version, _send, _online, _now) = (worldId, me, myName, version, send, online, now);
        _host = me;
        _since = _heard = _stepped = now();
    }

    /// <summary>Abre um mundo guardado aqui e passa a conduzi-lo. Quem não está fica com a vila parada.</summary>
    public static SharedGame Open(Planet planet, string me, string myName, string version, Action<string, GamePacket> send, Func<string, bool> online, Func<long> now)
    {
        var game = new SharedGame(planet.Id, me, myName, version, send, online, now) { Planet = planet, Role = GameRole.Hosting };
        game._roster.Add(me);
        planet.Join(me, myName);
        planet.SetAway(me, false);
        foreach (var key in planet.Homes.Keys) if (key != me) planet.SetAway(key, true);
        planet.StartEpoch(1);
        game.Announce();
        return game;
    }

    /// <summary>Entra no mundo que <paramref name="host"/> está conduzindo.</summary>
    /// <param name="mine">A cópia guardada aqui, se houver: se ela valer mais, é ela que continua.</param>
    public static SharedGame Join(string worldId, string host, Planet? mine, string me, string myName, string version, Action<string, GamePacket> send, Func<string, bool> online, Func<long> now)
    {
        var game = new SharedGame(worldId, me, myName, version, send, online, now) { Planet = mine, Role = GameRole.Joining };
        game.AskIn(host);
        return game;
    }

    // ---------- O que a tela pede ----------

    /// <returns>O motivo de uma recusa imediata. Com amigos, a resposta vem depois por <see cref="Answered"/>.</returns>
    public string? Do(World world, RtsCommand command)
    {
        if (Planet is null) return null;
        var order = new PlanetEvent(PlanetEventKind.Order, _me, world.RegionX, world.RegionY, command);
        switch (Role)
        {
            case GameRole.Hosting when !IsShared: return Planet.Apply(order);
            case GameRole.Hosting: _pending.Add(order); return null;
            case GameRole.Following: Send(_host, "do", 0, Pack(order.Write)); return null;
            default: return "Esperando a conexão.";
        }
    }

    /// <summary>Deixa a pessoa entrar neste mundo a partir de agora.</summary>
    public void Invite(string key)
    {
        if (Planet is null || Planet.Admits(key)) return;
        var invite = new PlanetEvent(PlanetEventKind.Invite, key);
        if (Role == GameRole.Hosting) { if (IsShared) _pending.Add(invite); else { Planet.Apply(invite); _opened = 0; } }
        else Send(_host, "do", 0, Pack(invite.Write));
    }

    /// <summary>Sai avisando os outros. O que está em <see cref="Planet"/> continua valendo para salvar.</summary>
    public void Leave()
    {
        if (Role == GameRole.Over) return;
        foreach (var key in _roster) if (key != _me) Send(key, "bye");
        if (Role == GameRole.Joining) Send(_host, "bye");
        if (Role == GameRole.Hosting) foreach (var key in Others()) if (!_roster.Contains(key)) Send(key, "bye");
        Role = GameRole.Over;
    }

    /// <summary>A imagem que os amigos veem ao visitar a vila daqui; vazia para retirar.</summary>
    public void ShowPicture(byte[] picture)
    {
        if (picture.Length > MaxPictureBytes || picture.Length == 0 && _picture.Length == 0) return;
        _picture = picture;
        _showed.Clear();
        SharePicture();
    }

    public byte[]? PictureOf(string key) => _pictures.GetValueOrDefault(key);

    private void SharePicture()
    {
        foreach (var key in _roster)
        {
            if (key == _me || !_online(key) || !_showed.Add(key)) continue;
            SendParts(key, "pic", 0, _picture);
        }
    }

    // ---------- Tempo ----------

    /// <summary>Anda o que couber no tempo que passou.</summary>
    /// <returns>Se o mundo mudou.</returns>
    public bool Step(double seconds, bool paused = false)
    {
        var now = _now();
        // Este computador é que ficou parado (suspenso, janela presa): dá tempo de ler o que chegou antes de culpar quem conduz.
        if (now - _stepped > 2000) { _heard = Math.Max(_heard, now - 1000); if (Role is GameRole.Joining or GameRole.Seeking) _since = Math.Max(_since, now - 1000); }
        _stepped = now;
        if (Planet is null || Role == GameRole.Over) { if (Role == GameRole.Joining && now - _since > JoinLimit) End("Não houve resposta de quem está com o mundo aberto."); return false; }
        if (Role == GameRole.Hosting)
        {
            if (now - _opened > OpenEvery) Announce();
            if (paused && !IsShared) return false;
            var ticked = false;
            for (_owed += seconds * Rules.TicksPerSecond; _owed >= 1 && Role == GameRole.Hosting; _owed--) { Turn(); ticked = true; }
            return ticked;
        }
        if (Role == GameRole.Following && now - _heard > SilenceLimit) LoseHost();
        if (Role == GameRole.Joining && now - _since > JoinLimit) { if (_roster.Count > 0) LoseHost(); else { End("Não houve resposta de quem está com o mundo aberto."); return false; } }
        if (Role == GameRole.Seeking && now - _since >= WaitToHost()) { BecomeHost(); return true; }
        // Um passo a mais na fila absorve a variação da rede; além disso, corre para alcançar.
        _owed += seconds * Rules.TicksPerSecond;
        if (_turns.Count > 4) _owed += (_turns.Count - 3) / 4.0;
        var moved = false;
        for (var most = 25; _owed >= 1 && _turns.Count > 0 && most > 0; most--, _owed--) { Follow(_turns.Dequeue()); moved = true; }
        if (_turns.Count == 0) _owed = Math.Min(_owed, 1);
        return moved;
    }

    private void Turn()
    {
        var events = _pending.ToList();
        _pending.Clear();
        List<string> entering = [];
        foreach (var (key, name) in _joining)
        {
            events.Add(new PlanetEvent(PlanetEventKind.Enter, key, Text: name));
            entering.Add(key);
        }
        _joining.Clear();
        var watching = _roster.Where(k => k != _me).ToArray();
        var number = Planet!.Time + 1;
        if (watching.Length > 0) { var data = Pack(w => { w.Write(entering.Count > 0); w.Write((short)events.Count); foreach (var e in events) e.Write(w); }); foreach (var key in watching) if (!entering.Contains(key)) Send(key, "turn", number, data); }
        Run(events);
        if (entering.Count == 0) return;
        // Quem entra recebe o mundo salvo. O salvo perde detalhes, como os caminhos, então todos recarregam o seu para ficarem iguais.
        var world = Reload();
        foreach (var key in entering) if (_roster.Contains(key)) SendWorld(key, world); else Send(key, "no", 0, Pack(w => w.Write("Não cabe mais ninguém neste mundo.")));
    }

    private void Follow((int Number, List<PlanetEvent> Events, bool Reload) turn)
    {
        Run(turn.Events);
        if (turn.Reload) Reload();
        if (Role == GameRole.Following && _sums.Remove(Planet!.Time, out var sum)) Send(_host, "sum", Planet.Time, BitConverter.GetBytes(sum));
    }

    /// <summary>Um passo, igual em todos os computadores.</summary>
    private void Run(List<PlanetEvent> events)
    {
        var changed = false;
        foreach (var e in events)
        {
            var answer = Planet!.Apply(e);
            if (e.Kind == PlanetEventKind.Order) { if (e.Key == _me) Answered?.Invoke(e.Command!, answer); continue; }
            if (e.Kind == PlanetEventKind.Enter && answer is null && !_roster.Contains(e.Key)) { _roster.Add(e.Key); changed = true; if (e.Key != _me) Note?.Invoke($"{e.Text} entrou no jogo."); }
            if (e.Kind == PlanetEventKind.Exit && _roster.Remove(e.Key)) { Forget(e.Key); changed = true; Note?.Invoke($"{Planet.NameOf(e.Key)} saiu do jogo. A vila dessa pessoa fica parada."); }
        }
        Planet!.CountPlayers(_roster.Count);
        Planet.Tick();
        if (Planet.Time % CheckEvery == 0)
        {
            _sums[Planet.Time] = Planet.Digest();
            _sums.Remove(Planet.Time - 20 * CheckEvery);
        }
        if (changed) ChangeRoster();
    }

    private byte[] Reload()
    {
        var data = Planet!.Save();
        Take(data);
        return data;
    }

    private void Take(byte[] data)
    {
        var viewed = Planet?.Viewed;
        Planet = Planet.Load(data, Lively);
        Planet.Viewed = viewed;
        Replaced?.Invoke();
    }

    private void Forget(string key)
    {
        _showed.Remove(key);
        if (_pictures.Remove(key)) PictureChanged?.Invoke(key);
    }

    private void ChangeRoster() { SharePicture(); RosterChanged?.Invoke(); }

    // ---------- Quem conduz ----------

    /// <summary>Diz a quem é deste mundo e está on-line que ele está aberto aqui. Repetir resolve o que se perder pelo caminho.</summary>
    private void Announce()
    {
        _opened = _now();
        if (Role != GameRole.Hosting) return;
        byte[]? card = null;
        foreach (var key in Others()) if (!_roster.Contains(key) && _online(key)) Send(key, "open", _roster.Count, card ??= MyCard());
    }

    private IEnumerable<string> Others() => Planet!.Homes.Keys.Concat(Planet.Invited).Where(k => k != _me);
    private byte[] MyCard() => Pack(Planet!.Card.Write);

    private void AskIn(string host)
    {
        _host = host;
        Role = GameRole.Joining;
        _since = _now();
        _turns.Clear();
        _sums.Clear();
        Send(host, "join", 0, Pack(w => { w.Write(_version); w.Write(_myName); w.Write(Planet is not null); Planet?.Card.Write(w); }));
    }

    private void LoseHost()
    {
        if (Role is GameRole.Seeking or GameRole.Over) return;
        while (_turns.Count > 0) Follow(_turns.Dequeue());
        Role = GameRole.Seeking;
        _since = _now();
        Note?.Invoke("A conexão com quem conduzia o jogo caiu. Procurando outra pessoa.");
    }

    /// <summary>Cada um espera a sua vez; quem está na frente e não responde é pulado.</summary>
    private long WaitToHost() => FirstWait + NextWait * _roster.Where(k => k != _host && _online(k)).TakeWhile(k => k != _me).Count();

    private void BecomeHost()
    {
        var gone = _roster.Where(k => k != _me && (k == _host || !_online(k))).ToArray();
        _host = _me;
        Role = GameRole.Hosting;
        _pending.Clear();
        foreach (var key in gone) { Planet!.SetAway(key, true); _roster.Remove(key); Forget(key); }
        Planet!.StartEpoch(_roster.Count);
        var world = Reload();
        foreach (var key in _roster) if (key != _me) SendWorld(key, world);
        Note?.Invoke(_roster.Count > 1 ? "O jogo continua, agora conduzido por este PC." : "O jogo continua neste PC.");
        Announce();
        ChangeRoster();
    }

    private void SendWorld(string key, byte[] world) => SendParts(key, "snap", Planet!.Time, Pack(w => { w.Write((byte)_roster.Count); foreach (var k in _roster) w.Write(k); w.Write(world); }));

    /// <summary>Outra pessoa conduz o mesmo mundo e a versão dela vale mais.</summary>
    private void Yield(string winner, int lost)
    {
        if (lost > SmallLoss)
        {
            Discarded?.Invoke(Planet!.Save());
            Note?.Invoke($"Havia duas versões deste mundo. Ficou a que teve mais jogadores ou avançou mais; {lost / Rules.TicksPerSecond / 60} min desta foram deixados de lado, em uma cópia guardada.");
        }
        foreach (var key in _roster) if (key != _me && key != winner) Send(key, "go", 0, Pack(w => w.Write(winner)));
        _joining.Clear();
        _pending.Clear();
        AskIn(winner);
    }

    private void End(string reason)
    {
        if (Role == GameRole.Over) return;
        Role = GameRole.Over;
        Ended?.Invoke(reason);
    }

    // ---------- Rede ----------

    /// <summary>Alguém ficou on-line ou caiu.</summary>
    public void OnContact(string key)
    {
        if (_online(key)) { if (Role == GameRole.Hosting) _opened = Math.Min(_opened, _now() - OpenEvery + 300); return; }
        foreach (var from in _parts.Keys.Where(k => k.From == key).ToArray()) _parts.Remove(from);
        _showed.Remove(key);
        if (Role == GameRole.Hosting) Drop(key);
        else if (key == _host && Role == GameRole.Following) LoseHost();
        else if (key == _host && Role == GameRole.Joining && _roster.Count == 0) End("A conexão caiu antes de o mundo chegar.");
        else if (key == _host && Role == GameRole.Joining) LoseHost();
    }

    private void Drop(string key)
    {
        _joining.Remove(key);
        if (_roster.Contains(key)) _pending.Add(new PlanetEvent(PlanetEventKind.Exit, key));
    }

    /// <summary>Nada do que chega é presumido válido: o que não fizer sentido é ignorado.</summary>
    public void OnPacket(string from, GamePacket packet)
    {
        if (packet.World != WorldId || Role == GameRole.Over || from == _me) return;
        try { Handle(from, packet); }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or ArgumentException) { }
    }

    private void Handle(string from, GamePacket packet)
    {
        if (from == _host) _heard = _now();
        using var r = new BinaryReader(new MemoryStream(packet.Data ?? []), Encoding.UTF8);
        switch (packet.Action)
        {
            case "join" when Role == GameRole.Hosting: OnJoin(from, r); break;
            case "join" when Role == GameRole.Following && _host != from: Send(from, "go", 0, Pack(w => w.Write(_host))); break;
            case "do" when Role == GameRole.Hosting && _roster.Contains(from) && _pending.Count < MaxWaiting:
                var asked = PlanetEvent.Read(r);
                if (asked.Kind == PlanetEventKind.Order) _pending.Add(asked with { Key = from });
                else if (asked.Kind == PlanetEventKind.Invite) _pending.Add(asked);
                break;
            case "sum" when Role == GameRole.Hosting && _roster.Contains(from):
                if (_sums.TryGetValue((int)packet.Number, out var sum) && r.ReadUInt64() != sum && !_joining.ContainsKey(from)) { Repairs++; _joining[from] = Planet!.NameOf(from); }
                break;
            case "refuse" when Role == GameRole.Hosting && Planet!.Invited.Contains(from):
                var refusal = new PlanetEvent(PlanetEventKind.Refuse, from);
                if (IsShared) _pending.Add(refusal); else Planet.Apply(refusal);
                Refused?.Invoke(from);
                break;
            case "bye" when Role == GameRole.Hosting: Drop(from); break;
            case "bye" when from == _host && Role == GameRole.Joining && _roster.Count == 0: End("O jogo foi fechado antes de você entrar."); break;
            case "bye" when from == _host && Role is GameRole.Following or GameRole.Joining:
                LoseHost();
                _since -= FirstWait; // saiu de propósito: o próximo assume já
                break;
            case "turn" when from == _host && Role == GameRole.Following: OnTurn((int)packet.Number, r); break;
            case "turn" when Role == GameRole.Seeking && _roster.Contains(from): AskIn(from); break; // já há quem conduza
            case "snap" when from == _host && Role is GameRole.Following or GameRole.Joining || Role == GameRole.Seeking && _roster.Contains(from):
                if (Collect(from, packet, MaxWorldBytes) is { } world) OnWorld(from, world);
                break;
            case "open": OnOpen(from, r); break;
            case "yours" when from == _host && Role == GameRole.Joining && Planet is not null:
                // A cópia daqui vale mais: passa a conduzir, e quem conduzia vem para cá.
                if (_roster.Count == 0) _roster.Add(_me);
                var together = Planet.Card.Present;
                foreach (var key in Planet.Homes.Keys) if (key != _me) { Planet.SetAway(key, true); _roster.Remove(key); }
                Planet.SetAway(_me, false);
                Role = GameRole.Hosting;
                _host = _me;
                Planet.StartEpoch(together); // mantém o peso que fez esta cópia valer mais
                Announce();
                Replaced?.Invoke();
                ChangeRoster();
                break;
            case "go" when from == _host && Role is GameRole.Following or GameRole.Joining:
                var next = Planet.ReadKey(r);
                if (next != _me && next != from) AskIn(next);
                break;
            case "no" when from == _host && Role == GameRole.Joining: End(r.ReadString() is { Length: > 0 and <= 200 } reason ? reason : "O pedido para entrar foi recusado."); break;
            // A imagem pode chegar antes do mundo, que diz quem está no jogo.
            case "pic" when (_roster.Contains(from) || Role == GameRole.Joining) && Collect(from, packet, MaxPictureBytes) is { } picture:
                if (picture.Length == 0) _pictures.Remove(from); else _pictures[from] = picture;
                PictureChanged?.Invoke(from);
                break;
        }
    }

    private void OnJoin(string from, BinaryReader r)
    {
        void Refuse(string reason) => Send(from, "no", 0, Pack(w => w.Write(reason)));
        if (r.ReadString() != _version) { Refuse("Vocês estão com versões diferentes do EzProtec. Atualizem para a mesma."); return; }
        var name = r.ReadString();
        if (name.Length > 64) return;
        if (!Planet!.Admits(from)) { Refuse("Peça um convite para entrar neste mundo."); return; }
        if (Planet.HomeOf(from) is null && Planet.IsFull) { Refuse("Este mundo já tem o máximo de jogadores."); return; }
        if (r.ReadBoolean() && PlanetCard.Read(r) is var card && card.Id == WorldId && !_roster.Contains(from) && Planet.Card.Compare(card, out _) < 0) { Send(from, "yours"); return; }
        _joining[from] = name;
    }

    private void OnTurn(int number, BinaryReader r)
    {
        if (number <= _queued) return;
        if (number != _queued + 1 || _turns.Count > MaxWaiting) { AskIn(_host); return; } // um passo se perdeu: pede o mundo de novo
        var reload = r.ReadBoolean();
        List<PlanetEvent> events = [];
        for (var n = World.Range(r.ReadInt16(), 0, short.MaxValue); n > 0; n--) events.Add(PlanetEvent.Read(r));
        _queued = number;
        _turns.Enqueue((number, events, reload));
    }

    private void OnWorld(string from, byte[] data)
    {
        using var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
        List<string> roster = [];
        for (var n = World.Range(r.ReadByte(), 1, World.MaxPlayers); n > 0; n--) roster.Add(Planet.ReadKey(r));
        var world = r.ReadBytes(data.Length);
        World.Check(roster.Contains(_me) && roster.Contains(from) && Planet.Peek(world)?.Id == WorldId);
        // Quem perdeu a conexão pode ter avançado sozinho antes de voltar.
        if (_roster.Count == 0 && Planet is not null && Planet.Card.Compare(Planet.Peek(world)!, out var lost) < 0 && lost > SmallLoss)
        {
            Discarded?.Invoke(Planet.Save());
            Note?.Invoke("A versão deste mundo que estava neste PC era diferente e foi guardada em uma cópia.");
        }
        Take(world);
        _host = from;
        Role = GameRole.Following;
        _heard = _now();
        _turns.Clear();
        _sums.Clear();
        _owed = 0;
        _queued = Planet!.Time;
        foreach (var key in _roster.Concat(_pictures.Keys).Except(roster).ToArray()) Forget(key);
        _roster.Clear();
        _roster.AddRange(roster);
        ChangeRoster();
    }

    private void OnOpen(string from, BinaryReader r)
    {
        var card = PlanetCard.Read(r);
        if (card.Id != WorldId || Planet is null || !Planet.Admits(from)) return;
        if (Role == GameRole.Seeking) { AskIn(from); return; }
        if (Role != GameRole.Hosting) return;
        if (Planet.Card.Compare(card, out var lost) < 0) Yield(from, lost);
        else Send(from, "open", _roster.Count, MyCard());
    }

    // ---------- Pacotes ----------

    private void Send(string to, string action, long number = 0, byte[]? data = null) => _send(to, new GamePacket(WorldId, action, number, data));

    private void SendParts(string to, string action, long number, byte[] data)
    {
        foreach (var part in Split(data)) Send(to, action, number, part);
    }

    /// <summary>Pedaços que cabem em um quadro da conexão, cada um com o seu lugar e o total.</summary>
    public static IEnumerable<byte[]> Split(byte[] data)
    {
        var count = Math.Max(1, (data.Length + ChunkSize - 1) / ChunkSize);
        for (var i = 0; i < count; i++) yield return [.. BitConverter.GetBytes((ushort)i), .. BitConverter.GetBytes((ushort)count), .. data.AsSpan(i * ChunkSize, Math.Min(ChunkSize, data.Length - i * ChunkSize))];
    }

    private byte[]? Collect(string from, GamePacket packet, int most) => Collect(_parts, from, packet, most);

    /// <returns>Tudo junto, quando chega o último pedaço.</returns>
    public static byte[]? Collect(Dictionary<(string From, string Action), (byte[]?[] Parts, long Number, int Size)> parts, string from, GamePacket packet, int most)
    {
        if (packet.Data is not { Length: >= 4 } data) return null;
        int index = BitConverter.ToUInt16(data, 0), count = BitConverter.ToUInt16(data, 2);
        World.Check(count > 0 && index < count && (long)(count - 1) * ChunkSize <= most);
        var key = (from, packet.Action);
        if (index == 0) parts[key] = (new byte[count][], packet.Number, 0);
        if (!parts.TryGetValue(key, out var have) || have.Parts.Length != count || have.Number != packet.Number || have.Parts[index] is not null) return null;
        have.Parts[index] = data[4..];
        if (have.Parts.Any(p => p is null)) return null;
        parts.Remove(key);
        return [.. have.Parts.SelectMany(p => p!)];
    }

    private static byte[] Pack(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, Encoding.UTF8)) write(w);
        return stream.ToArray();
    }
}
