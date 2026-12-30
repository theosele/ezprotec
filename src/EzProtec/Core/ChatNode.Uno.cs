using EzProtec.Core.Uno;

namespace EzProtec.Core;

/// <summary>Pacotes do UNO ("uno"). Versões que não conhecem esta mensagem a ignoram.</summary>
public sealed partial class ChatNode
{
    private const int MaxUnoData = 16_000;

    public event Action<string, UnoPacket>? UnoReceived;

    /// <summary>Envia já e na ordem em que foi pedido, ou descarta se o contato estiver off-line.</summary>
    public void SendUno(string contactId, UnoPacket packet) => SendInOrder(contactId, new Envelope("uno", packet.Game, packet.Action, Bytes: packet.Data));
}
