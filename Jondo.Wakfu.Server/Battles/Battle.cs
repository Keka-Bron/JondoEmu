using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Battles;

internal enum BattleStage
{
    Soon,
    Going,
    Over,
    Closed,
}

/// <summary>What somebody has done in a battle.</summary>
internal sealed class BattlePlayer(long id, int side, int nation)
{
    public long Id { get; } = id;
    public int Side { get; } = side;
    public int Nation { get; } = nation;
    public int Score { get; set; }
    public bool IsSimulated { get; init; }

    /// <summary>The one it really has, whatever the battle lowers it to.</summary>
    public int Level { get; init; } = 1;

    /// <summary>How many of the marks of the mountain it has stepped on in their order.</summary>
    public int Marks { get; set; }
}

/// <summary>A chief of the militia on its way to the middle of the field.</summary>
internal sealed class Chief(MonsterGroup group, int side, IReadOnlyList<Place> road)
{
    public MonsterGroup Group { get; } = group;
    public int Side { get; } = side;
    public IReadOnlyList<Place> Road { get; } = road;
    public int At { get; set; }
    public int Reached { get; set; }
    public DateTimeOffset? Leaves { get; set; }
}

/// <summary>One battle for a territory: when it is, how it is played and how it goes.</summary>
internal sealed class Battle(int id, Protector protector, BattleTerritory territory, BattleField field, int level, DateTimeOffset starts, long copy)
{
    public const int Attackers = 0, Defenders = 1;

    public int Id { get; } = id;
    public Protector Protector { get; } = protector;
    public BattleTerritory Territory { get; } = territory;
    public BattleField Field { get; } = field;
    public int Level { get; } = level;
    public DateTimeOffset Starts { get; } = starts;
    public DateTimeOffset Ends { get; set; } = starts + BattleHandler.Lasts;
    public long Copy { get; } = copy;
    public int Owner { get; } = protector.Nation;
    public BattleStage Stage { get; set; }
    public int Winner { get; set; }

    public int[] Scores { get; } = new int[2];

    /// <summary>What each side has gathered: supplies, or flowers in its pot.</summary>
    public int[] Gathered { get; } = new int[2];
    public int[] Came { get; } = new int[2];
    public ConcurrentDictionary<long, BattlePlayer> Players { get; } = [];
    public ConcurrentDictionary<WakfuConnection, BattlePlayer> Inside { get; } = [];
    public List<WakfuConnection> Queue { get; } = [];
    public List<Chief> Chiefs { get; } = [];
    public List<MonsterGroup> Militia { get; } = [];
    public MonsterGroup? Dark { get; set; }
    public DateTimeOffset DarkAgain { get; set; }
    public List<GrowingResource> Things { get; } = [];
    public Dictionary<GrowingResource, DateTimeOffset> Blossoms { get; } = [];
    public Dictionary<long, DateTimeOffset> Rests { get; } = [];
    public DateTimeOffset NextMinute { get; set; }

    /// <summary>Something has changed that those inside have not been told of.</summary>
    public bool Stale { get; set; }

    /// <summary>
    /// The attackers take the territory with more points, for the nation that made most of them. Ours: the simulated ones help, but it only
    /// changes hands for the people who attack it.
    /// </summary>
    public static (bool Taken, int Winner) Outcome(IReadOnlyList<int> scores, IReadOnlyCollection<BattlePlayer> players, int owner)
    {
        BattlePlayer[] people = [.. players.Where(player => player is { Side: Attackers, IsSimulated: false })];
        bool taken = scores[Attackers] > scores[Defenders] && (people.Length > 0 || !players.Any(player => player.IsSimulated));
        return (taken, taken ? people.GroupBy(player => player.Nation).MaxBy(nation => nation.Sum(player => player.Score))?.Key ?? owner : owner);
    }

    public BattleSide SideOf(int side, Func<int, bool> isDefender, Func<int, int> members) =>
        new([.. BattleHandler.Nations.Where(nation => isDefender(nation) == (side == Defenders))], Scores[side], members(side));
}
