using System.Net.Sockets;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// A quest started, finished or forgotten by hand, in the current session: the test harness's
    /// quest route and the staff's ".quest" command both do it through here, so a quest closed by
    /// hand leaves the client in the same state whoever closed it.
    /// </summary>
    public static class QuestAdmin
    {
        /// <summary>Repositions the journal without replaying objective effects or rewards.</summary>
        public static async Task<bool> SetObjectiveAsync(GameSession session, int quest, int objective)
        {
            using var context = SessionContext.Push(session);
            var log = session.State.Quests;
            var step = Quests.Book?.Of(quest)?.Steps.FirstOrDefault(s => s.Objectives.Any(o => o.Id == objective));
            if (log == null || step == null || session.State.IsInFight) return false;

            var previous = log.Run(quest);
            int seed = previous?.Seed ?? Jondo.Unity.World.Quests.QuestLog.SeedSource();
            var run = log.Restore(quest, step.Id, null, false);
            run.Seed = seed;
            run.Done.UnionWith(step.Objectives.TakeWhile(o => o.Id != objective).Select(o => o.Id));
            session.State.QuestElementsTaken.RemoveWhere(taken => Quests.Bindings.Of(taken.Objective)?.QuestId == quest);
            Quests.SaveAsItStands(quest);

            await Quests.SendJournalAsync(session, box: true);
            var objectives = step.Objectives.Select(o => o.Id).ToArray();
            await session.SendAsync(new Jondo.Unity.Protocol.Game.QuestStepInformationEvent(
                QuestMessages.Active(quest, step.Id, Quests.Shown(step, run, objectives, log.ObjectiveDone), run.Done)));
            await Quests.SendMarksAsync(session, session.MapId);
            await Quests.RedrawQuestElementsAsync(session, quest);
            return true;
        }

        /// <summary>
        /// The quest played to its end: started first if it was not, every step finished, and the
        /// client told the quest is done -- the box that follows it lets go of it only then.
        /// </summary>
        public static async Task<bool> FinishAsync(NetworkStream stream, int quest, bool ignoreCriteria = false)
        {
            var log = SessionContext.State.Quests;
            if (log == null) return false;
            if (!log.Active(quest) && !log.Finished(quest)
                && !await Quests.StartAsync(SessionContext.Current, quest, ignoreCriteria)) return false;
            bool wasActive = log.Active(quest);
            for (int guard = 0; guard < 40 && log.Active(quest); guard++) log.FinishStep(quest);
            Quests.SaveAsItStands(quest);
            if (wasActive && log.Finished(quest)) await DropFromTheBoxAsync(stream, quest);
            await Quests.SendJournalAsync(SessionContext.Current);
            return log.Finished(quest);
        }

        /// <summary>The quest wiped out of the character's journal, to play it again.</summary>
        public static async Task ForgetAsync(NetworkStream stream, int quest)
        {
            var log = SessionContext.State.Quests;
            if (log == null) return;
            if (log.Active(quest)) await DropFromTheBoxAsync(stream, quest);
            Quests.Forget(quest);
            await Quests.SendJournalAsync(SessionContext.Current);
        }

        /// <summary>
        /// A quest under way that is closed or wiped out of turn leaves the client's followed box as a
        /// quest ends: the client follows every quest it starts, and only the ied of a quest done takes
        /// it out again. Without it a quest wiped out while under way stayed in the box, asking for
        /// objectives the server no longer had.
        /// </summary>
        public static async Task DropFromTheBoxAsync(NetworkStream stream, int quest)
        {
            await SessionContext.Current.SendAsync(new Jondo.Unity.Protocol.Game.QuestValidatedEvent(quest));
            FollowedQuests.Unfollow(SessionContext.State.CharacterId, quest);
        }
    }
}
