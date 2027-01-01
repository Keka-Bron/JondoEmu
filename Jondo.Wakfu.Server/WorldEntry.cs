using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Pets;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

/// <summary>Puts a chosen character in its world, and fills the world once the client has loaded it.</summary>
public sealed class WorldEntry(IWakfuCharacters characters, ItemHandler items, QuestHandler quests, Population population, Scenery scenery, Action<string> log)
{
    /// <summary>The spells of the breeds; none without a client's folder to take them from.</summary>
    public Fights.Challengers? Challengers { get; set; }
    public SpellBook? Spells { get; set; }

    public WorldCopies Copies { get; } = new();

    /// <summary>What is kept of each character, and so where it came from.</summary>
    public IWakfuTraits? Traits { get; set; }

    /// <summary>Ours: a bag is opened wherever one is, so that going into it or out of it is not coming from another world.</summary>
    private void Note(WakfuConnection client, WakfuCharacter character, Place next)
    {
        if (character.Place.World == Homes.HavenBag.World || next.World == Homes.HavenBag.World)
            return;
        client.CameFrom = character.Place.World;
        if (!client.IsSimulated)
            Traits?.Set(character.Id, Trait.CameFrom, character.Place.World);
    }

    /// <summary>The ground of the worlds, for whoever plays against the server from the same program.</summary>
    internal WorldMaps? Maps { get; set; }

    /// <summary>How each one played the dungeon it was last in, for when it comes back to the same copy of it from its bag or from out of the game.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, (Place Where, DungeonRun Run)> _runs = new();

    /// <summary>Somebody goes out of its world, or of the game.</summary>
    public void Remember(WakfuConnection client)
    {
        if (client is { Character: { } character, Run: { } run })
            _runs[character.Id] = (character.Place, run);
    }

    private DungeonRun? RunLeftIn(long character, Place place) => _runs.TryGetValue(character, out var left) && left.Where.IsWith(place) ? left.Run : null;

    /// <summary>What the operator of the server has changed, as it stands now.</summary>
    public Func<WakfuRules> Rules { get; set; } = () => new WakfuRules();

    /// <summary>The haven bag of a character, and where it comes back to when it left the game in one.</summary>
    public Func<WakfuCharacter, OutfitSheet> OutfitOf { get; set; } = _ => OutfitSheet.None;
    public Func<WakfuCharacter, HavenBagSheet?> HavenBagOf { get; set; } = _ => null;

    /// <summary>The hardest a character has done each dungeon at.</summary>
    public Func<long, IReadOnlyDictionary<int, int>> RecordsOf { get; set; } = _ => new Dictionary<int, int>();
    public Func<WakfuCharacter, Gobgobs.Gobgob?> GobgobOf { get; set; } = _ => null;
    public Func<long, int> PhoenixOf { get; set; } = _ => -1;
    public Func<long, IReadOnlyDictionary<int, Shortcut>> ShortcutsOf { get; set; } = _ => new Dictionary<int, Shortcut>();
    public Func<long, bool> LearnsFaster { get; set; } = _ => true;

    /// <summary>How much somebody has made of life, less what it has destroyed.</summary>
    public int GaugeOf(long character) => (int)(Traits?.Of(character, Trait.Gauge) ?? 0);

    /// <summary>A player has made something live, or destroyed it, and its heroes with it when they were there too.</summary>
    public async Task WeighAsync(WakfuConnection client, int change, IEnumerable<WakfuCharacter> heroes)
    {
        if (client.Character is not { } own || Traits is not { } traits || change == 0)
            return;
        foreach (WakfuCharacter each in heroes.Prepend(own))
        {
            int before = GaugeOf(each.Id), now = before;
            for (int act = 0; act < Math.Abs(change); act++)
                now = WakfuGauge.After(now, Math.Sign(change));
            if (now == before)
                continue;
            traits.Set(each.Id, Trait.Gauge, now);
            var told = new WakfuGaugeNow(each.Id, now);
            await client.SendAsync(told);
            if (each.Id == own.Id)
                await population.TellAroundAsync(client, told);
        }
    }
    public Func<WakfuCharacter, Place> Back { get; set; } = character => character.Place;

