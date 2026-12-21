using System;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers;

// DPLN Esprit de Nowel. The shared costume, present and emote are checked by
// the gate's criterion and again on admission. These are the individual plates.
internal static class KwismasPrison
{
    internal const long Hall = 67633152;
    internal const int Quest = 712;

    internal static bool MeetsPlate(GameSession player, int cell)
    {
        var state = player.State;
        bool Has(int template) => Equipment.HowMany(player, template) > 0;
        return cell switch
        {
            394 => Has(12188), // Ow
            423 => Has(12189), // Mywwhe
            452 => Has(12190), // Encens
            340 or 353 => Has(13610), // 25
            383 or 398 => Has(12822), // 12
            257 or 286 or 315 or 344 or 373 =>
                WisdomPlate(state.TotalWisdom + player.Combat.GetEquipBonus(Stat.Wisdom)) == cell,
            230 or 259 or 288 or 317 or 346 => NamePlate(state.CharacterName) == cell,
            274 => Has(12131) || Has(12892) || Has(12893),
            275 => Alignments.Of(state.CharacterId) is { Side: Alignments.Brakmar, Pvp: true },
            247 => Alignments.Of(state.CharacterId).Side == Alignments.Neutral && state.Emotes.Contains(2),
            _ => true
        };
    }

    internal static int WisdomPlate(int wisdom) => wisdom switch
    {
        < 0 => -1, < 50 => 257, < 100 => 286, < 150 => 315, < 200 => 344, _ => 373
    };

    internal static int NamePlate(string name) =>
        string.IsNullOrEmpty(name) ? -1 : char.ToUpperInvariant(name[0]) switch
        {
            'N' => 230, 'O' => 259, 'W' => 288, 'E' => 317, 'L' => 346, _ => -1
        };
}
