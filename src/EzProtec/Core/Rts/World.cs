namespace EzProtec.Core.Rts;

public sealed class Player(string key, string name, int spotX, int spotY)
{
    /// <summary>Identidade no EzProtec.</summary>
    public string Key => key;
    public string Name { get; set; } = name;
    public int SpotX { get; internal set; } = spotX;
    public int SpotY { get; internal set; } = spotY;
    /// <summary>Em uma região visitada: o que foram buscar e a região da vila, para onde voltam.</summary>
    public Errand Errand { get; internal set; }
    public int BaseX { get; internal set; }
    public int BaseY { get; internal set; }
    /// <summary>Segundos em que ninguém da expedição achou trabalho.</summary>
    internal int Waiting { get; set; }
    public Stock Stock { get; } = new();
    /// <summary>Guardadas na vila, por <see cref="Weapon"/>.</summary>
    public int[] Arms { get; } = new int[Weapons.Count];
    public int Era { get; internal set; }
    /// <summary>Um bit por <see cref="Tech"/>.</summary>
    public int Known { get; internal set; }
    public bool Knows(Tech tech) => (Known >> (int)tech & 1) != 0;
    /// <summary>O que está sendo estudado.</summary>
    public Tech? Research { get; internal set; }
    public int[] Progress { get; } = new int[Techs.Count];
    public Religion Faith { get; } = new();
    /// <summary>O que estudar depois da pesquisa atual.</summary>
    public List<Tech> Plan { get; } = [];
    /// <summary>Quem pede para ficar na vila, e até quando espera.</summary>
    public Traveler? Guest { get; internal set; }
    public int GuestUntil { get; internal set; }
    /// <summary>Qual dos <see cref="Goals"/> é o atual; o total deles quando acabaram ou foram dispensados.</summary>
    public int Goal { get; internal set; }
    public bool Travelled { get; internal set; }
    /// <summary>Satisfação da vila, de 0 a 100; ver <see cref="Moods"/>.</summary>
    public int Mood { get; internal set; } = Moods.Start;
    /// <summary>Passos de luto que faltam depois de perder o rei sem herdeiro.</summary>
    public int Grief { get; internal set; }
    /// <summary>O salão tem comida para as festas.</summary>
    public bool Amused { get; internal set; }

    public int Capacity => Rules.BaseCapacity + (Knows(Tech.Baskets) ? 5 : 0) + (Knows(Tech.Carts) ? 10 : 0) + Math.Min(5, Goats);
    public int MineWorkers => Knows(Tech.DeepMines) ? 6 : 4;
    internal Difficulty Level = Difficulty.Normal;
    public int MealTicks => (Knows(Tech.Granary) ? Rules.MealEvery(Level) * 3 / 2 : Rules.MealEvery(Level)) * (Faith.Follows(Doctrine.Offering) ? 2 : 3) / 3;

    /// <summary>Por jogador: até que passo dura a guerra com ele.</summary>
    internal int[] War { get; } = new int[World.MaxPlayers];

    // Contados a partir das unidades e construções; não vão para o save.
    public int Units { get; internal set; }
    public int Room { get; internal set; }
    public bool Workshop { get; internal set; }
    /// <summary>Quanto cabe de cada recurso.</summary>
    public int Space { get; internal set; }
    internal List<Building> DropOffs { get; } = [];
    /// <summary>Alguém da vila está com fome.</summary>
    public bool Starving { get; internal set; }

    /// <summary>Quanto conta para o limite do estoque. A comida que a religião proíbe não tira o lugar da permitida.</summary>
    public int Held(int resource)
    {
        if (resource != (int)Resource.Food || Faith.Doctrines == 0) return Stock[resource];
        var sum = 0;
        for (var i = Items.First(resource); i < Items.End(resource); i++) if (Faith.Allows((Item)i)) sum += Stock[(Item)i];
        return sum;
    }
    /// <summary>Casas marcadas, por <see cref="ZoneKind"/>.</summary>
    public List<int>[] Zones { get; } = [[], [], [], [], [], [], [], []];
    /// <summary>Casas com cerca, prontas ou não; <see cref="Planned"/> são as que faltam fazer.</summary>
    public List<int> Fences { get; } = [];
    public List<int> Planned { get; } = [];

    // Refeitos de tempos em tempos, com os cercados.
    /// <summary>Casa do pasto para onde levar os animais, ou -1 sem cercado fechado.</summary>
    public int Pen { get; internal set; } = -1;
    public int Herd { get; internal set; }
    public int Goats { get; internal set; }
    /// <summary>Quanto o pasto dá conta dos animais, em porcentagem.</summary>
    public int Fed { get; internal set; } = 100;

    public bool CanPay(int[] cost)
    {
        for (var i = 0; i < cost.Length; i++) if (Stock[i] < cost[i]) return false;
        return true;
    }

    internal void Pay(int[] cost, int sign = 1) { for (var i = 0; i < cost.Length; i++) Stock[i] -= cost[i] * sign; }
}

