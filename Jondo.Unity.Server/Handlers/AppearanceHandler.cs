using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Outfit previews belong to the window's owner. Only explicit redraws reach the map.</summary>
internal static class AppearanceHandler
{
    internal static Task PreviewAsync(GameSession owner)
        => DatabaseManager.GetCharacterById(owner.CharacterId) is { } character
            ? owner.SendAsync(WardrobeMessages.LookChanged(owner, character)) : Task.CompletedTask;

    // Both targets currently show the live outfit. The preview precedes the draft event,
    // which has no request UID despite its name.
    internal static async Task DraftAsync(GameSession owner)
    {
        var character = DatabaseManager.GetCharacterById(owner.CharacterId);
        if (character == null) return;
        await owner.SendAsync(WardrobeMessages.LookChanged(owner, character));
        await owner.SendAsync(new OutfitDraftResponse(WardrobeMessages.Live.Draft(owner, character)));
    }

    internal static async Task FaceAsync(GameSession owner, OutfitEquipFaceRequest request, int uid)
    {
        int head = request.HeadId;
        var character = DatabaseManager.GetCharacterById(owner.CharacterId);
        bool taken = character != null
            && (HeadTable.OfferedFreely(head, character.Breed, character.Sex)
                || AppearanceUnlocks.Has(owner.AccountId, AppearanceUnlocks.Kind.Head, head)
                    && HeadTable.Fits(head, character.Breed, character.Sex))
            && DatabaseManager.SetCharacterHead(character.Id, head);
        if (taken) await PreviewAsync(owner);
        await owner.SendAsync(new OutfitEquipFaceResponse(taken), uid);
    }

    internal static async Task BodyAsync(GameSession owner, OutfitEquipBodyRequest request, int uid)
    {
        int body = request.BodyId;
        var character = DatabaseManager.GetCharacterById(owner.CharacterId);
        bool taken = character != null && (BodyTable.OfferedFreely(body, character.Breed, character.Sex)
            || AppearanceUnlocks.Has(owner.AccountId, AppearanceUnlocks.Kind.Body, body)
                && BodyTable.SkinFor(body, character.Breed, character.Sex) > 0);
        if (taken)
        {
            Wardrobe.SaveBody(owner.CharacterId, body);
            await PreviewAsync(owner);
        }
        await owner.SendAsync(new OutfitEquipBodyResponse(taken), uid);
    }

    internal static async Task IdleAsync(GameSession owner, OutfitEquipIdleRequest request, int uid)
    {
        int idle = request.IdleId;
        var character = DatabaseManager.GetCharacterById(owner.CharacterId);
        bool taken = character != null && (IdleTable.OfferedFreely(idle, character.Breed)
            || AppearanceUnlocks.Has(owner.AccountId, AppearanceUnlocks.Kind.Idle, idle)
                && IdleTable.Fits(idle, character.Breed));
        if (taken) Wardrobe.SaveIdle(owner.CharacterId, idle);
        await owner.SendAsync(new OutfitEquipIdleResponse(taken), uid);
        if (taken) await SlotLookHandler.RedrawAsync(owner);
    }

    // -1 inherits the breed's colour. The database stores up to six RGB slots.
    private static long[]? Palette(ColorPalette? palette)
        => palette?.Colors is { Count: > 0 and <= 6 } colors && colors.All(c => c is >= -1 and <= 0xFFFFFF)
            ? colors.Select(c => (long)c).ToArray() : null;

    internal static async Task ColorsAsync(GameSession owner, OutfitEquipColorsRequest request, int uid)
    {
        var colors = Palette(request.Colors);
        bool taken = colors != null && DatabaseManager.GetCharacterById(owner.CharacterId) != null;
        if (taken)
        {
            DatabaseManager.SaveCharacterColors(owner.CharacterId, CharacterColors.FromRgb(colors!));
            await PreviewAsync(owner);
        }
        await owner.SendAsync(new OutfitEquipColorsResponse(taken), uid);
    }

    // The client supplies a template, not an inventory UID. Keep the living item's
    // variant in the synthetic UID used by the wardrobe's look resolver.
    private static long VariantUid(int gid, int variant) => gid * 1000L + variant;

    internal static async Task WearAsync(GameSession owner, OutfitEquipObjectBestSlotRequest request, int uid)
    {
        int gid = request.Gid, variant = request.SkinId ?? 0;
        int slot = Cosmetics.SlotOf(gid, variant);
        if (gid == 0 || slot < 0 || !CosmeticCollection.Has(owner.AccountId, gid)) return;
        Wardrobe.Wear(owner.CharacterId, slot, VariantUid(gid, variant), gid);
        await PreviewAsync(owner);
        await owner.SendAsync(new OutfitEquipObjectBestSlotResponse(true, (ObjectSlot)slot), uid);
    }

