using System;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers;

/// <summary>
/// What a player is told of a cast that is refused, in the client's own words: it has a sentence for each
/// reason, «Impossible de lancer ce sort…», among its warnings (InfoMessagesDataRoot, type 1, the same in
/// 3.6.10.11 and 3.8.2.5).
/// </summary>
/// <remarks>
/// Every refusal used to be silent but the cap of summons: the player pressed, the client sent the cast and
/// put the spell down, and nothing came back. INFERRED from the sentences, no capture refuses a cast: the
/// client asks for none it knows it cannot make. Protocol 3 has no message of its own for it, as the 2.x had
/// (GameActionFightNoSpellCastMessage), and the client waits for none: it lets go of the spell as it sends.
/// </remarks>
internal static class CastRefusal
{
    /// <summary>«Impossible de lancer ce sort : vous ne le possédez pas !»</summary>
    internal static readonly Game.TextInformationEvent NotHis = InfoMessages.Error(169);

    /// <summary>«Impossible de lancer ce sort : la cellule visée n'est pas disponible !»: somebody or something is on it.</summary>
    internal static readonly Game.TextInformationEvent CellTaken = InfoMessages.Error(172);

    /// <summary>«Impossible de lancer ce sort : un obstacle gène votre vue !»</summary>
    internal static readonly Game.TextInformationEvent OutOfSight = InfoMessages.Error(174);

    /// <summary>«Impossible de lancer ce sort actuellement.»: a wait, a cap, a state, another's turn.</summary>
    internal static readonly Game.TextInformationEvent NotNow = InfoMessages.Error(175);

    /// <summary>«Impossible de lancer ce sort : la cellule visée n'est pas valide !»</summary>
    internal static readonly Game.TextInformationEvent CellNotValid = InfoMessages.Error(193);

    /// <summary>«Vous avez {0} PA disponible(s) et il vous en faut {1} pour ce sort !»</summary>
    internal static Game.TextInformationEvent NoPoints(int has, int needs) => InfoMessages.Error(170, $"{has}", $"{needs}");

    /// <summary>«Vous avez une portée de {0} à {1} et vous visez à {2} !»</summary>
    internal static Game.TextInformationEvent OutOfReach(int least, int most, int aimed)
        => InfoMessages.Error(171, $"{least}", $"{most}", $"{aimed}");

    /// <summary>«…autrement qu'en ligne droite» (173), «en diagonale» (261), or either of them (262).</summary>
    internal static Game.TextInformationEvent OffItsLines(int flags)
        => InfoMessages.Error((flags & SpellLevelFlags.CastInDiagonal) == 0 ? 173 : (flags & SpellLevelFlags.CastInLine) == 0 ? 261 : 262);

    internal static Func<Game.TextInformationEvent, Task> Tell(GameSession session) => why => session.SendAsync(why);
}
