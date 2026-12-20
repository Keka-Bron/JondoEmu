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
        var target = SessionRegistry.FindByCharacter(character.Id);
        return owner.SendAsync(PlayerCardMessages.Card(character, target), uid);
    }

    public static Task TabAsync(GameSession owner, PlayerCardTabRequest request, int uid)
    {
        if (request.CharacterId <= 0) return Task.CompletedTask;
        PlayerCardTabSuccessCase content = request.Tab switch
        {
            PlayerCardTab.Equipment => new PlayerCardTabSuccessCaseEquipment(PlayerCardMessages.Gear(request.CharacterId)),
            PlayerCardTab.Ranking => new PlayerCardTabSuccessCaseRanking(PlayerCardMessages.Ranks(request.CharacterId)),
            _ => new PlayerCardTabSuccessCaseGeneral(PlayerCardMessages.General(request.CharacterId)),
        };
        return owner.SendAsync(new PlayerCardTabResponse(new PlayerCardTabResponseCaseSuccess(new(content))), uid);
    }

    public static Task SetBackgroundAsync(GameSession owner, PlayerCardSetBackgroundRequest request)
    {
        if (request.BackgroundId is < 0 or > MaxBackground) return Task.CompletedTask;
        Wardrobe.SaveCardBackground(owner.CharacterId, request.BackgroundId);
        return owner.SendAsync(new PlayerCardBackgroundUpdateEvent(
            new PlayerCardBackgroundUpdateEventCaseSuccess(new(request.BackgroundId))));
    }
}
