using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What a spell does to whoever is on its cell.</summary>
public sealed record FightEffect(int Kind, long Uid, int Amount);

/// <summary>A spell as a fighter has it, with the numbers of its level.</summary>
public sealed record FightSpell(long Uid, int Id, int Level, int Cost, int MinRange, int MaxRange, IReadOnlyList<FightEffect> Effects)
{
    public int MovementCost { get; init; }
    public int WakfuCost { get; init; }

    /// <summary>How many times it goes in a turn, and at the same one; zero is no limit.</summary>
    public int PerTurn { get; init; }
    public int PerTarget { get; init; }

    /// <summary>Turns from a cast to the next one; -1 is once in a fight.</summary>
    public int Cooldown { get; init; }

    public bool InLineOnly { get; init; }

    public bool Hurts => Effects.Any(effect => EffectKind.IsDamage(effect.Kind));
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

    /// <summary>What it has to spend is whole again at each of its turns; its wakfu lasts the fight.</summary>
    public void Rest()
    {
        _turns++;
        _casts.Clear();
        ActionPoints = Who.ActionPoints;
        MovementPoints = Who.MovementPoints;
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
