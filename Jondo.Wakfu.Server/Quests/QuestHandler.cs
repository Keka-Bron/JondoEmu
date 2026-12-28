using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Follows what the players do and gives, moves on and ends their quests with it.</summary>
public sealed partial class QuestHandler(
    IWakfuQuests store, IWakfuCharacters characters, ItemHandler items, LooksHandler looks, QuestContent content, TimeProvider clock, Action<string> log)
{
    internal Func<WakfuConnection, IReadOnlyList<WakfuCharacter>> HeroesOf { get; set; } = _ => [];

    internal IEnumerable<WakfuConnection> Followers(WakfuConnection leader)
    {
        if (leader.IsFollower || leader.Character is not { } main || leader.Account?.Id != main.AccountId)
            yield break;
        var heroes = HeroesOf(leader);
        if (heroes.Count == 0)
            yield break;
        WakfuCharacter[] before = [main, .. heroes];
        foreach (var hero in heroes)
            if (hero.Id != main.Id && hero.AccountId == main.AccountId)
                yield return new WakfuConnection(leader, hero, items.Of(hero), store.Of(hero.Id)) { BeforeQuest = before };
    }

    internal async Task WithHeroesAsync(WakfuConnection client, Func<WakfuConnection, Task> action)
    {
        var members = Followers(client).ToList();
        await action(client);
        foreach (var member in members)
            await action(member);
    }

    /// <summary>What each monster gives by itself is so many hundredths of this reward.</summary>
    private const int Hundredths = 100;

    /// <summary>How near of its first goal a quest that nobody gives begins, in cells.</summary>
    private const int InView = 15;

    /// <summary>How near of where a goal is one has to be for its scene to be played there.</summary>
    private const int SceneReach = 30;

    /// <summary>The quests of the client; none without its folder.</summary>
    public QuestBook? Book { get; private set; }

    /// <summary>Tells the client the health of a character that may have gone up a level.</summary>
    public Func<WakfuConnection, Task> HealAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>The quests that come with what is said or done, which do not begin by being near.</summary>
    public IReadOnlyCollection<int> GivenByPeople { get; set; } = [];

    public void UseClient(string folder) => Book = new QuestBook(Quest.All(folder), Quest.Variables(folder), content, GivenByPeople);

    /// <summary>Gives the guild of a player its points.</summary>
    public Func<WakfuConnection, int, Task> EarnForGuildAsync { get; set; } = (_, _) => Task.CompletedTask;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["QuestStartRequest"] = async (client, body) =>
        {
            if (Book?.Quests.GetValueOrDefault(body.Int()) is { Category: OfGuilds } wanted)
                await StartAsync(client, wanted.Id);
        };
        handlers["QuestShareRequest"] = (client, body) => ShareAsync(client, body.Int());
        handlers["QuestFollowRequest"] = async (client, body) =>
        {
            QuestFollowRequest asked = QuestFollowRequest.Read(body);
            if (client is not { Character: { } character, Quests: { } quests } || Book?.Quests.ContainsKey(asked.Quest) != true)
                return;
            if (asked.Followed ? quests.Followed.Add(asked.Quest) : quests.Followed.Remove(asked.Quest))
                store.Save(character.Id, quests);
            await client.SendAsync(new QuestFollowed(character.Id, asked.Quest, asked.Followed));
        };
    }

    /// <summary>Forgets the quests that can be done again, and those there is no more time for.</summary>
    /// <returns>Which, and whether they had been done.</returns>
    private List<(int Quest, bool Done)> Renew(QuestBook book, QuestLog quests)
    {
        DateTimeOffset now = clock.GetUtcNow();
        List<(int, bool)> old = [];
        foreach (var (id, given) in quests.Started.ToList())
        {
            if (book.Quests.GetValueOrDefault(id) is not { } quest || quest is { Lasts.Ticks: 0, Rests.Ticks: 0, Period.Ticks: 0 })
                continue;
            DateTimeOffset at = DateTimeOffset.FromUnixTimeMilliseconds(given);
            bool done = quests.Finished.TryGetValue(id, out long end);
            if (id is 3874 or 5259 ? World.GameCalendar.Day(done ? DateTimeOffset.FromUnixTimeMilliseconds(end) : at) == World.GameCalendar.Day(now)
                : done ? !quest.IsReadyAgain(at, DateTimeOffset.FromUnixTimeMilliseconds(end), now) : !quest.IsTooLate(at, now))
                continue;
            quests.Forget(quest);
            old.Add((id, done));
        }

        return old;
    }

    /// <summary>Tells a player which of its quests are new again.</summary>
    internal async Task RenewAsync(WakfuConnection client)
    {
        if (client is not { Character: { } character, Quests: { } quests } || Book is not { } book || Renew(book, quests) is not { Count: > 0 } old)
            return;
        store.Save(character.Id, quests);
        foreach (var (quest, done) in old)
            await client.SendAsync(done || book.Quests[quest].Lasts == TimeSpan.Zero ? new QuestAnew(character.Id, quest) : new QuestFailed(character.Id, quest));
    }

    public QuestLog LogOf(long character) => store.Of(character);

    /// <summary>Takes out what a character has done, for its sheet.</summary>
    public QuestSheet Open(WakfuConnection client, long character)
    {
        QuestSheet sheet = SheetOf(character, client.Character is { } who ? Experience.LevelAt(who.Experience) : int.MaxValue);
        client.Quests = LogOf(character);
        return sheet;
    }

    /// <summary>What a character has done, for its client.</summary>
    public QuestSheet SheetOf(long character, int level = int.MaxValue)
    {
        QuestLog quests = store.Of(character);
        if (Book is not { } book)
            return QuestSheet.Fresh;
        bool changed = Renew(book, quests).Count > 0;
        // Old Astrub welcomes offered the Wild Estate invitation even to level-one characters.
        // Drop only an untouched invitation. The two versions exclude one another at level 50.
        if (book.Quests.TryGetValue(1612, out var invitation) && level < invitation.Level
            && quests.Started.ContainsKey(invitation.Id) && !quests.Finished.ContainsKey(invitation.Id)
            && invitation.Goals.All(goal => !quests.Goals.Contains(goal.Id) && !quests.Progress.ContainsKey(goal.Id)))
        {
            quests.Forget(invitation);
            changed = true;
        }
        if (changed)
            store.Save(character, quests);
        IEnumerable<int> known = quests.Started.Keys.Union(quests.Finished.Keys).Where(book.Quests.ContainsKey);
        return new QuestSheet(
            [
                .. known.Select(quest => new QuestState(
                    quest, true, quests.Finished.ContainsKey(quest), quests.Finished.GetValueOrDefault(quest), quests.Started.GetValueOrDefault(quest))),
            ],
            [.. quests.Goals.Where(book.Goals.ContainsKey)])
        {
            Variables = quests.Variables.Where(each => book.Variables.ContainsKey(each.Key)).ToDictionary(each => book.Variables[each.Key], each => each.Value),
            Followed = [.. quests.Followed.Where(book.Quests.ContainsKey).Take(byte.MaxValue)],
        };
    }

    public PlayerQuestions? QuestionsOf(WakfuConnection client) =>
        client is { Quests: { } quests, Account: { } account, Character: not null } && Book is { } book
            ? new PlayerQuestions(client, book, quests, () => items.Kamas(account.Id), clock.GetUtcNow().UtcDateTime, World.YearOfEvents.At(clock.GetUtcNow().UtcDateTime, Rules().Calendar))
            {
                HasEmote = emote => looks.KnowsEmote(client, emote), IsFighting = () => items.IsBusy(client),
                OgrestDown = () => Calm(clock.GetUtcNow()),
                CraftLevel = craft => CraftLevelOf(client, craft), HasCraft = craft => HasCraftOf(client, craft), KnowsRecipe = recipe => looks.RecipesOf(account.Id).Contains(recipe),
                MonstersHere = kinds => MonstersIn(client.Character?.Place.World ?? 0, kinds),
                IsInRanch = () => IsInRanch(client), CanBridge = bridge => CanBridge(client, bridge),
            } : null;

    /// <summary>What the operator of the server has changed, as it stands now.</summary>
    public Func<WakfuRules> Rules { get; set; } = () => new WakfuRules();

    public Func<WakfuConnection, bool> IsInRanch { get; set; } = _ => false;

    public Func<WakfuConnection, int, bool> CanBridge { get; set; } = (_, _) => false;

    /// <summary>How many monsters of some kinds there are in a world.</summary>
    public Func<long, IReadOnlyCollection<int>, int> MonstersIn { get; set; } = (_, _) => 0;

    public Task LearnEmoteAsync(WakfuConnection client, int emote) => looks.LearnEmoteAsync(client, emote);

    /// <summary>The level of a player in a craft.</summary>
    public Func<WakfuConnection, int, int> CraftLevelOf { get; set; } = (_, _) => 0;
    public Func<WakfuConnection, int, bool> HasCraftOf { get; set; } = (_, _) => false;

    /// <summary>Something of the ground has been taken.</summary>
    public async Task CollectedAsync(WakfuConnection client, Resource resource)
    {
        await DoAsync(client, book => book.ByCollect[resource.Id].Select(goal => (goal, 1)));
        await CountAsync(client, how => how.Collect.Contains(resource.Id) ? 1 : 0);
    }

    /// <summary>Something has been made.</summary>
    public async Task ChallengedAsync(WakfuConnection client, int challenge)
    {
        await DoAsync(client, book => book.ByChallenge[challenge].Select(goal => (goal, 1)));
        await CountAsync(client, how => how.AnyChallenge ? 1 : 0);
    }

    public async Task MadeAsync(WakfuConnection client, Recipe recipe, int? profession = null)
    {
        await DoAsync(client, book => recipe.Products.SelectMany(product => book.ByMake[product.Item].Select(goal => (goal, product.Quantity))));
        await CountAsync(client, how => recipe.Products.Where(product => how.AnyMade || how.Make.Contains(product.Item)).Sum(product => product.Quantity),
            profession.HasValue && Math.Abs((long)profession.Value - recipe.Level) > 35 ? 0 : null);
    }

    /// <summary>One of the things that can be done to a resource, or to a monster, has been done.</summary>
    public Task GatheredAsync(WakfuConnection client, int collect) => DoAsync(client, book => book.ByGather[collect].Select(goal => (goal, 1)));

    /// <summary>Something has been put in the ground.</summary>
    public async Task PlantedAsync(WakfuConnection client, int resource)
    {
        await DoAsync(client, book => book.ByPlant[resource].Select(goal => (goal, 1)));
        await CountAsync(client, how => how.Plant.Contains(resource) ? 1 : 0);
    }

    /// <summary>Whether a player has done a goal.</summary>
    public bool HasDone(WakfuConnection client, int goal) => client.Quests?.Goals.Contains(goal) == true;

    /// <summary>Goals that something of the world was there for.</summary>
    public Task DoneAsync(WakfuConnection client, IEnumerable<int> goals) => DoAsync(client, _ => goals.Select(goal => (goal, 1)));

    /// <summary>Something of the world has been used, which may be all a goal wants.</summary>
    public async Task UsedAsync(WakfuConnection client, long element)
    {
        if (element != 26910)
        {
            await DoAsync(client, book => book.ByUse[element].Select(goal => (goal, 1)));
            return;
        }
        // The daily Almaton and the fifty-day achievement share the same prayer.
        await RenewAsync(client);
        if (client.Quests is not { } journal) return;
        if (!journal.Started.ContainsKey(5259))
            await StartAsync(client, 5259);
        if (QuestionsOf(client)?.IsRunning(5259) == true)
        {
            if (!journal.Started.ContainsKey(4249))
                await StartAsync(client, 4249);
            await DoAsync(client, _ => [(10934, 1)]);
            if (journal.Finished.ContainsKey(5259))
                await DoAsync(client, _ => [(8764, 1)]);
        }
        await DoAsync(client, book => book.ByUse[element].Where(id => id is not (8764 or 10934)).Select(goal => (goal, 1)));
    }

    /// <summary>Somebody has been talked to.</summary>
    public Task TalkedAsync(WakfuConnection client, int kind) =>
        WithHeroesAsync(client, member => DoAsync(member, book => book.ByTalk[kind]
            .Where(goal => !content.Goals[goal].TalkAtMarker || book.Goals[goal].Places.Contains(
                (client.TalksTo.X, client.TalksTo.Y, client.TalksTo.Altitude, client.TalksTo.World)))
            .Select(goal => (goal, 1))));

    /// <summary>Something has been said to somebody: it may give a quest, or be what one asked for.</summary>
    public async Task RepliedAsync(WakfuConnection client, int reply)
    {
        if (content.Starts.TryGetValue(reply, out int quest))
            await StartAsync(client, quest);
        if (content.Ends.TryGetValue(reply, out int goal))
            await DoAsync(client, _ => [(goal, 1)]);
    }

    /// <summary>The ones of the window of the guild: the client lets each member take them there, once a day.</summary>
    private const int OfGuilds = 149;

    /// <summary>Those monsters have been beaten.</summary>
    public Task BeatenAsync(WakfuConnection client, IReadOnlyList<int> kinds, FightFacts fight) =>
        WithHeroesAsync(client, member => BeatenByAsync(member, kinds, fight));

    private async Task BeatenByAsync(WakfuConnection client, IReadOnlyList<int> kinds, FightFacts fight)
    {
        if (client.SkipsStories)
            return;
        if (Book is not { } book || client.Quests is not { } journal || client.Character is not { } character)
            return;
        var goals = kinds.SelectMany(kind => book.ByKill[kind]).Where(goal => Fits(client, content.Goals[goal], fight)).ToArray();
        int before = journal.DiscipleVictories.Count;
        foreach (int goal in goals)
            if (book.OfGoal.GetValueOrDefault(goal)?.Category == 516 && !journal.Goals.Contains(goal))
                journal.DiscipleVictories.Add(goal);
        if (before != journal.DiscipleVictories.Count)
            store.Save(character.Id, journal);
        await DoAsync(client, _ => goals.GroupBy(goal => goal).Select(goal => (goal.Key, goal.Count())));
        await CountAsync(client, how => how.AnyKill ? kinds.Count : kinds.Count(how.Kill.Contains), fight.GuildKills);
        int level = Experience.LevelAt(client.Character?.Experience ?? 0);
        await DoAsync(client, book => book.ByLevel.Where(goal => content.Goals[goal].Level <= level).Select(goal => (goal, 1)));
    }

    /// <summary>On re-entry replay only the recorded boss objectives, never their loot or combat rewards.</summary>
    internal Task RestoreHuntsAsync(WakfuConnection client) => WithHeroesAsync(client, member =>
        member.Quests is { DiscipleVictories.Count: > 0 } journal
            ? DoAsync(member, book => journal.DiscipleVictories.Where(goal =>
                book.OfGoal.GetValueOrDefault(goal)?.Category == 516 && content.Goals.GetValueOrDefault(goal)?.Kill.Count > 0)
                .Select(goal => (goal, 1)))
            : Task.CompletedTask);

    /// <summary>The boss of a dungeon has been beaten.</summary>
    /// <param name="first">Whether it fell before all the others.</param>
    /// <param name="last">Whether it fell after them.</param>
    public Task ClearedAsync(WakfuConnection client, int dungeon, bool first, bool last, FightFacts fight) =>
        WithHeroesAsync(client, member => ClearedByAsync(member, dungeon, first, last, fight));

    private async Task ClearedByAsync(WakfuConnection client, int dungeon, bool first, bool last, FightFacts fight)
    {
        if (client.Run is { Competitive: true } run && run.Dungeon.Id == dungeon
            && client.Quests is { } logbook && logbook.Started.ContainsKey(3874)
            && !logbook.Finished.ContainsKey(3874) && Calm(clock.GetUtcNow()) && !client.IsSimulated)
        {
            await RenewAsync(client);
            int quantity = Tears(run.Dungeon.Level, run.Level);
            if (quantity > 0 && QuestionsOf(client)?.IsRunning(3874) == true)
            {
                await DoAsync(client, _ => [(8194, 1)]);
                if (logbook.Finished.ContainsKey(3874))
                    await items.GiveAsync(client, 24029, quantity);
            }
        }
        await CountAsync(client, how => how.AnyBoss || (how.LevelledBoss && client.Run is { Competitive: true }) ? 1 : 0);
        await DoAsync(client, book => book.ByDungeon[dungeon].Concat(book.ByDungeon[GoalContent.AnyDungeon])
            .Where(goal => (goal != 2575 || fight.GuildDungeon != false) && content.Goals[goal] is var how && (!how.BossFirst || first) && (!how.BossLast || last)
                && Fits(client, how, fight)).Select(goal => (goal, 1)));
    }

    /// <summary>Whether a fight has been as a goal asks for.</summary>
    private static bool Fits(WakfuConnection client, GoalContent how, FightFacts fight) =>
        (client.Run?.Level ?? 0) >= how.Stasis && (!how.Competitive || client.Run is { Competitive: true })
        && (how.AtLevel == 0 || Experience.LevelAt(client.Character!.Experience) <= how.AtLevel)
        && (client.Run?.Stele?.Trials.Count ?? 0) >= how.Steles && (!how.AllAlive || fight.AllAlive)
        && (how.Minutes == 0 || fight.Lasted < TimeSpan.FromMinutes(how.Minutes)) && (how.Turns == 0 || fight.Rounds < how.Turns);

    public Task MergedAsync(WakfuConnection client, int item) => DoAsync(client, book => book.ByMerge[item].Select(goal => (goal, 1)));

    public Task EmotedAsync(WakfuConnection client, int emote) => DoAsync(client, book => book.ByEmote[emote].Select(goal => (goal, 1)));

    /// <summary>A character is somewhere else, or of another level.</summary>
    public Task ArrivedAsync(WakfuConnection client) => WithHeroesAsync(client, ArriveOneAsync);

    private async Task ArriveOneAsync(WakfuConnection client)
    {
        if (client.SkipsStories || client.Character is not { Place: var place } character)
            return;
        await RenewAsync(client);
        int level = Experience.LevelAt(character.Experience);
        // Tour of Astrub spans levels 10 to 35. Older journals only offered it at 35
        // and credited the rescue on the first conversation with Pappy Pal.
        if (place.World == 527 && client.Quests is { } journal && journal.Finished.ContainsKey(5568)
            && !journal.Finished.ContainsKey(5569) && !journal.Started.ContainsKey(5569)
            && await StartAsync(client, 5569))
            return;
        foreach (var (quest, at) in Book?.Around[place.World] ?? [])
            if (quest.Level <= level && Math.Max(Math.Abs(at.X - place.X), Math.Abs(at.Y - place.Y)) <= InView && await StartAsync(client, quest.Id))
                return;                                  // which looks around again by itself
        await DoAsync(client, book => book.ByWorld[place.World].Where(goal => IsNear(book, goal, place)).Select(goal => (goal, 1)));
        await DoAsync(client, book => book.ByArriving[place.World].Select(goal => (goal, 1)));
        await DoAsync(client, book => book.ByLeaving.Where(goal => book.Goals[goal].Places.All(each => each.World != place.World)).Select(goal => (goal, 1)));
        await DoAsync(client, book => book.ByLevel.Where(goal => content.Goals[goal] is { Win: false } how && how.Level <= level).Select(goal => (goal, 1)));
    }

    private static bool IsNear(QuestBook book, int goal, Place place, int reach = 0) =>
        book.Goals[goal].Places.Any(each => each.World == place.World
            && Math.Max(Math.Abs(each.X - place.X), Math.Abs(each.Y - place.Y)) <= (reach > 0 ? reach : book.Content.Goals[goal].Reach));

    /// <summary>Roll one daily target for the party, keeping each hunter's existing assignments.</summary>
    internal async Task StartHuntAsync(WakfuConnection client, IReadOnlyList<int> weekly, int category)
    {
        if (Book is not { } book || category == 0)
            return;
        var options = book.Quests.Values.Where(q => q.Category == category).ToArray();
        int chosen = 0;
        await WithHeroesAsync(client, async member =>
        {
            if (member.Character is not { } hero || QuestionsOf(member) is not { } questions)
                return;
            int level = Experience.LevelAt(hero.Experience);
            foreach (int id in weekly)
                if (book.Quests.TryGetValue(id, out var quest) && level >= quest.Level)
                    await StartAsync(member, id);
            if (options.Any(q => questions.Has(q.Id)))
                return;
            var available = options.Where(q => q.Level <= level && questions.Holds(q.When)).ToArray();
            if (available.Length == 0)
                return;
            if (chosen == 0)
                chosen = available[Random.Shared.Next(available.Length)].Id;
            if (available.Any(q => q.Id == chosen))
                await StartAsync(member, chosen);
        });
    }

    /// <summary>Gives one of the quests of a category that is not beyond the player, whichever.</summary>
    public async Task<bool> StartOneAsync(WakfuConnection client, int category)
    {
        if (client.Character is not { } character || Book is not { } book || QuestionsOf(client) is not { } questions)
            return false;
        int level = Experience.LevelAt(character.Experience);
        Quest[] wanted = [.. book.Quests.Values.Where(quest => quest.Category == category && quest.Level <= level && !questions.Has(quest.Id) && questions.Holds(quest.When))];
        return wanted.Length > 0 && await StartAsync(client, wanted[Random.Shared.Next(wanted.Length)].Id);
    }

    /// <summary>Gives a quest; nothing happens with one it already has or does not deserve yet.</summary>
    // MethodWakfu, Quete Modulox, table 1.86. Some cells are estimates.
    private static readonly int[,] TearAmounts =
    {
        {5,9,14,18,23,28,32,37,42,46}, {6,13,19,25,32,38,44,51,57,64},
        {6,13,19,26,32,39,45,52,58,65}, {7,15,22,29,36,44,51,58,66,73},
        {8,16,25,33,41,49,57,66,74,82}, {9,18,27,36,46,55,64,73,82,91},
        {10,20,30,40,50,60,70,80,89,100}, {11,22,33,43,54,65,76,87,98,108},
        {12,23,35,47,59,70,82,94,105,117}, {13,25,38,51,63,76,89,102,114,127},
        {13,27,41,54,68,81,95,108,122,135}, {14,29,43,57,72,86,100,115,129,144},
        {15,31,46,61,76,92,107,122,137,153}
    };
    internal static int Tears(int level, int stasis) => level is >= 51 and <= 245 && stasis is >= 1 and <= 10
        ? TearAmounts[(level - 51) / 15, stasis - 1] : 0;

    internal Func<DateTimeOffset, bool> Calm { get; set; } = _ => false;

    public async Task<bool> StartAsync(WakfuConnection client, int quest)
    {
        if (quest == 3874 && (!Calm(clock.GetUtcNow()) || client.IsSimulated)) return false;
        if (quest == 3874 || Book?.Quests.GetValueOrDefault(quest)?.Category == OfGuilds)
            await RenewAsync(client);
        if (client is not { Character: { } character, Quests: { } quests } || Book?.Quests.GetValueOrDefault(quest) is not { } what
            || QuestionsOf(client) is not { } questions || questions.Has(quest) || !Book.Unlocked(quest, quests) || !questions.Holds(what.When))
            return false;
        if (client.IsFollower && (what.Category == OfGuilds ||
            (what.ContractRank > 0 && what.Level > Experience.LevelAt(character.Experience))))
            return false;
        if (what.Category == OfGuilds)
        {
            if (client.Guild.Id == 0)
                return false;
            quests.GuildAtStart[quest] = client.Guild.Id;
        }
        quests.Started[quest] = Now;
        if (what.Kind != 0)
            quests.Followed.Add(quest);
        store.Save(character.Id, quests);
        log($"character {character.Id} starts quest {quest}");
        await client.SendAsync(new QuestStarted(character.Id, quest));
        if (what.Kind != 0)
            await client.SendAsync(new QuestFollowed(character.Id, quest, Followed: true));
        if (quest == 5569)
            await DoAsync(client, book => quests.Finished.Keys.SelectMany(id => book.ByQuest[id])
                .Where(goal => book.OfGoal[goal].Id == quest).Distinct().Select(goal => (goal, 1)));
        await ArriveOneAsync(client);                    // what it asks for may be done already
        return true;
    }

    private long Now => clock.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>Moves goals on, and ends whatever that ends.</summary>
    private async Task DoAsync(WakfuConnection client, Func<QuestBook, IEnumerable<(int Goal, int Times)>> which)
    {
        if (client is not { Character: { } character, Quests: { } quests } || Book is not { } book)
            return;
        foreach (var (goal, times) in which(book).ToList())
        {
            if (quests.Goals.Contains(goal) || QuestionsOf(client) is not { } questions || !book.OfGoal.TryGetValue(goal, out Quest? quest)
                || !questions.IsRunning(quest.Id) || !Eligible(client, quests, quest) || !questions.Holds(book.Goals[goal].Before))
                continue;
            GoalContent? how = content.Goals.GetValueOrDefault(goal);
            int wanted = book.Goals[goal].Wanted is > 0 and var said ? said : how?.Times ?? 1, had = quests.Progress.GetValueOrDefault(goal);
            if (how is not null && book.Goals[goal] is { Wanted: > 0 } counted)
                await SetAsync(client, counted.Names.First(), Math.Min(wanted, had + times));
            if (wanted > 1 && how is not null && (quests.Progress[goal] = had + times) < wanted)
            {
                store.Save(character.Id, quests);
                continue;
            }

            if (how is { Items.Count: > 0 } && !await HandOverAsync(client, how.Items))
                continue;
            quests.Progress.Remove(goal);
            quests.Goals.Add(goal);
            quests.DiscipleVictories.Remove(goal);
            store.Save(character.Id, quests);
            log($"character {character.Id} does {goal} of quest {quest.Id}");
            await client.SendAsync(new QuestGoalDone(character.Id, goal));
            if (content.Scenes.TryGetValue(goal, out IReadOnlyList<int>? scene) && IsNear(book, goal, client.Character.Place, SceneReach))
                await client.SendAsync(new SceneMoment(scene[0], scene[1]));
            if (quest.Goals.All(each => quests.Goals.Contains(each.Id)))
                await FinishAsync(client, quest);
        }
    }

    /// <summary>Keeps something of ours about a character, which its client does not hear of.</summary>
    public void Note(WakfuConnection client, string name, long value)
    {
        if (client is not { Character: { } character, Quests: { } quests })
            return;
        quests.Variables[name] = value;
        store.Save(character.Id, quests);
    }

    /// <summary>Moves a count of a character and tells its client.</summary>
    private async Task SetAsync(WakfuConnection client, string name, long value)
    {
        client.Quests!.Variables[name] = value;
        if (Book!.Variables.TryGetValue(name, out int number))
            await client.SendAsync(new QuestCount(client.Character!.Id, number, value));
    }

    /// <summary>Moves on the counts that something adds to, while a quest of the player looks at them, and the goals that only wait for those.</summary>
    private bool Eligible(WakfuConnection client, QuestLog quests, Quest quest) =>
        (quest.Id != 2675 || Experience.LevelAt(client.Character!.Experience) >= quest.Level)
        && Book?.Unlocked(quest.Id, quests) == true && (quest.Category != OfGuilds || (client.Guild.Id != 0
            && quests.GuildAtStart.GetValueOrDefault(quest.Id, client.Guild.Id) == client.Guild.Id
            && quests.Started.TryGetValue(quest.Id, out long start)
            && !quest.IsTooLate(DateTimeOffset.FromUnixTimeMilliseconds(start), clock.GetUtcNow())));

    private async Task CountAsync(WakfuConnection client, Func<CounterContent, int> times, int? guildCount = null)
    {
        if (client is not { Character: { } character, Quests: { } quests } || Book is not { } book || content.Counters.Count == 0)
            return;
        HashSet<int> moved = [];
        foreach (var (name, how) in content.Counters)
        {
            int[] waiting = [.. book.ByCount[name].Where(goal => !quests.Goals.Contains(goal) && QuestionsOf(client)?.IsRunning(book.OfGoal[goal].Id) == true && Eligible(client, quests, book.OfGoal[goal]))];
            if (waiting.Length == 0 || times(how) is not (> 0 and var more))
                continue;
            if (name is "nbGuildMonsterKilled" or "nbGuildItemCrafted")
            {
                more = Math.Min(10, guildCount ?? more);
                if (more <= 0)
                    continue;
                await SetAsync(client, name, Math.Min(10, quests.Variables.GetValueOrDefault(name) + more));
            }
            else
                await SetAsync(client, name, quests.Variables.GetValueOrDefault(name) + more);
            moved.UnionWith(waiting);
        }

        if (moved.Count == 0)
            return;
        store.Save(character.Id, quests);
        if (QuestionsOf(client) is { } questions)
            await DoAsync(client, _ => [.. moved.Where(goal => !content.Goals.ContainsKey(goal) && book.Goals[goal].Counts.All(questions.Holds)).Select(goal => (goal, 1))]);
    }

    /// <summary>An item has been used, which is all that some counts want.</summary>
    public Task UsedItemAsync(WakfuConnection client, int item) => CountAsync(client, how => how.Item.Contains(item) ? 1 : 0);

    /// <summary>Whether using an item counts for something that a player is at.</summary>
    public bool Wants(WakfuConnection client, int item) => Book is { } book && client.Quests is { } quests && content.Counters.Any(counter => counter.Value.Item.Contains(item)
        && book.ByCount[counter.Key].Any(goal => !quests.Goals.Contains(goal) && QuestionsOf(client)?.IsRunning(book.OfGoal[goal].Id) == true));

    /// <summary>Takes from a player all that a goal wants, or nothing.</summary>
    public async Task<bool> HandOverAsync(WakfuConnection client, IReadOnlyDictionary<int, int> wanted, int kamas = 0)
    {
        if (client.Belongings is not { } belongings || wanted.Any(each => belongings.Count(each.Key) < each.Value) || kamas > 0 && !await items.PayAsync(client, -kamas))
            return false;
        foreach (var (item, quantity) in wanted)
            await items.TakeAsync(client, item, quantity);
        return true;
    }

    internal async Task FinishAsync(WakfuConnection client, Quest quest)
    {
        if (client is not { Character: { } character, Quests: { } quests } || Book is not { } book)
            return;
        quests.Finished[quest.Id] = Now;
        bool followed = quests.Followed.Remove(quest.Id);
        store.Save(character.Id, quests);
        log($"character {character.Id} finishes quest {quest.Id}");
        await client.SendAsync(new QuestDone(character.Id, quest.Id, quests.Finished[quest.Id]));
        if (followed)
            await client.SendAsync(new QuestFollowed(character.Id, quest.Id, Followed: false));
        foreach (QuestReward reward in quest.Rewards)
        {
            // The compass comes from the temple chest before the quest ends. The journal also
            // lists it as a reward, including for a character who already owns the account artifact.
            if (quest.Id == 2170 && reward is { Kind: QuestReward.Item, Values: [18722, ..] } && client.Belongings?.Count(18722) > 0)
                continue;
            await RewardAsync(client, reward);
        }

        await DoAsync(client, _ => book.ByQuest[quest.Id].Select(goal => (goal, 1)));
        await CountAsync(client, how => how.Quest.Contains(quest.Id) || how.Category.Contains(quest.Category) ? 1 : 0);
        foreach (int next in book.After[quest.Id].ToList())
            await StartAsync(client, next);
    }

    private async Task RewardAsync(WakfuConnection client, QuestReward reward)
    {
        if (client.Character is not { } character || reward.Values.Count == 0)
            return;
        int first = reward.Values[0];
        switch (reward.Kind)
        {
            case QuestReward.Item:
                await items.GiveAsync(client, first, reward.Values.Count > 1 ? reward.Values[1] : 1);
                break;
            case QuestReward.Title:
                await looks.LearnAsync(client, CosmeticKind.Title, first);
                break;
            case QuestReward.Emote:
                await looks.LearnEmoteAsync(client, first);
                break;
            case QuestReward.Recipe when reward.Values.Count > 1:
                await looks.LearnRecipeAsync(client, first, reward.Values[1]);
                break;
            case QuestReward.GuildPoints:
                await EarnForGuildAsync(client, first);
                break;
            case QuestReward.Kamas:
                await items.PayAsync(client, WakfuRules.More(first, Rules().KamasBonusPercent));
                break;
            case QuestReward.Experience:
                await RewardAsync(client, first);
                break;
            case QuestReward.ExperienceByLevel:
                await EarnAsync(client, Experience.OfMonster(Experience.LevelAt(character.Experience)) * first / Hundredths
                    * Experience.OfRewards * FactorOf(character, client.BeforeQuest));
                break;
            default:
                log($"character {character.Id}: reward {reward.Id} is of kind {reward.Kind}, which is not given yet");
                break;
        }
    }

    /// <summary>Tells of what is learned.</summary>
    public Learning Learning { get; set; } = new();

    /// <summary>How many times over somebody learns, for there being others of its account that know more.</summary>
    internal Func<WakfuCharacter, IReadOnlyList<WakfuCharacter>, float> FactorOf { get; set; } = (_, _) => 1;

    /// <summary>The experience of a quest or a challenge, as much as the journal of its player promises.</summary>
    public Task RewardAsync(WakfuConnection client, int amount) =>
        EarnAsync(client, Experience.FixedQuest(amount) * FactorOf(client.Character!, client.BeforeQuest));

    /// <summary>Gives a player some experience out of a fight.</summary>
    public async Task EarnAsync(WakfuConnection client, double amount)
    {
        long earned = WakfuRules.More((long)amount, Rules().ExperienceBonusPercent);
        if (earned <= 0)
            return;
        client.Character = client.Character! with { Experience = client.Character.Experience + earned };
        characters.Save(client.Character);
        if (await Learning.TellAsync(client, client.Character, earned) > 0 && !client.IsFollower)
            await HealAsync(client);
    }
}
