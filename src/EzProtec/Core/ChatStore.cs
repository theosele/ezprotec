using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EzProtec.Core;

public sealed class Contact
{
    public string Id { get; set; } = "";
    /// <summary>Falso para quem só foi visto na rede e ainda não foi adicionado pelo usuário.</summary>
    public bool Added { get; set; }
    public string Name { get; set; } = "";
    public bool Verified { get; set; }
    public int Unread { get; set; }
    /// <summary>Endereço "ip:porta" digitado pelo usuário, para redes sem broadcast entre si.</summary>
    public string? ManualEndpoint { get; set; }

    /// <summary>Maior sequência de rebatidas no pong com este contato.</summary>
    public int PongBest { get; set; }
    public int PongWins { get; set; }
    public int PongLosses { get; set; }
}

public sealed record ChatMessage(string Id, bool Mine, string Text, long Ts)
{
    /// <summary>Em grupos, só quando todos receberam.</summary>
    public bool Delivered { get; set; }
    /// <summary>Quem escreveu, nas mensagens recebidas em grupo.</summary>
    public string? From { get; init; }
    public Attachment? File { get; init; }
    /// <summary>É o convite para esta partida de UNO; o texto só aparece em versões antigas.</summary>
    public string? Uno { get; init; }
    /// <summary>Em mensagens enviadas a um grupo: para quem foi e quem ainda não recebeu.</summary>
    public string[] To { get; init; } = [];
    public string[] Waiting { get; set; } = [];
}

/// <summary>
/// Perfil local. A chave de armazenamento fica no <see cref="Vault"/>;
/// contatos, grupos, histórico e arquivos usam AES-256-GCM.
/// </summary>
public sealed partial class ChatStore
{
    private const int MaxContacts = 1000;

    internal sealed class State
    {
        public string MyName { get; set; } = "";
        // Até a 0.3.0 havia "Notifications", desligado por padrão; o nome novo faz todos voltarem ao padrão ligado.
        public bool NotificationsOff { get; set; }
        /// <summary>Textos escolhidos para as notificações; vazios para os padrões.</summary>
        public string NotifyMessage { get; set; } = "";
        public string NotifyInvite { get; set; } = "";
        public bool StartupOff { get; set; }
        public bool BrowserPrivate { get; set; }
        public int VillageFade { get; set; }
        public int VillageTips { get; set; }
        public bool VillageWindowed { get; set; }
        public bool VillageFull { get; set; }
        /// <summary>O mundo com amigos em que se jogou por último; vazio para a vila só deste computador.</summary>
        public string VillageLast { get; set; } = "";
        public int UnoFade { get; set; }
        public int[]? UnoPlace { get; set; }
        /// <summary>Null para o repositório padrão.</summary>
        public string? UpdateSource { get; set; }
        public List<Contact> Contacts { get; set; } = [];
        public List<Group> Groups { get; set; } = [];
    }
    /// <param name="Peer">Em grupos: quem escreveu a mensagem ou quem confirmou o recebimento.</param>
    internal sealed record Record(string Kind, string Id, bool Mine = false, string Text = "", long Ts = 0,
        string? Peer = null, string[]? To = null, Attachment? File = null, string? Uno = null);

    private readonly Lock _gate = new();
    private readonly string _dir;
    private readonly AesGcm _aes;
    private readonly byte[] _fileNameKey;
    private readonly State _state;
    private readonly Dictionary<string, List<ChatMessage>> _history = [];

    public Identity Identity { get; }
    public string Folder => _dir;

    /// <summary>Reabre os dados sem o PIN. Só fica na memória; serve para reiniciar ao atualizar.</summary>
    public byte[] UnlockKey { get; private set; }

    private ChatStore(string dir, Vault.Keys keys, byte[] unlockKey)
    {
        _dir = dir;
        UnlockKey = unlockKey;
        Identity = Identity.FromPkcs8(keys.Identity);
        _aes = new AesGcm(keys.Storage, 16);
        _fileNameKey = HMACSHA256.HashData(keys.Storage, "ezchat file names"u8);
        var path = StatePath;
        _state = File.Exists(path)
            ? JsonSerializer.Deserialize(Unseal(File.ReadAllBytes(path), "state"), AppJson.Default.State)!
            : new State();
    }

