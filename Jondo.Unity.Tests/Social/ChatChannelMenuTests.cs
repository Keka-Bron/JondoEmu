using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Social;

/// <summary>
/// The client leaves out of a chat tab's menu every channel of the event's second list, so what a player has
/// switched off must never be there.
/// </summary>
public sealed class ChatChannelMenuTests
{
    private static readonly ChatChannel[] Everyones =
    [
        ChatChannel.General, ChatChannel.Team, ChatChannel.Guild, ChatChannel.Alliance, ChatChannel.Group, ChatChannel.Trade,
        ChatChannel.Recruitment, ChatChannel.Private, ChatChannel.Information, ChatChannel.Fight, ChatChannel.Promotional,
        ChatChannel.Arena, ChatChannel.Community,
    ];

    /// <summary>In every client the first list of the request is what the player has switched off, and the second what is on.</summary>
    [Fact]
    public void The_subscription_carries_first_what_is_off()
    {
        var codec = new GameCodec();
        var sent = codec.ReadEnvelope(codec.Encode(new(new ChatChannelSubscriptionRequest([ChatChannel.Fight], [ChatChannel.Trade]), 1)));
        Assert.Equal(new byte[] { 0x0a, 1, (byte)ChatChannel.Trade, 0x12, 1, (byte)ChatChannel.Fight }, sent.Content.Value.ToByteArray());
    }

    [Fact]
    public async Task Every_channel_stays_in_the_menu_whatever_the_player_has_switched_off()
    {
        await using var pipe = await ClientPipe.OpenAsync(8_932_000_001, 8_932_100_001, 8_932_200_001);
        Assert.Empty(ChatChannelMessages.Snapshot(pipe.Session.State).DisabledChannels.Intersect(Everyones));

        ChatChannel[] tab = [ChatChannel.Private];
        await ChatChannelMessages.SubscribeAsync(pipe.Session, new(tab, Everyones.Except(tab).ToArray()));
        var snapshot = ChatChannelMessages.Snapshot(pipe.Session.State);
        Assert.Equal(tab, snapshot.ActiveChannels);
        Assert.Empty(snapshot.DisabledChannels.Intersect(Everyones));
    }
}
