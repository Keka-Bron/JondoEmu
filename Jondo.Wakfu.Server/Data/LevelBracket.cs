namespace Jondo.Wakfu.Server.Data;

/// <summary>
/// The levels a build can be played at besides the character's own, as the client has them. A dungeon belongs to the
/// first that is not below it.
/// </summary>
/// <param name="Emblem">The item that is worth as much as average equipment of that level.</param>
public sealed record LevelBracket(int Level, int Emblem)
{
    public static readonly IReadOnlyList<LevelBracket> All =
    [
        new(20, 20696), new(35, 20697), new(50, 20698), new(65, 20699), new(80, 20700), new(95, 20701), new(110, 20702), new(125, 20703),
        new(140, 20704), new(155, 20705), new(170, 20706), new(185, 20707), new(200, 22126), new(215, 29391), new(230, 32312),
    ];

    /// <summary>The best level of an account from which there are builds of other levels and more than one of each.</summary>
    public const int From = 50;

    /// <summary>
    /// The level that a client is told of a character. It hides the builds up to that one included, against its own words
    /// («from level 50 on»), and so somebody who is just there is told as one more.
    /// </summary>
    public static int Told(int level) => level == From ? From + 1 : level;

    private static readonly HashSet<int> Emblems = [.. All.Select(each => each.Emblem)];

    public static LevelBracket? Of(int level) => All.FirstOrDefault(each => each.Level == level);

    public static LevelBracket? Holding(int level) => All.FirstOrDefault(each => each.Level >= level);

    public static bool IsEmblem(int item) => Emblems.Contains(item);
}