    private string StatePath => Path.Combine(_dir, "contatos.dat");
    private string HistoryPath(string contactId) => Path.Combine(_dir, "historico", contactId + ".dat");

    /// <summary>Abre ou cria o perfil. Lança <see cref="WrongPinException"/> se o PIN não conferir.</summary>
    public static ChatStore Open(string dir, string pin)
    {
        CreateFolders(dir);
        var (keys, unlockKey) = Vault.Open(dir, pin);
        return new ChatStore(dir, keys, unlockKey);
    }

    public static ChatStore OpenWithKey(string dir, byte[] unlockKey)
    {
        CreateFolders(dir);
        return new ChatStore(dir, Vault.OpenWithKey(dir, unlockKey), unlockKey);
    }

    private static void CreateFolders(string dir)
    {
        Directory.CreateDirectory(Path.Combine(dir, "historico"));
        var files = Directory.CreateDirectory(Path.Combine(dir, "arquivos"));
        foreach (var partial in files.GetFiles("*.parte"))
        {
            try { partial.Delete(); } catch (IOException) { /* em uso */ }
        }
    }

    public bool IsPin(string pin)
    {
        try { Vault.Open(_dir, pin); return true; }
        catch (WrongPinException) { return false; }
    }

    public void ChangePin(string current, string pin) => UnlockKey = Vault.ChangePin(_dir, current, pin);

    public string MyName
    {
        get { lock (_gate) return _state.MyName; }
        set { lock (_gate) { _state.MyName = CleanName(value); SaveState(); } }
    }

    /// <summary>Notificações do Windows. Aparecem em capturas de tela, por isso nunca levam nome nem texto.</summary>
    public bool Notifications
    {
        get { lock (_gate) return !_state.NotificationsOff; }
        set { lock (_gate) { _state.NotificationsOff = !value; SaveState(); } }
    }

    public const int MaxNotifyText = 120;
    public const string DefaultNotifyMessage = "Você recebeu uma nova mensagem.", DefaultNotifyInvite = "Você recebeu um convite para jogar.";

    /// <summary>Textos das notificações; vazio usa o padrão.</summary>
    public (string Message, string Invite) NotifyTexts
    {
        get { lock (_gate) return (_state.NotifyMessage, _state.NotifyInvite); }
        set { lock (_gate) { (_state.NotifyMessage, _state.NotifyInvite) = (value.Message.Trim(), value.Invite.Trim()); SaveState(); } }
    }

    private string NotifyIconPath => Path.Combine(_dir, "arquivos", "icone-notificacao.dat");

    /// <summary>Imagem escolhida para as notificações, ou null para o ícone do programa.</summary>
    internal MemoryStream? NotifyIcon => ReadSealed(NotifyIconPath, "notify-icon");

    internal void SetNotifyIcon(byte[]? png)
    {
        if (png is null) File.Delete(NotifyIconPath);
        else WriteSealed(NotifyIconPath, "notify-icon", png);
    }

    /// <summary>Abrir junto com o Windows.</summary>
    public bool OpenAtStartup
    {
        get { lock (_gate) return !_state.StartupOff; }
        set { lock (_gate) { _state.StartupOff = !value; SaveState(); } }
    }

    /// <summary>Navegador sem salvar nada. Mudar por <see cref="BrowserData.SetPrivateAsync"/>, que também apaga os dados.</summary>
    public bool BrowserPrivate
    {
        get { lock (_gate) return _state.BrowserPrivate; }
        set { lock (_gate) { _state.BrowserPrivate = value; SaveState(); } }
    }

    /// <summary>Repositório do GitHub de onde vêm as atualizações, como "dono/repositório".</summary>
    public string UpdateSource
    {
        get { lock (_gate) return _state.UpdateSource ?? GitHubRelease.DefaultSource; }
        set { lock (_gate) { _state.UpdateSource = value == GitHubRelease.DefaultSource ? null : value; SaveState(); } }
    }

