using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text.Json;
using EzProtec.Core;
using EzProtec.Core.Uno;
using EzProtec.UI;
using EzProtec.UI.Uno;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Regras, mesa e partidas de UNO, estas por conexões de verdade neste computador.</summary>
public sealed class UnoTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ezprotec-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<ChatNode> _nodes = [];

    public void Dispose()
    {
        foreach (var node in _nodes) node.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static UnoCard C(UnoColor color, int kind) => new(color, (UnoKind)kind);
    private static UnoCard C(UnoColor color, UnoKind kind) => new(color, kind);
    private static readonly UnoCard Wild = C(UnoColor.None, UnoKind.Wild), Four = C(UnoColor.None, UnoKind.WildFour);
    private static readonly UnoCard[] Filler = [C(UnoColor.Blue, 1), C(UnoColor.Blue, 2), C(UnoColor.Blue, 3)];
    private static UnoCard[] Pile(int count = 20) => [.. Enumerable.Repeat(C(UnoColor.Green, 9), count)];

    private static UnoGame Game(int players, params UnoCard[] first) =>
        new([.. Enumerable.Range(0, players).Select(i => ("abcdefghij"[i].ToString(), i == 0 ? first : Filler))], C(UnoColor.Red, 5), Pile());

    // ---------- Regras ----------

    [Fact]
    public void Baralho_e_mao_inicial_sao_os_classicos()
    {
        var deck = UnoGame.Deck();
        Assert.Equal(108, deck.Count);
        Assert.Equal(4, deck.Count(c => c == Wild));
        Assert.Equal(4, deck.Count(c => c == Four));
        Assert.Equal(4, deck.Count(c => c.Kind == 0));
        Assert.Equal(8, deck.Count(c => c.Kind == UnoKind.DrawTwo));
        Assert.All(deck, c => Assert.True(UnoCard.IsCode(c.Code) && UnoCard.FromCode(c.Code) == c));
        for (var seed = 0; seed < 50; seed++)
        {
            var game = new UnoGame(["a", "b", "c"], new Random(seed));
            Assert.All(game.Players, p => Assert.Equal(7, game.CountOf(p)));
            Assert.True(game.Top.Kind < UnoKind.Skip);
            Assert.Equal(108 - 21 - 1, game.PileCount);
        }
    }

    [Fact]
    public void So_vale_carta_da_mesma_cor_ou_simbolo_na_propria_vez()
    {
        var game = Game(3, C(UnoColor.Red, 1), C(UnoColor.Blue, 5), C(UnoColor.Blue, 7));
        Assert.False(game.Play("b", C(UnoColor.Blue, 1))); // fora da vez
        Assert.False(game.Play("a", C(UnoColor.Blue, 7))); // não combina
        Assert.False(game.Play("a", C(UnoColor.Red, 9))); // não tem
        Assert.True(game.Play("a", C(UnoColor.Blue, 5)));
        Assert.Equal(("b", UnoColor.Blue), (game.Current, game.Color));
    }

    [Theory]
    [InlineData(3, UnoKind.Skip, "c", 3)]
    [InlineData(3, UnoKind.Reverse, "c", 3)]
    [InlineData(3, UnoKind.DrawTwo, "c", 5)]
    [InlineData(2, UnoKind.Skip, "a", 3)]
    [InlineData(2, UnoKind.Reverse, "a", 3)]
    [InlineData(2, UnoKind.DrawTwo, "a", 5)]
    [InlineData(4, UnoKind.Reverse, "d", 3)]
    public void Cartas_de_acao(int players, UnoKind kind, string next, int cardsOfB)
    {
        var game = Game(players, C(UnoColor.Red, kind), C(UnoColor.Red, 1), C(UnoColor.Red, 2));
        Assert.True(game.Play("a", C(UnoColor.Red, kind)));
        Assert.Equal(next, game.Current);
        Assert.Equal(cardsOfB, game.CountOf("b"));
    }

    [Fact]
    public void Coringas_exigem_cor_e_o_mais_quatro_pula_quem_compra()
    {
        var game = Game(3, Wild, Four, C(UnoColor.Red, 1));
        Assert.False(game.Play("a", Four));
        Assert.True(game.Play("a", Four, UnoColor.Blue));
        Assert.Equal((UnoColor.Blue, "c", 7), (game.Color, game.Current, game.CountOf("b")));
        Assert.True(game.Play("c", C(UnoColor.Blue, 1)));
    }

    [Fact]
    public void Comprar_permite_jogar_so_a_comprada_ou_passar()
    {
        UnoCard[] hand = [C(UnoColor.Red, 1), C(UnoColor.Red, 2)];
        var game = new UnoGame([("a", hand), ("b", Filler)], C(UnoColor.Red, 5), [C(UnoColor.Red, 8), C(UnoColor.Red, 9)]);
        Assert.False(game.Pass("a"));
        Assert.True(game.Draw("a"));
        Assert.Equal(C(UnoColor.Red, 9), game.Drawn);
        Assert.False(game.Draw("a"));
        Assert.False(game.Play("a", C(UnoColor.Red, 1)));
        Assert.True(game.Pass("a"));
        Assert.Equal("b", game.Current);

        var other = new UnoGame([("a", hand), ("b", Filler)], C(UnoColor.Red, 5), Pile());
        Assert.True(other.Draw("a")); // não serve: a vez passa sozinha
        Assert.Equal(("b", 3), (other.Current, other.CountOf("a")));
    }

    [Fact]
    public void Quem_nao_avisa_uno_pode_ser_pego_ate_a_proxima_jogada()
    {
        var game = Game(3, C(UnoColor.Red, 1), C(UnoColor.Red, 2));
        game.Play("a", C(UnoColor.Red, 1));
        Assert.Equal("a", game.Exposed);
        Assert.False(game.Catch("a", "a"));
        Assert.True(game.Catch("c", "a"));
        Assert.Equal(3, game.CountOf("a"));
        Assert.False(game.Catch("b", "a"));

        game = Game(3, C(UnoColor.Red, 1), C(UnoColor.Red, 2));
        Assert.False(game.CallUno("b"));
        Assert.True(game.CallUno("a")); // antes de jogar
        game.Play("a", C(UnoColor.Red, 1));
        Assert.True(game.HasCalled("a"));
        Assert.False(game.Catch("b", "a"));

        game = Game(3, C(UnoColor.Red, 1), C(UnoColor.Red, 2));
        game.Play("a", C(UnoColor.Red, 1));
        Assert.True(game.CallUno("a")); // logo depois
        Assert.False(game.Catch("b", "a"));

        game = Game(3, C(UnoColor.Red, 1), C(UnoColor.Red, 2));
        game.Play("a", C(UnoColor.Red, 1));
        game.Draw("b");
        Assert.False(game.Catch("c", "a")); // tarde demais
    }

    [Fact]
    public void Monte_vazio_reaproveita_as_jogadas_e_sem_cartas_so_passa()
    {
        var game = new UnoGame([("a", [C(UnoColor.Red, 1), C(UnoColor.Blue, 7), C(UnoColor.Blue, 8)]), ("b", Filler)], C(UnoColor.Red, 5), []);
        Assert.True(game.Play("a", C(UnoColor.Red, 1)));
        Assert.True(game.Draw("b")); // volta o 5 vermelho
        Assert.Equal((4, C(UnoColor.Red, 5)), (game.CountOf("b"), game.Drawn!.Value));
        game.Pass("b");
        Assert.True(game.Draw("a")); // não sobrou nenhuma
        Assert.Equal(("b", 2), (game.Current, game.CountOf("a")));
    }

    [Fact]
    public void Sair_devolve_as_cartas_e_a_vez_segue()
    {
        var game = Game(3, C(UnoColor.Red, 1), C(UnoColor.Red, 2));
        game.Remove("a");
        Assert.Equal(("b", 22), (game.Current, game.PileCount));
        game.Remove("b");
        Assert.Equal("c", game.Winner);

        game = Game(4, C(UnoColor.Red, UnoKind.Reverse), C(UnoColor.Red, 2), C(UnoColor.Red, 3));
        game.Play("a", C(UnoColor.Red, UnoKind.Reverse));
        Assert.Equal("d", game.Current);
        game.Remove("d");
        Assert.Equal("c", game.Current);
        game.Remove("a");
        Assert.Equal("c", game.Current);
    }

    [Fact]
    public void Partidas_ao_acaso_sempre_terminam_sem_perder_cartas()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var game = new UnoGame(Enumerable.Range(0, 2 + seed % 9).Select(i => i.ToString()), random);
            var moves = 0;
            while (game.Winner is null)
            {
                Assert.True(++moves < 20_000);
                var me = game.Current;
                if (random.Next(400) == 0) { game.Remove(me); continue; }
                if (game.Exposed is { } forgot && random.Next(2) == 0) game.Catch(game.Players.First(p => p != forgot), forgot);
                if (random.Next(2) == 0) game.CallUno(me);
                var options = game.HandOf(me).Where(c => (game.Drawn is not { } d || d == c) && c.Fits(game.Top, game.Color)).ToArray();
                if (options.Length > 0) Assert.True(game.Play(me, options[random.Next(options.Length)], (UnoColor)random.Next(4)));
                else Assert.True(game.Draw(me));
            }
            if (game.CountOf(game.Winner) != 0) Assert.Single(game.Players);
        }
    }

    // ---------- Mesa ----------

    private static string Id(char c) => new(c, 64);
    private static readonly string A = Id('a'), B = Id('b'), D = Id('d');

    [Fact]
    public void Demora_e_queda_nao_travam_a_partida()
    {
        long now = 0;
        var table = new UnoTable(A, id => id[..1], () => now, new Random(3));
        table.Do(B, "join", new UnoMove());
        table.Do(D, "join", new UnoMove());
        table.Do(B, "start", new UnoMove());
        Assert.Equal(UnoPhase.Waiting, table.Phase); // só quem criou começa
        table.Do(A, "start", new UnoMove());
        var turn = table.ViewFor(A).Turn;
        now += UnoTable.TurnLimit;
        table.Step();
        Assert.NotEqual(turn, table.ViewFor(A).Turn);

        table.OnContact(B, false);
        now += UnoTable.AwayLimit - 1;
        table.Step();
        table.OnContact(B, true); // voltou a tempo
        now += 5000;
        table.Step();
        Assert.Contains(B, table.People);
        table.OnContact(B, false);
        now += UnoTable.AwayLimit + 1;
        table.Step();
        Assert.DoesNotContain(B, table.People);
        Assert.Equal(UnoPhase.Playing, table.Phase);

        // Ninguém joga mais: os parados saem e sobra um.
        for (var i = 0; i < 10 && table.Phase == UnoPhase.Playing; i++) { now += UnoTable.TurnLimit; table.Step(); }
        Assert.NotEqual(UnoPhase.Playing, table.Phase);
        Assert.NotEqual("", table.ViewFor(D).Winner);
    }

    [Fact]
    public void Pedido_sobre_mesa_que_ja_mudou_nao_vale_e_ninguem_ve_a_mao_alheia()
    {
        var table = new UnoTable(A, id => id[..1], () => 0, new Random(3));
        table.Do(B, "join", new UnoMove());
        table.Do(A, "start", new UnoMove());
        var turn = table.ViewFor(A).Turn;
        var seen = table.ViewFor(turn).Move;
        table.Do(turn, "draw", new UnoMove(seen + 1));
        Assert.Equal(7, table.ViewFor(A).People.Single(p => p.Id == turn).Cards);
        table.Do(turn, "draw", new UnoMove(seen));
        Assert.Equal(8, table.ViewFor(A).People.Single(p => p.Id == turn).Cards);
        var other = turn == A ? B : A;
        Assert.Equal(-1, table.ViewFor(other).Drawn);
        Assert.Equal(7, table.ViewFor(other).Hand!.Length);
        var outside = table.ViewFor(D);
        Assert.Null(outside.Hand);
        Assert.All(outside.People, p => Assert.Equal(0, p.Cards));
    }

    // ---------- Rede ----------

    private sealed record User(ChatStore Store, ChatNode Node, UnoLobby Lobby, ConcurrentQueue<Action> Mail, List<string> Entered, List<UnoView> Received)
    {
        public string Id => Store.Identity.Id;
        public void Read() { while (Mail.TryDequeue(out var action)) action(); Lobby.Step(); }
    }

    private User New(string name)
    {
        var store = ChatStore.Open(Path.Combine(_root, name), "1234");
        store.MyName = name;
        var node = new ChatNode(store);
        var lobby = new UnoLobby(store, node);
        var user = new User(store, node, lobby, [], [], []);
        // Os pacotes esperam a vez, como na fila da interface.
        node.UnoReceived += (id, packet) => user.Mail.Enqueue(() =>
        {
            if (packet.Action == "room") user.Received.Add(JsonSerializer.Deserialize(packet.Data!, AppJson.Default.UnoView)!);
            lobby.OnPacket(id, packet);
        });
        node.ContactChanged += id => user.Mail.Enqueue(() => lobby.OnContactChanged(id));
        lobby.Entered += user.Entered.Add;
        node.Start(0, false);
        _nodes.Add(node);
        return user;
    }

    private static async Task Until(Func<bool> condition, params User[] users)
    {
        for (var i = 0; i < 1500 && !condition(); i++) { foreach (var user in users) user.Read(); await Task.Delay(10); }
        Assert.True(condition(), "condição não atingida a tempo");
    }

    private async Task<(User Ana, User Beto, User Caio, string Group)> Three()
    {
        User ana = New("ana"), beto = New("beto"), caio = New("caio");
        foreach (var guest in (User[])[beto, caio])
        {
            await guest.Node.ConnectAsync(new IPEndPoint(IPAddress.Loopback, ana.Node.TcpPort));
            await Until(() => ana.Node.IsOnline(guest.Id) && guest.Node.IsOnline(ana.Id));
        }
        // Beto e Caio nem se conhecem: tudo passa por quem criou.
        var group = ana.Node.CreateGroup("Jogos", [beto.Id, caio.Id]).Id;
        await Until(() => beto.Store.FindGroup(group) is not null && caio.Store.FindGroup(group) is not null, ana, beto, caio);
        return (ana, beto, caio, group);
    }

    /// <summary>Joga pela pessoa, só com o que ela vê.</summary>
    private static void Play(User user, string game, Random random)
    {
        if (user.Lobby.Find(game).View is not { Phase: UnoPhase.Playing, Hand: { } hand } view || view.Turn != user.Id) return;
        if (hand.Length == 2) user.Lobby.Act(game, "uno");
        var options = hand.Where(c => (view.Drawn < 0 || view.Drawn == c) && UnoCard.FromCode(c).Fits(UnoCard.FromCode(view.Top), view.Color)).ToArray();
        if (options.Length > 0) user.Lobby.Act(game, "play", new UnoMove(view.Move, options[random.Next(options.Length)], (UnoColor)random.Next(4)));
        else user.Lobby.Act(game, "draw", new UnoMove(view.Move));
    }

    [Fact]
    public async Task Convite_no_grupo_leva_tres_pessoas_a_uma_partida_completa()
    {
        var (ana, beto, caio, group) = await Three();
        User[] all = [ana, beto, caio];
        var game = ana.Lobby.Create(group);
        Assert.Equal(game, ana.Lobby.Create(group)); // repetir o comando volta à mesma
        await Until(() => new[] { beto, caio }.All(u => u.Store.Messages(group).Exists(m => m.Uno == game) && u.Lobby.HasInvite), all);
        Assert.Equal(game, Assert.Single(ana.Store.Messages(group)).Uno);

        // Pelo convite (Find) e pela aba de jogos (List) é a mesma partida.
        Assert.True(beto.Lobby.Find(game).CanJoin);
        Assert.Equal(game, Assert.Single(caio.Lobby.List()).Id);
        beto.Lobby.Enter(game);
        await Until(() => beto.Entered.Contains(game), all);
        await Until(() => caio.Lobby.Find(game).View!.People.Length == 2, all); // o convite de quem está fora acompanha
        caio.Lobby.Enter(caio.Lobby.List()[0].Id);
        await Until(() => caio.Entered.Contains(game) && ana.Lobby.Find(game).View!.People.Length == 3, all);

        ana.Lobby.Act(game, "start");
        var random = new Random(5);
        // A mão vista é sempre só a própria, e as contagens batem.
        await Until(() =>
        {
            foreach (var user in all) Play(user, game, random);
            return all.All(u => u.Lobby.Find(game).Phase == UnoPhase.Finished);
        }, all);
        Assert.Single(all.Select(u => u.Lobby.Find(game).View!.Winner).Distinct());
        foreach (var user in (User[])[beto, caio])
            Assert.All(user.Received.Where(v => v.Hand is not null), v => Assert.Equal(v.People.Single(p => p.Id == user.Id).Cards, v.Hand!.Length));

        ana.Lobby.Act(game, "start"); // de novo, com os mesmos
        await Until(() => all.All(u => u.Lobby.Find(game).View is { Phase: UnoPhase.Playing, Hand: not null }), all);
        ana.Lobby.Act(game, "leave"); // quem criou sai; os outros continuam no PC dele
        await Until(() => beto.Lobby.Find(game).View!.People.Length == 2, all);
        Assert.True(ana.Lobby.Busy);
        beto.Lobby.Act(game, "leave");
        await Until(() => caio.Lobby.Find(game) is { Phase: UnoPhase.Closed, View.Winner: var w } && w == caio.Id, all);
        Assert.DoesNotContain(all, u => u.Lobby.Busy);

        // O convite continua no histórico, inclusive depois de reabrir.
        beto.Node.Dispose();
        Assert.Equal(game, ChatStore.Open(Path.Combine(_root, "beto"), "1234").Messages(group).Single().Uno);
    }

    [Fact]
    public async Task Queda_de_um_convidado_e_volta_e_queda_de_quem_criou()
    {
        var (ana, beto, caio, group) = await Three();
        User[] all = [ana, beto, caio];
        var game = ana.Lobby.Create(group);
        await Until(() => beto.Lobby.HasInvite && caio.Lobby.HasInvite, all);
        beto.Lobby.Enter(game);
        caio.Lobby.Enter(game);
        await Until(() => ana.Lobby.Find(game).View!.People.Length == 3, all);
        ana.Lobby.Act(game, "start");
        await Until(() => beto.Lobby.Find(game).View!.Hand is not null, all);

        // Reabre o programa: a mão volta.
        var hand = beto.Lobby.Find(game).View!.Hand!;
        beto.Node.Dispose();
        await Until(() => ana.Lobby.Find(game).View!.People.Single(p => p.Id == beto.Id).Away, ana, caio);
        var again = New("beto");
        await again.Node.ConnectAsync(new IPEndPoint(IPAddress.Loopback, ana.Node.TcpPort));
        await Until(() => again.Lobby.Find(game) is { Joined: true, View.Hand: not null }, ana, caio, again);
        Assert.Equal(hand, again.Lobby.Find(game).View!.Hand);

        ana.Node.Dispose();
        await Until(() => caio.Lobby.Find(game).Lost, caio, again);
        Assert.False(caio.Lobby.HasInvite);

        // Volta sem a partida: ela acabou para todos.
        var host = New("ana");
        await caio.Node.ConnectAsync(new IPEndPoint(IPAddress.Loopback, host.Node.TcpPort));
        await Until(() => caio.Lobby.Find(game).Phase == UnoPhase.Closed, host, caio);
    }

    [Fact]
    public async Task Sala_cheia_ou_comecada_nao_aceita_e_estranho_nao_entra()
    {
        var (ana, beto, caio, _) = await Three();
        User[] all = [ana, beto, caio];
        var game = ana.Lobby.Create(beto.Id); // só com o Beto
        await Until(() => beto.Lobby.HasInvite, all);
        Assert.Equal(game, beto.Store.Messages(ana.Id).Single().Uno);
        caio.Node.SendUno(ana.Id, new UnoPacket(game, "join"));
        beto.Lobby.Enter(game);
        await Until(() => beto.Entered.Count == 1, all);
        Assert.Equal(2, ana.Lobby.Find(game).View!.People.Length);
        Assert.Null(caio.Lobby.Find(game).View);
        beto.Node.SendUno(ana.Id, new UnoPacket(game, "play", "lixo"u8.ToArray()));
        beto.Lobby.Act(game, "leave");
        Assert.False(beto.Lobby.Find(game).Joined);
        await Until(() => ana.Lobby.Find(game).View!.People.Length == 1, all);
        ana.Lobby.Act(game, "leave");
        await Until(() => beto.Lobby.Find(game).Phase == UnoPhase.Closed, all);
    }

    // ---------- Telas ----------

    [Fact]
    public async Task Telas_desenham_cada_fase()
    {
        var (ana, beto, caio, group) = await Three();
        User[] all = [ana, beto, caio];
        // As janelas precisam ficar em uma thread só.
        static void Wait(Func<bool> condition, params User[] users)
        {
            for (var i = 0; i < 1500 && !condition(); i++) { foreach (var user in users) user.Read(); Thread.Sleep(10); }
            Assert.True(condition(), "condição não atingida a tempo");
        }
        Exception? failed = null;
        var save = Environment.GetEnvironmentVariable("EZPROTEC_UNO_PICTURES"); // pasta onde guardar as telas, para olhar
        var thread = new Thread(() =>
        {
            try
            {
                // O comando digitado na conversa.
                using var pane = new ChatPane(ana.Store, ana.Node, new Avatars(ana.Store), new Shelf(ana.Store), ana.Lobby, group) { Size = new Size(600, 500) };
                pane.CreateControl();
                pane.Controls.OfType<System.Windows.Forms.TextBox>().First().Text = "/uno";
                typeof(ChatPane).GetMethod("SendInput", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, null);
                var game = Assert.Single(ana.Entered);
                Wait(() => beto.Lobby.HasInvite && caio.Lobby.HasInvite, all);
                using var games = new GamesPanel(new Avatars(ana.Store)) { Size = new Size(400, 600) };
                using var form = new UnoForm(ana.Store, ana.Lobby, new Avatars(ana.Store), game) { Size = new Size(960, 660) };
                using var view = new MessageView(new Avatars(ana.Store), true) { Size = new Size(600, 260) };
                view.ReadInvite = m => UnoText.Card(ana.Store, ana.Lobby.Find(m.Uno!), ana.Id, null);
                view.CreateControl();
                view.AddMessage(ana.Store.Messages(group)[0], null, null);
                void Shoot(string name)
                {
                    form.Renew();
                    using var table = form.Picture();
                    view.RefreshInvites();
                    using var chat = new Bitmap(view.Width, view.Height);
                    view.DrawToBitmap(chat, new Rectangle(Point.Empty, view.Size));
                    var invite = ana.Lobby.Find(game);
                    games.Show(GameView.Window, 0, false, [], [new Table(game, "Seu UNO", UnoText.Status(invite, ana.Id), UnoText.Button(invite), invite.Joined)], []);
                    using var tab = new Bitmap(games.Width, games.Height);
                    games.DrawToBitmap(tab, new Rectangle(Point.Empty, games.Size));
                    if (save is null) return;
                    tab.Save(Path.Combine(save, $"jogos-{name}.png"));
                    table.Save(Path.Combine(save, $"mesa-{name}.png"));
                    chat.Save(Path.Combine(save, $"convite-{name}.png"));
                }
                Shoot("esperando");
                beto.Lobby.Enter(game);
                caio.Lobby.Enter(game);
                Wait(() => ana.Lobby.Find(game).View!.People.Length == 3, all);
                Shoot("cheia");
                ana.Lobby.Act(game, "start");
                var random = new Random(5);
                Wait(() => { foreach (var u in all) if (u != ana) Play(u, game, random); return ana.Lobby.Find(game).View!.Turn == ana.Id; }, all);
                Shoot("jogando");
                Wait(() => { foreach (var u in all) Play(u, game, random); return ana.Lobby.Find(game).Phase == UnoPhase.Finished; }, all);
                Shoot("fim");
            }
            catch (Exception e) { failed = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(failed is null, failed?.ToString());
    }
}
