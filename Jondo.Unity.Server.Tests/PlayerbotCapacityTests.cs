using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerbotCapacityTests
{
    [Theory]
    [InlineData(499, 0, false, 0, true)]
    [InlineData(500, 0, false, 0, false)]
    [InlineData(0, 0, true, 0, false)]
    [InlineData(699, 699, true, 700, true)]
    [InlineData(700, 700, true, 700, false)]
    [InlineData(700, 700, false, 700, true)]
    [InlineData(1199, 700, false, 700, true)]
    [InlineData(1200, 700, false, 700, false)]
    [InlineData(1199, 699, true, 700, true)]
    [InlineData(700, 700, true, 100, false)]
    [InlineData(10499, 9999, true, 10000, true)]
    [InlineData(10500, 10000, true, 10001, false)]
    public void Bot_capacity_never_consumes_or_expands_the_ordinary_client_pool(
        int total, int managed, bool trusted, int configured, bool allowed)
        => Assert.Equal(allowed, SessionRegistry.HasCapacity(total, managed, trusted, configured));

    [Fact]
    public void A_quiet_session_without_a_process_registered_bot_socket_cannot_claim_reserved_slots()
    {
        var session = GameSession.SinSocket();
        // Quiet is a logging choice, not proof of an internal connection.
        session.Quiet = true;
        Assert.False(Jondo.Unity.Server.Bots.SimulatedPlayers.IsManagedBotSocket(session.Stream?.Socket?.RemoteEndPoint));
    }
}
