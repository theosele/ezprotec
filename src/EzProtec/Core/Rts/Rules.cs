namespace EzProtec.Core.Rts;

public enum Resource : byte { Food, Wood, Stone, Metal }
public enum NodeKind : byte { None, Tree, Berry, Stone, Metal }
public enum Order : byte { Idle, Move, Gather, Farm, Build }
public enum BuildingKind : byte { Center, Hut, Storage, Farm, House, Workshop }
public enum CommandKind : byte { Order, Stop, Place, Train, CancelTrain, Rally, Demolish, Advance, Work }
public enum BuildingGroup : byte { None, Housing, Production, Storage }

/// <summary>
/// Tudo o que um jogador pode fazer passa por aqui; a tela nunca altera o mundo diretamente.
/// <paramref name="Arg"/> é o id da construção; em <see cref="CommandKind.Place"/>, o tipo dela; em <see cref="CommandKind.Work"/>, o <see cref="NodeKind"/>.
/// </summary>
public sealed record RtsCommand(CommandKind Kind, int[]? Units = null, int X = 0, int Y = 0, int Arg = 0);

public sealed record BuildingSpec(BuildingGroup Group, string Name, string Help, int Size, int Work, int Room, int Era, bool DropOff, params int[] Cost);

/// <summary>Números do jogo. Tempos em passos da simulação, 10 por segundo.</summary>
public static class Rules
{
    public const int TicksPerSecond = 10;
    public const int Capacity = 10, StraightStep = 4, DiagonalStep = 6;
    public const int TrainTicks = 100, MaxQueue = 5, MaxUnits = 60, StartUnits = 3;
    public const int AdvanceTicks = 300, AdvanceUnits = 8;

    public static readonly int[] StartStock = [60, 60, 0, 0];
    public static readonly int[] VillagerCost = [25, 0, 0, 0];
    public static readonly int[] AdvanceCost = [120, 120, 40, 0];
    public static readonly string[] Eras = ["Fogueira", "Aldeia"];
    public static readonly string[] ResourceNames = ["Comida", "Madeira", "Pedra", "Metal"];

    /// <summary>Na ordem de <see cref="BuildingKind"/>.</summary>
    private static readonly BuildingSpec[] Buildings =
    [
        new(BuildingGroup.None, "Fogueira", "O coração da vila. Cria aldeões e recebe recursos.", 3, 1, 5, 0, true, 0, 0, 0, 0),
        new(BuildingGroup.Housing, "Cabana", "Abriga mais 4 aldeões.", 2, 120, 4, 0, false, 0, 30, 0, 0),
        new(BuildingGroup.Storage, "Depósito", "Recebe recursos. Construa perto de árvores e pedras.", 2, 120, 0, 0, true, 0, 40, 0, 0),
        new(BuildingGroup.Production, "Roça", "Comida que não acaba. Trabalha um aldeão por vez.", 2, 100, 0, 1, false, 0, 50, 0, 0),
        new(BuildingGroup.Housing, "Casa", "Abriga mais 8 aldeões.", 2, 200, 8, 1, false, 0, 50, 30, 0),
        new(BuildingGroup.Production, "Oficina", "Todos os aldeões coletam mais rápido.", 3, 300, 0, 1, false, 0, 80, 60, 20),
    ];

    public static BuildingSpec Of(BuildingKind kind) => Buildings[(int)kind];
    public static int BuildingCount => Buildings.Length;

    public static Resource Yields(NodeKind kind) => kind switch
    {
        NodeKind.Berry => Resource.Food, NodeKind.Stone => Resource.Stone, NodeKind.Metal => Resource.Metal, _ => Resource.Wood,
    };

    public static int FullAmount(NodeKind kind) => kind switch
    {
        NodeKind.Tree => 40, NodeKind.Berry => 60, NodeKind.Stone => 150, NodeKind.Metal => 120, _ => 0,
    };

    /// <summary>Tempo até nascer de novo depois de acabar; 0 para o que não volta.</summary>
    public static int RegrowTicks(NodeKind kind) => kind switch
    {
        NodeKind.Tree => 240 * TicksPerSecond, NodeKind.Berry => 120 * TicksPerSecond, _ => 0,
    };

    /// <summary>Passos para colher uma unidade.</summary>
    public static int GatherTicks(Resource resource, bool workshop) =>
        (resource switch { Resource.Food => 10, Resource.Wood => 10, Resource.Stone => 13, _ => 15 }) * (workshop ? 7 : 10) / 10;

    public static int FarmTicks(bool workshop) => workshop ? 11 : 15;
}
