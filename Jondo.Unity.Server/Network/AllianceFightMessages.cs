using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class AllianceFightMessages
{
    // The attacks tab expects the look case, even for monsters. Their breed markers
    // select the name parser: two base-36 IDs for a collector, a monster ID for a prism.
    internal static Character Collector(TaxCollectorStore.TaxCollector tc, AllianceStore.Alliance alliance)
        => Fighter(tc.ContextId, TaxCollectorProtocol.NameIds(tc.FirstNameId, tc.LastNameId),
            TaxCollectorProtocol.LevelOf(TaxCollectorProtocol.Monster), TaxCollectorProtocol.FighterListMarker,
            MonsterMessages.Look(TaxCollectorProtocol.LookString(alliance, TaxCollectorProtocol.MapBones), false));

    internal static Character Prism(PrismStore.Prism prism, AllianceStore.Alliance alliance)
        => Fighter(prism.ContextId, PrismProtocol.Monster.ToString(), TaxCollectorProtocol.LevelOf(PrismProtocol.Monster),
            TaxCollectorProtocol.PrismListMarker, MonsterMessages.Look(PrismProtocol.LookString(alliance), false));

    internal static Character Player(long id)
    {
        var character = DatabaseManager.GetCharacterById(id);
        return character == null ? Fighter(id, "", 1, 0, new([], 0, 0, [], [], []))
            : Fighter(id, character.Name, character.Level, character.Breed,
                CharacterLookBuilder.SemanticLook(SessionRegistry.PlayerOrCompanion(id), character));
    }

    internal static Character Fighter(long id, string name, int level, int breed, EntityLook look)
        => new(id, new CharacterComplementCaseCharacterBasicInformation(new(name, level,
            new CharacterBasicInformationComplementCaseCharacterLook(new(look, breed, "", "", new CharacterLookComplementCaseNone())))));
}
