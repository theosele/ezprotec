namespace EzProtec.Core.Rts;

public enum Resource : byte { Food, Wood, Stone, Metal, Hide }
public enum NodeKind : byte { None, Tree, Berry, Stone, Metal, Fruit, Fish, Ruin }
/// <summary>Os três últimos são água; no vau se anda como em terra, na água rasa, devagar, e na funda, não.</summary>
public enum Ground : byte { Common, Fertile, Sand, Rock, Ford, Shallow, Deep }
public enum Order : byte { Idle, Move, Gather, Tend, Build, Mine, Study, Fence, Capture, Hunt, Care, Board, Mount, Leave }
public enum BuildingKind : byte { Center, Hut, Storage, House, Workshop, Mine, School, Dock, Camp }
public enum CommandKind : byte { Order, Stop, Place, Train, CancelTrain, Rally, Demolish, Research, Work, Zone, Priority, Release, Animal, Mount, Dismount, Travel }
/// <summary>Áreas do mapa. As depois de <see cref="Pasture"/> só existem como comando: fazer cerca, fazer cercado, marcar animais e fazer ponte.</summary>
public enum ZoneKind : byte { None, Grow, Fruit, Chop, Fish, Pasture, Fence, Pen, Capture, Hunt, Bridge }
/// <summary>Tarefas que um aldeão livre escolhe sozinho.</summary>
public enum Duty : byte { Build, Grow, Fruit, Fish, Chop, Mine, Study, Animals, Hunt }
public enum BuildingGroup : byte { None, Housing, Production, Storage, Knowledge, Water }

/// <summary>
/// Tudo o que um jogador pode fazer passa por aqui; a tela nunca altera o mundo diretamente.
/// <paramref name="Arg"/> é o id da construção; em <see cref="CommandKind.Place"/>, o tipo dela; em <see cref="CommandKind.Work"/>, o <see cref="NodeKind"/>; em <see cref="CommandKind.Research"/>, a <see cref="Tech"/>.
/// Em <see cref="CommandKind.Zone"/>, o <see cref="ZoneKind"/>, com None para apagar, e a área vai até <paramref name="X2"/>, <paramref name="Y2"/>.
/// Em <see cref="CommandKind.Priority"/>, o nível, de 0 (nunca) a 3 (alta), e <paramref name="X"/> é a <see cref="Duty"/>.
/// Em <see cref="CommandKind.Animal"/>, o id do animal, e <paramref name="X"/> é a <see cref="AnimalTask"/>.
/// Em <see cref="CommandKind.Travel"/>, <paramref name="X"/> e <paramref name="Y"/> são a região de destino, o número de animais que vão junto, e <paramref name="Cargo"/>, quanto levar de cada recurso.
/// </summary>
public sealed record RtsCommand(CommandKind Kind, int[]? Units = null, int X = 0, int Y = 0, int Arg = 0, int X2 = 0, int Y2 = 0, int[]? Cargo = null);

public sealed record BuildingSpec(BuildingGroup Group, string Name, string Help, int Size, int Work, int Room, int Era, bool DropOff, params int[] Cost);

/// <summary>Números do jogo. Tempos em passos da simulação, 10 por segundo.</summary>
public static class Rules
{
    public const int TicksPerSecond = 10;
    public const int BaseCapacity = 10, MaxCapacity = 40, StraightStep = 4, DiagonalStep = 6;
    /// <summary>Na água rasa se anda a um terço da velocidade.</summary>
    public const int WadeSlowdown = 3;
    public const int TrainTicks = 100, MaxQueue = 5, MaxUnits = 60, StartUnits = 3;
    public const int AdvanceUnits = 8;

    public static readonly int[] StartStock = [60, 60, 0, 0, 0];
    public static readonly int[] VillagerCost = [25, 0, 0, 0];
    public static readonly string[] Eras = ["Fogueira", "Aldeia"];
    public static readonly string[] ResourceNames = ["Comida", "Madeira", "Pedra", "Metal", "Couro e lã"];

    /// <summary>Na ordem de <see cref="BuildingKind"/>.</summary>
    private static readonly BuildingSpec[] Buildings =
    [
        new(BuildingGroup.None, "Fogueira", "O coração da vila. Cria aldeões e recebe recursos.", 3, 1, 5, 0, true, 0, 0, 0, 0),
        new(BuildingGroup.Housing, "Cabana", "Abriga mais 4 aldeões.", 2, 120, 4, 0, false, 0, 30, 0, 0),
        new(BuildingGroup.Storage, "Depósito", "Recebe recursos. Construa perto de árvores e pedras.", 2, 120, 0, 0, true, 0, 40, 0, 0),
        new(BuildingGroup.Housing, "Casa", "Abriga mais 8 aldeões.", 2, 200, 8, 1, false, 0, 50, 30, 0),
        new(BuildingGroup.Production, "Oficina", "Todos os aldeões coletam mais rápido.", 3, 300, 0, 1, false, 0, 80, 60, 20),
        new(BuildingGroup.Production, "Mina", "Pedra e metal que não acabam, até 4 aldeões. Só em solo rochoso.", 2, 250, 0, 0, false, 0, 60, 0, 0),
        new(BuildingGroup.Knowledge, "Casa do saber", "Onde até 3 aldeões estudam a pesquisa escolhida.", 2, 150, 0, 0, false, 0, 40, 0, 0),
        new(BuildingGroup.Water, "Cais", "Na margem. Faz até 3 barcos e recebe recursos.", 2, 200, 0, 0, true, 0, 60, 0, 0),
        new(BuildingGroup.None, "Acampamento", "Onde a caravana guarda o que junta nesta região. O que ficar aqui espera a próxima visita.", 2, 1, 6, 0, true, 0, 0, 0, 0),
    ];

