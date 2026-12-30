using System.IO;
using System.Net;
using System.Reflection;
using EzProtec.Core;
using EzProtec.Core.Rts;
using EzProtec.UI.Rts;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Os mundos com amigos por uma conexão de verdade, neste computador, e a janela do jogo sem ser mostrada.</summary>
public sealed class LobbyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ezprotec-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<ChatNode> _nodes = [];

    public void Dispose()
    {
        foreach (var node in _nodes) node.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    /// <summary>Uma pessoa, com os pacotes que chegaram esperando a vez, como na fila da interface.</summary>
    private sealed record User(ChatStore Store, ChatNode Node, VillageLobby Lobby, System.Collections.Concurrent.ConcurrentQueue<(string From, GamePacket Packet)> Mail)
    {
        public string Id => Store.Identity.Id;
        public void Read() { while (Mail.TryDequeue(out var m)) Lobby.OnPacket(m.From, m.Packet); }
    }

    private User New(string name)
    {
        var store = ChatStore.Open(Path.Combine(_root, name), "1234");
        store.MyName = name;
        store.VillageView = GameView.Window; // sem print da tela
        var node = new ChatNode(store);
        var mail = new System.Collections.Concurrent.ConcurrentQueue<(string, GamePacket)>();
        node.GameReceived += (id, packet) => mail.Enqueue((id, packet));
        node.Start(0, false);
        _nodes.Add(node);
        return new User(store, node, new VillageLobby(store, node), mail);
    }

    private static void Until(Func<bool> condition, params Action[] steps)
    {
        for (var i = 0; i < 400 && !condition(); i++) { foreach (var step in steps) step(); Thread.Sleep(20); }
        Assert.True(condition(), "condição não atingida a tempo");
    }

    [Fact]
    public async Task Desistir_ou_ter_a_copia_estragada_nao_prende_ninguem()
    {
        User ana = New("ana"), beto = New("beto");
        await beto.Node.ConnectAsync(new IPEndPoint(IPAddress.Loopback, ana.Node.TcpPort));
        Until(() => ana.Node.IsOnline(beto.Id) && beto.Node.IsOnline(ana.Id));
        var game = ana.Lobby.Host(new Planet(7, WorldKind.Normal));
        game.Invite(beto.Id);
        void Play() { ana.Read(); game.Step(0.1); }
        Until(() => beto.Lobby.HasInvite, Play, beto.Read);

        // A cópia daqui está estragada: ela sai do caminho e o pedido segue.
        var path = Path.Combine(beto.Store.Folder, $"vila-{game.WorldId}.dat");
        File.WriteAllBytes(path, new byte[500]);
        beto.Lobby.Enter(game.WorldId);
        Assert.False(File.Exists(path));
        Assert.Single(Directory.GetFiles(beto.Store.Folder, $"vila-{game.WorldId}.dat.corrompido-*"));
        Until(() => game.Roster.Count == 2, Play);

        // Abre outro mundo antes de o da Ana aparecer.
        beto.Lobby.Host(new Planet(8, WorldKind.Normal));
        Until(() => game.Roster.Count == 1, Play, beto.Read);
        Assert.False(game.IsShared);
    }

    [Fact]
    public async Task Passo_de_um_mundo_que_nao_esta_aberto_aqui_avisa_quem_conduz()
    {
        User ana = New("ana"), beto = New("beto");
        await beto.Node.ConnectAsync(new IPEndPoint(IPAddress.Loopback, ana.Node.TcpPort));
        Until(() => ana.Node.IsOnline(beto.Id) && beto.Node.IsOnline(ana.Id));
        beto.Lobby.OnPacket(ana.Id, new GamePacket(new Planet(7, WorldKind.Normal).Id, "turn", 5));
        Until(() => ana.Mail.Any(m => m.Packet.Action == "bye"));
    }

    [Fact]
    public void Tela_acompanha_a_regiao_que_ficou_vazia()
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                var ana = New("ana");
                var planet = new Planet(7, WorldKind.Normal);
                var game = ana.Lobby.Host(planet);
                using var form = new VillageForm(ana.Store, ana.Lobby, game);
                object Field(string name) => typeof(VillageForm).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
                void Call(string name, params object[] with) => typeof(VillageForm).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly, [.. with.Select(w => w.GetType())])!.Invoke(form, with);
                var far = (from x in Enumerable.Range(1, 3) from y in Enumerable.Range(0, 3) where planet.OwnerOf(x, y) is null select (X: x, Y: y)).First();
                // Como fica a tela quando a expedição acaba de sair dali.
                planet.Viewed = far;
                var before = planet.Region(far.X, far.Y);
                Call("Show", before);
                Assert.Same(before, Field("_world"));
                for (var i = 0; i < 100; i++) planet.Tick();
                Assert.NotSame(before, planet.Region(far.X, far.Y));
                Call("Beat");
                Assert.Same(planet.Region(far.X, far.Y), Field("_world"));
            }
            catch (Exception e) { failed = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(failed is null, failed?.ToString());
    }
}
