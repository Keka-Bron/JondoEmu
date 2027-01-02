using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What sets a deed of our stories off.</summary>
internal enum Cause { Reply, Welcome, Snare, Touch, Use, Act, Talk, Feat }

/// <summary>A way to something that a story does: what sets it off and what has to be so.</summary>
/// <param name="What">The number of the reply, or the welcome, snare, touch, person with its action, or feat itself.</param>
/// <param name="When">What has to hold, in the client's own words.</param>
/// <param name="Leaf">The deed itself, which may come after others.</param>
internal sealed record Route(Cause Cause, object What, string When, Deed Leaf)
{
    public IReadOnlyDictionary<int, int> Takes { get; init; } = new Dictionary<int, int>();
    public int Pays { get; init; }

    /// <summary>Whether a fight has to be lost on the way.</summary>
    public bool Loses { get; init; }

    public override string ToString() => What switch
    {
        int reply => $"reply {reply}",
        Welcome welcome => $"coming to {welcome.World}",
        Snare snare => $"snare {snare.World} {snare.X} {snare.Y}{(snare.Emote > 0 ? $" emote {snare.Emote}" : "")}",
        Touch touch => $"element {touch.Element}",
        ItemTouch use => $"using {use.Item}",
        (Npc npc, long action) => $"act {action} of {npc.Kind} at {npc.World} {npc.X} {npc.Y}",
        Feat feat => $"{feat.What} in {feat.World}",
        _ => Cause.ToString(),
    };
}

/// <summary>All that the client and our content say, as somebody who has to play it needs it.</summary>
internal sealed class StoryBook
{
    private static readonly Lazy<StoryBook?> _shipped = new(() => MapTests.Client is { } client ? new StoryBook(client, new WakfuSettings().ContentFolder) : null);
    public static StoryBook? Shipped => _shipped.Value;

    public const string Base = "base";

    /// <summary>What can be done with some things that make another when there are enough of them.</summary>
    public const int JoinsInto = 20;
    private const int AtOnce = 60;

