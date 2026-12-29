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

    /// <summary>Modo Janela, em vez de tela cheia por cima da tela.</summary>
    public bool VillageWindowed
    {
        get { lock (_gate) return _state.VillageWindowed; }
        set { lock (_gate) { _state.VillageWindowed = value; SaveState(); } }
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
