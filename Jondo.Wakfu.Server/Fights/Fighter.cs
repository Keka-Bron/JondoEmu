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
    public Func<int, GroundArea?> AreaOf { get; init; } = _ => null;

    /// <summary>Makes ready a kind of monster at a level, zero being its lowest, to be called to the fight.</summary>
    public Func<int, int, Challenger?> SummonOf { get; init; } = (_, _) => null;

    /// <summary>What it does when the blow is a critical one; empty when that changes nothing.</summary>
    public IReadOnlyList<SpellEffect> CriticalEffects { get; init; } = [];

    /// <summary>What it is in place of this while something holds: another cost, another reach. The last one that holds counts.</summary>
    public IReadOnlyList<(string Criterion, FightSpell Cast)> Others { get; init; } = [];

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
    public bool OnFreeCellOnly { get; init; }

    /// <summary>Whether it goes on oneself however far it has to be from the others.</summary>
    public bool OnItself { get; init; }

    /// <summary>Whether it reaches farther with more range.</summary>
    public bool RangeCanGrow { get; init; }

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

    /// <summary>Those that are not cast: they work by being there.</summary>
    public IReadOnlyList<FightSpell> Passives { get; init; } = [];

    /// <summary>What it has of everything else: masteries, resistances…</summary>
    public Func<FighterStat, int> Stat { get; init; } = _ => 0;

    /// <summary>What it can do in a fight, or cannot, whatever happens; by the client's numbers.</summary>
    public IReadOnlyList<int> Properties { get; init; } = [];

    /// <summary>The player behind it; null when the server plays it.</summary>
    public WakfuConnection? Client { get; init; }
}

/// <summary>What somebody can do in a fight, or cannot; by the client's numbers.</summary>
public static class FightProperty
{
    public const int SkipsTurn = 1, Rooted = 3, KeepsMovement = 4, Stabilized = 11, CannotBeMoved = 56, UsesSummonerMastery = 81,
        DoesNotMove = 88, CannotCast = 95;

    /// <summary>It never has a turn: what it does is set off by others.</summary>
    public const int HasNoTurns = 114;
}

/// <summary>Somebody in a fight.</summary>
public sealed class Fighter(Challenger who, int team, Cell cell)
{
    public Challenger Who { get; } = who;
    public long Id => Who.Id;
    public int Team { get; } = team;
    public Cell Cell { get; set; } = cell;
    public int Direction { get; set; }

    /// <summary>Who has called it to the fight; null for those who came by themselves.</summary>
    public Fighter? Summoner { get; init; }
    public bool Ready { get; set; } = who.Client is null;
    public int Health { get; private set; } = who.Health;

    /// <summary>What takes the blows before health does.</summary>
    public int Armor { get; set; }

    /// <summary>In hundredths of its health, unless it has a characteristic that says something else.</summary>
    private const int ArmorShare = 50;

    /// <summary>How much more armour it can have; only a player's has a limit.</summary>
    public int RoomForArmor => Who.Kind != ActorKind.Player ? int.MaxValue
        : Math.Max(0, Blow.Round(MostHealth * (ArmorShare + Stat(FighterStat.ArmorLimit)) / 100f) - Armor);

    public int MostHealth => Who.Health;
    public int ActionPoints { get; set; } = who.ActionPoints;
    public int MovementPoints { get; set; } = who.MovementPoints;
    public int WakfuPoints { get; set; } = who.WakfuPoints;
    public bool Alive => Health > 0;

    /// <summary>What has been put on it and stays.</summary>
    public List<Lasting> Lasting { get; } = [];

    /// <summary>What it has of a characteristic now, with all that lasts on it.</summary>
    public int Stat(FighterStat stat) => Who.Stat(stat)
        + (stat == FighterStat.ElementalMastery && Summoner is { } by && Has(FightProperty.UsesSummonerMastery) ? by.Stat(stat) : 0) + Lasting.Sum(each =>
        StatChange.Of(each.Effect) is { } change && change.Stat == stat ? change.Sign * each.Value : 0);

    public int MostActionPoints => Math.Max(0, Who.ActionPoints + Boost(EffectAction.ActionPointsBoost, EffectAction.ActionPointsLower));
    public int MostMovementPoints => Math.Max(0, Who.MovementPoints + Boost(EffectAction.MovementPointsBoost, EffectAction.MovementPointsLower));

    private int Boost(int more, int less) => Lasting.Sum(each => each.Effect.Action == more ? each.Value : each.Effect.Action == less ? -each.Value : 0);

    /// <summary>What it can do, or cannot, for as long as something says so.</summary>
    public bool Has(int property) => Who.Properties.Contains(property) || Lasting.Exists(each => each.Effect.Action == EffectAction.Property && each.Value == property);

    /// <summary>How much it has of something now, and how much it can have.</summary>
    public (int Now, int Most) Gauge(FighterStat stat) => stat switch
    {
        FighterStat.Health => (Health, MostHealth),
        FighterStat.ActionPoints => (ActionPoints, MostActionPoints),
        FighterStat.MovementPoints => (MovementPoints, MostMovementPoints),
        FighterStat.WakfuPoints => (WakfuPoints, Who.WakfuPoints),
        FighterStat.Armor => (Armor, Armor + (Who.Kind == ActorKind.Player ? RoomForArmor : 0)),
        _ => (Stat(stat), Stat(stat)),
    };

    public Lasting? InState(int id) => Lasting.Find(each => each.State?.Id == id);

    /// <summary>The four elements go one after another in the client's list, from fire on.</summary>
    internal int Own(Element element, FighterStat ofFire) => element switch
    {
        Element.Fire => Stat(ofFire),
        Element.Water => Stat(ofFire + 1),
        Element.Earth => Stat(ofFire + 2),
        Element.Air => Stat(ofFire + 3),
        Element.Stasis or Element.Light => Best(ofFire),
        _ => 0,
    };

    /// <summary>Stasis and light go with the best of the four when they hit, and with the worst when they are hit.</summary>
    private int Best(FighterStat ofFire)
    {
        IEnumerable<int> four = Enumerable.Range(0, 4).Select(at => Stat(ofFire + at));
        return ofFire == FighterStat.FireMastery ? four.Max() : four.Min();
    }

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

    /// <summary>Takes health away, once armour is gone, and gives back how much really went of both.</summary>
    public int Hurt(int amount, bool throughArmor = false)
    {
        int stopped = throughArmor ? 0 : Math.Min(amount, Armor), taken = Math.Min(amount - stopped, Health);
        Armor -= stopped;
        Health -= taken;
        return stopped + taken;
    }

    public int Heal(int amount)
    {
        int given = Math.Min(amount, MostHealth - Health);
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
