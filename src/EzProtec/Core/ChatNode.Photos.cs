using System.IO;

namespace EzProtec.Core;

/// <summary>
/// Foto de perfil: cada um manda a sua a quem se conecta ("photo"), e de novo quando troca. Sem conteúdo, quer dizer
/// que a pessoa está sem foto.
/// Foto de grupo: qualquer participante troca, e todos repassam. Primeiro vai só um aviso com a revisão e o hash
/// ("gphoto" sem conteúdo); quem não tem essa foto a pede ("gpget") e recebe "gphoto" com o conteúdo.
/// Versões que não conhecem estas mensagens as ignoram.
/// </summary>
public sealed partial class ChatNode
{
    /// <summary>Cabe com folga em um quadro do <see cref="SecureChannel"/>, mesmo em Base64.</summary>
    public const int MaxPhoto = 64 * 1024;

    // Null enquanto não se sabe se há foto: nada é enviado.
    private volatile byte[]? _photo;

    /// <summary>Quem enviou e a imagem, ainda não conferida; vazia se a pessoa removeu a foto.</summary>
    public event Action<string, byte[]>? PhotoReceived;
    /// <summary>A foto do grupo mudou, aqui ou por outro participante. Está em <see cref="ChatStore.GroupPhoto"/>.</summary>
    public event Action<string>? GroupPhotoChanged;

    /// <summary>Define a foto do usuário (vazia para nenhuma) e a envia a quem está on-line.</summary>
    public Task SetPhotoAsync(byte[] photo)
    {
        if (photo.Length > MaxPhoto) throw new ArgumentException("Foto grande demais.");
        _photo = photo;
        Link[] links;
        lock (_links) links = [.. _links.Values.SelectMany(l => l)];
        return Task.WhenAll(links.Select(SendPhotoAsync));
    }

    private Task SendPhotoAsync(Link link) => _photo is { } photo ? TrySendAsync(link, new Envelope("photo", Bytes: photo)) : Task.CompletedTask;

    private async Task TrySendAsync(Link link, Envelope envelope)
    {
        try { await SendAsync(link, envelope); }
        catch (Exception e) when (IsLinkFailure(e)) { link.Channel.Dispose(); }
    }

    // ---------- Foto do grupo ----------

    /// <summary>Troca a foto do grupo (vazia para nenhuma) para todos os participantes.</summary>
    public void SetGroupPhoto(string groupId, byte[] photo)
    {
        if (photo.Length > MaxPhoto) throw new ArgumentException("Foto grande demais.");
        if (_store.FindGroup(groupId) is not { } group || !_store.IsActive(group))
            throw new InvalidOperationException("Você não participa mais deste grupo.");
        _store.SetGroupPhoto(groupId, photo);
        SpreadGroupPhoto(groupId);
    }

    private void SpreadGroupPhoto(string groupId)
    {
        GroupPhotoChanged?.Invoke(groupId);
        foreach (var member in _store.FindGroup(groupId)?.Members ?? [])
            if (member.Id != _store.Identity.Id) _ = FlushAsync(member.Id);
    }

    /// <summary>Avisa quais fotos de grupo este computador tem. Chamado com a fila do contato reservada.</summary>
    private async Task AnnounceGroupPhotosAsync(string id, Link link)
    {
        foreach (var group in _store.Groups)
            // A revisão do grupo entra na marca para avisar de novo quem saiu e voltou.
            if (SharesGroup(id, group.Id) && _store.GroupPhoto(group.Id) is { } photo
                && link.Sent.Add($"{group.Id}:foto:{group.Revision}:{photo.Revision}:{photo.Hash}"))
                await SendAsync(link, new Envelope("gphoto", photo.Hash, Ts: photo.Revision, Group: group.Id));
    }

    private bool SharesGroup(string id, string groupId) =>
        _store.FindGroup(groupId) is { } group && _store.IsActive(group) && group.Has(id);

    private void OnGroupPhoto(string id, Link link, Envelope e)
    {
        if (!SharesGroup(id, e.Group!)) return;
        var revision = (int)e.Ts;
        var data = e.Bytes ?? []; // sem conteúdo chega como vazio, não como null; numa remoção, o hash também vem vazio
        if (data.Length == 0 && e.Id is { Length: > 0 })
        {
            if (_store.IsNewerGroupPhoto(e.Group!, revision, e.Id)) _ = TrySendAsync(link, new Envelope("gpget", Group: e.Group));
            return;
        }
        if (data.Length > 0 && !IsJpeg(data)) return;
        try { if (!_store.AcceptGroupPhoto(e.Group!, new GroupPhoto(revision, data))) return; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return; } // fica a de antes; tenta na próxima conexão
        SpreadGroupPhoto(e.Group!);
    }

    private void ServeGroupPhoto(string id, Link link, string groupId)
    {
        if (SharesGroup(id, groupId) && _store.GroupPhoto(groupId) is { Data.Length: > 0 } photo)
            _ = TrySendAsync(link, new Envelope("gphoto", photo.Hash, Ts: photo.Revision, Group: groupId, Bytes: photo.Data));
    }

    /// <summary>Só JPEG é aceito, que é o que enviamos.</summary>
    internal static bool IsJpeg(byte[] data) => data.AsSpan().StartsWith((byte[])[0xFF, 0xD8, 0xFF]);
}
