using Avalonia.Controls;
using Jondo.Unity.Launcher.UI;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Unity.Server.UI;

/// <summary>The settings of Wakfu.</summary>
internal sealed class WakfuRulesView(Language language, GameSettings<WakfuRules> store, string[] only, Action again)
    : GameRulesView<WakfuRules>(language, store, only, again)
{
    private static readonly (WakfuCalendar, string)[] Dates =
        [.. Enum.GetValues<WakfuCalendar>().Select(held => (held, "Calendar." + held))];

    private protected override IEnumerable<(string Name, Func<Border> Card)> Build()
    {
        var r = Edited;
        yield return ("Rates", () => Card("Rates",
            Percent("Xp", r.ExperienceBonusPercent, v => Edited = Edited with { ExperienceBonusPercent = v }),
            Percent("JobXp", r.CraftExperienceBonusPercent, v => Edited = Edited with { CraftExperienceBonusPercent = v }),
            Percent("Drop", r.DropBonusPercent, v => Edited = Edited with { DropBonusPercent = v }),
            Percent("Kamas", r.KamasBonusPercent, v => Edited = Edited with { KamasBonusPercent = v }),
            Percent("Growth", r.GrowthBonusPercent, v => Edited = Edited with { GrowthBonusPercent = v }),
            CardHint("RatesHint"),
            Number("GatheringSpeed", "GatheringSpeedHint", r.GatheringSpeedPercent, WakfuRules.SlowestGathering, WakfuRules.FastestGathering, 10, "%", v => Edited = Edited with { GatheringSpeedPercent = (int)v }),
            Toggle("PlantsComeBack", "PlantsComeBackHint", r.PlantsComeBack, v => Edited = Edited with { PlantsComeBack = v }),
            Number("RareResources", "RareResourcesHint", r.RareResourcePercent, 0, 100, 1, "%", v => Edited = Edited with { RareResourcePercent = (int)v }),
            Number("RareFish", "RareFishHint", r.RareFishPercent, 0, 100, 1, "%", v => Edited = Edited with { RareFishPercent = (int)v })));
        yield return ("Characters", () => Card("Characters",
            Whole("CharacterSlots", "CharacterSlotsHint", r.CharactersPerAccount, 1, 20, 1, v => Edited = Edited with { CharactersPerAccount = (int)v }),
            Whole("HeroesTogether", "HeroesTogetherHint", r.HeroesTogether, 0, 5, 1, v => Edited = Edited with { HeroesTogether = (int)v }),
            Whole("ChestTabs", "ChestTabsHint", r.ChestTabs, 1, AccountChest.MostTabs, 1, v => Edited = Edited with { ChestTabs = (int)v }),
            Toggle("RegenerationPotion", "RegenerationPotionHint", r.RegenerationPotion, v => Edited = Edited with { RegenerationPotion = v }),
            Toggle("Hardcore", "HardcoreWakfuHint", r.Hardcore, v => Edited = Edited with { Hardcore = v })));
        yield return ("Start", () => Card("StartingBonuses",
            Whole("StartingLevel", null, r.StartingLevel, 1, WakfuRules.MostLevel, 1, v => Edited = Edited with { StartingLevel = (int)v }),
            Whole("StartingKamas", "StartingKamasWakfuHint", r.StartingKamas, 0, 1_000_000_000, 1000, v => Edited = Edited with { StartingKamas = v })));
        yield return ("Shop", () => Card("Shop",
            Toggle("WakfuShop", "WakfuShopHint", r.Shop, v => Edited = Edited with { Shop = v }),
            Toggle("AscensionSeed", "AscensionSeedHint", r.AscensionSeed, v => Edited = Edited with { AscensionSeed = v })));
        yield return ("Events", () => Card("EventsCard",
            Choice("Calendar", "CalendarHint", Dates, r.Calendar, v => Edited = Edited with { Calendar = v }),
            Toggle("EnvironmentalQuests", "EnvironmentalQuestsHint", r.EnvironmentalQuests, v => Edited = Edited with { EnvironmentalQuests = v }),
            Toggle("EasierCollaboration", "EasierCollaborationHint", r.EasierCollaboration, v => Edited = Edited with { EasierCollaboration = v }),
            Toggle("OgrestCalm", "OgrestCalmHint", r.OgrestCalm, v => Edited = Edited with { OgrestCalm = v })));
        yield return ("Bots", () => Bots("BotsWakfuHint", r.SimulatedPlayers, r.SimulatedPlayersMax,
            v => Edited = Edited with { SimulatedPlayers = v }, v => Edited = Edited with { SimulatedPlayersMax = v }, maximum: 10000,
            Toggle("BotsTrade", "BotsTradeHint", r.SimulatedTrade, v => Edited = Edited with { SimulatedTrade = v }),
            Toggle("BotsPolitics", "BotsPoliticsHint", r.SimulatedPolitics, v => Edited = Edited with { SimulatedPolitics = v }),
            Toggle("BotsPatrols", "BotsPatrolsHint", r.SimulatedPatrols, v => Edited = Edited with { SimulatedPatrols = v }),
            Toggle("BotsBattles", "BotsBattlesHint", r.SimulatedBattles, v => Edited = Edited with { SimulatedBattles = v })));
        yield return ("Welcome", () => Welcome(r.WelcomeMessage, v => Edited = Edited with { WelcomeMessage = v.Trim() }));
    }
}
