using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.UI;

/// <summary>
/// The settings editor: the cards of <see cref="ServerSettings"/>, with Save and Save and restart.
/// It stands alone in <see cref="ServerSettingsWindow"/> and inside the dashboard's Settings page.
/// </summary>
internal sealed class ServerSettingsView : SettingsForm
{
    internal readonly ServerSettingsEditor Editor;
    private readonly ServerSettingsActions _actions;

    internal Action<ServerSettings> Write { get; set; } = settings =>
    {
        settings.Save();
        Console.WriteLine($"[Settings] Saved to {Paths.ServerSettingsFile}; they apply at the next start.");
    };

    /// <param name="saved">The settings as the file has them, which the editor starts from.</param>
    /// <param name="running">The settings the server runs with, to tell what waits for a restart.</param>
    /// <param name="leave">
    /// Called by Close, and after a restart is started: the window closes; the page throws the
    /// edits away and starts again from the file.
    /// </param>
    /// <param name="embedded">Inside the dashboard, whose page already has the title.</param>
    /// <param name="here">False for those of the other build, whose server is not this one: they are only saved.</param>
    /// <param name="latest">Reloads the saved file so a save preserves edits from the Mods page.</param>
    internal ServerSettingsView(Language language, ServerSettings saved, ServerSettings running, Action leave,
        bool embedded = false, Func<ServerSettings>? latest = null, bool here = true) : base(language)
    {
        Editor = new(saved, running);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        if (!embedded)
        {
            var header = new StackPanel { Margin = new Thickness(24, 20), Spacing = 8 };
            header.Children.Add(ServerTheme.Text(T("Caption").ToUpperInvariant(), 24, LauncherPalette.LightGold));
            header.Children.Add(Note("Subtitle"));
            layout.Children.Add(header);
        }
        var s = Editor.Edited;
        // The three bonuses nobody chose follow the mode (ServerSettings.WrittenExperienceBonus): the
        // setters below leave them unchosen while the number is the one already in force.
        void Epic(EpicSettings epic)
        {
            if (!s.EpicServer.Enabled) s.ForgetZeroBonuses();
            s.EpicServer = epic;
            Show("Xp", s.ExperienceBonusPercent);
            Show("JobXp", s.JobExperienceBonusPercent);
            Show("Drop", s.DropBonusPercent);
        }
        var rates = Card("Rates",
            Number("Xp", null, s.ExperienceBonusPercent, 0, 10000, 10, "%", v => { if (s.ExperienceBonusPercent != (int)v) s.ExperienceBonusPercent = (int)v; }),
            Number("JobXp", null, s.JobExperienceBonusPercent, 0, 10000, 10, "%", v => { if (s.JobExperienceBonusPercent != (int)v) s.JobExperienceBonusPercent = (int)v; }),
            Number("Drop", null, s.DropBonusPercent, 0, 10000, 10, "%", v => { if (s.DropBonusPercent != (int)v) s.DropBonusPercent = (int)v; }),
            Number("Kamas", null, s.KamasBonusPercent, 0, 10000, 10, "%", v => s.KamasBonusPercent = (int)v), CardHint("RatesHint"));
        var characters = Card("Characters",
            Number("MaxAp", null, s.MaxActionPoints, 0, 30, 1, "", v => s.MaxActionPoints = (int)v),
            Number("MaxMp", "CapHint", s.MaxMovementPoints, 0, 20, 1, "", v => s.MaxMovementPoints = (int)v),
            Toggle("NoEnergy", "NoEnergyHint", s.NoEnergyLoss, v => s.NoEnergyLoss = v),
            Toggle("Hardcore", "HardcoreHint", s.Hardcore, v => s.Hardcore = v),
            Toggle("KoliseoOrnaments", "KoliseoOrnamentsHint", s.EarnKoliseoOrnaments, v => s.EarnKoliseoOrnaments = v),
            Toggle("EarnedWardrobe", "EarnedWardrobeHint", s.EarnTitlesAndOrnaments, v => s.EarnTitlesAndOrnaments = v),
            Choice("AchievementRewards", null, [(true, "RewardsOncePerAccount"), (false, "RewardsEveryCharacter")],
                s.AchievementRewardsOncePerAccount, v => s.AchievementRewardsOncePerAccount = v), CardHint("AchievementRewardsHint"));
        var tactical = Toggle("EpicTactical", "EpicTacticalHint", s.EpicServer.TacticalFightDeath, v => Epic(s.EpicServer with { TacticalFightDeath = v }));
        var epicDeath = Toggle("EpicDeath", "EpicDeathHint", s.EpicServer.PermanentDeath,
            v => { Epic(s.EpicServer with { PermanentDeath = v }); tactical.IsEnabled = s.EpicServer.Enabled && v; });
        var catchUp = Number("EpicCatchUp", "EpicCatchUpHint", s.EpicServer.CatchUpMultiplier, 1, EpicSettings.MostCatchUp, 1, "x",
            v => Epic(s.EpicServer with { CatchUpMultiplier = (int)v }));
        var secondary = Toggle("EpicSecondary", "EpicSecondaryHint", s.EpicServer.SecondaryCharacterBonus, v => Epic(s.EpicServer with { SecondaryCharacterBonus = v }));
        void EpicState()
        {
            epicDeath.IsEnabled = catchUp.IsEnabled = secondary.IsEnabled = s.EpicServer.Enabled;
            tactical.IsEnabled = s.EpicServer.Enabled && s.EpicServer.PermanentDeath;
        }
        var epicCard = SwitchCard("Epic", "EpicHint", s.EpicServer.Enabled,
            v => { Epic(s.EpicServer with { Enabled = v }); EpicState(); }, epicDeath, tactical, catchUp, secondary);
        EpicState();
        var startingBonuses = Card("StartingBonuses",
            Number("StartingKamas", "StartingKamasHint", s.StartingKamas, 0, 1_000_000_000L, 1, "", v => s.StartingKamas = (long)v),
            Number("StartingScrollStats", "StartingScrollStatsHint", s.StartingScrollStats, 0, 10_000, 1, "", v => s.StartingScrollStats = (int)v),
            Toggle("StartingAdventurerSet", "StartingAdventurerSetHint", s.StartingAdventurerSet, v => s.StartingAdventurerSet = v));
        var conquests = Card("Conquests",
            Number("Weakened", "WeakenedHint", s.PrismWeakenedHours, 0, 168, 1, "h", v => s.PrismWeakenedHours = (int)v),
            Number("ConquestMax", "ConquestMaxHint", s.ConquestMaxMinutes, 20, 1440, 10, "min", v => s.ConquestMaxMinutes = (int)v),
            Number("Invulnerable", "InvulnerableHint", s.ConquestInvulnerabilityHours, 0, 168, 1, "h", v => s.ConquestInvulnerabilityHours = (int)v),
            Number("Protection", "ProtectionHint", s.PrismProtectionMinutes, 0, 1440, 10, "min", v => s.PrismProtectionMinutes = (int)v));
        var welcome = Line("WelcomeMessage", s.WelcomeMessage, "WelcomePlaceholder", v => s.WelcomeMessage = v);
        var welcomeCard = Card("Welcome", CardHint("WelcomeHint"), welcome);
        var koliseoBots = Number("KoliseoBots", null, s.KoliseoBotSeconds, 0, 600, 5, "s", v => s.KoliseoBotSeconds = (int)v);
        var botsMax = Number("BotsMax", "BotsMaxHint", s.SimulatedPlayersMax, 1, Bots.SimulatedPlayers.Most, 5, "", v => s.SimulatedPlayersMax = (int)v);
        var bots = Card("Bots", Toggle("BotsOn", "BotsOnHint", s.SimulatedPlayers, v => { s.SimulatedPlayers = v; botsMax.IsEnabled = v; }), botsMax, koliseoBots);
        botsMax.IsEnabled = s.SimulatedPlayers;
        var chance = Number("Chance", "ChanceHint", (decimal)Math.Clamp(double.IsFinite(s.RandomLootChancePercent) ? s.RandomLootChancePercent : 10, 0, 100),
            0, 100, 1, "%", v => s.RandomLootChancePercent = (double)v, 2);
        var rarities = Rarities();
        var levels = CardHint("LootLevels");
        void LootState(bool on) { chance.IsEnabled = on; rarities.IsEnabled = on; levels.IsEnabled = on; }
        var loot = Toggle("RandomLoot", "RandomLootHint", s.RandomLoot, v => { s.RandomLoot = v; LootState(v); });
        LootState(s.RandomLoot);
        var drawsAtWill = Toggle("LotteryUnlimited", null, s.HavenBagLotteryUnlimited, v => s.HavenBagLotteryUnlimited = v);
        var lottery = Toggle("Lottery", "LotteryHint", s.HavenBagLottery, v => { s.HavenBagLottery = v; drawsAtWill.IsEnabled = v; });
        drawsAtWill.IsEnabled = s.HavenBagLottery;
        var lootCard = Card("Loot", loot, chance, rarities, levels, lottery, drawsAtWill);
        var lobbyMax = Number("LobbyBotsMax", "LobbyBotsMaxHint", s.MaxLobbyBots, 1, 64, 1, "", v => s.MaxLobbyBots = (int)v);
        var raids = Card("Raids",
            Number("RaidMin", "RaidMinHint", s.RaidMinPlayers, 0, 16, 1, "", v => s.RaidMinPlayers = (int)v),
            Number("Matchmaking", "MatchmakingHint", s.MatchmakingGroupSize, 0, 4, 1, "", v => s.MatchmakingGroupSize = (int)v),
            Toggle("DisableDungeonPenalties", "DisableDungeonPenaltiesHint", s.DisableDungeonSearchPenalties,
                v => s.DisableDungeonSearchPenalties = v),
            Toggle("UnlimitedKeys", "UnlimitedKeysHint", s.UnlimitedDungeonKeys, v => s.UnlimitedDungeonKeys = v),
            Toggle("LobbyBotsOn", "LobbyBotsOnHint", s.EnableLobbyBots,
                v => { s.EnableLobbyBots = v; lobbyMax.IsEnabled = v; }),
            lobbyMax);
        lobbyMax.IsEnabled = s.EnableLobbyBots;
        var rotation = Line("OsatopiaRotationIds", string.Join(",", s.OsatopiaDailyRotation ?? []), "OsatopiaRotationPlaceholder",
            v => s.OsatopiaDailyRotation = Rotation(v));
        rotation.Width = 190;
        var world = Card("World",
            Toggle("TemporisVII", "TemporisVIIHint", s.EnableTemporisVII, v => s.EnableTemporisVII = v),
            Toggle("TemporisVIII", "TemporisVIIIHint", s.EnableTemporisVIII, v => s.EnableTemporisVIII = v),
            Row("OsatopiaRotation", "OsatopiaRotationHint", rotation),
            Number("CharacterSlots", "CharacterSlotsHint", s.CharacterSlots, 1, 20, 1, "", v => s.CharacterSlots = (int)v),
            Number("LinkedServer", "LinkedServerHint", s.LinkedClassicServerId, 0, 294, 1, "", v => s.LinkedClassicServerId = (int)v),
            Toggle("RuneThreshold", "RuneThresholdHint", s.EstimateNaturalRuneThreshold, v => s.EstimateNaturalRuneThreshold = v),
            Toggle("RequireZaap", "RequireZaapHint", s.RequireZaapDiscovery, v => s.RequireZaapDiscovery = v),
            Toggle("OpenWorld", "OpenWorldHint", s.OpenWorld, v => s.OpenWorld = v, out var openWorld));
        // «Open world» as this page was built or last saved: the Mods page has a row for it too.
        bool openWorldBase = s.OpenWorld;
        foreach (var card in new[] { rates, epicCard, lootCard, characters, conquests, raids, bots, welcomeCard, startingBonuses, world })
            Cards.Children.Add(card);
        var scroll = Scroll();
        Grid.SetRow(scroll, 1); layout.Children.Add(scroll);

        _actions = new ServerSettingsActions(language, Editor, settings =>
        {
            var current = (latest ?? ServerSettings.Load)();
            var next = settings.Copy();
            next.CopyModsFrom(current);
            next.FailOnServerModError = current.FailOnServerModError;
            next.WrittenServerId = current.WrittenServerId;
            next.WindowLanguage = current.WindowLanguage;
            // A value saved from the Mods page stays unless this page changed it; the switch then shows what was saved.
            if (settings.OpenWorld == openWorldBase) next.OpenWorld = current.OpenWorld;
            Write(next);
            openWorldBase = settings.OpenWorld = next.OpenWorld;
            openWorld.IsChecked = next.OpenWorld;
        }, leave,
            ValidNumbers, embedded, "Settings", here);
        Grid.SetRow(_actions, 2);
        layout.Children.Add(_actions);
        Content = layout;
        ServerSettingsActions.AttachShortcuts(this, () => _actions);
    }

