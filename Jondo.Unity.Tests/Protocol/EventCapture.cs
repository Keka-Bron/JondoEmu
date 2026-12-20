using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests;

/// <summary>Collect events delivered by an isolated session using the selected Game profile.</summary>
internal sealed class EventCapture
{
    public GameSession Session { get; }
    public List<GameEvent> Events { get; } = [];

    public EventCapture()
    {
        var codec = new GameCodec();
        Session = new GameSession(codec, packet =>
        {
            var frame = codec.Decode(packet);
            Assert.Null(frame.Uid);
            Events.Add(Assert.IsAssignableFrom<GameEvent>(frame.Content));
            return Task.CompletedTask;
        });
    }

    public T Single<T>() where T : GameEvent => Assert.IsType<T>(Assert.Single(Events));
}
