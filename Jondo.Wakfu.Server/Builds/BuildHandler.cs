using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Builds;

/// <summary>Keeps the builds as the players leave them, once it is sure that they can be so.</summary>
public sealed class BuildHandler(ItemHandler items, Population population, Action<string> log)
{
    /// <summary>From which level there can be more than one build.</summary>
    private const int MoreFrom = 50;
    private const int LongestName = 64;

    public SpellBook? Spells { get; set; }
    public AbilityBook? Abilities { get; set; }
    public Challengers? Challengers { get; set; }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["BuildSaveRequest"] = (client, body) => SaveAsync(client, BuildSaveRequest.Read(body));
        handlers["BuildUseRequest"] = (client, body) => UseAsync(client, BuildRequest.Read(body).Index);
        handlers["BuildDeleteRequest"] = (client, body) => DeleteAsync(client, BuildRequest.Read(body).Index);
        handlers["TakeOffAllRequest"] = (client, body) => TakeOffAllAsync(client, TakeOffAllRequest.Read(body).Uid);
    }

    private async Task SaveAsync(WakfuConnection client, BuildSaveRequest asked)
    {
        if (client.Character is not { } character || client.Builds is not { } builds || Spells is not { } spells || Abilities is not { } abilities)
            return;
        int level = Experience.LevelAt(character.Experience);
        Build? known = builds.Find(asked.Sheet.Index);
        BuildSaved result = items.IsBusy(client) || asked.Sheet.Index is < 0 or >= CharacterBuilds.Most || (known is null && level < MoreFrom)
            ? BuildSaved.NotAllowed : BuildSaved.Ok;
        if (result == BuildSaved.Ok && asked.Deck is { } deck && !SpellDeck.Allows(spells, character.Breed, level, deck))
            result = BuildSaved.WrongSpells;
        if (result == BuildSaved.Ok && asked.Points is { } points && !abilities.Allows(points, level))
            result = BuildSaved.WrongPoints;
        if (result == BuildSaved.Ok && asked.Sheet.Level != BuildSheet.OwnLevel && (asked.Sheet.Level < 1 || asked.Sheet.Level > level))
            result = BuildSaved.WrongLevel;
        if (result != BuildSaved.Ok)
        {
            log($"character {character.Id} cannot save build {asked.Sheet.Index}: {result}");
            await client.SendAsync(new BuildNow(character.Id, asked.Sheet.Index, result));
            return;
        }

        Build build = known ?? new Build(asked.Sheet.Index, asked.Sheet.Name);
        build = build with
        {
            Name = asked.Sheet.Name is { Length: > 0 and <= LongestName } name ? name : build.Name, Level = asked.Sheet.Level, Icon = asked.Sheet.Icon,
            Worn = asked.Worn is { } worn ? items.Wearable(client, worn, level) : build.Worn,
            Active = asked.Deck?.Active ?? build.Active, Passive = asked.Deck?.Passive ?? build.Passive, Mechanic = asked.Deck?.Mechanic ?? build.Mechanic,
            Points = asked.Points?.Where(each => each.Value > 0).ToDictionary() ?? build.Points,
        };
        if (asked.Worn is { } wanted && build.Worn.Count < wanted.Count)
            result = BuildSaved.SomeItemsLeftOut;
        if (!RoomFor(client, builds, build))
        {
            log($"character {character.Id} has no room for what build {build.Index} takes off");
            await client.SendAsync(new BuildNow(character.Id, build.Index, BuildSaved.WrongItems));
            return;
        }

        IReadOnlyList<ItemChange> news = builds.Save(build);
        await TellAsync(client, character, builds, news, async () => await client.SendAsync(NowOf(character, level, build, result)));
        log($"character {character.Id} saves build {build.Index}: {build.Worn.Count} items, {build.Points.Values.Sum()} points");
    }

    /// <summary>Whether the bags can take what no build would have any more.</summary>
    private static bool RoomFor(WakfuConnection client, CharacterBuilds builds, Build build)
    {
        if (client.Belongings is not { } belongings)
            return true;
        HashSet<long> wanted = [.. builds.All.Where(each => each.Index != build.Index).Append(build).SelectMany(each => each.Worn.Values)];
        int back = belongings.Equipment.Count(item => !wanted.Contains(item.Uid)), gone = wanted.Count(uid => belongings.Find(uid) is { Bag: > 0 });
        return back <= belongings.FreePlaces + gone;
    }

    private BuildNow NowOf(WakfuCharacter character, int level, Build build, BuildSaved result) => new(character.Id, build.Index, result)
    {
        Sheet = build.Sheet, Worn = build.Equipment, Deck = SpellDeck.Of(Spells!, character.Breed, level, build), Points = build.Aptitudes,
    };

    /// <summary>Tells a player what has moved with a change of its builds, and those around what it wears now.</summary>
    private async Task TellAsync(WakfuConnection client, WakfuCharacter character, CharacterBuilds builds, IReadOnlyList<ItemChange> news, Func<Task> change)
    {
        // The equipment goes first: the client looks there for whatever a build wears.
        await client.SendAsync(ItemHandler.EquipmentOf(character.Id, client.Belongings));
        if (news.Count > 0)
            await client.SendAsync(new InventoryChanges(news, Announced: false));
        await change();
        if (Challengers?.HealthOf(character, builds) is { } health)
            await client.SendAsync(new HealthNow(character.Id, health, health));
        var seen = new WornSeen(character.Id, builds.Seen);
        await client.SendAsync(seen);
        await population.TellAroundAsync(client, seen);
        await Dressed(client);
    }

    /// <summary>What it wears now may be another pet or another mount.</summary>
    public Func<WakfuConnection, Task> Dressed { get; set; } = _ => Task.CompletedTask;

    /// <summary>Something of what it wears is better or worse than it was: its client adds all of it up again.</summary>
    public Task TellAgainAsync(WakfuConnection client) => client is not { Character: { } character, Builds: { } builds } || Spells is null || items.IsBusy(client) ? Task.CompletedTask
        : TellAsync(client, character, builds, [], () => client.SendAsync(NowOf(character, Experience.LevelAt(character.Experience), builds.Current, BuildSaved.Ok)));

    private async Task UseAsync(WakfuConnection client, int index)
    {
        if (client.Character is not { } character || client.Builds is not { } builds || items.IsBusy(client) || !builds.Use(index))
            return;
        await TellAsync(client, character, builds, [], () => client.SendAsync(new BuildInUse(character.Id, index)));
    }

    private async Task DeleteAsync(WakfuConnection client, int index)
    {
        if (client.Character is not { } character || client.Builds is not { } builds)
            return;
        IReadOnlyList<ItemChange>? news = items.IsBusy(client) ? null : builds.Delete(index);
        if (news is null)
            await client.SendAsync(new BuildGone(character.Id, index, Failed: true));
        else
            await TellAsync(client, character, builds, news, () => client.SendAsync(new BuildGone(character.Id, index, Failed: false)));
    }

    private async Task TakeOffAllAsync(WakfuConnection client, long uid)
    {
        if (client.Character is not { } character || client.Builds is not { } builds || items.IsBusy(client) || client.Belongings?.FreePlaces < 1)
            return;
        await TellAsync(client, character, builds, builds.TakeOff(uid),
            () => client.SendAsync(new WornInNone(character.Id, uid, [.. builds.All.Select(build => build.Equipment)])));
    }
}
