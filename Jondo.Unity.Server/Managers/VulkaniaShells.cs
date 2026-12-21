using System.Runtime.CompilerServices;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

/// <summary>Thomas Coque's timed beach hunt. The saved quest attempt owns the timer.
/// The level at acceptance decides the reward even if the hunter levels up.</summary>
internal static class VulkaniaShells
{
    internal const int Thomas = 1460, Stamp = 726, Ticket = 12487, Cards = 12527;
    internal const long Village = 76286986;
    private static readonly QuestBinding OpenShell = new() { SkillId = 215, TypeId = 136 };
    internal static readonly TimeSpan Regrowth = TimeSpan.FromMinutes(2);

    // One playable placement per interaction. Adjacent maps also draw copies outside
    // the viewport. Using those as sites would let one shell regrow independently.
    internal static readonly IReadOnlyDictionary<long, int[]> Beaches = new Dictionary<long, int[]>
    {
        [76283906] = [539235, 539236],
        [76283913] = [461918, 461919, 461920, 461921, 461922, 461923, 461967, 462082],
        [76283914] = [461924, 461925, 461926, 461927, 461928, 461929, 461969, 462081],
        [76284420] = [461936, 461937, 461938, 461939, 461940, 461941, 461973, 462083, 462095],
        [76284426] = [461930, 461931, 461932, 461933, 461934, 461935, 461971, 462075],
        [76284931] = [461948, 461949, 461951, 461952, 461953, 461978, 461979, 462086, 462093],
        [76284932] = [461942, 461943, 461944, 461945, 461946, 461947, 461976, 462085, 462092],
        [76284938] = [539234],
        [76285963] = [461900, 461901, 461902, 461903, 461904, 461905, 461958, 462065, 462098],
        [76286475] = [461906, 461907, 461908, 461909, 461910, 461911, 461962, 462064, 462099],
        [76286987] = [461912, 461913, 461914, 461915, 461916, 461917, 462062, 462100, 462101]
    };

    private static long Now => new DateTimeOffset(QuestLog.Clock()).ToUnixTimeSeconds();
    private static QuestRun? Hunt => Quests.Log?.Doing().FirstOrDefault(q => QuestLog.IsShellHunt(q.QuestId));

    internal static bool Collecting(QuestRun? run) => run is { Finished: false, AttemptStartedAt: > 0 }
        && Now - run.AttemptStartedAt is >= 0 and < QuestLog.ShellHuntSeconds;

    // A failed attempt leaves no completed quest to read, but its dated ticket survives.
    internal static bool TicketCoolingDown(GameSession session) => Equipment.All(session).Where(item => item.Template == Ticket)
        .SelectMany(item => item.Effects).Any(e => e.Effect == Equipment.ReceivedOn && e.Value > Now - QuestLog.ShellTicketSeconds);

    internal static async Task<bool> IssueTicketAsync(GameSession session)
    {
        int count = Equipment.HowMany(session, Ticket);
        if (count > 0 && !await Equipment.TakeAsync(session, Ticket, count)) return false;
        return await Equipment.GiveAsync(session, Ticket, 1);
    }

    private static readonly ConditionalWeakTable<QuestRun, object> Timers = new();

    internal static void Declare(long map, List<InteractiveElement> elements, List<StatedElement> states)
    {
        if (!Beaches.TryGetValue(map, out var ids)) return;
        var hunt = Hunt;
        bool active = Collecting(hunt);
        if (active && Timers.TryAdd(hunt!, new object()))
        {
            // Do not keep a connection or a character context alive for fifteen minutes.
            using (ExecutionContext.SuppressFlow())
                _ = ExpireAsync(SessionContext.State.CharacterId, hunt!.AttemptStartedAt);
        }
        foreach (int id in ids)
        {
            var site = Interactives.ByElementId(map, id);
            if (site.Id == 0) continue;
            var state = active ? Resources.StateOf(map, id) : ResourceState.Depleted;
            elements.RemoveAll(e => e.ElementId == id);
            states.RemoveAll(e => e.ElementId == id);
            elements.Add(MapInteractiveMessages.Declaration(id, OpenShell.TypeId,
                [new(OpenShell.SkillId, Interactives.SkillInstanceOf(id), null)], state == ResourceState.Full));
            states.Add(MapInteractiveMessages.Placement(site, (int)state));
        }
    }