public sealed class Building
{
    public int Id { get; init; }
    public int Owner { get; init; }
    public BuildingKind Kind { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int Work { get; internal set; }
    public int Queue { get; internal set; }
    /// <summary>O próximo da fila veio de graça, para uma vila vazia: cancelar não devolve nada por ele.</summary>
    internal bool Gifted;
    internal int Paid => Queue - (Gifted ? 1 : 0);
    public int Training { get; internal set; }
    /// <summary>Para onde vão os colonos novos, ou -1.</summary>
    public int Rally { get; internal set; } = -1;
    /// <summary>Encomendas da bancada, por <see cref="Weapon"/>. O andamento da atual é <see cref="Training"/>.</summary>
    public int[] Orders { get; } = new int[Weapons.Count];

    /// <summary>Foi atacada: demolir não devolve nada.</summary>
    public bool Damaged { get; internal set; }
    /// <summary>Quanto falta para a vila mudar de deus, e quando alguém pregou ali pela última vez.</summary>
    public int Claim { get; internal set; }
    internal int ClaimedAt;

    public BuildingSpec Spec => Rules.Of(Kind);
    public bool Done => Work >= Spec.Work;
    public bool Contains(int x, int y) => x >= X && y >= Y && x < X + Spec.Size && y < Y + Spec.Size;
}

public sealed class Unit
{
    public int Id { get; init; }
    public int Owner { get; init; }
    /// <summary>Casa ocupada; durante um passo, já é a de destino.</summary>
    public int X { get; internal set; }
    public int Y { get; internal set; }
    public int FromX { get; internal set; }
    public int FromY { get; internal set; }
    public int Step { get; internal set; }
    public int StepLength { get; internal set; }

    public Order Order { get; internal set; }
    /// <summary>Casa (mover e coletar) ou id da construção (obra, mina e estudo).</summary>
    public int Target { get; internal set; } = -1;
    /// <summary>O que estava coletando, para voltar a isso depois de uma obra.</summary>
    public NodeKind Wants { get; internal set; }
    public Item Carries { get; internal set; }
    public Resource Carrying => Items.Of(Carries);
    public int Amount { get; internal set; }
    public bool Returning { get; internal set; }
    public int Work { get; internal set; }
    /// <summary>Centésimos de passo de trabalho que sobraram.</summary>
    internal int Spare;

    /// <summary>Por <see cref="Duty"/>; cresce trabalhando, mais depressa no que ele gosta.</summary>
    internal readonly int[] Experience = new int[Rules.DutyCount];
    public const int MaxSkill = 10, MaxExperience = 600 * MaxSkill * (MaxSkill + 1);
    /// <summary>De 0 a <see cref="MaxSkill"/>; cada nível deixa 5% mais rápido.</summary>
    public int SkillIn(Duty duty)
    {
        var level = 0;
        while (level < MaxSkill && Experience[(int)duty] >= 600 * (level + 1) * (level + 2)) level++;
        return level;
    }
    /// <summary>Dois bits por tarefa: 0 indiferente, 1 gosta, 2 é apaixonado.</summary>
    internal int Interests;
    public int InterestIn(Duty duty) => Interests >> (int)duty * 2 & 3;
    internal void SetInterest(Duty duty, int level) => Interests = Interests & ~(3 << (int)duty * 2) | level << (int)duty * 2;

    /// <summary>Passos até virar adulto; 0 para quem já é.</summary>
    public int Growth { get; internal set; }
    public bool Child => Growth > 0;

    /// <summary>Profissão, ou null: aí escolhe o que fizer mais falta.</summary>
    public Duty? Job { get; internal set; }
    /// <summary>Id da área em que foi posto, ou 0.</summary>
    public int Area { get; internal set; }
    /// <summary>Casa que o guarda foi mandado vigiar, ou -1.</summary>
    public int Post { get; internal set; } = -1;
    public Gift Gift { get; internal set; }
    public Weapon Weapon { get; internal set; }
    /// <summary>Dom emprestado por um milagre, e os passos que ele ainda dura.</summary>
    public Gift Blessing { get; internal set; }
    public int BlessLeft { get; internal set; }
    public bool Has(Gift gift) => Gift == gift || BlessLeft > 0 && Blessing == gift;
    /// <summary>Um por vila.</summary>
    public bool Prophet { get; internal set; }
    /// <summary>Rei ou rainha; um por vila.</summary>
    public bool Ruler { get; internal set; }
    /// <summary>Nome dado pelo jogador, ou null para o de nascença.</summary>
    public string? Name { get; internal set; }
    /// <summary>Os rostos dos pais, ou 0. Servem de identidade: não mudam nas viagens.</summary>
    internal uint Mother, Father;
    /// <summary>Com quem está indo para casa.</summary>
    internal int Partner;
    /// <summary>Dentro de casa: não aparece no mapa.</summary>
    public bool Inside => Order is Order.Home or Order.Lounge && Work > 0;
    /// <summary>Sem nada para fazer. Guarda parado está trabalhando.</summary>
    public bool Loafing => Order is Order.Idle or Order.Stroll or Order.Lounge && Job != Duty.Guard && !Child && !Gushing && !Drafted;

    /// <summary>Id do barco em que está, ou 0.</summary>
    public int Boat { get; internal set; }

    /// <summary>A cavalo: anda o dobro.</summary>
    public bool Mounted { get; internal set; }

