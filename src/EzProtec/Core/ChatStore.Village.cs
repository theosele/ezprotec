using System.IO;

namespace EzProtec.Core;

public sealed partial class ChatStore
{
    private string VillagePath => Path.Combine(_dir, "vila.dat");

    /// <summary>Transparência escolhida no jogo de vila, em porcentagem.</summary>
    public int VillageFade
    {
        get { lock (_gate) return _state.VillageFade; }
        set { lock (_gate) { _state.VillageFade = value; SaveState(); } }
    }

    /// <summary>Um bit por balão de dica já mostrado.</summary>
    public int VillageTips
    {
        get { lock (_gate) return _state.VillageTips; }
        set { lock (_gate) { _state.VillageTips = value; SaveState(); } }
    }

    /// <summary>Como o jogo aparece na tela.</summary>
    public GameView VillageView
    {
        get { lock (_gate) return !_state.VillageWindowed ? GameView.Overlay : _state.VillageFull ? GameView.Full : GameView.Window; }
        set { lock (_gate) { (_state.VillageWindowed, _state.VillageFull) = (value != GameView.Overlay, value == GameView.Full); SaveState(); } }
    }

    /// <summary>O mundo salvo do jogo de vila, ou null se ainda não há.</summary>
    public byte[]? LoadVillage()
    {
        lock (_gate) return File.Exists(VillagePath) ? Unseal(File.ReadAllBytes(VillagePath), "village") : null;
    }

    public void SaveVillage(byte[] world) { lock (_gate) SealedBox.WriteAtomic(VillagePath, Seal(world, "village")); }

    /// <summary>Tira do caminho um arquivo que não abre, sem apagá-lo.</summary>
    public void SetVillageAside()
    {
        try { File.Move(VillagePath, $"{VillagePath}.corrompido-{DateTime.Now:yyyyMMddHHmmss}", true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* em uso; será substituído ao salvar */ }
    }
}
