using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using EzProtec.Core;
using Xunit;

namespace EzProtec.Tests;

public sealed class CoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ezprotec-tests-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationToken _ct = new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private ChatStore Store(string name)
    {
        var store = ChatStore.Open(Path.Combine(_root, name), "1234");
        if (store.MyName == "") store.MyName = name;
        return store;
    }

    private static async Task Until(Func<bool> condition, int seconds = 15)
    {
        for (var i = 0; i < seconds * 20 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition(), "condição não atingida a tempo");
    }

    private static async Task<(Stream, Stream)> Pipe()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var a = new TcpClient();
        await a.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        return (a.GetStream(), (await listener.AcceptTcpClientAsync()).GetStream());
    }

    /// <summary>Grava o que é escrito e, se pedido, inverte um bit do n-ésimo envio.</summary>
    private sealed class Tap(Stream inner, int corruptWrite = -1, bool repeat = false) : Stream
    {
        public MemoryStream Written { get; } = new();
        private int _writes;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            var copy = data.ToArray();
            if (_writes++ == corruptWrite) copy[^1] ^= 1;
            Written.Write(copy);
            await inner.WriteAsync(copy, ct);
            if (repeat && _writes > 2) await inner.WriteAsync(copy, ct);
        }
        public override ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) => inner.ReadAsync(b, ct);
        protected override void Dispose(bool disposing) => inner.Dispose();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] b, int o, int c) => inner.Read(b, o, c);
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Canal_autentica_e_nao_expoe_texto_nem_identidade()
    {
        using Identity alice = Identity.Create(), bob = Identity.Create();
        var (s1, s2) = await Pipe();
        var tap = new Tap(s1);
        var ta = SecureChannel.HandshakeAsync(tap, alice, true, bob.Id, _ct);
        var tb = SecureChannel.HandshakeAsync(s2, bob, false, null, _ct);
        var (a, b) = (await ta, await tb);
        Assert.Equal(bob.Id, a.RemoteId);
        Assert.Equal(alice.Id, b.RemoteId);

        var secret = "texto super secreto"u8.ToArray();
        await a.SendAsync(secret, _ct);
        await a.SendAsync(secret, _ct);
        Assert.Equal(secret, await b.ReceiveAsync(_ct));
        Assert.Equal(secret, await b.ReceiveAsync(_ct));
        await b.SendAsync(secret, _ct);
        Assert.Equal(secret, await a.ReceiveAsync(_ct));

        var wire = tap.Written.ToArray();
        Assert.Equal(-1, wire.AsSpan().IndexOf(secret));
        Assert.Equal(-1, wire.AsSpan().IndexOf(alice.PublicKey));
        a.Dispose(); b.Dispose();
    }

    [Fact]
    public async Task Impostor_com_outra_chave_e_recusado()
    {
        using Identity alice = Identity.Create(), bob = Identity.Create(), eve = Identity.Create();
        var (s1, s2) = await Pipe();
        _ = SecureChannel.HandshakeAsync(s2, eve, false, null, _ct);
        await Assert.ThrowsAsync<CryptographicException>(() => SecureChannel.HandshakeAsync(s1, alice, true, bob.Id, _ct));
    }

    [Fact]
    public async Task Intermediario_que_repassa_a_prova_de_outra_sessao_e_recusado()
    {
        // Eve abre um canal com cada lado e repassa a Bob a prova que Alice fez para Eve.
        using Identity alice = Identity.Create(), bob = Identity.Create(), eve = Identity.Create();
        var (a1, e1) = await Pipe();
        var (e2, b2) = await Pipe();
        var ta = SecureChannel.HandshakeAsync(a1, alice, true, null, _ct);
        var tb = SecureChannel.HandshakeAsync(b2, bob, false, null, _ct);

        var proof = await FakeSide(e1, initiator: false, proofToSend: null);
        await FakeSide(e2, initiator: true, proofToSend: proof);
        await Assert.ThrowsAsync<CryptographicException>(() => tb);
        e1.Dispose();
        await Assert.ThrowsAnyAsync<Exception>(() => ta);
    }

    /// <summary>Reimplementa o handshake do lado de Eve; devolve ou envia a prova de identidade.</summary>
    private async Task<byte[]> FakeSide(Stream s, bool initiator, byte[]? proofToSend)
    {
        using var eph = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var q = eph.ExportParameters(false).Q;
        byte[] magic = "EZCHAT/1"u8.ToArray(), mine = [4, .. q.X!, .. q.Y!];
        await s.WriteAsync((byte[])[.. magic, .. mine], _ct);
        var hello = new byte[73];
        await s.ReadExactlyAsync(hello, _ct);
        var theirs = hello[8..];
        var th = SHA256.HashData((byte[])[.. magic, .. initiator ? mine : theirs, .. initiator ? theirs : mine]);
        using var peer = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = theirs[1..33], Y = theirs[33..] },
        });
        var keys = HKDF.DeriveKey(HashAlgorithmName.SHA256, eph.DeriveRawSecretAgreement(peer.PublicKey), 64, th,
            "ezchat v1 keys"u8.ToArray());
        using var aes = new AesGcm(keys[..32], 16); // iniciador -> respondedor
        if (proofToSend is null)
        {
            var frame = new byte[4 + 129 + 16];
            await s.ReadExactlyAsync(frame, _ct);
            var proof = new byte[129];
            aes.Decrypt(new byte[12], frame.AsSpan(4, 129), frame.AsSpan(133), proof, frame.AsSpan(0, 4));
            return proof;
        }
        var output = new byte[4 + 129 + 16];
        output[3] = 145;
        aes.Encrypt(new byte[12], proofToSend, output.AsSpan(4, 129), output.AsSpan(133), output.AsSpan(0, 4));
        await s.WriteAsync(output, _ct);
        return proofToSend;
    }

    [Theory]
    [InlineData(2, false)] // altera a primeira mensagem
    [InlineData(-1, true)] // repete a primeira mensagem
    public async Task Quadro_alterado_ou_repetido_derruba_o_canal(int corrupt, bool repeat)
    {
        using Identity alice = Identity.Create(), bob = Identity.Create();
        var (s1, s2) = await Pipe();
        var ta = SecureChannel.HandshakeAsync(new Tap(s1, corrupt, repeat), alice, true, null, _ct);
        var b = await SecureChannel.HandshakeAsync(s2, bob, false, null, _ct);
        var a = await ta;
        await a.SendAsync("oi"u8.ToArray(), _ct);
        if (repeat) Assert.Equal("oi"u8.ToArray(), await b.ReceiveAsync(_ct));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => b.ReceiveAsync(_ct));
    }

    [Fact]
    public async Task Ponto_fora_da_curva_e_recusado()
    {
        using var alice = Identity.Create();
        var (s1, s2) = await Pipe();
        byte[] bad = [.. "EZCHAT/1"u8, 4, .. Enumerable.Repeat((byte)7, 64)];
        await s2.WriteAsync(bad, _ct);
        await Assert.ThrowsAnyAsync<CryptographicException>(() => SecureChannel.HandshakeAsync(s1, alice, true, null, _ct));
    }

    [Fact]
    public void Codigo_de_seguranca_e_simetrico_e_unico()
    {
        using Identity a = Identity.Create(), b = Identity.Create(), c = Identity.Create();
        var code = Identity.SafetyCode(a.Id, b.Id);
        Assert.Equal(code, Identity.SafetyCode(b.Id, a.Id));
        Assert.NotEqual(code, Identity.SafetyCode(a.Id, c.Id));
        Assert.Matches(@"^(\d{5} ){11}\d{5}$", code);
    }

    [Fact]
    public void Dados_em_disco_sao_cifrados_e_sobrevivem_a_reinicio_e_truncamento()
    {
        var peer = new string('a', 64);
        var store = Store("alice");
        store.Upsert(peer, "Fulano de Tal", null);
        store.Add(peer, new ChatMessage("1", true, "conteudo-sigiloso", 1));
        store.Add(peer, new ChatMessage("2", false, "resposta-sigilosa", 2));
        Assert.False(store.Add(peer, new ChatMessage("2", false, "resposta-sigilosa", 2)));
        store.MarkDelivered(peer, "1");

        foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
        {
            var raw = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            Assert.DoesNotContain("sigilos", raw);
            Assert.DoesNotContain("Fulano", raw);
        }

        // Simula queda de energia no meio de uma gravação.
        var history = Path.Combine(_root, "alice", "historico", peer + ".dat");
        using (var f = new FileStream(history, FileMode.Append)) f.Write([200, 0, 0, 0, 1, 2]);

        var again = Store("alice");
        Assert.Equal(store.Identity.Id, again.Identity.Id);
        Assert.Equal(1, again.Find(peer)!.Unread);
        Assert.Equal(["conteudo-sigiloso", "resposta-sigilosa"], again.Messages(peer).Select(m => m.Text));
        Assert.True(again.Messages(peer)[0].Delivered);
        again.Add(peer, new ChatMessage("3", true, "depois", 3));
        Assert.Equal(3, Store("alice").Messages(peer).Count);
    }

    [Fact]
    public async Task Mensagem_offline_e_entregue_uma_vez_ao_reconectar()
    {
        ChatStore sa = Store("alice"), sb = Store("bob");
        using var a = new ChatNode(sa);
        a.Start(0, false);
        int port;
        using (var b = new ChatNode(sb))
        {
            b.Start(0, false);
            port = b.TcpPort;
            await a.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port));
            await Until(() => a.IsOnline(sb.Identity.Id) && b.IsOnline(sa.Identity.Id));
            Assert.Equal("bob", sa.Find(sb.Identity.Id)!.Name);
            Assert.True(sa.Find(sb.Identity.Id)!.Added);   // digitou o endereço: vira contato
            Assert.False(sb.Find(sa.Identity.Id)!.Added);  // só foi visto na rede
            a.Send(sb.Identity.Id, "um");
            await Until(() => sa.Messages(sb.Identity.Id)[0].Delivered);
        }
        await Until(() => !a.IsOnline(sb.Identity.Id));
        a.Send(sb.Identity.Id, "dois");
        a.Send(sb.Identity.Id, "três 🔒");
        Assert.False(sa.Messages(sb.Identity.Id)[2].Delivered);

        using var b2 = new ChatNode(sb);
        b2.Start(port, false); // a reconexão é automática pelo endereço salvo
        await Until(() => sa.Messages(sb.Identity.Id).All(m => m.Delivered), 25);
        Assert.Equal(["um", "dois", "três 🔒"], sb.Messages(sa.Identity.Id).Select(m => m.Text));
    }

    [Fact]
    public async Task Descoberta_automatica_encontra_o_outro()
    {
        if (!ChatNode.LocalAddresses().Any()) return; // máquina sem rede
        ChatStore sa = Store("alice"), sb = Store("bob");
        using ChatNode a = new(sa, 48899), b = new(sb, 48899);
        a.Start(0); b.Start(0);
        await Until(() => a.IsOnline(sb.Identity.Id) && b.IsOnline(sa.Identity.Id), 20);
    }

    [Fact]
    public async Task Pacote_do_pong_chega_ao_outro_lado()
    {
        ChatStore sa = Store("alice"), sb = Store("bob");
        using ChatNode a = new(sa), b = new(sb);
        PongPacket? got = null;
        b.PongReceived += (_, p) => got = p;
        a.Start(0, false); b.Start(0, false);
        await a.ConnectAsync(new IPEndPoint(IPAddress.Loopback, b.TcpPort));
        await Until(() => a.IsOnline(sb.Identity.Id));
        await a.SendPongAsync(sb.Identity.Id, new PongPacket("jogo", "state", [1.5f, 2]));
        await Until(() => got is not null);
        Assert.Equal(("jogo", "state"), (got!.Game, got.Action));
        Assert.Equal([1.5f, 2], got.Data!);
        await a.SendPongAsync(new string('0', 64), new PongPacket("jogo", "invite")); // off-line: não falha
    }

    [Fact]
    public void Recorde_do_pong_sobrevive_a_reinicio_e_nunca_diminui()
    {
        var peer = new string('a', 64);
        var store = Store("alice");
        store.Upsert(peer, "Bob", null);
        Assert.True(store.Notifications); // ligadas por padrão
        store.Notifications = false;
        store.NotifyTexts = (" Chegou! ", "");
        store.SetNotifyIcon([1, 2, 3]);
        Assert.True(store.OpenAtStartup); // ligada por padrão
        store.OpenAtStartup = false;
        store.SavePongBest(peer, 12);
        store.SavePongBest(peer, 5);
        store.AddPongResult(peer, true);
        store.AddPongResult(peer, false);
        var contact = Store("alice").Find(peer)!;
        Assert.False(Store("alice").Notifications);
        Assert.Equal(("Chegou!", ""), Store("alice").NotifyTexts);
        Assert.Equal([1, 2, 3], Store("alice").NotifyIcon!.ToArray());
        store.SetNotifyIcon(null);
        Assert.Null(Store("alice").NotifyIcon);
        Assert.False(Store("alice").OpenAtStartup);
        Assert.Equal((12, 1, 1), (contact.PongBest, contact.PongWins, contact.PongLosses));
    }

    [Theory]
    [InlineData("/pong", "pong", "/pong")]
    [InlineData("/PONG agora", "pong", "/PONG agora")]
    [InlineData("//pong", null, "/pong")]
    [InlineData("oi /pong", null, "oi /pong")]
    public void Comandos_sao_reconhecidos(string typed, string? command, string text)
    {
        Assert.Equal(command, ChatCommand.Parse(ref typed));
        Assert.Equal(text, typed);
    }

    [Theory]
    [InlineData("192.168.0.5", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.31.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    public void So_aceita_rede_interna(string ip, bool ok) => Assert.Equal(ok, ChatNode.IsPrivate(IPAddress.Parse(ip)));

    [Fact]
    public void Nome_perde_caracteres_invisiveis() => Assert.Equal("Maria", ChatStore.CleanName(" Ma\u200Bri\u202Ea\n"));
}
