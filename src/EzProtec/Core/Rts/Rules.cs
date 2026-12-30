namespace EzProtec.Core.Rts;

public enum Resource : byte { Food, Wood, Stone, Metal, Hide }
public enum NodeKind : byte { None, Tree, Berry, Stone, Metal, Fruit, Fish, Ruin }
/// <summary>Os três últimos são água; no vau se anda como em terra, na água rasa, devagar, e na funda, não.</summary>
public enum Ground : byte { Common, Fertile, Sand, Rock, Ford, Shallow, Deep }
public enum Order : byte { Idle, Move, Gather, Tend, Build, Mine, Study, Fence, Capture, Hunt, Care, Board, Mount, Leave, Fight, Home, Plant, Flee, Stroll, Lounge, Treat, Clean, Craft, Attack, Plunder, Convert }
public enum BuildingKind : byte { Center, Hut, Storage, House, Workshop, Mine, School, Dock, Camp, Shrine, Temple, Torch, Bench, Hall, Tower, Barricade }
public enum CommandKind : byte { Order, Stop, Place, Train, CancelTrain, Rally, Demolish, Research, Work, Zone, Priority, Release, Animal, Mount, Dismount, Travel, Employ, Assign, AreaLevel, EraseArea, Rename, Miracle, Religion, Doctrine, Anoint, Replant, Welcome, SkipGoals, Forge, Errand, Crown, Draft, Attack, Form, Offer, Answer, Task }
/// <summary>Áreas do mapa. As depois de <see cref="Guard"/> só existem como comando: fazer cerca, fazer cercado, marcar animais, fazer ponte, limpar e plantar árvores.</summary>
public enum ZoneKind : byte { None, Grow, Fruit, Chop, Fish, Pasture, Mine, Guard, Fence, Pen, Capture, Hunt, Bridge, Clear, Plant }
/// <summary>Tarefas que um colono livre escolhe sozinho.</summary>
public enum Duty : byte { Build, Grow, Fruit, Fish, Chop, Mine, Study, Animals, Hunt, Guard }
/// <summary>Animals não tem construções: é das cercas e do pasto.</summary>
public enum BuildingGroup : byte { None, Housing, Production, Storage, Knowledge, Water, Faith, Animals, Comfort, Defense }
public enum Difficulty : byte { Easy, Normal, Hard }

