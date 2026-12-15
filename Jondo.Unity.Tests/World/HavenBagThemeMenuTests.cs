using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// The client's «Elegir tema» menu sorts the themes' names but keeps their ids in the order the
/// server sent them. Sent as 1, 2, choosing «Kerubim» (theme 1) sent 2 and loaded Amakna's room,
/// and Kerubim's room showed Amakna ticked. The list goes out sorted the way the menu sorts it.
/// </summary>
[Collection("MapManager")]
public sealed class HavenBagThemeMenuTests
{
    private const int Kerubim = 1, Amakna = 2, Nawidad = 3;

    [Fact]
    public void The_themes_go_out_in_the_order_of_their_names()
    {
        Merkasako.Initialize();
        Assert.Equal("Kerubim", Merkasako.NameOf(Kerubim, "es"));
        Assert.Equal(new[] { Amakna, Kerubim, Nawidad }, Merkasako.InMenuOrder(new[] { Kerubim, Amakna, Nawidad }, "es"));
    }

    [Fact]
    public void A_language_the_data_lacks_reads_the_spanish_names()
    {
        Merkasako.Initialize();
        Assert.Equal(Merkasako.NameOf(Nawidad, "es"), Merkasako.NameOf(Nawidad, "xx"));
        Assert.Equal("Kerub", Merkasako.NameOf(Kerubim, "en"));
    }
}
