using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

public static class WhoisHandler
{
    public const int YearOffset = 1370;

    public static async Task AskAsync(GameSession owner, WhoIsRequest request)
    {
        var character = SocialLookup.Character(request.Target);
        if (character == null) return;
        await owner.SendAsync(BuildDate(DateTime.Now));
        await owner.SendAsync(Build(character, request.Verbose));
    }

    public static DateEvent BuildDate(DateTime when) => new(when.Year - YearOffset, when.Month - 1, when.Day);

    private static WhoIsEvent Build(DbCharacter character, bool displayInChat)
    {
        var session = SessionRegistry.FindByCharacter(character.Id);
        var state = CharacterState.NotConnected;
        int area = 0;
        if (session is { IsInWorld: true })
        {
            state = session.State.IsInFight ? CharacterState.InFight : CharacterState.InRolePlay;
            int subArea = DatabaseManager.SubAreaOfMap(session.MapId);
            area = subArea > 0 ? Interactives.AreaOfSubArea(subArea) : 0;
        }

        var (nickname, tag) = HouseHandler.AccountTagOf(character.AccountId);
        GuildStore.Guild? guild = null;
        AllianceStore.Alliance? alliance = null;
        try { guild = GuildStore.GuildOf(character.Id); } catch (Exception) { /* no guild table */ }
        try { alliance = AllianceStore.AllianceOf(character.Id); } catch (Exception) { /* no alliance table */ }
        return new(nickname, area, state, tag, displayInChat, character.Id, character.ServerId, Hierarchy.RolePlayer,
            alliance == null ? null : MapActorMessages.Alliance(alliance),
            guild == null ? null : GuildStateMessages.Information(guild), -1, character.Name);
    }
}
