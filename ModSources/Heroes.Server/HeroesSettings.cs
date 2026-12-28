namespace Heroes.Server;

internal sealed record HeroesSettings
{
    public int MaxHeroes { get; init; } = 7;
    public bool ReloadMapOnSwitch { get; init; }
    public string Preset { get; init; } = "Custom";
    public bool RememberPreferences { get; init; }
    public bool RestoreTeam { get; init; }
    public bool AutoParty { get; init; } = true;
    public int ReconnectMinutes { get; init; } = 3;
    public int SwitchMinutes { get; init; } = 2;
    public bool AutoJoinFights { get; init; } = true;
    public bool AutoPassDefault { get; init; }
    public bool AllowAi { get; init; } = true;
    public bool HealAfterFight { get; init; }
    public bool SyncSoloFights { get; init; } = true;
    public bool SyncOtherFights { get; init; } = true;
    public bool RequireSameMap { get; init; }
    public bool SyncMissedFightQuests { get; init; } = true;
    public bool SyncMissedFightXp { get; init; } = true;
    public int XpPercent { get; init; } = 100;
    public bool SyncMissedFightKamas { get; init; } = true;
    public int KamasPercent { get; init; } = 100;
    public bool LinkRewardsToQuests { get; init; } = true;
    public bool RewardReserves { get; init; }
    public bool QuestSyncDefault { get; init; } = true;
    public bool SyncQuestActions { get; init; } = true;
    public bool SyncQuestStarts { get; init; } = true;
    public bool SyncNpcDialogue { get; init; } = true;
    public bool SyncInteractives { get; init; } = true;
    public bool SyncBooks { get; init; } = true;
    public bool SyncLocations { get; init; } = true;
    public bool SyncKeyQuests { get; init; } = true;
    public bool SyncParticipantQuests { get; init; } = true;
    public string QuestFinish { get; init; } = "Normal";
    public bool PoolQuestItems { get; init; } = true;
    public bool BlockIfShort { get; init; } = true;
    public bool CatchUpQuests { get; init; }
    public bool IgnorePrerequisites { get; init; }
    public string QuestWarnings { get; init; } = "All";
    public bool SyncFightAchievements { get; init; }
    public bool SyncDungeonAchievements { get; init; }
    public bool SyncChallenges { get; init; }
    public bool SyncExploration { get; init; } = true;
    public bool FollowMaps { get; init; } = true;
    public bool RecoverFollowers { get; init; }
    public bool FollowWalking { get; init; } = true;
    public bool VisibleHeroes { get; init; } = true;
    public int FollowDistance { get; init; } = 1;
    public bool SyncZaaps { get; init; } = true;
    public bool ShareDungeonKeys { get; init; } = true;
    public string KeyPriority { get; init; } = "Automatic";
    public bool SyncCheckpoints { get; init; }
    public bool SyncKeyring { get; init; }
    public string LootMode { get; init; } = "Selected";
    public bool SyncDrops { get; init; }
    public bool SyncQuestDrops { get; init; }
    public string DropFamilies { get; init; } = "All";
    public bool SyncJobXp { get; init; }
    public bool LeaderKamas { get; init; }
    public bool ShareResources { get; init; }
    public bool ShareConsumables { get; init; }
    public bool DistributeHarvest { get; init; }
    public bool DebugSync { get; init; }

    // Resolve a preset without overwriting the owner's saved Custom values.
    internal HeroesSettings Effective()
    {
        var baseline = new HeroesSettings
        {
            Preset = Preset, MaxHeroes = MaxHeroes, ReloadMapOnSwitch = ReloadMapOnSwitch,
            DebugSync = DebugSync
        };
        return Preset switch
        {
            "Original" => baseline with
            {
                SyncSoloFights = false, SyncOtherFights = false, SyncMissedFightQuests = false,
                SyncMissedFightXp = false, SyncMissedFightKamas = false
            },
            "Balanced" => baseline with
            {
                SyncMissedFightXp = false, SyncMissedFightKamas = false, RequireSameMap = true,
                SyncFightAchievements = true, SyncDungeonAchievements = true, SyncCheckpoints = true
            },
            "Full" => baseline with
            {
                SyncFightAchievements = true, SyncDungeonAchievements = true, SyncCheckpoints = true,
                SyncChallenges = true, SyncDrops = true, SyncQuestDrops = true, SyncJobXp = true,
                RememberPreferences = true, RestoreTeam = true, CatchUpQuests = true, BlockIfShort = false,
                ShareResources = true, ShareConsumables = true
            },
            _ => this with
            {
                XpPercent = Math.Clamp(XpPercent, 0, 100), KamasPercent = Math.Clamp(KamasPercent, 0, 100),
                ReconnectMinutes = Math.Clamp(ReconnectMinutes, 0, 60), SwitchMinutes = Math.Clamp(SwitchMinutes, 1, 60),
                FollowDistance = Math.Clamp(FollowDistance, 1, 8)
            }
        };
    }
}
