using Jondo.Unity.Core;

namespace Jondo.Wakfu.Server.Characters;

/// <summary>The rules of a character name, as the creation screen tells them, and names made up by them.</summary>
public static class CharacterNames
{
    private const int Shortest = 5;
    private const int Longest = 30;

    private static readonly string[] Starts = ["Ba", "Bel", "Dor", "Fen", "Gal", "Hel", "Jor", "Kal", "Lu", "Mar", "Nor", "Ol", "Per", "Ra", "Sel", "Tor", "Ul", "Ver", "Yo", "Zan"];
    private static readonly string[] Middles = ["ba", "da", "do", "gu", "la", "li", "lo", "ma", "mi", "na", "ra", "ri", "ro", "sa", "ta", "ve"];
    private static readonly string[] Ends = ["dan", "del", "kor", "lin", "mir", "nar", "nel", "ran", "rin", "ris", "ron", "tas", "tor", "vel", "vin", "zar"];

    public static bool IsValid(string name)
    {
        if (name.Length is < Shortest or > Longest || !char.IsLetter(name[0]) || !char.IsLetter(name[^1]) || !NameLetters.IsOneAlphabet(name))
            return false;
        for (int at = 1; at < name.Length; at++)
            if (!char.IsLetter(name[at]) && (name[at] is not (' ' or '-' or '\'') || !char.IsLetter(name[at - 1])))
                return false;
        return true;
    }

    /// <param name="language">That of the client it is for: a Russian one gets it in its own letters.</param>
    public static string MakeUp(Random random, string language) => MakeUp(random) is var name && language == "ru" ? NameLetters.InRussian(name) : name;

    public static string MakeUp(Random random) =>
        Starts[random.Next(Starts.Length)] + Middles[random.Next(Middles.Length)] + Ends[random.Next(Ends.Length)];
}
