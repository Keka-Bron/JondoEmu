using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

public static class PlayerCardHandler
{
    public const int MaxBackground = 999;

    public static Task ShowAsync(GameSession owner, PlayerCardRequest request, int uid)
    {
        if (request.CharacterId <= 0 || DatabaseManager.GetCharacterById(request.CharacterId) is not { } character)
            return Task.CompletedTask;
        var mask = PlayerCardPrivacy.Read(character.Id);
        if (!PlayerCardPrivacy.Allows(mask, owner.CharacterId, character.Id, PlayerCardTab.General))
            return owner.SendAsync(new PlayerCardResponse(new PlayerCardResponseCaseError(new(PlayerCardErrorReason.Unknown1))), uid);
        var target = SessionRegistry.FindByCharacter(character.Id);
        return owner.SendAsync(PlayerCardMessages.Card(character, target, PlayerCardPrivacy.Tabs(mask)), uid);
    }

    public static Task TabAsync(GameSession owner, PlayerCardTabRequest request, int uid)
    {
        if (request.CharacterId <= 0 || !PlayerCardPrivacy.Allows(PlayerCardPrivacy.Read(request.CharacterId),
                owner.CharacterId, request.CharacterId, request.Tab) || DatabaseManager.GetCharacterById(request.CharacterId) == null)
            return owner.SendAsync(new PlayerCardTabResponse(new PlayerCardTabResponseCaseError(new(PlayerCardTabErrorReason.Unknown1))), uid);
        PlayerCardTabSuccessCase content = request.Tab switch
        {
            PlayerCardTab.Equipment => new PlayerCardTabSuccessCaseEquipment(PlayerCardMessages.Gear(request.CharacterId)),
            PlayerCardTab.Ranking => new PlayerCardTabSuccessCaseRanking(PlayerCardMessages.Ranks(request.CharacterId)),
            _ => new PlayerCardTabSuccessCaseGeneral(PlayerCardMessages.General(request.CharacterId)),
        };
        return owner.SendAsync(new PlayerCardTabResponse(new PlayerCardTabResponseCaseSuccess(new(content))), uid);
    }

    internal static Task SetVisibilityAsync(GameSession owner, PlayerCardVisibilityRequest request)
    {
        if (owner.CharacterId <= 0 || request.Tabs.Any(tab => !Enum.IsDefined(tab))) return Task.CompletedTask;
        int mask = PlayerCardPrivacy.Mask(request.Tabs);
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        PlayerCardPrivacy.Save(db, owner.CharacterId, mask);
        var tabs = PlayerCardPrivacy.Tabs(mask);
        return owner.SendAsync(new PlayerCardVisibilityEvent(new PlayerCardVisibilityCaseSuccess(new(tabs))));
    }

    public static Task SetBackgroundAsync(GameSession owner, PlayerCardSetBackgroundRequest request)
    {
        if (request.BackgroundId is < 0 or > MaxBackground) return Task.CompletedTask;
        Wardrobe.SaveCardBackground(owner.CharacterId, request.BackgroundId);
        return owner.SendAsync(new PlayerCardBackgroundUpdateEvent(
            new PlayerCardBackgroundUpdateEventCaseSuccess(new(request.BackgroundId))));
    }
}
