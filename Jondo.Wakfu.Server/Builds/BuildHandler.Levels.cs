using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.Builds;

/// <summary>The builds that a character has by itself, one for each bracket of levels it has got to.</summary>
public sealed partial class BuildHandler
{
    /// <summary>The characters of an account.</summary>
    public Func<long, IReadOnlyList<WakfuCharacter>> CharactersOf { get; set; } = _ => [];

    /// <summary>Tells the client of somebody the levels of its account, for it goes by them to show the builds.</summary>
    public Func<WakfuConnection, Task> Unlocked { get; set; } = _ => Task.CompletedTask;

    /// <summary>
    /// Whether there are builds besides the first, and with them the competition of the dungeons, which lowers to one of them: it goes by the best of the
    /// account, as for its client, whose window of a dungeon has no box for the competition until then.
    /// </summary>
    public bool IsOpen(WakfuCharacter character) =>
        CharactersOf(character.AccountId).Append(character).Any(each => Experience.LevelAt(each.Experience) >= LevelBracket.From);

    /// <summary>Makes the builds that a character lacks of the brackets it has got to.</summary>
    /// <returns>Those it has made.</returns>
    public IReadOnlyList<Build> Open(WakfuCharacter character, CharacterBuilds builds, Belongings? belongings)
    {
        if (belongings is null || Spells is not { } spells || Abilities is not { } abilities || items.Book is null || !IsOpen(character))
            return [];
        int level = Experience.LevelAt(character.Experience);
        if (builds.Find(0) is { Points.Count: > 0 } real && builds.CopiesForTheFirstTime())
            foreach (Build even in builds.All.Where(build => build.IsFixed && IsSame(build.Points, Spread(abilities, build.Level))))
                builds.Save(even with { Points = abilities.Within(real.Points, even.Level) });
        Unlink(builds, belongings);
        List<Build> made = [];
        foreach (LevelBracket bracket in LevelBracket.All.Where(each => each.Level <= level && builds.All.All(build => !build.IsFixed || build.Level != each.Level)).ToList())
        {
            Build build = Copy(builds.Find(0)!, bracket, builds.NextIndex, belongings, character, spells, abilities);
            builds.Save(build);
            made.Add(build);
        }

        if (made.Count > 0)
            log($"character {character.Id} has the builds of levels {string.Join(", ", made.Select(build => build.Level))}");
        return made;
    }

    /// <summary>
    /// A build of a bracket begins as a copy of the one of the own level, without the spells, the points and the equipment
    /// that are too much for its level.
    /// </summary>
    private Build Copy(Build own, LevelBracket bracket, int index, Belongings belongings, WakfuCharacter character, SpellBook spells, AbilityBook abilities)
    {
        DeckSheet deck = SpellDeck.Of(spells, character.Breed, bracket.Level, own, LineagesOf(character));
        return new Build(index, "")                      // its client has a name for it
        {
            Level = bracket.Level, IsFixed = true, Icon = own.Icon,
            Worn = Fitting(own, belongings, bracket.Level),
            Active = own.Active is null ? null : deck.Active, Passive = own.Passive is null ? null : deck.Passive, Mechanic = own.Mechanic,
            Points = abilities.Within(own.Points, bracket.Level),
        };
    }

    private IReadOnlyDictionary<int, long> Fitting(Build own, Belongings belongings, int level) =>
        items.Wearable(belongings, own.Worn.Where(each => belongings.Find(each.Value) is not { } item || !LevelBracket.IsEmblem(item.Kind)).ToDictionary(), level);

    /// <summary>
    /// Up to v1.1.9 a build of a bracket whose equipment was too much for it, or that had none, wore the emblem of its level.
    /// The game has no such thing any more: those wear what a new one would. What a player has put on is left alone, for an
    /// emblem never went with other equipment.
    /// </summary>
    private void Unlink(CharacterBuilds builds, Belongings belongings)
    {
        List<Build> linked = [.. builds.All.Where(build => build.IsFixed && build.Worn.Values.Any(uid => belongings.Find(uid) is { } item && LevelBracket.IsEmblem(item.Kind)))];
        foreach (Build build in linked)
            builds.Save(build with { Worn = Fitting(builds.Find(0)!, belongings, build.Level) is var worn && worn.Keys.Any(position => !IsBesides(position))
                ? worn : build.Worn.Where(each => IsBesides(each.Key)).ToDictionary() });
        if (linked.Count > 0)
            foreach (OwnedItem emblem in belongings.Equipment.Where(item => LevelBracket.IsEmblem(item.Kind) && builds.All.All(build => !build.Worn.Values.Contains(item.Uid))).ToList())
                belongings.Forget(emblem.Uid);
    }

