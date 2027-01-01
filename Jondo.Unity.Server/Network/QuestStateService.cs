using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal interface IQuestStateBackend
{
    QuestsEvent? Journal(GameSession session);
    IReadOnlyList<int> Followed(long characterId);
    void Follow(long characterId, int questId);
    void Unfollow(long characterId, int questId);
    NpcsMapQuestStatusUpdateEvent? Marks(GameSession session, long mapId);
}

/// <summary>Owner-codec quest delivery, retaining journal-before-followed and cleanup timing.</summary>
internal sealed class QuestStateService(IQuestStateBackend backend)
{
    internal static QuestStateService Live { get; } = new(new LiveBackend());

    // Quest state and rewards are committed during fight settlement. The tracker
    // and its objective/step notifications belong to the roleplay UI, however:
    // replay them in order only when the returning map has been sent.
    private sealed class PendingProgress
    {
        internal long CharacterId;
        internal readonly Queue<GameEvent> Events = new();
        internal readonly Queue<int> NpcSteps = new();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameSession, PendingProgress>
        DeferredProgress = new();

    /// <summary>Whether the character's fight is still being fought, not settling.</summary>
    private static bool InLiveFight(GameSession session)
        => FightHandler.FightOf(session.CharacterId) is { State: not Jondo.Unity.World.Fights.FightState.Ended };

    internal static Task SendProgressAsync(GameSession session, GameEvent message)
    {
        if (!session.HasTransport) return session.SendAsync(message);
        var pending = DeferredProgress.GetValue(session, _ => new PendingProgress());
        lock (pending)
        {
            if (pending.CharacterId != session.CharacterId)
            {
                pending.Events.Clear();
                pending.NpcSteps.Clear();
                pending.CharacterId = session.CharacterId;
            }

            // After LeaveFight but before MapInformation, keep subsequent changes
            // behind the earlier ones instead of overtaking them. A fight still being fought
            // is not that window: the tutorial's Puch fight ticks «Choose Your Starting
            // Position» to «End of Turn» (3164-3167) as the player does each, and the client
            // shows the spell bar only once «Use a Spell» reaches it inside the fight.
            if (!SessionRegistry.StandsOnTheMap(session) && !InLiveFight(session) || pending.Events.Count != 0)
            {
                pending.Events.Enqueue(message);
                return Task.CompletedTask;
            }
        }
        return session.SendAsync(message);
    }

    /// <summary>
    /// A completed fight step may start an NPC dialogue automatically (Ganymede after the
    /// Puch). During the arena settlement the player does not yet stand on the roleplay map:
    /// sending its dialogue/staging now loses it. Keep the step until the real map is loaded.
    /// </summary>
    internal static Task PushAfterStepAsync(GameSession session, int finishedStep)
    {
        if (!session.HasTransport || SessionRegistry.StandsOnTheMap(session))
            return NpcHandler.PushAfterStepAsync(session, finishedStep);
        var pending = DeferredProgress.GetValue(session, _ => new PendingProgress());
        lock (pending)
        {
            if (pending.CharacterId != session.CharacterId)
            {
                pending.Events.Clear();
                pending.NpcSteps.Clear();
                pending.CharacterId = session.CharacterId;
            }
            if (!pending.NpcSteps.Contains(finishedStep)) pending.NpcSteps.Enqueue(finishedStep);
        }
        return Task.CompletedTask;
    }

    internal static async Task FlushProgressAsync(GameSession session)
    {
        if (!SessionRegistry.StandsOnTheMap(session) ||
            !DeferredProgress.TryGetValue(session, out var pending)) return;
        while (true)
        {
            GameEvent? message;
            lock (pending)
            {
                if (pending.CharacterId != session.CharacterId)
                {
                    pending.Events.Clear();
                    pending.NpcSteps.Clear();
                    return;
                }
                message = pending.Events.Count == 0 ? null : pending.Events.Dequeue();
            }
            if (message == null) break;
            await session.SendAsync(message);
        }
        // The tracker sees its new step before its world NPC speaks. Never dispatch
        // fight-context dialogue as a roleplay conversation: the loading UI drops it.
        while (true)
        {
            int step;
            lock (pending)
            {
                if (pending.CharacterId != session.CharacterId)
                {
                    pending.NpcSteps.Clear();
                    return;
                }
                if (pending.NpcSteps.Count == 0) return;
                step = pending.NpcSteps.Dequeue();
            }
            await NpcHandler.PushAfterStepAsync(session, step);
        }
    }

    // A reconnect/character selection receives a fresh persisted journal.
    internal static void ClearProgress(GameSession session) => DeferredProgress.Remove(session);

