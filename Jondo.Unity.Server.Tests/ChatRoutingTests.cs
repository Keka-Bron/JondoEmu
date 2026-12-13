using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;
using Recipient = Jondo.Unity.Server.Tests.GameMessagingTests.Recipient;

namespace Jondo.Unity.Server.Tests;

public sealed class ChatRoutingTests
{
    private static readonly GameCodec Codec = new();
    private static Task<GameEntryResult> Dispatch(GameSession session, string content) =>
        GameNodeProxy.DispatchPacketAsync(session, Codec.Encode(new(new ChatChannelMessageRequest(content, ChatChannel.General), -7)),
            new GameEntryService(session, new GameEntryBackend()), () => throw new InvalidOperationException("Legacy route invoked"));

    [Fact]
    public async Task General_chat_reaches_the_sender_and_same_map_fight_only()
    {
        const long map = 12_991_001;
        using var speaker = new Recipient(map);
        using var nearby = new Recipient(map);
        using var fighter = new Recipient(map);
        using var elsewhere = new Recipient(map + 1);
        using var notInWorld = new Recipient(map, enterWorld: false);
        fighter.Session.State.FightId = 99;
        speaker.Session.State.CharacterName = "Wire-Test";
        using (SessionContext.Push(elsewhere.Session))
        {
            Assert.Equal(GameEntryResult.Handled, await Dispatch(speaker.Session, "Message de test"));
            Assert.Same(elsewhere.Session, SessionContext.Actual);
        }
        var frame = Codec.Decode(Assert.Single(speaker.Packets));
        var message = Assert.IsType<ChatChannelMessageEvent>(frame.Content);
        Assert.Null(frame.Uid);
        Assert.Equal("Message de test", message.Content);
        Assert.Equal("Wire-Test", message.SenderName);
        Assert.Equal(speaker.Session.AccountId, message.SenderAccountId);
        Assert.Equal(speaker.Session.CharacterId, message.SenderCharacterId);
        Assert.Equal(ChatChannel.General, message.Channel);
        Assert.False(message.FromAdmin);
        Assert.Equal(speaker.Packets.Single(), Assert.Single(nearby.Packets));
        Assert.Empty(fighter.Packets);
        Assert.Empty(elsewhere.Packets);
        Assert.Empty(notInWorld.Packets);
    }

    [Theory]
    [InlineData(false, "test")]
    [InlineData(true, "  ")]
    public async Task Ineligible_or_blank_input_is_claimed_without_echo(bool inWorld, string content)
    {
        using var speaker = new Recipient(12_991_002, enterWorld: inWorld);
        Assert.Equal(GameEntryResult.Handled, await Dispatch(speaker.Session, content));
        Assert.Empty(speaker.Packets);
    }
}
