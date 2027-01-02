using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>A monster standing in the world.</summary>
public sealed class WorldMonster(long id, Monster kind, int level, Place place)
{
    public long Id { get; } = id;
    public Monster Kind { get; } = kind;
    public int Level { get; } = level;

    /// <summary>Where it came to be, which it does not go far from.</summary>
    public Place Home { get; internal set; } = place;
    public Place Place { get; internal set; } = place;
    public int Direction { get; internal set; }

    /// <summary>Whether it is what is left of one that was beaten: it lies there for whoever wants something of it.</summary>
    public bool Fallen { get; init; }

    /// <summary>What somebody has got of it already: each thing is there once.</summary>
    public HashSet<int> Taken { get; } = [];

    internal MonsterSheet Sheet(MonsterGroup group) => new(Id, Kind.Id, Level, group.Id)
    {
        World = Place.World, X = Place.X, Y = Place.Y, Altitude = Place.Altitude, Direction = Direction,
        Group = [.. group.Monsters.Select(monster => (monster.Kind.Id, monster.Level))],
    };
}

/// <summary>Monsters that go about together and fight together.</summary>
public sealed class MonsterGroup(long id, MonsterArea area, IReadOnlyList<WorldMonster> monsters)
{
    public long Id { get; } = id;
    internal long LivingId { get; set; }
    public IReadOnlyList<WorldMonster> Monsters { get; } = monsters;

    /// <summary>
    /// The green circle on the ground of whom everybody is after together (bjR.COLLABORATIVE). The client draws it by itself under the
    /// monsters that are only for the challenges, and those of the dominant sort, who come in the same hordes, are not among them.
    /// </summary>
    private const int GreenCircle = 800163;

    /// <summary>What a group with somebody of the dominant sort has under each of its own.</summary>
    internal IEnumerable<ActorParticle> Circles => BodiesOf is null && Monsters.Any(monster => monster.Kind.Rank == MonsterRank.Dominant)
        ? Monsters.Select(monster => new ActorParticle(monster.Id, GreenCircle, ActorParticle.Longest)) : [];

    /// <summary>What it is all worth to those who beat it.</summary>
    public long Experience => Monsters.Sum(monster => monster.Kind.ExperienceAt(monster.Level));

    /// <summary>The group whose bodies these are; null when they are alive.</summary>
    public MonsterGroup? BodiesOf { get; init; }

    /// <summary>It goes as soon as nobody fights it.</summary>
    internal bool Leaves { get; set; }

    /// <summary>Taken by a fight: nobody sees it nor can attack it.</summary>
    public bool Fighting { get; internal set; }

    /// <summary>Whether any of the players who have beaten it was knocked out in that fight, were it only for a while.</summary>
    internal bool SomebodyFell { get; set; }

    /// <summary>What happens when a fight with it is over, won or lost: then it does not stay.</summary>
    public Func<WakfuConnection, bool, Task>? After { get; set; }

    /// <summary>The health each of them has in a fight, whatever its kind has; 0 is that of its kind.</summary>
    public int Health { get; set; }

    /// <summary>How the fight against it is won besides leaving nobody.</summary>
    public Fights.Ordeal Ordeal { get; set; }

    /// <summary>The states that have been drawn for its boss, and at which level each: the same for as long as the group is there, whoever loses against it.</summary>
    public IReadOnlyList<(int State, int Level)> Rules { get; init; } = [];

    /// <summary>What the steles of its dungeon that are woken with Powder make of the fight with it; null where there is none.</summary>
    internal AwakeSteles? Steles { get; set; }

    /// <summary>Who has come to it by the stones of its dungeon.</summary>
    public IReadOnlyList<Guest> Guests { get; internal set; } = [];

    /// <summary>The one that stood here with somebody more until its fight was lost: whoever is still in that fight does not see both.</summary>
    internal MonsterGroup? StoodFor { get; set; }

    internal MonsterArea Area { get; } = area;
    internal HashSet<WakfuConnection> Watchers { get; } = [];
    internal Place Middle => Monsters[0].Home;
}
