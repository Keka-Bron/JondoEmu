namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// A boss that nobody has to beat: it stays at one health (its own state in the client does that) and goes on playing, and all that is done to it in so many
/// rounds is the score. What it leaves goes by that score, by the client's table of monsters.
/// </summary>
/// <param name="Highest">The last level of the bracket of its dungeon.</param>
/// <param name="Rounds">The last one: whoever is there afterwards has won, unless the boss ends it before by himself, as he does with a <see cref="Reached"/>.</param>
/// <param name="Scene">The scene of its room in the client, which shows the score.</param>
/// <param name="Shows">The moment of it that shows how the fight goes, and the one that puts the score on the sheet of the fight.</param>
internal sealed record Contest(int Dungeon, int Boss, int Highest, int Rounds, int Scene, int Shows, int Ends)
{
    /// <summary>The one that takes down what the first one shows; 0 where the last one does it.</summary>
    public int Hides { get; init; }

    /// <summary>The one that only changes the numbers, and does not open again what the player has closed; 0 where there is none, and the first one is told.</summary>
    public int Counts { get; init; }

    /// <summary>
    /// What the scene of the game's server has the boss do as the fight begins, by the effect that the client keeps of it: Rushu's changes each of the marks on
    /// the ground (area 1675, laid by <c>dungeons.json</c>) for one of the sixteen vestiges, by lot and never two of a kind. He takes four of them as it
    /// begins and four more every five rounds, with a spell for each, and with none of them at hand he does away with everybody.
    /// </summary>
    public int Scatters { get; init; }

    /// <summary>
    /// The state "score reached" of the boss, that the scene of the game's server puts on him, and he says then that it cannot be. In his last round he does away
    /// with the players, or falls himself if he is in it: that is how the fight is won. 0 where to be standing is enough.
    /// </summary>
    public int Reached { get; init; }

    /// <summary>
    /// The score it takes: of Rushu, the first step of what he leaves in the client's table. Of Nox the client only says that "each level of difficulty makes the
    /// fight one turn longer as well as increasing the minimum score needed to defeat" him (its text 156.459): the two figures are by a player.
    /// </summary>
    public long Needed { get; init; }

    /// <summary>How much more for each step of his stele.</summary>
    public long NeededByStep { get; init; }

    /// <summary>The state that makes the players find more as the score grows.</summary>
    public int Finds { get; init; } = LootBonus;

    /// <summary>Whether he hits harder as well. Nox does not: the client has it for him too, turned off.</summary>
    public bool Hardens { get; init; } = true;

    /// <summary>The scene of the victory, and the moment that the client asks for when it is over, which puts the score on the sheet; 0 where there is none.</summary>
    public int Victory { get; init; }
    public int AfterVictory { get; init; }

    /// <summary>Where the scene of the victory leaves its player.</summary>
    public (int X, int Y, short Altitude) LeftAt { get; init; }

    private const int Ogrest = 131, NeoOgrest = 219, Rushu = 181, Nox = 203;

    /// <summary>
    /// The six phases of Ogrest are of three rounds and the last of two. Rushu ends it as he begins the twenty-first, and Nox as he ends the eleventh, or later
    /// with <see cref="Longer"/>.
    /// </summary>
    private static readonly Dictionary<int, Contest> _all = new Contest[]
    {
        new(Ogrest, 4378, 200, 20, 2305, 19045, 19127) { Hides = 19047, Counts = 19041 },
        new(NeoOgrest, 5806, 200, 20, 2692, 23828, 23843) { Hides = 23826, Counts = 23829 },
        new(Rushu, 5306, 230, 21, 2479, 21685, 21699) { Scatters = 324327, Reached = 7110, Needed = 3_000_000, Victory = 21700, AfterVictory = 21698, LeftAt = (-40, 7, -4) },
        new(Nox, 5664, 245, 11, 2666, 23509, 23512)
        {
            Reached = 9031, Needed = 3_000_000, NeededByStep = 500_000, Finds = 9030, Hardens = false, Victory = 23513, AfterVictory = 23514, LeftAt = (1, -12, 0),
        },
    }.ToDictionary(each => each.Dungeon);

    internal static Contest? Of(int dungeon) => _all.GetValueOrDefault(dungeon);

    /// <summary>The state of Nox whose level is so many rounds more.</summary>
    internal const int Longer = 8988;