    /// <summary>Passos desde a última refeição.</summary>
    public int Hunger { get; internal set; }
    public const int MaxHealth = 10;
    public int Health { get; internal set; } = MaxHealth;
    /// <summary>Passos até o sangue parar sozinho, ou <see cref="Gush"/> se ele não para sem cuidado.</summary>
    public int Bleed { get; internal set; }
    internal const int Gush = 10_000;
    public bool Gushing => Bleed == Gush;
    public bool Hungry => Hunger >= Rules.HungryTicks;
    /// <summary>O trabalho atual foi escolha dele, e não uma ordem.</summary>
    public bool Auto { get; internal set; }
    /// <summary>Só esta tarefa: ao terminar, fica livre em vez de seguir para a próxima.</summary>
    public bool Single { get; internal set; }
    /// <summary>Mandado parar: fica ali até nova ordem.</summary>
    public bool Holding { get; internal set; }
    /// <summary>Em combate: só faz o que mandam e, parado, ataca quem entrar no alcance.</summary>
    public bool Drafted { get; internal set; }
    internal bool Halted => Holding || Drafted;

    /// <summary>Dois bits por <see cref="Duty"/>. De início, construir é alta e o resto, normal; vigiar é só para guardas.</summary>
    internal int Priorities = 0x2AAAB;
    public int PriorityOf(Duty duty) => Priorities >> (int)duty * 2 & 3;
    internal int NextLook, NextWide, NextWatch;
    /// <summary>Percebe o perigo até este passo; foi ferido há pouco, até este. Refeitos a cada instante; não vão para o save.</summary>
    internal int Alarm, Struck;
    internal int NextStroll;

    internal readonly List<int> Path = [];
    internal int PathAt;
    /// <summary>Já procurou caminho para o objetivo atual.</summary>
    internal bool Tried;

    public bool Walking => Step < StepLength;
    /// <summary>Parado e trabalhando neste momento.</summary>
    public bool Working { get; internal set; }

    /// <summary>De onde saem a aparência e o nome. Vai com a pessoa, para ela ser a mesma em outra região.</summary>
    internal uint Face;

    internal int Tile => World.At(X, Y);
    /// <summary>O caminho atual atravessa o mato, porque ele estava cercado.</summary>
    internal bool Squeezing;
    internal void ClearPath() { Path.Clear(); PathAt = 0; Tried = Squeezing = false; }
}

/// <summary>
/// A simulação inteira, sem tela nem rede. Só um computador roda <see cref="Tick"/>; os outros vão receber o estado dele
/// (<see cref="Save"/>) e, por terem tudo o que está aqui, qualquer um pode continuar do mesmo ponto.
/// </summary>
public sealed partial class World
{
    public const int Size = 192, MaxPlayers = 6;
    private const int SearchBudget = 9000, AutoGatherRange = 450;

    private readonly NodeKind[] _kinds; // o que a seed pôs em cada casa
    private readonly Ground[] _ground;
    private readonly short[] _amounts;
    private readonly int[] _occupied = new int[Size * Size]; // id da construção, ou 0
    private readonly (int X, int Y) _home;
    /// <summary>Só o que difere da seed: casa -> passo em que renasce (0 se ainda tem algo ou não volta).</summary>
    private readonly Dictionary<int, int> _changed = [];
    private readonly Dictionary<int, Building> _byId = [];
    private readonly List<int> _regrown = [];
    private readonly PathFinder _paths;
    private int _nextId = 1;

    /// <summary>
    /// Seed do mundo inteiro. Este mapa é uma região dele, e a <see cref="Seed"/> dela sai das coordenadas:
    /// quem tem a seed do mundo consegue gerar qualquer região, sem recebê-la pela rede.
    /// </summary>
    public uint Realm { get; }
    public int RegionX { get; }
    public int RegionY { get; }
    public const int MaxRegion = 1000;
    /// <summary>A região inicial usa a própria seed do mundo.</summary>
    public static uint SeedOf(uint realm, int x, int y) => (x | y) == 0 ? realm : MapGenerator.Hash(realm + 90, x, y);

    public uint Seed { get; }
    public Difficulty Level { get; }
    /// <summary>Espaço a mais no estoque, para os testes que não tratam dele.</summary>
    internal int SpareSpace;
    /// <summary>Posição da casa 0, 0 no relevo do mundo.</summary>
    private readonly int _worldX, _worldY;
    public int Time { get; private set; }
    public List<Player> Players { get; } = [];
    public List<Unit> Units { get; } = [];
    public List<Building> Buildings { get; } = [];
    /// <summary>Avisos para mostrar; quem lê, esvazia.</summary>
    public List<Notice> Notices { get; } = [];
    /// <summary>Muda quando o minimapa precisa ser refeito.</summary>
    public int MapVersion { get; private set; }

    public World(uint realm, int regionX = 0, int regionY = 0, WorldKind kind = WorldKind.Normal, Difficulty level = Difficulty.Normal)
    {
        (Realm, RegionX, RegionY, Kind, Level) = (realm, regionX, regionY, kind, level);
        Info = InfoOf(realm, kind, regionX, regionY);
        var seed = Seed = SeedOf(realm, regionX, regionY);
        var land = Geography.Of(realm, kind);
        var map = new MapGenerator(land, realm, regionX, regionY, seed, Info.Ruins);
        (_worldX, _worldY) = (land.OriginX + regionX * Size, land.OriginY + regionY * Size);
        (_kinds, _ground, _home) = (map.Nodes, map.Ground, map.Home);
        _amounts = new short[_kinds.Length];
        for (var i = 0; i < _kinds.Length; i++) _amounts[i] = (short)Rules.FullAmount(_kinds[i]);
        _paths = new PathFinder(this);
    }

