using EzProtec.Core.Rts;
using Xunit;

namespace EzProtec.Tests;

/// <summary>Vários computadores simulados, com atraso na rede, quedas e redes divididas.</summary>
public sealed class SharedGameTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>A rede e o relógio. Os pacotes de um para outro chegam na ordem, depois de um atraso.</summary>
    private sealed class Net
    {
        public long Now = 1000;
        public readonly Dictionary<string, SharedGame> Games = [];
        public readonly HashSet<(string, string)> Cut = [];
        public readonly List<string> Notes = [];
        public readonly Dictionary<string, List<byte[]>> Copies = [];
        public readonly Dictionary<string, List<string?>> Answers = [];
        private readonly List<(long At, string From, string To, GamePacket Packet)> _way = [];
        public long Bytes;

        public bool Linked(string a, string b) => Games.ContainsKey(a) && Games.ContainsKey(b) && !Cut.Contains((a, b)) && !Cut.Contains((b, a));
        public Action<string, GamePacket> From(string me) => (to, packet) => { if (!Linked(me, to)) return; Bytes += packet.Data?.Length ?? 0; _way.Add((Now + 20 + (me[0] * 7 + to[0] * 3) % 40, me, to, packet)); };

        public SharedGame Add(string me, Func<Action<string, GamePacket>, Func<string, bool>, Func<long>, SharedGame> make)
        {
            Games[me] = null!; // já conta como on-line
            var game = make(From(me), other => Linked(me, other), () => Now);
            Games[me] = game;
            game.Note += text => Notes.Add($"{me}: {text}");
            game.Discarded += copy => (Copies.TryGetValue(me, out var all) ? all : Copies[me] = []).Add(copy);
            game.Answered += (_, answer) => (Answers.TryGetValue(me, out var all) ? all : Answers[me] = []).Add(answer);
            foreach (var other in Games.Keys.Where(k => k != me).ToArray()) if (Linked(me, other)) Games[other].OnContact(me);
            return game;
        }

        public void Drop(string me) { var game = Games[me]; Games.Remove(me); foreach (var other in Games.Values) other.OnContact(me); _ = game; }

        public void Split(string a, string b) { Cut.Add((a, b)); Games[a].OnContact(b); Games[b].OnContact(a); }
        public void Mend(string a, string b) { Cut.Remove((a, b)); Cut.Remove((b, a)); Games[a].OnContact(b); Games[b].OnContact(a); }

        public void Run(double seconds, Action? each = null)
        {
            for (var end = Now + (long)(seconds * 1000); Now < end;)
            {
                Now += 30;
                foreach (var p in _way.Where(p => p.At <= Now).ToArray()) { _way.Remove(p); if (Linked(p.From, p.To)) Games[p.To].OnPacket(p.From, p.Packet); }
                foreach (var game in Games.Values.ToArray()) game.Step(0.03);
                each?.Invoke();
            }
        }

        /// <summary>Para as ordens e deixa todos chegarem ao mesmo passo.</summary>
        public void Agree()
        {
            var roster = Games.Values.First().Roster;
            Assert.All(Games.Values, g => Assert.Equal(roster, g.Roster));
            Assert.Single(Games.Values, g => g.Role == GameRole.Hosting);
            // Quem recebe está alguns passos atrás; compara os que têm o mesmo tempo.
            Dictionary<int, (string Who, ulong Sum)> seen = [];
            var pairs = 0;
            for (var i = 0; i < 60; i++)
                Run(0.03, () =>
                {
                    foreach (var (who, game) in Games)
                    {
                        var (time, sum) = (game.Planet!.Time, game.Planet.Digest());
                        if (seen.TryAdd(time, (who, sum)) || seen[time].Who == who) continue;
                        Assert.Equal(seen[time].Sum, sum);
                        pairs++;
                    }
                });
            Assert.True(pairs > 10);
        }
    }

    private static SharedGame Host(Net net, string me = "ana", uint seed = 7, params string[] invited)
    {
        var planet = new Planet(seed, WorldKind.Normal, Difficulty.Easy);
        var game = net.Add(me, (send, online, now) => SharedGame.Open(planet, me, me, "1", send, online, now));
        foreach (var key in invited) game.Invite(key);
        return game;
    }

    private static SharedGame Enter(Net net, SharedGame host, string me, byte[]? mine = null, string to = "ana", string version = "1") =>
        net.Add(me, (send, online, now) => SharedGame.Join(host.WorldId, to, mine is null ? null : Planet.Load(mine), me, me, version, send, online, now));

    private static World HomeOf(SharedGame game, string key) { var (x, y) = game.Planet!.HomeOf(key)!.Value; return game.Planet.Region(x, y); }

    /// <summary>Ordens ao acaso, das que um jogador daria.</summary>
    private static void Play(SharedGame game, string me, Random dice)
    {
        if (game.Planet?.HomeOf(me) is null || game.Role is not (GameRole.Hosting or GameRole.Following)) return;
        var mine = game.Planet.Live.Where(w => w.Players.FindIndex(p => p.Key == me) is >= 0 and var i && w.Units.Exists(u => u.Owner == i)).ToArray();
        if (mine.Length == 0) return;
        var world = mine[dice.Next(mine.Length)];
        var index = world.Players.FindIndex(p => p.Key == me);
        var units = world.Units.Where(u => u.Owner == index).Select(u => u.Id).ToArray();
        int x = Math.Clamp(world.Players[index].SpotX + dice.Next(-20, 21), 0, World.Size - 1), y = Math.Clamp(world.Players[index].SpotY + dice.Next(-20, 21), 0, World.Size - 1);
        int[] some = [.. units.Where(_ => dice.Next(3) == 0).DefaultIfEmpty(units[0])];
        var other = world.Players.Count > 1 ? (index + 1 + dice.Next(world.Players.Count - 1)) % world.Players.Count : index;
        var foes = world.Units.Where(u => u.Owner == other).Select(u => u.Id).Concat(world.Buildings.Where(b => b.Owner == other).Select(b => b.Id)).ToArray();
        game.Do(world, dice.Next(other == index ? 9 : 17) switch
        {
            0 => new RtsCommand(CommandKind.Order, some, x, y),
            1 or 16 => new RtsCommand(CommandKind.Task, some, x, y),
            2 => new RtsCommand(CommandKind.Zone, X: x, Y: y, X2: Math.Min(World.Size - 1, x + 6), Y2: Math.Min(World.Size - 1, y + 5), Arg: dice.Next(0, 13)),
            3 => new RtsCommand(CommandKind.Place, some, x, y, dice.Next(1, 14)),
            4 => new RtsCommand(CommandKind.Train, Arg: world.HomeOf(index)?.Id ?? 0),
            5 => new RtsCommand(CommandKind.Research, Arg: dice.Next(Techs.Count)),
            6 => new RtsCommand(CommandKind.Employ, some, X: 1, Arg: dice.Next(10)),
            7 => new RtsCommand(CommandKind.Travel, some, dice.Next(-1, 4), dice.Next(-1, 4), X2: dice.Next(6)),
            8 => new RtsCommand(CommandKind.Stop, some),
            9 or 10 => new RtsCommand(CommandKind.Attack, units, dice.Next(3), Arg: foes.Length == 0 ? 0 : foes[dice.Next(foes.Length)]),
            11 => new RtsCommand(CommandKind.Form, some, x, y, X2: Math.Min(World.Size - 1, x + 4), Y2: y),
            12 => new RtsCommand(CommandKind.Draft, some, Arg: dice.Next(2)),
            13 or 14 => new RtsCommand(CommandKind.Offer, Arg: other, Cargo: [.. Enumerable.Range(0, 2 * Offer.Goods).Select(i => i % Offer.Goods < 2 ? dice.Next(8) : 0)]),
            _ => new RtsCommand(CommandKind.Answer, X: 1, Arg: world.Offers.Find(o => o.To == index)?.Id ?? 0),
        });
        // Olhar não pode mudar nada.
        var seen = game.Planet.Live.ElementAt(dice.Next(game.Planet.Live.Count));
        game.Planet.Viewed = (seen.RegionX, seen.RegionY);
        foreach (var u in seen.Units) { seen.RouteOf(u, []); seen.HarvestOf(u, []); seen.LightAt(u.X, u.Y); }
    }

    [Theory, InlineData(1), InlineData(2), InlineData(3)]
    public void Tres_pcs_seguem_iguais_com_ordens_de_todos(int luck)
    {
        var (net, dice) = (new Net(), new Random(luck));
        var ana = Host(net, seed: (uint)luck, invited: ["bia", "caio"]);
        net.Run(5);
        Enter(net, ana, "bia");
        net.Run(2, () => { if (dice.Next(5) == 0) Play(ana, "ana", dice); });
        Enter(net, ana, "caio");
        net.Run(180, () => { foreach (var (who, game) in net.Games) if (dice.Next(20) == 0) Play(game, who, dice); });
        Assert.Equal(["ana", "bia", "caio"], ana.Roster);
        net.Agree();
        Assert.Equal(0, ana.Repairs);
        Assert.All(net.Games.Keys, who => Assert.Contains(null, net.Answers[who]));
        output.WriteLine($"{net.Bytes / 1024} KB na rede; viagens: {ana.Planet!.Live.Count} regiões, {ana.Planet.Caravans.Count} caravanas");
    }

    [Fact]
    public void Copia_que_ficou_diferente_e_corrigida()
    {
        var net = new Net();
        var ana = Host(net, invited: "bia");
        var bia = Enter(net, ana, "bia");
        net.Run(3);
        HomeOf(bia, "bia").Players[0].Stock[1] += 500;
        net.Run(15);
        Assert.True(ana.Repairs is 1 or 2);
        net.Agree();
    }

    [Fact]
    public void Quando_o_anfitriao_cai_o_proximo_assume_e_ele_volta_como_jogador_comum()
    {
        var (net, dice) = (new Net(), new Random(5));
        var ana = Host(net, invited: ["bia", "caio"]);
        var bia = Enter(net, ana, "bia");
        net.Run(3);
        var caio = Enter(net, ana, "caio");
        net.Run(20, () => { foreach (var (who, game) in net.Games) if (dice.Next(20) == 0) Play(game, who, dice); });
        var saved = ana.Planet!.Save();
        var before = ana.Planet.Time;
        net.Drop("ana");
        net.Run(12);
        Assert.Equal((GameRole.Hosting, GameRole.Following), (bia.Role, caio.Role));
        Assert.Equal(["bia", "caio"], bia.Roster);
        Assert.True(bia.Planet!.Time > before + 50 && bia.Planet.IsAway("ana") && caio.Planet!.IsAway("ana"));
        net.Agree();
        // A vila de quem caiu ficou parada.
        var frozen = HomeOf(bia, "ana").Time;
        net.Run(5);
        Assert.Equal(frozen, HomeOf(bia, "ana").Time);
        // Volta com a cópia antiga: vale a que continuou, sem aviso.
        ana = Enter(net, bia, "ana", saved, "bia");
        net.Run(5);
        Assert.Equal((GameRole.Following, "bia"), (ana.Role, ana.Host));
        Assert.True(HomeOf(bia, "ana").Time > frozen);
        Assert.Empty(net.Copies);
        net.Agree();
    }

    [Fact]
    public void Sair_de_proposito_passa_o_mundo_na_hora()
    {
        var net = new Net();
        var ana = Host(net, invited: "bia");
        var bia = Enter(net, ana, "bia");
        net.Run(5);
        ana.Leave();
        net.Run(1);
        Assert.Equal(GameRole.Hosting, bia.Role);
        Assert.Equal(["bia"], bia.Roster);
        Assert.Equal(GameRole.Over, ana.Role);
    }

    [Theory, InlineData(5, false), InlineData(200, true)]
    public void Rede_dividida_volta_a_ser_um_mundo_so(int seconds, bool kept)
    {
        var net = new Net();
        var ana = Host(net, invited: ["bia", "caio"]);
        var bia = Enter(net, ana, "bia");
        net.Run(2);
        var caio = Enter(net, ana, "caio");
        net.Run(5);
        net.Split("ana", "bia");
        net.Split("ana", "caio");
        net.Run(seconds + 5);
        Assert.Equal((GameRole.Hosting, GameRole.Hosting), (ana.Role, bia.Role));
        Assert.Equal((1, 2), (ana.Roster.Count, bia.Roster.Count));
        net.Mend("ana", "bia");
        net.Mend("ana", "caio");
        net.Run(12);
        // Vale o lado que tinha mais gente.
        Assert.Equal("bia", ana.Host);
        Assert.Equal(3, bia.Roster.Count);
        Assert.Equal(kept, net.Copies.ContainsKey("ana"));
        Assert.False(net.Copies.ContainsKey("bia"));
        if (kept) Assert.Equal(ana.WorldId, Planet.Load(net.Copies["ana"][0]).Id);
        net.Agree();
    }

    [Fact]
    public void Conexao_que_pisca_nao_separa_os_dois()
    {
        var net = new Net();
        var ana = Host(net, invited: "bia");
        var bia = Enter(net, ana, "bia");
        net.Run(5);
        for (var i = 0; i < 3; i++)
        {
            net.Split("ana", "bia");
            net.Run(i * 2 + 1);
            net.Mend("ana", "bia");
            net.Run(15);
            Assert.Equal(2, ana.Roster.Count);
            net.Agree();
        }
        Assert.Empty(net.Copies);
    }

    [Fact]
    public void Copia_mais_nova_de_quem_entra_e_a_que_continua()
    {
        var net = new Net();
        var ana = Host(net, invited: "bia");
        var bia = Enter(net, ana, "bia");
        net.Run(5);
        var old = ana.Planet!.Save();
        ana.Leave();
        net.Drop("ana");
        net.Run(100); // a Bia segue sozinha
        var newer = bia.Planet!.Save();
        net.Drop("bia");
        ana = net.Add("ana", (send, online, now) => SharedGame.Open(Planet.Load(old), "ana", "ana", "1", send, online, now));
        net.Run(20);
        bia = Enter(net, ana, "bia", newer);
        net.Run(8);
        Assert.Equal(("bia", "bia"), (ana.Host, bia.Host));
        Assert.True(ana.Planet!.Time > 1000);
        net.Agree();
    }

    [Fact]
    public void So_entra_quem_foi_convidado_e_tem_a_mesma_versao()
    {
        var net = new Net();
        var ana = Host(net, invited: "bia");
        List<string> ends = [];
        var caio = Enter(net, ana, "caio");
        caio.Ended += ends.Add;
        var bia = Enter(net, ana, "bia", version: "2");
        bia.Ended += ends.Add;
        net.Run(2);
        Assert.Equal((GameRole.Over, GameRole.Over), (caio.Role, bia.Role));
        Assert.Contains(ends, e => e.Contains("convite"));
        Assert.Contains(ends, e => e.Contains("versões"));
        Assert.Single(ana.Roster);
        // Um convidado também pode convidar.
        net.Drop("bia");
        net.Drop("caio");
        bia = Enter(net, ana, "bia");
        net.Run(2);
        bia.Invite("caio");
        net.Run(1);
        caio = Enter(net, ana, "caio", to: "bia"); // pede a quem não conduz e é encaminhado
        net.Run(3);
        Assert.Equal(("ana", GameRole.Following), (caio.Host, caio.Role));
        net.Agree();
    }

    [Fact]
    public void Ninguem_da_ordens_pela_vila_dos_outros()
    {
        var net = new Net();
        var ana = Host(net, invited: "bia");
        var bia = Enter(net, ana, "bia");
        net.Run(3);
        var village = HomeOf(bia, "ana");
        bia.Do(village, new RtsCommand(CommandKind.Train, Arg: village.HomeOf(0)!.Id));
        net.Run(1);
        Assert.Equal(0, HomeOf(ana, "ana").HomeOf(0)!.Queue);
        Assert.NotNull(Assert.Single(net.Answers["bia"]));
        // Pacotes estragados são ignorados.
        var dice = new Random(3);
        foreach (var action in (string[])["open", "join", "no", "yours", "snap", "turn", "do", "sum", "go", "?"])
            for (var i = 0; i < 40; i++) { var junk = new byte[dice.Next(200)]; dice.NextBytes(junk); (i % 2 == 0 ? ana : bia).OnPacket(i % 2 == 0 ? "bia" : "ana", new GamePacket(ana.WorldId, action, dice.Next(9), junk)); if (bia.Role == GameRole.Over || ana.Role == GameRole.Over) break; }
    }

    [Fact]
    public void Quem_desiste_de_entrar_nao_fica_no_jogo()
    {
        var net = new Net();
        var ana = Host(net, invited: ["bia", "caio"]);
        // Desiste antes de o mundo chegar.
        var bia = Enter(net, ana, "bia");
        net.Run(0.06);
        Assert.Equal(GameRole.Joining, bia.Role);
        bia.Leave();
        net.Run(2);
        Assert.Equal(["ana"], ana.Roster);
        Assert.False(ana.IsShared);

        // O mundo não chega a tempo: o pedido foi aceito, mas a resposta se perdeu.
        var caio = net.Add("caio", (send, online, now) => SharedGame.Join(ana.WorldId, "ana", null, "caio", "caio", "1", send, online, now));
        Assert.Equal(GameRole.Joining, caio.Role);
        var silent = new SharedGame[] { caio };
        net.Games["caio"] = SharedGame.Open(new Planet(9, WorldKind.Normal), "caio", "caio", "1", (_, _) => { }, _ => false, () => net.Now); // ignora o que chega
        net.Run(12, () => { foreach (var game in silent) game.Step(0.03); });
        Assert.Equal(GameRole.Over, caio.Role);
        net.Run(1);
        Assert.Equal(["ana"], ana.Roster);
    }

    // ---------- Visitas ----------

    [Fact]
    public void Visita_volta_para_casa_com_a_carga_se_o_dono_sai_e_a_vila_fecha()
    {
        var net = new Net();
        var ana = Host(net, invited: "bia");
        var bia = Enter(net, ana, "bia");
        net.Run(2);
        var (x, y) = ana.Planet!.HomeOf("ana")!.Value;
        var village = HomeOf(bia, "bia");
        var units = village.Units.Where(u => u.Owner == 0).Take(2).Select(u => u.Id).ToArray();
        bia.Do(village, new RtsCommand(CommandKind.Travel, units, x, y, Cargo: [20, 20, 0, 0, 0]));
        for (var i = 0; i < 400 && !ana.Planet.Region(x, y).Players.Exists(p => p.Key == "bia"); i++) net.Run(1);
        var there = ana.Planet.Region(x, y);
        var guest = there.Players.FindIndex(p => p.Key == "bia");
        Assert.Equal((2, 1), (there.Units.Count(u => u.Owner == guest), guest));
        Assert.Equal(BuildingKind.Camp, there.HomeOf(guest)!.Kind);
        net.Agree();
        // Ninguém ataca ninguém por conta própria, e a visita não mexe na vila.
        var health = there.Units.Sum(u => u.Health);
        net.Run(20);
        Assert.Equal(ana.Planet.Region(x, y).Units.Sum(u => u.Health) >= health - 2, true);

        net.Drop("ana");
        net.Run(12);
        Assert.Equal(2, bia.Planet!.Region(x, y).Units.Count(u => u.Owner == guest)); // ainda pode ser só uma queda
        net.Run(20);
        Assert.DoesNotContain(bia.Planet.Region(x, y).Units, u => u.Owner == guest);
        Assert.Null(bia.Planet.Region(x, y).HomeOf(guest));
        Assert.Equal(2, Assert.Single(bia.Planet.Caravans).Group.People.Count);
        Assert.Contains("fora do jogo", bia.Do(HomeOf(bia, "bia"), new RtsCommand(CommandKind.Travel, [HomeOf(bia, "bia").Units[0].Id], x, y)));
        for (var i = 0; i < 400 && bia.Planet.Caravans.Count > 0; i++) net.Run(1);
        Assert.True(HomeOf(bia, "bia").Units.Count(u => u.Owner == 0) >= 3);
        var saved = bia.Planet.Save();
        Assert.Equal(saved, Planet.Load(saved).Save());
        Assert.Equal(bia.WorldId, Planet.Peek(saved)!.Id);
    }

    [Fact]
    public void Expedicao_de_quem_saiu_espera_parada()
    {
        var net = new Net();
        var ana = Host(net, invited: "bia");
        var bia = Enter(net, ana, "bia");
        net.Run(2);
        var village = HomeOf(bia, "bia");
        var free = (from i in Enumerable.Range(0, 16) let p = (X: i % 4, Y: i / 4) where ana.Planet!.OwnerOf(p.X, p.Y) is null && ana.Planet.InfoOf(p.X, p.Y).Sea == 0 select p).First();
        bia.Do(village, new RtsCommand(CommandKind.Travel, [village.Units[0].Id], free.X, free.Y));
        for (var i = 0; i < 400 && !ana.Planet!.Visited(free.X, free.Y); i++) net.Run(1);
        bia.Leave();
        net.Drop("bia");
        net.Run(1);
        var time = ana.Planet!.Region(free.X, free.Y).Time;
        net.Run(40);
        Assert.Equal(time, ana.Planet.Region(free.X, free.Y).Time);
        Assert.Single(ana.Planet.Region(free.X, free.Y).Units);
    }
}
