namespace EzProtec.Core.Rts;

/// <summary>Sangue: um arranhão não sangra, uma ferida leve fecha sozinha e uma grave mata se ninguém cuidar.</summary>
public sealed partial class World
{
    private const int BleedEvery = 10, LightBleed = 900, TreatWork = 40, CleanWork = 30, BloodTicks = 1500, MaxBlood = 500, BaseRange = 6;

    /// <summary>Casa -> passo em que a mancha some.</summary>
    private readonly Dictionary<int, int> _blood = [];

    /// <summary>De 0, limpo, a 3.</summary>
    public int BloodAt(int x, int y) => _blood.TryGetValue(At(x, y), out var until) ? Math.Clamp((until - Time - 1) / (BloodTicks / 3) + 1, 1, 3) : 0;
    public bool HasBlood => _blood.Count > 0;

    private void Spill(int tile, int amount = 1)
    {
        if (_ground[tile] >= Ground.Ford || _occupied[tile] != 0 || _blood.Count >= MaxBlood && !_blood.ContainsKey(tile)) return;
        _blood[tile] = Math.Min(Time + BloodTicks, Math.Max(Time, _blood.GetValueOrDefault(tile)) + amount * BloodTicks / 3);
    }

    /// <summary>O terreno da vila: em volta das construções. Ali o sangue fica até alguém limpar.</summary>
    public bool InBase(int x, int y) => Buildings.Exists(b => x >= b.X - BaseRange && y >= b.Y - BaseRange && x < b.X + b.Spec.Size + BaseRange && y < b.Y + b.Spec.Size + BaseRange);

    /// <param name="grave">Chance de ser grave, em porcentagem.</param>
    private void Wound(Unit u, int grave)
    {
        u.Struck = Time + 30;
        var dice = Dice(u.Id + 5_000_011, Time) % 100;
        Spill(u.Tile);
        if (dice < grave) u.Bleed = Unit.Gush;
        else if (dice < 70) u.Bleed = Math.Max(u.Bleed, LightBleed);
    }

    private void BleedAll()
    {
        for (var i = Units.Count - 1; i >= 0; i--)
        {
            var u = Units[i];
            if (u.Bleed == 0) continue;
            if (!u.Inside && u.Boat == 0 && (u.Gushing || Time % 40 == 0)) Spill(u.Tile);
            if (!u.Gushing)
            {
                u.Bleed = Math.Max(0, u.Bleed - BleedEvery);
                if (Time % 300 == 0) u.Health = Math.Max(1, u.Health - 1);
                continue;
            }
            if (Time % 100 == 0 && --u.Health <= 0)
            {
                Notices.Add(new(u.Owner, $"{PersonOf(u).Name} sangrou até morrer.", NewsKind.Bad, u.Tile));
                Die(u);
                continue;
            }
            // Quem sangra muito para e espera ajuda, se o perigo passou.
            if (u.Auto && u.Alarm <= Time && u.Order is not (Order.Idle or Order.Treat or Order.Flee or Order.Fight or Order.Attack or Order.Leave)) Quit(u);
            CallHelp(u);
        }
        if (Time % 100 == 0 && _blood.Count > 0)
            foreach (var tile in _blood.Where(b => b.Value <= Time && !InBase(b.Key % Size, b.Key / Size)).Select(b => b.Key).ToArray()) _blood.Remove(tile);
    }

    private void Die(Unit u)
    {
        if (FindBoat(u.Boat) is { } boat) boat.Captain = 0;
        PassCrown(u);
        Bury(u);
        Units.Remove(u);
        Recount();
    }

    private static void Quit(Unit u)
    {
        Give(u, Order.Idle, -1);
        (u.Wants, u.Auto, u.NextLook) = (NodeKind.None, false, 0);
    }

    /// <summary>Chama o adulto livre mais próximo; sem ninguém, a própria pessoa se cuida, bem mais devagar.</summary>
    private void CallHelp(Unit hurt)
    {
        if (hurt.Alarm > Time || Units.Exists(o => o.Order == Order.Treat && o.Target == hurt.Id)) return;
        var helper = Units.Where(o => o != hurt && o.Owner == hurt.Owner && !o.Gushing && o.Alarm <= Time && o is { Child: false, Boat: 0, Halted: false, Inside: false }
            && (o.Auto || o.Order is Order.Idle or Order.Stroll or Order.Lounge) && o.Order is not (Order.Treat or Order.Capture or Order.Leave or Order.Flee or Order.Fight or Order.Attack or Order.Home)
            && PathFinder.Distance(o.X - hurt.X, o.Y - hurt.Y) < 500).MinBy(o => (PathFinder.Distance(o.X - hurt.X, o.Y - hurt.Y), o.Id));
        if (helper is null && (hurt.Boat != 0 || hurt.Order is not (Order.Idle or Order.Stroll))) return;
        Aid(helper ?? hurt, hurt);
    }

    private static void Aid(Unit u, Unit patient)
    {
        Give(u, Order.Treat, patient.Id);
        (u.Wants, u.Auto) = (NodeKind.None, true);
    }

    private void Treat(Unit u)
    {
        if (Units.Find(o => o.Id == u.Target) is not { Bleed: > 0 } patient || patient.Alarm > Time) { Rest(u); return; }
        if (patient != u)
        {
            var goal = new NearRect(patient.X, patient.Y, 1, 1);
            if (!goal.Reached(u.X, u.Y))
            {
                if (_paths.Spent >= SearchBudget) return;
                if (Route(u, ref goal)) u.PathAt = 0; else { Rest(u); u.NextLook = Time + WideEvery; }
                return;
            }
        }
        u.Working = true;
        if (patient == u && Time % 3 != 0 || ++u.Work < TreatWork) return;
        patient.Bleed = 0;
        Rest(u);
    }

    private void Clean(Unit u)
    {
        if (!_blood.ContainsKey(u.Target)) { Rest(u); return; }
        var goal = new NearRect(u.Target % Size, u.Target / Size, 1, 1);
        if (!goal.Reached(u.X, u.Y))
        {
            if (u.Tried) GiveUp(u); else GoTo(u, goal);
            return;
        }
        u.Working = true;
        if (++u.Work < CleanWork) return;
        _blood.Remove(u.Target);
        Rest(u);
    }
}
