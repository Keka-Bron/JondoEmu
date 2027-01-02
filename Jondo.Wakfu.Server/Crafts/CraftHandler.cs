using System.Runtime.CompilerServices;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>An item that can be put in the ground.</summary>
/// <param name="Item">Its number.</param>
/// <param name="Level">The craft level it wants.</param>
/// <param name="Kind">What grows from it.</param>
/// <param name="Gesture">How one seems to do it.</param>
public sealed record Seed(long Item, int Craft, int Level, int Kind, int Gesture);

/// <summary>Getting what the ground gives, making things with it, and what one learns with that.</summary>
public sealed partial class CraftHandler(IWakfuCrafts store, ItemHandler items, QuestHandler quests, Travels travels, Population population, LooksHandler looks, TimeProvider clock, Action<string> log)
{
    /// <summary>How much sooner than it should a client may say that something is over.</summary>
    internal const int Hurry = 300;

    /// <summary>
    /// How far one gets things from, in steps: the client goes to the nearest cell in a straight line from which it can, and a
    /// fisherman casts its line over two cells of water; everybody else stands beside (fCA.aaG).
    /// </summary>
    internal static int ReachOf(int craft) => craft == Fisherman ? 3 : 1;

    internal const int Fisherman = 75;

    private static bool IsAtHand(Place here, Place there, int craft) => here.IsWith(there)
        && Math.Abs((long)here.X - there.X) + Math.Abs((long)here.Y - there.Y) <= ReachOf(craft);

    /// <summary>The same from a monster, which may have gone on walking.</summary>
    private const int MonsterReach = 5;

    private const int MostTimes = 1000;

    /// <summary>Ours: how long a seed takes to be put in the ground, and how far from the player.</summary>
    private const int PlantingReach = 4;

