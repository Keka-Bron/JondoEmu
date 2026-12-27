using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers;

public static partial class FightHandler
{
    // At Brakmar only, 28291 triggers 28293 when Erdnasyl runs out of
    // specimens. The resulting 28294 / 28437 wipes the player's team.
    // Keep this separate from a surrender and the level 200 league fight.
    internal static bool BeginErdnasylEnding(FightInstance fight)
    {
        if (fight.RoleplayMapId != 222565378 || fight.State != FightState.Ongoing ||
            fight.ErdnasylEndingStarted || !fight.EndsWhenOnly.Contains(7709) ||
            !fight.OnlyTheLastOnesStand() || !fight.SigueVivo(FightInstance.Azules) ||
            !fight.Rojo.Any(f => f.MonsterId == 7709 && f.IsAlive && !f.EsInvocado)) return false;
        var fallen = fight.Rojo.Concat(fight.Muertos)
            .Where(f => !f.IsAlive && !f.EsInvocado).Select(f => f.MonsterId).ToHashSet();
        if (!new[] { 7443, 7526, 7509, 7506, 7470, 7451 }.All(fallen.Contains)) return false;
        fight.ErdnasylEndingStarted = true;
        fight.DefeatFree = true;
        return true;
    }

    // The archive stores zero for the inherited stats. Use the trainer's resources,
    // a separate control context and the exact spell grades from the selected form.
    internal static void PreparePlayerAltered(Fighter summon, Fighter owner, Managers.OsatopiaDeck.Choice choice,
        int spirititeBonus = 0)
    {
        summon.JuegaTurno = true;
        summon.Dominable = summon.Autonomous = false;
        summon.ControlledFromState = 0;
        summon.SummonCost = 0;
        summon.MaxHP = summon.CurrentHP = owner.MaxHP;
        summon.MaxAP = summon.CurrentAP = owner.MaxAP;
        summon.MaxMP = summon.CurrentMP = owner.MaxMP;
        summon.Strength = owner.Strength;
        summon.Intelligence = owner.Intelligence;
        summon.Chance = owner.Chance;
        summon.Agility = owner.Agility;
        summon.Power = owner.Power;
        // The playable grades in both catalogues inherit 100% of each
        // elemental bonus and the owner's base flee and tackle.
        summon.EarthDamage = owner.EarthDamage;
        summon.FireDamage = owner.FireDamage;
        summon.WaterDamage = owner.WaterDamage;
        summon.AirDamage = owner.AirDamage;
        summon.Otras[Tackle.EscapeCharacteristic] = owner.Otra(Tackle.EscapeCharacteristic);
        summon.Otras[Tackle.TackleCharacteristic] = owner.Otra(Tackle.TackleCharacteristic);
        // The attacking fighter is the Altered itself. Use only its trainer's
        // active Spiritite, never weapon damage or unrelated equipment bonuses.
        if (spirititeBonus > 0)
            summon.Otras[DamagePercentages.Spells] = spirititeBonus;
        summon.EarthResPct = owner.EarthResPct / 2;
        summon.AirResPct = owner.AirResPct / 2;
        summon.FireResPct = owner.FireResPct / 2;
        summon.WaterResPct = owner.WaterResPct / 2;
        summon.NeutralResPct = owner.NeutralResPct / 2;
        foreach (var state in choice.States) summon.Buffs.PonerEstado(state);
    }

    // The opening spell calls the opponents at placement. The summoned grades have
    // zero base HP, AP and MP and inherit their trainer's characteristics.
    private static void PrepareOsatopiaDuel(Fighter member, List<Fighter> previous)
    {
        if (OsatopiaSeason.Teams.ContainsKey(member.MonsterId))
        {
            member.Buffs.PonerEstado(InvulnerableState);
            return;
        }
        if (previous.Count == 0) return;
        var trainer = previous.LastOrDefault(x => OsatopiaSeason.Teams.ContainsKey(x.MonsterId));
        if (trainer == null || !OsatopiaSeason.Teams.TryGetValue(trainer.MonsterId, out var team)) return;
        var form = team.Summons.FirstOrDefault(x => x.Monster == member.MonsterId && x.Grade == member.GradeIndex);
        if (form == null) return;
        member.MaxHP = member.CurrentHP = trainer.MaxHP;
        member.MaxAP = member.CurrentAP = trainer.MaxAP;
        member.MaxMP = member.CurrentMP = trainer.MaxMP;
        member.Strength = trainer.Strength;
        member.Intelligence = trainer.Intelligence;
        member.Chance = trainer.Chance;
        member.Agility = trainer.Agility;
        member.Initiative = trainer.Initiative;
        // 28010 rank 6 for the Incarnam duel, 50% inherited for Fallanster.
        member.EarthResPct = member.AirResPct = member.NeutralResPct =
            member.FireResPct = member.WaterResPct = trainer.MonsterId == 7700 ? 10 : trainer.EarthResPct / 2;
        if (trainer.MonsterId is >= 7687 and <= 7691 && trainer.GradeIndex == 1)
        {
            member.EarthResPct = member.AirResPct = member.NeutralResPct =
                member.FireResPct = member.WaterResPct = 30;
            member.Otras[ReduccionCritica] = 200;
        }
        // Elemental resistances from spell 28010, ranks 1 to 5.
        switch (trainer.MonsterId)
        {
            case 7687: member.FireResPct = 100; break;
            case 7688: member.WaterResPct = 100; break;
            case 7689: member.EarthResPct = 100; break;
            case 7690: member.AirResPct = 100; break;
            case 7691:
                member.EarthResPct = member.AirResPct = member.NeutralResPct =
                    member.FireResPct = member.WaterResPct = 30;
                break;
        }
        foreach (int state in form.States) member.Buffs.PonerEstado(state);
    }
}
