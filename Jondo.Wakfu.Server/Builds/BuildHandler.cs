using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Builds;

/// <summary>Keeps the builds as the players leave them, once it is sure that they can be so.</summary>
public sealed partial class BuildHandler(ItemHandler items, Population population, Action<string> log)
{
    private const int LongestName = 64;

    public SpellBook? Spells { get; set; }

    /// <summary>Whether a player is taking its place in a fight, the last moment to change how it is played; and has the fight hear of it.</summary>
    public Func<WakfuConnection, bool> IsTakingPlace { get; set; } = _ => false;
    public Func<WakfuConnection, long, Task> RearmAsync { get; set; } = (_, _) => Task.CompletedTask;

    private bool IsTooLate(WakfuConnection client) => items.IsBusy(client) && !IsTakingPlace(client);
    public AbilityBook? Abilities { get; set; }
    public Challengers? Challengers { get; set; }

    /// <summary>How far a character has gone with each of the dragons, which is what some passives are earned by.</summary>
    internal Func<int, int>? LineagesOf(WakfuCharacter character) => Challengers?.LineagesOf(character.Id);

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["BuildSaveRequest"] = (client, body) => SaveAsync(client, BuildSaveRequest.Read(body));
        handlers["BuildUseRequest"] = (client, body) => UseAsync(client, BuildRequest.Read(body));
        handlers["BuildDeleteRequest"] = (client, body) => DeleteAsync(client, BuildRequest.Read(body));
        handlers["TakeOffAllRequest"] = (client, body) => TakeOffAllAsync(client, TakeOffAllRequest.Read(body));
    }

    /// <summary>Whose builds a player changes: those of the character it plays, or of a hero that goes along with it.</summary>
    internal sealed record Owner(WakfuCharacter Character, CharacterBuilds Builds, Belongings? Belongings, bool IsHero);

    /// <summary>The heroes with a player.</summary>
    public Func<WakfuConnection, IEnumerable<WakfuCharacter>> HeroesOf { get; set; } = _ => [];

    /// <summary>What a character has, if it is the one a player plays or one of its heroes.</summary>
    public Belongings? BagsOf(WakfuConnection client, long character) => Of(client, character)?.Belongings;

    /// <summary>What each character that a player leads has: the one it plays first, and then its heroes.</summary>
    public IEnumerable<Belongings> AllBagsOf(WakfuConnection client)
    {
        if (client.Belongings is { } own)
            yield return own;
        foreach (WakfuCharacter hero in HeroesOf(client))
            if (items.Of(hero) is { } belongings)
                yield return belongings;
    }

    internal Owner? Of(WakfuConnection client, long character)
    {
        if (client is { Character: { } own, Builds: { } builds } && own.Id == character)
            return new Owner(own, builds, client.Belongings, false);
        return HeroesOf(client).FirstOrDefault(hero => hero.Id == character) is { } hero && items.Of(hero) is { } belongings
            ? new Owner(hero, items.BuildsOf(hero, belongings), belongings, true) : null;
    }

    private async Task SaveAsync(WakfuConnection client, BuildSaveRequest asked)
    {
        if (Of(client, asked.CharacterId) is not { Character: var character, Builds: var builds } owner || Spells is not { } spells || Abilities is not { } abilities)
            return;
        int level = Experience.LevelAt(character.Experience);
        Build? known = builds.Find(asked.Sheet.Index);
        BuildSaved result = IsTooLate(client) ? BuildSaved.InFight
            : known is not null ? known.Stays && known.LevelToStay != asked.Sheet.Level ? BuildSaved.FixedLevel : BuildSaved.Ok
            : !IsOpen(character) ? BuildSaved.TooSoon : asked.Sheet.Index is < 1 or > sbyte.MaxValue || builds.Made >= CharacterBuilds.Most ? BuildSaved.CannotBeMade : BuildSaved.Ok;
        Task RefuseAsync(BuildSaved why) => client.SendAsync(NowOf(character, level, known ?? builds.Current, why)); // with how it still is, or the client goes on showing the other
        Build build = (known ?? new Build(asked.Sheet.Index, asked.Sheet.Name)) with { Level = asked.Sheet.Level };
        if (result == BuildSaved.Ok && asked.Sheet.Level != BuildSheet.OwnLevel && asked.Sheet.Level != known?.Level
            && (LevelBracket.Of(asked.Sheet.Level) is null || asked.Sheet.Level > level))
            result = BuildSaved.WrongLevel;
        int effectiveLevel = build.LevelAt(level);
        // A client that still shows what has not been earned is not refused for it: that alone is left out.
        if (asked.Deck is { } sent)
            asked = asked with { Deck = SpellDeck.WithoutUnearned(spells, character.Breed, sent, LineagesOf(character)) };
        if (result == BuildSaved.Ok && asked.Deck is { } deck && !SpellDeck.Allows(spells, character.Breed, effectiveLevel, deck, LineagesOf(character)))
            result = BuildSaved.WrongSpells;
        if (result == BuildSaved.Ok && !abilities.Allows(asked.Points ?? build.Points, effectiveLevel))
            result = BuildSaved.WrongPoints;
        // A level-only edit must not silently take off equipment the player did not submit.
        if (result == BuildSaved.Ok && asked.Worn is null && build.Worn.Count > 0
            && items.Wearable(owner.Belongings, build.Worn, effectiveLevel).Count != build.Worn.Count)
            result = BuildSaved.WrongItems;
        if (result != BuildSaved.Ok)
        {
            log($"character {character.Id} cannot save build {asked.Sheet.Index}: {result}");
            await RefuseAsync(result);
            return;
        }

        // The client offers what any of its characters has in its bags, and each item goes to whoever puts it on.
        List<Belongings> others = asked.Worn is null ? [] : [.. items.AllOf(client).Where(each => each.Owner != character.Id)];
        Belongings? LenderOf(long uid) => others.Find(each => each.Find(uid) is { Bag: > 0, Quantity: 1 } item && each.KindOf(item)?.IsOfOneCharacter != true);
        OwnedItem? Find(long uid) => owner.Belongings?.Find(uid) is { } own ? own is { Bag: >= OwnedItem.Worn } ? own : null : LenderOf(uid)?.Find(uid);

        build = build with
        {
            Name = asked.Sheet.Name is { Length: > 0 and <= LongestName } name ? name : build.Name, Icon = asked.Sheet.Icon,
            Worn = asked.Worn is { } worn ? items.Wearable(character.Id, Find, worn, effectiveLevel) : build.Worn,
            Active = asked.Deck?.Active ?? build.Active, Passive = asked.Deck?.Passive ?? build.Passive, Mechanic = asked.Deck?.Mechanic ?? build.Mechanic,
            Points = asked.Points?.Where(each => each.Value > 0).ToDictionary() ?? build.Points,
        };
        build = WithEmblem(owner.Belongings, build);
        if (!RoomFor(owner.Belongings, builds, build))
        {
            log($"character {character.Id} has no room for what build {build.Index} takes off");
            await RefuseAsync(BuildSaved.WrongItems);
            return;
        }

        List<ItemChange> news = [];
        foreach (var (position, uid) in build.Worn.Where(each => owner.Belongings?.Find(each.Value) is null).ToList())
            if (LenderOf(uid) is { } lender && owner.Belongings?.WearFrom(lender, uid) is { } gone)
                news.Add(gone);
            else
                build = build with { Worn = build.Worn.Where(each => each.Key != position).ToDictionary() };
        if (asked.Worn is { } wanted && wanted.Values.Except(build.Worn.Values).Any())
            result = BuildSaved.SomeItemsLeftOut;
        news.AddRange(builds.Save(build));
        await TellAsync(client, owner, news, async () =>
        {
            // Its client counts already what it could not put on. It only forgets it by playing another build while this one still has it.
            Build? other = result == BuildSaved.SomeItemsLeftOut && build.Index == builds.InUse ? builds.All.FirstOrDefault(each => each.Index != build.Index) : null;
            if (other is not null)
                await client.SendAsync(new BuildInUse(character.Id, other.Index));
            await client.SendAsync(NowOf(character, level, build, result));
            if (other is not null)
                await client.SendAsync(new BuildInUse(character.Id, build.Index));
        });
        await RearmAsync(client, character.Id);
        log($"character {character.Id} saves build {build.Index}: {build.Worn.Count} items, {build.Points.Values.Sum()} points");
    }

    /// <summary>What takes the points of all the builds of a character back; null when there are none, or it is too late.</summary>
    public Func<Task>? PointsBack(WakfuConnection client)
    {
        if (client is not { Character: { } character, Builds: { } builds } || items.IsBusy(client) || Spells is null || builds.All.All(build => build.Points.Count == 0))
            return null;
        return async () =>
        {
            int level = Experience.LevelAt(character.Experience);
            foreach (Build build in builds.All.Where(build => build.Points.Count > 0).ToList())
            {
                Build clear = build with { Points = new Dictionary<int, int>() };
                await TellAsync(client, new Owner(character, builds, client.Belongings, false), builds.Save(clear), () => client.SendAsync(NowOf(character, level, clear, BuildSaved.Ok)));
            }
            // Its client only works its health out again when it is told which build it plays.
            await TellAsync(client, new Owner(character, builds, client.Belongings, false), [], () => client.SendAsync(new BuildInUse(character.Id, builds.InUse)), same: true);
            log($"character {character.Id} has all its points back");
        };
    }

    /// <summary>Whether the bags can take what no build would have any more.</summary>
    private static bool RoomFor(Belongings? carried, CharacterBuilds builds, Build build)
    {
        if (carried is not { } belongings)
            return true;
        HashSet<long> wanted = [.. builds.All.Where(each => each.Index != build.Index).Append(build).SelectMany(each => each.Worn.Values)];
        int back = belongings.Equipment.Count(item => !wanted.Contains(item.Uid) && !LevelBracket.IsEmblem(item.Kind)), gone = wanted.Count(uid => belongings.Find(uid) is { Bag: > 0 });
        return back <= belongings.FreePlaces + gone;
    }

    private BuildNow NowOf(WakfuCharacter character, int level, Build build, BuildSaved result) => new(character.Id, build.Index, result)
    {
        Sheet = build.Sheet, Worn = build.Equipment, Deck = SpellDeck.Of(Spells!, character.Breed, level, build, LineagesOf(character)), Points = build.Aptitudes,
    };

    /// <summary>Tells a player what has moved with a change of its builds, and those around what it wears now.</summary>
    /// <param name="same">
    /// Its client has all the equipment already, as it is. While its sheet is open it works on the things it had when that was opened
    /// (dcP.ar): sent again they are other things, what is enchanted then is one of those, and the sheet goes back to the old ones.
    /// </param>
    private async Task TellAsync(WakfuConnection client, Owner owner, IReadOnlyList<ItemChange> news, Func<Task> change, bool same = false)
    {
        (WakfuCharacter character, CharacterBuilds builds, Belongings? belongings, bool isHero) = owner;
        // The equipment goes first: the client looks there for whatever a build wears.
        if (!same)
            await client.SendAsync(ItemHandler.EquipmentOf(character.Id, belongings));
        await ItemHandler.TellAsync(client, character.Id, news);
        await change();
        if (Challengers?.HealthOf(character, builds) is { } health)
            await client.SendAsync(new HealthNow(character.Id, health, health));
        var seen = new WornSeen(character.Id, builds.Seen);
        await client.SendAsync(seen);
        if (isHero)
        {
            await HeroChanged(client, character);
            return;
        }
        await population.TellAroundAsync(client, seen);
        await Dressed(client);
    }

    /// <summary>A following hero has a cached party sheet, unlike the player.</summary>
    public Func<WakfuConnection, WakfuCharacter, Task> HeroChanged { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>What it wears now may be another pet or another mount.</summary>
    public Func<WakfuConnection, Task> Dressed { get; set; } = _ => Task.CompletedTask;

    /// <summary>Something of what it wears is better or worse than it was: its client adds all of it up again.</summary>
    public Task TellAgainAsync(WakfuConnection client) => client is not { Character: { } character, Builds: { } builds } || Spells is null || items.IsBusy(client) ? Task.CompletedTask
        : TellAsync(client, new Owner(character, builds, client.Belongings, false), [], () => client.SendAsync(NowOf(character, Experience.LevelAt(character.Experience), builds.Current, BuildSaved.Ok)));

    private async Task UseAsync(WakfuConnection client, BuildRequest asked)
    {
        if (Of(client, asked.CharacterId) is not { } owner || IsTooLate(client) || !owner.Builds.Use(asked.Index))
            return;
        await PlayAsync(client, owner);
    }

    /// <summary>Tells a player which build one of its characters plays now.</summary>
    private async Task PlayAsync(WakfuConnection client, Owner owner)
    {
        Build build = owner.Builds.Current;
        await TellAsync(client, owner, [], () => client.SendAsync(new BuildInUse(owner.Character.Id, build.Index)), same: true);
        await RearmAsync(client, owner.Character.Id);
        log($"character {owner.Character.Id} plays build {build.Index} at level {build.LevelAt(Experience.LevelAt(owner.Character.Experience))}");
    }

    private async Task DeleteAsync(WakfuConnection client, BuildRequest asked)
    {
        if (Of(client, asked.CharacterId) is not { } owner)
            return;
        (long id, int index) = (owner.Character.Id, asked.Index);
        IReadOnlyList<ItemChange>? news = items.IsBusy(client) ? null : owner.Builds.Delete(index);
        if (news is null)
            await client.SendAsync(new BuildGone(id, index, Failed: true));
        else
            await TellAsync(client, owner, news, () => client.SendAsync(new BuildGone(id, index, Failed: false)));
    }

    private async Task TakeOffAllAsync(WakfuConnection client, TakeOffAllRequest asked)
    {
        if (Of(client, asked.CharacterId) is not { } owner || items.IsBusy(client) || owner.Belongings?.FreePlaces < 1)
            return;
        await TellAsync(client, owner, owner.Builds.TakeOff(asked.Uid),
            () => client.SendAsync(new WornInNone(owner.Character.Id, asked.Uid, [.. owner.Builds.All.Select(build => build.Equipment)])));
    }
}
