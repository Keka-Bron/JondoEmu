using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class SocialDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession owner, GameRequest request, int uid)
    {
        if (request is not (BlockListRequest or FriendAddRequest or FriendDeleteRequest or BlockRequest
            or UnBlockRequest or IgnoreRequest or UnIgnoreRequest or FriendSetWarnOnConnectionRequest
            or ContactWarnOnAchievementCompleteSetRequest or ContactWarnOnPermanentDeathSetRequest
            or ChatPrivateMessageRequest or WhoIsRequest or EntityPingRequest or PvpEnableSetRequest
            or PlayerCardVisibilityRequest or PlayerCardRequest or PlayerCardTabRequest or PlayerCardSetJobsRequest or PlayerCardSetBackgroundRequest
            or EmotePlayRequest or SmileyRequest or SetMoodRequest or ConsoleCommand)) return false;
        if (!GameEntryDispatch.IsAllowed(owner, request)) return true;

        switch (request)
        {
            case BlockListRequest: await FriendsHandler.SendBlockedAsync(owner); break;
            case FriendAddRequest add: await FriendsHandler.AddContactAsync(owner, add); break;
            case FriendDeleteRequest remove: await FriendsHandler.RemoveContactAsync(owner, remove); break;
            case BlockRequest block: await FriendsHandler.BlockAsync(owner, block); break;
            case UnBlockRequest unblock: await FriendsHandler.UnblockAsync(owner, unblock); break;
            case IgnoreRequest ignore: await FriendsHandler.IgnoreAsync(owner, ignore); break;
            case UnIgnoreRequest unignore: await FriendsHandler.UnignoreAsync(owner, unignore); break;
            case FriendSetWarnOnConnectionRequest warn: Contacts.SetWarnsOnConnection(owner.AccountId, warn.Enable); break;
            // Options' game category (kpb, koc): kept per account as koe is; the real server answers
            // neither (login capture), and this one has no achievement news to friends nor permanent
            // death to gate yet.
            case ContactWarnOnAchievementCompleteSetRequest achievement: Contacts.SetWarnsOnAchievement(owner.AccountId, achievement.Enable); break;
            case ContactWarnOnPermanentDeathSetRequest death: Contacts.SetWarnsOnPermanentDeath(owner.AccountId, death.Enable); break;
            case ChatPrivateMessageRequest whisper: await PrivateMessageHandler.WhisperAsync(owner, whisper); break;
            case WhoIsRequest who: await WhoisHandler.AskAsync(owner, who); break;
            case EntityPingRequest ping: await EntityPingHandler.PingAsync(owner, ping); break;
            case PvpEnableSetRequest pvp: await AlignmentHandler.PvpAsync(owner, pvp); break;
            case PlayerCardVisibilityRequest visibility: await PlayerCardHandler.SetVisibilityAsync(owner, visibility); break;
            case PlayerCardRequest card: await PlayerCardHandler.ShowAsync(owner, card, uid); break;
            case PlayerCardTabRequest tab: await PlayerCardHandler.TabAsync(owner, tab, uid); break;
            case PlayerCardSetJobsRequest jobs: Wardrobe.SaveCardJobs(owner.CharacterId, jobs.JobIds); break;
            case PlayerCardSetBackgroundRequest background: await PlayerCardHandler.SetBackgroundAsync(owner, background); break;
            case EmotePlayRequest play: await Emotes.PlayAsync(owner, play); break;
            case SmileyRequest smiley: await Emotes.SmileyAsync(owner, smiley); break;
            case SetMoodRequest mood: await Emotes.MoodAsync(owner, mood); break;
            case ConsoleCommand command: await StaffConsoleHandler.Live.HandleAsync(owner, command, uid); break;
        }
        return true;
    }
}
