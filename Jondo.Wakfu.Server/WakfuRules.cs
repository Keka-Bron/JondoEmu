using System.Text.Json.Serialization;

namespace Jondo.Wakfu.Server;

/// <summary>
/// What the operator of the server changes from its settings window for Wakfu. Everything at its default leaves the game
/// as it is, and all of it is read each time it is needed: a change counts at once.
/// </summary>
public sealed record WakfuRules
{
    /// <summary>Extra experience out of fights, quests and challenges, in percent.</summary>
    public int ExperienceBonusPercent { get; init; }

    /// <summary>Extra experience of the crafts, in percent.</summary>
    public int CraftExperienceBonusPercent { get; init; }

    /// <summary>Extra chance of whatever a monster can leave, in percent.</summary>
    public int DropBonusPercent { get; init; }

    /// <summary>Extra kamas out of quests and challenges, in percent: the monsters of this game carry none.</summary>
    public int KamasBonusPercent { get; init; }

    /// <summary>How much faster the resources of the world grow, in percent: with 100 they take half the time.</summary>
    public int GrowthBonusPercent { get; init; }

    /// <summary>How fast the players gather and plant, in percent: with 200 it takes half the time, and with 50 twice as long.</summary>
    public int GatheringSpeedPercent { get; init; } = 100;

    /// <summary>
    /// Whether the trees, crops and plants of the world come back by themselves where they were taken. In the game they do not: "they won't just
    /// reappear by themselves", says the client, and asks for them to be replanted. The ores and the fish always do.
    /// </summary>
    public bool PlantsComeBack { get; init; }

    /// <summary>How many of each hundred resources of the world come up rare, and how many fish; 0 leaves it as the game has it.</summary>
    public int RareResourcePercent { get; init; }
    public int RareFishPercent { get; init; }

    /// <summary>What there was before those two, for the files that still have it: how much oftener than usual they came up rare.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RareBonusPercent { get; init; }

    /// <summary>Monsters with three times their health, that hurt three times as much.</summary>
    public bool Hardcore { get; init; }

    public int CharactersPerAccount { get; init; } = 5;

    /// <summary>How many heroes and companions go with the character that a player leads.</summary>
    public int HeroesTogether { get; init; } = 2;

    /// <summary>How many tabs the chest of each account has. One with something in it stays, whatever this says.</summary>
    public int ChestTabs { get; init; } = Items.AccountChest.Tabs;

    /// <summary>The level a new character begins with.</summary>
    public int StartingLevel { get; init; } = 1;

    /// <summary>What a new character brings to the purse, which is of the whole account.</summary>
    public long StartingKamas { get; init; }

    /// <summary>A line that everybody reads on coming into the world; empty, none.</summary>
    public string WelcomeMessage { get; init; } = "";

    /// <summary>
    /// The shop of the client, with a purse of Ogrines for each account that the server keeps. Nothing in it is paid with real money, nor
    /// can be: the packs of Ogrines are free.
    /// </summary>
    public bool Shop { get; init; }

    /// <summary>Whether that shop sells the seed that takes a character to the highest level at once.</summary>
    public bool AscensionSeed { get; init; }

    /// <summary>
    /// Whether the environmental quests of the territories come by themselves to whoever is about, as in the game. Without it only those
    /// come that a quest somebody has been given asks for, and those a governor has paid for.
    /// </summary>
    public bool EnvironmentalQuests { get; init; } = true;

    /// <summary>The goal that everybody has together in the collaborative quests of the territories, a fifth of what it is, and time rifts that one player opens, for those who play alone.</summary>
    public bool EasierCollaboration { get; init; }

    /// <summary>
    /// Ogrest is calm all the time, without the score that the players have to add up against him each month. With that his tears are found in the
    /// territories and the quest to collect them can be taken.
    /// </summary>
    public bool OgrestCalm { get; init; }

    /// <summary>Each account is given the client's own potion that heals its characters before and after every fight, for good.</summary>
    public bool RegenerationPotion { get; init; }