    // ---------- Consultas ----------

    public static int At(int x, int y) => y * Size + x;
    public static bool Inside(int x, int y) => (uint)x < Size && (uint)y < Size;

    public Ground GroundAt(int x, int y) => _ground[At(x, y)];

    /// <summary>Quanto do que a mina tira daqui é metal, em porcentagem; o resto é pedra.</summary>
    public int MetalAt(int x, int y) => 15 + MapGenerator.Noise(Realm + 9, _worldX + x, _worldY + y, 9) * 60 / 255;

    /// <summary>Árvore de fruta já colhida: continua ali, esperando dar de novo.</summary>
    public bool IsBareFruitTree(int x, int y) => _kinds[At(x, y)] == NodeKind.Fruit && _amounts[At(x, y)] == 0;

    /// <summary>Recurso disponível na casa, ou None.</summary>
    public NodeKind NodeAt(int x, int y) => NodeAt(At(x, y));
    private NodeKind NodeAt(int tile) => _amounts[tile] > 0 ? _kinds[tile] : NodeKind.None;
    public int AmountAt(int x, int y) => _amounts[At(x, y)];

    /// <summary>Tipo do que está renascendo na casa, já visível como broto, ou None.</summary>
    public NodeKind SproutAt(int x, int y)
    {
        var tile = At(x, y);
        return _amounts[tile] == 0 && !_piles.ContainsKey(tile) && _kinds[tile] is (NodeKind.Tree or NodeKind.Berry) && CanRegrow(tile) && _changed.TryGetValue(tile, out var when)
            && when > 0 && when - Time <= RegrowTicks(_kinds[tile]) / 2 ? _kinds[tile] : NodeKind.None;
    }

    /// <summary>Nada brota em construção, plantação, pasto ou cerca.</summary>
    private bool CanRegrow(int tile) => _occupied[tile] == 0 && _fence[tile] == 0 && (ZoneKind)(_zone[tile] & 7) is not (ZoneKind.Grow or ZoneKind.Pasture);

    public Building? BuildingAt(int x, int y) => Inside(x, y) && _occupied[At(x, y)] is > 0 and var id ? _byId[id] : null;
    public Building? FindBuilding(int id) => _byId.GetValueOrDefault(id);
    public Building? CenterOf(int player) => Buildings.Find(b => b.Owner == player && b.Kind == BuildingKind.Center);

    /// <summary>Água rasa sem ponte: quem está a pé anda devagar.</summary>
    internal bool IsWading(int tile) => !_afloat && _ground[tile] == Ground.Shallow && (_fence[tile] & 3) != 2;
    public bool IsWading(Unit u) => u.Boat == 0 && IsWading(u.Tile);

    /// <summary>Velocidade de quem anda a pé por este chão, em porcentagem; 0 se não dá para passar.</summary>
    public int WalkSpeedAt(int x, int y) => _ground[At(x, y)] < Ground.Shallow || BridgeAt(x, y) == 2 ? 100 : _ground[At(x, y)] == Ground.Shallow ? 100 / Rules.WadeSlowdown : 0;

    /// <param name="leaving">Casa de partida: quem ficou dentro de uma obra pode sair dela.</param>
    internal bool CanWalk(int x, int y, int leaving = -1)
    {
        if (!Inside(x, y)) return false;
        var tile = At(x, y);
        if (_prowling && (_ground[tile] >= Ground.Shallow || (_fence[tile] & 3) == 2)) return false;
        if (_afloat) return _ground[tile] >= Ground.Shallow; // passa por baixo das pontes
        if (_ground[tile] >= Ground.Shallow) return _ground[tile] == Ground.Shallow || (_fence[tile] & 3) == 2;
        if ((_amounts[tile] > 0 && !(_throughWoods && _kinds[tile] is (NodeKind.Tree or NodeKind.Berry))) || _kinds[tile] == NodeKind.Fruit) return false;
        var id = _occupied[tile];
        return id == 0 || _throughWalls || (leaving >= 0 && _occupied[leaving] == id);
    }

    /// <summary>Construções podem ficar coladas; quem ficar preso entre elas consegue sair (<see cref="Route"/>).</summary>
    public bool CanPlace(int player, BuildingKind kind, int x, int y)
    {
        var spec = Rules.Of(kind);
        if (kind is BuildingKind.Center or BuildingKind.Camp || spec.Era > Players[player].Era) return false;
        if (CenterOf(player) is null && !Rules.IsPortable(kind)) return false;
        if (kind == BuildingKind.Dock && (!Players[player].Knows(Tech.Boats) || WaterBeside(x, y, spec.Size) < 0)) return false;
        for (var ty = y; ty < y + spec.Size; ty++)
            for (var tx = x; tx < x + spec.Size; tx++)
            {
                if (!Inside(tx, ty)) return false;
                var tile = At(tx, ty);
                var ground = _ground[tile];
                if (_occupied[tile] != 0 || _amounts[tile] > 0 || _fence[tile] != 0 || _kinds[tile] == NodeKind.Fruit || ground >= Ground.Ford || kind == BuildingKind.Mine && ground != Ground.Rock) return false;
            }
        return true;
    }

    // ---------- Jogadores ----------

