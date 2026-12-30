using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using EzProtec.Core.Uno;

namespace EzProtec.Core;

/// <summary>Pacote do pong. Não é gravado nem reenviado: só vale para quem está on-line.</summary>
public sealed record PongPacket(string Game, string Action, float[]? Data = null);

/// <summary>
/// Rede ponto a ponto, sem servidor. Um anúncio UDP em broadcast leva só o Id e a porta;
/// todo o resto, inclusive o nome, passa pelo <see cref="SecureChannel"/>.
/// Os eventos são disparados fora da thread da interface.
/// </summary>
public sealed partial class ChatNode : IDisposable
{
    public const int DefaultTcpPort = 48801;
    public const int DefaultDiscoveryPort = 48800;
    public const int MaxText = 8000;
    private const int BeaconSize = 38;

    private static readonly TimeSpan BeaconInterval = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(8);

    internal sealed record Envelope(string Type, string? Id = null, string? Text = null, long Ts = 0, float[]? Data = null,
        string? Group = null, Attachment? File = null, byte[]? Bytes = null, SignedGroup? Signed = null, string? Uno = null);

    private sealed class Link(SecureChannel channel)
    {
        public SecureChannel Channel => channel;
        public HashSet<string> Sent { get; } = [];
        /// <summary>O último pacote dos jogos; o seguinte espera por ele, para chegarem na ordem.</summary>
        public Task Game { get; set; } = Task.CompletedTask;
        /// <summary>Arquivos pedidos pelo outro lado, enviados dois por vez.</summary>
        public HashSet<string> Serving { get; } = [];
        public SemaphoreSlim ServeGate { get; } = new(2, 2);
    }

    private readonly ChatStore _store;
    private readonly int _discoveryPort;
    private readonly CancellationTokenSource _stop = new();
    // Pode haver mais de um link por contato (os dois discaram juntos); usa-se o mais recente.
    private readonly Dictionary<string, List<Link>> _links = [];
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _outbox = new();
    private readonly ConcurrentDictionary<string, bool> _dialing = new();
    private readonly ConcurrentDictionary<string, long> _waitingSince = new();
    private readonly SemaphoreSlim _pendingInbound = new(64, 64);
    private readonly byte[] _myId;
    private TcpListener? _listener;
    private Socket? _udp;

    public event Action<string>? ContactChanged;
    public event Action<string, ChatMessage>? MessageAdded;
    public event Action<string, string>? MessageDelivered;
    public event Action<string, PongPacket>? PongReceived;

    public int TcpPort { get; private set; }
    /// <summary>Preenchido se a descoberta automática não pôde ser iniciada.</summary>
    public string? DiscoveryError { get; private set; }

    public ChatNode(ChatStore store, int discoveryPort = DefaultDiscoveryPort)
    {
        _store = store;
        _discoveryPort = discoveryPort;
        _myId = Convert.FromHexString(store.Identity.Id);
    }

    /// <param name="discovery">Falso desliga os anúncios (usado nos testes).</param>
    public void Start(int preferredPort = DefaultTcpPort, bool discovery = true)
    {
        try { _listener = Listen(preferredPort); }
        catch (SocketException) { _listener = Listen(0); }
        TcpPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoop(_listener);
        _ = ManualLoop();

        if (!discovery) return;
        try
        {
            _udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
            _udp.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udp.Bind(new IPEndPoint(IPAddress.Any, _discoveryPort));
            _ = BeaconSendLoop(_udp);
            _ = BeaconReceiveLoop(_udp);
        }
        catch (SocketException e) { DiscoveryError = e.Message; }
    }

    private static TcpListener Listen(int port)
    {
        var listener = new TcpListener(IPAddress.Any, port) { ExclusiveAddressUse = true };
        listener.Start();
        return listener;
    }

    public bool IsOnline(string id) { lock (_links) return _links.ContainsKey(id); }

