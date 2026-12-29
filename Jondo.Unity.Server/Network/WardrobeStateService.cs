using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal interface IWardrobeStateBackend
{
    TitlesAndOrnamentsEvent Owned();
    CosmeticInventoryLoadedEvent Cosmetics(long accountId);
    DbCharacter? Character(long characterId);
    IReadOnlyList<Outfits.Outfit> Outfits(long characterId);
    Task RefreshAsync(GameSession owner, DbCharacter character, bool includeMap);
    OutfitLookUpdatedEvent Look(GameSession owner, DbCharacter character);
}

internal sealed class WardrobeStateService(IWardrobeStateBackend backend, WardrobeMessages messages)
{
    internal static WardrobeStateService Live { get; } = new(new LiveBackend(), WardrobeMessages.Live);

    internal TitlesAndOrnamentsEvent OwnedFor(long characterId)
    {
        var owned = backend.Owned();
        if (EarnedWardrobe.Enabled) return EarnedWardrobe.Of(characterId).Filter(owned);
        if (!ServerSettings.Current.EarnKoliseoOrnaments) return owned;
        int earned = KoliseoLadder.SeasonOrnament(characterId);
        int title = KoliseoLadder.TitleFor(earned);
        return owned with
        {
            Titles = owned.Titles.Where(id => id == title || !KoliseoLadder.IsLeagueTitle(id)).ToArray(),
            Ornaments = owned.Ornaments.Where(id => id == earned || !KoliseoLadder.IsLeagueOrnament(id)).ToArray()
        };
    }

    internal async Task SendOwnedAsync(GameSession owner)
    {
        using var context = SessionContext.Push(owner);
        var owned = OwnedFor(owner.CharacterId);
        await owner.SendAsync(owned);
        await owner.SendAsync(backend.Cosmetics(owner.AccountId));
        var character = backend.Character(owner.CharacterId);
        if (character != null)
        {
            await owner.SendAsync(messages.Snapshot(owner, character, backend.Outfits(character.Id)));
            // The aura worn, right after the outfits as in the captures: the client's main aura.
            await owner.SendAsync(InitialPresentationMessages.Aura(Wardrobe.AuraOf(character.Id)));
        }
        await AnnounceAsync(owner);
        Console.WriteLine($"[Appearances] {owned.Titles.Count} titles and {owned.Ornaments.Count} ornaments offered.");
    }

    // Both an equipment change and removal of a worn cosmetic refresh the owner's selections.
    internal static async Task RefreshSelectionsAsync(GameSession owner)
    {
        await owner.SendAsync(InitialPresentationMessages.Aura(Wardrobe.AuraOf(owner.CharacterId)));
        await owner.SendAsync(new OrnamentSelectErrorEvent(TinselSelectError.Already));
        await owner.SendAsync(new TitleSelectionErrorEvent(TinselSelectError.Already));
    }

    internal async Task AnnounceAsync(GameSession owner)
    {
        using var context = SessionContext.Push(owner);
        // Indeterminate scalars are omitted under the wardrobe/after-selection policy.
        await owner.SendAsync(new TitleSelectedEvent());
        await owner.SendAsync(new OrnamentSelectedEvent());
        var character = backend.Character(owner.CharacterId);
        if (character == null) return;
        await backend.RefreshAsync(owner, character, includeMap: !owner.State.IsInFight);
        await owner.SendAsync(backend.Look(owner, character));
    }

    private sealed class LiveBackend : IWardrobeStateBackend
    {
        public TitlesAndOrnamentsEvent Owned() => WardrobeMessages.Owned(Titles.All, Titles.AllOrnaments);
        public CosmeticInventoryLoadedEvent Cosmetics(long accountId) => CosmeticCollectionMessages.Live.ForAccount(accountId);
        public DbCharacter? Character(long characterId) => DatabaseManager.GetCharacterById(characterId);
        public IReadOnlyList<Outfits.Outfit> Outfits(long characterId) => Managers.Outfits.Of(characterId);
        public Task RefreshAsync(GameSession owner, DbCharacter character, bool includeMap)
            => MapPresenceService.Live.RefreshAsync(owner, character, includeMap);
        public OutfitLookUpdatedEvent Look(GameSession owner, DbCharacter character) => WardrobeMessages.LookChanged(owner, character);
    }
}
