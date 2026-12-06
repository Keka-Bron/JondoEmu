using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// What «alone» means for an objective that wants the character to win by itself, as the bare-handed
    /// fight against Perfidhius of «A Golden Waffle»: what the character summons stays its own, but a
    /// companion or another character on its side is company.
    /// </summary>
    public class FoughtAloneTests
    {
        private static FightInstance Fight(params Fighter[] side)
        {
            var fight = new FightInstance(1, 1);
            fight.Azul.AddRange(side);
            return fight;
        }

        private static Fighter Character(long id) => new Fighter { Id = id };

        [Fact]
        public void TheCharacterByItselfIsAlone()
            => Assert.True(QuestWatcher.FoughtAlone(Fight(Character(1))));

        [Fact]
        public void ItsOwnSummonsDoNotCount()
            => Assert.True(QuestWatcher.FoughtAlone(Fight(Character(1), new Fighter { Id = -5, Invocador = 1 })));

        [Fact]
        public void ACompanionIsCompany()
            => Assert.False(QuestWatcher.FoughtAlone(Fight(Character(1),
                new Fighter { Id = -6, IsMonster = true, CompanionId = 3 })));

        [Fact]
        public void AnotherCharacterIsCompany()
            => Assert.False(QuestWatcher.FoughtAlone(Fight(Character(1), Character(2))));
    }
}