    /// <summary>Guarda a mensagem e a envia já, ou assim que o contato ficar on-line.</summary>
    public void Send(string conversationId, string text, Attachment? file = null, string? uno = null)
    {
        if (text.Length > MaxText || (text.Length == 0 && file is null)) throw new ArgumentException("Tamanho de mensagem inválido.");
        var message = new ChatMessage(Guid.NewGuid().ToString("N"), true, text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) { File = file, Uno = uno };
        if (ChatStore.IsGroup(conversationId))
        {
            if (_store.FindGroup(conversationId) is not { } group || !_store.IsActive(group))
                throw new InvalidOperationException("Você não participa mais deste grupo.");
            string[] to = [.. group.Members.Select(m => m.Id).Where(id => id != _store.Identity.Id)];
            message = message with { To = to, Waiting = to, Delivered = to.Length == 0 };
        }
        else _store.AddContact(conversationId);
        _store.Add(conversationId, message);
        MessageAdded?.Invoke(conversationId, message);
        if (message.To.Length == 0) _ = FlushAsync(conversationId);
        foreach (var id in message.To) _ = FlushAsync(id);
    }

    /// <summary>Envia já, ou descarta se o contato estiver off-line.</summary>
    public async Task SendPongAsync(string contactId, PongPacket packet)
    {
        Link? link;
        lock (_links) link = _links.TryGetValue(contactId, out var list) ? list[^1] : null;
        if (link is null) return;
        try { await SendAsync(link, new Envelope("pong", packet.Game, packet.Action, Data: packet.Data)); }
        catch (Exception e) when (IsLinkFailure(e)) { link.Channel.Dispose(); }
    }

    public async Task RenameAsync(string name)
    {
        _store.MyName = name;
        Link[] links;
        lock (_links) links = [.. _links.Values.SelectMany(l => l)];
        await Task.WhenAll(links.Select(async link =>
        {
            try { await SendAsync(link, new Envelope("hello", Text: _store.MyName)); }
            catch (Exception e) when (IsLinkFailure(e)) { link.Channel.Dispose(); }
        }));
    }

    /// <summary>Conecta por endereço e guarda-o para reconectar sozinho depois.</summary>
    public async Task<string> ConnectAsync(IPEndPoint endpoint)
    {
        if (!IsPrivate(endpoint.Address))
            throw new InvalidOperationException("Só são aceitos endereços da rede interna.");
        var channel = await DialAsync(endpoint, null);
        if (channel.RemoteId == _store.Identity.Id)
        {
            channel.Dispose();
            throw new InvalidOperationException("Este é o endereço do seu próprio computador.");
        }
        _ = RunLinkAsync(channel, endpoint.ToString());
        return channel.RemoteId;
    }

    // ---------- Conexões ----------