/// <summary>
/// Tudo o que um jogador pode fazer passa por aqui; a tela nunca altera o mundo diretamente.
/// <paramref name="Arg"/> é o id da construção; em <see cref="CommandKind.Place"/>, o tipo dela; em <see cref="CommandKind.Work"/>, o <see cref="NodeKind"/>; em <see cref="CommandKind.Research"/>, a <see cref="Tech"/>.
/// Em <see cref="CommandKind.Zone"/>, o <see cref="ZoneKind"/>, com None para apagar, e a área vai até <paramref name="X2"/>, <paramref name="Y2"/>.
/// Em <see cref="CommandKind.Priority"/>, o nível, de 0 (nunca) a 3 (alta), e <paramref name="X"/> é a <see cref="Duty"/>.
/// Em <see cref="CommandKind.Animal"/>, o id do animal, e <paramref name="X"/> é a <see cref="AnimalTask"/>.
/// Em <see cref="CommandKind.Travel"/>, <paramref name="X"/> e <paramref name="Y"/> são a região de destino, o número de animais que vão junto, e <paramref name="Cargo"/>, quanto levar de cada recurso.
/// Em <see cref="CommandKind.Employ"/>, a <see cref="Duty"/>, ou -1 para nenhuma; em <see cref="CommandKind.Assign"/>, o id da área; nos dois, <paramref name="X"/> é 1 para pôr e -1 para tirar.
/// Em <see cref="CommandKind.AreaLevel"/>, o id da área, e <paramref name="X"/> é o <see cref="AreaLevel"/>.
/// Em <see cref="CommandKind.Miracle"/>, o <see cref="Miracle"/>, e <paramref name="X2"/> é o dom ou o id de quem revive. Em <see cref="CommandKind.Doctrine"/>, a <see cref="Doctrine"/>, e <paramref name="X"/> é 1 para adotar e -1 para largar; em <see cref="CommandKind.Anoint"/> e <see cref="CommandKind.Crown"/>, 1 para nomear o profeta ou o rei e -1 para tirar.
/// Em <see cref="CommandKind.Religion"/>, <paramref name="X"/> é o símbolo, <paramref name="Y"/>, a cor, e <paramref name="X2"/>, o presságio.
/// Em <see cref="CommandKind.Replant"/>, o id da área, e <paramref name="X"/> é o <see cref="Rts.Replant"/>; em <see cref="CommandKind.Welcome"/>, <paramref name="X"/> é 1 para receber o viajante e -1 para recusar.
/// Em <see cref="CommandKind.Errand"/>, <paramref name="X"/> é o <see cref="Rts.Errand"/>, ou -1 para voltar à vila; em <see cref="CommandKind.Travel"/>, ele vai em <paramref name="X2"/>.
/// Em <see cref="CommandKind.Forge"/>, o id da bancada, <paramref name="X"/> é a <see cref="Weapon"/>, e <paramref name="Y"/>, 1 para encomendar e -1 para desistir.
/// Em <see cref="CommandKind.Draft"/>, 1 para entrar em combate; em <see cref="CommandKind.Attack"/>, o id do alvo, e <paramref name="X"/> é o <see cref="WarAim"/>; em <see cref="CommandKind.Form"/>, a fila vai de X, Y a X2, Y2.
/// Em <see cref="CommandKind.Offer"/>, o jogador, e <paramref name="Cargo"/> é o que se dá e, depois, o que se pede; em <see cref="CommandKind.Answer"/>, o id da proposta, e <paramref name="X"/> é 1 para aceitar e -1 para recusar.
/// Em <see cref="CommandKind.Task"/>, só o que há na casa X, Y, sem seguir para a próxima.
/// </summary>
public sealed record RtsCommand(CommandKind Kind, int[]? Units = null, int X = 0, int Y = 0, int Arg = 0, int X2 = 0, int Y2 = 0, int[]? Cargo = null, string? Text = null, AreaLevel Level = AreaLevel.Preferred, Replant Replant = Replant.Always);

public sealed record BuildingSpec(BuildingGroup Group, string Name, string Help, int Size, int Work, int Room, int Era, bool DropOff, params int[] Cost);

/// <summary>Números do jogo. Tempos em passos da simulação, 10 por segundo.</summary>
public static class Rules
{
    public const int TicksPerSecond = 10;
    public const int BaseCapacity = 10, MaxCapacity = 60, StraightStep = 4, DiagonalStep = 6;
    /// <summary>Na água rasa se anda a um terço da velocidade.</summary>
    public const int WadeSlowdown = 3;
    public const int TrainTicks = 200, MaxQueue = 5, MaxUnits = 60, StartUnits = 3;
    public const int AdvanceUnits = 8;

    public static readonly int[] StartStock = [60, 60, 0, 0, 0];
    public static readonly int[] VillagerCost = [40, 0, 0, 0];
    public static readonly string[] Eras = ["Fogueira", "Aldeia"];
    public static readonly string[] ResourceNames = ["Comida", "Madeira", "Pedra", "Metal", "Couro e lã"];

