using System.Collections.Concurrent;

namespace EzProtec.Core.Rts;

/// <summary>O que o mapa-múndi mostra em cada ponto.</summary>
public enum Relief : byte { Plain, Fertile, Forest, Rock, Water, Sea }

/// <summary>
/// O relevo do mundo inteiro, em uma conta só: dada a posição, diz o que há ali, sem saber de regiões. Cada região é
/// um recorte dele, e por isso rios, mares, matas e serras seguem de uma para a outra. Só contas inteiras.
/// </summary>
public sealed class Geography
{
    private const int Size = World.Size, Whole = 65536;
    private static readonly ConcurrentDictionary<(uint, WorldKind), Geography> Known = [];

    private readonly uint _realm;
    private readonly WorldKind _kind;
    private readonly int _level; // abaixo desta altura é mar
    private readonly ConcurrentDictionary<(int, int), int> _sea = [];

    /// <summary>Somados à posição, sempre positivos: onde, no relevo sem fim da seed, fica o começo deste mundo.</summary>
    public int OriginX { get; private set; }
    public int OriginY { get; private set; }

    public static Geography Of(uint realm, WorldKind kind)
    {
        if (Known.Count > 64) Known.Clear();
        return Known.GetOrAdd((realm, kind), k => new Geography(k.Item1, k.Item2));
    }

    private Geography(uint realm, WorldKind kind)
    {
        (_realm, _kind, _level) = (realm, kind, kind == WorldKind.Oceans ? 33200 : 22500);
        // Procura um começo bom: a primeira região em terra e, em volta, lugar para as outras vilas.
        var (best, x, y) = (int.MinValue, 0, 0);
        for (var i = 0; i < 48; i++)
        {
            (OriginX, OriginY) = (100_000 + (int)(Hash(1, i) % 400_000), 100_000 + (int)(Hash(2, i) % 400_000));
            var home = SeaShare(0, 0, 8);
            var score = kind == WorldKind.Oceans ? -Math.Abs(home - 32) * 6 : -home * 12;
            for (var ry = 0; ry <= Planet.HomeRange; ry++) for (var rx = 0; rx <= Planet.HomeRange; rx++) score -= Math.Max(0, SeaShare(rx, ry, 3) - 45) / 2;
            if (score > best) (best, x, y) = (score, OriginX, OriginY);
        }
        (OriginX, OriginY) = (x, y);
    }

    private uint Hash(uint salt, int i) => MapGenerator.Hash(_realm + 700 + salt, i, 3);

    /// <summary>De 0 a 65535, em curvas suaves.</summary>
    private int Smooth(uint salt, int x, int y, int cell)
    {
        long Ease(int part) { var t = (long)part * Whole / cell; return t * t / Whole * (3L * Whole - 2 * t) / Whole; }
        int cx = x / cell, cy = y / cell;
        long fx = Ease(x % cell), fy = Ease(y % cell);
        long Corner(int px, int py) => MapGenerator.Hash(_realm + salt, px, py) >> 16;
        var top = Corner(cx, cy) * (Whole - fx) + Corner(cx + 1, cy) * fx >> 16;
        var bottom = Corner(cx, cy + 1) * (Whole - fx) + Corner(cx + 1, cy + 1) * fx >> 16;
        return (int)(top * (Whole - fy) + bottom * fy >> 16);
    }

    // As posições daqui em diante já somam a origem.

    private int Height(int x, int y) => (Smooth(601, x, y, 230) * 8 + Smooth(602, x, y, 97) * 4 + Smooth(603, x, y, 41) * 2 + Smooth(604, x, y, 13)) / 15;
    public bool IsSea(int x, int y) => Height(x, y) < _level;

    /// <summary>Os rios correm onde este campo cruza o meio: linhas longas e sinuosas, que não acabam em uma borda.</summary>
    public bool Bank(int x, int y) => Smooth(605, x, y, 170) * 5 + Smooth(606, x, y, 45) < 32768 * 6;

    public bool IsPond(int x, int y) => (Noise(607, x, y, 21) * 3 + Noise(608, x, y, 7)) / 4 > 186;

    private int Noise(uint salt, int x, int y, int cell) => MapGenerator.Noise(_realm + salt, x, y, cell);

    public Ground Soil(int x, int y)
    {
        var edge = (int)(MapGenerator.Hash(_realm + 609, x, y) % 14); // bordas irregulares
        // Serras nas terras altas, planícies férteis em faixas largas.
        var high = (Height(x, y) - 40000) / 260;
        if (Noise(610, x, y, 13) + Math.Clamp(high, -8, 60) > 178 + edge) return Ground.Rock;
        return Noise(611, x, y, 15) + (Smooth(612, x, y, 140) - 32768) / 900 > 158 + edge ? Ground.Fertile : Ground.Common;
    }

    /// <summary>De mata fechada a campo aberto; acima de 146 é mata.</summary>
    public int Forest(int x, int y) => (Noise(613, x, y, 11) * 2 + Noise(614, x, y, 5)) / 3 + (Smooth(615, x, y, 150) - 32768) / 620;

    /// <summary>Porcentagem de mar em uma região, por amostras.</summary>
    private int SeaShare(int regionX, int regionY, int samples)
    {
        var sea = 0;
        for (var j = 0; j < samples; j++)
            for (var i = 0; i < samples; i++)
                if (IsSea(OriginX + regionX * Size + (2 * i + 1) * Size / (2 * samples), OriginY + regionY * Size + (2 * j + 1) * Size / (2 * samples))) sea++;
        return sea * 100 / (samples * samples);
    }

    public int SeaShare(int regionX, int regionY) => _sea.GetOrAdd((regionX, regionY), r => SeaShare(r.Item1, r.Item2, 8));

    /// <summary>Um ponto do mapa-múndi, que representa um quadrado de <paramref name="step"/> casas; a posição é a partir da primeira região.</summary>
    public Relief At(int x, int y, int step)
    {
        (x, y) = (x + OriginX, y + OriginY);
        if (IsSea(x, y)) return Relief.Sea;
        var bank = Bank(x, y);
        if (bank != Bank(x + step, y) || bank != Bank(x, y + step) || IsPond(x, y)) return Relief.Water;
        return Soil(x, y) switch { Ground.Rock => Relief.Rock, _ when Forest(x, y) > 146 => Relief.Forest, Ground.Fertile => Relief.Fertile, _ => Relief.Plain };
    }
}
