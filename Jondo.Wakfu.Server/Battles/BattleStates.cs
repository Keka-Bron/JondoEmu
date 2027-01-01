using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Battles;

/// <summary>The states of the client that say who somebody is in a battle and what it carries.</summary>
internal static class BattleStates
{
    /// <summary>Each with the row of the client's table of effects that puts it.</summary>
    public static readonly (int Id, int PutBy)[] Side = [(5286, 245037), (5287, 245097)];

    public const int Beaten = 5405, BeatenPutBy = 255639;
    public const int Flower = 5328, FlowerPutBy = 255606;
    public const int GapJacks = 5320, Paws = 5321, Wand = 5322;

    /// <summary>What each choice of the depot gives, by the number of the action.</summary>
    public static readonly IReadOnlyDictionary<int, int> Bonuses = new Dictionary<int, int> { [1571] = 5290, [1572] = 5291, [1573] = 5292, [1616] = 5290, [1617] = 5291, [1618] = 5292 };

    /// <summary>What is lost with a fight.</summary>
    public static readonly int[] Lost = [Flower, GapJacks, Paws, Wand, 5290, 5291, 5292];

    /// <summary>What does not go into the camps.</summary>
    public static readonly int[] Carried = [Flower];

    public static readonly HashSet<int> All = [5286, 5287, Beaten, .. Lost];
}

/// <summary>The moments of the scenes that the client plays in the battles.</summary>
internal static class BattleScenes
{
    /// <summary>The scene of every one of them.</summary>
    public const int All = 2320, Come = 19478, Full = 19474, InLine = 19584, Closes = 19485;

    public const int Supply = 19207, ChiefComes = 19208, ChiefAttacked = 19406, ChiefBeaten = 19342, FlowerTaken = 19701, DarkBeaten = 19447, DarkBack = 19471;
    public static readonly int[] Pot = [19704, 19706];

    public static int ComeTo(BattleKind kind) => Pick(kind, 19202, 19414, 19711);
    public static int Score(BattleKind kind) => Pick(kind, 19371, 19412, 19718);
    public static int Leads(BattleKind kind) => Pick(kind, 19469, 19487, 19719);

    private static int Pick(BattleKind kind, int escort, int flowers, int brawl) => kind switch
    {
        BattleKind.Escort or BattleKind.HeroicEscort => escort,
        BattleKind.Flowers or BattleKind.HeroicFlowers => flowers,
        _ => brawl,
    };
}

/// <summary>What somebody gets for its points: as the client says, a chest of its own for the level of the battle, experience, merit and orbs of glory, all by its mark.</summary>
internal static class BattlePrizes
{
    private static readonly int[] From = [50, 300, 700, 1300];

    private static readonly Dictionary<int, int> First = new() { [80] = 24369, [110] = 24741, [140] = 24746, [170] = 24750, [200] = 24754, [230] = 27988, [245] = 32327 };

    /// <summary>
    /// What the game has been seen to give, the same in brackets 81-110, 111-140, 201-230 and 231-245: 2 chests, always; with an A, 2,800 merit
    /// and 2,240 orbs for a victory; with a B, 2,000 and 1,680 for a victory, 1,000 and 720 for a defeat. INFERRED: the marks and results nobody
    /// has shown (C, D and a defeat with an A) follow the straight line that goes through those: so many orbs a stage, and half the merit for a defeat.
    /// </summary>
    private const int Chests = 2, OrbsOfVictory = 560, OrbsOfDefeat = 240, FirstMerit = 200, MeritEach = 400;

    /// <summary>
    /// Ours: the hundredths of the level somebody really has that a stage gives. Of the experience only two figures are known, without the level
    /// of who got the lower one: 61,503,043 with a B in a defeat, and the most an int holds with an A in a victory at level 245. So it stops
    /// there as well, and a defeat gives of it what it gives of the orbs.
    /// </summary>
    private const int ExperienceEach = 5;

    public static Prize For(int level, int territory, BattlePlayer player, bool won)
    {
        int stage = From.Count(each => player.Score >= each);
        if (stage == 0)
            return new Prize(0, player.Id, PrizeOrigin.Battle, territory, []);
        long experience = (Data.Experience.Of(player.Level + 1) - Data.Experience.Of(player.Level)) * stage * ExperienceEach / 100;
        return new Prize(0, player.Id, PrizeOrigin.Battle, territory, First.TryGetValue(level, out int chest) ? [(chest + stage - 1, Chests)] : [])
        {
            Merit = (FirstMerit + (stage - 1) * MeritEach) * (won ? 2 : 1), Orbs = stage * (won ? OrbsOfVictory : OrbsOfDefeat),
            Experience = Math.Min(int.MaxValue, won ? experience : experience * OrbsOfDefeat / OrbsOfVictory),
        };
    }
}
