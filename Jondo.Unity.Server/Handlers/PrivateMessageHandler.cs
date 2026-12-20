using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

public static class PrivateMessageHandler
{
    public static async Task WhisperAsync(GameSession owner, ChatPrivateMessageRequest request)
    {
        if (request.Content.Length == 0 || request.TargetCase is ChatPrivateMessageRequestCaseNone
            or ChatPrivateMessageRequestCaseName { Value.Length: 0 }) return;

        if (Sanctions.IsMuted(owner.CharacterId))
        {
            await owner.SendAsync(InfoMessages.Notice(CommandTexts.Get(owner.State.Language,
                "sanction.muted_now", Sanctions.MinutesLeft(owner.CharacterId))));
            await owner.SendAsync(new ChatErrorEvent(ChatErrorReason.Unknown));
            return;
        }

        var recipient = request.TargetCase switch
        {
            ChatPrivateMessageRequestCaseName name => SessionRegistry.FindByName(name.Value),
            ChatPrivateMessageRequestCaseTag tag => SocialLookup.Playing(tag.Value),
            _ => null,
        };
        if (recipient?.CharacterId == owner.CharacterId)
        {
            await owner.SendAsync(new ChatErrorEvent(ChatErrorReason.InteriorMonologue));
            return;
        }

        // Do not reveal whether the target is online but has blocked the sender.
        if (recipient is not { IsInWorld: true } || Contacts.Shuts(recipient.AccountId, owner.AccountId)
            || !ChatStatusHandler.HearsWhisperFrom(recipient, owner.AccountId))
        {
            await owner.SendAsync(new ChatErrorEvent(ChatErrorReason.ReceiverNotFound));
            return;
        }

        var links = ChatLinkResolver.Resolve(request.Content, owner.MapId, request.Links);
        var copy = new ChatPrivateCopyMessageEvent(DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
            links, recipient.CharacterId, recipient.State.CharacterName ?? "", request.Content);
        await DeliverAsync(recipient, owner, copy);
        await owner.SendAsync(copy);
    }

    // Only the sender's copy is confirmed. Preserve Jondo's reversed identity for the
    // recipient until there is independent evidence for the receiving client.
    private static Task DeliverAsync(GameSession recipient, GameSession sender, ChatPrivateCopyMessageEvent copy)
        => recipient.SendAsync(copy with { TargetCharacterId = sender.CharacterId, TargetName = sender.State.CharacterName ?? "" });
}
