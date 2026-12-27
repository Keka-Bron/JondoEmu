namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What the operator of the server changes from its settings window for Dofus 2.07. Everything at its default leaves the
/// game as it is, and all of it is read each time it is needed: a change counts at once.
/// </summary>
internal sealed record Dofus2Rules
{
    /// <summary>Those the server goes by.</summary>
    internal static readonly GameSettings<Dofus2Rules> Settings = new("dofus2_settings.json", rules => rules.Sound());

    public static Dofus2Rules Current => Settings.Current;

    /// <summary>Extra experience out of fights and quests, in percent.</summary>
    public int ExperienceBonusPercent { get; init; }

    /// <summary>Extra experience of the jobs, in percent.</summary>
    public int JobExperienceBonusPercent { get; init; }

    /// <summary>Extra chance of whatever a monster can leave, in percent.</summary>
    public int DropBonusPercent { get; init; }

    /// <summary>Extra kamas out of quests, in percent.</summary>
    public int KamasBonusPercent { get; init; }

    /// <summary>The most action and movement points a character has; 0, no limit but its equipment's.</summary>
    public int MaxActionPoints { get; init; }
    public int MaxMovementPoints { get; init; }

    public bool NoEnergyLoss { get; init; }

    /// <summary>Monsters twice their size, with three times their life and their characteristics.</summary>
    public bool Hardcore { get; init; }

    /// <summary>Besides what is theirs, monsters can leave something picked at random around their level.</summary>
    public bool RandomLoot { get; init; }
    public double RandomLootChancePercent { get; init; } = 10;

    public int CharactersPerAccount { get; init; } = 5;

    /// <summary>What a new character begins with.</summary>
    public int StartingLevel { get; init; } = 1;
    public long StartingKamas { get; init; }

    /// <summary>A line that everybody reads on coming into the world; empty, none.</summary>
    public string WelcomeMessage { get; init; } = "";

    /// <summary>The yearly events, each on its calendar, held open or held shut.</summary>
    public EventMode Nowel { get; init; }
    public EventMode Halouine { get; init; }
    public EventMode Vulkania { get; init; }
    public EventMode Pwak { get; init; }

    /// <summary>Whether the monsters of an event go out among the others while it lasts, and in how many groups of a hundred.</summary>
    public bool EventMonsters { get; init; } = true;
    public int EventMonsterChance { get; init; } = 35;

    /// <summary>Players that the server plays by itself, so that the world does not look empty.</summary>
    public bool SimulatedPlayers { get; init; }
    public int SimulatedPlayersMax { get; init; } = 20;

    public const int MostLevel = 200, HardcoreFactor = 3, HardcoreScale = 200;

    public Dofus2Rules Sound() => this with
    {
        ExperienceBonusPercent = Math.Clamp(ExperienceBonusPercent, 0, 10_000),
        JobExperienceBonusPercent = Math.Clamp(JobExperienceBonusPercent, 0, 10_000),
        DropBonusPercent = Math.Clamp(DropBonusPercent, 0, 10_000),
        KamasBonusPercent = Math.Clamp(KamasBonusPercent, 0, 10_000),
        MaxActionPoints = Math.Clamp(MaxActionPoints, 0, 30),
        MaxMovementPoints = Math.Clamp(MaxMovementPoints, 0, 20),
        RandomLootChancePercent = double.IsFinite(RandomLootChancePercent) ? Math.Clamp(RandomLootChancePercent, 0, 100) : 10,
        CharactersPerAccount = Math.Clamp(CharactersPerAccount, 1, 20),
        StartingLevel = Math.Clamp(StartingLevel, 1, MostLevel),
        StartingKamas = Math.Clamp(StartingKamas, 0, 1_000_000_000),
        EventMonsterChance = Math.Clamp(EventMonsterChance, 0, 100),
        SimulatedPlayersMax = Math.Clamp(SimulatedPlayersMax, 1, 200),
        WelcomeMessage = (WelcomeMessage ?? "").Trim(),
    };
}