    private StoryBook(string client, string folder)
    {
        (Client, Maps, Elements) = (client, new WorldMaps(client), new WorldElements(client));
        Dialogs = Dialog.All(client);
        Speakers = Dialogs.Values.Where(dialog => dialog.Speaker != 0 && dialog.When.Length > 0).ToLookup(dialog => dialog.Speaker);
        People = NpcContent.Load(folder);
        Quests = new QuestBook(Quest.All(client), Quest.Variables(client), QuestContent.Load(folder), People.Quests);
        SceneEnds = People.Deeds.Values.Concat(People.Snares.Select(each => each.Deed)).Concat(People.Feats.Select(each => each.Deed)).Concat(People.Touches.Select(each => each.Deed)).Concat(People.Welcomes.Select(each => each.Deed))
            .Concat(People.Npcs.SelectMany(npc => npc.Acts.Values))
            .SelectMany(deed => deed.All).Where(deed => deed.Scene.Count == 2 && deed.Then is not null)
            .GroupBy(deed => (deed.Scene[0], deed.Scene[1]))
            .ToDictionary(group => group.Key, group => group.Select(deed => deed.SceneDurationMs > 0 ? (int?)null
                : deed.SceneEnd > 0 ? deed.SceneEnd : deed.Scene[1]).Distinct().Single());
        Items = new ItemBook(client).Items;
        Monsters = Monster.All(client);
        Activables = Activable.All(client);
        Teleporters = Teleporter.All(client);
        Routes = [.. RoutesOf(People)];
        Holders = Dialogs.Values.SelectMany(dialog => dialog.Replies.Select(reply => (reply.Id, Dialog: dialog.Id))).ToLookup(each => each.Id, each => each.Dialog);
        ToGoal = Routes.SelectMany(route => route.Leaf.Goals.Select(goal => (goal, route))).ToLookup(each => each.goal, each => each.route);
        ToQuest = Routes.SelectMany(route => route.Leaf.Quests.Select(quest => (quest, route))).ToLookup(each => each.quest, each => each.route);

        List<(long World, WorldElement Element)> all = [];
        foreach (long world in Elements.Worlds())
            all.AddRange(Elements.Of(world).Values.Select(element => (world, element)));
        Where = all.DistinctBy(each => each.Element.Id).ToDictionary(each => each.Element.Id);
        Rifts = Rift.All(client).Values.Select(rift => rift.World).ToHashSet();
        ActivableElements = [.. all.Where(each => each.Element.Kind == ElementKind.Activable && Activables.ContainsKey(NumberOf(each.Element)))];
        ILookup<int, (int, ActivableStep Step, ActivableGroup Group)> steps = Activables.Values.SelectMany(each => each.Actions.SelectMany(action => action.Groups)
            .SelectMany(group => group.Steps.Select(step => (each.Id, step, group)))).ToLookup(each => each.Id);
        List<(WorldElement Element, ActivableStep Step, ActivableGroup Group)> things = [.. ActivableElements.SelectMany(each => steps[NumberOf(each.Element)].Select(step => (each.Element, step.Step, step.Group)))];
        IReadOnlyDictionary<int, LootList> lists = LootList.All(client);
        ByScript = things.Where(each => each.Step.Effect is ActivableEffect.Script or ActivableEffect.LootList or ActivableEffect.Item or ActivableEffect.Scenario)
            .SelectMany(each => (each.Step.Effect == ActivableEffect.Scenario || each.Step.Id == 1459 ? Server.Quests.DeviceHandler.GuardedGoals(each.Step) : each.Step.Goals).Select(goal => (goal, each.Element, When: Both(each.Group.When, each.Step.When)))).ToLookup(each => each.goal, each => (each.Element, each.When));
        Boards = things.Where(each => each.Step.Effect == ActivableEffect.Contracts).ToLookup(each => First(each.Step), each => (each.Element, When: Both(each.Group.When, each.Step.When)));
        QuestThings = things.Where(each => each.Step.Effect == ActivableEffect.Quest).ToLookup(each => First(each.Step), each => (each.Element, When: Both(each.Group.When, each.Step.When)));
        ItemThings = things.Where(each => each.Step.Effect is ActivableEffect.Item or ActivableEffect.LootList)
            .SelectMany(each => (each.Step.Effect == ActivableEffect.Item ? [First(each.Step)] : lists.GetValueOrDefault(First(each.Step))?.Entries.Select(entry => entry.Item) ?? [])
                .Select(item => (item, each.Element, When: Both(each.Group.When, each.Step.When)))).ToLookup(each => each.item, each => (each.Element, each.When));

        Chests = all.Where(each => each.Element.Kind == ElementKind.LootChest).ToLookup(each => NumberOf(each.Element), each => each.Element);
        ChestKinds = LootChest.All(client);
        Piles = all.Where(each => each.Element.Kind == ElementKind.LootChest && MachineHandler.Named.ContainsKey(NumberOf(each.Element))).ToLookup(each => MachineHandler.Named[NumberOf(each.Element)], each => each.Element);
        Recipes = Recipe.All(client).Values.SelectMany(recipe => recipe.Products.Select(product => (product.Item, recipe))).ToLookup(each => each.Item, each => each.recipe);
        Tables = CraftTable.All(client);
        Sources = [.. ItemThings.Select(each => each.Key), .. Monsters.Values.SelectMany(monster => monster.Drops).Select(drop => drop.Item), .. Recipes.Select(each => each.Key),
            .. lists.Values.SelectMany(list => list.Entries).Select(entry => entry.Item), .. Routes.SelectMany(route => route.Leaf.Gives.Keys), .. People.Finds.Select(find => find.Item),
            .. Items.Values.SelectMany(item => item.Actions).Where(action => action is { Kind: JoinsInto, Values.Count: > 1 }).Select(action => int.TryParse(action.Values[1], out int whole) ? whole : 0),
            .. Quests.Quests.Values.SelectMany(quest => quest.Rewards).Where(reward => reward.Kind == QuestReward.Item && reward.Values.Count > 0).Select(reward => reward.Values[0])];
        Areas = [.. MonsterArea.Load(folder)];
        Stories = Told(folder);
        HashSet<long> dungeons = [.. Dungeon.All(client).Values.Select(dungeon => dungeon.World)], busy = [.. People.Welcomes.Select(each => each.World), .. People.Snares.Select(each => each.World), .. Quests.Around.Select(each => each.Key), .. Quests.ByArriving.Select(each => each.Key), .. Quests.ByWorld.Select(each => each.Key)];
        Quiet = Elements.Worlds().Order().Where(world => !busy.Contains(world) && Maps.Exists(world) && !dungeons.Contains(world))
            .Select(world => (Place?)(Maps.MiddleOf(world) is var (x, y) ? Maps.Nearest(world, x, y, 20) : null)).First(place => place is not null)!.Value;
    }

