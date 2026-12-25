using Xunit;
using Jondo.Dofus2.Data;
using Jondo.Unity.Server.Dofus2;

namespace Jondo.Unity.Tests.Dofus2;

public class Dofus2ServerListTests
{
    /// <summary>
    /// The client's «Automatic selection» discards a server whose announced population differs from its own data's:
    /// the button then does nothing at all.
    /// </summary>
    [Fact]
    public void The_server_is_announced_with_the_population_the_client_expects()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Auth.Open(client);
        var row = D2oFile.Open(Path.Combine(client, "data", "common", "Servers.d2o")).ReadAll()
            .Single(s => Convert.ToInt64(s["id"]) == Dofus2Settings.ServerId);
        Assert.Equal(Convert.ToUInt32(row["populationId"]), Assert.Single(Dofus2Auth.ServerList(0).Servers).Completion);
    }
}
