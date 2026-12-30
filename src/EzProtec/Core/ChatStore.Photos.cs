using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace EzProtec.Core;

/// <summary>
/// Foto de um grupo, igual para todos. A revisão aumenta a cada troca; se duas pessoas trocarem ao mesmo tempo,
/// o hash desempata, e todos ficam com a mesma.
/// </summary>
/// <param name="Data">Vazia se alguém removeu a foto.</param>
public sealed record GroupPhoto(int Revision, byte[] Data)
{
    public string Hash { get; } = Data.Length == 0 ? "" : Convert.ToHexStringLower(SHA256.HashData(Data));
}

public sealed partial class ChatStore
{
    // Nenhum grupo troca tanto de foto; sem isto, um participante poderia mandar o maior número e impedir novas trocas.
    private const int MaxPhotoJump = 1000;

    private readonly Dictionary<string, GroupPhoto?> _groupPhotos = [];

    private string GroupPhotoPath(string id) => Path.Combine(_dir, "arquivos", $"foto-grupo-{id}.dat");
    private static string GroupPhotoContext(string id) => "group-photo:" + id;

    /// <summary>Null se ninguém escolheu uma foto para o grupo até agora, ou se ela não pôde ser lida agora.</summary>
    public GroupPhoto? GroupPhoto(string id) => TryGroupPhoto(id, out var photo) ? photo : null;

    /// <summary>Falso se o arquivo existe, mas está ocupado: a foto não é conhecida agora, e vale tentar de novo depois.</summary>
    internal bool TryGroupPhoto(string id, out GroupPhoto? photo)
    {
        lock (_gate)
        {
            if (_groupPhotos.TryGetValue(id, out photo)) return true;
            try
            {
                if (File.Exists(GroupPhotoPath(id)))
                {
                    using var data = new MemoryStream();
                    using (var file = OpenSealed(GroupPhotoPath(id), GroupPhotoContext(id))) file.CopyTo(data);
                    if (data.ToArray() is { Length: >= 4 } all) photo = new GroupPhoto(BinaryPrimitives.ReadInt32LittleEndian(all), all[4..]);
                }
            }
            catch (Exception e) when (e is CryptographicException or EndOfStreamException) { /* estragado: outra foto pode ocupar o lugar */ }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            _groupPhotos[id] = photo;
            return true;
        }
    }

    internal void SetGroupPhoto(string id, byte[] data)
    {
        lock (_gate)
        {
            // Sem saber a revisão atual, a troca sairia com um número antigo e os outros a ignorariam.
            if (!TryGroupPhoto(id, out var current)) throw new IOException("A foto atual do grupo está em uso por outro programa. Tente de novo em instantes.");
            SaveGroupPhoto(id, new GroupPhoto((current?.Revision ?? 0) + 1, data));
        }
    }

    internal bool IsNewerGroupPhoto(string id, int revision, string hash)
    {
        if (!TryGroupPhoto(id, out var current)) return false;
        var known = current?.Revision ?? 0;
        return revision > known ? revision - known <= MaxPhotoJump
            : current is not null && revision == known && string.CompareOrdinal(hash, current.Hash) > 0;
    }

    /// <summary>Guarda a foto que outro participante enviou. Retorna false se a atual for igual ou mais nova.</summary>
    internal bool AcceptGroupPhoto(string id, GroupPhoto photo)
    {
        lock (_gate)
        {
            if (!IsNewerGroupPhoto(id, photo.Revision, photo.Hash)) return false;
            SaveGroupPhoto(id, photo);
            return true;
        }
    }

    private void SaveGroupPhoto(string id, GroupPhoto photo)
    {
        var file = new byte[4 + photo.Data.Length];
        BinaryPrimitives.WriteInt32LittleEndian(file, photo.Revision);
        photo.Data.CopyTo(file, 4);
        WriteSealed(GroupPhotoPath(id), GroupPhotoContext(id), file);
        _groupPhotos[id] = photo;
    }

    private void DeleteGroupPhoto(string id)
    {
        File.Delete(GroupPhotoPath(id));
        _groupPhotos.Remove(id);
    }

    /// <summary>Arquivo pequeno e cifrado. Null se não existe ou não pôde ser lido.</summary>
    internal MemoryStream? ReadSealed(string path, string context)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var data = new MemoryStream();
            using var file = OpenSealed(path, context);
            file.CopyTo(data);
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return null; }
    }

    internal void WriteSealed(string path, string context, ReadOnlySpan<byte> data)
    {
        var temp = path + ".parte"; // sobras com este nome são limpas ao abrir
        using (var file = CreateSealed(temp, context))
        {
            file.Write(data);
            file.Finish();
        }
        File.Move(temp, path, true);
    }
}