    /// <summary>Where a character still is, when a fight has kept its place while its player was away; null when none has.</summary>
    public Func<WakfuConnection, WakfuCharacter, Task<Place?>> Kept { get; set; } = (_, _) => Task.FromResult<Place?>(null);

    /// <summary>Where somebody comes in who had left the game in a place: there, or somewhere else when it could not go anywhere from it.</summary>
    public Func<WakfuConnection, WakfuCharacter, Place> Freed { get; set; } = (_, character) => character.Place;

    /// <summary>Whether somebody has to stay where it is instead of going to a place: a prisoner goes nowhere.</summary>
    public Func<WakfuConnection, Place, bool> Keeps { get; set; } = (_, _) => false;

    /// <summary>What it has to leave when it goes somewhere else at once.</summary>
    public Func<WakfuConnection, Task> Leaving { get; set; } = _ => Task.CompletedTask;

    /// <summary>What somebody is in the government of its nation; 0 for nothing.</summary>
    public Func<WakfuCharacter, long> RankOf { get; set; } = _ => 0;
    public Func<WakfuCharacter, Ballot> BallotOf { get; set; } = _ => default;

    /// <summary>What its client has to know of the world it goes to before it is there.</summary>
    public Func<WakfuConnection, Place, Task> Coming { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>What its client has to forget of the world it leaves.</summary>
    public Func<WakfuConnection, Task> Parting { get; set; } = _ => Task.CompletedTask;

    /// <summary>Who looks after the territories of a world.</summary>
    public Func<long, IReadOnlyList<ProtectorSheet>> ProtectorsIn { get; set; } = _ => [];

    /// <summary>What a character has done for each nation.</summary>
    public Func<long, IReadOnlyDictionary<int, int>> ScoresOf { get; set; } = _ => new Dictionary<int, int>();

    /// <summary>Gives a character the builds of the brackets of levels it has got to.</summary>
    public Func<WakfuCharacter, CharacterBuilds, Belongings?, IReadOnlyList<Build>> OpenBuilds { get; set; } = (_, _, _) => [];

    /// <summary>Has somebody play at the level of the dungeon it is about to go into.</summary>
    public Func<WakfuConnection, Task> LowerAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>What the client has to know before it hears of the character.</summary>
    public Func<WakfuConnection, Task> Before { get; set; } = _ => Task.CompletedTask;

    /// <summary>Whoever has something to show to a player whose world has just loaded.</summary>
    public List<Func<WakfuConnection, Task>> Arrivals { get; } = [];

    /// <summary>Somebody has gone at once to another place of its own world.</summary>
    public Func<WakfuConnection, Task> Jumped { get; set; } = _ => Task.CompletedTask;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["PlayerLanguage"] = LoadedAsync;
        handlers["InstanceLoaded"] = (_, _) => Task.CompletedTask;
    }

    /// <summary>The time the client goes by. It works out by itself what is of the season, so it has to be the same as here.</summary>
    internal static WorldClock ClockOf(WakfuCalendar held, DateTimeOffset now)
    {
        TimeSpan ahead = YearOfEvents.Ahead(now, held);
        return new WorldClock(now.ToUniversalTime() + ahead, (long)ahead.TotalMilliseconds);
    }

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>What the operator says to everybody, once each time they come to play.</summary>
    public async Task WelcomeAsync(WakfuConnection client)
    {
        if (client.IsWelcome || client.Character is null)
            return;
        client.IsWelcome = true;
        await client.SendAsync(new LootOfTheServer(1 + Rules().DropBonusPercent / 100f));
        if (Rules().WelcomeMessage is { Length: > 0 } words)
            await StaffCommands.SayAsync(client, words);
    }

