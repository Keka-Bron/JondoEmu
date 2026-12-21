using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using StoredOutfit = Jondo.Unity.Server.Managers.Outfits.Outfit;

namespace Jondo.Unity.Server.Network;

internal interface IWardrobeMessagesBackend
{
    Outfits.Look Worn(DbCharacter character);
    IReadOnlyList<long> Colors(DbCharacter character, Outfits.Look look);
    EntityLook Look(GameSession owner, DbCharacter character, Outfits.Look look, bool kept);
}

/// <summary>Detached outfits from live or saved appearance state, never from serialized packets.</summary>
internal sealed class WardrobeMessages(IWardrobeMessagesBackend backend)
{
    internal static WardrobeMessages Live { get; } = new(new LiveBackend());

    internal OutfitsLoadedEvent Snapshot(GameSession owner, DbCharacter character, IEnumerable<StoredOutfit> outfits)
    {
        var entries = outfits.Select(outfit => Outfit(owner, character, outfit)).ToArray();
        return new(entries, entries.FirstOrDefault());
    }

    internal Outfit Outfit(GameSession owner, DbCharacter character, StoredOutfit outfit, string? uuid = null)
    {
        var look = outfit.Kept ?? backend.Worn(character);
        var colors = backend.Colors(character, look).Select(value => checked((int)value)).ToArray();
        // Tag 11 is the reviewed head ID, not the server's outfit sorting number.
        // See docs/populated-unmapped-fields.md#wardrobe-construction-policy.
        return new(colors.Length > 0 ? new(colors) : null, false,
            outfit.Created.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ"),
            look.Body > 0 ? look.Body : BodyTable.BaseOf(character.Breed, character.Sex), outfit.Favorite,
            uuid ?? outfit.Uuid, look.Idle > 0 ? look.Idle : IdleTable.Plain,
            Optional(look.Aura), Optional(look.Title), look.Head > 0 ? look.Head : character.HeadId,
            Copy(backend.Look(owner, character, look, outfit.Kept != null)), outfit.Name,
            look.Garments.Where(worn => worn.Hidden).Select(worn => (ObjectSlot)worn.Slot).ToArray(),
            outfit.Icon, Optional(look.Ornament), look.Garments.Where(worn => worn.Gid != 0)
                .ToDictionary(worn => worn.Slot, worn => new SkinOutfit(null, worn.Gid)));
    }

    internal static TitlesAndOrnamentsEvent Owned(IEnumerable<long> titles, IEnumerable<long> ornaments)
        => new(titles.Select(id => checked((int)id)).ToArray(), ornaments.Select(id => checked((int)id)).ToArray());

    internal static OutfitLookUpdatedEvent LookChanged(GameSession? owner, DbCharacter character)
        => new(AppearanceIds.Look(character.Id), CharacterLookBuilder.Build(owner, character, CharacterLookPurpose.AppearancePreview));

    private static int? Optional(int value) => value == 0 ? null : value;

    private static EntityLook Copy(EntityLook look) => new(look.Colors.ToArray(), look.LookType, look.Bones,
        look.Scales.ToArray(), look.Skins.ToArray(), look.SubEntities.Select(child =>
            child with { SubEntityLook = Copy(child.SubEntityLook) }).ToArray());

    /// <summary>Equip and draft share the live outfit under a separate, stable preview UUID.</summary>
    internal Outfit Draft(GameSession owner, DbCharacter character)
        => Outfit(owner, character, Outfits.Of(character.Id)[0] with { Kept = null }, AppearanceIds.Draft(character.Id));

    private sealed class LiveBackend : IWardrobeMessagesBackend
    {
        public Outfits.Look Worn(DbCharacter character) => Outfits.Worn(character);
        public IReadOnlyList<long> Colors(DbCharacter character, Outfits.Look look)
            => CharacterLookBuilder.PlainColors(character.Breed, character.Sex, look.Colors);
        public EntityLook Look(GameSession owner, DbCharacter character, Outfits.Look look, bool kept)
            => kept ? CharacterLookBuilder.SemanticOutfitLook(owner, character, look.Head > 0 ? look.Head : character.HeadId,
                look.Body, look.Colors, look.Garments) : CharacterLookBuilder.Build(owner, character, CharacterLookPurpose.AppearancePreview);
    }
}
