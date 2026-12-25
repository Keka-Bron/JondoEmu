using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a character may not do for now, which the client asks before it offers a menu entry or a cursor. Only the
/// dead have any: a tomb does nothing at all, and a soul walks, talks and uses the phoenix but fights nobody.
/// </summary>
internal static class Dofus2Restrictions
{
    public static ActorRestrictionsInformations Of(Dofus2Player player)
    {
        bool dead = Dofus2Souls.IsDead(player), tomb = Dofus2Souls.IsTomb(player);
        return new ActorRestrictionsInformations
        {
            CantAttack = dead, CantAttackMonster = dead, CantAggress = dead, CantBeAggressed = dead,
            CantChallenge = dead, CantBeChallenged = dead, CantExchange = dead, CantTrade = dead,
            CantBeMerchant = dead, CantUseTaxCollector = dead,
            CantMove = tomb, CantUseObject = tomb, CantUseInteractive = tomb, CantSpeakToNPC = tomb,
        };
    }

    public static SetCharacterRestrictionsMessage MessageOf(Dofus2Player player) => new() { Restrictions = Of(player) };
}