    public static BuildingSpec Of(BuildingKind kind) => Buildings[(int)kind];
    public static int BuildingCount => Buildings.Length;

    public static Resource Yields(NodeKind kind) => kind switch
    {
        NodeKind.Berry or NodeKind.Fruit or NodeKind.Fish => Resource.Food, NodeKind.Stone => Resource.Stone, NodeKind.Metal => Resource.Metal, _ => Resource.Wood,
    };

    public static int FullAmount(NodeKind kind) => kind switch
    {
        NodeKind.Tree => 40, NodeKind.Berry => 60, NodeKind.Stone => 150, NodeKind.Metal => 120, NodeKind.Fruit => 50, NodeKind.Fish => 60, NodeKind.Ruin => 30, _ => 0,
    };

    /// <summary>Tempo até nascer de novo depois de acabar; 0 para o que não volta.</summary>
    public static int RegrowTicks(NodeKind kind) => kind switch
    {
        NodeKind.Tree => 240 * TicksPerSecond, NodeKind.Berry => 120 * TicksPerSecond, NodeKind.Fruit => 90 * TicksPerSecond, NodeKind.Fish => 150 * TicksPerSecond, _ => 0,
    };

    /// <summary>Passos para colher uma unidade.</summary>
    public static int GatherTicks(NodeKind kind) => kind switch { NodeKind.Stone => 13, NodeKind.Metal => 15, NodeKind.Fish => 14, NodeKind.Ruin => 12, _ => 10 };

    /// <summary>Arbustos e árvores de fruta são a mesma tarefa: quem termina um segue para o outro.</summary>
    public static NodeKind Job(NodeKind kind) => kind == NodeKind.Fruit ? NodeKind.Berry : kind;

    public const int MineTicks = 18, Students = 3;

    public static readonly string[] GroundNames = ["Solo comum", "Solo fértil", "Areia", "Rocha", "Vau", "Água rasa", "Água funda"];

    /// <summary>Quanto a terra rende para plantar, em porcentagem.</summary>
    public static int Fertility(Ground ground) => ground switch { Ground.Fertile => 150, Ground.Common => 100, Ground.Sand => 50, _ => 0 };
    public static int GrowTicks(int fertility) => 90_000 / Math.Max(25, fertility);
    public const int SowTicks = 20, HarvestTicks = 20, CropYield = 5, MaxZoneTiles = 1500;

    /// <summary>Uma refeição (1 de comida) a cada tanto; sem ela, a fome começa a pesar um pouco depois.</summary>
    public const int MealTicks = 200, HungryTicks = 450;

    public const int Builders = 3, DutyCount = 9;

    public const int FenceWork = 15, MaxFences = 800, TameWork = 30, HitWork = 12, ButcherWork = 5, CareWork = 25;
    public const int BridgeWood = 2, BridgeWork = 25, BoatsPerDock = 3, BoatLoad = 10;
    public static readonly int[] BoatCost = [0, 40, 0, 0];
    /// <summary>Passos para cruzar a fronteira e para atravessar cada região no meio do caminho, a pé e a cavalo; e quanto cada um leva.</summary>
    public const int BorderTicks = 50, WalkTicks = 600, RideTicks = 250, TravelLoad = 30, HorseLoad = 60, HerdPerTraveler = 2;
    public const int ChildTicks = 4800, BirthEvery = 1800, BirthFood = 20;

    /// <summary>Na ordem de <see cref="Duty"/>.</summary>
    public static readonly string[] DutyNames = ["construir", "cultivar", "colher frutas", "pescar", "cortar árvores", "minerar", "estudar", "cuidar de animais", "caçar"];

    public static readonly string[] MenNames = ["Bento", "Caio", "Davi", "Elias", "Fábio", "Gil", "Heitor", "Ivo", "João", "Leo", "Mauro", "Nilo", "Otto", "Pedro", "Raul", "Saulo", "Tomás", "Ubirajara", "Vitor", "Zeca"];
    public static readonly string[] WomenNames = ["Alice", "Bia", "Clara", "Dora", "Elisa", "Flora", "Gabi", "Helena", "Iara", "Júlia", "Lia", "Marta", "Nina", "Olívia", "Paula", "Rita", "Sara", "Teresa", "Vera", "Zilda"];
}
