using System.IO;
using EzProtec.Core.Rts;

namespace EzProtec.Core;

public sealed partial class ChatStore
{
    /// <summary>A vila só deste computador fica em vila.dat; cada mundo com amigos, em um arquivo próprio.</summary>
    private string VillagePath(string world) => Path.Combine(_dir, world == "" ? "vila.dat" : PlanetCard.IsId(world) ? $"vila-{world}.dat" : throw new ArgumentException("Mundo inválido."));

    public string VillageLast
    {
        get { lock (_gate) return _state.VillageLast; }
        set { lock (_gate) { if (_state.VillageLast == value) return; _state.VillageLast = value; SaveState(); } }
    }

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
    public byte[]? LoadVillage(string world = "")
    {
        lock (_gate) return File.Exists(VillagePath(world)) ? Unseal(File.ReadAllBytes(VillagePath(world)), "village") : null;
    }

    public void SaveVillage(byte[] data, string world = "") { lock (_gate) SealedBox.WriteAtomic(VillagePath(world), Seal(data, "village")); }

    /// <summary>Guarda uma versão que foi deixada de lado, sem tocar na que vale.</summary>
    public void KeepVillageCopy(byte[] data, string world) { lock (_gate) SealedBox.WriteAtomic($"{VillagePath(world)}.copia-{DateTime.Now:yyyyMMddHHmmss}", Seal(data, "village")); }

    public bool HasSoloVillage => File.Exists(VillagePath(""));

    /// <summary>A vila passou a ser um mundo com amigos: já está gravada no arquivo dele.</summary>
    public void RemoveSoloVillage() { lock (_gate) File.Delete(VillagePath("")); }

    /// <summary>Apaga o mundo e as cópias dele, de vez.</summary>
    public void DeleteVillage(string world)
    {
        lock (_gate)
        {
            var path = VillagePath(world);
            File.Delete(path);
            foreach (var copy in Directory.GetFiles(_dir, Path.GetFileName(path) + ".*")) File.Delete(copy);
            if (world != "" && _state.VillageLast == world) { _state.VillageLast = ""; SaveState(); }
        }
    }

    /// <summary>Mundos com amigos guardados aqui. Os que não abrem ficam de fora.</summary>
    public List<PlanetCard> SharedVillages()
    {
        List<PlanetCard> found = [];
        foreach (var path in Directory.GetFiles(_dir, "vila-*.dat"))
        {
            var id = Path.GetFileNameWithoutExtension(path)[5..];
            if (!PlanetCard.IsId(id)) continue;
            try { if (LoadVillage(id) is { } data && Planet.Peek(data) is { } card && card.Id == id) found.Add(card); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { }
        }
        return found;
    }

    /// <summary>Tira do caminho um arquivo que não abre, sem apagá-lo. Se nem isso der, lança o erro: gravar por cima perderia a vila.</summary>
    public void SetVillageAside(string world = "")
    {
        lock (_gate) File.Move(VillagePath(world), $"{VillagePath(world)}.corrompido-{DateTime.Now:yyyyMMddHHmmss}", true);
    }
}