    private static async Task ExpireAsync(long character, long start)
    {
        try
        {
            long left = start + QuestLog.ShellHuntSeconds - Now;
            if (left > 0) await Task.Delay(TimeSpan.FromSeconds(left));
            var session = SessionRegistry.FindByCharacter(character);
            if (session == null || !SessionRegistry.StandsOnTheMap(session)
                || !Beaches.TryGetValue(session.MapId, out var ids)) return;
            using var context = SessionContext.Push(session);
            if (Hunt?.AttemptStartedAt == start)
                await MapInteractiveMessages.RefreshElementsAsync(session, ids.ToHashSet());
        }
        catch (Exception e) { Console.WriteLine($"[Vulkania] Shell refresh failed: {e.Message}"); }
    }

    internal static async Task<bool> TryGatherAsync(GameSession session, long map, int element)
    {
        if (!Beaches.TryGetValue(map, out var ids) || !ids.Contains(element)) return false;
        var run = Hunt;
        if (map != session.MapId || session.State.IsInFight || session.State.SpectatingFightId != 0
            || !Collecting(run) || Interactives.ByElementId(map, element).Id == 0)
        {
            await session.SendAsync(new InteractiveUseErrorEvent(element));
            return true;
        }

        // The published guides specify five outcomes and an occasional ambush,
        // but no weights. Use equal item weights and a separate 5% encounter roll.
        bool gathered = await QuestHarvests.UseAsync(session, OpenShell, map, element,
            () => Equipment.GiveAsync(session, Random.Shared.Next(12470, 12475), 1), Regrowth);
        if (gathered && Random.Shared.Next(20) == 0)
            await ScriptedFightHandler.StartAsync(session, new NpcFights.Fight
            {
                Monsters = new[] { (3168, run!.QuestId - 726) }, Solo = true
            }, map);
        return true;
    }

    internal static bool Available(GameSession session, DialogueChoice choice)
    {
        if (choice.Reply is 9099 or 9100 or 9101 or 9102)
            return Hunt == null && !TicketCoolingDown(session) && Enumerable.Range(727, 4).Any(Quests.MayTake);
        if (choice.Reply is >= 9103 and <= 9129 or 12683 or 12684)
        {
            var run = Hunt;
            if (run == null || Collecting(run) || (choice.Quest != 0 && choice.Quest != run.QuestId)) return false;
            if (choice.Reply is 12683 or 12684 or 9129)
            {
                if (Enumerable.Range(12471, 4).Any(id => Equipment.HowMany(session, id) > 0)) return false;
                return choice.Reply == ClaimReply(Equipment.HowMany(session, Cards));
            }
        }
        return true;
    }

    internal static int ClaimReply(int points) => points switch { < 40 => 12683, < 80 => 12684, _ => 9129 };
    internal static int Lots(int points) => points switch { < 80 => 0, < 120 => 1, < 200 => 2, _ => 3 };

    internal static async Task SettleAsync(GameSession session, int quest, int reply)
    {
        int score = Equipment.HowMany(session, Cards);
        if (session.MapId != Village || Hunt is not { } run || run.QuestId != quest
            || Collecting(run) || ClaimReply(score) != reply) return;

        if (score < 40)
        {
            // ForfeitAsync would mark this quest as validated and credit the achievement.
            Quests.Forget(quest);
            FollowedQuests.Unfollow(session.CharacterId, quest);
            await Quests.SendJournalAsync(session);
        }
        else
        {
            if (!await Quests.CompleteByReplyAsync(session, quest, 4713 + quest - 727)) return;
            if (score >= 80 && Quests.Log?.Active(Stamp) == true)
                await Quests.CompleteByReplyAsync(session, Stamp, 4717);
            // Tiered Krokille materials in the catalogue form five consecutive groups of four.
            for (int i = 0; i < Lots(score); i++)
                await Equipment.GiveAsync(session, 12428 + 4 * Random.Shared.Next(5) + quest - 727, 1);
        }

        if (score > 0) await Equipment.TakeAsync(session, Cards, score);
        int shoes = Equipment.HowMany(session, 12470);
        if (shoes > 0) await Equipment.TakeAsync(session, 12470, shoes);
    }
}
