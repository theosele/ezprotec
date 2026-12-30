namespace EzProtec.Core.Rts;

/// <summary>O modo Um só deus: a vila convertida passa a seguir o deus de quem a converteu, sem sair do jogo. Vence quem reunir todas.</summary>
public sealed partial class Planet
{
    /// <summary>Vila convertida -> a de quem ela segue, que nunca segue outra.</summary>
    private readonly Dictionary<string, string> _lords = [];

    /// <summary>A vila cujo deus o jogador segue; a própria, se ninguém o converteu.</summary>
    public string LordOf(string key) => _lords.GetValueOrDefault(key, key);

    /// <summary>De quem é o único deus que restou, ou null.</summary>
    public string? Champion => ending == Ending.OneGod && _homes.Count > 1 && _homes.Keys.Select(LordOf).Distinct().Count() == 1 ? LordOf(_homes.Keys.First()) : null;

    private void Convert(string winner, string loser)
    {
        var (lord, before) = (LordOf(winner), LordOf(loser));
        if (lord == before) return;
        // Quem já seguia a vila convertida vai junto.
        foreach (var key in _homes.Keys) if (key == loser || LordOf(key) == loser) _lords[key] = lord;
        foreach (var key in _homes.Keys) Notices.Add((key, key == loser ? $"Sua vila agora segue o deus de {NameOf(lord)}." : $"A vila de {NameOf(loser)} agora segue o deus de {NameOf(lord)}.", HomeOf(loser)));
        if (Champion is { } champion) foreach (var key in _homes.Keys) Notices.Add((key, $"Um só deus: vitória de {NameOf(champion)}!", HomeOf(champion)));
    }
}
