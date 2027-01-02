using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Companions;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Makes ready for a fight those who come to it from the world, out of the client's tables.</summary>
public sealed class Challengers(
    SpellBook book, FightSpells spells, IReadOnlyDictionary<int, Breed> breeds, ItemEffects items, AbilityBook abilities, IReadOnlyDictionary<int, Monster> monsters)
{
    private readonly Lazy<RiftArtifact[]> _artifacts = new(() => RiftArtifact.Read(book, spells));
    internal IReadOnlyList<RiftArtifact> Artifacts => _artifacts.Value;

    /// <summary>The Gobgob of a character, if its breed has one.</summary>
    public Func<WakfuCharacter, Gobgobs.Gobgob?> GobgobOf { get; set; } = _ => null;

    /// <summary>The dragons a Bellaphone can follow, and how far one has gone with each.</summary>
    public IReadOnlyList<Lineage> Lineages { get; init; } = [];
    public Func<long, int, int> LineageLevelOf { get; set; } = (_, _) => 0;

    /// <summary>What a character that is not the one played has eaten or drunk, with its levels.</summary>
    public Func<long, IReadOnlyList<(int State, int Level)>> LastingOf { get; set; } = _ => [];

    /// <summary>The states one of a player's side brings to a fight: those of where they are are of them all, and what each has taken of itself alone.</summary>
    /// <param name="who">Which of its characters; 0 is a companion, that takes nothing.</param>
    private IEnumerable<FightSpell> StatesOf(WakfuConnection client, long who) =>
        [.. HelpOf(client) is var (state, level) ? [spells.Being(state, level)] : Array.Empty<FightSpell>(), .. OwnStatesOf(client, who)];

    /// <summary>What the event of the territory it is in gives to its side.</summary>
    internal Func<WakfuConnection, (int State, int Level)?> HelpOf { get; set; } = _ => null;

    private IEnumerable<FightSpell> OwnStatesOf(WakfuConnection client, long who) => who != 0 && client.Character?.Id == who
        ? client.States.Values.Select(state => spells.Being(state.Id, state.Level))
        : [.. client.States.Values.Where(state => !state.Personal).Select(state => spells.Being(state.Id, state.Level)), .. (who == 0 ? [] : LastingOf(who)).Select(state => spells.Being(state.State, state.Level))];

    /// <summary>The same of one character.</summary>
    internal Func<int, int> LineagesOf(long character) => lineage => LineageLevelOf(character, lineage);

    /// <summary>What a Bellaphone is by the dragon it follows; nothing for the other breeds.</summary>
    private IEnumerable<FightSpell> LineageOf(WakfuCharacter character, int chosen) =>
        character.Breed == Lineage.Breed && (Lineages.FirstOrDefault(each => each.Id == chosen) ?? Lineages.FirstOrDefault(each => each.IsFirst)) is { } lineage
            ? [spells.Being(lineage.StateAt(LineageLevelOf(character.Id, lineage.Id)), 1)] : [];

    /// <summary>The bonuses of the gauge that every side has.</summary>
    public IReadOnlyList<int> SpeedBonuses { get; init; } = [];

    /// <summary>What Donalangelo teaches for the fight in the nest: the state his adepts have.</summary>
    internal FightSpell NestLesson => spells.Being(3134, 1);

    /// <summary>What goes along the edge of the fights in a room of a dungeon, or in the open; null in the rest.</summary>
    internal FightSpell? BorderOf(MonsterGroup group, int outdoor = 0) => outdoor != 0 ? spells.Ground(outdoor) : group.Area.Border == 0 ? null : spells.Ground(group.Area.Border);

    /// <summary>What goes along the edge of a ground that is told cell by cell; null where it is not.</summary>
    internal FightSpell? EdgeOf(World.Placement? placement) => placement is { EdgeArea: > 0 } ? spells.Ground(placement.EdgeArea) : null;

    /// <summary>What lies on the ground of a room from the first turn on; nothing in nearly all.</summary>
    internal IReadOnlyList<(FightSpell Area, int X, int Y)> LaidIn(MonsterGroup group) =>
        [.. group.Area.Laid.Select(thing => (Area: spells.Ground(thing.Area)!, thing.X, thing.Y)).Where(thing => thing.Area is not null)];

    public FightSpell? SpeedBonus(int effect, int level) => spells.Bonus(effect, level);

    /// <summary>The Multimen, the knights, those of the stories and the others: all the families the client keeps under that of its companions.</summary>
    private static readonly HashSet<int> _companionFamilies = [594, 600, 741, 744];

    public static Challengers From(string clientFolder, ItemEffects? items = null, AbilityBook? abilities = null, IReadOnlyDictionary<int, string>? sides = null)
    {
        var book = new SpellBook(clientFolder);
        IReadOnlyDictionary<int, Monster> monsters = Monster.All(clientFolder);
        return new(book, new FightSpells(book, monsters) { Sides = sides ?? new Dictionary<int, string>() }, Breed.All(clientFolder),
            items ?? new ItemEffects(new ItemBook(clientFolder), book), abilities ?? new AbilityBook(clientFolder), monsters) { SpeedBonuses = Data.SpeedBonus.ForAll(clientFolder), Lineages = Lineage.All(clientFolder), Challenges = FightChallenges.From(clientFolder, new FightSpells(book, monsters)) };
    }

    /// <summary>The extra objectives a fight may have.</summary>
    internal FightChallenges? Challenges { get; init; }

    /// <param name="run">The dungeon the fight is in, which makes them harder or easier.</param>
    public IReadOnlyList<Challenger> Of(MonsterGroup group, DungeonRun? run = null) =>
    [
        .. group.Monsters.Select(Of).Select(each => Raised(each, group.Guests)).Select(each => group.Health > 0 ? each with { Health = group.Health } : each)
            .Select(each => group.Rules.Count == 0 || each.Breed != group.Area.Boss ? each : each with { Passives = [.. group.Rules.Select(rule => spells.Being(rule.State, rule.Level)), .. each.Passives] })
            .Select(each => group.Steles is not { Awake: > 0 } steles || each.Breed != group.Area.Boss ? each : each with { Passives = [.. each.Passives, .. steles.States.Select(state => spells.Being(state, 1))] }).Select(each => run is null ? each : each with
        {
            Passives =
            [
                spells.Being(Stasis.StateOf(run.Dungeon.StasisProfile), Stasis.Clamp(run.Level)), .. each.Passives,
                .. each.Breed == group.Area.Boss && run.Stele is { } stele ? stele.Trials.Select(trial => spells.Being(trial.State, 1)) : [],
            ],
        }).Select(Hardened),
    ];

    /// <summary>Whoever a stone has brought is in its own state at the level of the stone, as the scenes of the client put it: they take off the one it has and put the other on.</summary>
    private Challenger Raised(Challenger monster, IReadOnlyList<Guest> guests) => guests.FirstOrDefault(guest => guest.Kind == monster.Breed) is { State: not 0, Level: > 1 } guest
        ? monster with { Passives = [.. monster.Passives.Where(passive => passive.Id != -guest.State), spells.Being(guest.State, guest.Level)] } : monster;

    /// <summary>How strong the operator of the server wants the monsters: so many times their health and their blows.</summary>
    public Func<int> TimesStronger { get; set; } = () => 1;

    private Challenger Hardened(Challenger monster) =>
        TimesStronger() is > 1 and var times ? monster with { Health = (int)Math.Min(int.MaxValue, (long)monster.Health * times), Strength = monster.Strength * times } : monster;

    internal static int NaturalBonus(int effectiveLevel) => effectiveLevel < 80 ? 10 : effectiveLevel < 120 ? 20 : 30;

    public Monster? KindOf(int kind) => monsters.GetValueOrDefault(kind);

    /// <summary>What puts a state on whoever has it.</summary>
    internal FightSpell BeingIn(int state, int level) => spells.Being(state, level);

    /// <summary>
    /// Those who come in a wave of a rift: always as many. How much stronger each wave is than the one before is in the state of the client for
    /// it, which its sheet shows: health, blows, resistance, range and all. Ours: they are at least of the level of the players, and the waves
    /// begin by the first; in the game a party above the level of the rift begins by a later one instead.
    /// </summary>
    /// <param name="next">Gives out numbers for them.</param>
    public IReadOnlyList<Challenger> Wave(Rift rift, int wave, int players, int level, Place place, Func<long> next)
    {
        Monster[] all = [.. rift.Monsters.Select(KindOf).OfType<Monster>()];
        int many = rift.Ultimate ? 2 : 4;
        return
        [
            .. Enumerable.Range(0, all.Length == 0 ? 0 : many).Select(_ => spells.Of(all[Random.Shared.Next(all.Length)], Math.Max(level, rift.Level), next(), place)).Select(each => each with
            {
                FromWave = true,
                Passives = [.. each.Passives, spells.Being(Rift.WaveState, wave)],
            }).Select(Hardened),
        ];
    }

    public Challenger Of(WorldMonster monster) => spells.Of(monster.Kind, monster.Level, monster.Id, monster.Place);

    public bool IsCompanion(int kind) => monsters.GetValueOrDefault(kind) is { } known && _companionFamilies.Contains(known.Family);

    /// <summary>A companion beside the player who plays it, with what it wears.</summary>
    public Challenger? Of(Companion companion, WakfuConnection client, IReadOnlyList<OwnedItem> worn)
    {
        if (client.Character is not { } character || monsters.GetValueOrDefault(companion.Kind) is not { } kind)
            return null;
        int level = companion.LevelWith(character.Experience);
        var more = new Bonuses();
        items.AddTo(more, worn);
        Challenger bare = spells.Of(kind, level, companion.FighterId, character.Place);
        return bare with
        {
            Kind = ActorKind.Companion, Companion = companion.Uid,
            Name = companion.Name,
            Health = Math.Max(1, WithShare(bare.Health + more[FighterStat.Health], more.MoreHealth)),
            ActionPoints = bare.ActionPoints + more[FighterStat.ActionPoints],
            MovementPoints = bare.MovementPoints + more[FighterStat.MovementPoints],
            WakfuPoints = bare.WakfuPoints + more[FighterStat.WakfuPoints],
            Initiative = bare.Initiative + more[FighterStat.Initiative],
            Stat = stat => bare.Stat(stat) + more[stat],
            Passives = [.. bare.Passives, .. more.Passives.Select(spells.With), .. StatesOf(client, 0)],
            Weapons = WeaponsOf(worn), WeaponTypes = items.WeaponTypes(worn),
            Strength = client.Strength,
            Client = client,
        };
    }

    private IReadOnlyList<FightSpell> WeaponsOf(IEnumerable<OwnedItem> worn) =>
    [
        .. worn.Select(each => (each.Uid, Kind: items.KindOf(each))).Where(each => each.Kind is { ActionPoints: > 0 } or { WakfuPoints: > 0 })
            .Select(each => spells.Of(each.Uid, each.Kind!, items.UsesOf(each.Kind!))),
        .. items.KindOf(new OwnedItem(BareHands, 0, Fist)) is { } fist ? [spells.Of(BareHands, fist, items.UsesOf(fist))] : Array.Empty<FightSpell>(),
    ];

    /// <summary>What everybody has: its client asks for it by that number when it wears no weapon.</summary>
    private const int Fist = 2145;
    private const long BareHands = -1;

    /// <summary>All the health of a character, with what its build adds.</summary>
    public int HealthOf(WakfuCharacter character, CharacterBuilds? builds)
    {
        int level = Experience.LevelAt(character.Experience);
        level = builds?.Current.LevelAt(level) ?? level;
        Bonuses more = builds?.Bonuses(items, abilities, book, level) ?? new Bonuses();
        return HealthAt(breeds[character.Breed], level, more);
    }

    private static int HealthAt(Breed breed, int level, Bonuses more) =>
        Math.Max(1, WithShare(breed.At(FighterStat.Health, level) + more[FighterStat.Health], more.MoreHealth));

    /// <summary>The share is cut, not rounded, as the client does (fju.aYl): or the heart shows one more in a fight than outside it.</summary>
    private static int WithShare(int health, int share) => Blow.TruncatedPercent(health, share, health);

    /// <param name="builds">What it is played with; without them, only what every one of its breed has.</param>
    public Challenger Playing(WakfuCharacter character, WakfuConnection client, Puzzle game) =>
        game.IsCitron && spells.Bonus(92064, 1) is { } citron ? Of(character, client) with
        {
            Spells = [], Weapons = [], Initiative = 1000, ActionPoints = 6, MovementPoints = 3, Health = 1,
            Passives = [citron]
        } :
        game.IsCastuc ? Of(character, client) with
        {
            Spells = [], Weapons = [], Initiative = 0, ActionPoints = game.CastucLevel == 8 ? 12 : 6, MovementPoints = 3,
            Passives = [spells.Being(2614, game.CastucLevel)]
        } :
        game.IsDance && spells.Bonus(94724, 1) is { } deck ? Of(character, client) with
        {
            Spells = [], Weapons = [], Initiative = 1000, ActionPoints = 4, MovementPoints = 10, Health = 300,
            Passives = [deck, .. Fight.DanceSequence(Random.Shared).Select((state, index) => spells.Being(state, index + 1))]
        } :
        Of(character, client) with { Spells = [], Passives = [.. game.States.Select(state => spells.Being(state[0], state[1]))] };

    /// <summary>Somebody that is in some states of the client as well, each with its level.</summary>
    public Challenger With(Challenger who, IReadOnlyList<IReadOnlyList<int>> states) =>
        states.Count == 0 ? who : who with { Passives = [.. who.Passives, .. states.Select(state => spells.Being(state[0], state[1]))] };

    /// <summary>A player's own in a fight of a story: the states it comes in, and what it is lent to win with.</summary>
    public Challenger Sent(Challenger who, Ordeal ordeal) => With(who, ordeal.OwnStates ?? []) is var ready && ordeal.Lends is { Count: > 0 } lent
        ? ready with { Passives = [.. ready.Passives, .. lent.Select(spells.Lending)] } : ready;

    public Challenger Of(WakfuCharacter character, WakfuConnection client, CharacterBuilds? builds = null)
    {
        Breed breed = breeds[character.Breed];
        int ownLevel = Experience.LevelAt(character.Experience);
        int most = client?.Run?.LevelOf(ownLevel) ?? ownLevel;
        DeckSheet deck = SpellDeck.Of(book, character.Breed, most, builds?.Current ?? new Build(0, character.Name), LineagesOf(character.Id));
        int level = builds?.Current.LevelAt(most) ?? most;
        Bonuses more = builds?.Bonuses(items, abilities, book, level) ?? new Bonuses();
        int Has(FighterStat stat) => breed.At(stat, level) + more[stat]
            + (stat is FighterStat.Prospecting or FighterStat.Wisdom ? NaturalBonus(level) : 0);
        return new Challenger(character.Id, ActorKind.Player, character.Breed, level, character.Place)
        {
            Name = character.Name,
            IsLowered = level < ownLevel,
            Female = character.Sex == 1,
            Appearance = character.Appearance,
            Health = HealthAt(breed, level, more),
            ActionPoints = Has(FighterStat.ActionPoints),
            MovementPoints = Has(FighterStat.MovementPoints),
            WakfuPoints = Has(FighterStat.WakfuPoints),
            Initiative = Has(FighterStat.Initiative),
            Stat = Has,
            Spells = spells.Of(deck.Active, level),
            Passives = [.. breed.States.Select(each => spells.Being(each.State, each.Level)), .. LineageOf(character, deck.Mechanic), .. spells.Of(deck.Passive, level), .. more.Passives.Select(spells.With), .. client is null ? [] : StatesOf(client, character.Id)],
            Weapons = WeaponsOf(builds?.EquipmentAt(items, level) ?? []), WeaponTypes = items.WeaponTypes(builds?.EquipmentAt(items, level) ?? []),
            Gobgob = GobgobOf(character),
            Strength = client?.Strength ?? 100,
            Client = client,
        };
    }
}