    public async Task EnterAsync(WakfuConnection client, WakfuCharacter character)
    {
        client.IsWelcome = false;
        client.CameFrom = client.IsSimulated ? null : Traits?.Of(character.Id, Trait.CameFrom);
        if (character.IsNew)
        {
            character = character with { IsNew = false };
            characters.Keep(character);
            items.Endow(character.AccountId, Rules().StartingKamas);
        }

        Place? kept = await Kept(client, character);
        if (!client.IsSimulated)
            items.GatherOrbs(character, [.. characters.Of(character.AccountId).Select(each => each.Id)]);   // once nobody else has these bags out, and before they are taken out here
        client.Character = character = character with { Place = kept ?? Copies.Into(client, character.Id, Back(character), null) };
        client.Belongings = items.Of(character);
        CharacterBuilds builds = client.Builds = items.BuildsOf(character, client.Belongings);
        if (!client.IsSimulated)
            OpenBuilds(character, builds, client.Belongings);
        client.Outfit = OutfitOf(character);
        client.Rides = false;
        if (kept is null && !client.IsSimulated)
        {
            client.Quests = quests.LogOf(character.Id);  // where its quests go on it stays
            if (Freed(client, character) is var free && free != character.Place)
            {
                log($"character {character.Id} could not get out of {character.Place}, and comes in at {free}");
                client.Character = character = character with { Place = Copies.Into(client, character.Id, free, null) };
                characters.Keep(character);
            }
        }
        CharacterSheet sheet = Complete(character, client.Belongings, builds) with { Outfit = client.Outfit, Quests = quests.Open(client, character.Id), Scores = ScoresOf(character.Id), Rank = RankOf(character), Ballot = BallotOf(character), CameFrom = client.CameFrom };
        await client.SendAsync(ClockOf(Rules().Calendar, Clock.GetUtcNow()));
        await client.SendAsync(new AccountKamas(items.Kamas(character.AccountId)));
        await Before(client);
        await items.SendOutfitsAsync(client, [character]);
        client.FromGuild[character.Id] = sheet.FromGuild;
        await client.SendAsync(InformationOf(sheet, builds) with { ReservedIds = items.NewUids() });
        if (kept is null)
            client.Run = RunLeftIn(character.Id, character.Place) ?? DungeonRun.Into(population.Monsters?.Dungeons?.Of(character.Place.World), Data.Stasis.Normal, competitive: false);
        (client.AwaitingWorldLoad, client.MovedMeanwhile) = (true, false);
        await client.SendAsync(new EnterWorld(sheet.ForItsPosition()) { Difficulty = client.Run?.Sheet ?? new(), Protectors = ProtectorsIn(character.Place.World) });
        log($"character {character.Id} goes into world {character.Place.World}");
    }

    /// <summary>A character with all that it carries, wears and knows.</summary>
    private CharacterSheet Complete(WakfuCharacter character, Belongings? belongings, CharacterBuilds builds)
    {
        CharacterSheet sheet = SheetOf(character) with { WakfuGauge = GaugeOf(character.Id), MapMarks = quests.MapMarksOf(character.Id), Bags = belongings?.Sheets ?? [], CanSwim = belongings?.Count(SwimmingAbility.Amulet) > 0, FromGuild = builds.Shared(), QuestItems = belongings?.QuestItems ?? new Dictionary<int, int>(), Worn = builds.Seen, Outfit = OutfitOf(character), HavenBag = HavenBagOf(character), Gobgob = GobgobOf(character)?.Sheet, Phoenix = PhoenixOf(character.Id), Shortcuts = ShortcutsOf(character.Id), LearnsFaster = LearnsFaster(character.Id), DungeonRecords = RecordsOf(character.Id), Lineage = LineageOf(character, builds, quests.LogOf(character.Id)) };
        if (Challengers is { } challengers)
            sheet = sheet with { Health = challengers.HealthOf(character, builds) };
        sheet = PetHandler.WithPets(sheet, builds);
        return Spells is { } book ? sheet with { Spells = SpellDeck.Of(book, character.Breed, LevelOf(character), builds.All, PlayerQuestions.LineagesOf(quests.LogOf(character.Id))) } : sheet;
    }

