using System;
using System.Globalization;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// A kart of route 666 (<see cref="Transports"/>): clicked, it takes one to the next stop of its
    /// ring for the network's fare, with no window, which is what the client's autopilot expects.
    /// </summary>
    public static class TransportTravelHandler
    {
        public static async Task RideAsync(GameSession session, Interactives.Element vehicle, int skillId)
        {
            using var scope = SessionContext.Push(session);
            long here = session.MapId;

            // Answered and released first, whatever comes of it: a client left without that
            // never asks for the element again until the map is loaded anew.
            await session.SendAsync(InteractiveUseMessages.Started(session, vehicle.Id, skillId));
            await InteractiveUseMessages.ReleaseAsync(session, vehicle.Id, skillId, vehicle.Cell, Transports.Type);

            if (Transports.On(here) is not { } found || Transports.NextOf(found.Network, found.Stop) is not { } next)
            {
                Console.WriteLine($"[Transports] The vehicle {vehicle.Id} of map {here} leads nowhere.");
                return;
            }

            int fare = found.Network.Cost;
            if (session.State.Kamas < fare)
            {
                await session.SendAsync(new TextInformationEvent(
                    TextInformationType.TextInformationError, InfoMessages.NotEnoughKamas, []));
                return;
            }
            if (await ConquestHandler.HoldsInAsync(session, ConquestHandler.NoTeleportInAWar)) return;

            int landed = await TeleportHandler.ToMapAsync(
                session, next.MapId, FightHandler.CellBeside(next.MapId, next.Vehicle.Cell));
            if (landed < 0) return;

            session.State.Kamas -= fare;
            DatabaseManager.SaveCharacter(session.State);
            await session.SendAsync(new KamasUpdateEvent(session.State.Kamas));
            await session.SendAsync(InfoMessages.Message(
                InfoMessages.KamasLost, fare.ToString(CultureInfo.InvariantCulture)));
            Console.WriteLine($"[Transports] {found.Network.Name}: {here} -> {next.MapId}, cell {landed}, {fare} kamas.");
        }
    }
}
