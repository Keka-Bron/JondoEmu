using System.Text.RegularExpressions;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Companions;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Items;

/// <summary>What the items of the bags do when somebody uses them: they teach, open, give or take somewhere.</summary>
public sealed partial class ItemUses(ItemHandler items, LooksHandler looks, QuestHandler quests, CraftHandler crafts, CompanionHandler companions, RanchHandler ranches, WorldEntry worlds, Action<string> log)
{
    /// <summary>What an item does, by the client's numbers. Those that are not here nobody does yet.</summary>
    internal static class Use
    {
        public const int Seed = 2, Script = 3, Scene = 7, Kamas = 8, Teleport = 9, Title = 10, Emote = 13, DoEmote = 17, Quest = 18, Merge = 20, HavenBagLook = 21, Experience = 23, SplitSet = 26,
            LootList = 28, Home = 31, Restat = 33, Dig = 34, Items = 36, Bomb = 38, Companion = 39, Change = 43, Recipe = 53, Recipes = 55, Convert = 57, Cosmetic = 59, Furniture = 61, Creature = 62, RanchBuilding = 63;
    }

    /// <summary>How many numbers there are, in what teaches of the ranches, before the list of what it is about.</summary>
    private const int ListedAfter = 2;

    private IReadOnlyDictionary<int, LootList> _loot = new Dictionary<int, LootList>();
    private IReadOnlyDictionary<int, Recipe> _recipes = new Dictionary<int, Recipe>();
    private IReadOnlySet<int> _scripts = new HashSet<int>();

    /// <summary>Tells something to those who see somebody.</summary>
    public Func<WakfuConnection, IToClient, Task> TellAround { get; init; } = (_, _) => Task.CompletedTask;

    /// <summary>The scene of the scrolls that leave a nation: its script says what for, and its second moment tells the player.</summary>
    private const int Neutral = 2318, IsNeutral = 19332;

    /// <summary>Makes somebody neutral again.</summary>
    public Func<WakfuConnection, Task> LeaveNation { get; set; } = _ => Task.CompletedTask;

    /// <summary>Takes somebody to the statue it comes back to life at.</summary>
    public Func<WakfuConnection, Task> GoHome { get; init; } = _ => Task.CompletedTask;

    /// <summary>Does away with the monsters around somebody, as far as so many cells.</summary>
    public Func<WakfuConnection, int, Task> Blast { get; init; } = (_, _) => Task.CompletedTask;

    /// <summary>Gives one of its characters back all the points of its characteristics; null when none has been given out.</summary>
    public Func<WakfuConnection, long, Func<Task>?> GivePointsBack { get; init; } = (_, _) => null;

