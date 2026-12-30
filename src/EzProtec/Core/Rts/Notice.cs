namespace EzProtec.Core.Rts;

/// <summary>Como a notícia aparece: de passagem, ou guardada na lateral até a pessoa ver.</summary>
public enum NewsKind : byte { Passing, Good, Bad, Research, Faith }

/// <param name="Tile">Onde aconteceu, ou -1.</param>
public readonly record struct Notice(int Player, string Text, NewsKind Kind = NewsKind.Passing, int Tile = -1)
{
    public static implicit operator Notice((int Player, string Text) passing) => new(passing.Player, passing.Text);
}