    private static bool IsSame(IReadOnlyDictionary<int, int> one, IReadOnlyDictionary<int, int> other) =>
        one.Count == other.Count && one.All(each => other.GetValueOrDefault(each.Key) == each.Value);

    /// <summary>
    /// All the points there are at a level, the same in each characteristic of a kind. Up to v1.1.0 these builds had them
    /// so: it only serves to know those that their player has never touched.
    /// </summary>
    internal static IReadOnlyDictionary<int, int> Spread(AbilityBook abilities, int level)
    {
        Dictionary<int, int> points = [];
        foreach (AbilityCategory category in abilities.Categories)
        {
            int left = category.PointsAt(level);
            while (left > 0 && category.Abilities.Where(id => abilities.Abilities.GetValueOrDefault(id) is { } ability
                && (ability.Max == 0 || points.GetValueOrDefault(id) < ability.Max)).Take(left).ToList() is { Count: > 0 } open)
                foreach (int id in open)
                {
                    points[id] = points.GetValueOrDefault(id) + 1;
                    left--;
                }
        }

        return points;
    }

    /// <summary>What an emblem does not stand for.</summary>
    private static bool IsBesides(int position) => (WornAt)position is WornAt.Pet or WornAt.Mount or WornAt.Costume;

    /// <summary>
    /// An emblem stands for the whole equipment, and so it goes with no other. Only the builds where a player put one have it.
    /// Those that nobody wears stay with the equipment: without them there the client goes on counting what they gave.
    /// </summary>
    private static Build WithEmblem(Belongings? belongings, Build build)
    {
        if (belongings is null)
            return build;
        List<OwnedItem> emblems = [.. build.Worn.Values.Select(belongings.Find).OfType<OwnedItem>().Where(item => LevelBracket.IsEmblem(item.Kind))];
        Dictionary<int, long> worn = build.Worn.Where(each => emblems.All(emblem => emblem.Uid != each.Value)).ToDictionary();
        if (worn.Keys.All(IsBesides) && emblems.FirstOrDefault() is { } emblem)
            worn[(int)WornAt.Accessory] = emblem.Uid;
        return build with { Worn = worn };
    }

    /// <summary>Somebody has learned something: the builds of the brackets it has got to are told.</summary>
    public async Task RiseAsync(WakfuConnection client, WakfuCharacter character)
    {
        if (client.IsSimulated || Of(client, character.Id) is not { } owner || Open(character, owner.Builds, owner.Belongings) is not { Count: > 0 } made)
            return;
        await Unlocked(client);
        await client.SendAsync(ItemHandler.EquipmentOf(character.Id, owner.Belongings));
        foreach (Build build in made)
            await client.SendAsync(new LevelBuildOpened(character.Id, build.Sheet, build.Equipment, SpellDeck.Of(Spells!, character.Breed, build.Level, build, LineagesOf(character)), build.Aptitudes));
    }

    /// <summary>
    /// Whoever is above the level of the dungeon it goes into for the competition plays the build of its bracket, unless the
    /// one it has is already for it. It hears of it before the dungeon: once inside, its client changes to no other level.
    /// </summary>
    public async Task LowerAsync(WakfuConnection client)
    {
        if (client.Run is not { Competitive: true } run)
            return;
        foreach (Owner owner in OwnersOf(client))
        {
            int level = Experience.LevelAt(owner.Character.Experience), most = run.LevelOf(level);
            // Whoever was cut off in another dungeon has its level still: it may be lower than that of this one.
            bool back = owner.Builds.IsLowered && owner.Builds.Current.LevelAt(level) != most && owner.Builds.Rise();
            if (owner.Builds.Current.LevelAt(level) > most && owner.Builds.All.FirstOrDefault(build => build.IsFixed && build.Level == most) is { } its && owner.Builds.Lower(its) || back)
                await PlayAsync(client, owner);
        }
    }

    /// <summary>Whoever is out of such a dungeon plays again what it had before.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Run is { Competitive: true } || items.IsBusy(client))
            return;
        foreach (Owner owner in OwnersOf(client).Where(each => each.Builds.Rise()))
            await PlayAsync(client, owner);
    }

    private List<Owner> OwnersOf(WakfuConnection client) => client is not { IsSimulated: false, Character: { } own } ? []
        : [.. HeroesOf(client).Prepend(own).ToList().Select(each => Of(client, each.Id)).OfType<Owner>()];
}