    public List<Contact> Contacts { get { lock (_gate) return [.. _state.Contacts]; } }

    public Contact? Find(string id) { lock (_gate) return _state.Contacts.Find(c => c.Id == id); }

    /// <summary>Cria ou atualiza o contato. Retorna false se o limite de contatos foi atingido.</summary>
    public bool Upsert(string id, string name, string? manualEndpoint)
    {
        lock (_gate)
        {
            var contact = _state.Contacts.Find(c => c.Id == id);
            if (contact is null)
            {
                if (_state.Contacts.Count >= MaxContacts) return false;
                _state.Contacts.Add(contact = new Contact { Id = id });
            }
            name = CleanName(name);
            contact.Name = name.Length > 0 ? name : "Sem nome";
            if (manualEndpoint is not null) { contact.ManualEndpoint = manualEndpoint; contact.Added = true; }
            SaveState();
            return true;
        }
    }

    public void SetVerified(string id, bool verified) => Change(id, c => c.Verified = verified);
    public void AddContact(string id) => Change(id, c => c.Added = true);
    public void RemoveContact(string id) => Change(id, c => { c.Added = false; c.ManualEndpoint = null; });
    public void SavePongBest(string id, int rally) => Change(id, c => c.PongBest = Math.Max(c.PongBest, rally));
    public void AddPongResult(string id, bool won) => Change(id, c => { if (won) c.PongWins++; else c.PongLosses++; });
    public void MarkRead(string id) => SetUnread(id, _ => 0);

    private void SetUnread(string id, Func<int, int> change)
    {
        lock (_gate)
        {
            if (FindGroup(id) is { } group) { group.Unread = change(group.Unread); SaveState(); }
            else Change(id, c => c.Unread = change(c.Unread));
        }
    }

    private void Change(string id, Action<Contact> change)
    {
        lock (_gate)
        {
            if (_state.Contacts.Find(c => c.Id == id) is not { } contact) return;
            change(contact);
            SaveState();
        }
    }

    public List<ChatMessage> Messages(string id) { lock (_gate) return [.. Load(id)]; }

    /// <summary>Grava a mensagem em disco. Retorna false se ela já existia (reenvio).</summary>
    public bool Add(string contactId, ChatMessage message)
    {
        lock (_gate)
        {
            var list = Load(contactId);
            if (list.Exists(m => m.Id == message.Id && m.Mine == message.Mine && m.From == message.From)) return false;
            Append(contactId, new Record("msg", message.Id, message.Mine, message.Text, message.Ts,
                message.From, message.To.Length > 0 ? message.To : null, message.File, message.Uno));
            list.Add(message);
            if (!message.Mine) SetUnread(contactId, n => n + 1);
            return true;
        }
    }

    /// <param name="by">Em grupos, quem confirmou.</param>
    public bool MarkDelivered(string conversationId, string messageId, string? by = null)
    {
        lock (_gate)
        {
            var message = Load(conversationId).Find(m => m.Mine && m.Id == messageId);
            if (message is null || message.Delivered || (by is not null && !message.Waiting.Contains(by))) return false;
            Append(conversationId, new Record("ack", messageId, Peer: by));
            ApplyAck(message, by);
            return true;
        }
    }

    private static void ApplyAck(ChatMessage message, string? by)
    {
        if (by is not null) message.Waiting = [.. message.Waiting.Where(id => id != by)];
        message.Delivered = by is null || message.Waiting.Length == 0;
    }

    /// <summary>Mensagens enviadas e ainda não entregues; quem saiu do grupo não conta.</summary>
    public int CountWaiting(string conversationId)
    {
        lock (_gate)
        {
            var group = FindGroup(conversationId);
            return Load(conversationId).Count(m => m.Mine && !m.Delivered && (group is null || m.Waiting.Any(group.Has)));
        }
    }

