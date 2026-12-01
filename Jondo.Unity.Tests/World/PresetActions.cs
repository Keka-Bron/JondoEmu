using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

// Equip also invokes legacy equipment notifications. Observe only the semantic session sends,
// through the production codec, without teaching these tests to parse unrelated packets.
internal sealed class PresetActions : IGameCodec
{
    private readonly GameCodec _codec = new();
    private readonly List<GameFrame> _sent = [];

    public GameFrame Decode(ReadOnlySpan<byte> payload) => _codec.Decode(payload);
    public byte[] Encode(GameFrame message)
    {
        var encoded = _codec.Encode(message);
        _sent.Add(_codec.Decode(encoded));
        return encoded;
    }

    internal async Task<T> Ask<T>(ClientPipe pipe, GameRequest request, int uid = 0) where T : GameResponse
    {
        var frames = await Send(pipe, request, uid);
        var reply = Assert.Single(frames);
        Assert.Equal(uid, reply.Uid);
        return Assert.IsType<T>(reply.Content);
    }

    internal async Task<GameFrame[]> Send(ClientPipe pipe, GameRequest request, int uid)
    {
        _sent.Clear();
        await pipe.DispatchAsync(request, new GameEntryService(pipe.Session, new GameEntryBackend()), uid);
        return _sent.ToArray();
    }

    internal static void AssertEquipped(GameFrame last, int uid)
    {
        Assert.Equal(uid, last.Uid);
        Assert.Equal(new PresetUseResponse(new PresetUseResultCode(PresetUseResultEnum.Ok)), last.Content);
    }
}
