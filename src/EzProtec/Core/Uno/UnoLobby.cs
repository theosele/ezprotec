using System.Text.Json;

namespace EzProtec.Core.Uno;

/// <summary>Pacote do UNO. Não é gravado nem reenviado: só vale para quem está on-line.</summary>
public sealed record UnoPacket(string Game, string Action, byte[]? Data = null);

/// <summary>Como uma partida aparece para esta pessoa, no convite, na aba de jogos e na janela.</summary>
/// <param name="View">Null se nada chegou de quem criou: a partida é antiga ou de outra execução do programa.</param>
/// <param name="Lost">A conexão com quem criou caiu.</param>
public sealed record UnoInvite(string Id, string Host, UnoView? View, bool Joined, bool CanJoin, bool Lost)
{
    public UnoPhase Phase => View?.Phase ?? UnoPhase.Closed;
}

/// <summary>
/// As partidas de UNO criadas aqui e as de que se foi avisado. O convite é uma mensagem comum da conversa que leva o Id da partida;
/// o estado vai por pacotes à parte. Tudo roda em uma thread só.
/// Ações trocadas: room (o que se pode ver), gone (não existe mais), see (peço o estado) e as de <see cref="UnoTable.Do"/>.
/// </summary>
public sealed class UnoLobby(ChatStore store, ChatNode node, Func<long>? now = null)
{
    private const int MaxRooms = 100;
    private const string OldVersionText = "Convite para jogar UNO. Atualize o EzProtec para entrar.";

    private sealed class Room(string id, string host)
    {
        public readonly string Id = id, Host = host;
        /// <summary>Só nas criadas aqui.</summary>
        public UnoTable? Table;
        public string? Group;
        public string[] Invited = [];
        /// <summary>O que cada convidado que não joga já sabe, para não repetir a cada jogada.</summary>
        public readonly Dictionary<string, string> Told = [];
        public UnoView? View;
        public bool Joining;
        /// <summary>Saiu, mas quem criou pode ainda não saber.</summary>
        public bool Quit;
        public long? Lost;
        public bool IsOpen => View is not { Phase: UnoPhase.Closed };
    }

    private readonly Func<long> _now = now ?? (() => Environment.TickCount64);
    private readonly List<Room> _rooms = []; // da mais antiga à mais nova
    private string Me => store.Identity.Id;

    /// <summary>Alguma partida mudou.</summary>
    public event Action? Changed;
    /// <summary>Esta pessoa entrou em uma partida, que precisa ser mostrada.</summary>
    public event Action<string>? Entered;

    /// <summary>Há algo em andamento que não pode ser interrompido, mesmo sem janela aberta.</summary>
    public bool Busy => _rooms.Exists(r => r.IsOpen && (r.Table is not null || r.Joining || Joined(r)));
    public bool HasInvite => List().Exists(i => i is { CanJoin: true, Joined: false });

    public static bool IsId(string? id) => id is { Length: 32 } && id.AsSpan().IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>As que ainda não acabaram, da mais nova à mais antiga.</summary>
    public List<UnoInvite> List() => [.. _rooms.Where(r => r is { View: not null, IsOpen: true, Lost: null } || Joined(r)).Reverse().Select(Describe)];

    public UnoInvite Find(string id) => _rooms.Find(r => r.Id == id) is { } room ? Describe(room) : new UnoInvite(id, "", null, false, false, false);

    private bool Joined(Room room) => room is { IsOpen: true, Quit: false } && room.View?.Has(Me) == true;
    private Room? Get(string id) => _rooms.Find(r => r.Id == id);

    private UnoInvite Describe(Room room)
    {
        var joined = Joined(room);
        return new UnoInvite(room.Id, room.Host, room.View, joined, room is { Lost: null, View: { Phase: UnoPhase.Waiting, People.Length: < UnoGame.MaxPlayers } } && !joined, room.Lost is not null);
    }

    // ---------- Pedidos desta pessoa ----------

    /// <summary>Cria a partida e põe o convite nas conversas: um grupo ou uma ou mais pessoas.</summary>
    /// <returns>O Id; o da que já espera jogadores ali, se houver.</returns>
    public string Create(params string[] conversations)
    {
        var group = conversations is [var only] && ChatStore.IsGroup(only) ? only : null;
        if (_rooms.Find(r => r.Table?.Phase == UnoPhase.Waiting && r.Group == group && (group is not null || r.Invited.ToHashSet().SetEquals(conversations))) is { } open)
        {
            Entered?.Invoke(open.Id);
            return open.Id;
        }
        var room = new Room(Guid.NewGuid().ToString("N"), Me) { Group = group, Invited = group is null ? conversations : [] };
        room.Table = new UnoTable(Me, id => store.NameOf(id, group is null ? null : store.FindGroup(group)), _now);
        room.Table.Changed += () => Tell(room);
        Add(room);
        foreach (var conversation in conversations) node.Send(conversation, OldVersionText, uno: room.Id);
        Tell(room);
        Entered?.Invoke(room.Id);
        return room.Id;
    }

    /// <summary>Entra, ou volta para a partida em que já está.</summary>
    public void Enter(string id)
    {
        if (Get(id) is not { } room) return;
        var invite = Describe(room);
        if (invite.Joined) { Entered?.Invoke(id); return; }
        if (!invite.CanJoin) return;
        (room.Joining, room.Quit) = (true, false);
        Act(id, "join");
    }

