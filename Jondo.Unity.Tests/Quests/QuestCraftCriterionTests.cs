using Jondo.Unity.Server.Handlers;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// A quest item's craft criterion (its «craftFeasibleCriterion») with «Qo!X» on an objective that
    /// wants an item brought: «La desglaciación» (582) has the bamboo pieces crafted while 3821,
    /// «bring the prototype 11292», is shown, so «Qo!3821» reads as the prototype not carried yet.
    /// Read as «not shown» it could never hold during the step, and no piece could be crafted.
    /// </summary>
    public sealed class QuestCraftCriterionTests
    {
        [Fact]
        public void A_bamboo_piece_is_craftable_while_the_prototype_is_not_carried()
        {
            QuestEngine.Load();
            if (QuestEngine.Book?.Objective(3821) == null) return;
            Assert.Equal("Qa=582&Qo<3821&PO!11292&PO!34206",
                         SoulCaptureHandler.AsCarried("Qa=582&Qo<3821&Qo!3821&PO!34206"));
        }
    }
}
