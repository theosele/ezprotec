using System.IO;
using System.Security.Cryptography;
using System.Text;
using EzProtec.Core;
using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>
/// Os mundos com amigos: os guardados aqui, os que alguém está jogando agora e os convites. Liga a partida aberta, no máximo
/// uma, à rede. Tudo roda na thread da interface.
/// </summary>
internal sealed class VillageLobby(ChatStore store, ChatNode node)
{
    /// <summary>Quem conduz avisa a cada 5 s; sem aviso por este tempo, o mundo deixou de estar aberto.</summary>
    private const long OpenFor = 16_000;

    private sealed record Live(string Host, PlanetCard Card, long Seen);

    private readonly Dictionary<string, Live> _open = [];
    private readonly Dictionary<string, long> _refused = []; // o anfitrião leva um instante para saber
    private SharedGame? _game;
    private System.Windows.Forms.Timer? _wait;
    private List<PlanetCard>? _saved;

    /// <summary>A lista de mundos mudou.</summary>
    public event Action? Changed;
    public event Action? InviteArrived;
    /// <summary>O mundo chegou e pode ser mostrado.</summary>
    public event Action<SharedGame>? Ready;
    public event Action<string>? Failed;

    private static readonly string Version = $"{Application.ProductVersion.Split('+')[0]}/{World.FormatVersion}.{Planet.FormatVersion}";
    private List<PlanetCard> Saved => _saved ??= store.SharedVillages();
    private bool IsMine(PlanetCard card) => card.Members.Contains(store.Identity.Id);

    /// <summary>Continua assim mesmo que todos recusem: o lugar da vila só deste computador já pode ter outra.</summary>
    public bool IsForFriends(Planet planet) => planet.Homes.Count > 1 || planet.Invited.Count > 0 || Saved.Exists(c => c.Id == planet.Id);
    public bool HasSolo => store.HasSoloVillage;
    public bool HasInvite { get { Expire(); return _open.Values.Any(l => !IsMine(l.Card)); } }
    /// <summary>O mundo com amigos em que se jogou por último, se ainda existe.</summary>
    public string? Last => store.VillageLast is { Length: > 0 } id && (Saved.Exists(c => c.Id == id) || _open.ContainsKey(id)) ? id : null;

    public (string Id, string Name)[] Friends() => [.. store.Contacts.Where(c => node.IsOnline(c.Id)).Select(c => (c.Id, store.NameOf(c.Id))).OrderBy(p => p.Item2, StringComparer.CurrentCultureIgnoreCase)];

    public List<Realm> List(SharedGame? shown)
    {
        Expire();
        var me = store.Identity.Id;
        string Names(IEnumerable<string> keys) { string[] names = [.. keys.Where(k => k != me).Select(k => store.NameOf(k))]; return names.Length switch { 0 => "", 1 => names[0], _ => string.Join(", ", names[..^1]) + " e " + names[^1] }; }
        var list = new List<Realm>();
        foreach (var (id, live) in _open.Where(o => !IsMine(o.Value.Card))) list.Add(new Realm(id, store.NameOf(live.Host), "Convite", true, true, false));
        foreach (var card in Saved.Concat(_open.Values.Select(l => l.Card).Where(c => IsMine(c) && !Saved.Exists(s => s.Id == c.Id))))
        {
            var here = shown?.WorldId == card.Id;
            var who = Names(card.Members);
            var about = here ? shown!.Roster.Count > 1 ? $"{shown.Roster.Count} no jogo" : "Aberto aqui" : _open.TryGetValue(card.Id, out var live) ? $"{store.NameOf(live.Host)} está jogando" : $"Dia {card.Time / World.DayTicks + 1}";
            list.Add(new Realm(card.Id, "Com " + (who != "" ? who : Names(card.Invited) is { Length: > 0 } waiting ? waiting + " (convite)" : "amigos"), about, false, _open.ContainsKey(card.Id), here));
        }
        if (HasSolo) list.Add(new Realm("", "Só você", "", false, false, shown is not null && shown.Planet is { } planet && !IsForFriends(planet)));
        return list;
    }

    private void Expire()
    {
        foreach (var (id, live) in _open.ToArray()) if (Environment.TickCount64 - live.Seen > OpenFor || !node.IsOnline(live.Host)) _open.Remove(id);
    }

    // ---------- Abrir ----------

    public SharedGame Host(Planet planet) => Use(SharedGame.Open(planet, store.Identity.Id, store.MyName, Version, node.SendGame, node.IsOnline, () => Environment.TickCount64));