    public void ClearHistory(string contactId)
    {
        lock (_gate)
        {
            var removed = Load(contactId);
            File.Delete(HistoryPath(contactId));
            _history[contactId] = [];
            MarkRead(contactId);
            DeleteFilesOf(removed);
        }
    }

    private List<ChatMessage> Load(string id)
    {
        if (_history.TryGetValue(id, out var list)) return list;
        list = [];
        var path = HistoryPath(id);
        if (File.Exists(path))
        {
            var data = File.ReadAllBytes(path);
            var pos = 0;
            try
            {
                while (pos < data.Length)
                {
                    var length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos));
                    var record = JsonSerializer.Deserialize(
                        Unseal(data.AsSpan(pos + 4, length), id), AppJson.Default.Record)!;
                    if (record.Kind == "msg")
                        list.Add(new ChatMessage(record.Id, record.Mine, record.Text, record.Ts)
                        {
                            From = record.Peer, File = record.File, Uno = record.Uno, To = record.To ?? [], Waiting = record.To ?? [],
                        });
                    else if (list.Find(m => m.Mine && m.Id == record.Id) is { } acked)
                        ApplyAck(acked, record.Peer);
                    pos += 4 + length;
                }
            }
            catch (Exception e) when (e is ArgumentException or CryptographicException or JsonException)
            {
                // Fim truncado (queda de energia) ou corrompido: guarda uma cópia e segue do último registro bom.
                File.Copy(path, $"{path}.corrompido-{DateTime.Now:yyyyMMddHHmmss}", true);
                using var file = File.OpenWrite(path);
                file.SetLength(pos);
            }
        }
        return _history[id] = list;
    }

    private void Append(string id, Record record)
    {
        var box = Seal(JsonSerializer.SerializeToUtf8Bytes(record, AppJson.Default.Record), id);
        var entry = new byte[4 + box.Length];
        BinaryPrimitives.WriteInt32LittleEndian(entry, box.Length);
        box.CopyTo(entry, 4);
        using var file = new FileStream(HistoryPath(id), FileMode.Append, FileAccess.Write);
        file.Write(entry);
        file.Flush(true);
    }

    internal SealedStream CreateSealed(string path, string context) => SealedStream.Create(_aes, path, context);
    internal SealedStream OpenSealed(string path, string context) => SealedStream.OpenRead(_aes, path, context);

    private void SaveState() =>
        SealedBox.WriteAtomic(StatePath, Seal(JsonSerializer.SerializeToUtf8Bytes(_state, AppJson.Default.State), "state"));

    private byte[] Seal(byte[] plaintext, string context) => SealedBox.Seal(_aes, plaintext, context);
    private byte[] Unseal(ReadOnlySpan<byte> box, string context) => SealedBox.Open(_aes, box, context);

    /// <summary>Remove controles e caracteres invisíveis, usados para imitar o nome de outra pessoa.</summary>
    public static string CleanName(string? name)
    {
        var clean = new StringBuilder();
        foreach (var rune in (name ?? "").EnumerateRunes())
        {
            if (IsInvisible(rune)) continue;
            if (clean.Length + rune.Utf16SequenceLength > 40) break;
            clean.Append(rune);
        }
        return clean.ToString().Trim();
    }

    internal static bool IsInvisible(Rune rune) => Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.Control
        or System.Globalization.UnicodeCategory.Format
        or System.Globalization.UnicodeCategory.PrivateUse
        or System.Globalization.UnicodeCategory.OtherNotAssigned;
}

// Serialização gerada na compilação: dispensa reflexão e permite o executável nativo.
[JsonSerializable(typeof(Vault.KeyFile))]
[JsonSerializable(typeof(Vault.Keys))]
[JsonSerializable(typeof(ChatStore.GroupInfo))]
[JsonSerializable(typeof(ChatStore.State))]
[JsonSerializable(typeof(ChatStore.Record))]
[JsonSerializable(typeof(ChatNode.Envelope))]
[JsonSerializable(typeof(Uno.UnoView))]
[JsonSerializable(typeof(Uno.UnoMove))]
internal sealed partial class AppJson : JsonSerializerContext;
