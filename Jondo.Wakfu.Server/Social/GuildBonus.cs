namespace Jondo.Wakfu.Server.Social;

public enum GuildBonusKind
{
    /// <summary>An effect on every member; its value is which.</summary>
    Member,

    /// <summary>The guild goes up to the level of its value.</summary>
    Level,

    /// <summary>Another tab for the chest of the guild; its value is which.</summary>
    Chest,
    MorePoints,
    FasterLearning,
    TwoAtOnce,
    MoreMembers,
    HavenWorld,
    WeeklyPoints,

    /// <summary>Only opens things to buy, which ask for it themselves.</summary>
    Shop,
}

/// <summary>Something a guild can buy with its points, as the client has them written.</summary>
/// <param name="FromLevel">Of the guild.</param>
/// <param name="Learning">How long it takes until it works, in minutes.</param>
public sealed record GuildBonus(int Id, int FromLevel, int Cost, int Learning, GuildBonusKind Kind, int Value)
{
    /// <summary>How long it works, in minutes; 0 is for ever.</summary>
    public int Minutes { get; init; }

    public static readonly IReadOnlyDictionary<int, GuildBonus> All = new GuildBonus[]
    {
        new(1, 1, 200, 120, GuildBonusKind.Member, 93608),
        new(2, 2, 400, 120, GuildBonusKind.Member, 93960),
        new(3, 2, 500, 240, GuildBonusKind.Member, 93962),
        new(4, 2, 500, 240, GuildBonusKind.Member, 93963),
        new(5, 3, 1000, 600, GuildBonusKind.Member, 93967),
        new(6, 3, 1000, 600, GuildBonusKind.Member, 93966),
        new(7, 3, 1000, 600, GuildBonusKind.Member, 93964),
        new(8, 3, 1000, 600, GuildBonusKind.Member, 93965),
        new(9, 3, 800, 360, GuildBonusKind.Member, 93968),
        new(10, 3, 1500, 720, GuildBonusKind.Shop, 0),
        new(11, 4, 3000, 960, GuildBonusKind.Chest, 0),
        new(12, 4, 6000, 1440, GuildBonusKind.Member, 93589),
        new(15, 4, 6000, 1440, GuildBonusKind.Member, 93970),
        new(16, 4, 800, 240, GuildBonusKind.Member, 93971),
        new(17, 5, 1000, 360, GuildBonusKind.Member, 93972),
        new(18, 5, 1500, 900, GuildBonusKind.Member, 93976),
        new(19, 5, 1500, 900, GuildBonusKind.Member, 93975),
        new(20, 5, 1500, 900, GuildBonusKind.Member, 93973),
        new(21, 5, 1500, 900, GuildBonusKind.Member, 93974),
        new(22, 5, 5000, 1440, GuildBonusKind.Member, 93610),
        new(23, 5, 2000, 720, GuildBonusKind.Shop, 0),
        new(24, 5, 1500, 1440, GuildBonusKind.Shop, 0),
        new(25, 5, 14000, 4320, GuildBonusKind.MorePoints, 0),
        new(27, 6, 12000, 2160, GuildBonusKind.Member, 93978),
        new(28, 6, 12000, 2160, GuildBonusKind.Member, 93979),
        new(30, 6, 1500, 480, GuildBonusKind.Member, 93981),
        new(31, 6, 1500, 480, GuildBonusKind.Member, 93982),
        new(32, 6, 7500, 1920, GuildBonusKind.Member, 93983),
        new(33, 6, 5000, 2880, GuildBonusKind.Chest, 1),
        new(34, 6, 20000, 5760, GuildBonusKind.FasterLearning, 0),
        new(35, 7, 1500, 720, GuildBonusKind.Member, 93984),
        new(36, 7, 3000, 1440, GuildBonusKind.Member, 93988),
        new(37, 7, 3000, 1440, GuildBonusKind.Member, 93987),
        new(38, 7, 3000, 1440, GuildBonusKind.Member, 93985),
        new(39, 7, 3000, 1440, GuildBonusKind.Member, 93986),
        new(40, 7, 3000, 2880, GuildBonusKind.Shop, 0),
        new(41, 7, 15000, 4320, GuildBonusKind.Shop, 0),
        new(42, 7, 20000, 5760, GuildBonusKind.WeeklyPoints, 1500),
        new(43, 8, 2000, 1080, GuildBonusKind.Member, 93990),
        new(44, 8, 2000, 1080, GuildBonusKind.Member, 93991),
        new(45, 8, 2000, 1080, GuildBonusKind.Member, 93993),
        new(46, 8, 18000, 3840, GuildBonusKind.Member, 93997),
        new(48, 8, 18000, 3840, GuildBonusKind.Member, 93999),
        new(50, 8, 10000, 5760, GuildBonusKind.Chest, 2),
        new(51, 8, 20000, 5760, GuildBonusKind.TwoAtOnce, 0),
        new(52, 9, 2500, 1440, GuildBonusKind.Member, 94005),
        new(53, 9, 4500, 2880, GuildBonusKind.Member, 94004),
        new(54, 9, 4500, 2880, GuildBonusKind.Member, 94003),
        new(55, 9, 4500, 2880, GuildBonusKind.Member, 94001),
        new(56, 9, 4500, 2880, GuildBonusKind.Member, 94002),
        new(57, 9, 10000, 5760, GuildBonusKind.Member, 94007),
        new(58, 9, 10000, 5760, GuildBonusKind.Member, 94006),
        new(59, 9, 7500, 5760, GuildBonusKind.Shop, 0),
        new(60, 10, 4000, 1920, GuildBonusKind.Member, 94008),
        new(62, 10, 24000, 8640, GuildBonusKind.Member, 94010),
        new(64, 10, 24000, 8640, GuildBonusKind.Member, 94012),
        new(65, 10, 4000, 1440, GuildBonusKind.Member, 94013),
        new(66, 10, 4000, 1440, GuildBonusKind.Member, 94014),
        new(67, 10, 20000, 10080, GuildBonusKind.Shop, 0),
        new(68, 10, 20000, 10080, GuildBonusKind.Shop, 0),
        new(69, 10, 20000, 10080, GuildBonusKind.Chest, 3),
        new(70, 4, 3000, 720, GuildBonusKind.Member, 95924),
        new(71, 7, 5000, 1920, GuildBonusKind.Member, 95925),
        new(72, 10, 4500, 1440, GuildBonusKind.Member, 95926) { Minutes = 360 },
        new(73, 10, 4500, 1440, GuildBonusKind.Member, 95927) { Minutes = 360 },
        new(74, 0, 200, 30, GuildBonusKind.Level, 1),
        new(75, 1, 400, 120, GuildBonusKind.Level, 2),
        new(76, 2, 700, 240, GuildBonusKind.Level, 3),
        new(77, 3, 1000, 480, GuildBonusKind.Level, 4),
        new(78, 4, 1500, 960, GuildBonusKind.Level, 5),
        new(79, 5, 4000, 1440, GuildBonusKind.Level, 6),
        new(80, 6, 7500, 2880, GuildBonusKind.Level, 7),
        new(81, 7, 10000, 4320, GuildBonusKind.Level, 8),
        new(82, 8, 15000, 5760, GuildBonusKind.Level, 9),
        new(83, 9, 20000, 10080, GuildBonusKind.Level, 10),
        new(84, 10, 100000, 0, GuildBonusKind.HavenWorld, 0),
        new(85, 8, 10000, 5760, GuildBonusKind.MoreMembers, 50),
        new(86, 10, 30000, 14400, GuildBonusKind.MoreMembers, 50),
    }.ToDictionary(bonus => bonus.Id);
}
