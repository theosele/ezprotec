using EzProtec.Core;
using EzProtec.Core.Uno;

namespace EzProtec.UI.Uno;

/// <summary>O convite como aparece na conversa.</summary>
/// <param name="Button">Null se não há o que fazer nele.</param>
internal sealed record InviteCard(string Title, string Status, string Names, string[] Faces, string? Button);

/// <summary>Os textos de uma partida, iguais na conversa e na aba de jogos.</summary>
internal static class UnoText
{
    public static string Title(ChatStore store, string host, Group? group = null) => host == store.Identity.Id ? "Seu UNO" : "UNO de " + store.NameOf(host, group);

    public static string Status(UnoInvite invite, string me) => invite switch
    {
        { Lost: true, Phase: not UnoPhase.Closed } => "Sem conexão",
        { Phase: UnoPhase.Waiting, View.People.Length: var n } => n == UnoGame.MaxPlayers ? $"Cheia · {n}/{n}" : $"Esperando · {n}/{UnoGame.MaxPlayers}",
        { Phase: UnoPhase.Playing, View.People.Length: var n } => $"Em jogo · {n}",
        { View: { Winner.Length: > 0 } view } => (view.Winner == me ? "Você" : view.WinnerName) + " venceu",
        _ => "Encerrada",
    };

    public static string? Button(UnoInvite invite) => invite.Joined ? "Abrir" : invite.CanJoin ? "Entrar" : null;

    public static string Names(UnoInvite invite, string me) => string.Join(", ", (invite.View?.People ?? []).Select(p => p.Id == me ? "você" : p.Name));

    public static InviteCard Card(ChatStore store, UnoInvite invite, string host, Group? group) =>
        new(Title(store, host, group), Status(invite, store.Identity.Id), Names(invite, store.Identity.Id), [.. (invite.View?.People ?? []).Select(p => p.Id)], Button(invite));
}
