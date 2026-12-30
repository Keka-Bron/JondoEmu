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

    public const int Supply = 19207, ChiefComes = 19208, ChiefBeaten = 19342, FlowerTaken = 19701, DarkBeaten = 19447, DarkBack = 19471;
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

    /// <summary>Ours: how much each mark gives, for the client only says that it is more with a better one. The experience is in hundredths of the level somebody really has.</summary>
    private const int MeritEach = 100, OrbsEach = 25, ExperienceEach = 5;

    public static Prize For(int level, int territory, BattlePlayer player)
    {
        int stage = From.Count(each => player.Score >= each);
        var prize = new Prize(0, player.Id, PrizeOrigin.Battle, territory, stage > 0 && First.TryGetValue(level, out int chest) ? [(chest + stage - 1, 1)] : []);
        return prize with { Merit = stage * MeritEach, Orbs = stage * OrbsEach, Experience = (Data.Experience.Of(player.Level + 1) - Data.Experience.Of(player.Level)) * stage * ExperienceEach / 100 };
    }
}