    /// <summary>Which part of the year the world is in.</summary>
    public WakfuCalendar Calendar { get; init; }

    /// <summary>Players that the server plays by itself, so that the world does not look empty.</summary>
    public bool SimulatedPlayers { get; init; }

    public int SimulatedPlayersMax { get; init; } = 20;

    /// <summary>What else those players do, each apart, for it changes the world of the others: they sell and buy at the market boards.</summary>
    public bool SimulatedTrade { get; init; }

    /// <summary>They stand and vote where nobody else stands, and govern a nation that nobody governs.</summary>
    public bool SimulatedPolitics { get; init; }

    /// <summary>They tend and cut what grows, and arrest the outlaws among them.</summary>
    public bool SimulatedPatrols { get; init; }

    /// <summary>A few of them come to each side of the battles for the territories.</summary>
    public bool SimulatedBattles { get; init; }

    /// <summary>Whether those who are old enough take a nation: only what they do for one asks for it.</summary>
    internal bool SimulatedCitizens => SimulatedPolitics || SimulatedPatrols;

    public const int MostLevel = 245, HardcoreFactor = 3, SlowestGathering = 10, FastestGathering = 1000;

    /// <summary>An amount with a percent more.</summary>
    public static long More(long amount, int percent) => percent <= 0 || amount <= 0 ? amount : amount + (long)(amount * (decimal)percent / 100);

    /// <summary>How long something takes at a speed in percent.</summary>
    public static int At(int milliseconds, int speed) => (int)Math.Round(milliseconds * 100d / Math.Clamp(speed, SlowestGathering, FastestGathering));

    /// <summary>These, with whatever makes no sense brought back to what does.</summary>
    public WakfuRules Sound() => RareBonusPercent > 0
        ? (this with
        {
            RareBonusPercent = 0,
            RareResourcePercent = RareResourcePercent > 0 ? RareResourcePercent : (int)Math.Min(100, More(200, RareBonusPercent) / 100),
            RareFishPercent = RareFishPercent > 0 ? RareFishPercent : (int)Math.Min(100, More(1000, RareBonusPercent) / 100),
        }).Sound()
        : this with
    {
        ExperienceBonusPercent = Math.Clamp(ExperienceBonusPercent, 0, 10_000),
        CraftExperienceBonusPercent = Math.Clamp(CraftExperienceBonusPercent, 0, 10_000),
        DropBonusPercent = Math.Clamp(DropBonusPercent, 0, 10_000),
        KamasBonusPercent = Math.Clamp(KamasBonusPercent, 0, 10_000),
        GrowthBonusPercent = Math.Clamp(GrowthBonusPercent, 0, 10_000),
        GatheringSpeedPercent = Math.Clamp(GatheringSpeedPercent, SlowestGathering, FastestGathering),
        RareBonusPercent = 0,
        RareResourcePercent = Math.Clamp(RareResourcePercent, 0, 100),
        RareFishPercent = Math.Clamp(RareFishPercent, 0, 100),
        CharactersPerAccount = Math.Clamp(CharactersPerAccount, 1, 20),
        HeroesTogether = Math.Clamp(HeroesTogether, 0, Social.PartyHandler.Most - 1),
        ChestTabs = Math.Clamp(ChestTabs, 1, Items.AccountChest.MostTabs),
        StartingLevel = Math.Clamp(StartingLevel, 1, MostLevel),
        StartingKamas = Math.Clamp(StartingKamas, 0, 1_000_000_000),
        SimulatedPlayersMax = Math.Clamp(SimulatedPlayersMax, 1, 10000),
        WelcomeMessage = (WelcomeMessage ?? "").Trim(),
        Calendar = Enum.IsDefined(Calendar) ? Calendar : WakfuCalendar.Auto,
    };
}

/// <summary>The part of the year that is held; left alone, the one of the day.</summary>
public enum WakfuCalendar
{
    Auto,
    Kwismas,
    WithoutKwismas,
    Season1,
    Season2,
    Season3,
    Season4,
    Season5,
    Season6,
}