    /// <summary>What the others see of a character that is not the one its player leads.</summary>
    public CharacterSheet LookOf(WakfuCharacter character, CharacterBuilds builds) => PetHandler.WithPets(SheetOf(character) with
    {
        WakfuGauge = GaugeOf(character.Id),
        Worn = builds.Seen, Outfit = OutfitOf(character), ShownLevel = ShownLevelOf(character, builds),
        Lineage = LineageOf(character, builds),
    }, builds);

    /// <summary>The dragons of a Bellaphone, for its player; the others only need the one it follows.</summary>
    internal static LineageSheet? LineageOf(WakfuCharacter character, CharacterBuilds? builds, QuestLog? log = null) => character.Breed != Data.Lineage.Breed ? null
        : new LineageSheet(log is null ? new Dictionary<int, int>() : Enumerable.Range(1, Dragons).ToDictionary(each => each, each => PlayerQuestions.LineageLevel(log, each)), builds?.Current.Mechanic ?? 0);

    private const int Dragons = 6;

    private static CharacterInformation InformationOf(CharacterSheet sheet, CharacterBuilds builds) =>
        new(sheet) { Builds = builds.Sheets, Aptitudes = builds.Aptitudes };

    /// <summary>Tells a player all about another of its characters, that comes to play beside the one it is with.</summary>
    public async Task ShowHeroAsync(WakfuConnection client, WakfuCharacter hero)
    {
        Belongings? belongings = items.Of(hero);
        CharacterBuilds builds = items.BuildsOf(hero, belongings);
        OpenBuilds(hero, builds, belongings);
        await items.SendOutfitsAsync(client, [hero]);
        CharacterSheet sheet = Complete(hero with { Place = client.Character!.Place }, belongings, builds) with { Quests = quests.SheetOf(hero.Id, LevelOf(hero)), Scores = ScoresOf(hero.Id) };
        client.FromGuild[hero.Id] = sheet.FromGuild;
        await client.SendAsync(new HeroInformation(InformationOf(sheet, builds)));
        await items.TellWorthAsync(client, hero.Id);
    }

    /// <summary>Takes out all that is of another character of a player.</summary>
    /// <returns>What makes the player be that one.</returns>
    public Action Becoming(WakfuConnection client, WakfuCharacter hero, GuildMark guild)
    {
        Belongings? belongings = items.Of(hero);
        CharacterBuilds builds = items.BuildsOf(hero, belongings);
        OutfitSheet outfit = OutfitOf(hero);
        QuestLog done = quests.LogOf(hero.Id);
        return () =>
        {
            (client.Character, client.Belongings, client.Builds, client.Quests, client.Outfit, client.Guild) = (hero, belongings, builds, done, outfit, guild);
            (client.Rides, client.Emote, client.Rests, client.Strength, client.TalksTo) = (false, null, false, 100, default);
            client.Walk = [];
            client.HeroQuests.Clear();
        };
    }

