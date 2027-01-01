using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class TaxCollectorMessages
{
    internal static MapExtendedCoordinates Position(TaxCollectorStore.TaxCollector collector)
    {
        var map = MapManager.GetMapInfo(collector.MapId);
        return new(collector.MapId, map?.PosX ?? 0, collector.SubAreaId, map?.PosY ?? 0);
    }

    internal static ExchangeTaxCollectorGetEvent Collected(TaxCollectorStore.TaxCollector collector,
        AllianceStore.Alliance alliance, string userName, IEnumerable<(int ItemId, int Quantity)> items, int pods)
        // Caller placed the collector; User harvested it. CollectorName historically carries its UUID.
        => new(Position(collector), collector.OwnerName ?? "", collector.Uuid, userName ?? "",
            items.Select(item => new ObjectGidWithQuantity(item.ItemId, item.Quantity)).ToArray(), collector.OwnerId, pods,
            MonsterMessages.Look(TaxCollectorProtocol.LookString(alliance, TaxCollectorProtocol.MapBones), false));

    internal static TaxCollectorMovement Movement(TaxCollectorStore.Absence report, int x, int y)
        => new(report.WhoId, report.LastNameId, new(report.MapId, x, report.SubAreaId, y),
            report.FirstNameId, report.WhoName ?? "", (TaxCollectorMovementType)report.Kind);

    internal static TaxCollectorInformation Information(TaxCollectorStore.TaxCollector collector,
        AllianceStore.Alliance alliance, TaxCollectorState state, int x, int y, int pods, long worth,
        IEnumerable<HavenBagStore.StoredItem> equipment, IReadOnlyDictionary<int, int> spells,
        IEnumerable<(int Id, long Base, long Bonus)> sheet, Func<int, int> itemType, ItemEffectMessages effects)
        => new(collector.OwnerId,
            pods == 0 && worth == 0 ? [] : [new(new TaxCollectorComplementaryInformationCaseLootInformation(new(pods, worth)))],
            new(x, y), collector.FirstNameId,
            equipment.Select(item => Worn(item, itemType(item.Gid), effects)).ToArray(), collector.OwnerName ?? "",
            Spells(spells),
            collector.PlacedUtcS, state, collector.LastNameId, collector.SubAreaId, collector.Uuid,
            MonsterMessages.Look(TaxCollectorProtocol.LookString(alliance, TaxCollectorProtocol.MapBones), false),
            MapActorMessages.Alliance(alliance), collector.MapId, sheet.Select(Characteristic).ToArray());

    internal static ObjectItemInventory Worn(HavenBagStore.StoredItem item, int type, ItemEffectMessages effects)
        => new(TaxCollectorProtocol.SlotOfType.GetValueOrDefault(type), false,
            new(item.Gid, effects.Effects(Equipment.ParseEffects(item.Effects), itemId: item.Gid),
                Math.Max(1, item.Quantity), checked((int)item.Uid), []));

    internal static TaxCollectorOrderedSpell[] Spells(IReadOnlyDictionary<int, int> spells)
        => spells.Select(spell => new TaxCollectorOrderedSpell(spell.Value, spell.Key)).ToArray();

    internal static CharacterCharacteristic Characteristic((int Id, long Base, long Bonus) value)
        => new(value.Id, CharacteristicCatalogue.Default.KindOf(value.Id) switch
        {
            CharacteristicKind.Value => new CharacterCharacteristicCaseValue(new(checked(value.Base + value.Bonus))),
            CharacteristicKind.Usable => new CharacterCharacteristicCaseUsable(new(checked((int)value.Base), 0,
                checked((int)value.Bonus), 0, 0, 0, 0)),
            _ => new CharacterCharacteristicCaseDetailed(new(checked((int)value.Base), 0, 0, 0, checked((int)value.Bonus), 0)),
        });
}
