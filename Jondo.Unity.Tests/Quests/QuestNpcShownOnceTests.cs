using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// An NPC whose placement hangs on quest state is drawn by the tick that brings it in; the
    /// «showsNpc» of the use or reply behind that tick must not send it again, or the client draws
    /// it twice (the spirit of «Le repos est dans le champ», 2008, after the holy water).
    /// </summary>
    public class QuestNpcShownOnceTests
    {
        [Fact]
        public void A_spirit_placed_by_quest_state_is_left_to_the_tick_that_brings_it_in()
        {
            var spirit = new Npcs.Spawn { MapId = 190842368, NpcId = 4383, Cell = 300, Criterion = "Qa=2008&Qo>14181&Qo<14193" };
            Assert.True(CriterionActors.FollowsQuestState(spirit));
        }

        [Fact]
        public void An_npc_placed_with_no_quest_term_is_still_shown_by_whoever_brings_it()
        {
            Assert.False(CriterionActors.FollowsQuestState(new Npcs.Spawn { NpcId = 1, Criterion = "" }));
            Assert.False(CriterionActors.FollowsQuestState(new Npcs.Spawn { NpcId = 1, Criterion = "PO=19749" }));
        }
    }
}