    public void Act(string id, string action, UnoMove? move = null)
    {
        if (Get(id) is not { IsOpen: true } room) return;
        move ??= new UnoMove();
        if (room.Table is { } table) { table.Do(Me, action, move); return; }
        if (action == "leave") room.Quit = true;
        node.SendUno(room.Host, new UnoPacket(id, action, JsonSerializer.SerializeToUtf8Bytes(move, AppJson.Default.UnoMove)));
        if (room.Quit) Changed?.Invoke();
    }

    private void Add(Room room)
    {
        if (_rooms.Count >= MaxRooms && _rooms.FindIndex(r => !r.IsOpen) is >= 0 and var old) _rooms.RemoveAt(old);
        _rooms.Add(room);
    }

    // ---------- Estado ----------

    private string[] Guests(Room room) => [.. (room.Group is { } group ? store.FindGroup(group)?.Members.Select(m => m.Id) ?? [] : room.Invited).Union(room.Table!.People).Where(p => p != Me)];

    /// <summary>Quem criou manda a cada um o que ele pode ver.</summary>
    private void Tell(Room room)
    {
        foreach (var guest in Guests(room)) Tell(room, guest, false);
        room.View = room.Table!.ViewFor(Me);
        Changed?.Invoke();
    }

    private void Tell(Room room, string guest, bool always)
    {
        var table = room.Table!;
        if (!node.IsOnline(guest)) return;
        var view = table.ViewFor(guest);
        if (view.Has(guest)) room.Told.Remove(guest);
        else
        {
            var summary = $"{view.Phase} {view.Winner} {string.Join(",", view.People.Select(p => p.Id))}";
            if (!always && room.Told.GetValueOrDefault(guest) == summary) return;
            room.Told[guest] = summary;
        }
        node.SendUno(guest, new UnoPacket(room.Id, "room", JsonSerializer.SerializeToUtf8Bytes(view, AppJson.Default.UnoView)));
    }

    public void OnContactChanged(string id)
    {
        var online = node.IsOnline(id);
        var changed = false;
        foreach (var room in _rooms.Where(r => r.IsOpen).ToArray())
        {
            if (room.Table is { } table)
            {
                table.OnContact(id, online);
                if (!online) room.Told.Remove(id);
                else if (room.IsOpen && Guests(room).Contains(id)) Tell(room, id, true); // algo pode ter se perdido na troca de conexão
            }
            else if (room.Host == id)
            {
                changed = true;
                room.Lost = online ? null : room.Lost ?? _now();
                if (online) node.SendUno(id, new UnoPacket(room.Id, "see"));
            }
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Chamar algumas vezes por segundo enquanto houver partida aberta.</summary>
    public void Step()
    {
        var changed = false;
        foreach (var room in _rooms.Where(r => r.IsOpen).ToArray())
        {
            room.Table?.Step();
            if (!(_now() - room.Lost > UnoTable.AwayLimit)) continue;
            Close(room);
            changed = true;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Quem criou sumiu ou fechou o programa. Ninguém mais conhece as cartas, então não há como continuar.</summary>
    private static void Close(Room room)
    {
        room.Joining = false;
        room.View = (room.View ?? new UnoView(0, UnoPhase.Closed, [])) with { Phase = UnoPhase.Closed };
    }

    // ---------- Rede ----------

    public void OnPacket(string from, UnoPacket packet)
    {
        var room = Get(packet.Game);
        if (packet.Action == "room") { OnRoom(from, packet, room); return; }
        if (packet.Action == "gone")
        {
            if (room is null || room.Table is not null || room.Host != from || !room.IsOpen) return;
            Close(room);
            Changed?.Invoke();
            return;
        }
        if (room?.Table is not { } table || !Guests(room).Contains(from))
        {
            if (room is null || room.Host == Me) node.SendUno(from, new UnoPacket(packet.Game, "gone"));
            return;
        }
        if (packet.Action == "see" || !room.IsOpen) { Tell(room, from, true); return; }
        UnoMove? move;
        try { move = packet.Data is null ? new UnoMove() : JsonSerializer.Deserialize(packet.Data, AppJson.Default.UnoMove); }
        catch (JsonException) { return; }
        if (move?.Target is null) return;
        if (packet.Action == "join") room.Told.Remove(from); // responde mesmo que não haja lugar
        table.Do(from, packet.Action, move);
    }

    private void OnRoom(string from, UnoPacket packet, Room? room)
    {
        if (room is not null && (room.Table is not null || room.Host != from)) return;
        UnoView? view;
        try { view = JsonSerializer.Deserialize(packet.Data ?? [], AppJson.Default.UnoView); }
        catch (JsonException) { return; }
        if (view is not { IsValid: true } || view.Number <= room?.View?.Number) return;
        if (room is null)
        {
            if (_rooms.Count(r => r.IsOpen) >= MaxRooms) return;
            Add(room = new Room(packet.Game, from));
        }
        // Vale o nome com que se conhece cada um aqui.
        string Name(string id, string sent) => id == Me ? store.MyName : store.Find(id)?.Name ?? (ChatStore.CleanName(sent) is { Length: > 0 } name ? name : "Sem nome");
        room.View = view with { People = [.. view.People.Select(p => p with { Name = Name(p.Id, p.Name) })], WinnerName = view.Winner == "" ? "" : Name(view.Winner, view.WinnerName) };
        room.Lost = null;
        var entered = room.Joining && view.Has(Me);
        // Enquanto houver lugar, a resposta ao pedido ainda está a caminho.
        if (entered || view.Phase != UnoPhase.Waiting || view.People.Length >= UnoGame.MaxPlayers) room.Joining = false;
        if (room.Quit && view.Has(Me)) Act(room.Id, "leave"); // o pedido de saída se perdeu
        else Changed?.Invoke();
        if (entered) Entered?.Invoke(room.Id);
    }
}