    /// <summary>Takes a character somewhere else at once: across its own world, or into another one.</summary>
    /// <param name="stasis">How hard it wants the dungeon it goes into.</param>
    /// <param name="competitive">Whether it wants it at its own level.</param>
    public async Task TravelAsync(WakfuConnection client, Place place, int stasis = Data.Stasis.Normal, bool competitive = false)
    {
        if (client.Character is not { } character)
            return;
        if (Keeps(client, place))
        {
            log($"character {character.Id} is kept in {character.Place} and does not go to {place}");
            await StaffCommands.SayAsync(client, Texts.InPrison(client.Language));
            return;
        }

        place = Copies.Into(client, character.Id, place, character.Place);
        bool sameWorld = character.Place.IsWith(place);
        await Leaving(client);
        if (!sameWorld)
        {
            client.DigSite = null;
            Note(client, character, place);
            Remember(client);
            await Parting(client);
            await population.LeaveAsync(client, stays: true);
            await client.SendAsync(new WorldLeft());
            await Coming(client, place);
        }

        client.Walk = [];
        // Much may have been said since it was asked for, and a fight may have paid it meanwhile: only its place is changed.
        long traveller = character.Id;
        if (client.Change(was => was.Id == traveller ? was with { Place = place } : null, characters.Keep) is not { } moved)
            return;
        character = moved;
        if (sameWorld && client.AwaitingWorldLoad)
            client.MovedMeanwhile = true;                // told now, all there is around would be told twice: it is once it has loaded
        else if (sameWorld)
        {
            var jump = new ActorTeleport(character.Id, place.X, place.Y, place.Altitude);
            await client.SendAsync(jump);
            await population.MoveAsync(client, jump);
            await scenery.JumpAsync(client);
            await Jumped(client);
        }
        else
        {
            DungeonRun? own = RunLeftIn(character.Id, place) ?? DungeonRun.Into(population.Monsters?.Dungeons?.Of(place.World), stasis, competitive);
            // Whoever comes after its party plays the dungeon as they have it.
            client.Run = own is not null && Copies.PartyOf(client).Where(each => each != client && each.Character?.Place.IsWith(place) == true)
                .Select(each => each.Run).FirstOrDefault(run => run?.Dungeon.Id == own.Dungeon.Id) is { } theirs
                ? theirs : own;
            if (client.Run is { Competitive: true } entered)
            {
                var party = Copies.PartyOf(client);
                client.Run = entered.Register(party.Select(member => member.Character?.Id ?? 0).Where(id => id != 0));
                if (client.Run.Unranked)
                    foreach (var member in party)
                        if (member.Character?.Place.IsWith(place) == true)
                            member.ChangeRun(run => run with { Unranked = true });
            }
            await LowerAsync(client);
            (client.AwaitingWorldLoad, client.MovedMeanwhile) = (true, false);
            await client.SendAsync(new EnterWorld((SheetOf(character) with { CameFrom = client.CameFrom }).ForItsPosition()) { Difficulty = client.Run?.Sheet ?? new(), Protectors = ProtectorsIn(character.Place.World) });
        }
    }

    private static int LevelOf(WakfuCharacter character) => Experience.LevelAt(character.Experience);

    /// <summary>The level of the build somebody plays with, where that is lower than its own.</summary>
    internal static int ShownLevelOf(WakfuCharacter character, CharacterBuilds? builds) =>
        builds?.Current.Level is int level && level > 0 && level < LevelOf(character) ? level : LevelOf(character);

    public static CharacterSheet SheetOf(WakfuCharacter character) =>
        new(character.Id, character.AccountId, character.Name, character.Breed, character.Appearance)
        {
            Experience = character.Experience,
            ShownLevel = LevelOf(character),
            Nation = character.Nation,
            World = character.Place.World,
            X = character.Place.X,
            Y = character.Place.Y,
            Altitude = character.Place.Altitude,
            Direction = character.Direction,
            Health = CharacterSheet.HealthAt(Experience.LevelAt(character.Experience)),
            Index = character.Order,
            IsNew = character.IsNew,
            Change = character.Change,
        };

    /// <summary>
    /// The language is the last thing the client says of every world it loads, so it is also the word that it is
    /// ready. The message made for that comes only from a character that already existed, not from one just made.
    /// </summary>
    private async Task LoadedAsync(WakfuConnection client, WireReader body)
    {
        client.Language = PlayerLanguage.Read(body).Code;
        // The shop also sends PlayerLanguage after each purchase. Only EnterWorld starts an arrival.
        if (!client.AwaitingWorldLoad || client.Character is not { } character)
            return;
        client.AwaitingWorldLoad = false;

        await client.SendAsync(new ActorSpawnPhase(true));
        if (client.MovedMeanwhile)
        {
            client.MovedMeanwhile = false;
            await client.SendAsync(new ActorTeleport(character.Id, character.Place.X, character.Place.Y, character.Place.Altitude));
        }

        await population.EnterAsync(client);
        foreach (Func<WakfuConnection, Task> arrive in Arrivals)
            await arrive(client);
        await client.SendAsync(new ActorSpawnPhase(false));
        log($"character {character.Id} has loaded world {character.Place.World}");
    }
}
