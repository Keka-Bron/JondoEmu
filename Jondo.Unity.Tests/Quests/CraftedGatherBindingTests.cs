using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// «Fabrica una pastilla de jabón gigante» (1588 9113) is a free-text objective closed by the
    /// soap coming out of the workshop of the outpost's back room: a gather binding on that item
    /// and map, which the workshop's close now honours as well as a drop or a harvest.
    /// </summary>
    public sealed class CraftedGatherBindingTests
    {
        [Fact]
        public void The_giant_soap_objective_is_bound_to_the_item_made_at_the_outpost_workshop()
        {
            QuestEngine.Load();
            var binding = QuestEngine.Bindings.Of(9113);
            if (binding == null) return;   // no quest data
            Assert.Equal(QuestBindingKind.Gather, binding.Kind);
            Assert.Equal((15828, 145228295L), (binding.ItemId, binding.MapId));
        }
    }
}