    /// <summary>Índice do jogador, criando a vila dele se for novo; -1 se a região já tem uma vila ou gente demais.</summary>
    public int Join(string key, string name)
    {
        var index = Players.FindIndex(p => p.Key == key);
        if (index >= 0) { Players[index].Name = name; return index; }
        if (Players.Count >= MaxPlayers || Buildings.Exists(b => b.Kind == BuildingKind.Center)) return -1;
        index = Players.Count;
        var (x, y) = _home;
        var player = new Player(key, name, x, y);
        for (var i = 0; i < Rules.StartStock.Length; i++) player.Stock[i] = Rules.StartStock[i];
        Players.Add(player);
        var center = AddBuilding(new Building { Id = _nextId++, Owner = index, Kind = BuildingKind.Center, X = x - 1, Y = y - 1, Work = 1 });
        for (var i = 0; i < Rules.StartUnits; i++) Spawn(center);
        Recount();
        return index;
    }

    private Building AddBuilding(Building b)
    {
        Buildings.Add(b);
        _byId[b.Id] = b;
        for (var y = b.Y; y < b.Y + b.Spec.Size; y++)
            for (var x = b.X; x < b.X + b.Spec.Size; x++) { SetZone(At(x, y), 0, ZoneKind.None); _occupied[At(x, y)] = b.Id; _treeMarks.Remove(At(x, y)); }
        if (_piles.Count > 0)
            for (var y = b.Y; y < b.Y + b.Spec.Size; y++)
                for (var x = b.X; x < b.X + b.Spec.Size; x++) if (_piles.Remove(At(x, y), out var pile)) Drop(At(x, y), pile.Owner, pile.Amount);
        MapVersion++;
        return b;
    }

    private void RemoveBuilding(Building b)
    {
        Buildings.Remove(b);
        _byId.Remove(b.Id);
        for (var y = b.Y; y < b.Y + b.Spec.Size; y++)
            for (var x = b.X; x < b.X + b.Spec.Size; x++) _occupied[At(x, y)] = 0;
        MapVersion++;
        Recount();
    }

    private void Recount()
    {
        foreach (var p in Players) { (p.Units, p.Room, p.Workshop, p.Space, p.Level) = (0, 0, false, SpareSpace, Level); (p.Faith.Prophet, p.Faith.Reach, p.Faith.Room) = (false, 0, 0); p.DropOffs.Clear(); }
        _relight = true;
        foreach (var u in Units) { Players[u.Owner].Units++; Players[u.Owner].Faith.Prophet |= u.Prophet; }
        foreach (var b in Buildings)
        {
            if (!b.Done) continue;
            var p = Players[b.Owner];
            p.Room = Math.Min(Rules.MaxUnits, p.Room + b.Spec.Room + (b.Kind == BuildingKind.House && p.Knows(Tech.Masonry) ? 4 : 0));
            p.Space += Rules.SpaceIn(b.Kind);
            if (b.Spec.DropOff) p.DropOffs.Add(b);
            p.Workshop |= b.Kind == BuildingKind.Workshop;
            var (reach, room) = Beliefs.Of(b.Kind);
            (p.Faith.Reach, p.Faith.Room) = (p.Faith.Reach + reach, Math.Min(Beliefs.MaxRoom, p.Faith.Room + room));
        }
    }

    /// <summary>Onde se pode criar colonos: na fogueira e nas moradias.</summary>
    public static bool Trains(Building b) => b.Kind == BuildingKind.Center || b.Spec.Group == BuildingGroup.Housing;
    /// <summary>Quantos colonos estão para nascer na vila toda.</summary>
    public int QueueOf(int player) => Buildings.Sum(b => b.Owner == player && Trains(b) ? b.Queue : 0);

    private bool Spawn(Building at)
    {
        // Em volta da construção, começando pela frente; espalha quem nasce em sequência.
        List<(int X, int Y)> free = [];
        for (var y = at.Y + at.Spec.Size; y >= at.Y - 1; y--)
            for (var x = at.X - 1; x <= at.X + at.Spec.Size; x++)
                if (!at.Contains(x, y) && CanWalk(x, y) && _ground[At(x, y)] < Ground.Shallow) free.Add((x, y));
        if (free.Count == 0) return false;
        var (sx, sy) = free[Players[at.Owner].Units % Math.Min(free.Count, at.Spec.Size + 2)];
        var unit = new Unit { Id = _nextId++, Owner = at.Owner, X = sx, Y = sy, FromX = sx, FromY = sy, Hunger = _nextId * 37 % Rules.MealTicks };
        unit.Face = MapGenerator.Hash(Seed + 40, unit.Id, 11);
        GiveInterests(unit);
        KeepNameNew(unit);
        if (MapGenerator.Hash(Seed + 42, unit.Id, 3) is var luck && luck % 5 == 0) unit.Gift = (Gift)(1 + luck / 5 % 4);
        Units.Add(unit);
        Players[at.Owner].Units++;
        if (at.Rally >= 0) OrderTo([unit], at.Rally % Size, at.Rally / Size);
        return true;
    }

    // ---------- Comandos ----------

