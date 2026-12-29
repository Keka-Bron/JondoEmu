using Jondo.Unity.Server;
using Xunit;

namespace Jondo.Unity.Tests.Sessions;

public class LinkedClassicTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(290, false)]
    [InlineData(291, true)]
    [InlineData(295, false)]
    [InlineData(999, false)]
    public void Only_the_requested_classic_opens_and_the_default_stays_put(int requested, bool enabled)
    {
        var primary = new DatabaseManager.DbServer { Id = 290, Joinable = true, IsDefault = true };
        var other = new DatabaseManager.DbServer { Id = 291, Status = 4 };
        var mono = new DatabaseManager.DbServer { Id = 295, Type = 0, Status = 4 };
        DatabaseManager.OfferLinkedClassic([primary, other, mono], requested);
        Assert.True(primary.Joinable && primary.IsDefault);
        Assert.False(other.IsDefault);
        Assert.Equal(enabled, other.Joinable);
        Assert.Equal(enabled ? DatabaseManager.ServerStatusOnline : 4, other.Status);
        Assert.False(mono.Joinable);
    }

    [Fact]
    public void No_phantom_world_on_incomplete_catalogue()
    {
        var other = new DatabaseManager.DbServer { Id = 291, Status = 4 };
        DatabaseManager.OfferLinkedClassic([other], 291);
        Assert.False(other.Joinable);
    }
}
