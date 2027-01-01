using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Looks;

namespace Jondo.Wakfu.Server;

/// <summary>The choice screen: the list of the account, and making, deleting, sorting and choosing a character.</summary>
public sealed class CharacterHandler(
    WakfuSettings settings, IWakfuCharacters characters, IWakfuBuilds builds, IWakfuShortcuts shortcuts, WorldEntry world, ItemHandler items, LooksHandler looks, Action<string> log)
{
    private const int SuggestedNames = 10;

    /// <summary>What else its client has to know of the account before it chooses.</summary>
    public Func<WakfuConnection, Task> Telling { get; set; } = _ => Task.CompletedTask;

    private static class CreationCode
    {
        public const int Done = 0;
        public const int NameTaken = 102;
        public const int InvalidName = 103;
        public const int TooMany = 104;
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["CharacterNameSuggestionsRequest"] = SuggestAsync;
        handlers["CharacterCreationRequest"] = CreateAsync;
        handlers["CharacterDeletionRequest"] = DeleteAsync;
        handlers["CharacterOrderSaveRequest"] = SortAsync;
        handlers["CharacterSwapRequest"] = SwapAsync;
        handlers["CharacterSelectionRequest"] = SelectAsync;
    }

    /// <summary>Somebody in the world is taken to where characters are made, to change of itself what it may.</summary>
    /// <param name="leaving">Takes it out of the world.</param>
    public async Task ChangeAsync(WakfuConnection client, int what, Func<Task> leaving)
    {
        if (client.Character is not { } character)
            return;
        await client.SendAsync(new LookChangeWait(what));
        await leaving();
        // Kept, so that one who is cut off in the middle goes on from the list.
        characters.Keep(character = (characters.Find(character.Id) ?? character) with { Change = what });
        await client.SendAsync(new LookChangeStarts(character.Id, character.Name, what));
    }

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>How many characters an account can have: those of the rules and those it has bought.</summary>
    private int Capacity(WakfuAccount account) => Math.Min(Shop.ShopWallet.MostSlots, settings.Rules().CharactersPerAccount +
        (settings.HasShop && !account.IsSimulated ? settings.Store?.Benefits(account.Id).Slots ?? 0 : 0));

    public async Task SendListAsync(WakfuConnection client, WakfuAccount account)
    {
        IReadOnlyList<WakfuCharacter> owned = characters.Of(account.Id);
        await client.SendAsync(new SystemConfiguration(Capacity(account)) { PreviewShop = settings.HasShop, Heroes = settings.Rules().HeroesTogether });
        await client.SendAsync(WorldEntry.ClockOf(settings.Rules().Calendar, Clock.GetUtcNow()));       // no pet nor mount can be read before it, and a breed looks at it there
        await looks.TellAsync(client);
        await Telling(client);
        await items.SendOutfitsAsync(client, owned);
        await client.SendAsync(new CharacterList([.. owned.Select(character => (WorldEntry.SheetOf(character) with { Worn = items.Seen(character) }).ForTheList())]));
    }

    private Task SuggestAsync(WakfuConnection client, WireReader body) =>
        client.SendAsync(new CharacterNameSuggestions(
            [.. Enumerable.Range(0, SuggestedNames).Select(_ => CharacterNames.MakeUp(Random.Shared, client.Language)).Distinct()]));

    private async Task CreateAsync(WakfuConnection client, WireReader body)
    {
        if (Choosing(client) is not { } account)
            return;

        CharacterCreationRequest request = CharacterCreationRequest.Read(body);
        (int code, WakfuCharacter? made) = characters.Of(account.Id).FirstOrDefault(each => each.Id == request.CharacterId && each.Change != 0) is { } old
            ? Remake(old, request) : Create(account, request);
        await client.SendAsync(new CharacterCreationResult(code));
        if (made is null)
        {
            log($"account {account.Id} could not make a character: code {code}");
            return;
        }

        // The client does not go back to the list: it waits for the world with the character it has just made.
        await PlayAsync(client, made);
    }

    private (int Code, WakfuCharacter? Made) Create(WakfuAccount account, CharacterCreationRequest request)
    {
        if (!CharacterNames.IsValid(request.Name))
            return (CreationCode.InvalidName, null);
        if (characters.Of(account.Id).Count >= Capacity(account))
            return (CreationCode.TooMany, null);

        WakfuCharacter? made = characters.Add(
            new WakfuCharacter(0, account.Id, request.Name, request.Breed, request.Appearance, request.Tutorial ? settings.Start : settings.StartWithoutTutorial)
            {
                Experience = Data.Experience.Of(Math.Max(request.Tutorial ? 1 : 6, settings.Rules().StartingLevel)),
            });
        return (made is null ? CreationCode.NameTaken : CreationCode.Done, made);
    }

    /// <summary>One that is made already takes of what it is asked for only what it may change.</summary>
    private (int Code, WakfuCharacter? Made) Remake(WakfuCharacter old, CharacterCreationRequest request)
    {
        bool May(int what) => (old.Change & what) != 0;
        string name = May(LookChange.Name) ? request.Name : old.Name;
        int breed = May(LookChange.Breed) ? request.Breed : old.Breed;
        if (!CharacterNames.IsValid(name))
            return (CreationCode.InvalidName, null);
        if (characters.IsTaken(name, old.Id))
            return (CreationCode.NameTaken, null);
        if (breed != old.Breed)
        {
            // Its spells are those of another breed: those of the new one start as they do for anybody. What it wears and its points stay.
            foreach (Build build in builds.Of(old.Id).Builds)
                builds.Save(old.Id, build with { Active = null, Passive = null, Mechanic = 0 });
            shortcuts.Change(old.Id, [.. shortcuts.Of(old.Id).Where(each => each.Value.Kind == Shortcut.OfSpell).Select(each => each.Key)], []);
        }

        WakfuCharacter made = old with { Name = name, Breed = breed, Change = 0, Appearance = May(LookChange.Sex | LookChange.Colour | LookChange.Look | LookChange.Breed) ? request.Appearance : old.Appearance };
        characters.Keep(made);
        log($"character {made.Id} has changed: breed {old.Breed} to {made.Breed}");
        return (CreationCode.Done, made);
    }

    private Task DeleteAsync(WakfuConnection client, WireReader body)
    {
        if (Choosing(client) is not { } account)
            return Task.CompletedTask;

        long id = CharacterDeletionRequest.Read(body).CharacterId;
        return client.SendAsync(new CharacterDeletionResult(id, characters.Delete(account.Id, id) ? 0 : 1));
    }

    private Task SortAsync(WakfuConnection client, WireReader body)
    {
        if (Choosing(client) is { } account)
            characters.Sort(account.Id, CharacterOrderSaveRequest.Read(body).Characters);
        return Task.CompletedTask;
    }

    /// <summary>Two characters change places in the list.</summary>
    private Task SwapAsync(WakfuConnection client, WireReader body)
    {
        (long one, long other) = (body.Long(), body.Long());
        if (Choosing(client) is not { } account)
            return Task.CompletedTask;
        List<long> order = [.. characters.Of(account.Id).Select(character => character.Id)];
        (int first, int second) = (order.IndexOf(one), order.IndexOf(other));
        if (first < 0 || second < 0)
            return client.SendAsync(new CharactersSwapped(false, one, 0, other, 0));
        (order[first], order[second]) = (other, one);
        characters.Sort(account.Id, order);
        return client.SendAsync(new CharactersSwapped(true, one, second, other, first));
    }

    private async Task SelectAsync(WakfuConnection client, WireReader body)
    {
        if (Choosing(client) is not { } account)
            return;

        long id = CharacterSelectionRequest.Read(body).CharacterId;
        if (characters.Of(account.Id).FirstOrDefault(character => character.Id == id) is not { } chosen)
        {
            await client.SendAsync(new CharacterSelectionResult(1));
            return;
        }

        await PlayAsync(client, chosen);
    }

    private async Task PlayAsync(WakfuConnection client, WakfuCharacter character)
    {
        await client.SendAsync(new CharacterSelectionResult(0));
        await world.EnterAsync(client, character);
    }

    /// <summary>The account of a client that is at the choice screen, and nobody else's.</summary>
    private static WakfuAccount? Choosing(WakfuConnection client) =>
        client is { InWorld: true, Character: null } ? client.Account : null;
}