    internal Func<Place, ResourceKind, HarvestConditions> Conditions { get; set; } = (_, _) => default;
    internal Func<WakfuConnection, int, LawKind, Task> Citizenship { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>Told of what is planted and of what is cut, for the gauge of who does it.</summary>
    internal Func<WakfuConnection, int, Task> Weighs { get; set; } = (_, _) => Task.CompletedTask;
    internal Func<int> PlantRoll { get; set; } = () => Random.Shared.Next(100);
    internal static int SeedTime(int level, int required) => 3000 - 50 * Math.Clamp(level - required, 0, 30);

    private static bool Within(Place here, Place there, int reach) => here.IsWith(there)
        && Math.Max(Math.Abs((long)here.X - there.X), Math.Abs((long)here.Y - there.Y)) <= reach;

    /// <summary>What somebody is doing.</summary>
    private sealed class Work
    {
        public GrowingResource? Resource { get; init; }
        public Collect? Collect { get; init; }
        public Recipe? Recipe { get; init; }

        /// <summary>Who makes it, when it is at the table of somebody else, and what each costs there.</summary>
        public WakfuConnection? Craftsman { get; init; }
        public int Fee { get; init; }
        public MonsterGroup? Group { get; init; }
        public WorldMonster? Monster { get; init; }
        public MonsterCollect Trap { get; init; }
        public Seed? Seed { get; init; }
        public Place Cell { get; init; }

        /// <summary>The item somebody puts in a cell where only that grows, and what it is.</summary>
        public (long Uid, int Kind)? Buried { get; init; }
        public int Gesture { get; init; }
        public long Table { get; init; }
        public int Left { get; set; }
        public DateTimeOffset Over { get; set; }
        public short Kind => Seed is not null ? Occupation.Planting
            : Buried is not null ? Occupation.Digging
            : Resource is not null ? Occupation.Collecting
            : Monster is not null ? Occupation.Trapping
            : Occupation.Making;
    }

    /// <summary>Whether somebody may plant and gather where it is.</summary>
    public Func<WakfuConnection, bool> MayTouch { get; set; } = _ => true;

    private readonly ConditionalWeakTable<WakfuConnection, Work> _works = [];
    private IReadOnlyDictionary<int, LootList> _loot = new Dictionary<int, LootList>();
    private IReadOnlyDictionary<int, Recipe> _recipes = new Dictionary<int, Recipe>();
    private IReadOnlyDictionary<int, CraftTable> _tables = new Dictionary<int, CraftTable>();

    public ResourceFields? Fields { get; private set; }

    public void UseClient(string folder, ResourceFields fields) =>
        (_loot, _recipes, _tables, Fields) = (LootList.All(folder), Recipe.All(folder), CraftTable.All(folder), fields);

    internal IReadOnlyCollection<Recipe> Recipes => [.. _recipes.Values];

    /// <summary>All that some monsters may leave, in a fight or once dead, and all that is gathered in the world.</summary>
    internal IReadOnlySet<int> FoundWith(IEnumerable<Monster> monsters)
    {
        HashSet<int> all = [], lists = [];
        void Open(LootList? list)
        {
            if (list is not null && lists.Add(list.Id))
                foreach (LootListEntry entry in list.Entries)
                    if (entry.List is null)
                        all.Add(entry.Item);
                    else
                        Open(entry.List);
        }

        foreach (Monster monster in monsters)
        {
            foreach (MonsterDrop drop in monster.Drops.Where(drop => !drop.Stele))
                if (drop.IsList)
                    Open(_loot.GetValueOrDefault(drop.Item));
                else
                    all.Add(drop.Item);
            foreach (MonsterCollect collect in monster.Collects)
                Open(_loot.GetValueOrDefault(collect.LootList));
        }

        foreach (Collect collect in (Fields?.Kinds ?? []).SelectMany(kind => kind.Steps.Values).SelectMany(step => step))
            Open(_loot.GetValueOrDefault(collect.LootList));
        return all;
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["CollectRequest"] = (client, body) => CollectAsync(client, CollectRequest.Read(body));
        handlers["MonsterCollectRequest"] = (client, body) => TrapAsync(client, MonsterCollectRequest.Read(body));
        handlers["MakeRequest"] = (client, body) => MakeAsync(client, MakeRequest.Read(body));
        handlers["FreeMakeRequest"] = MixAsync;
        AddForOthers(handlers);
        handlers["OccupationEndRequest"] = (client, body) =>
        {
            OccupationEndRequest ended = OccupationEndRequest.Read(body);
            return ended.Occupation switch
            {
                Occupation.Emoting or Occupation.Resting => looks.StopEmoteAsync(client, itKnows: true),
                Occupation.Sitting => GetUp(client, ended.State == OccupationEndRequest.Done),
                Occupation.Drawing => Drawn(client, ended.State == OccupationEndRequest.Done),
                _ => EndAsync(client, ended),
            };
        };
    }

    /// <summary>What the pact of a player leaves of something found for its own bags, and what it takes apart.</summary>
    public Func<WakfuConnection, int, int, Task<(int Own, int Apart)>> ShareAsync { get; set; } = (_, _, quantity) => Task.FromResult((quantity, 0));

    /// <summary>How many have touched something that takes some players together, and how many it takes; null once it is done, and for everything else.</summary>
    internal Func<WakfuConnection, GrowingResource, (int Have, int Need)?> Wants { get; set; } = (_, _) => null;

    /// <summary>Somebody has got something of a resource.</summary>
    public Func<WakfuConnection, GrowingResource, Task> Collected { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Something has come out of what was collected.</summary>
    public Func<WakfuConnection, int, Task> Found { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Somebody leaves its seat, slowly or at once.</summary>
    public Func<WakfuConnection, bool, Task> GetUp { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Somebody has taken all the time that a well or a chest asks for, or has left it.</summary>
    public Func<WakfuConnection, bool, Task> Drawn { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>The crafts of whoever has just come in, for its client.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (Fields is null || client.Account is not { } account)
            return;
        await client.SendAsync(
            new KnownCrafts(store.Of(account.Id), looks.RecipesOf(account.Id).Where(_recipes.ContainsKey).ToLookup(id => _recipes[id].Craft))
            {
                WorksForOthers = store.RulesOf(account.Id).GetValueOrDefault(ArtisanHandler.Itself).Works,
                Rules = store.RulesOf(account.Id).Where(rule => rule.Key != ArtisanHandler.Itself).ToDictionary(), Fees = store.FeesOf(account.Id),
            });
        await MeetCraftsmanAsync(client);
    }

    /// <summary>What there is of the ground in some squares of a world.</summary>
    public IEnumerable<IToClient> In(Place around, Func<Place, bool> where) =>
        Fields?.In(around).Where(each => each.Step != Resource.Taken && where(each.Place)).GroupBy(each => Scenery.SquareOf(each.Place))
            .Select(square => new ResourcesAppear(square.Key.X, square.Key.Y, [.. square.Select(each => each.Sheet)])) ?? [];

    public bool Has(WakfuConnection client, int craft) => store.Of(client.Account!.Id).ContainsKey(craft);

    /// <summary>A master teaches a craft to who has it not yet.</summary>
    public async Task TeachAsync(WakfuConnection client, int craft)
    {
        if (Has(client, craft))
            return;
        store.Add(client.Account!.Id, craft, 0);
        await client.SendAsync(new CraftLearnt(craft));
        log($"account {client.Account.Id} learns craft {craft}");
    }

    public int LevelOf(WakfuConnection client, int craft) => CraftExperience.LevelAt(store.Of(client.Account!.Id).GetValueOrDefault(craft));

    internal static bool CanClear(QuestLog? log, Place cell, int action) => (cell, action) switch
    {
        ({ World: 713, X: 11, Y: 3 }, 1346) => log != null && (log.Finished.ContainsKey(1631) || log.Variables.GetValueOrDefault("BontaGallery") >= 1),
        ({ World: 713, X: 18, Y: 7 }, 1346) => log != null && (log.Finished.ContainsKey(1631) || QuestHandler.NextRubble(log, cell)),
        ({ World: 713, X: 29, Y: 2 }, 1347) => log != null && (log.Finished.ContainsKey(1632) || log.Variables.GetValueOrDefault("BontaGallery") == 3),
        _ => true
    };

    private async Task CollectAsync(WakfuConnection client, CollectRequest asked)
    {
        await LeaveAsync(client);
        if (client is not { Character: { Place: var place } character, Account: not null } || Fields?.At(place with { X = asked.X, Y = asked.Y }) is not { } resource
            || resource.Kind.Steps.GetValueOrDefault(resource.Step)?.FirstOrDefault(each => each.Id == asked.Collect) is not { } collect)
            return;
        if (!CanClear(client.Quests, resource.Place, collect.Id) || !IsAtHand(place, resource.Place, collect.Craft) || (collect.Craft != 0 && LevelOf(client, collect.Craft) < collect.Level)
            || quests.QuestionsOf(client)?.Holds(collect.When) == false || !MayTouch(client) || !Has(client, collect) || !Fields.Hold(resource, client))
        {
            log($"character {character.Id} cannot get {asked.Collect} of the resource at {asked.X}, {asked.Y}");
            return;
        }

        int duration = collect.Craft != 0 && resource.Kind.Kind is (ResourceKind.Tree or ResourceKind.Crop or ResourceKind.Plant)
            && collect.Next is not (0 or Resource.Taken) && resource.Kind.Steps.ContainsKey(collect.Next)
            ? SeedTime(LevelOf(client, collect.Craft), collect.Level) : collect.Milliseconds;
        duration = AtSpeed(Faster(client, duration, EffectAction.GathersFaster, collect.Craft));
        _works.AddOrUpdate(client, new Work { Resource = resource, Collect = collect, Over = clock.GetUtcNow().AddMilliseconds(duration - Hurry) });
        var begins = new CollectStarts(character.Id, asked.X, asked.Y, collect.Craft, collect.Id, duration);
        await client.SendAsync(begins);
        await population.TellAroundAsync(client, begins);
    }

    /// <summary>Gets something of a monster that is about, or of the body of one: the server checks availability again at the end.</summary>
    private async Task TrapAsync(WakfuConnection client, MonsterCollectRequest asked)
    {
        await LeaveAsync(client);
        if (client is not { Character: { Place: var place } character, Account: not null } 
            || (population.Monsters?.OfActor(asked.Monster) ?? population.Monsters?.OfActor(asked.Monster, fallen: true)) is not { } group)
            return;
        WorldMonster monster = group.Monsters.First(each => each.Id == asked.Monster);
        MonsterCollect trap = monster.Kind.Collects.FirstOrDefault(each => each.Id == asked.Collect && each.IsOf(monster.Fallen));
        if (trap.Id == 0 || group.Fighting || population.Monsters!.IsSpent(monster, trap.Id) || !place.IsWith(monster.Place) || LevelOf(client, trap.Craft) < trap.Level
            || Math.Max(Math.Abs(place.X - monster.Place.X), Math.Abs(place.Y - monster.Place.Y)) > MonsterReach)
        {
            log($"character {character.Id} cannot get {asked.Collect} of monster {monster.Kind.Id}");
            return;
        }

        int duration = AtSpeed(trap.Milliseconds);
        _works.AddOrUpdate(client, new Work { Group = group, Monster = monster, Trap = trap, Over = clock.GetUtcNow().AddMilliseconds(duration - Hurry) });
        await TellAsync(client, new MonsterCollectStarts(character.Id, monster.Id, trap.Id, duration));
    }

    private async Task TrappedAsync(WakfuConnection client, MonsterGroup group, WorldMonster monster, MonsterCollect trap)
    {
        await population.TellAroundAsync(client, new MonsterCollectStarts(client.Character!.Id, monster.Id, trap.Id, 0) { State = Occupation.Ends });
        if (!Within(client.Character.Place, monster.Place, MonsterReach)
            || !await population.Monsters!.HarvestAsync(group, monster, trap.Id, Rules().GrowthBonusPercent))
            return;
        foreach (var (item, quantity) in _loot.GetValueOrDefault(trap.LootList)?.Draw(Random.Shared) ?? [])
            await items.GiveGatheredAsync(client, item, (await ShareAsync(client, item, More(client, trap.Craft, quantity))).Own, trap.Craft);
        await LearnAsync(client, trap.Craft, CraftExperience.Gain(LevelOf(client, trap.Craft), trap.Level, trap.Ratio));
        await quests.GatheredAsync(client, trap.Id);
    }

    private async Task MakeAsync(WakfuConnection client, MakeRequest asked, long? fee = null)
    {
        await LeaveAsync(client);
        if (client.Account is null || _recipes.GetValueOrDefault(asked.Recipe) is not { } recipe)
            return;
        int times = Math.Clamp(asked.Times, 1, MostTimes);
        byte? refusal = Refusal(client, recipe, fee, times, out WakfuConnection? craftsman);
        int level = LevelOf(craftsman ?? client, recipe.Craft);
        byte answer =
            travels.AtHand(client, asked.TableId) is not { Kind: ElementKind.CraftTable } element || !int.TryParse(element.Parameter, out int id)
                || _tables.GetValueOrDefault(id) is not { } table ? MakingAnswer.TooFar
            : table.Craft != recipe.Craft || (table.Recipes.Count > 0 && !table.Recipes.Contains(recipe.Id)) || level < recipe.Level ? MakingAnswer.NotOnThisTable
            : refusal is { } why ? why
            : quests.QuestionsOf(craftsman ?? client)?.Holds(recipe.When) == false ? MakingAnswer.UnknownRecipe
            : HasAll(client, recipe) ? MakingAnswer.Fine : MakingAnswer.BadIngredients;
        if (answer != MakingAnswer.Fine)
        {
            log($"character {client.Character?.Id} cannot make recipe {recipe.Id}: {answer}");
            await client.SendAsync(new MakingAnswer(answer, recipe.Craft, 0));
            return;
        }

        await BeginAsync(client, new Work { Recipe = recipe, Table = asked.TableId, Left = times, Craftsman = craftsman, Fee = (int)(fee ?? 0) });
    }

    /// <summary>The player puts things on a table without a recipe: if they are those of one, that is what it makes.</summary>
    private Task MixAsync(WakfuConnection client, WireReader body)
    {
        const byte unknown = 0xFF;                       // the client knows no recipe for them, and says what they are
        (long at, int wanted, byte how) = (body.Long(), body.Int(), body.Byte());
        Dictionary<int, int> put = [];
        while (body.Left >= 6)
        {
            int item = body.Int(), quantity = body.Short();
            if (quantity <= 0 || !put.TryAdd(item, quantity))
                return client.SendAsync(new MakingAnswer(MakingAnswer.BadIngredients, 0, 0));
        }
        if (body.Left != 0)
            return client.SendAsync(new MakingAnswer(MakingAnswer.BadIngredients, 0, 0));
        if (how == unknown)
            wanted = travels.AtHand(client, at) is { Kind: ElementKind.CraftTable } element && int.TryParse(element.Parameter, out int id) && _tables.GetValueOrDefault(id) is { } table
                && _recipes.Values.Where(recipe => recipe.Craft == table.Craft && (table.Recipes.Count == 0 || table.Recipes.Contains(recipe.Id)))
                    .FirstOrDefault(recipe => Ingredients(recipe) is { } parts && parts.Count == put.Count && parts.All(each => put.GetValueOrDefault(each.Key) == each.Value)) is { } found ? found.Id : 0;
        return wanted == 0 ? client.SendAsync(new MakingAnswer(MakingAnswer.UnknownRecipe, 0, 0)) : MakeAsync(client, new MakeRequest(at, wanted, 1));
    }

    internal static Dictionary<int, int>? Ingredients(Recipe recipe)
    {
        Dictionary<int, int> parts = [];
        foreach (var (item, quantity) in recipe.Ingredients)
        {
            int prior = parts.GetValueOrDefault(item);
            if (quantity <= 0 || prior > int.MaxValue - quantity)
                return null;
            parts[item] = prior + quantity;
        }
        return parts;
    }

    /// <summary>Its client counts what the heroes have too.</summary>
    private bool HasAll(WakfuConnection client, Recipe recipe) => Ingredients(recipe) is { } parts && items.Among(client, parts) is not null;

    private Task BeginAsync(WakfuConnection client, Work work)
    {
        int duration = Faster(work.Craftsman ?? client, (int)work.Recipe!.Milliseconds, EffectAction.MakesFaster, work.Recipe.Craft);
        work.Over = clock.GetUtcNow().AddMilliseconds(duration - Hurry);
        _works.AddOrUpdate(client, work);
        return client.SendAsync(new MakingBegins(work.Table, work.Recipe.Id, duration));
    }

    private async Task EndAsync(WakfuConnection client, OccupationEndRequest ended)
    {
        // A late completion or cancellation can belong to the previous occupation.
        if (!_works.TryGetValue(client, out Work? work) || ended.Occupation != work.Kind)
            return;
        if (ended.State != OccupationEndRequest.Done || clock.GetUtcNow() < work.Over || items.IsBusy(client)
            || client.Character is not { Place: var here }
            || ((work.Seed != null || work.Buried != null) && !Within(here, work.Cell, PlantingReach))
            || (work.Resource is { } held && (held.Taker != client || !IsAtHand(here, held.Place, work.Collect!.Craft)
                || Fields?.At(held.Place) != held || !held.Kind.Steps[held.Step].Contains(work.Collect!)
                || quests.QuestionsOf(client)?.Holds(work.Collect!.When) == false))
            || (work.Recipe is { } current && (travels.AtHand(client, work.Table) is not { Kind: ElementKind.CraftTable }
                || (work.Craftsman is { } host && HostOf(client).Craftsman != host)
                || LevelOf(work.Craftsman ?? client, current.Craft) < current.Level || quests.QuestionsOf(work.Craftsman ?? client)?.Holds(current.When) == false)))
        {
            await LeaveAsync(client);
            return;
        }

        _works.Remove(client);
        if (work.Seed is { } seed)
            await PlantedAsync(client, seed, work.Cell);
        else if (work.Buried is { } buried)
            await BuriedAsync(client, buried, work.Cell);
        else if (work is { Resource: { } resource, Collect: { } collect })
            await GetAsync(client, resource, collect);
        else if (work is { Group: { } group, Monster: { } monster })
            await TrappedAsync(client, group, monster, work.Trap);
        else if (work.Recipe is { } recipe)
            await MadeAsync(client, recipe, work);
    }

    /// <summary>Stops whatever somebody was doing, for nothing.</summary>
    public async Task LeaveAsync(WakfuConnection client)
    {
        if (!_works.TryGetValue(client, out Work? work))
            return;
        _works.Remove(client);
        if (work is { Resource: { } resource, Collect: { } collect })
        {
            await Fields!.LetGoAsync(resource, taken: false);
            await TellEndAsync(client, resource, collect);
        }
        else if (work.Monster is { } monster)
            await TellAsync(client, new MonsterCollectStarts(client.Character?.Id ?? 0, monster.Id, work.Trap.Id, 0) { State = Occupation.Cancelled });
        else if (work.Seed is { } seed)
            await TellAsync(client, new PlantStarts(client.Character?.Id ?? 0, work.Cell.X, work.Cell.Y, seed.Craft, seed.Gesture, 0) { State = Occupation.Cancelled });
        else if (work.Buried is not null)
            await client.SendAsync(new DigEnds(Found: false));
    }

    /// <summary>Whether something that only grows in some places does so in a cell, and what comes of it.</summary>
    public Func<WakfuConnection, int, Place, bool> MayBury { get; set; } = (_, _, _) => false;
    public Func<Place, Task> Buried { get; set; } = _ => Task.CompletedTask;

    /// <summary>Begins to put in the ground something that grows only in some places.</summary>
    public async Task BuryAsync(WakfuConnection client, long uid, int kind, int gesture, int milliseconds, int x, int y)
    {
        if (client.Character is not { Place: var place } character || Fields is null)
            return;
        if (!Within(place, place with { X = x, Y = y }, PlantingReach) || Fields.FloorAt(place with { X = x, Y = y }) is not { } floor || !MayBury(client, kind, floor))
        {
            log($"character {character.Id} finds nothing to do with item {kind} at {x}, {y}");
            await client.SendAsync(new DigEnds(Found: false));
            return;
        }

        await LeaveAsync(client);
        _works.AddOrUpdate(client, new Work { Buried = (uid, kind), Gesture = gesture, Cell = floor, Over = clock.GetUtcNow().AddMilliseconds(milliseconds - Hurry) });
        await TellAsync(client, new DigStarts(character.Id, x, y, floor.Altitude, gesture, milliseconds));
    }

    private async Task BuriedAsync(WakfuConnection client, (long Uid, int Kind) what, Place cell)
    {
        bool done = items.With(client, what.Uid) is { } bags && bags.Find(what.Uid) is { Bag: > 0 } && MayBury(client, what.Kind, cell);
        await client.SendAsync(new DigEnds(done));
        if (!done)
            return;
        await client.SendAsync(new InventoryChanges(items.With(client, what.Uid)!.Remove(what.Uid, 1), Announced: false));
        await Buried(cell);
    }

    private async Task TellAsync(WakfuConnection client, IToClient what)
    {
        await client.SendAsync(what);
        await population.TellAroundAsync(client, what);
    }

    /// <summary>Begins to put a seed in the ground.</summary>
    public async Task PlantAsync(WakfuConnection client, Seed seed, int x, int y)
    {
        if (client.Character is not { Place: var place } character || Fields is null)
            return;
        Place cell = place with { X = x, Y = y };
        if (Math.Max(Math.Abs(x - place.X), Math.Abs(y - place.Y)) > PlantingReach || LevelOf(client, seed.Craft) < seed.Level || !MayTouch(client) || Fields.FloorAt(cell) is not { } floor || !Fields.WouldGrow(seed.Kind, floor))
        {
            log($"character {character.Id} cannot plant {seed.Kind} at {cell}");
            await client.SendAsync(new PlantEnds(seed.Item, Planted: false));
            return;
        }

        await LeaveAsync(client);
        int duration = AtSpeed(Faster(client, SeedTime(LevelOf(client, seed.Craft), seed.Level), EffectAction.PlantsFaster, seed.Craft));
        _works.AddOrUpdate(client, new Work { Seed = seed, Cell = floor, Over = clock.GetUtcNow().AddMilliseconds(duration - Hurry) });
        await TellAsync(client, new PlantStarts(character.Id, x, y, seed.Craft, seed.Gesture, duration));
    }

    private async Task PlantedAsync(WakfuConnection client, Seed seed, Place cell)
    {
        if (client.Character is not { } character || items.With(client, seed.Item) is not { } bags || bags.Find(seed.Item) is not { Bag: > 0 }
            || !Fields!.WouldGrow(seed.Kind, cell))
        {
            await client.SendAsync(new PlantEnds(seed.Item, Planted: false));
            return;
        }

        if (PlantRoll() >= Fields.ChanceAt(seed.Kind, cell) * (100 + Bonus(client, EffectAction.PlantsBetter, seed.Craft)) / 100d)
        {
            await client.SendAsync(new PlantEnds(seed.Item, Planted: false));
            await client.SendAsync(new InventoryChanges(bags.Remove(seed.Item, 1), Announced: false));
            await population.TellAroundAsync(client, new PlantStarts(character.Id, cell.X, cell.Y, seed.Craft, seed.Gesture, 0) { State = Occupation.Ends });
            return;
        }
        var local = Conditions(cell, Fields.KindOf(seed.Kind));
        if (await Fields.PlantAsync(seed.Kind, cell, character.AccountId) is not { } planted)
        {
            await client.SendAsync(new PlantEnds(seed.Item, Planted: false));
            return;
        }

        await client.SendAsync(new PlantEnds(seed.Item, Planted: true));             // before the seed goes: it counts those left by itself
        await client.SendAsync(new InventoryChanges(bags.Remove(seed.Item, 1), Announced: false));
        await population.TellAroundAsync(client, new PlantStarts(character.Id, cell.X, cell.Y, seed.Craft, seed.Gesture, 0) { State = Occupation.Ends });
        float ratio = planted.Kind.Steps.Values.SelectMany(step => step).Where(collect => collect.Craft == seed.Craft).Select(collect => collect.Ratio).DefaultIfEmpty(1).First();
        await LearnAsync(client, seed.Craft, local.Experience(CraftExperience.Gain(LevelOf(client, seed.Craft), seed.Level, ratio)), EffectAction.MoreLearntPlanting);
        if (local.Effect(planting: true) is { } law)
            await Citizenship(client, local.Nation, law);
        await Weighs(client, WakfuGauge.Creates);
        await quests.PlantedAsync(client, seed.Kind);
    }

    private Task TellEndAsync(WakfuConnection client, GrowingResource resource, Collect collect) => client.Character is not { } character ? Task.CompletedTask
        : population.TellAroundAsync(client, new CollectStarts(character.Id, resource.Place.X, resource.Place.Y, collect.Craft, collect.Id, 0) { State = Occupation.Ends });

    /// <summary>Whether somebody has what the client wants for something: in its bags, among the things of its quests or on.</summary>
    private static bool Has(WakfuConnection client, Collect collect) => collect.Item == 0
        || client.Belongings is { } belongings && (belongings.Count(collect.Item) > 0 || belongings.Equipment.Any(each => each.Kind == collect.Item));

    private async Task GetAsync(WakfuConnection client, GrowingResource resource, Collect collect)
    {
        if (collect.Spends && !await items.TakeAsync(client, collect.Item, 1))
        {
            await Fields!.LetGoAsync(resource, taken: false);
            await TellEndAsync(client, resource, collect);
            return;
        }

        if (Wants(client, resource) is var (have, need))
        {
            await Fields!.LetGoAsync(resource, taken: false);
            await TellEndAsync(client, resource, collect);
            await StaffCommands.SayAsync(client, Texts.RiftWants(client.Language, have, need));
            return;
        }

        var local = resource.Always == 0 ? Conditions(resource.Place, resource.Kind.Kind) : default;
        await Fields!.LetGoAsync(resource, taken: true, collect.Next == 0 ? Resource.Taken : collect.Next);
        await TellEndAsync(client, resource, collect);
        bool cut = resource.Step == Resource.Taken;
        int extra = local.ExtraRange(cut);
        if (_loot.GetValueOrDefault(collect.LootList) is { } list)
        {
            foreach (var (item, quantity) in list.Draw(Random.Shared))
            {
                int count = extra > 0 && list.Entries.Any(entry => entry.Item == item && entry.List is null && entry.Fewest == 1 && entry.Most == 3)
                    ? Random.Shared.Next(1, 4 + extra) : quantity;
                await items.GiveGatheredAsync(client, item, (await ShareAsync(client, item, More(client, collect.Craft, count))).Own, collect.Craft);
                await Found(client, item);
                if (resource.Place.World == 723 && collect.Id == 1343 && item == 17820 && client.Belongings?.Count(item) > 0)
                    await quests.DoneAsync(client, [3105]);
            }
        }
        await LearnAsync(client, collect.Craft, local.Experience(CraftExperience.Gain(LevelOf(client, collect.Craft), collect.Level, collect.Ratio)));
        if (cut && local.Effect(planting: false) is { } law)
            await Citizenship(client, local.Nation, law);
        if (cut && WakfuGauge.Counts(resource))
            await Weighs(client, WakfuGauge.Destroys);
        await quests.CollectedAsync(client, resource.Kind);
        await quests.GatheredAsync(client, collect.Id, resource.Place);
        await Collected(client, resource);
    }

    /// <summary>
    /// All the ones that were asked for come out together. Its client takes how many the answer speaks of from those it wanted: while some
    /// are left it asks for them again by itself, and only when none is does it let another recipe be chosen.
    /// </summary>
    private async Task MadeAsync(WakfuConnection client, Recipe recipe, Work work)
    {
        (int wanted, WakfuConnection maker) = (work.Left, work.Craftsman ?? client);
        if (client.Belongings is not { } bags || Ingredients(recipe) is not { } each)
            return;
        int times = Math.Min(wanted, each.Count == 0 ? 1 : each.Min(part => (int)Math.Min(int.MaxValue / 2, items.AllOf(client).Sum(all => (long)all.Count(part.Key)) / part.Value)));
        var parts = times > 0 ? items.Among(client, each.ToDictionary(part => part.Key, part => part.Value * times)) : null;
        var own = parts?.Where(part => part.Bags.Owner == bags.Owner).ToDictionary(part => part.Kind, part => part.Quantity);
        int level = LevelOf(maker, recipe.Craft), good = Enumerable.Range(0, Math.Max(0, times)).Count(_ => Random.Shared.Next(100) < recipe.Luck);
        long cost = (long)work.Fee * good;               // ours: what does not come out is not paid for
        if (own is null || !bags.Manufacture(own, good > 0 ? [.. recipe.Products.Select(product => (product.Item, product.Quantity * good))] : [], out var news, out var pending, client.Account!.Id, cost))
        {
            await client.SendAsync(new MakingAnswer(MakingAnswer.BadIngredients, recipe.Craft, 0));
            return;
        }
        if (cost > 0)
            await client.SendAsync(new PurseChanged(items.Kamas(client.Account!.Id)));
        if (work.Craftsman is not null)
            await ServedAsync(maker, client, recipe, times, good, cost);
        foreach (var (lent, kind, quantity) in parts!.Where(each => each.Bags.Owner != bags.Owner))
            news.AddRange(lent.Take(kind, quantity) ?? []);
        if (news.Count > 0)
            await client.SendAsync(new InventoryChanges(news, Announced: true));
        if (pending.Count > 0)
            await WaitingItems.ShowAsync(client, pending);
        if (good == 0)
        {
            await client.SendAsync(new MakingAnswer(MakingAnswer.Failed, recipe.Craft, wanted));
            return;
        }

        long before = store.Of(maker.Account!.Id).GetValueOrDefault(recipe.Craft), learnt = 0;
        for (int made = 0; made < good; made++)          // each teaches what it does at the level that the last one has left
            learnt += CraftExperience.Gain(CraftExperience.LevelAt(before + learnt), recipe.Level, recipe.Experience / (float)CraftExperience.Each);
        await LearnAsync(maker, recipe.Craft, learnt, EffectAction.MoreLearntMaking);
        await client.SendAsync(new MakingAnswer(MakingAnswer.Fine, recipe.Craft, wanted));
        await quests.MadeAsync(maker, recipe, level, good);
    }

    /// <summary>What the operator of the server has changed, as it stands now.</summary>
    public Func<WakfuRules> Rules { get; set; } = () => new WakfuRules();

    /// <summary>What somebody wears, has eaten or has drunk adds to its work, in hundredths; see <see cref="EffectAction.MoreGathered"/>.</summary>
    public Func<WakfuConnection, int, int, int> Bonus { get; set; } = (_, _, _) => 0;

    /// <summary>What is gathered with that: a part of one more is a chance of it.</summary>
    private int More(WakfuConnection client, int craft, int count)
    {
        double all = count * (1 + Math.Max(0, Bonus(client, EffectAction.MoreGathered, craft)) / 100d);
        return (int)all + (Random.Shared.NextDouble() < all - Math.Floor(all) ? 1 : 0);
    }

    /// <summary>How long something takes with what makes one faster at it, as its client reckons it (eXV.e, eXO.av).</summary>
    private int Faster(WakfuConnection client, int milliseconds, int action, int craft) => (int)Math.Round(milliseconds / (1 + Math.Max(0, Bonus(client, action, craft)) / 100d));

    /// <summary>How long it takes at the speed that the server has for gathering and planting; its client shows what it is told.</summary>
    private int AtSpeed(int milliseconds) => WakfuRules.At(milliseconds, Rules().GatheringSpeedPercent);

    private async Task LearnAsync(WakfuConnection client, int craft, long gained, int by = EffectAction.MoreLearntGathering)
    {
        if (craft == 0 || gained <= 0)
            return;
        gained += gained * Math.Max(0, Bonus(client, by, craft) + Bonus(client, EffectAction.MoreLearnt, craft)) / 100;
        gained = WakfuRules.More(gained, Rules().CraftExperienceBonusPercent);
        int before = LevelOf(client, craft);
        store.Add(client.Account!.Id, craft, gained);
        await client.SendAsync(new CraftExperienceGain(craft, gained));
        if (LevelOf(client, craft) is var now && now > before)
        {
        {
            log($"account {client.Account.Id} is of level {now} in craft {craft}");
            if (before < 50 && now >= 50 || before < 155 && now >= 155)
                await quests.HarvestAsync(client);
        }
            await MeetCraftsmanAsync(client);            // those in its bag see what more it can make
        }
    }
}
