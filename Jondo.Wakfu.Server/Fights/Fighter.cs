using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>A spell as a fighter has it, with the numbers of its level.</summary>
public sealed record FightSpell(long Uid, int Id, int Level, int Cost, int MinRange, int MaxRange, IReadOnlyList<SpellEffect> Effects)
{
    /// <summary>Finds the effects inside another.</summary>
    public Func<SpellEffect, IEnumerable<SpellEffect>> Inside { get; init; } = _ => [];

    public Func<int, SpellEffect?> EffectOf { get; init; } = _ => null;
    public Func<int, SpellState?> StateOf { get; init; } = _ => null;

    /// <summary>What its blow takes away when nothing special happens, for the server to choose by.</summary>
    public int Power { get; init; }

    public int MovementCost { get; init; }
    public int WakfuCost { get; init; }

    /// <summary>How many times it goes in a turn, and at the same one; zero is no limit.</summary>
    public int PerTurn { get; init; }
    public int PerTarget { get; init; }

    /// <summary>Turns from a cast to the next one; -1 is once in a fight.</summary>
    public int Cooldown { get; init; }

    public bool InLineOnly { get; init; }

    public bool Hurts => Power > 0;
}

/// <summary>Who comes to a fight, before it has a place in it.</summary>
/// <param name="Kind">One of <see cref="ActorKind"/>.</param>
public sealed record Challenger(long Id, int Kind, int Breed, int Level, World.Place Place)
{
    public string Name { get; init; } = "";
    public int Health { get; init; }
    public int ActionPoints { get; init; }
    public int MovementPoints { get; init; }
    public int WakfuPoints { get; init; }
    public int Initiative { get; init; }
    public IReadOnlyList<FightSpell> Spells { get; init; } = [];

    /// <summary>What it has of everything else: masteries, resistances…</summary>
    public Func<FighterStat, int> Stat { get; init; } = _ => 0;

    /// <summary>The player behind it; null when the server plays it.</summary>
    public WakfuConnection? Client { get; init; }
}

/// <summary>Somebody in a fight.</summary>
public sealed class Fighter(Challenger who, int team, Cell cell)
{
    public Challenger Who { get; } = who;
    public long Id => Who.Id;
    public int Team { get; } = team;
    public Cell Cell { get; set; } = cell;
    public int Direction { get; set; }
    public bool Ready { get; set; } = who.Client is null;
    public int Health { get; private set; } = who.Health;
    public int ActionPoints { get; set; } = who.ActionPoints;
    public int MovementPoints { get; set; } = who.MovementPoints;
    public int WakfuPoints { get; set; } = who.WakfuPoints;
    public bool Alive => Health > 0;

    /// <summary>What has been put on it and stays.</summary>
    public List<Lasting> Lasting { get; } = [];

    /// <summary>What it has of a characteristic now, with all that lasts on it.</summary>
    public int Stat(FighterStat stat) => Who.Stat(stat) + Lasting.Sum(each =>
        StatChange.Of(each.Effect.Action) is { } change && change.Stat == stat ? change.Sign * each.Value : 0);

    public int MostActionPoints => Math.Max(0, Who.ActionPoints + Boost(EffectAction.ActionPointsBoost));
    public int MostMovementPoints => Math.Max(0, Who.MovementPoints + Boost(EffectAction.MovementPointsBoost));

    private int Boost(int action) => Lasting.Where(each => each.Effect.Action == action).Sum(each => each.Value);

    public Lasting? InState(int id) => Lasting.Find(each => each.State?.Id == id);

    /// <summary>An amount with what its mastery of an element adds to it.</summary>
    public float WithMastery(int amount, Element element) =>
        amount * (1 + (Stat(FighterStat.ElementalMastery) + Own(element, FighterStat.FireMastery)) / 100f);

    /// <summary>How much of a blow is left after its resistance: each hundred takes a fifth away, and never more than nine tenths.</summary>
    public float Left(Element element)
    {
        int resistance = Stat(FighterStat.ElementalResistance) + Own(element, FighterStat.FireResistance);
        return Math.Max(0.1f, MathF.Ceiling(100 * MathF.Pow(0.8f, resistance / 100f)) / 100);
    }

    /// <summary>The four elements go one after another in the client's list, from fire on.</summary>
    private int Own(Element element, FighterStat ofFire) => element switch
    {
        Element.Fire => Stat(ofFire),
        Element.Water => Stat(ofFire + 1),
        Element.Earth => Stat(ofFire + 2),
        Element.Air => Stat(ofFire + 3),
        _ => 0,
    };

    private readonly Dictionary<long, int> _lastCast = [];
    private readonly List<(long Spell, Cell Target)> _casts = [];
    private int _turns;

    /// <summary>Whether a spell has not gone as many times as it may.</summary>
    public bool HasLeft(FightSpell spell, Cell target) =>
        (spell.PerTurn == 0 || _casts.Count(cast => cast.Spell == spell.Uid) < spell.PerTurn)
        && (spell.PerTarget == 0 || _casts.Count(cast => cast == (spell.Uid, target)) < spell.PerTarget)
        && (spell.Cooldown == 0 || !_lastCast.TryGetValue(spell.Uid, out int last)
            || (spell.Cooldown > 0 && _turns - last >= spell.Cooldown));

    /// <summary>Pays for a spell and remembers that it went.</summary>
    public void Spend(FightSpell spell, Cell target)
    {
        ActionPoints -= spell.Cost;
        MovementPoints -= spell.MovementCost;
        WakfuPoints -= spell.WakfuCost;
        _lastCast[spell.Uid] = _turns;
        _casts.Add((spell.Uid, target));
    }

    public void StartTurn()
    {
        _turns++;
        _casts.Clear();
    }

    /// <summary>What it has spent, or lost, comes back once its turn is over; its wakfu lasts the fight.</summary>
    public void Rest()
    {
        ActionPoints = MostActionPoints;
        MovementPoints = MostMovementPoints;
    }

    /// <summary>Takes health away and gives back how much really went.</summary>
    public int Hurt(int amount)
    {
        int taken = Math.Min(amount, Health);
        Health -= taken;
        return taken;
    }

    public int Heal(int amount)
    {
        int given = Math.Min(amount, Who.Health - Health);
        Health += given;
        return given;
    }

    public FighterSheet Sheet(int fight, long world) =>
        new(Id, Who.Kind, Who.Client?.Account?.Id ?? 0, Who.Breed, Cell, Direction, world, fight)
        {
            Dead = !Alive,
            Level = Who.Level,
            Gauges =
            [
                new Gauge(Characteristic.Health, Health, Who.Health),
                new Gauge(Characteristic.ActionPoints, ActionPoints, Who.ActionPoints),
                new Gauge(Characteristic.MovementPoints, MovementPoints, Who.MovementPoints),
                new Gauge(Characteristic.WakfuPoints, WakfuPoints, Who.WakfuPoints),
                new Gauge(Characteristic.Initiative, Who.Initiative, Who.Initiative),
            ],
        };
}
