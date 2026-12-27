using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Social;

/// <summary>The contacts of the players: who is there, who comes and who goes.</summary>
public sealed class FriendHandler(IWakfuContacts store, IWakfuCharacters characters, Population population)
{
    private const int LongestNote = 255;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["AddFriendRequest"] = (client, body) => AddAsync(client, FriendRequests.ReadName(body));
        handlers["RemoveFriendRequest"] = RemoveAsync;
        handlers["AddIgnoredRequest"] = (client, body) => IgnoreAsync(client, FriendRequests.ReadName(body));
        handlers["RemoveIgnoredRequest"] = (client, body) => HearAgainAsync(client, body.Long());
        handlers["ContactNoteRequest"] = (client, body) =>
        {
            (string name, string note) = FriendRequests.ReadNote(body);
            if (client.Account is { } account && note.Length <= LongestNote && store.Of(account.Id).FirstOrDefault(each => each.Name == name) is { } contact)
                store.Note(account.Id, contact.AccountId, note);
            return Task.CompletedTask;
        };
    }

    private static Contact Sheet(WakfuCharacter character, bool online) => new(character.AccountId, character.Name)
    {
        Online = online, Breed = character.Breed, Experience = character.Experience,
    };

    /// <summary>What an account keeps, with whoever each one plays now, or played.</summary>
    private Contact Of(KeptContact kept) => Now(kept) with { Note = kept.Note };

    private Contact Now(KeptContact kept) =>
        population.Everybody().FirstOrDefault(each => each.Character?.AccountId == kept.AccountId) is { Character: { } playing } ? Sheet(playing, online: true)
        : characters.Of(kept.AccountId).FirstOrDefault(each => each.Name == kept.Name) is { } last ? Sheet(last, online: false) : new Contact(kept.AccountId, kept.Name);

    /// <summary>Somebody has just come in: it gets its contacts, and those who keep it hear of it.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client is not { Account: { } account, Character: not null } || client.Greeted)
            return;
        client.Greeted = true;
        Hush(client);
        ILookup<bool, Contact> kept = store.Of(account.Id).ToLookup(each => each.Ignored, Of);
        if (kept.Count > 0)
            await client.SendAsync(new ContactList([.. kept[false]], [.. kept[true]]));
        await ShowAsync(client);
    }

    /// <summary>Those who keep somebody hear of whom it plays.</summary>
    public Task ShowAsync(WakfuConnection client) => client is not { Account: { } account, Character: { } character } ? Task.CompletedTask
        : Population.TellAsync(KeepersOf(account.Id).Select(each => (each, (IToClient)new FriendOnline(Sheet(character, online: true)))));

    public Task LeaveAsync(WakfuConnection client) => client is not { Account: { } account, Character: { } character, Greeted: true } ? Task.CompletedTask
        : Population.TellAsync(KeepersOf(account.Id).Where(each => each != client).Select(each => (each, (IToClient)new FriendOffline(Sheet(character, online: false)))));

    private IEnumerable<WakfuConnection> KeepersOf(long accountId) =>
        population.Everybody().Where(each => each.Account is { } account && store.Of(account.Id).Any(kept => kept.AccountId == accountId && !kept.Ignored)).ToList();

    /// <summary>Somebody does not want to read another any more, friend or not.</summary>
    private Task IgnoreAsync(WakfuConnection client, string name)
    {
        if (client.Account is not { } account)
            return Task.CompletedTask;
        if (population.Named(name) is not { Character: { } found } || found.AccountId == account.Id)
            return client.SendAsync(new WhoIsResult(name, null));
        store.Keep(account.Id, new KeptContact(found.AccountId, found.Name, Ignored: true));
        Hush(client);
        return client.SendAsync(new IgnoredAdded(Sheet(found, online: true)));
    }

    /// <summary>What it ignores from now on, after any change of its contacts.</summary>
    private void Hush(WakfuConnection client) =>
        client.Ignored = store.Of(client.Account!.Id).Where(each => each.Ignored).Select(each => each.AccountId).ToHashSet();

    private Task HearAgainAsync(WakfuConnection client, long contact)
    {
        if (client.Account is not { } account || store.Of(account.Id).FirstOrDefault(each => each.AccountId == contact && each.Ignored) is not { } kept)
            return Task.CompletedTask;
        store.Drop(account.Id, contact);
        Hush(client);
        return client.SendAsync(new IgnoredRemoved(new Contact(contact, kept.Name)));
    }

    private Task AddAsync(WakfuConnection client, string name)
    {
        if (client.Account is not { } account)
            return Task.CompletedTask;
        if (population.Named(name) is not { Character: { } found } || found.AccountId == account.Id)
            return client.SendAsync(new WhoIsResult(name, null));
        store.Keep(account.Id, new KeptContact(found.AccountId, found.Name, Ignored: false));
        Hush(client);
        return client.SendAsync(new FriendAdded(Sheet(found, online: true)));
    }

    private Task RemoveAsync(WakfuConnection client, WireReader body)
    {
        if (client.Account is not { } account)
            return Task.CompletedTask;
        long contact = body.Long();
        store.Drop(account.Id, contact);
        Hush(client);
        return client.SendAsync(new FriendRemoved(contact));
    }
}
