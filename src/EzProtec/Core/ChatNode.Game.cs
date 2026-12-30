using EzProtec.Core.Rts;

namespace EzProtec.Core;

/// <summary>Pacotes do jogo de vila ("game"). Versões que não conhecem esta mensagem a ignoram.</summary>
public sealed partial class ChatNode
{
    public event Action<string, GamePacket>? GameReceived;

    /// <summary>Envia já e na ordem em que foi pedido, ou descarta se o contato estiver off-line.</summary>
    public void SendGame(string contactId, GamePacket packet) =>
        SendInOrder(contactId, new Envelope("game", packet.World, packet.Action, packet.Number, Bytes: packet.Data));

    private void SendInOrder(string contactId, Envelope envelope)
    {
        lock (_links)
        {
            if (!_links.TryGetValue(contactId, out var list)) return;
            var link = list[^1];
            var before = link.Game;
            link.Game = Task.Run(async () =>
            {
                await before;
                try { await SendAsync(link, envelope); }
                catch (Exception e) when (IsLinkFailure(e)) { link.Channel.Dispose(); }
            });
        }
    }
}
