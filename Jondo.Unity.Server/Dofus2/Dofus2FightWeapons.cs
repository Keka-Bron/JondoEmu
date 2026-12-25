using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

internal sealed partial class Dofus2Fighter
{
    /// <summary>The state in which only a bow strikes: the client looks for it by its number (canCastThisSpell).</summary>
    private const int Archer = 101;
}

/// <summary>Close combat: what is particular to a blow with a weapon; the rest goes the way of the spells.</summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>SequenceTypeEnum.</summary>
    private const int SpellSequence = 1, WeaponSequence = 2;

    /// <summary>The state in which nothing gives life back.</summary>
    private const int Incurable = 76;

    /// <summary>The type of the weapon whose blow is landing, 0 when none is.</summary>
    private int _weaponType;

    private static int SequenceOf(Dofus2SpellLevel spell) => spell.WeaponGid != 0 ? WeaponSequence : SpellSequence;

    private GameActionFightCloseCombatMessage Struck(Dofus2Fighter caster, Dofus2SpellLevel blow, int cell, uint outcome) => new()
    {
        ActionId = 303, SourceId = caster.Id, TargetId = At(cell)?.Id ?? 0, DestinationCellId = cell, Critical = outcome, SilentCast = false,
        WeaponGenericId = (uint)blow.WeaponGid,
    };

    /// <summary>A weapon whose holder no longer meets what it asks cannot be used.</summary>
    private static string? WhyNotWield(Dofus2Player player, Dofus2SpellLevel spell) =>
        spell.WeaponGid != 0 && Dofus2Items.Template(spell.WeaponGid) is { } weapon && !Dofus2ItemCriteria.Meets(player, weapon) ? "weapon criteria" : null;

    /// <summary>What its masteries add to the blow of a weapon of their type, in percent.</summary>
    private int MasteryOf(Dofus2Fighter caster, int spellId) => spellId != Dofus2Spells.Punch || _weaponType == 0 || caster != _casting ? 0
        : caster.Buffs.Where(b => b.EffectId == Dofus2Weapons.Mastery && b.Row.DiceNum == _weaponType).Sum(b => b.Row.DiceSide);
}
