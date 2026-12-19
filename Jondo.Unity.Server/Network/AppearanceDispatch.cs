using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;

namespace Jondo.Unity.Server.Network;

internal static class AppearanceDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession owner, GameRequest request, int uid)
    {
        if (request is not (OutfitRefreshLookRequest or OutfitEquipRequest or OutfitCreateEmptyRequest
            or OutfitDuplicateRequest or OutfitUpdateRequest or OutfitRemoveRequest or OutfitEquipObjectBestSlotRequest
            or OutfitEquipObjectRequest or OutfitInvisibilityActivationRequest or OutfitEquipAuraRequest
            or OutfitEquipColorsRequest or OutfitEquipIdleRequest or OutfitEquipBodyRequest or OutfitEquipFaceRequest
            or OutfitDraftRequest or OutfitEquipTitleRequest or OutfitEquipOrnamentRequest or OutfitSaveRequest
            or CosmeticInventoryAddObjectsRequest or CosmeticInventoryPopObjectsRequest or MimicryRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(owner, request)) return true;

        // Equipment and the look resolver still read the ambient character.
        using var actor = SessionContext.Push(owner);
        switch (request)
        {
            case OutfitRefreshLookRequest: await AppearanceHandler.PreviewAsync(owner); break;
            case OutfitEquipRequest equip: await AppearanceHandler.EquipAsync(owner, equip, uid); break;
            case OutfitCreateEmptyRequest create: await AppearanceHandler.CreateOutfitAsync(owner, create, uid); break;
            case OutfitDuplicateRequest copy: await AppearanceHandler.DuplicateOutfitAsync(owner, copy, uid); break;
            case OutfitUpdateRequest update: await AppearanceHandler.UpdateOutfitAsync(owner, update, uid); break;
            case OutfitRemoveRequest remove: await AppearanceHandler.DeleteOutfitAsync(owner, remove, uid); break;
            case OutfitEquipObjectBestSlotRequest wear: await AppearanceHandler.WearAsync(owner, wear, uid); break;
            case OutfitEquipObjectRequest assign: await AppearanceHandler.AssignAsync(owner, assign, uid); break;
            case OutfitInvisibilityActivationRequest hide: await AppearanceHandler.ToggleAsync(owner, hide, uid); break;
            case OutfitEquipAuraRequest aura: await AppearanceHandler.AuraAsync(owner, aura, uid); break;
            case OutfitEquipColorsRequest colors: await AppearanceHandler.ColorsAsync(owner, colors, uid); break;
            case OutfitEquipIdleRequest idle: await AppearanceHandler.IdleAsync(owner, idle, uid); break;
            case OutfitEquipBodyRequest body: await AppearanceHandler.BodyAsync(owner, body, uid); break;
            case OutfitEquipFaceRequest face: await AppearanceHandler.FaceAsync(owner, face, uid); break;
            case OutfitDraftRequest: await AppearanceHandler.DraftAsync(owner); break;
            case OutfitEquipTitleRequest title: await WardrobeHandler.ChooseTitleAsync(owner, title, uid); break;
            case OutfitEquipOrnamentRequest ornament: await WardrobeHandler.ChooseOrnamentAsync(owner, ornament, uid); break;
            case OutfitSaveRequest: await WardrobeHandler.SaveAsync(owner, uid); break;
            case CosmeticInventoryAddObjectsRequest add: await CosmeticCollectionHandler.AddAsync(owner, add); break;
            case CosmeticInventoryPopObjectsRequest pop: await CosmeticCollectionHandler.RemoveAsync(owner, pop); break;
            case MimicryRequest mimic: await MimicryHandler.CreateAsync(owner, mimic); break;
        }
        return true;
    }
}
