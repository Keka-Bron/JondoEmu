namespace Jondo.Unity.Protocol.Game;

public enum TaxCollectorErrorReason
{
    TaxCollectorErrorUnknown, TaxCollectorNotFound, TaxCollectorNotOwned, TaxCollectorNoRights,
    TaxCollectorMaxReached, TaxCollectorAlreadyOne, TaxCollectorCantHireYet, TaxCollectorCantHireHere,
    TaxCollectorNotEnoughKamas
}
public sealed record TaxCollectorErrorEvent(TaxCollectorErrorReason Reason) : GameEvent;
public sealed record TaxCollectorAddedEvent(TaxCollectorInformation? TaxCollector) : GameEvent;
public sealed record TaxCollectorRemovedEvent(string TaxCollectorUid) : GameEvent;
public sealed record TaxCollectorHarvestedEvent(string TaxCollectorUid, long HarvesterId, string HarvesterName) : GameEvent;
public sealed record TaxCollectorDialogQuestionEvent(
    int LootedPods, int MaxPods, AllianceInformation? AllianceInformation, int TaxCollectorsCount,
    int Prospecting, int? PossibleAttack, long LootedItemsValue) : GameEvent;
public sealed record ObjectGidWithQuantity(int ObjectGid, int Quantity);
public sealed record ExchangeTaxCollectorGetEvent(
    MapExtendedCoordinates? Coordinates, string CallerName, string CollectorName, string UserName,
    IReadOnlyList<ObjectGidWithQuantity> Objects, long CallerId, int Pods, EntityLook? Look) : GameEvent;

public sealed record TaxCollectorUpdatesListenStartRequest(string TaxCollectorUid) : GameRequest;
public sealed record TaxCollectorUpdatesListeningConfirmationEvent(TaxCollectorInformation? Information) : GameEvent;
public sealed record ExchangeTaxCollectorEquipmentRequest(string TaxCollectorUid) : GameRequest;
public sealed record ExchangeTaxCollectorEquipmentStartedEvent(TaxCollectorInformation? TaxCollectorInformation) : GameEvent;
public sealed record TaxCollectorEquipmentUpdateEvent(string TaxCollectorUid, bool Added,
    ObjectItemInventory? Object, IReadOnlyList<CharacterCharacteristic> Characteristics) : GameEvent;
public sealed record TaxCollectorOrderedSpellAddRequest(
    string TaxCollectorUid, TaxCollectorOrderedSpell? AddedSpell) : GameRequest;
public sealed record TaxCollectorOrderedSpellRemoveRequest(string TaxCollectorUid, int SlotId) : GameRequest;
public sealed record TaxCollectorOrderedSpellMoveRequest(string TaxCollectorUid, int FromSlotId, int ToSlotId) : GameRequest;
public sealed record TaxCollectorOrderedSpellUpdatedEvent(
    string TaxCollectorUid, IReadOnlyList<TaxCollectorOrderedSpell> Spells) : GameEvent;

public sealed record TaxCollectorPresetsUpdatesListenStartRequest() : GameRequest;
public sealed record TaxCollectorPresetsUpdatesListenStopRequest() : GameRequest;
public sealed record TaxCollectorPreset(IReadOnlyList<CharacterCharacteristic> Characteristics,
    IReadOnlyList<TaxCollectorOrderedSpell> Spells, string PresetUid);
public sealed record TaxCollectorPresetsEvent(IReadOnlyList<TaxCollectorPreset> Presets) : GameEvent;
public sealed record TaxCollectorPresetSpellAddRequest(string PresetUid, TaxCollectorOrderedSpell? Spell) : GameRequest;
public sealed record TaxCollectorPresetSpellRemoveRequest(string PresetUid, int SlotId) : GameRequest;
public sealed record TaxCollectorPresetSpellMoveRequest(string PresetUid, int FromSlotId, int ToSlotId) : GameRequest;
public sealed record TaxCollectorPresetSpellUpdatedEvent(
    string PresetUid, IReadOnlyList<TaxCollectorOrderedSpell> Spells) : GameEvent;