    /// <summary>Na ordem de <see cref="BuildingKind"/>.</summary>
    private static readonly BuildingSpec[] Buildings =
    [
        new(BuildingGroup.None, "Fogueira", "Recebe e guarda recursos.", 3, 1, 5, 0, true, 0, 0, 0, 0),
        new(BuildingGroup.Housing, "Cabana", "Abriga mais 4 colonos.", 2, 120, 4, 0, false, 0, 30, 0, 0),
        new(BuildingGroup.Storage, "Depósito", "Recebe recursos. Guarda mais 250 de cada.", 2, 120, 0, 0, true, 0, 40, 0, 0),
        new(BuildingGroup.Housing, "Casa", "Abriga mais 8 colonos.", 2, 200, 8, 1, false, 0, 50, 30, 0),
        new(BuildingGroup.Production, "Oficina", "Todos coletam mais rápido.", 3, 300, 0, 1, false, 0, 80, 60, 20),
        new(BuildingGroup.Production, "Mina", "Pedra e metal sem fim. Só em rocha.", 2, 250, 0, 0, false, 0, 60, 0, 0),
        new(BuildingGroup.Knowledge, "Casa do saber", "Até 3 estudam.", 2, 150, 0, 0, false, 0, 40, 0, 0),
        new(BuildingGroup.Water, "Cais", "Até 3 barcos. Recebe recursos.", 2, 200, 0, 0, true, 0, 60, 0, 0),
        new(BuildingGroup.None, "Acampamento", "Some quando todos saem. O que não couber fica por aqui.", 2, 1, 6, 0, true, 0, 0, 0, 0),
        new(BuildingGroup.Faith, "Santuário", "Fé de até 10 fiéis. Guarda 100.", 2, 200, 0, 0, false, 0, 40, 20, 0),
        new(BuildingGroup.Faith, "Templo", "Fé de até 30 fiéis. Guarda 200.", 3, 400, 0, 1, false, 0, 80, 80, 20),
        new(BuildingGroup.Comfort, "Tocha", "Luz para a noite.", 1, 40, 0, 0, false, 0, 10, 0, 0),
        new(BuildingGroup.Production, "Bancada", "Faz armas para guardas e caçadores.", 2, 150, 0, 0, false, 0, 30, 0, 0),
        new(BuildingGroup.Comfort, "Salão de festas", "Deixa a vila mais satisfeita. Usa a comida que sobra.", 3, 300, 0, 0, false, 0, 80, 30, 0),
        new(BuildingGroup.Defense, "Torre de vigia", "Atira em inimigos, saqueadores e onças furiosas.", 2, 250, 0, 0, false, 0, 50, 40, 0),
        new(BuildingGroup.Defense, "Barricada", "Quem está encostado nela escapa de metade dos golpes.", 1, 60, 0, 0, false, 0, 10, 0, 0),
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

    public static readonly string[] Levels = ["Tranquilo", "Normal", "Difícil"];
    /// <summary>Quantas vezes mais tudo demora a voltar.</summary>
    public static int Scarcity(Difficulty level) => 1 + (int)level;
    /// <summary>Passos entre uma refeição e outra.</summary>
    public static int MealEvery(Difficulty level) => level switch { Difficulty.Easy => MealTicks, Difficulty.Normal => 80, _ => 55 };
    public static int Jaguars(Difficulty level) => 1 + (int)level;

    /// <summary>Quanto a construção guarda de cada recurso.</summary>
    /// <summary>Leve o bastante para montar em uma expedição. A torre, não.</summary>
    public static bool IsPortable(BuildingKind kind) => kind is BuildingKind.Torch or BuildingKind.Barricade;
    public static int SpaceIn(BuildingKind kind) => kind switch { BuildingKind.Center or BuildingKind.Storage => 250, BuildingKind.Camp => 200, _ => 0 };

    /// <summary>Tempo até nascer de novo depois de acabar, no nível tranquilo; 0 para o que não volta.</summary>
    public static int RegrowTicks(NodeKind kind) => kind switch
    {
        NodeKind.Tree => 600 * TicksPerSecond, NodeKind.Berry => 150 * TicksPerSecond, NodeKind.Fruit => 120 * TicksPerSecond, NodeKind.Fish => 150 * TicksPerSecond, _ => 0,
    };

    /// <summary>Passos para colher uma unidade.</summary>
    public static int GatherTicks(NodeKind kind) => kind switch { NodeKind.Stone => 13, NodeKind.Metal => 15, NodeKind.Fish => 14, NodeKind.Ruin => 12, _ => 10 };

    /// <summary>Passos para derrubar uma árvore, por madeira que ela tem, e para juntar cada uma do chão.</summary>
    public const int FellTicks = 6, PickTicks = 3;

    /// <summary>Arbustos e árvores de fruta são a mesma tarefa: quem termina um segue para o outro.</summary>
    public static NodeKind Job(NodeKind kind) => kind == NodeKind.Fruit ? NodeKind.Berry : kind;

    public const int MineTicks = 18, Students = 3;

    public static readonly string[] GroundNames = ["Solo comum", "Solo fértil", "Areia", "Rocha", "Vau", "Água rasa", "Água funda"];

    /// <summary>Quanto a terra rende para plantar, em porcentagem.</summary>
    public static int Fertility(Ground ground) => ground switch { Ground.Fertile => 150, Ground.Common => 100, Ground.Sand => 50, _ => 0 };
    public static int GrowTicks(int fertility) => 90_000 / Math.Max(25, fertility);
    public const int SowTicks = 20, HarvestTicks = 20, PlantTicks = 40, CropYield = 5, MaxZoneTiles = 1500, MaxWatchTiles = 3600;

    /// <summary>Uma refeição (1 de comida) a cada tanto; sem ela, a fome começa a pesar um pouco depois.</summary>
    public const int MealTicks = 200, HungryTicks = 450;

    public const int Builders = 3, DutyCount = 10, MaxName = 16;

    public const int FenceWork = 15, MaxFences = 800, TameWork = 30, HitWork = 12, ButcherWork = 5, CareWork = 25;
    public const int BridgeWood = 2, BridgeWork = 25, BoatsPerDock = 3, BoatLoad = 10;
    public static readonly int[] BoatCost = [0, 40, 0, 0];
    /// <summary>Passos para cruzar a fronteira e para atravessar cada região no meio do caminho, a pé e a cavalo; e quanto cada um leva.</summary>
    public const int BorderTicks = 50, WalkTicks = 600, RideTicks = 250, TravelLoad = 30, HorseLoad = 150, HerdPerTraveler = 2;
    public const int ChildTicks = 4800, BirthEvery = 1800, BirthFood = 20;

    /// <summary>Na ordem de <see cref="Duty"/>.</summary>
    public static readonly string[] DutyNames = ["construir", "cultivar", "colher frutas", "pescar", "cortar árvores", "minerar", "estudar", "cuidar de animais", "caçar", "vigiar"];
    /// <summary>Profissão por <see cref="Duty"/>: ele, ela e o grupo.</summary>
    public static readonly (string Man, string Woman, string Plural)[] Trades =
    [
        ("Construtor", "Construtora", "Construtores"), ("Lavrador", "Lavradora", "Lavradores"), ("Coletor", "Coletora", "Coletores"), ("Pescador", "Pescadora", "Pescadores"), ("Lenhador", "Lenhadora", "Lenhadores"),
        ("Mineiro", "Mineira", "Mineiros"), ("Estudioso", "Estudiosa", "Estudiosos"), ("Tratador", "Tratadora", "Tratadores"), ("Caçador", "Caçadora", "Caçadores"), ("Guarda", "Guarda", "Guardas"),
    ];
    /// <summary>De 0 a 3 estrelas: é tudo o que o jogador vê da prática de alguém.</summary>
    public static int Stars(int skill) => skill >= 7 ? 3 : skill >= 4 ? 2 : skill >= 1 ? 1 : 0;

    public static readonly string[] MenNames = ["Bento", "Caio", "Davi", "Elias", "Fábio", "Gil", "Heitor", "Ivo", "João", "Leo", "Mauro", "Nilo", "Otto", "Pedro", "Raul", "Saulo", "Tomás", "Ubirajara", "Vitor", "Zeca", "Anselmo", "Breno", "Cícero", "Dinho", "Edu", "Franco", "Guto", "Hugo", "Inácio", "Jonas", "Kauã", "Lauro", "Miguel", "Noel", "Osvaldo", "Rui", "Samuel", "Tadeu", "Valter", "Yuri"];
    public static readonly string[] WomenNames = ["Alice", "Bia", "Clara", "Dora", "Elisa", "Flora", "Gabi", "Helena", "Iara", "Júlia", "Lia", "Marta", "Nina", "Olívia", "Paula", "Rita", "Sara", "Teresa", "Vera", "Zilda", "Aurora", "Beatriz", "Celina", "Diana", "Estela", "Fátima", "Graça", "Hilda", "Inês", "Joana", "Lúcia", "Mara", "Nair", "Odete", "Pilar", "Rosa", "Sônia", "Tainá", "Úrsula", "Yara"];
}
