using System.Text.RegularExpressions;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The names of the characters. Each is written in one alphabet from end to end, Latin or Russian (the Russian client
/// takes any letter and leaves the rule to the server), so no name passes for another by a letter of the other one.
/// </summary>
internal static partial class Dofus2Names
{
    private static readonly string[] Syllables =
        ["ka", "ro", "mi", "lu", "ta", "ze", "no", "vi", "sa", "pe", "dra", "gon", "bel", "tor", "fi", "ra"];

    private static readonly string[] RussianSyllables =
        ["ка", "ро", "ми", "лу", "та", "зе", "но", "ви", "са", "пе", "дра", "гон", "бел", "тор", "фи", "ра"];

    [GeneratedRegex("^(?:[A-Z][a-z]{2,19}(-[A-Z]?[a-z]{2,19})?|[А-ЯЁ][а-яё]{2,19}(-[А-ЯЁ]?[а-яё]{2,19})?)\\z")]
    private static partial Regex Shape();

    public static bool IsName(string name) => Shape().IsMatch(name);

    /// <summary>A name for the dice of the creation window, in the letters of the client's language.</summary>
    public static string Suggest(string language)
    {
        var from = language == "ru" ? RussianSyllables : Syllables;
        return Capital(string.Concat(Enumerable.Range(0, Random.Shared.Next(2, 4)).Select(_ => from[Random.Shared.Next(from.Length)])));
    }

    /// <summary>The two ways <see cref="IsName"/> lets the same name be written, whatever the case it was typed in.</summary>
    public static (string Plain, string Capital) Spellings(string typed)
    {
        string plain = Capital(typed.ToLowerInvariant());
        int dash = plain.IndexOf('-') + 1;
        return (plain, dash > 0 ? plain[..dash] + Capital(plain[dash..]) : plain);
    }

    private static string Capital(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}