    public string Client { get; }
    public WorldMaps Maps { get; }
    public WorldElements Elements { get; }
    public IReadOnlyDictionary<int, Dialog> Dialogs { get; }
    public ILookup<int, Dialog> Speakers { get; }
    public NpcContent People { get; }
    public QuestBook Quests { get; }
    public IReadOnlyDictionary<int, Item> Items { get; }
    public IReadOnlyDictionary<int, Monster> Monsters { get; }
    public IReadOnlyDictionary<int, Activable> Activables { get; }
    public IReadOnlyDictionary<int, Teleporter> Teleporters { get; }
    public IReadOnlyList<Route> Routes { get; }

    /// <summary>The dialogs that have each reply.</summary>
    public ILookup<int, int> Holders { get; }
    public ILookup<int, Route> ToGoal { get; }
    public ILookup<int, Route> ToQuest { get; }

    /// <summary>Every element by its number, and the things to use for a goal, a board, a quest or an item.</summary>
    public IReadOnlyDictionary<long, (long World, WorldElement Element)> Where { get; }
    public IReadOnlyList<(long World, WorldElement Element)> ActivableElements { get; }

    /// <summary>The worlds of the rifts, where the fight is begun by what is in them.</summary>
    public IReadOnlySet<long> Rifts { get; }
    public ILookup<int, (WorldElement Element, string When)> ByScript { get; }
    public ILookup<int, (WorldElement Element, string When)> Boards { get; }

    /// <summary>End signals by scene and starting moment. Timed continuations need no client signal.</summary>
    public IReadOnlyDictionary<(int Scene, int Moment), int?> SceneEnds { get; }
    public ILookup<int, (WorldElement Element, string When)> QuestThings { get; }
    public ILookup<int, (WorldElement Element, string When)> ItemThings { get; }

    /// <summary>What gives an item each time it is opened, and after a while gives it again.</summary>
    public ILookup<int, WorldElement> Piles { get; }

    /// <summary>The chests of the worlds by their kind, and what each kind asks for.</summary>
    public ILookup<int, WorldElement> Chests { get; }
    public IReadOnlyDictionary<int, LootChest> ChestKinds { get; }

    /// <summary>The goals, and the notes of the server, that come of clearing or digging something out of the ground: in which world and by which action.</summary>
    public static IReadOnlyDictionary<string, (long World, int Collect)> Digs { get; } = new Dictionary<string, (long, int)>(StringComparer.OrdinalIgnoreCase)
    {
        ["3105"] = (723, 1343), ["BontaExit"] = (713, 1347),
    };

    /// <summary>The goals that the server gives for using something that says nothing of them, and from where it is used.</summary>
    public static IReadOnlyDictionary<int, (long Element, int X, int Y)> Devices { get; } = new Dictionary<int, (long, int, int)>
    {
        [6741] = (27540, 3, -99), [3107] = (20428, 3, -19),
    };

    /// <summary>The items that come from somewhere.</summary>
    public HashSet<int> Sources { get; }
    public ILookup<int, Recipe> Recipes { get; }
    public IReadOnlyDictionary<int, CraftTable> Tables { get; }
    public IReadOnlyList<MonsterArea> Areas { get; }

    /// <summary>The quests of each story file; those of none, that our other content has, go under <see cref="Base"/>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<int>> Stories { get; }

