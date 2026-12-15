using System;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>Starts the supplied Willorque scene when its existing opening spell advances it.</summary>
    internal static class GuildRaidWillorque
    {
        private const long Arena = 239077391;
        private const int Boss = 8252;
        internal const int LitLantern = 8266;
        internal const int DarkLantern = 8267;
        private const int LanternCount = 10;
        private const int LitAtStart = 4;
        private static readonly ConditionalWeakTable<FightInstance, Fighter> Started = new();

        public static void OnFightCreated(FightInstance fight)
        {
            if (fight.MapId != Arena) return;
            var boss = fight.Rojo.FirstOrDefault(f => f.MonsterId == Boss && !f.EsInvocado);
            if (boss != null) fight.SceneStandIn = boss;
        }

        public static async Task OnSceneAsync(NetworkStream stream, FightInstance fight, Fighter caster)
        {
            if (fight.MapId != Arena || caster.MonsterId != Boss || fight.SceneStandIn != caster
                || !caster.IsAlive || !Started.TryAdd(fight, caster)) return;

            var walkable = MapManager.GetFightWalkable(fight.MapId);
            if (walkable == null) return;
            var occupied = fight.Todos.Where(f => f.IsAlive).Select(f => f.CellId).ToHashSet();
            var cells = walkable.Where(cell => !occupied.Contains(cell))
                                .OrderBy(cell => MapGeometry.Distance(cell, TeleportHandler.MapCentre))
                                .ThenBy(cell => cell).Take(LanternCount * 4).ToArray();
            Random.Shared.Shuffle(cells);
            int lit = 0;
            for (int i = 0; i < Math.Min(LanternCount, cells.Length); i++)
            {
                int template = lit < LitAtStart ? LitLantern : DarkLantern;
                var lantern = await FightHandler.SummonAsync(stream, fight, caster, template, 1, cells[i]);
                if (lantern != null && template == LitLantern) lit++;
            }

            await FightHandler.PlayStagingAsync(fight, caster, $"Light_{lit}");
        }
    }
}
