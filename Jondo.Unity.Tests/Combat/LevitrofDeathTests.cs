using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public sealed class LevitrofDeathTests
{
    /// <summary>The Lévitrof, and the counterfeiter and Muldor of the Enutrosor quests, who cast the same spell.</summary>
    [Theory]
    [InlineData(3655)]
    [InlineData(3677)]
    [InlineData(3680)]
    public async Task Dead_Levitrof_cannot_execute_marked_player_but_other_pending_effects_remain(int template)
    {
        var fight = new FightInstance(1, 1);
        Fighter Monster(long id, int cell) => new()
        {
            Id = id, TeamId = 1, CellId = cell, MaxHP = 6000, CurrentHP = 6000,
            Level = 200, IsMonster = true, MonsterId = template,
        };
        var levitrof = Monster(-1, 304);
        var other = Monster(-2, 306);
        var player = new Fighter { Id = 10, TeamId = 0, CellId = 300,
            Level = 200, MaxHP = 5000, CurrentHP = 5000 };
        fight.AddPlayer(player);
        fight.AddMonster(levitrof);
        fight.AddMonster(other);
        Buff Arm(Fighter caster, int spell, int effect) => player.Buffs.Poner(new Buff
        {
            EffectId = effect, HechizoOrigen = spell, NivelOrigen = 1, Quien = caster.Id,
            Pendiente = true, Dispellable = 3, Disparador = EffectEngine.Esperando,
            EmpiezaEnRonda = fight.RoundNumber + 1, CaducaEnRonda = fight.RoundNumber + 1,
            Apila = true,
        }, fight.SiguienteEmbrujo);
        var canceled = Arm(levitrof, 4521, 141);
        var independent = Arm(other, 4521, 141);
        var unrelated = Arm(levitrof, 12345, 98);
        levitrof.CurrentHP = 0;
        await FightHandler.CaenSusInvocadosAsync(null, fight, levitrof);
        Assert.DoesNotContain(canceled, player.Buffs.Puestos);
        Assert.Contains(independent, player.Buffs.Puestos);
        Assert.Contains(unrelated, player.Buffs.Puestos);
        var due = EffectEngine.ActivateDuePending(fight, fight.RoundNumber + 1);
        Assert.DoesNotContain(due, x => x.Waiting == canceled);
        Assert.Contains(due, x => x.Waiting == independent && x.Kills);
    }
}