    /// <returns>Null se foi aceito; senão, o motivo para mostrar ao jogador. Nada do comando é presumido válido.</returns>
    public string? Apply(int player, RtsCommand c)
    {
        if ((uint)player >= Players.Count) return "Jogador desconhecido.";
        var p = Players[player];
        var units = c.Units is { Length: > 0 and <= Rules.MaxUnits } ids ? Units.FindAll(u => u.Owner == player && ids.Contains(u.Id)) : [];
        var building = FindBuilding(c.Arg) is { } found && found.Owner == player ? found : null;
        if (c.Kind is CommandKind.Order or CommandKind.Stop or CommandKind.Work or CommandKind.Release or CommandKind.Animal or CommandKind.Task)
            foreach (var u in units) Obey(u);
        if (c.Kind is CommandKind.Work or CommandKind.Place or CommandKind.Travel or CommandKind.Task) foreach (var u in units) u.Drafted = false;
        if (c.Kind is CommandKind.Order or CommandKind.Work or CommandKind.Place or CommandKind.Task)
        {
            var problem = Obeyed();
            foreach (var u in units) if (u.Mounted && !FitsRiding(u) && !Dismount(u)) { Give(u, Order.Idle, -1); u.Wants = NodeKind.None; problem ??= "Não há onde deixar o cavalo aqui."; }
            return problem;
        }
        return Obeyed();

        string? Obeyed()
        {
        switch (c.Kind)
        {
            case CommandKind.Zone when Inside(c.X, c.Y) && Inside(c.X2, c.Y2) && c.Arg is >= 0 and <= (int)ZoneKind.Plant && c.Level <= AreaLevel.Exclusive:
                switch ((ZoneKind)c.Arg)
                {
                    case ZoneKind.Fence or ZoneKind.Pen: return DrawFence(player, c.Arg == (int)ZoneKind.Pen, c.X, c.Y, c.X2, c.Y2);
                    case ZoneKind.Bridge: return DrawBridge(player, c.X, c.Y, c.X2, c.Y2);
                    case ZoneKind.Capture or ZoneKind.Hunt: return MarkAnimals(player, c.Arg == (int)ZoneKind.Capture ? AnimalTask.Capture : AnimalTask.Hunt, c.X, c.Y, c.X2, c.Y2);
                    case ZoneKind.Clear or ZoneKind.Plant: return MarkTrees(player, c.Arg == (int)ZoneKind.Plant, c.X, c.Y, c.X2, c.Y2);
                    case ZoneKind.None: EraseTreeMarks(player, c.X, c.Y, c.X2, c.Y2); MarkAnimals(player, AnimalTask.None, c.X, c.Y, c.X2, c.Y2); break;
                }
                return DrawZone(player, (ZoneKind)c.Arg, c.X, c.Y, c.X2, c.Y2, c.Level, c.Replant);
            case CommandKind.Animal when FindAnimal(c.Arg) is { } animal && c.X is >= 0 and <= (int)AnimalTask.Hunt:
                return OrderAnimal(player, animal, (AnimalTask)c.X, units);
            case CommandKind.Priority when c.X is >= 0 and < Rules.DutyCount && c.Arg is >= 0 and <= 3:
                foreach (var u in units) u.Priorities = u.Priorities & ~(3 << c.X * 2) | c.Arg << c.X * 2;
                return null;
            case CommandKind.Release:
                foreach (var u in units) SetFree(u);
                return null;
            case CommandKind.Employ when c.Arg is >= -1 and < Rules.DutyCount: return Employ(player, units, c.Arg < 0 ? null : (Duty)c.Arg, c.X >= 0);
            case CommandKind.Assign when FindArea(c.Arg) is { } area && area.Owner == player: return Assign(player, units, area, c.X >= 0);
            case CommandKind.AreaLevel when FindArea(c.Arg) is { } area && area.Owner == player && c.X is >= 0 and <= (int)AreaLevel.Exclusive:
                area.Level = (AreaLevel)c.X;
                MapVersion++;
                return null;
            case CommandKind.Replant when FindArea(c.Arg) is { Kind: ZoneKind.Chop } area && area.Owner == player && c.X is >= 0 and <= (int)Replant.Never:
                area.Replant = (Replant)c.X;
                return null;
            case CommandKind.Welcome: return Receive(player, c.X >= 0);
            case CommandKind.Forge when c.X > 0 && c.X < Weapons.Count: return Forge(player, building, (Weapon)c.X, c.Y >= 0);
            case CommandKind.Errand when c.X < 0: return Homeward(player);
            case CommandKind.Errand when c.X < ErrandNames.Length:
                if (CenterOf(player) is not null) return "Só em uma expedição.";
                (p.Errand, p.Waiting) = ((Errand)c.X, 0);
                foreach (var u in Units) if (u.Owner == player && u.Auto) Quit(u);
                return null;
            case CommandKind.SkipGoals:
                p.Goal = Goals.Count;
                return null;
            case CommandKind.EraseArea when FindArea(c.Arg) is { } area && area.Owner == player:
                EraseArea(area);
                return null;
            case CommandKind.Rename when units.Count == 1:
                if (CleanName(c.Text) is not { } name) return $"Até {Rules.MaxName} letras.";
                units[0].Name = name;
                return null;
            case CommandKind.Miracle when Inside(c.X, c.Y) && c.Arg >= 0 && c.Arg < Beliefs.MiracleCount: return Cast(player, (Miracle)c.Arg, units, c.X, c.Y, c.X2);
            case CommandKind.Religion: return SetLook(player, c.Text, c.X, c.Y, c.X2);
            case CommandKind.Doctrine when c.Arg >= 0 && c.Arg < Beliefs.DoctrineCount: return SetDoctrine(player, (Doctrine)c.Arg, c.X >= 0);
            case CommandKind.Crown: return Crown(player, units, c.X >= 0);
            case CommandKind.Anoint: return Anoint(player, units, c.X >= 0);
            case CommandKind.Order when Inside(c.X, c.Y):
                OrderTo(units, c.X, c.Y);
                return null;
            case CommandKind.Task when Inside(c.X, c.Y): return Perform(player, units, c.X, c.Y);
            case CommandKind.Mount: return OrderMount(player, units, FindAnimal(c.Arg));
            case CommandKind.Dismount:
                if (!units.Exists(u => u.Mounted)) return "Ninguém escolhido está a cavalo.";
                return units.FindAll(u => !Dismount(u)).Count > 0 ? "Não há onde deixar o cavalo aqui." : null;
            case CommandKind.Travel: return Travel(player, units, c.X, c.Y, c.Arg, c.Cargo, (Errand)Math.Clamp(c.X2, 0, ErrandNames.Length - 1));
            case CommandKind.Stop:
                foreach (var u in units) { Give(u, Order.Idle, -1); u.Wants = NodeKind.None; u.Holding = true; }
                return null;
            case CommandKind.Work when c.Arg is > 0 and <= (int)NodeKind.Fish:
                if (units.Count == 0) return "Ninguém disponível.";
                foreach (var u in units)
                {
                    Give(u, Order.Gather, u.Tile); // de onde está, procura o mais próximo
                    u.Wants = Rules.Job((NodeKind)c.Arg);
                }
                return null;
            case CommandKind.Place when c.Arg > 0 && c.Arg < Rules.BuildingCount:
                var kind = (BuildingKind)c.Arg;
                if (CenterOf(player) is null && !Rules.IsPortable(kind)) return "Só na sua vila.";
                if (!CanPlace(player, kind, c.X, c.Y)) return kind == BuildingKind.Mine ? "Só em solo rochoso, sem nada em cima." : kind == BuildingKind.Dock ? "Em terra, encostado na água." : "Não cabe aí.";
                if (units.Count == 0) return "Ninguém disponível.";
                if (!p.CanPay(Rules.Of(kind).Cost)) return "Faltam recursos.";
                p.Pay(Rules.Of(kind).Cost);
                var site = AddBuilding(new Building { Id = _nextId++, Owner = player, Kind = kind, X = c.X, Y = c.Y });
                foreach (var u in units) { Obey(u); Give(u, Order.Build, site.Id); }
                foreach (var u in Units)
                    if (u.Order is Order.Idle or Order.Stroll && site.Contains(u.X, u.Y)) Give(u, Order.Move, FreeNear(site.X, site.Y + site.Spec.Size, 0));
                return null;
            case CommandKind.Train when building is { Kind: BuildingKind.Dock }: return OrderBoat(building);
            case CommandKind.Train when building is { Done: true } && Trains(building):
                if (building.Queue >= Rules.MaxQueue) return "A fila está cheia.";
                if (p.Units + QueueOf(player) >= p.Room) return p.Room >= Rules.MaxUnits ? "Limite de colonos." : "Falta moradia.";
                // Sem ninguém na vila não há quem busque comida: o primeiro vem de graça.
                if (p.CanPay(Rules.VillagerCost)) p.Pay(Rules.VillagerCost);
                else if (p.Units + QueueOf(player) > 0) return "Falta comida.";
                else building.Gifted = true;
                building.Queue++;
                return null;
            case CommandKind.CancelTrain when building is { Queue: > 0 }:
                if (building.Paid > 0) p.Pay(building.Kind == BuildingKind.Dock ? Rules.BoatCost : Rules.VillagerCost, -1); else building.Gifted = false;
                if (--building.Queue == 0) building.Training = 0;
                return null;
            case CommandKind.Rally when building is not null && Trains(building) && Inside(c.X, c.Y):
                building.Rally = building.Contains(c.X, c.Y) ? -1 : At(c.X, c.Y);
                return null;
            case CommandKind.Demolish when building is { Kind: not (BuildingKind.Center or BuildingKind.Camp) }:
                if (building is { Done: false, Damaged: false }) p.Pay(building.Spec.Cost, -1); // cancelar a obra devolve tudo
                for (var i = 0; i < building.Paid; i++) p.Pay(building.Kind == BuildingKind.Dock ? Rules.BoatCost : Rules.VillagerCost, -1);
                for (var w = 0; w < Weapons.Count; w++) for (var i = 0; i < building.Orders[w]; i++) p.Pay(Weapons.Of((Weapon)w).Cost, -1);
                RemoveBuilding(building);
                return null;
            case CommandKind.Draft: return Draft(units, c.Arg > 0);
            case CommandKind.Attack when c.X is >= 0 and <= (int)WarAim.Convert: return OrderAttack(player, units, c.Arg, (WarAim)c.X);
            case CommandKind.Form when Inside(c.X, c.Y) && Inside(c.X2, c.Y2): return FormUp(units, c.X, c.Y, c.X2, c.Y2);
            case CommandKind.Offer: return Propose(player, c.Arg, c.Cargo);
            case CommandKind.Answer: return Answer(player, c.Arg, c.X > 0);
            case CommandKind.Research when c.Arg >= 0 && c.Arg < Techs.Count:
                return Research(player, (Tech)c.Arg);
            default:
                return "Comando inválido.";
        }
        }
    }