    /// <summary>Takes somebody to where characters are made, with what it may change; see <see cref="LookChange"/>.</summary>
    public Func<WakfuConnection, int, Task> ChangeLook { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Told of each thing that has been used, for the stories.</summary>
    public Func<WakfuConnection, int, Task> Story { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>What each kind of change lets one do, in the client's order: everything, the breed, the sex, the look, the colours and the name.</summary>
    private static readonly int[] Changes =
    [
        LookChange.Everything, LookChange.NewBreed, LookChange.Sex | LookChange.Colour | LookChange.Look, LookChange.Colour | LookChange.Look, LookChange.Colour, LookChange.Name,
    ];

    public void UseClient(string folder) => (_loot, _recipes, _scripts) = (LootList.All(folder), Recipe.All(folder), Activable.Scripts(folder, Activable.OfItems));

    /// <summary>
    /// A firework, a balloon, a smoke bomb: a script of the client that waits for the server, and whose row says whether all around see it. It
    /// has the cell it goes off at by name: the one the player has chosen, or its own when it is not asked for one or that is out of sight.
    /// </summary>
    private async Task ScriptAsync(WakfuConnection client, ItemAction action, (int X, int Y, short Altitude)? chosen)
    {
        if (client.Character is not { Place: var at } character)
            return;
        if (chosen is { } there && Population.InSight(at, at with { X = there.X, Y = there.Y }))
            at = at with { X = there.X, Y = there.Y, Altitude = there.Altitude };
        var script = new ItemScript(action.Id, character.Id, (at.X, at.Y, at.Altitude));
        await client.SendAsync(script);
        if (action.Values is [var around, ..] && bool.TryParse(around, out bool all) && all)
            await TellAround(client, script);
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers) => handlers["ItemUseRequest"] = (client, body) => UseAsync(client, ItemUseRequest.Read(body));

    private async Task UseAsync(WakfuConnection client, ItemUseRequest asked)
    {
        // Its client offers what is in the bags of the heroes too, and it is the one that has it who uses it.
        if (client is not { Character: { } character } || items.With(client, asked.Uid) is not { } belongings || belongings.Find(asked.Uid) is not { Bag: > 0 } item
            || belongings.KindOf(item) is not { } kind || kind.Actions.FirstOrDefault(action => action.Id == asked.Action) is not { } action)
            return;
        if (items.IsBusy(client) || !quests.Allows(client, belongings.Owner, action.Criterion))
        {
            log($"character {character.Id} cannot use item {kind.Id} now");
            return;
        }

        if (action.Kind == Use.Seed)
        {
            if (NumbersOf(action).ToArray() is [var gesture, var craft, var level, var resource])
                await crafts.PlantAsync(client, new Seed(item.Uid, craft, level, resource, gesture), asked.Cell.X, asked.Cell.Y);
            return;
        }

        // What only grows in some places is not used up until it is in the ground. The shovels go through here to no end: where the treasures are nobody knows.
        if (action.Kind == Use.Dig && NumbersOf(action).ToArray() is [var way, var milliseconds])
        {
            if (Holds(client, kind.ToUse))
                await crafts.BuryAsync(client, item.Uid, kind.Id, way, milliseconds, asked.Cell.X, asked.Cell.Y);
            else
                log($"character {character.Id} does not know enough to use item {kind.Id}");
            return;
        }

        if ((Prepare(client, belongings.Owner, item, kind, action, asked.At) ?? (quests.Wants(client, kind.Id) ? () => Task.CompletedTask : null)) is not { } use)
        {
            log($"character {character.Id}: use {action.Kind} of item {kind.Id} does nothing");
            return;
        }

        int taken = action.Kind == Use.Merge ? Math.Max(1, NumbersOf(action).FirstOrDefault()) : action.Consumes ? 1 : 0;
        if (item.Quantity < taken)
            return;
        if (taken > 0)
            await client.SendAsync(new InventoryChanges(belongings.Remove(item.Uid, taken), Announced: false));
        await use();
        await quests.UsedItemAsync(client, kind.Id);
        if (action.Kind == Use.Merge)
            await quests.MergedAsync(client, kind.Id);
        await Story(client, kind.Id);
    }

    /// <summary>What a use would do; null when it would do nothing, and then the item stays.</summary>
    /// <param name="user">Which of the characters of the player uses it.</param>
    /// <param name="chosen">Where, when it asks for a cell.</param>
    private Func<Task>? Prepare(WakfuConnection client, long user, OwnedItem item, Item kind, ItemAction action, (int X, int Y, short Altitude)? chosen)
    {
        int[] numbers = [.. NumbersOf(action)];
        int first = numbers.FirstOrDefault();
        return action.Kind switch
        {
            Use.Scene when first == Neutral && user == client.Character?.Id && client.Character.Nation != 0 && Holds(client, kind.ToUse) => async () =>
            {
                await LeaveNation(client);
                await client.SendAsync(new SceneMoment(Neutral, IsNeutral));
            },
            Use.Script when _scripts.Contains(action.Id) => () => ScriptAsync(client, action, chosen),
            Use.Kamas when first > 0 => () => items.PayAsync(client, first),
            // Its client says so of the pacts: no items that take one somewhere, but for the potion that takes it home, which is another use.
            Use.Teleport when client.Pact == Pact.None && Place.Read(action.Values) is { } place => () => worlds.TravelAsync(client, place),
            Use.Title when !looks.Knows(client, CosmeticKind.Title, first) => () => looks.LearnAsync(client, CosmeticKind.Title, first),
            Use.Emote when !looks.KnowsEmote(client, first) => () => looks.LearnEmoteAsync(client, first),
            Use.DoEmote when first > 0 => () => looks.DoAsync(client, first),
            Use.Home => () => GoHome(client),
            Use.Restat => GivePointsBack(client, user),
            Use.Bomb when first > 0 => () => Blast(client, first),
            Use.Quest when quests.QuestionsOf(client)?.Has(first) == false => () => quests.StartAsync(client, first),
            Use.HavenBagLook when !looks.Knows(client, CosmeticKind.HavenBag, first) => () => looks.LearnAsync(client, CosmeticKind.HavenBag, first),
            Use.Cosmetic when !looks.Knows(client, (CosmeticKind)first, kind.Id) => () => looks.LearnAsync(client, (CosmeticKind)first, kind.Id),
            Use.Experience when first > 0 => () => quests.EarnAsync(client, user, first),
            Use.Merge when numbers.Length > 1 => () => GiveAsync(client, user, [(numbers[1], 1)]),
            Use.Change when user == client.Character?.Id && Changes.ElementAtOrDefault(first) is > 0 and var what && Holds(client, kind.ToUse)
                && ((what & LookChange.Breed) == 0 || client.Character?.Breed != Lineage.Breed) => () => ChangeLook(client, what),
            Use.Companion when companions.HasRoomFor(client, first) => () => companions.AddAsync(client, first, item.Companion ?? numbers.Skip(1).LastOrDefault()),
            Use.SplitSet when items.Book?.Sets.GetValueOrDefault(first) is { } set => () => GiveAsync(client, user, [.. set.Items.Select(each => (each, 1))]),
            Use.LootList when _loot.GetValueOrDefault(first) is { } list => () => GiveAsync(client, user, list.Draw(Random.Shared)),
            Use.Items when first > 0 => () => GiveAsync(client, user, [(first, Math.Max(1, numbers.ElementAtOrDefault(1)))]),
            Use.Convert when Pairs(action.Values) is { Count: > 0 } pairs => () => GiveAsync(client, user, pairs),
            Use.Recipe or Use.Recipes when numbers.Skip(1).Where(id => _recipes.ContainsKey(id) && !looks.KnowsRecipe(client, id)).ToArray() is { Length: > 0 } news =>
                async () =>
                {
                    foreach (int recipe in news)
                        await looks.LearnRecipeAsync(client, _recipes[recipe].Craft, recipe);
                },
            Use.Furniture when Pairs(action.Values) is var pieces && pieces.Any(piece => !looks.KnowsFurniture(client, piece.Item)) => () => looks.LearnFurnitureAsync(client, pieces.Select(piece => piece.Item)),
            Use.Creature when ranches.HasRoom(client) => () => ranches.AddAsync(client, [.. numbers.Skip(ListedAfter)]),
            Use.RanchBuilding when !ranches.Knows(client, numbers.Skip(ListedAfter)) => () => ranches.LearnAsync(client, numbers.Skip(ListedAfter)),
            _ => null,
        };
    }

    private bool Holds(WakfuConnection client, string criterion) => quests.QuestionsOf(client)?.Holds(criterion) != false;

    private async Task GiveAsync(WakfuConnection client, long user, IReadOnlyList<(int Item, int Quantity)> all)
    {
        foreach (var (item, quantity) in all)
            await items.GiveToAsync(client, user, item, quantity);
    }

    internal static IEnumerable<int> NumbersOf(ItemAction action) => action.Values.SelectMany(value => Number().Matches(value)).Select(match => int.Parse(match.Value));

    /// <summary>The model of each piece of furniture, by the item it is known as.</summary>
    public static IReadOnlyDictionary<int, int> FurnitureOf(IEnumerable<Item> all)
    {
        Dictionary<int, int> models = [];
        foreach (var (item, model) in all.SelectMany(item => item.Actions).Where(action => action.Kind == Use.Furniture).SelectMany(action => Pairs(action.Values)))
            models.TryAdd(item, model);
        return models;
    }

    /// <summary>The items an item becomes, written as <c>{item:quantity,item:quantity}</c>.</summary>
    private static List<(int Item, int Quantity)> Pairs(IReadOnlyList<string> values) => values.Count == 0 ? []
        : [.. Pair().Matches(values[0]).Select(match => (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)))];

    [GeneratedRegex(@"-?\d{1,9}")]
    private static partial Regex Number();

    [GeneratedRegex(@"(\d{1,9}):(\d{1,9})")]
    private static partial Regex Pair();
}
