using System.Security.Cryptography;
using System.Text.Json;

namespace EzProtec.Core;

public sealed record Member(string Id, string Name);

/// <summary>
/// Grupo sem servidor. A lista de participantes é assinada por quem criou o grupo, então qualquer participante
/// pode repassá-la a outro sem poder alterá-la. As mensagens vão cifradas, separadamente, para cada pessoa.
/// </summary>
public sealed class Group
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Owner { get; set; } = "";
    /// <summary>Aumenta a cada mudança; uma lista mais antiga nunca substitui uma mais nova.</summary>
    public int Revision { get; set; }
    /// <summary>Vazia depois que o dono encerra o grupo.</summary>
    public Member[] Members { get; set; } = [];
    /// <summary>Só no PC do dono: quem saiu e precisa ser avisado.</summary>
    public string[] Removed { get; set; } = [];
    /// <summary>O usuário saiu ou tirou o grupo da lista.</summary>
    public bool Left { get; set; }
    public int Unread { get; set; }
    public SignedGroup? Signed { get; set; }

    public bool Has(string id) => Array.Exists(Members, m => m.Id == id);
}

public sealed record SignedGroup(byte[] Payload, byte[] Key, byte[] Signature);

public sealed partial class ChatStore
{
    public const int MaxMembers = 50;
    private const int MaxGroups = 200;

    internal sealed record GroupInfo(string Id, string Name, string Owner, int Revision, Member[] Members);

    /// <summary>Os Ids de grupo têm formato próprio, porque também viram nome de arquivo.</summary>
    public static bool IsGroup(string id) => id.Length == 33 && id[0] == 'g' && id.AsSpan(1).IndexOfAnyExcept("0123456789abcdef") < 0;
    private static bool IsPerson(string id) => id.Length == 64 && id.AsSpan().IndexOfAnyExcept("0123456789abcdef") < 0;

    public List<Group> Groups { get { lock (_gate) return [.. _state.Groups]; } }
    public Group? FindGroup(string id) { lock (_gate) return _state.Groups.Find(g => g.Id == id); }

    /// <summary>O usuário participa e pode enviar.</summary>
    public bool IsActive(Group group) => !group.Left && group.Has(Identity.Id);

    /// <summary>Nome salvo nos contatos ou, para quem não é conhecido, o informado pelo dono do grupo.</summary>
    public string NameOf(string id, Group? group = null) =>
        id == Identity.Id ? MyName : Find(id)?.Name ?? group?.Members.FirstOrDefault(m => m.Id == id)?.Name ?? "Ex-participante";

    public Group CreateGroup(string name, IEnumerable<string> people)
    {
        lock (_gate)
        {
            if (_state.Groups.Count >= MaxGroups) throw new InvalidOperationException("Limite de grupos atingido.");
            var group = new Group { Id = "g" + Guid.NewGuid().ToString("N"), Owner = Identity.Id };
            SetGroup(group, name, people);
            _state.Groups.Add(group);
            SaveState();
            return group;
        }
    }

    /// <summary>Muda nome e participantes. Só o dono pode.</summary>
    public void UpdateGroup(string id, string name, IEnumerable<string> people)
    {
        lock (_gate)
        {
            if (FindGroup(id) is not { } group || group.Owner != Identity.Id || !IsActive(group)) return;
            SetGroup(group, name, people);
            SaveState();
        }
    }

    private void SetGroup(Group group, string name, IEnumerable<string> people)
    {
        Member[] members = [new(Identity.Id, MyName), .. people.Where(p => p != Identity.Id).Distinct().Select(p => new Member(p, NameOf(p, group)))];
        if (members.Length > MaxMembers) throw new InvalidOperationException($"Um grupo pode ter até {MaxMembers} pessoas.");
        name = CleanName(name);
        Sign(group, name == "" ? "Grupo" : name, members);
    }

    private void Sign(Group group, string name, Member[] members)
    {
        group.Removed = [.. group.Removed.Concat(group.Members.Select(m => m.Id)).Distinct()
            .Where(id => id != Identity.Id && !Array.Exists(members, m => m.Id == id))];
        group.Name = name;
        group.Members = members;
        group.Revision++;
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new GroupInfo(group.Id, name, group.Owner, group.Revision, members), AppJson.Default.GroupInfo);
        group.Signed = new SignedGroup(payload, Identity.PublicKey, Identity.Sign(ToSign(payload)));
    }

    private static byte[] ToSign(byte[] payload) => [.. "ezchat v1 group"u8, .. payload];

    /// <summary>Recebe a lista assinada pelo dono. Retorna o Id do grupo se algo mudou.</summary>
    internal string? AcceptGroup(SignedGroup signed)
    {
        if (signed.Payload is null || signed.Key is null || signed.Signature is null
            || !Identity.Verify(signed.Key, ToSign(signed.Payload), signed.Signature)) return null;
        var info = JsonSerializer.Deserialize(signed.Payload, AppJson.Default.GroupInfo);
        if (info?.Id is null || info.Owner is null || info.Members is null || info.Name is null) return null;
        if (!IsGroup(info.Id) || info.Owner != Identity.IdOf(signed.Key) || info.Owner == Identity.Id) return null;
        if (info.Members.Length > MaxMembers || info.Members.Any(m => m?.Id is null || !IsPerson(m.Id))) return null;

        lock (_gate)
        {
            var isIn = info.Members.Any(m => m.Id == Identity.Id);
            var group = FindGroup(info.Id);
            if (group is null)
            {
                if (!isIn || _state.Groups.Count >= MaxGroups) return null;
                _state.Groups.Add(group = new Group { Id = info.Id, Owner = info.Owner });
            }
            else if (group.Owner != info.Owner || info.Revision <= group.Revision) return null;
            // Quem saiu só volta se o dono, já sabendo da saída, adicionar de novo.
            if (group.Left && isIn && !group.Has(Identity.Id)) group.Left = false;
            var name = CleanName(info.Name);
            group.Name = name == "" ? "Grupo" : name;
            group.Members = [.. info.Members.DistinctBy(m => m.Id).Select(m => new Member(m.Id, CleanName(m.Name)))];
            group.Revision = info.Revision;
            group.Signed = signed;
            SaveState();
            return group.Id;
        }
    }

    /// <summary>Sai do grupo (ou o encerra, se for o dono) e apaga a conversa deste computador.</summary>
    public void LeaveGroup(string id)
    {
        lock (_gate)
        {
            if (FindGroup(id) is not { } group) return;
            if (group.Owner == Identity.Id && group.Members.Length > 0) Sign(group, group.Name, []);
            group.Left = true;
            ClearHistory(id);
            DeleteGroupPhoto(id);
        }
    }

    /// <summary>No PC do dono: um participante pediu para sair.</summary>
    internal bool RemoveMember(string groupId, string personId)
    {
        lock (_gate)
        {
            if (FindGroup(groupId) is not { } group || group.Owner != Identity.Id || personId == Identity.Id || !group.Has(personId)) return false;
            Sign(group, group.Name, [.. group.Members.Where(m => m.Id != personId)]);
            SaveState();
            return true;
        }
    }
}