    /// <summary>Decide pelo que há na casa: coletar, construir, plantar, entregar ou andar.</summary>
    private void OrderTo(List<Unit> units, int x, int y)
    {
        var node = _piles.ContainsKey(At(x, y)) ? NodeKind.Tree : NodeAt(x, y);
        var building = BuildingAt(x, y);
        var index = 0;
        foreach (var u in units)
        {
            u.Post = -1;
            if (!u.Drafted && u.Job is { } job && u.Boat == 0 && (job == Duty.Guard ? WatchAt(x, y) : AreaAt(x, y)) is { } area && area.Owner == u.Owner && area.Kind == KindOf(job))
            {
                SetFree(u); // posto na área: daí em diante trabalha nela sozinho
                u.Area = area.Id;
            }
            else if (!u.Drafted && _fence[At(x, y)] == (u.Owner << 2 | 1)) Give(u, Order.Fence, At(x, y));
            else if (u.Boat == 0 && BoatAt(x, y) is { Captain: 0 } boat && boat.Owner == u.Owner && index == 0)
            {
                index++;
                Give(u, Order.Board, boat.Id);
                u.Wants = NodeKind.None;
            }
            else if (u.Drafted)
            {
                Give(u, Order.Move, u.Boat != 0 && _ground[At(x, y)] >= Ground.Shallow ? At(x, y) : FreeNear(x, y, index++)); // em combate, só anda
                u.Wants = NodeKind.None;
            }
            else if (u.Boat == 0 && node == NodeKind.Fish && !Approachable(At(x, y)) && FreeBoat(u) is { } near && LakeOf(near.Tile) == LakeOf(At(x, y)))
            {
                Give(u, Order.Board, near.Id); // longe da margem: vai de barco
                u.Wants = NodeKind.Fish;
            }
            else if (node != NodeKind.None)
            {
                Give(u, Order.Gather, At(x, y));
                u.Wants = Rules.Job(node);
            }
            else if (building is { Done: false } && building.Owner == u.Owner) Give(u, Order.Build, building.Id);
            else if (building is { Kind: BuildingKind.Mine } && building.Owner == u.Owner && HasRoom(building, u))
            {
                Give(u, Order.Mine, building.Id);
                u.Wants = NodeKind.None;
            }
            else if (building is { Kind: BuildingKind.School } && building.Owner == u.Owner && Players[u.Owner].Research is not null && HasRoom(building, u))
            {
                Give(u, Order.Study, building.Id);
                u.Wants = NodeKind.None;
            }
            else if (building is { Kind: BuildingKind.Bench } && building.Owner == u.Owner && NextOf(building) != Weapon.None)
            {
                Give(u, Order.Craft, building.Id);
                u.Wants = NodeKind.None;
            }
            else if (building is { Spec.DropOff: true } && building.Owner == u.Owner && u.Amount > 0)
            {
                Give(u, Order.Gather, -1);
                u.Returning = true;
            }
            else
            {
                Give(u, Order.Move, u.Boat != 0 && _ground[At(x, y)] >= Ground.Shallow ? At(x, y) : FreeNear(x, y, index++));
                u.Wants = NodeKind.None;
                if (u.Job == Duty.Guard) u.Post = u.Target;
            }
        }
    }

