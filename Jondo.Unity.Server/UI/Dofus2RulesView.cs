using Avalonia.Controls;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Server.Dofus2;

namespace Jondo.Unity.Server.UI;

/// <summary>The settings of Dofus 2.07, the Flash client.</summary>
internal sealed class Dofus2RulesView(Language language, GameSettings<Dofus2Rules> store, string[] only, Action again)
    : GameRulesView<Dofus2Rules>(language, store, only, again)
{
    private static readonly (EventMode, string)[] Modes = [(EventMode.Auto, "ModeAuto"), (EventMode.On, "ModeOn"), (EventMode.Off, "ModeOff")];

    private protected override IEnumerable<(string Name, Func<Border> Card)> Build()
    {
        var r = Edited;
        yield return ("Rates", () => Card("Rates",
            Percent("Xp", r.ExperienceBonusPercent, v => Edited = Edited with { ExperienceBonusPercent = v }),
            Percent("JobXp", r.JobExperienceBonusPercent, v => Edited = Edited with { JobExperienceBonusPercent = v }),
            Percent("Drop", r.DropBonusPercent, v => Edited = Edited with { DropBonusPercent = v }),
            Percent("Kamas", r.KamasBonusPercent, v => Edited = Edited with { KamasBonusPercent = v }), CardHint("RatesHint")));
        yield return ("Loot", () =>
        {
            var chance = Number("Chance", "ChanceHint", (decimal)r.RandomLootChancePercent, 0, 100, 1, "%",
                v => Edited = Edited with { RandomLootChancePercent = (double)v }, 2);
            chance.IsEnabled = r.RandomLoot;
            return Card("Loot", Toggle("RandomLoot", "RandomLootHint", r.RandomLoot,
                v => { Edited = Edited with { RandomLoot = v }; chance.IsEnabled = v; }), chance);
        });
        yield return ("Characters", () => Card("Characters",
            Whole("CharacterSlots", "CharacterSlotsHint", r.CharactersPerAccount, 1, 20, 1, v => Edited = Edited with { CharactersPerAccount = (int)v }),
            Whole("MaxAp", null, r.MaxActionPoints, 0, 30, 1, v => Edited = Edited with { MaxActionPoints = (int)v }),
            Whole("MaxMp", "CapHint", r.MaxMovementPoints, 0, 20, 1, v => Edited = Edited with { MaxMovementPoints = (int)v }),
            Toggle("NoEnergy", "NoEnergyHint", r.NoEnergyLoss, v => Edited = Edited with { NoEnergyLoss = v }),
            Toggle("Hardcore", "HardcoreBlowsHint", r.Hardcore, v => Edited = Edited with { Hardcore = v }),
            Number("MonsterStrength", "MonsterStrengthHint", r.MonsterStrengthPercent, Dofus2Rules.LeastStrength, Dofus2Rules.MostStrength, 5, "%",
                v => Edited = Edited with { MonsterStrengthPercent = (int)v })));
        yield return ("Start", () => Card("StartingBonuses",
            Whole("StartingLevel", null, r.StartingLevel, 1, Dofus2Rules.MostLevel, 1, v => Edited = Edited with { StartingLevel = (int)v }),
            Whole("StartingKamas", "StartingKamasHint", r.StartingKamas, 0, 1_000_000_000, 1000, v => Edited = Edited with { StartingKamas = v })));
        yield return ("Events", () =>
        {
            var chance = Whole("EventChance", null, r.EventMonsterChance, 0, 100, 5, v => Edited = Edited with { EventMonsterChance = (int)v });
            chance.IsEnabled = r.EventMonsters;
            return Card("EventsCard",
                Choice("Event.kwismas", "Nowel207Hint", Modes, r.Nowel, v => Edited = Edited with { Nowel = v }),
                Choice("Event.vulkania", "Vulkania207Hint", Modes, r.Vulkania, v => Edited = Edited with { Vulkania = v }),
                Toggle("EventMonstersOut", "EventMonsters207Hint", r.EventMonsters, v => { Edited = Edited with { EventMonsters = v }; chance.IsEnabled = v; }), chance);
        });
        yield return ("Bots", () => Bots("Bots207Hint", r.SimulatedPlayers, r.SimulatedPlayersMax,
            v => Edited = Edited with { SimulatedPlayers = v }, v => Edited = Edited with { SimulatedPlayersMax = v }));
        yield return ("Welcome", () => Welcome(r.WelcomeMessage, v => Edited = Edited with { WelcomeMessage = v.Trim() }));
    }
}
