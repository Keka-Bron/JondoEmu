using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Builds 2.x entity looks for characters.</summary>
internal static class Dofus2Looks
{
    /// <summary>
    /// A 2.07 character: bones 1, the breed skin (breed * 10, + 1 for a female, as in Breeds.d2o
    /// maleLook/femaleLook), scale 125 and up to five indexed colours ((slot &lt;&lt; 24) | rgb).
    /// </summary>
    public static EntityLook Character(int breed, bool female, CharacterColors colors)
    {
        var look = new EntityLook { BonesId = 1, Skins = [(uint)(breed * 10 + (female ? 1 : 0))], Scales = [125] };
        for (int slot = 1; slot <= 5; slot++)
        {
            if (colors[slot] is int rgb) look.IndexedColors.Add(slot << 24 | (rgb & 0xFFFFFF));
        }
        return look;
    }
}