    internal async Task SendJournalAsync(GameSession session, bool box = false)
    {
        long characterId = session.CharacterId;
        var journal = backend.Journal(session);
        if (journal == null) return;
        await session.SendAsync(journal);
        Console.WriteLine($"[Quests] Journal sent: {journal.ActiveQuests.Count} in progress, {journal.FinishedQuests.Count} done.");
        if (!box) return;

        // Read and clean the persisted tracker only after the journal has sent.
        // Reuse the same detached active entries, without protobuf construction or parsing.
        var followed = new List<QuestActive>();
        foreach (int questId in backend.Followed(characterId).ToArray())
        {
            var entry = journal.ActiveQuests.FirstOrDefault(quest => quest.QuestId == questId);
            if (entry != null) followed.Add(entry);
            else backend.Unfollow(characterId, questId);
        }
        await session.SendAsync(new QuestsFollowedEvent(followed.ToArray()));
    }

    /// <summary>
    /// A companion taken in hand mid-session: his journal, and the followed box made his.
    /// </summary>
    /// <remarks>
    /// The client keeps its box across the switch and adds what an iel brings to it: the new one's
    /// whole box, as on entering the world, showed every quest both follow -- with quests shared,
    /// all of them -- once more at each Tab. So the box shown is the one played before's: what of
    /// it the new one does not have under way is taken out by its ied, before his journal replaces
    /// the window's; what he has stays, followed by him too from now on as the box shows it, and
    /// its step told as his (idu); only what he follows besides goes in the iel.
    /// </remarks>
    internal async Task SendSwitchedJournalAsync(GameSession session, long before)
    {
        long characterId = session.CharacterId;
        var journal = backend.Journal(session);
        if (journal == null) return;
        var shown = backend.Followed(before).ToArray();
        foreach (int questId in shown)
        {
            if (journal.ActiveQuests.All(quest => quest.QuestId != questId))
                await session.SendAsync(new QuestValidatedEvent(questId));
        }
        await session.SendAsync(journal);

        var mine = backend.Followed(characterId).ToArray();
        foreach (int questId in shown)
        {
            var entry = journal.ActiveQuests.FirstOrDefault(quest => quest.QuestId == questId);
            if (entry == null) continue;
            if (!mine.Contains(questId)) backend.Follow(characterId, questId);
            await session.SendAsync(new QuestStepInformationEvent(entry));
        }
        var added = new List<QuestActive>();
        foreach (int questId in mine)
        {
            if (shown.Contains(questId)) continue;
            var entry = journal.ActiveQuests.FirstOrDefault(quest => quest.QuestId == questId);
            if (entry != null) added.Add(entry);
            else backend.Unfollow(characterId, questId);
        }
        await session.SendAsync(new QuestsFollowedEvent(added.ToArray()));
        Console.WriteLine($"[Quests] Box of {before} made {characterId}'s: {shown.Length} shown, {added.Count} added.");
    }

    /// <param name="arriving">On coming to a map: inside the same subarea, with nothing changed, the list is the one
    /// already told and is not worked out again.</param>
    internal async Task SendMarksAsync(GameSession session, long mapId, bool arriving = false)
    {
        // Do not send roleplay NPC markers into a fight or spectator context.
        // MapInformation rebuilds the current marks from the saved quest state.
        if (!SessionRegistry.StandsOnTheMap(session)) return;
        if (arriving && !session.OwesMarks && !session.OwesMarksForItems && Told.TryGetValue(session, out var told) && told.Message != null
            && told.CharacterId == session.CharacterId && told.SubArea != 0 && told.SubArea == SubAreaOf(mapId)
            && Environment.TickCount64 - told.LookedAt < LookAgainMs)
        {
            await session.SendAsync(told.Message);
            return;
        }
        var marks = backend.Marks(session, mapId);
        if (marks == null) return;
        await TellMarksAsync(session, mapId, marks);
    }

    // The marks a client was last told, for which subarea, and when they were last looked at.
    private sealed class ToldMarks
    {
        internal long CharacterId, LookedAt;
        internal int SubArea;
        internal NpcsMapQuestStatusUpdateEvent? Message;
        internal string Marks = "";
    }

    private static int SubAreaOf(long mapId) => MapManager.GetMapInfo(mapId)?.SubAreaId ?? 0;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameSession, ToldMarks> Told = new();

    /// <summary>How often the marks are looked at again with nothing known to have changed: hours and days go by too.</summary>
    private const long LookAgainMs = 60_000;

    /// <summary>How long the changes of the bag are let pile up: a harvest or a fight's loot is many of them.</summary>
    private const long ItemsMs = 1_500;

    /// <summary>
    /// Whether a message tells of something a quest's condition, or a reply's, may ask besides what is carried: a level,
    /// a job's, an oath, an achievement, an alteration, the journal itself.
    /// </summary>
    internal static bool ChangesMarks(GameEvent message) => message is CharacterLevelUpEvent or JobLevelUpEvent or AlignmentRankUpdateEvent or AchievementFinishedEvent
            or AlterationAddedEvent or AlterationsEvent or AlterationsUpdateEvent or QuestsEvent or QuestValidatedEvent;

