using Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Network;

/// <summary>Session-owned chat display/subscription policy, independent of entry reference rows.</summary>
internal static class ChatChannelMessages
{
    // Server defaults: conversational, private, system, combat, trade, recruitment and community
    // channels start on; the beginners' and promotional feeds start off. A channel that starts off
    // cannot be written to either: the client sends its lines to the team channel instead, so trade
    // and recruitment off made «/b» and «/r» useless until switched on. These are policy choices,
    // not the captured account's choices (which, for example, disabled fight output).
    // Reviewed numeric slots with unknown meanings remain supported opaque values;
    // they start disabled but a client's explicit subscription can retain them.
    private static readonly ChatChannel[] Channels = Enum.GetValues<ChatChannel>();
    private static readonly ChatChannel[] Defaults = [ChatChannel.General, ChatChannel.Team, ChatChannel.Guild,
        ChatChannel.Alliance, ChatChannel.Group, ChatChannel.Admin, ChatChannel.Unknown9,
        ChatChannel.Private, ChatChannel.Fight, ChatChannel.Arena, ChatChannel.Trade, ChatChannel.Recruitment,
        ChatChannel.Community];

    /// <summary>
    /// The channels nobody may use. The client leaves these, and only these, out of the menu of a chat tab
    /// (ChatTab.OnMenuChannel skips whatever the event's second list carries) and out of what a tab shows, so
    /// this is never the list of what the player has switched off: with it there, the general, group, team and
    /// fight channels were missing from the menu for whoever had them off. The official server's second list is
    /// the same whatever the first one says: these two, and the administrators' channel, which here stays in the menu.
    /// </summary>
    private static readonly ChatChannel[] Closed = [ChatChannel.Noob, ChatChannel.Unknown17];

    internal static ChatChannelsEnabledEvent Snapshot(SessionState state)
    {
        var active = state.ActiveChatChannels ?? Defaults;
        return new(Channels.Where(active.Contains).ToArray(), Closed);
    }

    /// <summary>
    /// The answer to a subscription: one ChannelUpdateEvent per channel whose state it changed,
    /// and nothing else. The official server answers that way in every capture: no
    /// ChatChannelsEnabledEvent (that goes once, in the initial state), the changed channels
    /// at entry and a single update when one channel is toggled in game.
    /// </summary>
    internal static async Task SubscribeAsync(GameSession session, ChatChannelSubscriptionRequest request)
    {
        // Validate the whole request before changing state. Disabled wins if a channel
        // occurs in both lists, matching the client's add-then-remove mask conversion.
        if (request.ActiveChannels.Concat(request.DisabledChannels).Any(channel => !Channels.Contains(channel)))
            throw new GameConversionException("Unsupported chat subscription channel.");
        var before = Snapshot(session.State).ActiveChannels;
        session.State.ActiveChatChannels = request.ActiveChannels.Except(request.DisabledChannels).Distinct().ToArray();
        var after = Snapshot(session.State).ActiveChannels;
        var updates = Channels.Where(channel => before.Contains(channel) != after.Contains(channel))
            .Select(channel => new ChannelUpdateEvent(after.Contains(channel), channel)).ToArray();
        foreach (var update in updates) await session.SendAsync(update);
    }
}
