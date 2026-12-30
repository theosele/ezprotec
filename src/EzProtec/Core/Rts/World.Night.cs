namespace EzProtec.Core.Rts;

/// <summary>Dia e noite. No escuro se trabalha e se enxerga menos, e as onças ficam ousadas; perto da luz tudo segue igual.</summary>
public sealed partial class World
{
    public const int DayTicks = 4800, NightAt = 3600;
    private const int MaxLight = 8;

    /// <summary>De 0, o amanhecer, até <see cref="DayTicks"/>.</summary>
    public int Hour => Clock % DayTicks;
    public int Day => Clock / DayTicks + 1;
    /// <summary>A hora do mundo inteiro. O tempo da região para quando não há ninguém nela; o dia, não.</summary>
    internal int Clock { get => Time + _clockAhead; set => _clockAhead = value - Time; }
    private int _clockAhead;
    public bool IsNight => Lively && Hour >= NightAt;

    /// <summary>Quanto escureceu, de 0 a 100, com um crepúsculo de cada lado.</summary>
    public int Darkness => !Lively ? 0 : Math.Clamp(Math.Min(Hour - NightAt + 150, DayTicks - Hour) / 3, 0, 100);

    private readonly byte[] _light = new byte[Size * Size];
    private bool _relight = true;

    /// <summary>Alcance da luz de cada construção pronta, em casas.</summary>
    private static int GlowOf(BuildingKind kind) => kind switch { BuildingKind.Center => 11, BuildingKind.Camp => 9, BuildingKind.Torch => 8, _ => 4 };

    /// <summary>De 0, sem luz, a 8.</summary>
    public int LightAt(int x, int y)
    {
        if (_relight) Relight();
        return _light[At(x, y)];
    }

    private void Relight()
    {
        _relight = false;
        Array.Clear(_light);
        foreach (var b in Buildings)
        {
            if (!b.Done) continue;
            var reach = GlowOf(b.Kind);
            for (var y = Math.Max(0, b.Y - reach); y < Math.Min(Size, b.Y + b.Spec.Size + reach); y++)
                for (var x = Math.Max(0, b.X - reach); x < Math.Min(Size, b.X + b.Spec.Size + reach); x++)
                {
                    int dx = Math.Max(0, Math.Max(b.X - x, x - b.X - b.Spec.Size + 1)), dy = Math.Max(0, Math.Max(b.Y - y, y - b.Y - b.Spec.Size + 1));
                    var light = Math.Clamp(reach + 1 - PathFinder.Distance(dx, dy) / 10, 0, MaxLight);
                    if (light > _light[At(x, y)]) _light[At(x, y)] = (byte)light;
                }
        }
    }

    /// <summary>É noite e não há luz ali.</summary>
    public bool IsDark(int x, int y) => IsNight && LightAt(x, y) == 0;
}
