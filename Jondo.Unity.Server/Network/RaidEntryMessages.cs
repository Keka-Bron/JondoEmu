using System.Globalization;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Raid = Jondo.Unity.Server.Managers.GuildRaidBoard.Raid;
using BoardState = Jondo.Unity.Server.Managers.GuildRaidBoard.State;

namespace Jondo.Unity.Server.Network;

internal static class RaidEntryMessages
{
    internal static string KeyOf(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static string IsoDate(DateTimeOffset when) => when.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static RaidPlayerInformation Card(long id)
    {
        var character = DatabaseManager.GetCharacterById(id);
        var session = SessionRegistry.FindByCharacter(id);
        return new(character?.Level ?? 0, SocialStatusMessages.Gender(character?.Sex ?? 0),
            id, character?.Breed ?? 0, KeyOf(id), SocialStatusMessages.Status(session?.State), character?.Name ?? "");
    }

    private static OptionalPlayerInformation Player(long id) => new(new OptionalPlayerInformationCasePlayer(Card(id)));

    internal static RaidGuildInformation Guild(long id)
    {
        var guild = GuildStore.ById(id);
        return new(KeyOf(id), guild == null ? null : GuildStateMessages.Emblem(guild), guild?.Name ?? "");
    }

    private static RaidNote Note(Raid raid)
        => new(new(raid.Note.AuthorId, raid.Note.AuthorName), IsoDate(raid.Note.When), raid.Note.Text);

    private static RaidParticipant[] Participants(Raid raid)
    {
        var members = GuildStore.Members(raid.GuildId).Select(m => m.CharacterId).ToHashSet();
        return raid.Participants.Select(p => new RaidParticipant(p.Group, p.IsCaptain,
            !members.Contains(p.CharacterId), Player(p.CharacterId))).ToArray();
    }

    internal static RaidInConstitution Constitution(Raid raid)
        => new(Note(raid), Participants(raid), raid.RaidId, raid.Blocked.Select(Card).ToArray());

    private static RaidStarting Starting(Raid raid)
        => new(raid.Accepted.Select(KeyOf).ToArray(), IsoDate(raid.StartDeadline), Participants(raid), raid.RaidId, Note(raid));

    private static RaidRunningSummary Running(Raid raid)
        => new(raid.RaidId, Participants(raid), Note(raid), raid.Uuid);

    private static RaidFinished Finished(Raid raid)
        => new(raid.Uuid, Participants(raid), raid.RaidId, raid.DurationSeconds,
            raid.ValidatedGoals.ToArray(), checked((int)raid.Score), Note(raid));

    internal static GuildRaidShowResponse Board(IEnumerable<Raid> raids)
    {
        var open = new Dictionary<string, RaidInConstitution>();
        var running = new Dictionary<string, RaidRunningSummary>();
        var starting = new Dictionary<string, RaidStarting>();
        var finished = new Dictionary<string, RaidFinished>();
        foreach (var raid in raids)
        {
            switch (raid.State)
            {
                case BoardState.Constitution: open.Add(raid.Uuid, Constitution(raid)); break;
                case BoardState.Starting: starting.Add(raid.Uuid, Starting(raid)); break;
                case BoardState.Running: running.Add(raid.Uuid, Running(raid)); break;
                case BoardState.Finished: finished.Add(raid.Uuid, Finished(raid)); break;
            }
        }
        return new(new GuildRaidShowResponseCaseSuccess(new(open, running, starting, finished)));
    }

    internal static RaidUpdatedEvent Updated(Raid raid) => new(raid.Uuid, raid.State switch
    {
        BoardState.Constitution => new RaidUpdatedEventCaseInConstitution(Constitution(raid)),
        BoardState.Starting => new RaidUpdatedEventCaseStarting(Starting(raid)),
        BoardState.Running => new RaidUpdatedEventCaseRunning(Running(raid)),
        BoardState.Finished => new RaidUpdatedEventCaseFinished(Finished(raid)),
        _ => throw new ArgumentOutOfRangeException(nameof(raid)),
    });

    internal static PlayerRaid Current(Raid raid) => new(Guild(raid.GuildId), raid.Uuid, raid.State switch
    {
        BoardState.Constitution => new PlayerRaidCaseInConstitution(Constitution(raid)),
        BoardState.Starting => new PlayerRaidCaseStarting(Starting(raid)),
        BoardState.Running => new PlayerRaidCaseRunning(Running(raid)),
        _ => throw new ArgumentOutOfRangeException(nameof(raid)),
    });

    internal static PlayerRaidShowAndListenResponse PlayerRaids(long characterId, DateTimeOffset now)
    {
        var current = GuildRaidBoard.OfParticipant(characterId);
        if (current?.State == BoardState.Running && GuildRaidManager.RunningByUuid(current.Uuid)?.HasLeft(characterId) == true)
            current = null;
        var claimed = GuildRaidRewards.Claimed(characterId, now);
        return new(GuildRaidBoard.FinishedOf(characterId, now).ToDictionary(r => r.Uuid,
                r => new PlayerFinishedRaid(Guild(r.GuildId), Finished(r))),
            GuildRaidRewards.BestScores(characterId, now).ToDictionary(k => k.Key,
                k => new PlayerRaidWeeklyResult(GuildRaidRewards.UnlockedBy(k.Key, k.Value), checked((int)k.Value))),
            current == null ? null : Current(current),
            claimed is { } c ? new(c.Rewards, c.RaidId) : null);
    }

    internal static RaidStartResponse Start(GuildRaidBoard.StartError error, IReadOnlyList<long>? disconnected)
    {
        if (disconnected is { Count: > 0 })
            return new(new RaidStartResponseCaseDisconnectedParticipants(new(disconnected.Select(Player).ToArray())));
        return error == GuildRaidBoard.StartError.Done
            ? new(new RaidStartResponseCaseSuccess(new()))
            : new(new RaidStartResponseCaseError((RaidStartError)error));
    }

    internal static RaidStartPromptEvent Prompt(Raid raid) => new(raid.RaidId, IsoDate(raid.StartDeadline));

    internal static RaidStartCanceledEvent Refused(long who) => new(new RaidStartCanceledEventCaseRefused(new(Player(who))));

    internal static RaidStartCanceledEvent TimedOut(IEnumerable<long> missing)
        => new(new RaidStartCanceledEventCaseTimedOut(new(missing.Select(Player).ToArray())));

    internal static RunningRaidJoinedEvent Joined(Raid board, RaidInstance raid) => new(Snapshot(board, raid), board.Uuid);

    internal static RunningRaid Snapshot(Raid board, RaidInstance raid)
    {
        var participants = new Dictionary<string, RunningRaidParticipant>();
        foreach (var participant in board.Participants)
        {
            long id = participant.CharacterId;
            participants.Add(KeyOf(id), new(participant.Group == 0 ? null : participant.Group, null, Card(id), State(raid, id)));
        }
        return new(participants, raid.RaidId, IsoDate(raid.EndsUtc), KeyOf(raid.CaptainId), RunningState(raid));
    }

    internal static RunningRaidState RunningState(RaidInstance raid)
    {
        var goals = new Dictionary<int, RaidGoalState>();
        foreach (var goal in GuildRaidCatalogue.GoalsOf(raid.RaidId))
            if (raid.Goals.TryGetValue(goal.Id, out int value))
                goals.Add(goal.Id, new(value >= Math.Max(1, goal.Value)
                    ? new RaidGoalStateCaseCompleted(new()) : new RaidGoalStateCaseInProgress(new(value))));

        // The client score is signed int32. Never wrap a larger stored score.
        return new(checked((int)raid.Score), goals, raid.Health, GuildRaidManager.VariablesOf(raid));
    }

    internal static RunningRaidParticipantState State(RaidInstance raid, long id)
    {
        if (raid.HasLeft(id)) return RunningRaidParticipantState.Left;
        var session = SessionRegistry.FindByCharacter(id);
        if (session == null) return RunningRaidParticipantState.Offline;
        return session.State.IsInFight ? RunningRaidParticipantState.Fighting : RunningRaidParticipantState.Present;
    }

    internal static RunningRaidFinishedEvent FinalScore(long seconds, long score, IEnumerable<int> goals,
        bool newHighScore, IEnumerable<int> unlocked)
        => new(seconds, checked((int)score), goals.ToArray(), newHighScore,
            unlocked.ToDictionary(id => id, _ => RaidRewardState.ToClaim));

    private static RaidLadderEntry Entry(GuildStore.LadderRow row)
        => new(row.Place, checked((int)row.Score), row.DurationMs, Guild(row.GuildId));

    internal static RaidLadder Ladder(int raidId, DateTimeOffset week)
        => new(GuildStore.LadderCount(raidId, week), GuildStore.Ladder(raidId, week, 100).Select(Entry).ToArray());

    internal static RaidLadderEntry? GuildEntry(long guildId, int raidId, DateTimeOffset week)
        => guildId != 0 && GuildStore.LadderRowOf(guildId, raidId, week) is { } row ? Entry(row) : null;

    internal static ShowAndListenRaidLadderResponse Ladders(long guildId, DateTimeOffset now)
    {
        var current = new Dictionary<int, RaidLadder>();
        var previous = new Dictionary<int, RaidLadder>();
        var mine = new Dictionary<int, RaidLadderEntry>();
        var minePrevious = new Dictionary<int, RaidLadderEntry>();
        var lastWeek = now.AddDays(-7);
        foreach (var raid in GuildRaidCatalogue.Raids)
        {
            current.Add(raid.Id, Ladder(raid.Id, now));
            previous.Add(raid.Id, Ladder(raid.Id, lastWeek));
            if (GuildEntry(guildId, raid.Id, now) is { } line) mine.Add(raid.Id, line);
            if (GuildEntry(guildId, raid.Id, lastWeek) is { } old) minePrevious.Add(raid.Id, old);
        }
        return new(current, previous, minePrevious, mine);
    }
}
