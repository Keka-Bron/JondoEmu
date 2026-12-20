using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;

namespace Jondo.Unity.Server.Network;

internal static class GuildDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession owner, GameRequest request, int uid)
    {
        if (request is not (GuildCreationValidRequest or GuildJoinAutomaticallyRequest or GuildInvitationAnswerRequest
            or GuildRecruitmentUpdateRequest or GuildActivityTierSelectRequest or GuildContributionRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(owner, request)) return true;

        using var context = SessionContext.Push(owner);
        switch (request)
        {
            case GuildCreationValidRequest create: await GuildHandler.CreateAsync(owner, create); break;
            case GuildJoinAutomaticallyRequest join: await GuildHandler.JoinDirectlyAsync(owner, join); break;
            case GuildInvitationAnswerRequest answer: await GuildHandler.AnswerInvitationAsync(owner, answer); break;
            case GuildRecruitmentUpdateRequest profile: await GuildHandler.SetProfileAsync(owner, profile); break;
            case GuildActivityTierSelectRequest tier: await GuildHandler.ChooseTierAsync(owner, tier, uid); break;
            case GuildContributionRequest contribution: await GuildHandler.ContributeAsync(owner, contribution); break;
        }
        return true;
    }
}
