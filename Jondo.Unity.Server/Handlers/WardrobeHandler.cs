using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

public static class WardrobeHandler
{
    private static void EnsureDraft(SessionState state)
    {
        if (state.IsWardrobeDraftLoaded) return;
        (state.WardrobeDraftTitle, state.WardrobeDraftOrnament) = Wardrobe.Of(state.CharacterId);
        state.IsWardrobeDraftLoaded = true;
    }

    // An absent choice clears the draft slot. Neither choice is public until Save.
    internal static Task ChooseTitleAsync(GameSession owner, OutfitEquipTitleRequest request, int uid)
    {
        EnsureDraft(owner.State);
        int title = request.TitleId ?? Wardrobe.None;
        if (!Titles.HasTitle(title)) return Task.CompletedTask;
        if (!KoliseoLadder.CanWearTitle(owner.CharacterId, title))
            return owner.SendAsync(new OutfitEquipTitleResponse(false), uid);
        owner.State.WardrobeDraftTitle = title;
        return owner.SendAsync(new OutfitEquipTitleResponse(true), uid);
    }

    internal static Task ChooseOrnamentAsync(GameSession owner, OutfitEquipOrnamentRequest request, int uid)
    {
        EnsureDraft(owner.State);
        int ornament = request.OrnamentId ?? Wardrobe.None;
        if (!Titles.HasOrnament(ornament)) return Task.CompletedTask;
        if (!KoliseoLadder.CanWear(owner.CharacterId, ornament))
            return owner.SendAsync(new OutfitEquipOrnamentResponse(false), uid);
        owner.State.WardrobeDraftOrnament = ornament;
        return owner.SendAsync(new OutfitEquipOrnamentResponse(true), uid);
    }

    internal static async Task SaveAsync(GameSession owner, int uid)
    {
        EnsureDraft(owner.State);
        if (!KoliseoLadder.CanWearTitle(owner.CharacterId, owner.State.WardrobeDraftTitle)
            || !KoliseoLadder.CanWear(owner.CharacterId, owner.State.WardrobeDraftOrnament))
        {
            owner.State.IsWardrobeDraftLoaded = false;
            await owner.SendAsync(new OutfitSaveResponse(false), uid);
            return;
        }
        Wardrobe.SaveTitle(owner.CharacterId, owner.State.WardrobeDraftTitle);
        Wardrobe.SaveOrnament(owner.CharacterId, owner.State.WardrobeDraftOrnament);
        await AnnounceAsync(owner);
        await owner.SendAsync(new OutfitSaveResponse(true), uid);
    }

    public static Task AnnounceAsync(GameSession owner) => WardrobeStateService.Live.AnnounceAsync(owner);
    public static Task SendOwnedAsync(GameSession owner) => WardrobeStateService.Live.SendOwnedAsync(owner);

    /// <summary>The size a story gives the character until he leaves the map, shown to him and to his neighbours.</summary>
    public static async Task ShowSizeAsync(GameSession session, int percent)
    {
        CharacterSize.SetOnMap(session.CharacterId, percent, session.MapId);
        var character = DatabaseManager.GetCharacterById(session.CharacterId);
        if (character == null) return;
        await MapPresenceService.Live.RefreshAsync(session, character, includeMap: false);
        await session.SendAsync(WardrobeMessages.LookChanged(session, character));
    }
}