    private async Task<SecureChannel> DialAsync(IPEndPoint endpoint, string? expectedId)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(HandshakeTimeout);
        var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        try
        {
            await client.ConnectAsync(endpoint, timeout.Token);
            return await SecureChannel.HandshakeAsync(client.GetStream(), _store.Identity, true, expectedId, timeout.Token);
        }
        catch { client.Dispose(); throw; }
    }

    private async Task DialInBackground(string id, IPEndPoint endpoint, string? manual)
    {
        var key = $"{id}@{endpoint}";
        if (!_dialing.TryAdd(key, true)) return;
        try { _ = RunLinkAsync(await DialAsync(endpoint, id), manual); }
        catch (Exception e) when (IsLinkFailure(e)) { /* tenta de novo no próximo anúncio */ }
        finally { _dialing.TryRemove(key, out _); }
    }

    private async Task AcceptLoop(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(_stop.Token);
                if (!IsPrivate(((IPEndPoint)client.Client.RemoteEndPoint!).Address) || !_pendingInbound.Wait(0))
                    client.Dispose();
                else
                    _ = HandleInbound(client);
            }
            catch (SocketException) { await Pause(TimeSpan.FromMilliseconds(200)); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
        }
    }

    private async Task HandleInbound(TcpClient client)
    {
        SecureChannel channel;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(HandshakeTimeout);
            client.NoDelay = true;
            channel = await SecureChannel.HandshakeAsync(client.GetStream(), _store.Identity, false, null, timeout.Token);
        }
        catch (Exception e) when (IsLinkFailure(e)) { client.Dispose(); return; }
        finally { _pendingInbound.Release(); }
        await RunLinkAsync(channel, null);
    }

    private async Task RunLinkAsync(SecureChannel channel, string? manualEndpoint)
    {
        var id = channel.RemoteId;
        var link = new Link(channel);
        using var linkStop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var registered = false;
        try
        {
            if (id == _store.Identity.Id) return;
            await SendAsync(link, new Envelope("hello", Text: _store.MyName));
            var hello = await ReceiveAsync(channel, linkStop.Token);
            if (hello.Type != "hello" || !_store.Upsert(id, hello.Text ?? "", manualEndpoint)) return;

            lock (_links)
            {
                if (!_links.TryGetValue(id, out var list)) _links[id] = list = [];
                list.Add(link);
            }
            registered = true;
            _waitingSince.TryRemove(id, out _);
            ContactChanged?.Invoke(id);
            _ = PingLoop(link, linkStop.Token);
            _ = SendPhotoAsync(link);
            _ = FlushAsync(id);

            while (true) await HandleAsync(id, link, await ReceiveAsync(channel, linkStop.Token));
        }
        catch (Exception e) when (IsLinkFailure(e)) { /* desconectou */ }
        finally
        {
            linkStop.Cancel();
            channel.Dispose();
            EndDownloads(link);
            if (registered)
            {
                lock (_links)
                {
                    _links[id].Remove(link);
                    if (_links[id].Count == 0) _links.Remove(id);
                }
                ContactChanged?.Invoke(id);
                // Se sobrou outro link, ele assume o que ficou sem confirmação.
                _ = FlushAsync(id);
            }
        }
    }

    private async Task HandleAsync(string id, Link link, Envelope e)
    {
        switch (e.Type)
        {
            case "msg" or "gmsg" when e.Id is { Length: > 0 and <= 64 } && e.File is null or { IsValid: true }
                    && (e.Text is { Length: > 0 and <= MaxText } || (e.File is not null && e.Text is null or "")):
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var message = new ChatMessage(e.Id!, false, e.File is null ? e.Text! : "", Math.Clamp(e.Ts, 0, now)) { File = e.File, Uno = e.File is null && UnoLobby.IsId(e.Uno) ? e.Uno : null };
                if (e.Type == "gmsg")
                {
                    if (e.Group is not null) await OnGroupMessage(id, link, e, message);
                    break;
                }
                // Só confirma depois de gravar; reenvios são confirmados de novo, sem duplicar.
                if (_store.Add(id, message)) MessageAdded?.Invoke(id, message);
                await SendAsync(link, new Envelope("ack", e.Id));
                break;
            case "ack" when e.Id is not null:
                if (_store.MarkDelivered(id, e.Id)) MessageDelivered?.Invoke(id, e.Id);
                break;
            case "gack" when e.Id is not null && e.Group is not null && ChatStore.IsGroup(e.Group):
                if (_store.MarkDelivered(e.Group, e.Id, id)) MessageDelivered?.Invoke(e.Group, e.Id);
                break;
            case "group" when e.Signed is not null:
                if (_store.AcceptGroup(e.Signed) is { } changed) SyncGroup(changed);
                break;
            case "gleave" when e.Group is not null:
                if (_store.RemoveMember(e.Group, id)) SyncGroup(e.Group);
                break;
            case "fget" when e.Id is { Length: 64 } && (e.Group is null || ChatStore.IsGroup(e.Group)):
                _ = Task.Run(() => ServeAsync(id, link, e.Id, e.Group));
                break;
            case "fdata" when e.Id is not null:
                OnFileData(link, e);
                break;
            case "fnone" when e.Id is not null:
                Download? missing;
                lock (_downloads) _downloads.TryGetValue(e.Id, out missing);
                if (missing?.Link == link) EndDownload(missing, "Quem enviou não tem mais este arquivo.");
                break;
            case "pong" when e.Id is { Length: > 0 and <= 64 } && e.Text is { Length: <= 16 }
                    && e.Data is (null or { Length: <= 16 }):
                PongReceived?.Invoke(id, new PongPacket(e.Id!, e.Text!, e.Data));
                break;
            case "game" when Rts.PlanetCard.IsId(e.Id ?? "") && e.Text is { Length: > 0 and <= 16 }:
                GameReceived?.Invoke(id, new Rts.GamePacket(e.Id!, e.Text, e.Ts, e.Bytes));
                break;
            case "uno" when UnoLobby.IsId(e.Id) && e.Text is { Length: > 0 and <= 16 } && e.Bytes is null or { Length: <= MaxUnoData }:
                UnoReceived?.Invoke(id, new UnoPacket(e.Id!, e.Text!, e.Bytes));
                break;
            case "photo" when e.Bytes is null or { Length: <= MaxPhoto }:
                PhotoReceived?.Invoke(id, e.Bytes ?? []);
                break;
            case "gphoto" when e.Group is not null && e.Ts is > 0 and <= int.MaxValue && e.Id is null or { Length: <= 64 }
                    && e.Bytes is null or { Length: <= MaxPhoto }:
                OnGroupPhoto(id, link, e);
                break;
            case "gpget" when e.Group is not null:
                ServeGroupPhoto(id, link, e.Group);
                break;
            case "hello":
                _store.Upsert(id, e.Text ?? "", null);
                ContactChanged?.Invoke(id);
                break;
        }
    }

    private async Task FlushAsync(string id)
    {
        var gate = _outbox.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        Link? link = null;
        try
        {
            lock (_links) link = _links.TryGetValue(id, out var list) ? list[^1] : null;
            if (link is null) return;
            foreach (var m in _store.Messages(id).Where(m => m.Mine && !m.Delivered))
                if (link.Sent.Add(m.Id))
                    await SendAsync(link, new Envelope("msg", m.Id, m.File is null ? m.Text : OldVersionText(m.File), m.Ts, File: m.File, Uno: m.Uno));
            await FlushGroupsAsync(id, link);
            await AnnounceGroupPhotosAsync(id, link);
        }
        catch (Exception e) when (IsLinkFailure(e)) { link?.Channel.Dispose(); }
        finally { gate.Release(); }
    }

    // Versões até a 0.3.0 mostram este texto; as novas usam o arquivo e o ignoram.
    private static string OldVersionText(Attachment file) => $"Enviei o arquivo \"{file.Name}\". Atualize para o EzProtec e peça para eu enviar de novo.";

    private async Task PingLoop(Link link, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(PingInterval, ct);
                await SendAsync(link, new Envelope("ping"));
            }
        }
        catch (Exception e) when (IsLinkFailure(e)) { link.Channel.Dispose(); }
    }

    private async Task SendAsync(Link link, Envelope envelope)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(IdleTimeout);
        await link.Channel.SendAsync(JsonSerializer.SerializeToUtf8Bytes(envelope, AppJson.Default.Envelope), timeout.Token);
    }

    private static async Task<Envelope> ReceiveAsync(SecureChannel channel, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(IdleTimeout);
        return JsonSerializer.Deserialize(await channel.ReceiveAsync(timeout.Token), AppJson.Default.Envelope)
            ?? throw new InvalidDataException("Mensagem vazia.");
    }

    private static bool IsLinkFailure(Exception e) => e is IOException or SocketException or OperationCanceledException
        or ObjectDisposedException or InvalidDataException or JsonException
        or System.Security.Cryptography.CryptographicException;

    // ---------- Descoberta ----------

    private async Task BeaconSendLoop(Socket udp)
    {
        var beacon = new byte[BeaconSize];
        "EZC1"u8.CopyTo(beacon);
        _myId.CopyTo(beacon, 4);
        BinaryPrimitives.WriteUInt16BigEndian(beacon.AsSpan(36), (ushort)TcpPort);
        while (!_stop.IsCancellationRequested)
        {
            foreach (var address in BroadcastAddresses())
            {
                try { await udp.SendToAsync(beacon, new IPEndPoint(address, _discoveryPort), _stop.Token); }
                catch (SocketException) { /* adaptador caiu; tenta no próximo ciclo */ }
                catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            }
            await Pause(BeaconInterval);
        }
    }

    private async Task BeaconReceiveLoop(Socket udp)
    {
        var buffer = new byte[256];
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var packet = await udp.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), _stop.Token);
                if (packet.ReceivedBytes == BeaconSize && buffer.AsSpan(0, 4).SequenceEqual("EZC1"u8))
                    OnBeacon(buffer.AsSpan(4, 32), BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(36)),
                        ((IPEndPoint)packet.RemoteEndPoint).Address);
            }
            catch (SocketException) { await Pause(TimeSpan.FromMilliseconds(50)); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
        }
    }

    // O anúncio não é confiável: só diz onde discar. Quem prova a identidade é o handshake.
    private void OnBeacon(ReadOnlySpan<byte> idBytes, int port, IPAddress address)
    {
        if (port == 0 || idBytes.SequenceEqual(_myId) || !IsPrivate(address)) return;
        var id = Convert.ToHexStringLower(idBytes);
        if (IsOnline(id) || _dialing.Count >= 128 || _waitingSince.Count > 4096) return;

        // O menor Id disca. O outro só tenta depois de um tempo, caso um firewall bloqueie o primeiro.
        var iDial = string.CompareOrdinal(_store.Identity.Id, id) < 0;
        var since = _waitingSince.GetOrAdd(id, Environment.TickCount64);
        if (iDial || Environment.TickCount64 - since > 8000)
            _ = DialInBackground(id, new IPEndPoint(address, port), null);
    }

    private async Task ManualLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            foreach (var c in _store.Contacts)
                if (c.ManualEndpoint is { } text && !IsOnline(c.Id) && IPEndPoint.TryParse(text, out var endpoint))
                    _ = DialInBackground(c.Id, endpoint, text);
            await Pause(TimeSpan.FromSeconds(10));
        }
    }

    private async Task Pause(TimeSpan time)
    {
        try { await Task.Delay(time, _stop.Token); } catch (OperationCanceledException) { }
    }

    private static IEnumerable<UnicastIPAddressInformation> LocalInterfaces()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a.Address))];
        }
        catch (NetworkInformationException) { return []; }
    }

    /// <summary>Endereços deste computador; os 169.254.x.x (adaptador sem rede) só se não houver outro.</summary>
    public static IPAddress[] LocalAddresses()
    {
        var all = LocalInterfaces().Select(a => a.Address).ToArray();
        var real = all.Where(a => !a.ToString().StartsWith("169.254.")).ToArray();
        return real.Length > 0 ? real : all;
    }

    private static IEnumerable<IPAddress> BroadcastAddresses() => LocalInterfaces().Select(a =>
    {
        byte[] ip = a.Address.GetAddressBytes(), mask = a.IPv4Mask.GetAddressBytes();
        return new IPAddress([.. ip.Zip(mask, (i, m) => (byte)(i | ~m))]);
    }).Distinct();

    /// <summary>RFC 1918, link-local e loopback. Qualquer outro endereço é recusado.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] is 10 or 127 || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener?.Dispose();
        _udp?.Dispose();
        lock (_links) foreach (var link in _links.Values.SelectMany(l => l)) link.Channel.Dispose();
    }
}
