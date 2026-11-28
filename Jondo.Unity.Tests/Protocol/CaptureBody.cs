using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Tests;

/// <summary>Compare a production event from the default codec with a captured body.</summary>
internal static class CaptureBody
{
    internal static byte[] Of(string opcode, GameEvent message) => ConnectionProtocol.ReadPayload(
        new GameCodec().Encode(new(message)), opcode) ?? throw new InvalidOperationException($"Expected {opcode}");

    internal static byte[] Started(int element, int skill, long character) => Of("iwn", new InteractiveUsedEvent(true, element, 0, skill, character));
}
