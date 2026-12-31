using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Jondo.Unity.Core;

/// <summary>
/// The letters names are written in, for every game and every kind of name: one alphabet from end to end, and what makes
/// two names the same (the case, in any alphabet) or alike (letters of one alphabet that are drawn like those of another).
/// </summary>
/// <remarks>
/// Names are found by <see cref="IsSame"/>, and a name is free when nobody has one that <see cref="IsAlike"/>. SQLite's
/// NOCASE and LOWER only know A to Z, so the queries ask these through functions of their connection: nothing is written
/// in the databases, which any other program goes on opening.
/// </remarks>
public static class NameLetters
{
    // Of Russian, Ukrainian and Belarusian, for a class of a regular expression.
    private const string Capitals = "А-ЯЁІЇЄҐЎ", Small = "а-яёіїєґў";

    /// <summary>
    /// Each letter and the Latin one drawn like it. Capitals and small letters have their own: В passes for a B, в for no b.
    /// Ё and Е are told apart by two dots that many never write: they pass for each other.
    /// </summary>
    private static readonly Dictionary<char, char> Lookalikes = (
        "АA ВB ЕE ЁE КK МM НH ОO РP СC ТT УY ХX ІI ЇÏ ЅS ЈJ ԚQ ԜW ҮY ӀI " +
        "аa еe ёe гr кk мm оo рp сc тt уy хx іi їï ѕs јj һh ԛq ԝw үy ӏl " +
        "ΑA ΒB ΕE ΖZ ΗH ΙI ΚK ΜM ΝN ΟO ΡP ΤT ΥY ΧX ιi κk νv οo ρp υu").Split(' ').ToDictionary(pair => pair[0], pair => pair[1]);

    private enum Alphabet { None, Latin, Cyrillic, Greek, Other }

    private static Alphabet AlphabetOf(char c) => !char.IsLetter(c) ? Alphabet.None : c switch
    {
        < '\u0250' or >= '\u1E00' and <= '\u1EFF' => Alphabet.Latin,
        >= '\u0370' and <= '\u03FF' or >= '\u1F00' and <= '\u1FFF' => Alphabet.Greek,
        >= '\u0400' and <= '\u052F' => Alphabet.Cyrillic,
        _ => Alphabet.Other,
    };

    /// <summary>Whether all its letters are of one alphabet. What is no letter belongs to all of them.</summary>
    public static bool IsOneAlphabet(string name) =>
        name.Select(AlphabetOf).Where(each => each != Alphabet.None).Distinct().Count() <= 1;

    /// <summary>A regular expression written for A-Z and a-z, which takes the same in Cyrillic too: all of it in one or in the other.</summary>
    public static string InEither(string latin) => $"(?:{latin}|{latin.Replace("A-Z", Capitals).Replace("a-z", Small)})";

    /// <summary>The name without its case.</summary>
    public static string Fold(string name) => name.Normalize(NormalizationForm.FormC).ToUpperInvariant();

    /// <summary>What a name looks like: in Latin letters where one is drawn the same, and without its case.</summary>
    public static string Look(string name) =>
        string.Concat(name.Normalize(NormalizationForm.FormKC).Select(c => Lookalikes.GetValueOrDefault(c, c))).ToUpperInvariant();

    /// <summary>A name made up of Latin syllables, as a Russian would write it.</summary>
    public static string InRussian(string madeUp) => string.Concat(madeUp.Select(c =>
    {
        int at = "abcdefghijklmnopqrstuvwxyz".IndexOf(char.ToLowerInvariant(c));
        if (at < 0) return c.ToString();
        string its = c is 'x' or 'X' ? "кс" : "абкдефгхижклмнопкрстуввкиз"[at].ToString();
        return char.IsUpper(c) ? char.ToUpperInvariant(its[0]) + its[1..] : its;
    }));

    /// <summary>The same name, in whatever case.</summary>
    public static bool IsSame(string one, string other) => Fold(one) == Fold(other);

    /// <summary>The same name or one that passes for it: whoever has one of them has taken both.</summary>
    public static bool IsAlike(string one, string other) => IsSame(one, other) || Look(one) == Look(other);
}
