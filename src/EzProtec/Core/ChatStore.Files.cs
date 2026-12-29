using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace EzProtec.Core;

/// <summary>Arquivo citado em uma mensagem. O conteúdo é identificado pelo SHA-256.</summary>
public sealed record Attachment(string Name, long Size, string Hash)
{
    public const long MaxSize = 200L * 1024 * 1024;

    public bool IsImage => Path.GetExtension(Name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp";

    internal bool IsValid => Name == CleanName(Name) && Size is > 0 and <= MaxSize
        && Hash is { Length: 64 } && Hash.All(char.IsAsciiHexDigitLower);

    /// <summary>
    /// Só o nome, sem pasta e sem caracteres invisíveis, que fariam "exe.jpg" parecer o que não é.
    /// </summary>
    public static string CleanName(string? name)
    {
        var clean = new StringBuilder();
        foreach (var rune in (name ?? "").Split('\\', '/')[^1].EnumerateRunes())
        {
            if (ChatStore.IsInvisible(rune)) continue;
            clean.Append(rune.IsBmp && Path.GetInvalidFileNameChars().Contains((char)rune.Value) ? "_" : rune.ToString());
        }
        var text = clean.ToString().Trim().TrimEnd('.', ' ');
        if (text.Length > 120)
        {
            var extension = Path.GetExtension(text);
            if (extension.Length > 20) extension = "";
            text = text[..(120 - extension.Length)].TrimEnd('.', ' ') + extension;
        }
        return text == "" ? "arquivo" : text;
    }
}

public sealed partial class ChatStore
{
    internal const int ChunkSize = 64 * 1024;

    // O nome no disco não é o SHA-256 em si, para não revelar que um arquivo conhecido passou por aqui.
    private string FilePath(string hash) =>
        Path.Combine(_dir, "arquivos", Convert.ToHexStringLower(HMACSHA256.HashData(_fileNameKey, Encoding.ASCII.GetBytes(hash))) + ".dat");

    public bool HasFile(Attachment file) => File.Exists(FilePath(file.Hash));

    /// <summary>Guarda uma cópia cifrada, para poder enviar mesmo que o original mude ou seja apagado.</summary>
    public Attachment Import(Stream source, string name)
    {
        using var writer = new FileWriter(this);
        var buffer = new byte[ChunkSize];
        for (int n; (n = source.Read(buffer)) > 0;)
        {
            if (writer.Length + n > Attachment.MaxSize) throw new InvalidOperationException($"O arquivo passa do limite de {Attachment.MaxSize / 1024 / 1024} MB.");
            writer.Write(buffer.AsSpan(0, n));
        }
        if (writer.Length == 0) throw new InvalidOperationException("O arquivo está vazio.");
        return new Attachment(Attachment.CleanName(name), writer.Length, writer.Finish(null)!);
    }

    /// <summary>Conteúdo decifrado, em blocos. Lança se o arquivo foi alterado ou está incompleto.</summary>
    public IEnumerable<byte[]> ReadFile(Attachment file)
    {
        using var stream = File.OpenRead(FilePath(file.Hash));
        var salt = new byte[16];
        stream.ReadExactly(salt);
        var context = Convert.ToHexStringLower(salt);
        long read = 0;
        for (var index = 0; read < file.Size; index++)
        {
            var box = new byte[SealedBox.Overhead + (int)Math.Min(ChunkSize, file.Size - read)];
            stream.ReadExactly(box);
            var chunk = SealedBox.Open(_aes, box, $"file:{context}:{index}");
            read += chunk.Length;
            yield return chunk;
        }
    }

    internal FileWriter CreateFile() => new(this);

    /// <summary>Apaga os arquivos citados só nas mensagens dadas.</summary>
    private void DeleteFilesOf(IEnumerable<ChatMessage> removed)
    {
        var hashes = removed.Where(m => m.File is not null).Select(m => m.File!.Hash).ToHashSet();
        if (hashes.Count == 0) return;
        foreach (var id in _state.Contacts.Select(c => c.Id).Concat(_state.Groups.Select(g => g.Id)))
            foreach (var message in Load(id))
                if (message.File is not null) hashes.Remove(message.File.Hash);
        foreach (var hash in hashes)
        {
            try { File.Delete(FilePath(hash)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* em uso; continua cifrado */ }
        }
    }

    /// <summary>Grava em blocos cifrados. Sem <see cref="Finish"/>, nada fica no disco.</summary>
    internal sealed class FileWriter : IDisposable
    {
        private readonly ChatStore _store;
        private readonly string _temp;
        private readonly FileStream _file;
        private readonly string _context;
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly byte[] _pending = new byte[ChunkSize];
        private int _count, _index;

        public long Length { get; private set; }

        public FileWriter(ChatStore store)
        {
            _store = store;
            var folder = Path.Combine(store._dir, "arquivos");
            Directory.CreateDirectory(folder);
            _temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".parte");
            _file = File.Create(_temp);
            var salt = RandomNumberGenerator.GetBytes(16);
            _file.Write(salt);
            _context = Convert.ToHexStringLower(salt);
        }

        public void Write(ReadOnlySpan<byte> data)
        {
            _hash.AppendData(data);
            Length += data.Length;
            while (data.Length > 0)
            {
                var n = Math.Min(data.Length, ChunkSize - _count);
                data[..n].CopyTo(_pending.AsSpan(_count));
                data = data[n..];
                if ((_count += n) == ChunkSize) Flush();
            }
        }

        private void Flush()
        {
            if (_count == 0) return;
            _file.Write(SealedBox.Seal(_store._aes, _pending.AsSpan(0, _count), $"file:{_context}:{_index++}"));
            _count = 0;
        }

        /// <returns>O SHA-256, ou null (e nada é guardado) se for diferente do esperado.</returns>
        public string? Finish(string? expected)
        {
            Flush();
            _file.Flush(true);
            _file.Dispose();
            var hash = Convert.ToHexStringLower(_hash.GetHashAndReset());
            if (expected is not null && hash != expected) return null;
            if (!File.Exists(_store.FilePath(hash))) File.Move(_temp, _store.FilePath(hash));
            return hash;
        }

        public void Dispose()
        {
            _file.Dispose();
            _hash.Dispose();
            try { File.Delete(_temp); } catch (IOException) { /* limpo na próxima abertura */ }
        }
    }
}