    /// <summary>
    /// The marks of the map again when what they hang on changed since they were told, once the request is served.
    /// They used to go out with a quest's own steps and on coming to a map only: whoever grew a level, got the item
    /// a reply asks for, swore to a city or gave a quest up went on seeing the old ones until he left and came back.
    /// </summary>
    internal async Task MarkOwedAsync(GameSession session)
    {
        if (ToLookAt(session) is not { } told) return;
        session.OwesMarks = session.OwesMarksForItems = false;
        told.LookedAt = Environment.TickCount64;
        var marks = backend.Marks(session, session.MapId);
        if (marks != null && Written(marks) != told.Marks) await TellMarksAsync(session, session.MapId, marks);
    }

    // In one order whatever map of the subarea they are looked at from.
    /// <summary>What a session was last told when it is time to look again, or null.</summary>
    private static ToldMarks? ToLookAt(GameSession session)
    {
        if (!session.IsInWorld || session.MapId == 0 || !SessionRegistry.StandsOnTheMap(session)) return null;
        // Not before the map's own: they come with it.
        if (!Told.TryGetValue(session, out var told) || told.SubArea != SubAreaOf(session.MapId) || told.CharacterId != session.CharacterId) return null;
        return session.OwesMarks || Environment.TickCount64 - told.LookedAt >= (session.OwesMarksForItems ? ItemsMs : LookAgainMs) ? told : null;
    }

    private static Timer? _clock;
    private static int _looking;

    /// <summary>
    /// Looks at whoever owes marks every two seconds, at the server's start. A crop gathered, a trade the other one
    /// accepts and midnight all come outside his own requests, and a client left alone sends none for minutes.
    /// </summary>
    internal static void StartClock() => _clock ??= new Timer(_ => _ = LookAtAllAsync(), null, 2_000, 2_000);

    /// <summary>One turn of the clock: each session that owes them, in its own turn, as a request would be.</summary>
    internal static async Task LookAtAllAsync()
    {
        if (Interlocked.Exchange(ref _looking, 1) == 1) return;
        try
        {
            foreach (var session in SessionRegistry.InWorld())
            {
                if (!session.HasTransport || ToLookAt(session) == null) continue;
                try
                {
                    using var context = SessionContext.Push(session);
                    using var turn = await session.EnterTurnAsync();
                    await Live.MarkOwedAsync(session);
                }
                catch (Exception ex) { Console.WriteLine($"[Quests] The marks of {session.CharacterId} could not be looked at: {ex.Message}"); }
            }
        }
        finally { Interlocked.Exchange(ref _looking, 0); }
    }

    private static string Written(NpcsMapQuestStatusUpdateEvent marks)
        => string.Join(';', marks.MapInformation.OrderBy(map => map.MapId).SelectMany(map => map.NpcsWithQuests
            .Select(npc => $"{map.MapId}/{npc.NpcId}:{string.Join(',', npc.QuestsToStart)}/{string.Join(',', npc.QuestsToValidate)}")));

    private static async Task TellMarksAsync(GameSession session, long mapId, NpcsMapQuestStatusUpdateEvent marks)
    {
        var told = Told.GetValue(session, _ => new ToldMarks());
        (told.CharacterId, told.SubArea, told.Message, told.Marks, told.LookedAt) =
            (session.CharacterId, SubAreaOf(mapId), marks, Written(marks), Environment.TickCount64);
        session.OwesMarks = session.OwesMarksForItems = false;
        await session.SendAsync(marks);
        var npcs = marks.MapInformation.SelectMany(map => map.NpcsWithQuests).ToArray();
        Console.WriteLine($"[Quests] Marks of map {mapId} and its subarea: {npcs.Count(npc => npc.QuestsToStart.Count > 0)} of {npcs.Length} NPCs " +
            $"with something to offer, {npcs.Sum(npc => npc.QuestsToStart.Count)} quest(s); {npcs.Sum(npc => npc.QuestsToValidate.Count)} under way waiting on them.");
    }

    private sealed class LiveBackend : IQuestStateBackend
    {
        public QuestsEvent? Journal(GameSession session) => Quests.JournalSnapshot(session);
        public IReadOnlyList<int> Followed(long characterId) => FollowedQuests.Of(characterId);
        public void Follow(long characterId, int questId) => FollowedQuests.Follow(characterId, questId);
        public void Unfollow(long characterId, int questId) => FollowedQuests.Unfollow(characterId, questId);
        public NpcsMapQuestStatusUpdateEvent? Marks(GameSession session, long mapId) => Quests.MarksSnapshot(session, mapId);
    }
}
