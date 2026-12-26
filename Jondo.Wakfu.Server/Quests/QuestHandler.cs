using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Follows what the players do and gives, moves on and ends their quests with it.</summary>
public sealed class QuestHandler(
    IWakfuQuests store, IWakfuCharacters characters, ItemHandler items, LooksHandler looks, QuestContent content, TimeProvider clock, Action<string> log)
{
    /// <summary>What each monster gives by itself is so many hundredths of this reward.</summary>
    private const int Hundredths = 100;

    /// <summary>How near of its first goal a quest that nobody gives begins, in cells.</summary>
    private const int InView = 15;

    /// <summary>The quests of the client; none without its folder.</summary>
    public QuestBook? Book { get; private set; }

    /// <summary>Tells the client the health of a character that may have gone up a level.</summary>
    public Func<WakfuConnection, Task> HealAsync { get; set; } = _ => Task.CompletedTask;

    public void UseClient(string folder) => Book = new QuestBook(Quest.All(folder), Quest.Variables(folder), content);

    /// <summary>Gives the guild of a player its points.</summary>
    public Func<WakfuConnection, int, Task> EarnForGuildAsync { get; set; } = (_, _) => Task.CompletedTask;

    public void AddTo(Dictionary<string, WakfuHandler> handlers) =>
        handlers["QuestFollowRequest"] = async (client, body) =>
        {
            QuestFollowRequest asked = QuestFollowRequest.Read(body);
            if (client is not { Character: { } character, Quests: { } quests } || Book?.Quests.ContainsKey(asked.Quest) != true)
                return;
            if (asked.Followed ? quests.Followed.Add(asked.Quest) : quests.Followed.Remove(asked.Quest))
                store.Save(character.Id, quests);
            await client.SendAsync(new QuestFollowed(character.Id, asked.Quest, asked.Followed));
        };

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
            if (done ? !quest.IsReadyAgain(at, DateTimeOffset.FromUnixTimeMilliseconds(end), now) : !quest.IsTooLate(at, now))
                continue;
            quests.Forget(quest);
            old.Add((id, done));
        }

        return old;
    }

    /// <summary>Tells a player which of its quests are new again.</summary>
    private async Task RenewAsync(WakfuConnection client)
    {
        if (client is not { Character: { } character, Quests: { } quests } || Book is not { } book || Renew(book, quests) is not { Count: > 0 } old)
            return;
        store.Save(character.Id, quests);
        foreach (var (quest, done) in old)
            await client.SendAsync(done || book.Quests[quest].Lasts == TimeSpan.Zero ? new QuestAnew(character.Id, quest) : new QuestFailed(character.Id, quest));
    }

    /// <summary>Takes out what a character has done, for its sheet.</summary>
    public QuestSheet Open(WakfuConnection client, long character)
    {
        QuestLog quests = store.Of(character);
        client.Quests = quests;
        if (Book is not { } book)
            return QuestSheet.Fresh;
        if (Renew(book, quests).Count > 0)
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
            ? new PlayerQuestions(client, book, quests, () => items.Kamas(account.Id), clock.GetUtcNow().UtcDateTime)
            {
                HasEmote = emote => looks.KnowsEmote(client, emote), IsFighting = () => items.IsBusy(client),
                CraftLevel = craft => CraftLevelOf(client, craft), KnowsRecipe = recipe => looks.RecipesOf(account.Id).Contains(recipe),
            } : null;

    public Task LearnEmoteAsync(WakfuConnection client, int emote) => looks.LearnEmoteAsync(client, emote);

    /// <summary>The level of a player in a craft.</summary>
    public Func<WakfuConnection, int, int> CraftLevelOf { get; set; } = (_, _) => 0;

    /// <summary>Something of the ground has been taken.</summary>
    public Task CollectedAsync(WakfuConnection client, Resource resource) => DoAsync(client, book => book.ByCollect[resource.Id].Select(goal => (goal, 1)));

    /// <summary>Something has been made.</summary>
    public Task ChallengedAsync(WakfuConnection client, int challenge) => DoAsync(client, book => book.ByChallenge[challenge].Select(goal => (goal, 1)));

    public Task MadeAsync(WakfuConnection client, Recipe recipe) =>
        DoAsync(client, book => recipe.Products.SelectMany(product => book.ByMake[product.Item].Select(goal => (goal, product.Quantity))));

    /// <summary>Goals that something of the world was there for.</summary>
    public Task DoneAsync(WakfuConnection client, IEnumerable<int> goals) => DoAsync(client, _ => goals.Select(goal => (goal, 1)));

    /// <summary>Something of the world has been used, which may be all a goal wants.</summary>
    public Task UsedAsync(WakfuConnection client, long element) => DoAsync(client, book => book.ByUse[element].Select(goal => (goal, 1)));

    /// <summary>Somebody has been talked to.</summary>
    public Task TalkedAsync(WakfuConnection client, int kind) => DoAsync(client, book => book.ByTalk[kind].Select(goal => (goal, 1)));

    /// <summary>Something has been said to somebody: it may give a quest, or be what one asked for.</summary>
    public async Task RepliedAsync(WakfuConnection client, int reply)
    {
        if (content.Starts.TryGetValue(reply, out int quest))
            await StartAsync(client, quest);
        if (content.Ends.TryGetValue(reply, out int goal))
            await DoAsync(client, _ => [(goal, 1)]);
    }

    /// <summary>Those monsters have been beaten.</summary>
    public async Task BeatenAsync(WakfuConnection client, IReadOnlyList<int> kinds, FightFacts fight)
    {
        await DoAsync(client, book => kinds.SelectMany(kind => book.ByKill[kind]).Where(goal => Fits(client, content.Goals[goal], fight)).GroupBy(goal => goal).Select(goal => (goal.Key, goal.Count())));
        int level = Experience.LevelAt(client.Character?.Experience ?? 0);
        await DoAsync(client, book => book.ByLevel.Where(goal => content.Goals[goal].Level <= level).Select(goal => (goal, 1)));
    }

    /// <summary>The boss of a dungeon has been beaten.</summary>
    /// <param name="first">Whether it fell before all the others.</param>
    /// <param name="last">Whether it fell after them.</param>
    public Task ClearedAsync(WakfuConnection client, int dungeon, bool first, bool last, FightFacts fight) =>
        DoAsync(client, book => book.ByDungeon[dungeon]
            .Where(goal => content.Goals[goal] is var how && (!how.BossFirst || first) && (!how.BossLast || last)
                && Fits(client, how, fight)).Select(goal => (goal, 1)));

    /// <summary>Whether a fight has been as a goal asks for.</summary>
    private static bool Fits(WakfuConnection client, GoalContent how, FightFacts fight) =>
        (client.Run?.Level ?? 0) >= how.Stasis && (!how.Competitive || client.Run is { Competitive: true })
        && (how.AtLevel == 0 || Experience.LevelAt(client.Character!.Experience) <= how.AtLevel)
        && (client.Run?.Stele?.Trials.Count ?? 0) >= how.Steles && (!how.AllAlive || fight.AllAlive)
        && (how.Minutes == 0 || fight.Lasted < TimeSpan.FromMinutes(how.Minutes)) && (how.Turns == 0 || fight.Rounds < how.Turns);

    public Task MergedAsync(WakfuConnection client, int item) => DoAsync(client, book => book.ByMerge[item].Select(goal => (goal, 1)));

    public Task EmotedAsync(WakfuConnection client, int emote) => DoAsync(client, book => book.ByEmote[emote].Select(goal => (goal, 1)));

    /// <summary>A character is somewhere else, or of another level.</summary>
    public async Task ArrivedAsync(WakfuConnection client)
    {
        if (client.Character is not { Place: var place } character)
            return;
        await RenewAsync(client);
        int level = Experience.LevelAt(character.Experience);
        foreach (var (quest, at) in Book?.Around[place.World] ?? [])
            if (quest.Level <= level && Math.Max(Math.Abs(at.X - place.X), Math.Abs(at.Y - place.Y)) <= InView && await StartAsync(client, quest.Id))
                return;                                  // which looks around again by itself
        await DoAsync(client, book => book.ByWorld[place.World].Where(goal => IsNear(book, goal, place)).Select(goal => (goal, 1)));
        await DoAsync(client, book => book.ByLeaving.Where(goal => book.Goals[goal].Places.All(each => each.World != place.World)).Select(goal => (goal, 1)));
        await DoAsync(client, book => book.ByLevel.Where(goal => content.Goals[goal] is { Win: false } how && how.Level <= level).Select(goal => (goal, 1)));
    }

    private static bool IsNear(QuestBook book, int goal, Place place) =>
        book.Goals[goal].Places.Any(each => each.World == place.World
            && Math.Max(Math.Abs(each.X - place.X), Math.Abs(each.Y - place.Y)) <= book.Content.Goals[goal].Reach);

    /// <summary>Gives a quest; nothing happens with one it already has or does not deserve yet.</summary>
    public async Task<bool> StartAsync(WakfuConnection client, int quest)
    {
        if (client is not { Character: { } character, Quests: { } quests } || Book?.Quests.GetValueOrDefault(quest) is not { } what
            || QuestionsOf(client) is not { } questions || questions.Has(quest) || !questions.Holds(what.When))
            return false;
        quests.Started[quest] = Now;
        if (what.Kind != 0)
            quests.Followed.Add(quest);
        store.Save(character.Id, quests);
        log($"character {character.Id} starts quest {quest}");
        await client.SendAsync(new QuestStarted(character.Id, quest));
        if (what.Kind != 0)
            await client.SendAsync(new QuestFollowed(character.Id, quest, Followed: true));
        await ArrivedAsync(client);                      // what it asks for may be done already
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
                || !questions.IsRunning(quest.Id) || !questions.Holds(book.Goals[goal].When))
                continue;
            GoalContent? how = content.Goals.GetValueOrDefault(goal);
            if (how is { Times: > 1 } && (quests.Progress[goal] = quests.Progress.GetValueOrDefault(goal) + times) < how.Times)
            {
                store.Save(character.Id, quests);
                continue;
            }

            if (how is { Items.Count: > 0 } && !await HandOverAsync(client, how.Items))
                continue;
            quests.Progress.Remove(goal);
            quests.Goals.Add(goal);
            store.Save(character.Id, quests);
            log($"character {character.Id} does {goal} of quest {quest.Id}");
            await client.SendAsync(new QuestGoalDone(character.Id, goal));
            if (quest.Goals.All(each => quests.Goals.Contains(each.Id)))
                await FinishAsync(client, quest);
        }
    }

    /// <summary>Takes from a player all that a goal wants, or nothing.</summary>
    private async Task<bool> HandOverAsync(WakfuConnection client, IReadOnlyDictionary<int, int> wanted)
    {
        if (client.Belongings is not { } belongings || wanted.Any(each => belongings.Count(each.Key) < each.Value))
            return false;
        foreach (var (item, quantity) in wanted)
            await items.TakeAsync(client, item, quantity);
        return true;
    }

    private async Task FinishAsync(WakfuConnection client, Quest quest)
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
            await RewardAsync(client, reward);

        await DoAsync(client, _ => book.ByQuest[quest.Id].Select(goal => (goal, 1)));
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
                await items.PayAsync(client, first);
                break;
            case QuestReward.Experience:
                await EarnAsync(client, first * Experience.OfRewards);
                break;
            case QuestReward.ExperienceByLevel:
                await EarnAsync(client, Experience.OfMonster(Experience.LevelAt(character.Experience)) * first / Hundredths * Experience.OfRewards);
                break;
            default:
                log($"character {character.Id}: reward {reward.Id} is of kind {reward.Kind}, which is not given yet");
                break;
        }
    }

    /// <summary>Gives a player some experience out of a fight.</summary>
    public async Task EarnAsync(WakfuConnection client, double amount)
    {
        long before = client.Character!.Experience, earned = (long)amount;
        if (earned <= 0)
            return;
        client.Character = client.Character with { Experience = before + earned };
        characters.Save(client.Character);
        int levels = Experience.LevelAt(before + earned) - Experience.LevelAt(before);
        await client.SendAsync(new ExperienceGain(client.Character.Id, earned, levels));
        if (levels > 0)
            await HealAsync(client);
    }
}