    private SharedGame Use(SharedGame game)
    {
        StopWaiting();
        _game?.Leave(); // desistiu de entrar em outro: quem conduz lá precisa saber
        _game = game;
        game.Discarded += copy =>
        {
            try { store.KeepVillageCopy(copy, game.WorldId); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* o mundo que continua não depende dela */ }
        };
        game.RosterChanged += () => Changed?.Invoke();
        return game;
    }

    /// <summary>Entra onde alguém está jogando ou abre a cópia daqui; <see cref="Ready"/> vem quando houver o que mostrar.</summary>
    public void Enter(string id)
    {
        Expire();
        Planet? mine = null;
        try { if (store.LoadVillage(id) is { } data) mine = Planet.Load(data); }
        catch (Exception e) when (e is InvalidDataException or CryptographicException) { store.SetVillageAside(id); _saved = null; } // o amigo pode ter uma cópia boa
        if (!_open.TryGetValue(id, out var live))
        {
            if (mine is not null) Ready?.Invoke(Host(mine));
            else { _saved = null; Changed?.Invoke(); Failed?.Invoke("Este mundo não está mais aberto."); }
            return;
        }
        var game = Use(SharedGame.Join(id, live.Host, mine, store.Identity.Id, store.MyName, Version, node.SendGame, node.IsOnline, () => Environment.TickCount64));
        game.Ended += reason => { if (_wait is null || _game != game) return; StopWaiting(); _game = null; Failed?.Invoke(reason); };
        _wait = new System.Windows.Forms.Timer { Interval = 60 };
        _wait.Tick += (_, _) =>
        {
            game.Step(0);
            if (_wait is null || game.Role is not (GameRole.Following or GameRole.Hosting)) return;
            StopWaiting();
            Ready?.Invoke(game);
        };
        _wait.Start();
    }

    private void StopWaiting() { _wait?.Dispose(); _wait = null; }

    public void Refuse(string id)
    {
        if (!_open.Remove(id, out var live)) return;
        _refused[id] = Environment.TickCount64;
        node.SendGame(live.Host, new GamePacket(id, "refuse"));
        Changed?.Invoke();
    }

    /// <summary>Um mundo com amigos vai para o arquivo dele; a vila de uma pessoa só, para o dela.</summary>
    public void Save(SharedGame game)
    {
        if (game.Planet is not { } planet) return;
        var friends = IsForFriends(planet);
        var moving = friends && !Saved.Exists(c => c.Id == planet.Id);
        store.SaveVillage(planet.Save(), friends ? planet.Id : "");
        if (moving && SoloId() == planet.Id) store.RemoveSoloVillage();
        store.VillageLast = friends ? planet.Id : "";
        _saved = null;
        Changed?.Invoke();
    }

    /// <summary>Só este computador esquece o mundo: os amigos continuam com a cópia deles.</summary>
    public void Delete(string id)
    {
        store.DeleteVillage(id);
        _saved = null;
        Changed?.Invoke();
    }

    private string? SoloId()
    {
        try { return store.LoadVillage() is { } data ? Planet.Peek(data)?.Id : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return null; }
    }

    // ---------- Rede ----------

    public void OnContactChanged(string id)
    {
        _game?.OnContact(id);
        Changed?.Invoke();
    }

    public void OnPacket(string from, GamePacket packet)
    {
        if (packet.Action == "open") Notice(from, packet);
        else if (packet.Action == "bye" && _open.TryGetValue(packet.World, out var live) && live.Host == from) { _open.Remove(packet.World); Changed?.Invoke(); }
        if (_game is { Role: not GameRole.Over } game && game.WorldId == packet.World) game.OnPacket(from, packet);
        else if (packet.Action is "join" or "do" or "sum" or "turn") node.SendGame(from, new GamePacket(packet.World, packet.Action == "join" ? "no" : "bye", 0, packet.Action == "join" ? Say("Este mundo não está mais aberto.") : null));
    }

    private static byte[] Say(string text)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, Encoding.UTF8)) w.Write(text);
        return stream.ToArray();
    }

    private void Notice(string from, GamePacket packet)
    {
        PlanetCard card;
        try { using var r = new BinaryReader(new MemoryStream(packet.Data ?? []), Encoding.UTF8); card = PlanetCard.Read(r); }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or ArgumentException) { return; }
        var me = store.Identity.Id;
        if (card.Id != packet.World || !card.Members.Contains(from) || _refused.TryGetValue(card.Id, out var when) && Environment.TickCount64 - when < 10_000 || !IsMine(card) && !card.Invited.Contains(me)) return;
        var isNew = !_open.ContainsKey(card.Id);
        if (isNew && _open.Count >= 50) return;
        _open[card.Id] = new Live(from, card, Environment.TickCount64);
        if (!isNew) return;
        Changed?.Invoke();
        if (!IsMine(card) && _game?.WorldId != card.Id) InviteArrived?.Invoke();
    }
}
