using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class SliptoriumPuzzleTests
{
    private static readonly Place Middle = new(325, 144, -61, 0) { Copy = 19 };
    private static readonly Place A = Middle with { X = 143, Y = -58 };
    private static readonly Place E = Middle with { X = 145, Y = -59 };
    private static readonly Place N = Middle with { X = 146 };

    [Fact]
    public void ThreeBooksOrThreeOtherPlayersHoldTheRemainingLetters()
    {
        Assert.True(Sliptorium.Ready(Middle, [], [(143, -58), (145, -59), (146, -61)]));
        Assert.True(Sliptorium.Ready(Middle, [A, E, N], []));
        Assert.False(Sliptorium.Ready(A, [Middle, A, E, N], []));
        Assert.False(Sliptorium.Ready(Middle, [A, A, N], [(143, -58), (144, -61)]));
        Assert.False(Sliptorium.Ready(Middle, [A, E, N with { Copy = 20 }], []));
        Assert.False(Sliptorium.Ready(Middle, [A, E, N with { World = 323 }], []));
    }

    [Fact]
    public void AcceptingTheTripFinishesTheWandAndUnlocksTheCave()
    {
        var content = QuestContent.Load(new WakfuSettings().ContentFolder);
        Assert.False(content.Ends.ContainsKey(9683));
        Assert.Equal(6896, content.Ends[9684]);
        Assert.DoesNotContain(3093, content.Starts.Values);
        if (MapTests.Client is { } client)
        {
            var book = new QuestBook(Quest.All(client), Quest.Variables(client), content);
            Assert.Contains(3093, book.After[3277]);
        }
    }

    [Fact]
    public void OnlyEmptyTilesCanBeUsedInitially()
    {
        var library = new Sliptorium();
        Assert.False(library.State(new WorldElement(27553, ElementKind.Activable, 141, -59, 1))!.Visible);
        var tile = new WorldElement(33112, ElementKind.Activable, 143, -58, 0) { Parameter = "1460" };
        Assert.True(library.State(tile)!.Usable);
        Assert.False(library.State(tile with { Id = 33113, Parameter = "1461" })!.Usable);
    }
}