    /// <summary>The alteration ids of the daily rotation, out of a comma separated line.</summary>
    internal static int[] Rotation(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(part => int.TryParse(part.Trim(), out int id) ? id : 0).Where(id => id is >= 29 and <= 34).ToArray();

    private Control Rarities()
    {
        var table = new StackPanel { Spacing = 6 };
        void Add(string key, double percent, uint color)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(ServerTheme.Text(T(key), 12, color));
            var value = ServerTheme.Text(percent.ToString("0.##", Culture) + " %", 12, color);
            Grid.SetColumn(value, 1); row.Children.Add(value); table.Children.Add(row);
        }
        Add("Consumables", 100 - RandomLoot.Odds.Sum(o => o.Percent), LauncherPalette.MutedGold);
        foreach (var (rarity, key, color) in new[]
        {
            (RandomLoot.Rarity.Equipment, "Equipment", LauncherPalette.CardText),
            (RandomLoot.Rarity.Cosmetic, "Cosmetics", 0xFF78BEFFu),
            (RandomLoot.Rarity.Creature, "Creatures", LauncherPalette.OnlineGreen),
            (RandomLoot.Rarity.Dofus, "Dofus", LauncherPalette.LightGold),
            (RandomLoot.Rarity.Legendary, "Legendary", 0xFFFF8C3Au),
            (RandomLoot.Rarity.Perfect, "Perfect", LauncherPalette.PurpleBorder),
        }) Add(key, RandomLoot.Odds.First(o => o.Rarity == rarity).Percent, color);
        return table;
    }

    private protected override void Changed() => _actions?.Refresh();
}
