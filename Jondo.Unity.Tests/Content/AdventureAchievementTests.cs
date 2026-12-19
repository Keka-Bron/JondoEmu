using System.Collections.Generic;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Achievements;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// La Source's adventure achievements (client 3.8): <c>Eb</c>, «Vencer a los siguientes
    /// monstruos en el modo aventura superando un reto» (9068: <c>Eb&gt;8389,0</c>...), and <c>Ek</c>,
    /// «Vencer a ... en modo aventura en su mazmorra» (9070: <c>Ek&gt;8394,0,d</c>), counted by an
    /// adventure fight instead of their advanced twins' <c>Ef</c> and <c>EM</c> (9069, 9071).
    /// </summary>
    public class AdventureAchievementTests
    {
        private const int Sepulcraneo = 8389, Psicopompa = 8394;

        private static CriterionVerdict Judge(string criterion) => QuestCriterion.Judge(criterion, new Achievements.CharacterFacts());

        private static GameSession Session()
        {
            Achievements.Load();
            var session = GameSession.SinSocket();
            session.State.Achievements = new(new AchievementCatalogue(), new Achievements.CharacterFacts());
            return session;
        }

        [Fact]
        public void An_adventure_fight_won_with_a_challenge_counts_Eb_and_Ek_and_not_their_twins()
        {
            var session = Session();
            using var context = SessionContext.Push(session);
            if (Achievements.Log == null) return;   // no achievement catalogue

            Achievements.AfterFight(new Dictionary<int, int> { [Psicopompa] = 1, [Sepulcraneo] = 2 }, inDungeon: true,
                                    challengesWon: new[] { 1 }, groupAtLeastPlayerLevel: false, adventure: true);

            Assert.True(Judge("(Ek>8394,0,d)").Met);
            Assert.True(Judge("(Ek>8389,1)").Met);
            Assert.True(Judge("(Eb>8389,1)").Met);
            Assert.False(Judge("(Eb>8389,2)").Met);
            Assert.True(Judge("(Eb>8389,2)").FullyJudged);
            Assert.False(Judge("(EM>8394,0,d)").Met);
            Assert.False(Judge("(Ef>8389,0)").Met);
            Assert.Equal(2, Achievements.Tally("Ekd", Sepulcraneo));
            Assert.Contains(1, session.State.ChallengesDone);

            // The achievements of the 3.8 catalogue that wait on them, when it is the one loaded.
            var book = new AchievementCatalogue();
            if (book.Of(9070) != null)
            {
                Assert.Contains(9070, book.WaitingOn("Ek", Psicopompa));
                Assert.Contains(9068, book.WaitingOn("Eb", Sepulcraneo));
                Assert.Contains(9070, session.State.AchievementsPending);
                Assert.Contains(9068, session.State.AchievementsPending);
            }
        }

        [Fact]
        public void An_adventure_fight_without_a_challenge_or_out_of_a_dungeon_counts_less()
        {
            var session = Session();
            using var context = SessionContext.Push(session);
            if (Achievements.Log == null) return;

            Achievements.AfterFight(new Dictionary<int, int> { [Psicopompa] = 1 }, inDungeon: false,
                                    challengesWon: new int[0], groupAtLeastPlayerLevel: false, adventure: true);

            Assert.True(Judge("(Ek>8394,0)").Met);
            Assert.False(Judge("(Ek>8394,0,d)").Met);
            Assert.False(Judge("(Eb>8394,0)").Met);
            Assert.True(Judge("(Eb>8394,0)").FullyJudged);
        }

        [Fact]
        public void Any_other_fight_counts_EM_and_Ef_as_before_and_no_adventure_tally()
        {
            var session = Session();
            using var context = SessionContext.Push(session);
            if (Achievements.Log == null) return;

            Achievements.AfterFight(new Dictionary<int, int> { [Psicopompa] = 1 }, inDungeon: true,
                                    challengesWon: new[] { 1 }, groupAtLeastPlayerLevel: false);

            Assert.True(Judge("(EM>8394,0,d)").Met);
            Assert.True(Judge("(Ef>8394,0)").Met);
            Assert.False(Judge("(Ek>8394,0,d)").Met);
            Assert.False(Judge("(Eb>8394,0)").Met);
            Assert.True(Judge("(Ek>8394,0,d)").FullyJudged);
        }
    }
}
