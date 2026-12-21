using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Builds 2.x entity looks for characters.</summary>
internal static class Dofus2Looks
{
    /// <summary>
    /// A 2.07 character: bones 1, the breed skin (breed * 10, + 1 for a female, as in Breeds.d2o
    /// maleLook/femaleLook), scale 125 and up to five indexed colours ((slot &lt;&lt; 24) | rgb).
    /// </summary>
    /// <summary>
    /// A look in the client's text form, "{bones|skin,skin|idx=color,idx=color|scale}" (Monsters.d2o); colours are
    /// #RRGGBB or decimal, one scale is both axes. Sub-entities are left out.
    /// </summary>
    public static EntityLook Parse(string text)
    {
        var look = new EntityLook();
        text = text.Trim();
        if (text.Length < 2 || text[0] != '{') return look;
        int end = text.IndexOf('}');
        var parts = text[1..(end < 0 ? text.Length : end)].Split('|');
        if (parts.Length > 0 && uint.TryParse(parts[0].Split('@')[0], out var bones)) look.BonesId = bones;
        if (parts.Length > 1)
            foreach (var skin in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (uint.TryParse(skin, out var value)) look.Skins.Add(value);
        if (parts.Length > 2)
            foreach (var pair in parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=');
                if (kv.Length != 2 || !int.TryParse(kv[0], out var index)) continue;
                int rgb = kv[1].StartsWith('#') ? Convert.ToInt32(kv[1][1..], 16) : int.TryParse(kv[1], out var d) ? d : 0;
                look.IndexedColors.Add(index << 24 | (rgb & 0xFFFFFF));
            }
        if (parts.Length > 3)
            foreach (var scale in parts[3].Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(scale, out var value)) look.Scales.Add(value);
        return look;
    }

    /// <summary>
    /// A character: its class's look from Breeds.d2o (bones, skin, scale), and five colours -- the ones chosen at
    /// creation, the class's default for any left as "default".
    /// </summary>
    public static EntityLook Character(int breed, bool female, CharacterColors colors, IEnumerable<int>? worn = null)
    {
        var (text, defaults) = Dofus2Spells.BreedLook(breed, female);
        var look = Parse(text);
        if (look.BonesId == 0) look = new EntityLook { BonesId = 1, Skins = [(uint)(breed * 10 + (female ? 1 : 0))], Scales = [125] };
        look.IndexedColors.Clear();
        for (int slot = 1; slot <= 5; slot++)
        {
            int? rgb = colors[slot] ?? (slot <= defaults.Length ? defaults[slot - 1] : null);
            if (rgb is int color) look.IndexedColors.Add(slot << 24 | (color & 0xFFFFFF));
        }
        // Each worn item with an appearance is one more skin.
        foreach (int skin in worn ?? []) look.Skins.Add((uint)skin);
        return look;
    }
}
