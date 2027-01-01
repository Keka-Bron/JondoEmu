using System.Globalization;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Raid = Jondo.Unity.Server.Managers.GuildRaidBoard.Raid;
using Messages = Jondo.Unity.Server.Network.RaidEntryMessages;

namespace Jondo.Unity.Server.Handlers;

public static class GuildRaidHandler
{
    private static long CharacterIdOf(string key)
        => long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out long id) ? id : 0;

    // Board updates reach guild members and guests, including a player just removed.
    private static IEnumerable<GameSession> Watchers(Raid raid, long? removed = null)
    {
        var ids = GuildStore.Members(raid.GuildId).Select(m => m.CharacterId).ToHashSet();
        foreach (var p in raid.Participants) ids.Add(p.CharacterId);
        if (removed.HasValue) ids.Add(removed.Value);
        return ids.Select(SessionRegistry.FindByCharacter).OfType<GameSession>().ToArray();
    }

    internal static async Task TellUpdatedAsync(Raid raid, long? removed = null)
    {
        var update = Messages.Updated(raid);
        foreach (var session in Watchers(raid, removed))
        {
            await session.SendAsync(update);
            if (session.CharacterId == removed && session.State.ListeningPlayerRaids)
                await session.SendAsync(new PlayerRaidClearedEvent());
        }
    }

    private static Task TellJoinedAsync(GameSession owner, Raid raid)
        => owner.State.ListeningPlayerRaids && raid.State == GuildRaidBoard.State.Constitution
            ? owner.SendAsync(new PlayerRaidUpdatedEvent(Messages.Current(raid))) : Task.CompletedTask;

    internal static async Task ShowAsync(GameSession owner, int uid)
    {
        await owner.SendAsync(Messages.Board(GuildRaidBoard.VisibleTo(owner.CharacterId)), uid);
        var mine = GuildRaidBoard.OfParticipant(owner.CharacterId);
        if (mine?.Captain?.CharacterId == owner.CharacterId) await AutoStartAsync(mine);
    }

    internal static async Task PurchaseAsync(GameSession owner, RaidPurchaseRequest request, int uid)
    {
        var (result, raid) = GuildRaidBoard.Purchase(owner.CharacterId, request.RaidId, request.GroupId ?? 0);
        await owner.SendAsync(new RaidPurchaseResponse((RaidPurchaseResult)result), uid);
        if (raid == null) return;

        var bought = new RaidPurchasedEvent(Messages.Constitution(raid), raid.Uuid);
        foreach (var session in Watchers(raid)) await session.SendAsync(bought);
        if (GuildStore.GuildOf(owner.CharacterId) is { } guild)
            await owner.SendAsync(new GuildKamasUpdatedEvent(guild.GuildKamas));
        await TellJoinedAsync(owner, raid);
        await AutoStartAsync(raid);
    }

    internal static async Task JoinAsync(GameSession owner, RaidJoinRequest request, int uid)
    {
        var result = GuildRaidBoard.Join(owner.CharacterId, request.RaidUuid, request.GroupId ?? 0);
        await owner.SendAsync(new RaidJoinResponse((RaidJoinResult)result), uid);
        if (result != GuildRaidBoard.JoinResult.Done) return;
        var raid = GuildRaidBoard.Find(request.RaidUuid);
        await TellUpdatedAsync(raid);
        await TellJoinedAsync(owner, raid);
        await AutoStartAsync(raid);
    }

    internal static async Task LeaveAsync(GameSession owner, int uid)
    {
        var (result, raid) = GuildRaidBoard.Leave(owner.CharacterId);
        await owner.SendAsync(new RaidLeaveResponse((RaidLeaveResult)result), uid);
        if (result == GuildRaidBoard.LeaveResult.Done) await TellUpdatedAsync(raid, owner.CharacterId);
    }

    internal static async Task UpdateCaptainAsync(GameSession owner, RaidUpdateCaptainRequest request, int uid)
    {
        var result = GuildRaidBoard.UpdateCaptain(owner.CharacterId, request.RaidUuid, CharacterIdOf(request.CaptainKey));
        await owner.SendAsync(new RaidUpdateCaptainResponse((RaidUpdateCaptainResult)result), uid);
        if (result == GuildRaidBoard.CaptainResult.Done) await TellUpdatedAsync(GuildRaidBoard.Find(request.RaidUuid));
    }

    internal static async Task UpdateDescriptionAsync(GameSession owner, RaidUpdateDescriptionRequest request)
    {
        if (GuildRaidBoard.UpdateNote(owner.CharacterId, request.RaidUuid, request.Description))
            await TellUpdatedAsync(GuildRaidBoard.Find(request.RaidUuid));
    }

    internal static async Task RemoveParticipantAsync(GameSession owner, RaidRemoveParticipantRequest request, int uid)
    {
        long target = CharacterIdOf(request.ParticipantKey);
        var result = GuildRaidBoard.RemoveParticipant(owner.CharacterId, request.RaidUuid, target, request.Block);
        await owner.SendAsync(new RaidRemoveParticipantResponse((RaidRemoveParticipantResult)result), uid);
        if (result == GuildRaidBoard.RemoveResult.Done) await TellUpdatedAsync(GuildRaidBoard.Find(request.RaidUuid), target);
    }

    internal static async Task UnblockAsync(GameSession owner, RaidUnblockRequest request)
    {
        long target = CharacterIdOf(request.ParticipantKey);
        if (target > 0 && GuildRaidBoard.Unblock(owner.CharacterId, request.RaidUuid, target))
            await TellUpdatedAsync(GuildRaidBoard.Find(request.RaidUuid));
    }

    internal static async Task MoveGroupAsync(GameSession owner, RaidMoveGroupRequest request)
    {
        if (GuildRaidBoard.MoveGroup(owner.CharacterId, request.GroupId))
            await TellUpdatedAsync(GuildRaidBoard.OfParticipant(owner.CharacterId));
    }

    // With a lowered server minimum the client's start button stays disabled. The
    // server prompts everybody, including the captain, for this automatic start.
    private static async Task AutoStartAsync(Raid raid)
    {
        if (GuildRaidBoard.AutoStart(raid, DateTimeOffset.UtcNow))
            await PromptAsync(raid, GuildRaidBoard.NotAccepted(raid));
    }

    internal static async Task StartAsync(GameSession owner, int uid)
    {
        var (error, raid, offline) = GuildRaidBoard.Start(owner.CharacterId, DateTimeOffset.UtcNow);
        await owner.SendAsync(Messages.Start(error, offline), uid);
        if (error != GuildRaidBoard.StartError.Done || offline != null || raid?.State != GuildRaidBoard.State.Starting) return;

        var pending = GuildRaidBoard.NotAccepted(raid);
        if (pending.Count > 0) await PromptAsync(raid, pending);
        else if (GuildRaidBoard.Answer(owner.CharacterId, true).Outcome == GuildRaidBoard.StartOutcome.Everyone)
            await LaunchAsync(raid);
    }

    private static async Task PromptAsync(Raid raid, IEnumerable<long> pending)
    {
        var deadline = raid.StartDeadline;
        var prompt = Messages.Prompt(raid);
        await TellUpdatedAsync(raid);
        foreach (long id in pending)
            if (SessionRegistry.FindByCharacter(id) is { } session) await session.SendAsync(prompt);
        _ = WatchDeadlineAsync(raid, deadline);
    }

    private static async Task WatchDeadlineAsync(Raid raid, DateTimeOffset deadline)
    {
        try
        {
            var wait = deadline - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            if (GuildRaidBoard.ExpireStart(raid, deadline) is not { } missing) return;
            await TellParticipantsAsync(raid, Messages.TimedOut(missing));
            await TellUpdatedAsync(raid);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Raids] The start of {raid.Uuid} could not be called off: {ex.Message}");
        }
    }

    private static async Task TellParticipantsAsync(Raid raid, GameEvent message)
    {
        foreach (var p in raid.Participants.ToArray())
            if (SessionRegistry.FindByCharacter(p.CharacterId) is { } session) await session.SendAsync(message);
    }

    internal static async Task AnswerAsync(GameSession owner, RaidStartAnswerRequest request, int uid)
    {
        if (request.Accepted && owner.State.IsInFight)
        {
            await owner.SendAsync(new RaidStartAnswerResponse(RaidStartAnswerResult.OccupiedCannotAccept), uid);
            return;
        }
        var (outcome, raid) = GuildRaidBoard.Answer(owner.CharacterId, request.Accepted);
        // Both answers close the popup; the cancellation event carries the refusal.
        await owner.SendAsync(new RaidStartAnswerResponse(RaidStartAnswerResult.Accepted), uid);
        switch (outcome)
        {
            case GuildRaidBoard.StartOutcome.Refused:
                await TellParticipantsAsync(raid, Messages.Refused(owner.CharacterId));
                await TellUpdatedAsync(raid);
                break;
            case GuildRaidBoard.StartOutcome.Waiting: await TellUpdatedAsync(raid); break;
            case GuildRaidBoard.StartOutcome.Everyone: await LaunchAsync(raid); break;
        }
    }

    private static async Task LaunchAsync(Raid raid)
    {
        var running = await GuildRaidManager.LaunchAsync(raid);
        // The tracking panel won't open if the board already watches this UUID.
        await TellRunningRaidAsync(raid, running, raid.Participants.Select(p => p.CharacterId));
        await TellUpdatedAsync(raid);
    }

    internal static async Task TellRunningRaidAsync(Raid board, RaidInstance raid, IEnumerable<long> to)
    {
        if (board == null || raid == null) return;
        var joined = Messages.Joined(board, raid);
        foreach (long id in to.ToArray())
            if (!raid.HasLeft(id) && SessionRegistry.FindByCharacter(id) is { } session) await session.SendAsync(joined);
    }

    internal static Task ShowRunningAsync(GameSession owner, ShowAndListenRunningRaidRequest request, int uid)
    {
        var board = GuildRaidBoard.Find(request.RaidUuid);
        var raid = GuildRaidManager.RunningByUuid(request.RaidUuid);
        if (board == null || raid == null || (!board.Has(owner.CharacterId) && GuildStore.GuildOf(owner.CharacterId)?.Id != board.GuildId))
            return owner.SendAsync(new ShowAndListenRunningRaidResponse(
                new ShowAndListenRunningRaidResponseCaseError(ShowAndListenRunningRaidError.Unknown2)), uid);

        owner.State.WatchedRunningRaid = board.Uuid;
        return owner.SendAsync(new ShowAndListenRunningRaidResponse(
            new ShowAndListenRunningRaidResponseCaseSuccess(new(Messages.Snapshot(board, raid)))), uid);
    }

    private static async Task TellRunningWatchersAsync(string uuid, GameEvent message)
    {
        var board = GuildRaidBoard.Find(uuid);
        foreach (var session in SessionRegistry.All())
            if (session.State.WatchedRunningRaid == uuid || board?.Has(session.CharacterId) == true)
                await session.SendAsync(message);
    }

    internal static async Task TellRunningStateAsync(RaidInstance raid)
    {
        if (raid == null || raid.Uuid.Length == 0) return;
        var state = Messages.RunningState(raid);
        var members = GuildRaidSaltDeposits.EligibleForSalt(raid, state.Variables);
        await TellRunningWatchersAsync(raid.Uuid, new RunningRaidStateUpdatedEvent(state, raid.Uuid));
        foreach (long member in members) await GuildRaidSaltDeposits.CreditSaltAsync(member);
    }

    internal static Task TellRunningStateAsync(long characterId) => TellRunningStateAsync(GuildRaidManager.RunningOf(characterId));

    internal static Task TellParticipantStateAsync(RaidInstance raid, long characterId)
        => raid == null || raid.Uuid.Length == 0 ? Task.CompletedTask : TellRunningWatchersAsync(raid.Uuid,
            new RunningRaidParticipantStateUpdatedEvent(Messages.KeyOf(characterId), raid.Uuid, Messages.State(raid, characterId)));

    internal static async Task TellRunningCaptainAsync(Raid board, RaidInstance raid)
    {
        await TellRunningWatchersAsync(board.Uuid, new RunningRaidCaptainUpdatedEvent(Messages.KeyOf(raid.CaptainId), board.Uuid));
        await TellUpdatedAsync(board);
    }

    internal static Task TellRestartedAsync(Raid board, RaidInstance raid)
        => TellRunningWatchersAsync(board.Uuid, new RunningRaidRestartedEvent(board.Uuid, Messages.Snapshot(board, raid)));

    internal static async Task RunningCaptainAsync(GameSession owner, RunningRaidUpdateCaptainRequest request, int uid)
    {
        var result = await GuildRaidManager.HandCaptaincyAsync(owner.CharacterId, CharacterIdOf(request.CaptainKey));
        await owner.SendAsync(new RunningRaidUpdateCaptainResponse(result), uid);
    }

    internal static async Task RunningLeaveAsync(GameSession owner, int uid)
    {
        var result = await GuildRaidManager.LeaveAsync(owner.CharacterId);
        await owner.SendAsync(new RunningRaidLeaveResponse(result), uid);
        if (result == RunningRaidLeaveResult.Success && owner.State.ListeningPlayerRaids)
            await owner.SendAsync(new PlayerRaidClearedEvent());
    }

    internal static async Task TellFinishedAsync(Raid board, RaidInstance raid, long seconds,
        IReadOnlyList<int> goals, bool newHighScore)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var participant in board.Participants.ToArray())
        {
            long id = participant.CharacterId;
            if (raid.HasLeft(id)) continue;
            // Offline participants also earn weekly progress.
            var unlocked = GuildRaidRewards.RecordRun(id, raid.RaidId, raid.Score, now);
            if (SessionRegistry.FindByCharacter(id) is not { } session) continue;
            await session.SendAsync(Messages.FinalScore(seconds, raid.Score, goals, newHighScore, unlocked));
            if (session.State.ListeningPlayerRaids) await session.SendAsync(new PlayerRaidClearedEvent());
            await TellPendingAsync(session, now);
        }

        RaidLadder? ladder = null;
        foreach (var session in SessionRegistry.All())
        {
            if (session.State.WatchedRunningRaid == board.Uuid) session.State.WatchedRunningRaid = null;
            if (!session.State.ListeningRaidLadder) continue;
            ladder ??= Messages.Ladder(board.RaidId, now);
            var guildId = GuildStore.GuildOf(session.CharacterId)?.Id ?? 0;
            await session.SendAsync(new RaidLadderUpdatedEvent(ladder, board.RaidId, Messages.GuildEntry(guildId, board.RaidId, now)));
        }
    }

    private static Task TellPendingAsync(GameSession session, DateTimeOffset now)
    {
        var pending = GuildRaidRewards.Pending(session.CharacterId, now);
        return pending.Count == 0 ? Task.CompletedTask : session.SendAsync(new RaidPendingRewardEvent(pending));
    }

    internal static async Task ClaimRewardsAsync(GameSession owner, RaidClaimRewardsRequest request, int uid)
    {
        var (result, _) = await GuildRaidRewards.ClaimAsync(owner.Stream, owner.CharacterId, request.RaidId, DateTimeOffset.UtcNow);
        await owner.SendAsync(new RaidClaimRewardsResponse((RaidClaimRewardsResult)result), uid);
    }

    internal static async Task InviteAsync(GameSession owner, RaidInvitationRequest request, int uid)
    {
        var (result, raid) = GuildRaidBoard.Invite(owner.CharacterId, request.TargetId, DateTimeOffset.UtcNow);
        await owner.SendAsync(new RaidInvitationResponse((RaidInvitationResult)result), uid);
        if (result == GuildRaidBoard.InviteResult.Done && SessionRegistry.FindByCharacter(request.TargetId) is { } target)
            await target.SendAsync(new RaidInvitationEvent(Messages.Guild(raid.GuildId), raid.RaidId));
    }

    internal static async Task InvitationAnswerAsync(GameSession owner, RaidInvitationAnswerRequest request, int uid)
    {
        var (result, raid) = GuildRaidBoard.AnswerInvitation(owner.CharacterId, request.Accepted, DateTimeOffset.UtcNow);
        bool joined = request.Accepted && result == GuildRaidBoard.InvitationAnswerResult.Done;
        await owner.SendAsync(new RaidInvitationAnswerResponse((RaidInvitationAnswerResult)result,
            joined ? Messages.Current(raid) : null), uid);
        if (joined) await TellUpdatedAsync(raid);
    }

    public static async Task OnEnterWorldAsync(GameSession me)
    {
        using var context = SessionContext.Push(me);
        long id = me.CharacterId;
        var now = DateTimeOffset.UtcNow;
        await TellPendingAsync(me, now);
        var paid = await GuildRaidLadder.DeliverAsync(me.Stream, id, now);
        if (paid.Count > 0)
            await me.SendAsync(new RaidLadderRewardsObtainedEvent(paid.Select(p => new RaidLadderReward(p.RaidId)).ToArray()));
        var raid = GuildRaidBoard.OfParticipant(id);
        if (raid == null) return;
        await TellConnectionAsync(raid, id, true);
        var running = GuildRaidManager.RunningByUuid(raid.Uuid);
        if (running == null || running.HasLeft(id)) return;
        await me.SendAsync(Messages.Joined(raid, running));
        await TellParticipantStateAsync(running, id);
    }

    public static async Task OnLeaveWorldAsync(long characterId)
    {
        var raid = GuildRaidBoard.OfParticipant(characterId);
        if (raid == null) return;
        await TellConnectionAsync(raid, characterId, false);
        var running = GuildRaidManager.RunningByUuid(raid.Uuid);
        if (running != null && !running.HasLeft(characterId)) await TellParticipantStateAsync(running, characterId);
    }

    private static async Task TellConnectionAsync(Raid raid, long characterId, bool online)
    {
        var update = new RaidParticipantStatusUpdatedEvent(raid.Uuid, Messages.KeyOf(characterId),
            SocialStatusMessages.Status(online ? SessionRegistry.FindByCharacter(characterId)?.State : null, online));
        foreach (var session in Watchers(raid))
            if (session.CharacterId != characterId) await session.SendAsync(update);
    }
}
