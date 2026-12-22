using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers;

public static partial class FightHandler
{
    private static bool IsSourceSistersFight(FightInstance fight)
        => fight.RoleplayMapId == 243540992 && fight.EndsWhenOnly.Contains(8403)
           && fight.Azul.Any(f => f.IncarnatedMonster == 8428);

    // Utu's 33142 heals on TR33143 but never casts the threshold again. Her
    // native infinite 33143 floor must therefore survive each crossing.
    private static bool KeepsSourceThreshold(FightInstance fight, Fighter target, Buff threshold)
        => IsSourceSistersFight(fight) && target.MonsterId == 8403 && threshold.HechizoOrigen == 33143;

    private static async Task TriggerCrossedThresholdAsync(NetworkStream stream, FightInstance fight,
                                                          Fighter target, Buff threshold)
    {
        if (threshold == null || !target.IsAlive || !SeVaAlCruzarlo(threshold)) return;
        if (!KeepsSourceThreshold(fight, target, threshold))
        {
            if (!target.Buffs.QuitarFila(threshold)) return;
            await ATodosAsync(fight, new Jondo.Unity.Protocol.Game.FightEffectRemovedEvent(target.Id, threshold.Numero));
        }
        await DispararAsync(stream, fight, target, EffectEngine.AlCruzarElUmbral(threshold.HechizoOrigen));
    }

    /// <summary>Utu survives; her native final spell ends Tiama's memory as a free defeat.</summary>
    internal static async Task<bool> TryEndSourceSistersAsync(NetworkStream stream, FightInstance fight)
    {
        if (fight.State != FightState.Ongoing || fight.SourceSistersEndingStarted
            || !IsSourceSistersFight(fight) || !fight.OnlyTheLastOnesStand()) return false;
        var tiama = fight.Azul.FirstOrDefault(f => f.IsAlive && f.IncarnatedMonster == 8428);
        var utu = fight.Rojo.FirstOrDefault(f => f.IsAlive && f.MonsterId == 8403 && !f.EsInvocado);
        if (tiama == null || utu == null) return false;
        fight.SourceSistersEndingStarted = true;
        Program.LogDebug($"[SourceSisters] Utu {utu.Id} alone: native ending 33142 grade 5 for Tiama {tiama.Id}.");
        // Native grade 5: state 7273, approach Tiama (2187), kill her (141).
        await CastAtAsync(stream, fight, utu, 33142, 5, tiama.CellId);
        return true;
    }
}
