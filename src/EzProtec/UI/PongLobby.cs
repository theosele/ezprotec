using EzProtec.Core;

namespace EzProtec.UI;

/// <summary>
/// Convites e partidas de pong, no máximo uma por contato. Tudo roda na thread da interface.
/// Ações trocadas: invite, accept, leave (recusar, cancelar ou sair), state, paddle, again.
/// </summary>
internal sealed class PongLobby(ChatStore store, ChatNode node)
{
    private readonly Dictionary<string, PongForm> _games = [];
    private readonly Dictionary<string, string> _invites = []; // contato -> id da partida

    /// <summary>Um convite deste contato chegou (true) ou deixou de valer (false).</summary>
    public event Action<string, bool>? InviteChanged;
    /// <summary>Aviso para mostrar na conversa com o contato.</summary>
    public event Action<string, string>? Note;

    public bool IsPlaying(string id) => _games.TryGetValue(id, out var game) && !game.Finished;
    public bool HasInvite(string id) => _invites.ContainsKey(id);

    /// <summary>Convida; se a pessoa já tinha convidado, aceita.</summary>
    public void Request(string id)
    {
        if (_games.TryGetValue(id, out var open)) { open.Activate(); return; }
        if (HasInvite(id)) { Answer(id, true); return; }
        var game = Guid.NewGuid().ToString("N");
        OpenGame(id, game, host: true);
        Send(id, new PongPacket(game, "invite"));
    }

    public void Answer(string id, bool accept)
    {
        if (!_invites.Remove(id, out var game)) return;
        InviteChanged?.Invoke(id, false);
        Send(id, new PongPacket(game, accept ? "accept" : "leave"));
        if (accept) OpenGame(id, game, host: false);
    }

    public void OnPacket(string id, PongPacket packet)
    {
        _games.TryGetValue(id, out var open);
        var current = open?.GameId == packet.Game ? open : null;
        switch (packet.Action)
        {
            case "invite" when open is { Waiting: true }:
                // Os dois convidaram ao mesmo tempo: vale o convite de quem tem o menor Id.
                if (string.CompareOrdinal(id, store.Identity.Id) > 0) return;
                open.Close();
                _invites[id] = packet.Game;
                Answer(id, true);
                break;
            case "invite" when open is { Finished: false }:
                Send(id, new PongPacket(packet.Game, "leave"));
                break;
            case "invite":
                _invites[id] = packet.Game;
                InviteChanged?.Invoke(id, true);
                break;
            case "leave" when _invites.TryGetValue(id, out var invited) && invited == packet.Game:
                _invites.Remove(id);
                InviteChanged?.Invoke(id, false);
                Note?.Invoke(id, "O convite para o pong foi cancelado.");
                break;
            case "accept" when current is null:
                Send(id, new PongPacket(packet.Game, "leave")); // a janela já tinha sido fechada
                break;
            default:
                current?.OnPacket(packet);
                break;
        }
    }

    public void OnContactChanged(string id)
    {
        if (node.IsOnline(id)) return;
        if (_games.TryGetValue(id, out var game)) game.End("A conexão caiu.");
        if (_invites.Remove(id)) InviteChanged?.Invoke(id, false);
    }

    private void OpenGame(string id, string game, bool host)
    {
        // Uma partida encerrada pode ter ficado com a janela aberta.
        if (_games.TryGetValue(id, out var old)) old.Close();
        var form = new PongForm(store, id, game, host, p => node.SendPongAsync(id, p));
        _games[id] = form;
        form.Note += text => Note?.Invoke(id, text);
        form.FormClosed += (_, _) => { if (_games.GetValueOrDefault(id) == form) _games.Remove(id); };
        form.Show();
    }

    private void Send(string id, PongPacket packet) => _ = node.SendPongAsync(id, packet);
}