    internal static async Task AssignAsync(GameSession owner, OutfitEquipObjectRequest request, int uid)
    {
        int gid = request.Gid ?? 0, slot = (int)request.Slot;
        if (gid == 0) Wardrobe.TakeOff(owner.CharacterId, slot);
        else
        {
            if (!CosmeticCollection.Has(owner.AccountId, gid)) return;
            Wardrobe.Wear(owner.CharacterId, slot, VariantUid(gid, 0), gid);
        }
        await PreviewAsync(owner);
        await owner.SendAsync(new OutfitEquipObjectResponse(true), uid);
    }

    internal static async Task ToggleAsync(GameSession owner, OutfitInvisibilityActivationRequest request, int uid)
    {
        Wardrobe.SetHidden(owner.CharacterId, (int)request.Slot, request.Hidden);
        await PreviewAsync(owner);
        await owner.SendAsync(new OutfitInvisibilityActivationResponse(true), uid);
    }

    internal static async Task AuraAsync(GameSession owner, OutfitEquipAuraRequest request, int uid)
    {
        int aura = request.EmoteId ?? Wardrobe.None;
        bool taken = aura == Wardrobe.None || Emotes.IsAura(aura) && owner.State.Emotes.Contains(aura);
        if (taken)
        {
            Wardrobe.SaveAura(owner.CharacterId, aura);
            await owner.SendAsync(InitialPresentationMessages.Aura(aura));
        }
        await owner.SendAsync(new OutfitEquipAuraResponse(taken), uid);
        if (taken) await SlotLookHandler.RedrawAsync(owner);
    }

    internal static async Task EquipAsync(GameSession owner, OutfitEquipRequest request, int uid)
    {
        var character = DatabaseManager.GetCharacterById(owner.CharacterId);
        if (character == null) return;
        string uuid = request.OutfitUuid;
        if (uuid.Length > 0 && uuid != Outfits.EquippedOf(character.Id))
        {
            if (!Outfits.Equip(character, uuid, gid => CosmeticCollection.Has(owner.AccountId, gid)))
            {
                await owner.SendAsync(new OutfitEquipResponse(false, null), uid);
                return;
            }
            owner.State.IsWardrobeDraftLoaded = false;
            await WardrobeHandler.AnnounceAsync(owner);
            await SlotLookHandler.RedrawAsync(owner);
            // Equipping swaps the live head and colours with the saved outfit.
            character = DatabaseManager.GetCharacterById(owner.CharacterId);
            if (character == null) return;
        }
        await owner.SendAsync(WardrobeMessages.LookChanged(owner, character));
        await owner.SendAsync(new OutfitEquipResponse(true, WardrobeMessages.Live.Draft(owner, character)), uid);
    }

    internal static Task CreateOutfitAsync(GameSession owner, OutfitCreateEmptyRequest request, int uid)
    {
        var character = DatabaseManager.GetCharacterById(owner.CharacterId);
        Outfits.Outfit? outfit = null;
        if (character != null)
        {
            // Snapshot the validated live head and garments, plus any unsaved title/ornament.
            var look = Outfits.Worn(character);
            if (owner.State.IsWardrobeDraftLoaded)
                look = look with { Title = owner.State.WardrobeDraftTitle, Ornament = owner.State.WardrobeDraftOrnament };
            if (Palette(request.Colors) is { } colors)
                look = look with { Colors = CharacterLookBuilder.CreationColors(character.Breed, character.Sex, colors) };
            outfit = Outfits.Create(character.Id, request.Name, request.PictogramId, look);
        }
        return AnswerNewOutfitAsync(owner, uid, character, outfit);
    }

    internal static Task DuplicateOutfitAsync(GameSession owner, OutfitDuplicateRequest request, int uid)
    {
        var character = DatabaseManager.GetCharacterById(owner.CharacterId);
        Outfits.Outfit? outfit = null;
        if (character != null && Outfits.Of(character.Id).FirstOrDefault(o => o.Uuid == request.OutfitUuid) is { } original)
            outfit = Outfits.Create(character.Id, request.Name, request.PictogramId, original.Kept ?? Outfits.Worn(character));
        return AnswerNewOutfitAsync(owner, uid, character, outfit);
    }

    private static Task AnswerNewOutfitAsync(GameSession owner, int uid, DbCharacter? character, Outfits.Outfit? outfit)
    {
        var created = character != null && outfit != null ? WardrobeMessages.Live.Outfit(owner, character, outfit) : null;
#if JONDO_MODERN_PROTOCOL
        return owner.SendAsync(new OutfitCreationResponse(created != null, created), uid);
#else
        return owner.SendAsync(new OutfitCreationResponse(created != null, created, created?.Uuid ?? ""), uid);
#endif
    }

    internal static Task UpdateOutfitAsync(GameSession owner, OutfitUpdateRequest request, int uid)
        => owner.SendAsync(new OutfitUpdateResponse(Outfits.Update(owner.CharacterId, request.OutfitUuid,
            request.Name, request.PictogramId, request.Favorite)), uid);

    internal static Task DeleteOutfitAsync(GameSession owner, OutfitRemoveRequest request, int uid)
        => owner.SendAsync(new OutfitRemoveResponse(Outfits.Delete(owner.CharacterId, request.OutfitUuid)), uid);
}