    /// <summary>A place where nothing happens to anybody.</summary>
    public Place Quiet { get; }

    public static int NumberOf(WorldElement element) => int.TryParse(element.Parameter, out int number) ? number : 0;

    private static int First(ActivableStep step) => step.Parameters.Count > 0 && double.TryParse(step.Parameters[0], System.Globalization.CultureInfo.InvariantCulture, out double number) ? (int)number : 0;

    public static string Both(string one, string other) => one.Length == 0 ? other : other.Length == 0 ? one : $"({one}) and ({other})";

    private static IEnumerable<Route> RoutesOf(NpcContent people)
    {
        IEnumerable<(Cause, object, string, Deed)> roots =
        [
            .. people.Deeds.Select(each => (Cause.Reply, (object)each.Key, "", each.Value)),
            .. people.Welcomes.Select(each => (Cause.Welcome, (object)each, "", each.Deed)),
            .. people.Snares.Select(each => (Cause.Snare, (object)each, each.When, each.Deed)),
            .. people.Touches.Select(each => (Cause.Touch, (object)each, each.When, each.Deed)),
            .. people.Uses.Select(each => (Cause.Use, (object)each, each.When, each.Deed)),
            .. people.Npcs.SelectMany(npc => npc.Acts.Select(act => (Cause.Act, (object)(npc, act.Key), "", act.Value))),
            .. people.Npcs.Where(npc => npc.OnTalk is not null).Select(npc => (Cause.Talk, (object)(npc, OfTalk), "", npc.OnTalk!)),
            .. people.Feats.Select(each => (Cause.Feat, (object)each, each.When, each.Deed)),
        ];
        return roots.SelectMany(each => Under(new Route(each.Item1, each.Item2, each.Item3, each.Item4)));
    }

    private static IEnumerable<Route> Under(Route route)
    {
        Deed deed = route.Leaf;
        string before = route.When;
        Dictionary<int, int> takes = new(route.Takes);
        foreach (var (item, quantity) in deed.Takes)
            takes[item] = takes.GetValueOrDefault(item) + quantity;
        Route own = route with { When = Both(before, deed.When), Takes = takes, Pays = route.Pays + deed.Pays };
        yield return own;
        foreach (Deed next in new[] { deed.Then, deed.Won, deed.Over }.OfType<Deed>())
            foreach (Route each in Under(own with { Leaf = next }))
                yield return each;
        if (deed.Lost is { } lost)
            foreach (Route each in Under(own with { Leaf = lost, Loses = true }))
                yield return each;
        if (deed.Instead is { } instead)
            foreach (Route each in Under(route with { Leaf = instead, When = deed.When.Length > 0 ? Both(before, $"not ({deed.When})") : before }))
                yield return each;
    }

    /// <summary>All that a conversation may come to from a dialog.</summary>
    public IReadOnlySet<int> From(int dialog) => _from.GetOrAdd(dialog, first =>
    {
        HashSet<int> seen = [first];
        Queue<int> left = new(seen);
        while (left.TryDequeue(out int at))
            foreach (DialogReply reply in Dialogs.GetValueOrDefault(at)?.Replies ?? [])
                if (People.Replies.TryGetValue(reply.Id, out int next) && next != 0 && seen.Add(next))
                    left.Enqueue(next);
        return seen;
    });

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, IReadOnlySet<int>> _from = new();

    /// <summary>What somebody may begin with: the thing the client offers to do with it, and when.</summary>
    public IEnumerable<(long Action, int Dialog, string When)> OpeningsOf(Npc npc)
    {
        foreach (var (action, when) in OffersOf(npc))
        {
            if (npc.Actions.TryGetValue(action, out int asked))
            {
                yield return (action, asked, when);
                continue;
            }

            foreach (Saying says in npc.Says)
                yield return (action, says.Dialog, Both(when, says.When));
            foreach (Dialog dialog in npc.Dialogs.Select(each => Dialogs.GetValueOrDefault(each)).OfType<Dialog>().Concat(Speakers[npc.Kind]))
                yield return (action, dialog.Id, Both(when, dialog.When));
            if (npc.Dialog != 0)
                yield return (action, npc.Dialog, when);
        }
    }

