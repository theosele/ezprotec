namespace EzProtec.Core;

public sealed partial class ChatStore
{
    /// <summary>Transparência escolhida na janela do UNO, em porcentagem.</summary>
    public int UnoFade
    {
        get { lock (_gate) return _state.UnoFade; }
        set { lock (_gate) { _state.UnoFade = value; SaveState(); } }
    }

    /// <summary>Onde a janela do UNO ficou: x, y, largura e altura.</summary>
    public int[]? UnoPlace
    {
        get { lock (_gate) return _state.UnoPlace; }
        set { lock (_gate) { _state.UnoPlace = value; SaveState(); } }
    }
}
