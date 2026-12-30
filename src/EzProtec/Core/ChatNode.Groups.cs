namespace EzProtec.Core;

public sealed partial class ChatNode
{
    public event Action<string>? GroupChanged;

    public Group CreateGroup(string name, IEnumerable<string> people)
    {
        var group = _store.CreateGroup(name, people);
        SyncGroup(group.Id);
        return group;
    }

    public void UpdateGroup(string id, string name, IEnumerable<string> people)
    {
        _store.UpdateGroup(id, name, people);
        SyncGroup(id);
    }

    public void LeaveGroup(string id)
    {
        _store.LeaveGroup(id);
        SyncGroup(id);
    }

    /// <summary>Avisa a interface e manda o que falta (lista, mensagens ou pedido de saída) a quem está on-line.</summary>
    private void SyncGroup(string id)
    {
        GroupChanged?.Invoke(id);
        if (_store.FindGroup(id) is not { } group) return;
        foreach (var person in group.Members.Select(m => m.Id).Concat(group.Removed).Append(group.Owner).Distinct())
            _ = FlushAsync(person);
    }

    private async Task FlushGroupsAsync(string id, Link link)
    {
        foreach (var group in _store.Groups)
        {
            var mine = group.Owner == _store.Identity.Id;
            if (group.Left && !mine)
            {
                if (group.Owner == id && group.Has(_store.Identity.Id) && link.Sent.Add($"{group.Id}:sair:{group.Revision}"))
                    await SendAsync(link, new Envelope("gleave", Group: group.Id));
                continue;
            }
            // A lista vai antes das mensagens, para quem ainda não conhece o grupo saber quem participa.
            if (group.Signed is { } signed && (group.Has(id) || (mine && group.Removed.Contains(id)))
                && link.Sent.Add($"{group.Id}:{group.Revision}"))
                await SendAsync(link, new Envelope("group", Signed: signed));
            if (!_store.IsActive(group) || !group.Has(id)) continue;
            foreach (var m in _store.Messages(group.Id).Where(m => m.Mine && m.Waiting.Contains(id)))
                if (link.Sent.Add(m.Id))
                    await SendAsync(link, new Envelope("gmsg", m.Id, m.Text, m.Ts, Group: group.Id, File: m.File, Uno: m.Uno));
        }
    }

    private async Task OnGroupMessage(string id, Link link, Envelope e, ChatMessage message)
    {
        // Sem confirmação, quem enviou continua guardando a mensagem até as listas coincidirem.
        if (_store.FindGroup(e.Group!) is not { } group || !_store.IsActive(group) || !group.Has(id)) return;
        if (_store.Add(group.Id, message with { From = id })) MessageAdded?.Invoke(group.Id, message with { From = id });
        await SendAsync(link, new Envelope("gack", e.Id, Group: group.Id));
    }
}