    /// <summary>The ways in which its client lets somebody be talked to, and when.</summary>
    public IEnumerable<(long Action, string When)> OffersOf(Npc npc)
    {
        List<(long, string)> all = [.. (Monsters.GetValueOrDefault(npc.Kind)?.Actions ?? []).Where(action => action.Kind is MonsterAction.Script or MonsterAction.Talk && !npc.Acts.ContainsKey(action.Id)).Select(action => ((long)action.Id, action.When))];
        return all.Count > 0 ? all : [(OfNobody, "")];
    }

    /// <summary>To talk to somebody, by whichever of its actions does so.</summary>
    public const long OfTalk = -1;

    /// <summary>What is asked of those with whom the client offers nothing to do.</summary>
    public const long OfNobody = 1;

    private Dictionary<string, IReadOnlyList<int>> Told(string folder)
    {
        Dictionary<string, IReadOnlyList<int>> told = [];
        HashSet<int> known = [];
        bool IsQuest(int id) => Quests.Quests.GetValueOrDefault(id) is { Kind: >= 1 and <= 5, Goals.Count: > 0 } quest && quest.When.Trim() is not "False" && !System.Text.RegularExpressions.Regex.IsMatch(quest.When, @"^\s*False\s+and\b");
        foreach (string file in NpcContent.Stories(folder).Where(file => !Path.GetFileName(file).StartsWith("zz_", StringComparison.Ordinal))) // what goes with all of them is no story
        {
            NpcContent people = NpcContent.Read(file);
            QuestContent quests = System.Text.Json.JsonSerializer.Deserialize<QuestContent>(File.ReadAllText(file), System.Text.Json.JsonSerializerOptions.Web)!;
            Deed[] deeds = [.. RoutesOf(people with { Npcs = people.Npcs ?? [], Replies = people.Replies ?? new Dictionary<int, int>() }).Select(route => route.Leaf)];
            IEnumerable<int> goals = (quests.Goals?.Keys ?? []).Concat(quests.Ends?.Values ?? []).Concat(deeds.SelectMany(deed => deed.Goals));
            HashSet<int> all = [.. (quests.Starts?.Values ?? []).Concat(deeds.SelectMany(deed => deed.Quests)).Concat(goals.Where(Quests.OfGoal.ContainsKey).Select(goal => Quests.OfGoal[goal].Id)).Where(IsQuest)];
            all.ExceptWith(known);
            known.UnionWith(all);
            told[Path.GetFileNameWithoutExtension(file)] = InOrder(all);
        }

        int[] others = InOrder([.. Quests.Content.Goals.Keys.Concat(Quests.Content.Ends.Values).Where(Quests.OfGoal.ContainsKey).Select(goal => Quests.OfGoal[goal])
            .Where(quest => quest.Kind is Quest.Main or Quest.Secondary).Select(quest => quest.Id).Where(id => IsQuest(id) && !known.Contains(id))]);
        foreach (var (at, some) in others.Chunk(AtOnce).Index())
            told[$"{Base}_{at + 1:00}"] = some;
        // Keep the normal sample and named stories intact. In a full client survey also
        // exercise visible entries for which the server has no explicit story yet.
        var selection = Environment.GetEnvironmentVariable("JONDO_PLAY_STORIES");
        if (selection == "catalogue" || selection?.Split(',').Any(id => int.TryParse(id, out _)) == true)
        {
            HashSet<int> covered = [.. told.Values.SelectMany(ids => ids)];
            int[] remaining = InOrder([.. Quests.Quests.Values
                .Where(q => q.Visible && q.Kind is >= 1 and <= 5 && !covered.Contains(q.Id)).Select(q => q.Id)]);
            foreach (var (index, batch) in remaining.Chunk(AtOnce).Index())
                told.Add($"catalogue_{index + 1:00}", batch);
        }
        return told;
    }

    /// <summary>The easier ones first.</summary>
    private int[] InOrder(HashSet<int> quests) => [.. quests.OrderBy(id => Quests.Quests[id].Level).ThenBy(id => id)];
}
