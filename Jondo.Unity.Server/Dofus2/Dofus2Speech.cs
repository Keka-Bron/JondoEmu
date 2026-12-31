namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The "changes the words" effect (146): what its wearer says comes out in another tongue. Each one is spoken in the
/// description of its own items; the tongues no description shows are left as they are said.
/// </summary>
internal static class Dofus2Speech
{
    private const int ChangeWords = 146, AllI = 101, Wabbit = 102, Mumble = 204;

    public static string Spoken(Dofus2Player player, string text)
    {
        foreach (var item in player.Inventory.Where(i => i.Position != Dofus2Items.Bag))
        {
            if (Dofus2Items.Template(item.Gid) is not { } template) continue;
            foreach (var line in template.Lines.Where(l => l.Id == ChangeWords)) text = In(line.Value, text);
        }
        return text;
    }

    /// <summary>The places of linked objects and maps ({...} and the object mark) are for the client: they stay.</summary>
    internal static string In(int tongue, string text)
    {
        var said = text.ToCharArray();
        int inside = 0;
        for (int i = 0; i < said.Length; i++)
        {
            char letter = said[i];
            if (letter == '{') inside++;
            if (inside == 0) said[i] = tongue switch
            {
                AllI => IsVowel(letter) ? Like(letter, IsCyrillic(letter) ? 'и' : 'i') : letter,
                Wabbit => char.ToLowerInvariant(letter) switch { 'r' or 'l' => Like(letter, 'w'), 'р' => Like(letter, 'в'), _ => letter },
                Mumble => !char.IsLetter(letter) ? letter : letter < 0x250 ? Like(letter, 'm') : IsCyrillic(letter) ? Like(letter, 'м') : letter,
                _ => letter,
            };
            if (letter == '}' && inside > 0) inside--;
        }
        return new string(said);
    }

    private static bool IsVowel(char letter) => "aeiou\u00e1\u00e9\u00ed\u00f3\u00fa\u00e0\u00e8\u00ec\u00f2\u00f9\u00e2\u00ea\u00ee\u00f4\u00fb\u00e4\u00eb\u00ef\u00f6\u00fcаеёоуыэюя".Contains(char.ToLowerInvariant(letter));

    private static bool IsCyrillic(char letter) => letter is >= '\u0400' and <= '\u04ff';

    private static char Like(char model, char letter) => char.IsUpper(model) ? char.ToUpperInvariant(letter) : letter;
}
