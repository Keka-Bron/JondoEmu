using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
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
    /// <summary>What each monster gives by itself is so many hundredths of this reward.</summary>
    private const int Hundredths = 100;

    /// <summary>The world of Astrub, the quest that goes round it and the one that leaves it.</summary>
    private const int Astrub = 527, TourOfAstrub = 5569, LeavingAstrub = 2675;

    /// <summary>
    /// The goal of the quest of pledging allegiance (2192), which no client shows: without it done its client hides more than a thousand
    /// achievements, whole categories of them. Those that are of a nation already get it on coming in.
    /// </summary>
    internal const int Allegiance = 4332;

    /// <summary>
    /// The goal of a quest of the first islands (5165) that no client shows either: its client keeps all the chapters of the journal, which are the
    /// whole of its "Saga" tab, from whoever has not done it. Ours: it is done by being in the World of Twelve, where the chapters begin.
    /// </summary>
    internal const int OffTheFirstIslands = 10636;

    /// <summary>How near of its first goal a quest that nobody gives begins, in cells.</summary>
    private const int InView = 15;

    /// <summary>
    /// The same in the lands that everybody walks through, unless it comes out of another quest: whoever goes by is left alone, and it
    /// begins for whoever goes up to the person or the thing of that goal.
    /// </summary>
    private const int BesideIt = 3;
    private static readonly long[] _lands = [Astrub, 1134, 1135, 1136, 1137];

    internal static int StartsWithin(Quest quest, long world) =>
        _lands.Contains(world) && !quest.When.Contains("IsAchievement", StringComparison.Ordinal) ? BesideIt : InView;

    /// <summary>How near of where a goal is one has to be for its scene to be played there.</summary>
    private const int SceneReach = 30;

    /// <summary>The quests of the client; none without its folder.</summary>
    public QuestBook? Book { get; private set; }

    /// <summary>Tells the client the health of a character that may have gone up a level.</summary>
    public Func<WakfuConnection, Task> HealAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>The quests that come with what is said or done, which do not begin by being near.</summary>
    public IReadOnlyCollection<int> GivenByPeople { get; set; } = [];

    /// <summary>The quests the client asks for by itself, such as when its player reaches some level.</summary>
    private ILookup<int, string> _askedByClient = Array.Empty<(int Quest, string When)>().ToLookup(each => each.Quest, each => each.When);

    public void UseClient(string folder) => (_askedByClient, Book) = (ClientEvent.Quests(folder), new QuestBook(Quest.All(folder), Quest.Variables(folder), content, GivenByPeople));

    /// <summary>Gives the guild of a player its points.</summary>
    public Func<long, int, Task> EarnForGuildAsync { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>The guild of a character, which its heroes may have without it; 0 is none.</summary>
    public Func<long, long> GuildOf { get; set; } = _ => 0;

    private long OwnGuildOf(Doer who) => who.IsHero ? GuildOf(who.Character.Id) : who.Client.Guild.Id;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["QuestStartRequest"] = async (client, body) =>
        {
            if (Book?.Quests.GetValueOrDefault(body.Int()) is { } wanted
                && (wanted.Category == OfGuilds || QuestionsOf(client) is { } questions && _askedByClient[wanted.Id].Any(questions.Holds)))
                await StartAsync(client, wanted.Id);
        };
        handlers["QuestShareRequest"] = (client, body) => ShareAsync(client, body.Int());
        handlers["QuestFollowRequest"] = async (client, body) =>
        {
            QuestFollowRequest asked = QuestFollowRequest.Read(body);
            if (client is not { Character: { } character, Quests: { } quests } || Book?.Quests.ContainsKey(asked.Quest) != true)
                return;
            IReadOnlyList<int>? gone = asked.Followed ? quests.Follow(asked.Quest) : quests.Unfollow(asked.Quest) ? [] : null;
            if (gone is not null)
                store.Save(character.Id, quests);
            foreach (int quest in gone ?? [])
                await client.SendAsync(new QuestFollowed(character.Id, quest, Followed: false));
            await client.SendAsync(new QuestFollowed(character.Id, asked.Quest, asked.Followed));
        };
    }

    /// <summary>Forgets the quests that can be done again, and those there is no more time for.</summary>
    /// <returns>Which, and whether they had been done.</returns>
    private List<(int Quest, bool Done)> Renew(QuestBook book, QuestLog quests)
    {
        TimeSpan ahead = World.YearOfEvents.Ahead(clock.GetUtcNow(), Rules().Calendar);
        DateTimeOffset now = clock.GetUtcNow() + ahead;
        List<(int, bool)> old = [];
        foreach (var (id, given) in quests.Started.ToList())
        {
            if (book.Quests.GetValueOrDefault(id) is not { } quest || quest is { Lasts.Ticks: 0, Rests.Ticks: 0, Period.Ticks: 0 })
                continue;
            DateTimeOffset at = DateTimeOffset.FromUnixTimeMilliseconds(given) + ahead;
            bool done = quests.Finished.TryGetValue(id, out long end);
            if (done ? !quest.IsReadyAgain(at, DateTimeOffset.FromUnixTimeMilliseconds(end) + ahead, now) : !quest.IsTooLate(at, now))
                continue;
            quests.Forget(quest);
            old.Add((id, done));
        }

        return old;
    }

    /// <summary>Tells a player which of its quests are new again.</summary>
    internal Task RenewAsync(WakfuConnection client) => LeaderOf(client) is { } leader ? RenewAsync(leader) : Task.CompletedTask;

    private async Task RenewAsync(Doer client)
    {
        (WakfuCharacter character, QuestLog quests) = (client.Character, client.Quests);
        if (Book is not { } book || Renew(book, quests) is not { Count: > 0 } old)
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
        // Old cave clicks completed the pickup without a shell. Let those characters retry the ambush.
        if (quests.Started.ContainsKey(3227) && !quests.Finished.ContainsKey(3227)
            && quests.Goals.Contains(6748) && !quests.Goals.Contains(6749) && !items.HasQuestItem(character, 21601))
        {
            quests.Goals.Remove(6748);
            changed = true;
        }
        // The cook used to record the hand-in on the first conversation, preventing all quest drops.
        if (quests.Started.ContainsKey(1640) && !quests.Finished.ContainsKey(1640)
            && !quests.Goals.Contains(3085) && quests.Goals.Remove(3086))
            changed = true;
        // Older journals offered Wild Estate and Ullu before their level. Only withdraw
        // untouched invitations. Ullu is offered again when the character is ready.
        foreach (int id in new[] { 1612, LeavingAstrub })
            if (book.Quests.TryGetValue(id, out var invitation) && level < invitation.Level
                && quests.Started.ContainsKey(id) && !quests.Finished.ContainsKey(id)
                && invitation.Goals.All(goal => !quests.Goals.Contains(goal.Id) && !quests.Progress.ContainsKey(goal.Id)))
            {
                quests.Forget(invitation);
                changed = true;
            }
        foreach (var (late, old) in QuestBook.InPlaceOf)
            if (quests.Finished.TryGetValue(late, out long at) && quests.Finished.TryAdd(old, at))
                changed = quests.Started.TryAdd(old, at) || true;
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
            Followed = [.. quests.Followed.Where(book.Quests.ContainsKey)],
        };
    }

    public PlayerQuestions? QuestionsOf(WakfuConnection client) => LeaderOf(client) is { } leader ? QuestionsOf(leader) : null;

    private PlayerQuestions? QuestionsOf(Doer who) =>
        who is { IsHere: true, Client: { Account: { } account } client } && Book is { } book
            ? new PlayerQuestions(client, book, who.Quests, () => items.Kamas(account.Id), clock.GetUtcNow().UtcDateTime, World.YearOfEvents.At(clock.GetUtcNow().UtcDateTime, Rules().Calendar))
            {
                Hero = who.IsHero ? (who.Character, who.Bags, who.Builds) : null, LastingOf = LastingOf,
                HasEmote = emote => looks.KnowsEmote(client, emote), IsFighting = () => items.IsBusy(client),
                InGuild = OwnGuildOf(who) != 0,
                OgrestDown = () => Calm(clock.GetUtcNow()), TakesPart = () => TakesPart(client),
                CraftLevel = craft => CraftLevelOf(client, craft), HasCraft = craft => HasCraftOf(client, craft), KnowsRecipe = recipe => looks.RecipesOf(account.Id).Contains(recipe),
                MonstersHere = kinds => MonstersIn(client.Character?.Place.World ?? 0, kinds),
                IsInRanch = () => IsInRanch(client), CanBridge = bridge => CanBridge(client, bridge),
                NationScore = nation => NationScoresOf(who.Character.Id).GetValueOrDefault(nation),
                HasGuildBonus = bonus => HasGuildBonus(client, bonus), CompanyRank = () => CompanyRankOf(account.Id), MeritRank = () => MeritRankOf(who.Character.Id), Gauge = () => GaugeOf(who.Character.Id),
                HasCosmetic = cosmetic => looks.KnowsCosmetic(client, cosmetic),
                Territory = () => TerritoryAt(client.Character!.Place), Mood = MoodOf, HasCompanion = kind => HasCompanion(account.Id, kind), IsHavenWorld = Homes.HavenWorld.IsOne, IsBattleground = IsBattleground,
                Unknown = Report,
            } : null;

    /// <summary>
    /// The pictures for the marks of the map that the finished quests of a character have given it. The client only hears of them with all
    /// the rest of its character (bXG, bkK), so that they are there the next time it comes in.
    /// </summary>
    public IReadOnlyList<int> MapMarksOf(long character) => Book is not { } book ? []
        : [.. LogOf(character).Finished.Keys.SelectMany(quest => book.Quests.GetValueOrDefault(quest)?.Rewards ?? []).Where(reward => reward is { Kind: QuestReward.Landmark, Values.Count: > 0 }).Select(reward => reward.Values[0]).Distinct().Order()];

    /// <summary>The quest of who has just come into the World of Twelve, A Fateful Encounter, which ends with the one it is sent to first.</summary>
    private const int Arrival = 5568;

    /// <summary>Where Goultard stands, for who has been given that quest and has not finished it: the client has it as the place of its last goal.</summary>
    public World.Place? ArrivalOf(long character) => Book?.Quests.GetValueOrDefault(Arrival) is { } quest && LogOf(character) is var log
        && log.Started.ContainsKey(Arrival) && !log.Finished.ContainsKey(Arrival) && quest.Goals is [.., { Places: [var at, ..] }]
            ? new World.Place(at.World, at.X, at.Y, (short)at.Altitude) : null;

    /// <summary>What the operator of the server has changed, as it stands now.</summary>
    public Func<WakfuRules> Rules { get; set; } = () => new WakfuRules();

    /// <summary>What a character that is not the one played has eaten or drunk, with its levels.</summary>
    public Func<long, IReadOnlyList<(int State, int Level)>> LastingOf { get; set; } = _ => [];

    /// <summary>Whether a condition of the client holds for one of the characters of a player.</summary>
    public bool Allows(WakfuConnection client, long who, string when) => who == client.Character?.Id ? QuestionsOf(client)?.Holds(when) != false
        : AskHeroes(client, questions => questions.Holds(when)).GetValueOrDefault(who, true);

    public Func<WakfuConnection, bool> IsInRanch { get; set; } = _ => false;

    public Func<WakfuConnection, int, bool> CanBridge { get; set; } = (_, _) => false;

    /// <summary>Whether the guild of somebody has a bonus, and which ranks an account has as a troupe and a character among those who fight each other.</summary>
    public Func<WakfuConnection, int, bool> HasGuildBonus { get; set; } = (_, _) => false;
    public Func<long, int> CompanyRankOf { get; set; } = _ => 0;
    public Func<long, int> MeritRankOf { get; set; } = _ => 0;
    public Func<long, int> GaugeOf { get; set; } = _ => 0;

    /// <summary>Who looks after the territory of a place, and how it finds it; the companions of an account, and the worlds of the battles.</summary>
    public Func<World.Place, Protector?> TerritoryAt { get; set; } = _ => null;
    public Func<Protector, Satisfaction> MoodOf { get; set; } = _ => Satisfaction.WantsNothing;
    public Func<long, int, bool> HasCompanion { get; set; } = (_, _) => false;
    public Func<long, bool> IsBattleground { get; set; } = _ => false;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _notKnown = new();

    /// <summary>Says once of each question of the client that nobody here can answer it.</summary>
    private void Report(string question)
    {
        if (_notKnown.TryAdd(question, 0))
            log($"no answer to {question}, which a condition of the client asks: it counts as no");
    }

    /// <summary>What somebody has done for each nation.</summary>
    public Func<long, IReadOnlyDictionary<int, int>> NationScoresOf { get; set; } = _ => new Dictionary<int, int>();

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

    /// <summary>A challenge of a territory has been won.</summary>
    /// <param name="whose">Which of the characters that are together it counts for; all of them when it does not say.</param>
    public async Task ChallengedAsync(WakfuConnection client, int challenge, Func<long, bool>? whose = null)
    {
        Doer[] team = [.. DoersOf(client, whose)];
        await DoAsync(team, (book, _) => book.ByChallenge[challenge].Select(goal => (goal, 1)));
        await CountAsync(team, how => how.AnyChallenge ? 1 : 0);
    }

    /// <summary>Whether a quest that somebody has been given, or one of those with it, still waits for that challenge or for any of them.</summary>
    public bool WantsChallenge(WakfuConnection client, int challenge) => Book is { } book && DoersOf(client).Any(who =>
        book.ByChallenge[challenge].Concat(content.Counters.Where(counter => counter.Value.AnyChallenge).SelectMany(counter => book.ByCount[counter.Key]))
            .Any(goal => !who.Quests.Goals.Contains(goal) && book.OfGoal.TryGetValue(goal, out Quest? quest) && who.Quests.Started.ContainsKey(quest.Id) && QuestionsOf(who)?.IsRunning(quest.Id) == true));

    /// <summary>Something has been made.</summary>
    // Client category 940. The seal is a character reward for the six master achievements.
    internal static readonly (int Craft, int Apprentice, int Master, int Seal)[] HarvestGoals =
    [
        (64, 741, 744, 763), (72, 747, 750, 764), (71, 753, 757, 765),
        (73, 756, 758, 766), (74, 759, 760, 767), (75, 761, 762, 768)
    ];

    internal Func<long, IReadOnlyDictionary<int, long>>? HarvestExperience { get; set; }

    internal async Task HarvestAsync(WakfuConnection client)
    {
        if (client.SkipsStories || client.Character == null || Book is not { } book) return;
        var xp = HarvestExperience?.Invoke(client.Account!.Id);
        var levels = HarvestGoals.ToDictionary(row => row.Craft, row => xp is null
            ? CraftLevelOf(client, row.Craft) : Crafts.CraftExperience.LevelAt(xp.GetValueOrDefault(row.Craft)));
        foreach (var who in DoersOf(client))
        {
            foreach (var row in HarvestGoals)
            {
                if (levels[row.Craft] >= 50 && !who.Quests.Goals.Contains(row.Apprentice))
                    await DoAsync(who, _ => [(row.Apprentice, 1)]);
                if (levels[row.Craft] >= 155 && !who.Quests.Goals.Contains(row.Master))
                    await DoAsync(who, _ => [(row.Master, 1)]);
                if (!who.Quests.Goals.Contains(row.Seal) && book.OfGoal.TryGetValue(row.Master, out var master)
                    && who.Quests.Finished.ContainsKey(master.Id))
                    await DoAsync(who, _ => [(row.Seal, 1)]);
            }
        }
    }

    public async Task MadeAsync(WakfuConnection client, Recipe recipe, int? profession = null, int times = 1)
    {
        await DoAsync(client, book => recipe.Products.SelectMany(product => book.ByMake[product.Item].Select(goal => (goal, product.Quantity * times))));
        await CountAsync(client, how => recipe.Products.Where(product => how.AnyMade || how.Make.Contains(product.Item)).Sum(product => product.Quantity) * times,
            profession.HasValue && Math.Abs((long)profession.Value - recipe.Level) > 35 ? _ => 0 : null);
    }

    /// <summary>One of the things that can be done to a resource, or to a monster, has been done.</summary>
    public Task GatheredAsync(WakfuConnection client, int collect, Place? cell = null)
    {
        if (collect == 1347 && cell is { World: 713, X: 29, Y: 2 } && client.Quests?.Variables.GetValueOrDefault("BontaGallery") == 3)
            Note(client, "BontaExit", 1);
        return DoAsync(client, (book, who) => book.ByGather[collect]
            .Where(goal => goal != 3041 || NextRubble(who.Quests, cell)).Select(goal => (goal, 1)));
    }

    // Credit existing wool too when resuming an earlier save. Reopening an empty pile gives no credit.
    public Task WildWoolAsync(WakfuConnection client, int held) => DoAsync(client, (_, who) =>
        Math.Min(10, held) - who.Quests.Progress.GetValueOrDefault(3055) is > 0 and var gained ? [(3055, gained)] : []);

    // Both passages use the same action. Clearing the first one again after it respawns is not a second discovery.
    internal static bool NextRubble(QuestLog log, Place? cell) =>
        (cell, log.Progress.GetValueOrDefault(3041), log.Variables.GetValueOrDefault("BontaGallery")) switch
        {
            ({ World: 713, X: 11, Y: 3 }, 0, >= 1) => true,
            ({ World: 713, X: 18, Y: 7 }, 1, >= 2) => true,
            _ => false
        };

    /// <summary>Something has been put in the ground.</summary>
    public async Task PlantedAsync(WakfuConnection client, int resource)
    {
        await DoAsync(client, book => book.ByPlant[resource].Select(goal => (goal, 1)));
        await CountAsync(client, how => how.Plant.Contains(resource) ? 1 : 0);
    }

    /// <summary>Whether a player has done a goal.</summary>
    public bool HasDone(WakfuConnection client, int goal) => client.Quests?.Goals.Contains(goal) == true;

    /// <summary>Goals that something of the world was there for.</summary>
    /// <param name="whose">Which of the characters that are together they count for; all of them when it does not say.</param>
    public Task DoneAsync(WakfuConnection client, IEnumerable<int> goals, Func<long, bool>? whose = null) =>
        DoAsync(DoersOf(client, whose), (_, _) => goals.Select(goal => (goal, 1)));

    /// <summary>Something of the world has been used, which may be all a goal wants.</summary>
    public Task UsedAsync(WakfuConnection client, long element) =>
        DoAsync(client, book => book.ByUse[element].Where(goal => goal is not (Prayer or Prayers)).Select(goal => (goal, 1)));

    /// <summary>The quest that the Almanax gives everybody each day, from level 10 on.</summary>
    internal const int Almanax = 5259;

    /// <summary>To pray, for that quest and for the achievement of fifty days. Their marker is on the boat to the temple, but it is the altar that counts.</summary>
    internal const int Prayer = 10934, Prayers = 8764;

    /// <summary>Somebody has prayed at the altar of the Almanax.</summary>
    public async Task PrayAsync(WakfuConnection client)
    {
        foreach (Doer who in DoersOf(client))
            await PrayAsync(who);
    }

    /// <summary>The daily Almaton and the fifty-day achievement share the same prayer.</summary>
    private async Task PrayAsync(Doer client)
    {
        await RenewAsync(client);
        QuestLog journal = client.Quests;
        if (!journal.Started.ContainsKey(Almanax))
            await StartAsync(client, Almanax);
        if (QuestionsOf(client)?.IsRunning(Almanax) == true)
        {
            if (!journal.Started.ContainsKey(4249))
                await StartAsync(client, 4249);
            await DoAsync(client, _ => [(Prayer, 1)]);
            if (journal.Finished.ContainsKey(Almanax))
                await DoAsync(client, _ => [(Prayers, 1)]);
        }
    }

    /// <summary>Somebody has been talked to.</summary>
    public Task TalkedAsync(WakfuConnection client, int kind) => DoAsync(client, book => book.ByTalk[kind]
        .Where(goal => !content.Goals[goal].TalkAtMarker || book.Goals[goal].Places.Contains((client.TalksTo.X, client.TalksTo.Y, client.TalksTo.Altitude, client.TalksTo.World)))
        .Select(goal => (goal, 1)));

    /// <summary>Something has been said to somebody: it may give a quest, or be what one asked for.</summary>
    /// <param name="criterion">What saying it asks for: the one that talks has met it, and it counts only for the heroes that would too.</param>
    public async Task RepliedAsync(WakfuConnection client, int reply, string criterion = "")
    {
        Doer[] team = [.. DoersOf(client).Where(who => !who.IsHero || QuestionsOf(who)?.Holds(criterion) == true)];
        if (content.Starts.TryGetValue(reply, out int quest))
            await StartAsync(team, quest);
        if (content.Ends.TryGetValue(reply, out int goal))
            await DoAsync(team, (_, _) => [(goal, 1)]);
    }

    /// <summary>The ones of the window of the guild: the client lets each member take them there, once a day.</summary>
    private const int OfGuilds = 149;

    /// <summary>The lists of the Disciples of Otomai: each character hands over what is its own.</summary>
    private const int OfDisciples = 516;

    /// <summary>Those monsters have been beaten.</summary>
    public async Task BeatenAsync(WakfuConnection client, IReadOnlyList<int> kinds, FightFacts fight)
    {
        if (client.SkipsStories)
            return;
        IEnumerable<int> Beaten(QuestBook book, Doer who) => kinds.SelectMany(kind => book.ByKill[kind]).Where(goal => Fits(who, content.Goals[goal], fight));
        if (Book is { } all)
            foreach (Doer who in DoersOf(client))
                Remember(all, who, Beaten(all, who));
        await DoAsync(client, (book, who) => Beaten(book, who).GroupBy(goal => goal).Select(goal => (goal.Key, goal.Count())));
        await CountAsync(client, how => how is { AnyKill: true, Levels: [var least, var most] } && fight.Beaten is { } levels ? levels.Count(level => level >= least && level <= most)
            : how.AnyKill ? kinds.Count : kinds.Count(how.Kill.Contains), who => fight.GuildKillsOf(who.Character.Id));
        foreach (Doer who in DoersOf(client))
            await OfferUlluAsync(who);
        await DoAsync(client, (book, who) => book.ByLevel.Where(goal => content.Goals[goal].Level <= who.Level).Select(goal => (goal, 1)));
    }

    /// <summary>The Disciples of Otomai take into account whom somebody had beaten before accepting their list.</summary>
    private void Remember(QuestBook book, Doer who, IEnumerable<int> beaten)
    {
        int before = who.Quests.DiscipleVictories.Count;
        who.Quests.DiscipleVictories.UnionWith(beaten.Where(goal => IsOfDisciples(book, goal) && !who.Quests.Goals.Contains(goal)));
        if (before != who.Quests.DiscipleVictories.Count)
            store.Save(who.Character.Id, who.Quests);
    }

    private static bool IsOfDisciples(QuestBook book, int goal) => book.OfGoal.GetValueOrDefault(goal)?.Category == OfDisciples;

    /// <summary>On re-entry replay only the recorded boss objectives, never their loot or combat rewards.</summary>
    internal async Task RestoreHuntsAsync(WakfuConnection client)
    {
        foreach (Doer who in DoersOf(client).Where(who => who.Quests.DiscipleVictories.Count > 0))
            await DoAsync(who, book => who.Quests.DiscipleVictories.Where(goal => IsOfDisciples(book, goal) && content.Goals.GetValueOrDefault(goal)?.Kill.Count > 0)
                .Select(goal => (goal, 1)));
    }

    /// <summary>
    /// The quests that run from the beginning and only ask for others to have been ended, such as those of the chapters, count what somebody had ended before we knew
    /// which ones they were. What can be done again counts only when it is done.
    /// </summary>
    internal async Task CatchUpAsync(WakfuConnection client)
    {
        foreach (Doer who in DoersOf(client))
            await DoAsync(who, book => who.Quests.Finished.Keys.Where(quest => book.Quests.GetValueOrDefault(quest)?.Repeats == false).SelectMany(quest => book.ByQuest[quest])
                .Where(goal => !who.Quests.Goals.Contains(goal) && book.OfGoal.GetValueOrDefault(goal)?.StartsActive == true
                    && content.Goals[goal] is { Times: 1, Items.Count: 0 } && book.Goals[goal].Wanted <= 1).Distinct().Select(goal => (goal, 1)).ToList());
    }

    /// <summary>The boss of a dungeon has been beaten.</summary>
    /// <param name="first">Whether it fell before all the others.</param>
    /// <param name="last">Whether it fell after them.</param>
    public async Task ClearedAsync(WakfuConnection client, int dungeon, bool first, bool last, FightFacts fight)
    {
        if (client.Run is { Competitive: true } run && run.Dungeon.Id == dungeon && Calm(clock.GetUtcNow()) && !client.IsSimulated)
            foreach (Doer who in DoersOf(client).Where(who => who.Quests.Started.ContainsKey(3874) && !who.Quests.Finished.ContainsKey(3874)))
            {
                await RenewAsync(who);
                int quantity = Tears(run.Dungeon.Level, run.Level);
                if (quantity <= 0 || QuestionsOf(who)?.IsRunning(3874) != true)
                    continue;
                await DoAsync(who, _ => [(8194, 1)]);
                if (who.Quests.Finished.ContainsKey(3874))
                    await items.GiveToAsync(client, who.Character.Id, 24029, quantity);
            }
        await CountAsync(client, how => how.AnyBoss || (how.LevelledBoss && client.Run is { Competitive: true }) ? 1 : 0);
        await DoAsync(client, (book, who) => book.ByDungeon[dungeon].Concat(book.ByDungeon[GoalContent.AnyDungeon])
            .Where(goal => (goal != 2575 || fight.GuildDungeonOf(who.Character.Id) != false) && content.Goals[goal] is var how && (!how.BossFirst || first) && (!how.BossLast || last)
                && Fits(who, how, fight)).Select(goal => (goal, 1)));
    }

    /// <summary>Whether a fight has been as a goal asks for.</summary>
    private static bool Fits(Doer who, GoalContent how, FightFacts fight) => who.Client is var client &&
        (how.KillTerritories.Count == 0 || how.KillTerritories.Contains(fight.Territory))
        && (client.Run?.Level ?? 0) >= how.Stasis && (!how.Competitive || client.Run is { Competitive: true })
        // Victory XP can raise the character above the bracket before the goal is checked.
        && (how.AtLevel == 0 || (fight.Levels is { } levels
            ? levels.TryGetValue(who.Character.Id, out int played) && played <= how.AtLevel
            : (who.Builds?.Current.LevelAt(who.Level) ?? who.Level) <= how.AtLevel))
        && (client.Run?.Stele?.Trials.Count ?? 0) >= how.Steles && (how.Guest.Count == 0 || fight.Guests?.Any(guest => how.Guest.Contains(guest.Kind)) == true) && (!how.AllAlive || fight.AllAlive)
        && (how.Minutes == 0 || fight.Lasted < TimeSpan.FromMinutes(how.Minutes)) && (how.Turns == 0 || fight.Rounds < how.Turns);

    /// <summary>An action of the client has been done with something of the world.</summary>
    public Task ActedAsync(WakfuConnection client, int action) => DoAsync(client, book => book.ByAct[action].Select(goal => (goal, 1)));

    public Task MergedAsync(WakfuConnection client, int item) => DoAsync(client, book => book.ByMerge[item].Select(goal => (goal, 1)));

    public Task EmotedAsync(WakfuConnection client, int emote) => DoAsync(client, book => book.ByEmote[emote].Select(goal => (goal, 1)));

    /// <summary>A character is somewhere else, or of another level.</summary>
    public async Task ArrivedAsync(WakfuConnection client)
    {
        if (client.SkipsStories)
            return;
        await client.TogetherAsync(async () =>
        {
            await HarvestAsync(client);
            foreach (Doer who in DoersOf(client))
                await ArrivedAsync(who);
        });
    }

    // A follower added after arrival missed the invitation. Do not replay world
    // entry for the leader or count a fresh visit to the map for the group.
    internal async Task HeroesJoinedAsync(WakfuConnection client)
    {
        await HarvestAsync(client);
        if (!client.SkipsStories)
            foreach (var hero in HeroesWith(client))
            {
                await OfferUlluAsync(hero);
                if (hero.Character.Place.World == Astrub && await OfferTourAsync(hero))
                    continue;
                await OfferNearbyAsync(hero);
            }
    }

    private async Task<bool> OfferTourAsync(Doer who) =>
        Book?.Unlocked(TourOfAstrub, who.Quests) == true && await StartAsync(who, TourOfAstrub);

    private Task OfferUlluAsync(Doer who) =>
        who.Quests.Finished.ContainsKey(2170) && !who.Quests.Started.ContainsKey(LeavingAstrub)
            ? StartAsync(who, LeavingAstrub) : Task.CompletedTask;

    private const int CompensationToken = 20025, CompensationQuest = 2798;

    internal Task GrantedAsync(WakfuConnection client, long owner, int item) =>
        item == CompensationToken && !client.SkipsStories
            ? StartAsync(client, CompensationQuest, id => id == owner)
            : Book is { } all && (all.ByGet.Contains(item) || all.ByHold.Contains(item)) ? DoAsync(DoersOf(client, id => id == owner), (book, who) => book.ByGet[item]
                .Concat(book.ByHold[item].Where(goal => who.Bags?.Count(item) >= content.Goals[goal].Hold[item])).Select(goal => (goal, 1))) : Task.CompletedTask;

    private async Task<bool> OfferNearbyAsync(Doer who)
    {
        Place place = who.Character.Place;
        int level = who.Level;
        foreach (var (quest, from, goals) in Book?.Owed ?? [])
            if (quest.Level <= level && !who.Quests.Started.ContainsKey(quest.Id)
                && (from.Any(id => who.Quests.Started.ContainsKey(id) || who.Quests.Finished.ContainsKey(id)) || goals.Any(who.Quests.Goals.Contains))
                && await StartAsync(who, quest.Id))
                return true;
        foreach (var (quest, at) in Book?.Around[place.World] ?? [])
            if (quest.Level <= level && Math.Max(Math.Abs(at.X - place.X), Math.Abs(at.Y - place.Y)) <= StartsWithin(quest, place.World)
                && await StartAsync(who, quest.Id))
                return true; // Starting a quest already checks for further offers.
        return false;
    }

    private async Task ArrivedAsync(Doer client)
    {
        Place place = client.Character.Place;
        await RenewAsync(client);
        int level = client.Level;
        if (!client.Client.IsSimulated && level >= Book?.Quests.GetValueOrDefault(Almanax)?.Level && !client.Quests.Started.ContainsKey(Almanax))
            await StartAsync(client, Almanax);
        if (client.Character.Nation != 0)
            await DoAsync(client, _ => [(Allegiance, 1)]);
        if (_lands.Contains(place.World) || client.Quests.Started.ContainsKey(Arrival))
            await DoAsync(client, _ => [(OffTheFirstIslands, 1)]);
        await OfferUlluAsync(client);
        if (!client.Client.IsSimulated)
            foreach (int call in content.Calls)
                await StartAsync(client, call);
        // A token may already be in the bag on entering the tavern, e.g. after reconnecting.
        if (place.World == 544 && !client.Quests.Started.ContainsKey(CompensationQuest)
            && !client.Quests.Finished.ContainsKey(CompensationQuest) && client.Bags?.Count(CompensationToken) > 0
            && await StartAsync(client, CompensationQuest))
            return;
        // Tour of Astrub spans levels 10 to 35. Older journals only offered it at 35
        // and credited the rescue on the first conversation with Pappy Pal.
        if (place.World == Astrub && await OfferTourAsync(client))
            return;
        // Older journals missed the Dark Rooms objective of the permanent Astrub achievement.
        if (place.World == Astrub && client.Quests.Finished.ContainsKey(2170)
            && !client.Quests.Finished.ContainsKey(5491) && !client.Quests.Goals.Contains(11374))
            await DoAsync(client, book => book.ByQuest[2170].Where(goal => goal == 11374).Select(goal => (goal, 1)));
        if (await OfferNearbyAsync(client)) return;
        await DoAsync(client, book => book.ByWorld[place.World].Where(goal => IsNear(book, goal, place)).Select(goal => (goal, 1)));
        await DoAsync(client, book => book.ByArriving[place.World].Select(goal => (goal, 1)));
        await DoAsync(client, book => book.ByLeaving.Where(goal => book.Goals[goal].Places.All(each => each.World != place.World)).Select(goal => (goal, 1)));
        await DoAsync(client, book => book.ByLevel.Where(goal => content.Goals[goal] is { Win: false } how && how.Level <= level).Select(goal => (goal, 1)));
    }

    private static bool IsNear(QuestBook book, int goal, Place place, int reach = 0) =>
        book.Goals[goal].Places.Any(each => each.World == place.World
            && Math.Max(Math.Abs(each.X - place.X), Math.Abs(each.Y - place.Y)) <= (reach > 0 ? reach : book.Content.Goals[goal].Reach));

    // The target is shared server-wide for the client's reset period. Rotate in stable
    // ID order so a restart or a different order of the client tables cannot reroll it.
    internal static int DailyHunt(IEnumerable<Quest> options, DateTimeOffset now)
    {
        // The journal retains an old Bow Meow scoreboard and the Dark Hurl captain.
        // Neither has a matching dungeon in the installed client.
        var pool = options.Where(q => q.Id is not (4065 or 4165) && !q.When.Trim().Equals("False", StringComparison.OrdinalIgnoreCase))
            .OrderBy(q => q.Id).ToArray();
        if (pool.Length == 0) return 0;
        var first = pool[0];
        var period = first.Period > TimeSpan.Zero ? first.Period : TimeSpan.FromDays(1);
        long day = (long)Math.Floor((now - first.PeriodsFrom) / period);
        long index = (day + first.Category) % pool.Length;
        return pool[(index + pool.Length) % pool.Length].Id;
    }

    /// <summary>Offer the daily target without replacing a hunter's existing assignment.</summary>
    internal async Task StartHuntAsync(WakfuConnection client, IReadOnlyList<int> weekly, int category, string criterion)
    {
        if (Book is not { } book || category == 0)
            return;
        var options = book.Quests.Values.Where(q => q.Category == category).ToArray();
        int chosen = DailyHunt(options, clock.GetUtcNow());
        foreach (Doer member in DoersOf(client))
        {
            await RenewAsync(member);                    // that of yesterday does not stand in the way
            if (QuestionsOf(member) is not { } questions || !questions.Holds(criterion))
                continue;
            foreach (int id in weekly)
                if (book.Quests.TryGetValue(id, out var quest) && member.Level >= quest.Level)
                    await StartAsync(member, id);
            if (options.Any(q => questions.Has(q.Id)))
                continue;
            if (book.Quests.TryGetValue(chosen, out var daily) && daily.Level <= member.Level && questions.Holds(daily.When))
                await StartAsync(member, chosen);
        }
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
    internal Func<WakfuConnection, bool> TakesPart { get; set; } = _ => false;

    /// <summary>Gives a quest to a player and to the heroes that are with it; nothing happens to who already has it or does not deserve it yet.</summary>
    /// <param name="whose">Which of them may get it; all of them when it does not say.</param>
    /// <returns>Whether the character it leads has got it.</returns>
    public Task<bool> StartAsync(WakfuConnection client, int quest, Func<long, bool>? whose = null) => StartAsync([.. DoersOf(client, whose)], quest);

    private async Task<bool> StartAsync(IReadOnlyList<Doer> team, int quest)
    {
        if (quest == 3874 && (!Calm(clock.GetUtcNow()) || team.Any(who => who.Client.IsSimulated)))
            return false;
        bool started = false;
        if (team.Count > 0)
            await team[0].Client.TogetherAsync(async () =>
            {
                foreach (Doer who in team)
                    started |= await StartAsync(who, quest) && !who.IsHero;
            });
        return started;
    }

    /// <summary>Gives a contract of a board to each of the characters that are together that is of its level and has it offered.</summary>
    /// <returns>Whether it was for any of them.</returns>
    internal async Task<bool> TakeAsync(WakfuConnection client, Quest contract, Func<PlayerQuestions, bool> isOffered)
    {
        Doer[] team = [.. DoersOf(client).Where(who => contract.Level <= who.Level && QuestionsOf(who) is { } questions && isOffered(questions))];
        await StartAsync(team, contract.Id);
        if (team is [{ IsHero: false } leader, ..] && !leader.Quests.Started.ContainsKey(contract.Id) && Book?.LowerRanks(contract.Id).All(leader.Quests.Finished.ContainsKey) == false)
            await StaffCommands.SayAsync(client, Texts.LowerRanksFirst(client.Language)); // the client shows it as if it could be taken
        return team.Length > 0;
    }

    private async Task<bool> StartAsync(Doer client, int quest)
    {
        (WakfuCharacter character, QuestLog quests) = (client.Character, client.Quests);
        if (quest == 3874 || Book?.Quests.GetValueOrDefault(quest)?.Category == OfGuilds)
            await RenewAsync(client);
        if (Book?.Quests.GetValueOrDefault(quest) is not { } what
            || QuestionsOf(client) is not { } questions || questions.Has(quest) || !Book.Unlocked(quest, quests) || !questions.Holds(what.When))
            return false;
        if (quest == LeavingAstrub && client.Level < what.Level)
            return false;
        if (client.IsHero && what.ContractRank > 0 && what.Level > client.Level)
            return false;                                // it does not come by a contract too hard for it because of who it goes with
        if (what.Category == OfGuilds)
        {
            if (OwnGuildOf(client) is not (not 0 and var guild))
                return false;
            quests.GuildAtStart[quest] = guild;
        }
        if (!quests.Started.TryAdd(quest, Now))
            return false;                                // another thread has just given it, and what goes with it
        // What comes by itself every day does not push out what the player has at the side of the screen.
        bool follows = what is { Kind: not 0, Visible: true } && (quest != Almanax || quests.Followed.Count < QuestLog.MostFollowed);
        IReadOnlyList<int> gone = follows ? quests.Follow(quest) ?? [] : [];
        store.Save(character.Id, quests);
        log($"character {character.Id} starts quest {quest}");
        await client.SendAsync(new QuestStarted(character.Id, quest));
        foreach (int old in gone)
            await client.SendAsync(new QuestFollowed(character.Id, old, Followed: false));
        if (follows)
            await client.SendAsync(new QuestFollowed(character.Id, quest, Followed: true));
        if (!client.IsHero && content.Supplies.TryGetValue(quest, out var supplies))
            foreach (var (item, quantity) in supplies)
                await items.GiveAsync(client.Client, item, quantity);
        if (quest == TourOfAstrub)                       // what it asks to have finished may be from before it was given
            await DoAsync(client, book => quests.Finished.Keys.SelectMany(id => book.ByQuest[id])
                .Where(goal => book.OfGoal[goal].Id == quest).Distinct().Select(goal => (goal, 1)));
        await ArrivedAsync(client);                      // what it asks for may be done already
        return true;
    }

    private long Now => clock.GetUtcNow().ToUnixTimeMilliseconds();

    private Task DoAsync(WakfuConnection client, Func<QuestBook, IEnumerable<(int Goal, int Times)>> which) => DoAsync(client, (book, _) => which(book));

    /// <summary>What a player does counts for the quests of the character it leads, and for those of the heroes that are with it.</summary>
    private Task DoAsync(WakfuConnection client, Func<QuestBook, Doer, IEnumerable<(int Goal, int Times)>> which) => DoAsync(DoersOf(client), which);

    private async Task DoAsync(IEnumerable<Doer> team, Func<QuestBook, Doer, IEnumerable<(int Goal, int Times)>> which)
    {
        HashSet<int> done = [];
        Doer[] all = [.. team];
        if (all.Length > 0)
            await all[0].Client.TogetherAsync(async () =>
            {
                foreach (Doer who in all)
                    await DoAsync(who, book => which(book, who), done);
            });
    }

    /// <summary>Moves goals on, and ends whatever that ends.</summary>
    /// <param name="done">Those the one who leads has just done: what it has handed over for one is not asked again of its heroes.</param>
    private Task DoAsync(Doer client, Func<QuestBook, IEnumerable<(int Goal, int Times)>> which, HashSet<int>? done = null) =>
        client.Client.TogetherAsync(() => MoveAsync(client, which, done));

    private async Task MoveAsync(Doer client, Func<QuestBook, IEnumerable<(int Goal, int Times)>> which, HashSet<int>? done)
    {
        if (Book is not { } book)
            return;
        (WakfuCharacter character, QuestLog quests) = (client.Character, client.Quests);
        foreach (var (goal, times) in which(book).ToList())
        {
            if (quests.Goals.Contains(goal) || QuestionsOf(client) is not { } questions || !book.OfGoal.TryGetValue(goal, out Quest? quest)
                || !questions.IsRunning(quest.Id) || !Eligible(client, quests, quest)
                || content.Goals.GetValueOrDefault(goal)?.Always != true && !questions.Holds(book.Goals[goal].Before))
                continue;
            quests.DiscipleVictories.Remove(goal);       // it counts now, and not again when it comes back
            GoalContent? how = content.Goals.GetValueOrDefault(goal);
            if (how is { RequiresGoal: > 0 } && !quests.Goals.Contains(how.RequiresGoal) || how?.AllQuests.All(quests.Finished.ContainsKey) == false)
                continue;
            int wanted = book.Goals[goal].Wanted is > 0 and var said ? said : how?.Times ?? 1;
            int now = wanted > 1 && how is not null ? quests.Progress.Change(goal, had => had + times) : quests.Progress.GetValueOrDefault(goal) + times;
            if (how is not null && book.Goals[goal] is { Wanted: > 0 } counted)
                await SetAsync(client, counted.Names.First(), Math.Min(wanted, now));
            if (wanted > 1 && how is not null && now < wanted)
            {
                store.Save(character.Id, quests);
                continue;
            }

            // What it asks for is paid once, though two things may end it at the same time.
            if (!quests.TakeUp(goal))
                continue;
            try
            {
                // Older heroes got the three flower objectives without the tears. Recover only
                // the missing flower drops at the hand-in after the gravedigger's fourth tear.
                if (quest.Id == 3095 && goal == 6937 && quests.Goals.Contains(6936)
                    && Enumerable.Range(6933, 3).All(quests.Goals.Contains)
                    && client.Bags is { } bags && bags.Count(21602) is > 0 and < 4 and var tears)
                    await ItemHandler.TellAsync(client.Client, character.Id, bags.Add(21602, 4 - tears, out _));
                // Each eligible character needs their own shell to give to Mishell.
                if (quest.Id == 3227 && goal == 6748 && client.Bags?.Count(21601) == 0
                    && await items.GiveToAsync(client.Client, character.Id, 21601, 1) != 1)
                    continue;
                if (how is { Items.Count: > 0 } && RequiresHandIn(client.IsHero, quest.Category, how, done?.Contains(goal) == true) && !await HandOverAsync(client, how.Items))
                    continue;
                if (!client.IsHero)
                    done?.Add(goal);
                quests.Progress.Remove(goal);
                quests.Goals.Add(goal);
            }
            finally
            {
                quests.LeaveOff(goal);
            }

            store.Save(character.Id, quests);
            log($"character {character.Id} does {goal} of quest {quest.Id}");
            // The chief's gate checks each party member. Also cover heroes who finished
            // the hand-in before the miner started supplying the whole party.
            if ((quest.Id == 1646 && goal == 3056 || quest.Id == 1637 && goal == 3057 && quests.Finished.ContainsKey(1646))
                && client.Bags?.Count(17828) == 0)
                await items.GiveToAsync(client.Client, character.Id, 17828, 1);
            bool ends = quest.Goals.All(each => quests.Goals.Contains(each.Id));
            if (!ends)
                await client.SendAsync(new QuestGoalDone(character.Id, goal));
            if (!client.IsHero && content.Scenes.TryGetValue(goal, out IReadOnlyList<int>? scene) && IsNear(book, goal, client.Character.Place, SceneReach))
                await client.SendAsync(new SceneMoment(scene[0], scene[1]));
            if (ends)
                await FinishAsync(client, quest, goal);
            foreach (int next in book.AfterGoal[goal].Where(next => book.Quests[next].Level <= client.Level))
                await StartAsync(client, next);
        }
    }

    /// <summary>Keeps something of ours about a character, which its client does not hear of.</summary>
    public void Note(WakfuConnection client, string name, long value) =>
        Note(client, new Dictionary<string, long> { [name] = value }, "");

    // The leader already paid through Residents.TakeAsync. Check each hero before consuming its key.
    internal async Task NoteHandInAsync(WakfuConnection client, World.Deed deed, string criterion)
    {
        foreach (Doer who in DoersOf(client))
        {
            if (who.IsHero && (criterion.Length == 0 || QuestionsOf(who)?.Holds(criterion) != true
                || !await HandOverAsync(who, deed.Takes)))
                continue;
            foreach (var (name, value) in deed.Notes)
                who.Quests.Variables[name] = value;
            store.Save(who.Character.Id, who.Quests);
            if (who.IsHero)
                await DoAsync(who, _ => deed.Goals.Select(goal => (goal, 1)));
        }
    }

    internal void Note(WakfuConnection client, IReadOnlyDictionary<string, long> notes, string criterion)
    {
        foreach (Doer who in DoersOf(client))
        {
            if (who.IsHero && criterion.Length > 0 && QuestionsOf(who)?.Holds(criterion) != true)
                continue;
            foreach (var (name, value) in notes)
                who.Quests.Variables[name] = value;
            store.Save(who.Character.Id, who.Quests);
        }
    }

    /// <summary>Moves a count of a character and tells its client.</summary>
    private async Task SetAsync(Doer client, string name, long value)
    {
        client.Quests.Variables[name] = value;
        await TellCountAsync(client, name, value);
    }

    private async Task TellCountAsync(Doer client, string name, long value)
    {
        if (Book!.Variables.TryGetValue(name, out int number))
            await client.SendAsync(new QuestCount(client.Character.Id, number, value));
    }

    /// <summary>Whether what is done counts for a quest that is running: old journals may contain an early invitation from Ullu, and those of guilds are of one guild and one day.</summary>
    private bool Eligible(Doer client, QuestLog quests, Quest quest) =>
        (quest.Id != LeavingAstrub || client.Level >= quest.Level)
        && (quest.Category != OfGuilds || (OwnGuildOf(client) is not 0 and var guild
            && quests.GuildAtStart.GetValueOrDefault(quest.Id, guild) == guild
            && quests.Started.TryGetValue(quest.Id, out long start)
            && World.YearOfEvents.Ahead(clock.GetUtcNow(), Rules().Calendar) is var ahead
            && !quest.IsTooLate(DateTimeOffset.FromUnixTimeMilliseconds(start) + ahead, clock.GetUtcNow() + ahead)));

    /// <summary>A chest that is named after what is in it has given it: some counts want the chest, and not the thing.</summary>
    internal async Task DrawnAsync(WakfuConnection client, int chest, int item, string criterion)
    {
        await GiveHeroesAsync(client, new World.Deed { Gives = new Dictionary<int, int> { [item] = 1 } }, criterion);
        await CountAsync(client, how => how.Chest.Contains(chest) ? 1 : 0);
    }

    private Task CountAsync(WakfuConnection client, Func<CounterContent, int> times, Func<Doer, int?>? guildCount = null) => CountAsync(DoersOf(client), times, guildCount);

    /// <summary>Moves on the counts that something adds to, while a quest of the player looks at them, and the goals that only wait for those.</summary>
    /// <param name="guildCount">How much of it counts for the quests of the guilds, which look at the level of each one; all of it when it does not say.</param>
    private async Task CountAsync(IEnumerable<Doer> team, Func<CounterContent, int> times, Func<Doer, int?>? guildCount = null)
    {
        foreach (Doer who in team)
            await CountAsync(who, times, guildCount?.Invoke(who));
    }

    private async Task CountAsync(Doer client, Func<CounterContent, int> times, int? guildCount = null)
    {
        if (Book is not { } book || content.Counters.Count == 0)
            return;
        (WakfuCharacter character, QuestLog quests) = (client.Character, client.Quests);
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
                await TellCountAsync(client, name, quests.Variables.Change(name, had => Math.Min(10, had + more)));
            }
            else
                await TellCountAsync(client, name, quests.Variables.Change(name, had => had + more));
            moved.UnionWith(waiting);
        }

        if (moved.Count == 0)
            return;
        store.Save(character.Id, quests);
        if (QuestionsOf(client) is { } questions)
            await DoAsync(client, _ => [.. moved.Where(goal => !content.Goals.ContainsKey(goal) && book.Goals[goal].Counts.All(questions.Holds)).Select(goal => (goal, 1))]);
    }

    /// <summary>An item has been used, which is all that some counts want.</summary>
    public async Task UsedItemAsync(WakfuConnection client, int item)
    {
        await DoAsync(client, book => book.ByItem[item].Select(goal => (goal, 1)));
        await CountAsync(client, how => how.Item.Contains(item) ? 1 : 0);
    }

    /// <summary>Whether using an item counts for something that a player is at.</summary>
    public bool Wants(WakfuConnection client, int item) => Book is { } book && client.Quests is { } quests
        && content.Counters.Where(counter => counter.Value.Item.Contains(item)).SelectMany(counter => book.ByCount[counter.Key]).Concat(book.ByItem[item])
            .Any(goal => !quests.Goals.Contains(goal) && QuestionsOf(client)?.IsRunning(book.OfGoal[goal].Id) == true);

    internal static bool RequiresHandIn(bool hero, int category, GoalContent goal, bool alreadyPaid) =>
        !hero || category == OfDisciples || goal.IndividualHandIn || !alreadyPaid;

    private async Task<bool> HandOverAsync(Doer who, IReadOnlyDictionary<int, int> wanted)
    {
        if (!who.IsHero)
            return await HandOverAsync(who.Client, wanted);
        if (who.Bags is not { } belongings || wanted.Any(each => belongings.Count(each.Key) < each.Value))
            return false;
        foreach (var (item, quantity) in wanted)
            await ItemHandler.TellAsync(who.Client, who.Character.Id, belongings.Take(item, quantity) ?? []);
        return true;
    }

    /// <summary>Takes from a player all that a goal wants, or nothing.</summary>
    public async Task<bool> HandOverAsync(WakfuConnection client, IReadOnlyDictionary<int, int> wanted, int kamas = 0)
    {
        if (client.Belongings is not { } belongings || wanted.Any(each => belongings.Count(each.Key) < each.Value) || kamas > 0 && !await items.PayAsync(client, -kamas))
            return false;
        foreach (var (item, quantity) in wanted)
            await items.TakeAsync(client, item, quantity);
        return true;
    }

    internal Task FinishAsync(WakfuConnection client, Quest quest) => LeaderOf(client) is { } leader ? FinishAsync(leader, quest) : Task.CompletedTask;

    /// <param name="last">The goal that ends it, which is told after it: so its client has only the sound of the quest, and not that of the goal under it (bkT.iob).</param>
    private async Task FinishAsync(Doer client, Quest quest, int last = 0)
    {
        if (Book is not { } book)
            return;
        (WakfuCharacter character, QuestLog quests) = (client.Character, client.Quests);
        bool first = quests.Finished.TryAdd(quest.Id, Now);
        if (first)
            await client.SendAsync(new QuestDone(character.Id, quest.Id, quests.Finished[quest.Id]));
        if (last != 0)
            await client.SendAsync(new QuestGoalDone(character.Id, last));
        if (!first)
            return;                                      // two of its goals were ended at once, and the other one has come first: the reward is given only once
        bool followed = quests.Unfollow(quest.Id);
        store.Save(character.Id, quests);
        log($"character {character.Id} finishes quest {quest.Id}");
        if (followed)
            await client.SendAsync(new QuestFollowed(character.Id, quest.Id, Followed: false));
        foreach (QuestReward reward in quest.Rewards)
        {
            // The compass comes from the temple chest before the quest ends. The journal also
            // lists it as a reward, including for a character who already owns the account artifact.
            if (quest.Id == 2170 && reward is { Kind: QuestReward.Item, Values: [18722, ..] } && client.Bags?.Count(18722) > 0)
                continue;
            if (await GetsAsync(client, reward))
                await RewardAsync(client, reward);
        }

        if (character.Breed == Lineage.Breed && PlayerQuestions.LineageOf(quest.Id) > 0)
        {
            CharacterBuilds? builds = !client.IsHero ? client.Client.Builds : client.Bags is { } bags ? items.BuildsOf(character, bags) : null;
            await Learning.TellLineageAsync(client.Client, character, WorldEntry.LineageOf(character, builds, quests)!, PlayerQuestions.LineageOf(quest.Id), builds?.All ?? []);
        }

        await DoAsync(client, _ => book.ByQuest[quest.Id].Select(goal => (goal, 1)));
        await CountAsync(client, how => how.Quest.Contains(quest.Id) || how.Category.Contains(quest.Category) ? 1 : 0);
        if (QuestBook.InPlaceOf.TryGetValue(quest.Id, out int old) && quests.Finished.TryAdd(old, Now))
        {
            quests.Started.TryAdd(old, Now);
            store.Save(character.Id, quests);
            await client.SendAsync(new QuestDone(character.Id, old, quests.Finished[old]));
        }

        foreach (int next in book.After[quest.Id].Concat(old != 0 ? book.After[old] : []).ToList())
            await StartAsync(client, next);
    }

    private async Task RewardAsync(Doer who, QuestReward reward)
    {
        if (reward.Values.Count == 0)
            return;
        (WakfuConnection client, WakfuCharacter character) = (who.Client, who.Character);
        int first = reward.Values[0];
        switch (reward.Kind)
        {
            case QuestReward.Item:
                await items.GiveToAsync(client, character.Id, first, reward.Values.Count > 1 ? reward.Values[1] : 1);
                break;
            case QuestReward.Title:
                await looks.LearnAsync(client, CosmeticKind.Title, first);
                break;
            case QuestReward.Emote:
                await looks.LearnEmoteAsync(client, first);
                break;
            case QuestReward.Landmark:
                break;                                   // it goes with the quest: see MapMarksOf
            case QuestReward.Recipe when reward.Values.Count > 1:
                await looks.LearnRecipeAsync(client, first, reward.Values[1]);
                break;
            case QuestReward.GuildPoints:
                await EarnForGuildAsync(character.Id, first);
                break;
            case QuestReward.Kamas:
                await items.PayAsync(client, WakfuRules.More(first, Rules().KamasBonusPercent));
                break;
            case QuestReward.Experience:
                await RewardAsync(who, Experience.FixedQuest(first));
                break;
            case QuestReward.ExperienceByLevel:
                await RewardAsync(who, Experience.OfMonster(Experience.LevelAt(character.Experience)) * first / Hundredths * Experience.OfRewards);
                break;
            default:
                log($"character {character.Id}: reward {reward.Id} is of kind {reward.Kind}, which is not given yet");
                break;
        }
    }

    /// <summary>Tells of what is learned.</summary>
    public Learning Learning { get; set; } = new();

    /// <summary>How many times over somebody learns, for there being others of its account that know more; some of them as they were before what all are given.</summary>
    internal Func<WakfuCharacter, IReadOnlyList<WakfuCharacter>, float> FactorOf { get; set; } = (_, _) => 1;

    /// <summary>The experience of a challenge for one of the characters of a player that are together, as much as the journal promises.</summary>
    /// <param name="before">Those that are given it too, as they were before any was.</param>
    internal Task RewardAsync(WakfuConnection client, long character, int amount, IReadOnlyList<WakfuCharacter> before) =>
        DoersOf(client, id => id == character).FirstOrDefault() is { } who ? RewardAsync(who, Experience.FixedQuest(amount), before) : Task.CompletedTask;

    private async Task RewardAsync(Doer who, double amount, IReadOnlyList<WakfuCharacter>? before = null)
    {
        amount *= FactorOf(who.Character, before ?? who.Before);
        if (!who.IsHero)
        {
            await EarnAsync(who.Client, amount);
            return;
        }

        await EarnAsync(who, amount);
    }

    private async Task EarnAsync(Doer who, double amount)
    {
        long earned = WakfuRules.More((long)amount, Rules().ExperienceBonusPercent);
        if (earned <= 0)
            return;
        who.Character = who.Character with { Experience = who.Character.Experience + earned };
        HeroEarns(who.Client, who.Character.Id, earned);
        await Learning.TellAsync(who.Client, who.Character, earned);
        await HeroWiser(who.Client, who.Character);
    }

    /// <summary>Gives one of the characters of a player some experience out of a fight.</summary>
    public Task EarnAsync(WakfuConnection client, long character, double amount) => client.Character?.Id == character ? EarnAsync(client, amount)
        : DoersOf(client, id => id == character).FirstOrDefault() is { } who ? EarnAsync(who, amount) : Task.CompletedTask;

    /// <summary>Gives a player some experience out of a fight.</summary>
    public async Task EarnAsync(WakfuConnection client, double amount)
    {
        long earned = WakfuRules.More((long)amount, Rules().ExperienceBonusPercent);
        if (earned <= 0)
            return;
        if (client.Character is not { } who)
            return;
        characters.Earn(who.Id, earned);                 // it is of the one it was given to, even if its player has just taken another
        if (client.Change(was => was.Id == who.Id ? was with { Experience = was.Experience + earned } : null) is { } wiser && await Learning.TellAsync(client, wiser, earned) > 0)
            await HealAsync(client);
    }
}
