using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

public static class FriendsHandler
{
    public const int FriendOnline = 143;

    public static Task SendMutualAsync(GameSession owner) => FriendListService.Live.SendMutualAsync(owner);
    public static Task SendContactsAsync(GameSession owner) => FriendListService.Live.SendContactsAsync(owner);
    public static Task SendBlockedAsync(GameSession owner)
        => owner.SendAsync(new BlockListEvent(Contacts.BlockedOf(owner.AccountId).Select(Listed).ToArray()));

    private static ContactInformation Listed(long id) => new(SocialLookup.Tag(id), id);

    private static AddFailureReason? Refusal(long me, long other, bool already, bool conflicting)
    {
        if (other <= 0) return AddFailureReason.NotFound;
        if (other == me) return AddFailureReason.Egocentric;
        if (already) return AddFailureReason.IsDouble;
        if (conflicting) return AddFailureReason.IsConflictingDouble;
        return null;
    }

    public static async Task AddContactAsync(GameSession owner, FriendAddRequest request)
    {
        long me = owner.AccountId, other = SocialLookup.Account(request.Target);
        if (Refusal(me, other, Contacts.IsContact(me, other),
            Contacts.IsBlocked(me, other) || Contacts.IsBlocked(other, me)) is { } reason)
        {
            await owner.SendAsync(new FriendAddFailureEvent(reason));
            return;
        }

        Contacts.Add(me, other, Contacts.Contact);
        if (Contacts.IsContact(other, me))
        {
            // Both lists change on both accounts when the connection becomes mutual.
            await FriendListService.Live.RefreshAsync(owner);
            await FriendListService.Live.RefreshOfAsync(other);
        }
        else await owner.SendAsync(new AcquaintanceAddedEvent(new(null, other, SocialLookup.Tag(other), CharacterState.UnknownState)));
    }

    public static Task BlockAsync(GameSession owner, BlockRequest request)
    {
        long me = owner.AccountId, other = SocialLookup.Account(request.PlayerSearch);
        if (Refusal(me, other, Contacts.IsBlocked(me, other), Contacts.IsContact(me, other)) is { } reason)
            return owner.SendAsync(new BlockEvent(new BlockEventCaseError(new(reason))));
        Contacts.Add(me, other, Contacts.Blocked);
        return owner.SendAsync(new BlockEvent(new BlockEventCaseSuccess(new(Listed(other)))));
    }

    public static Task IgnoreAsync(GameSession owner, IgnoreRequest request)
    {
        long me = owner.AccountId, other = SocialLookup.Account(request.PlayerSearch);
        if (Refusal(me, other, Contacts.IsIgnored(me, other), false) is { } reason)
            return owner.SendAsync(new IgnoreEvent(new IgnoreEventCaseError(new(reason))));
        Contacts.Ignore(me, other);
        return owner.SendAsync(new IgnoreEvent(new IgnoreEventCaseSuccess(new(Listed(other)))));
    }

    public static async Task RemoveContactAsync(GameSession owner, FriendDeleteRequest request)
    {
        long other = request.AccountId;
        bool mutual = Contacts.AreMutual(owner.AccountId, other);
        if (!Contacts.Remove(owner.AccountId, other, Contacts.Contact)) return;
        await owner.SendAsync(new FriendDeletionResultEvent(true, SocialLookup.Tag(other)));
        if (mutual) await FriendListService.Live.RefreshOfAsync(other);
    }

    public static Task UnblockAsync(GameSession owner, UnBlockRequest request)
        => Contacts.Remove(owner.AccountId, request.AccountId, Contacts.Blocked)
            ? owner.SendAsync(new UnBlockEvent(new UnBlockEventCaseSuccess(new(SocialLookup.Tag(request.AccountId)))))
            : Task.CompletedTask;

    public static Task UnignoreAsync(GameSession owner, UnIgnoreRequest request)
        => Contacts.Unignore(owner.AccountId, request.AccountId)
            ? owner.SendAsync(new UnIgnoreEvent(new UnIgnoreEventCaseSuccess(new(SocialLookup.Tag(request.AccountId)))))
            : Task.CompletedTask;

    public static Task AnnouncePresenceAsync(long accountId) => FriendListService.Live.AnnouncePresenceAsync(accountId);

    public static async Task LeftAsync(long accountId)
    {
        if (accountId <= 0) return;
        if (!SessionRegistry.HasConnected(accountId)) Contacts.ForgetSession(accountId);
        try { await AnnouncePresenceAsync(accountId); }
        catch (Exception ex) { Console.WriteLine($"[Friends] Could not tell the friends of {accountId} he left: {ex.Message}"); }
    }

    public static int MutualPlaying(long accountId) => accountId <= 0 ? 0 : Contacts.ContactsOf(accountId)
        .Count(other => Contacts.IsContact(other, accountId) && SocialLookup.Playing(other) != null);

    public static async Task OnWorldEntryAsync(GameSession session)
    {
        long account = session.AccountId;
        if (account <= 0) return;
        TextInformationEvent? warning = null;
        foreach (long other in Contacts.ContactsOf(account))
        {
            if (other == account || !Contacts.IsContact(other, account) || !Contacts.WarnsOnConnection(other)) continue;
            var friend = SocialLookup.Playing(other);
            if (friend == null) continue;
            warning ??= InfoMessages.Message(FriendOnline, HouseHandler.AccountTagOf(account).Name,
                session.State.CharacterName ?? "", session.CharacterId.ToString());
            await friend.SendAsync(warning);
        }
    }
}