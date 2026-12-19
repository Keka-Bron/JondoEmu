using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Xunit;

namespace Jondo.Unity.Tests.Protocol;

public class DialogueCloseTests
{
    // The client keeps the conversation open if it receives the teleporter close instead.
    [Fact]
    public async Task Conversations_and_teleporters_close_distinct_windows()
    {
        var capture = new EventCapture();
        await NpcHandler.CloseAsync(capture.Session);
        await ZaapTravelHandler.CloseAsync(capture.Session);
        Assert.Collection(capture.Events,
            message => Assert.Equal(new DialogLeaveEvent(DialogType.DialogDialog), message),
            message => Assert.Equal(new DialogLeaveEvent(DialogType.DialogTeleporter), message));
    }
}
