using System;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The Almanax temple's ways (<see cref="AlmanaxTemple"/>): the same passage as any other door --
    /// iwn, the use closed, and the jru -- to where today says.
    /// </summary>
    public static class AlmanaxTempleHandler
    {
        /// <summary>A door or way out of the temple, clicked.</summary>
        public static async Task UseAsync(GameSession session, Interactives.Element element, int type, int skillId)
        {
            long from = session.MapId;
            if (AlmanaxTemple.Destination(from, element.Cell, Almanax.Clock()) is not { } to) return;

            await session.SendAsync(InteractiveUseMessages.Started(session, element.Id, skillId));
            await InteractiveUseMessages.ReleaseAsync(session, element.Id, skillId, element.Cell, type);
            await GoAsync(session, from, to);
        }

        /// <summary>A way out of the temple walked onto. False when the cell is none.</summary>
        public static async Task<bool> WalkAsync(GameSession session, long mapId, int cellId)
        {
            if (AlmanaxTemple.Destination(mapId, cellId, Almanax.Clock()) is not { } to) return false;
            await GoAsync(session, mapId, to);
            return true;
        }

        private static async Task GoAsync(GameSession session, long from, (long Map, int Cell) to)
        {
            int landed = await TeleportHandler.ToMapAsync(session, to.Map, to.Cell);
            if (landed >= 0)
                Console.WriteLine($"[Almanax] {session.State.CharacterName}: temple {from} -> {to.Map}, cell {landed}.");
        }
    }
}
