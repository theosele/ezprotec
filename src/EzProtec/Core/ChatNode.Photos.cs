namespace EzProtec.Core;

/// <summary>
/// Foto de perfil: cada um manda a sua a quem se conecta ("photo"), e de novo quando troca. Sem conteúdo, quer dizer
/// que a pessoa está sem foto. Versões que não conhecem esta mensagem a ignoram.
/// </summary>
public sealed partial class ChatNode
{
    /// <summary>Cabe com folga em um quadro do <see cref="SecureChannel"/>, mesmo em Base64.</summary>
    public const int MaxPhoto = 64 * 1024;

    // Null enquanto não se sabe se há foto: nada é enviado.
    private volatile byte[]? _photo;

    /// <summary>Quem enviou e a imagem, ainda não conferida; vazia se a pessoa removeu a foto.</summary>
    public event Action<string, byte[]>? PhotoReceived;

    /// <summary>Define a foto do usuário (vazia para nenhuma) e a envia a quem está on-line.</summary>
    public Task SetPhotoAsync(byte[] photo)
    {
        if (photo.Length > MaxPhoto) throw new ArgumentException("Foto grande demais.");
        _photo = photo;
        Link[] links;
        lock (_links) links = [.. _links.Values.SelectMany(l => l)];
        return Task.WhenAll(links.Select(SendPhotoAsync));
    }

    private async Task SendPhotoAsync(Link link)
    {
        if (_photo is not { } photo) return;
        try { await SendAsync(link, new Envelope("photo", Bytes: photo)); }
        catch (Exception e) when (IsLinkFailure(e)) { link.Channel.Dispose(); }
    }
}