    internal int RoundsWith(Fighter boss) => Rounds + (Dungeon == Nox ? LevelOf(boss, Longer) : 0);

    /// <summary>How many brackets of fifteen levels over that of its dungeon somebody is.</summary>
    internal int Over(int level) => Math.Clamp((level - Highest + 14) / 15, 0, 3);

    internal long Least(int steps) => Needed + NeededByStep * Math.Clamp(steps, 0, MostSteps);

    private const int DamageBonus = 7009, LootBonus = 7010, EachBracket = 20, MostSteps = 10;

    /// <summary>
    /// What he is made stronger by when somebody is over the level of his dungeon, in hundredths of all that he does, apart from his "damage inflicted": of Rushu,
    /// by a player.
    /// </summary>
    internal int StrengthAgainst(int highest) => Dungeon == Rushu && Over(highest) > 0 ? 120 : 100;

    /// <summary>
    /// For every so much of score the boss gets a level more of a state of the client, a hundredth of damage inflicted, and the players one of another, half a
    /// hundredth of what they find. The client keeps the effects of its scenes that do it, for one, two, three and four levels at once, and not for how much it is:
    /// that is by a player, and the client says the same figure of Cire Momore.
    /// </summary>
    internal const int Step = 50_000;

    internal IEnumerable<(bool OnBoss, int State)> Growing => Hardens ? [(true, DamageBonus), (false, Finds)] : [(false, Finds)];

    /// <summary>
    /// What the scenes of the game's server put on it and on those against it, by the effects that the client keeps of them (its rows of SCENARIO_ACTION): Ogrest
    /// gets one of his six phases as the next one, or he would go straight to the last and do away with everybody in the second round; Nox, a level of the
    /// state of his rounds for each step of his stele. Ogrest gets as well twenty levels of his "damage bonus" for each bracket over that of his dungeon, and the
    /// players of their "loot bonus": that is by a player.
    /// </summary>
    /// <param name="highest">The level of the highest of those who fight.</param>
    /// <param name="steps">Those of the stele that have been reached.</param>
    internal IEnumerable<(bool OnBoss, int State, int Level)> Opening(int highest, int steps, Random lots)
    {
        if (Dungeon is Ogrest or NeoOgrest)
            yield return (true, _phases[lots.Next(_phases.Length)], 1);
        if (Dungeon == Nox && steps > 0)
            yield return (true, Longer, Math.Min(MostSteps, steps));
        if (Dungeon is Ogrest or NeoOgrest && Over(highest) * EachBracket is > 0 and var more)
        {
            yield return (true, DamageBonus, more);
            yield return (false, LootBonus, more);
        }
    }

    private static int LevelOf(Fighter who, int state) => who.InState(state)?.Level ?? 0;

    private static readonly int[] _phases = [5003, 5004, 5005, 5006, 5007, 5008];
    private static readonly int[] _vestiges = [6998, .. Enumerable.Range(7011, 15)];
    private static readonly int[] _weapons = [8990, 8991, 8992, 8993], _weaponLevels = [8981, 8982, 8983, 8984];
    private const int PhaseLeft = 5002, Cube = 8974, Charge = 8970, Change = 8995, Judging = 8978, Closing = 8979;

    /// <summary>How the fight goes, as the scene of the client wants to be told: the score, and what the boss is about.</summary>
    internal IReadOnlyList<long> Told(Fighter boss, IReadOnlyList<Fighter> all, long score, int round)
    {
        IEnumerable<long> Levels(IEnumerable<int> states) => states.Select(state => (long)LevelOf(boss, state));
        if (Dungeon == Rushu)
            return [boss.Id, score, .. Levels(_vestiges)];
        if (Dungeon != Nox)
            return [boss.Id, score, LevelOf(boss, PhaseLeft), .. Levels(_phases)];
        Fighter? cube = all.FirstOrDefault(each => each.Present && each.InState(Cube) is not null);
        int phase = boss.InState(Closing) is not null ? 3 : boss.InState(Judging) is not null ? 2 : 1;
        return [Math.Max(0, RoundsWith(boss) - round + 1), score, phase, .. Levels(_weapons), .. Levels(_weaponLevels),
            cube is null ? 0 : LevelOf(cube, Charge), cube?.InState(Change) is { } change ? change.Level - 6 : 0];
    }
}
