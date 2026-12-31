namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// A boss that nobody has to beat: it stays at one health (its own state in the client does that) and goes on playing, and all that is done to it in so many
/// rounds is the score. What it leaves goes by that score, by the client's table of monsters.
/// </summary>
/// <param name="Highest">The last level of the bracket of its dungeon.</param>
/// <param name="Rounds">Those the players have to be standing for; whoever is there afterwards has won.</param>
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

    private const int Ogrest = 131, NeoOgrest = 219, Rushu = 181, Nox = 203;

    /// <summary>
    /// Twenty rounds: the six phases of Ogrest are of three and the last of two, and Rushu does away with everybody as he begins the twenty-first. Nox does as
    /// he ends the eleventh, or later with <see cref="Longer"/>.
    /// </summary>
    private static readonly Dictionary<int, Contest> _all = new Contest[]
    {
        new(Ogrest, 4378, 200, 20, 2305, 19045, 19127) { Hides = 19047, Counts = 19041 },
        new(NeoOgrest, 5806, 200, 20, 2692, 23828, 23843) { Hides = 23826, Counts = 23829 },
        new(Rushu, 5306, 230, 20, 2479, 21685, 21699) { Scatters = 324327 },
        new(Nox, 5664, 245, 10, 2666, 23509, 23512),
    }.ToDictionary(each => each.Dungeon);

    internal static Contest? Of(int dungeon) => _all.GetValueOrDefault(dungeon);

    /// <summary>The state of Nox whose level is so many rounds more.</summary>
    internal const int Longer = 8988;

    internal int RoundsWith(Fighter boss) => Rounds + (Dungeon == Nox ? LevelOf(boss, Longer) : 0);

    /// <summary>How many brackets of fifteen levels over that of its dungeon somebody is.</summary>
    internal int Over(int level) => Math.Clamp((level - Highest + 14) / 15, 0, 3);

    private const int DamageBonus = 7009, LootBonus = 7010, EachBracket = 20;

    /// <summary>
    /// What the scenes of the game's server put on it and on those against it, by the effects that the client keeps of them (its rows of SCENARIO_ACTION): Ogrest
    /// gets one of his six phases as the next one, or he would go straight to the last and do away with everybody in the second round; Nox, a level of the
    /// state of his rounds for each step of his stele. He and Rushu get as well a "damage bonus", of a hundredth for each level, and the players as many levels of
    /// a "loot bonus", of half as much. For how many levels the client does not say: twenty for each bracket over that of the dungeon is by a player, of Ogrest.
    /// </summary>
    /// <param name="highest">The level of the highest of those who fight.</param>
    /// <param name="steps">Those of the stele that have been reached.</param>
    internal IEnumerable<(bool OnBoss, int State, int Level)> Opening(int highest, int steps, Random lots)
    {
        if (Dungeon is Ogrest or NeoOgrest)
            yield return (true, _phases[lots.Next(_phases.Length)], 1);
        if (Dungeon == Nox && steps > 0)
            yield return (true, Longer, Math.Min(10, steps));
        if (Dungeon != Nox && Over(highest) * EachBracket is > 0 and var more)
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