    /// <summary>Uma ordem direta sempre vence o trabalho escolhido por ele.</summary>
    private static void Obey(Unit u)
    {
        if (u.Auto) u.Wants = NodeKind.None;
        u.Auto = u.Holding = false;
    }

    private static void Give(Unit u, Order order, int target)
    {
        u.Single = false;
        u.Order = order;
        u.Target = target;
        u.Returning = false;
        u.Work = 0;
        u.ClearPath();
    }

    /// <summary>A enésima casa livre em volta do ponto, para um grupo não parar todo no mesmo lugar. Só fica dentro da água quem foi mandado para ela.</summary>
    private int FreeNear(int x, int y, int index)
    {
        var wet = Inside(x, y) && _ground[At(x, y)] >= Ground.Shallow;
        for (var ring = 0; ring < 12; ring++)
            for (var dy = -ring; dy <= ring; dy++)
                for (var dx = -ring; dx <= ring; dx++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == ring && CanWalk(x + dx, y + dy) && (wet || _ground[At(x + dx, y + dy)] < Ground.Shallow) && index-- == 0) return At(x + dx, y + dy);
        return At(Math.Clamp(x, 0, Size - 1), Math.Clamp(y, 0, Size - 1));
    }

    /// <summary>As minas e a Casa do saber têm um limite de trabalhadores.</summary>
    private bool HasRoom(Building b, Unit worker) =>
        Units.Count(u => u != worker && u.Order is (Order.Mine or Order.Study) && u.Target == b.Id) < RoomFor(b);

    public int RoomFor(Building b) => b.Kind == BuildingKind.Mine ? Players[b.Owner].MineWorkers : Rules.Students;

    public int WorkersOf(Building b) => Units.Count(u => u.Order is (Order.Mine or Order.Study) && u.Target == b.Id);
}
