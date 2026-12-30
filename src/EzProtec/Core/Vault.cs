using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace EzProtec.Core;

public sealed class WrongPinException() : Exception("PIN incorreto.");

public enum VaultState
{
    /// <summary>Primeiro acesso.</summary>
    New,
    /// <summary>Criado antes da 0.4.0: só o DPAPI protege; falta escolher o PIN.</summary>
    NoPin,
    Locked,
}

/// <summary>
/// Guarda a identidade e a chave dos dados em duas camadas: por fora o DPAPI (só abre nesta conta do Windows)
/// e por dentro uma chave derivada do PIN. O PIN é curto, então cada tentativa é lenta de propósito;
/// é o DPAPI que impede testar as combinações em uma cópia levada para outro computador.
/// </summary>
public static class Vault
{
    private const int Iterations = 1_000_000;
    private static readonly byte[] Entropy = "EzChat identity v1"u8.ToArray();

    internal sealed class Keys { public byte[] Identity { get; set; } = []; public byte[] Storage { get; set; } = []; }

    /// <summary>Sem PIN, as chaves ficam em Identity e Storage; com PIN, só cifradas em Box.</summary>
    internal sealed class KeyFile
    {
        public byte[]? Identity { get; set; }
        public byte[]? Storage { get; set; }
        public byte[]? Salt { get; set; }
        public int Iterations { get; set; }
        public byte[]? Box { get; set; }
    }

    private static string PathIn(string dir) => Path.Combine(dir, "identidade.bin");

    public static bool IsValidPin(string pin) => pin.Length is >= 4 and <= 8 && pin.All(char.IsAsciiDigit);

    public static VaultState StateOf(string dir) =>
        !File.Exists(PathIn(dir)) ? VaultState.New : Read(dir).Box is null ? VaultState.NoPin : VaultState.Locked;

    /// <summary>Abre com o PIN; no primeiro acesso, ou vindo de uma versão sem PIN, ele passa a valer.</summary>
    internal static (Keys Keys, byte[] UnlockKey) Open(string dir, string pin)
    {
        var state = StateOf(dir);
        if (state == VaultState.Locked)
        {
            var file = Read(dir);
            var key = Derive(pin, file.Salt!, file.Iterations);
            return (Unwrap(file, key), key);
        }
        Keys keys;
        if (state == VaultState.New)
        {
            using var identity = Identity.Create();
            keys = new Keys { Identity = identity.ExportPkcs8(), Storage = RandomNumberGenerator.GetBytes(32) };
        }
        else
        {
            var old = Read(dir);
            if (old.Identity is not { Length: > 0 } || old.Storage is not { Length: 32 }) throw new CryptographicException("Arquivo de identidade inválido.");
            keys = new Keys { Identity = old.Identity, Storage = old.Storage };
        }
        return (keys, Save(dir, keys, pin));
    }

    /// <summary>Abre com a chave de um EzProtec já desbloqueado (reinício para atualizar).</summary>
    internal static Keys OpenWithKey(string dir, byte[] unlockKey) => Unwrap(Read(dir), unlockKey);

    /// <returns>A nova chave de desbloqueio.</returns>
    internal static byte[] ChangePin(string dir, string current, string pin) => Save(dir, Open(dir, current).Keys, pin);

    /// <summary>
    /// Apaga identidade, contatos, conversas, arquivos e dados do navegador. A identidade sai por último:
    /// se algo falhar no meio, o PIN antigo continua valendo e dá para repetir.
    /// </summary>
    public static void Erase(string dir)
    {
        BrowserData.Erase(dir);
        foreach (var folder in (string[])["arquivos", "historico"])
            if (Directory.Exists(Path.Combine(dir, folder))) Directory.Delete(Path.Combine(dir, folder), true);
        foreach (var village in Directory.GetFiles(dir, "vila*.dat*")) File.Delete(village);
        File.Delete(Path.Combine(dir, "contatos.dat"));
        File.Delete(Path.Combine(dir, "contatos.dat.tmp"));
        File.Delete(PathIn(dir));
    }

    // Se falhar, lança: nunca sobrescrever a identidade existente.
    private static KeyFile Read(string dir) => JsonSerializer.Deserialize(
        ProtectedData.Unprotect(File.ReadAllBytes(PathIn(dir)), Entropy, DataProtectionScope.CurrentUser), AppJson.Default.KeyFile)!;

    private static byte[] Save(string dir, Keys keys, string pin)
    {
        if (!IsValidPin(pin)) throw new ArgumentException("O PIN deve ter de 4 a 8 dígitos.");
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Derive(pin, salt, Iterations);
        using var aes = new AesGcm(key, 16);
        var file = new KeyFile
        {
            Salt = salt, Iterations = Iterations,
            Box = SealedBox.Seal(aes, JsonSerializer.SerializeToUtf8Bytes(keys, AppJson.Default.Keys), "keys"),
        };
        SealedBox.WriteAtomic(PathIn(dir), ProtectedData.Protect(
            JsonSerializer.SerializeToUtf8Bytes(file, AppJson.Default.KeyFile), Entropy, DataProtectionScope.CurrentUser));
        return key;
    }

    private static byte[] Derive(string pin, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA512, 32);

    private static Keys Unwrap(KeyFile file, byte[] key)
    {
        if (file.Box is null || key.Length != 32) throw new WrongPinException();
        using var aes = new AesGcm(key, 16);
        try { return JsonSerializer.Deserialize(SealedBox.Open(aes, file.Box, "keys"), AppJson.Default.Keys)!; }
        catch (AuthenticationTagMismatchException) { throw new WrongPinException(); }
    }
}

/// <summary>Formato: nonce (12) | tag (16) | texto cifrado. O contexto impede trocar um registro por outro.</summary>
internal static class SealedBox
{
    public const int Overhead = 28;

    public static byte[] Seal(AesGcm aes, ReadOnlySpan<byte> plaintext, string context)
    {
        var box = new byte[Overhead + plaintext.Length];
        RandomNumberGenerator.Fill(box.AsSpan(0, 12));
        lock (aes) aes.Encrypt(box.AsSpan(0, 12), plaintext, box.AsSpan(28), box.AsSpan(12, 16), System.Text.Encoding.UTF8.GetBytes(context));
        return box;
    }

    public static byte[] Open(AesGcm aes, ReadOnlySpan<byte> box, string context)
    {
        if (box.Length < Overhead) throw new CryptographicException("Registro inválido.");
        var plaintext = new byte[box.Length - Overhead];
        lock (aes) aes.Decrypt(box[..12], box[28..], box[12..28], plaintext, System.Text.Encoding.UTF8.GetBytes(context));
        return plaintext;
    }

    public static void WriteAtomic(string path, byte[] data)
    {
        using (var file = File.Create(path + ".tmp")) { file.Write(data); file.Flush(true); }
        File.Move(path + ".tmp", path, true);
    }
}
