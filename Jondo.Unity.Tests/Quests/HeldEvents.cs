using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// The tests that hold a yearly event open for the whole server. The clock and the map tests read
    /// the calendar from two queues that run side by side, so these run by themselves, after the rest.
    /// </summary>
    [CollectionDefinition(Alone, DisableParallelization = true)]
    public class HeldEvents
    {
        public const string Alone = "Held events";
    }
}
