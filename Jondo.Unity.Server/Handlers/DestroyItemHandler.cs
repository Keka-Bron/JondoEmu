using System;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Destroying an inventory item: right click, destroy, accept.
    ///
    ///   client  iuw { f2 { f2: uid, f3: how many } }
    ///
    /// The client removes nothing by itself: it sends the request and waits. Without an answer, the
    /// item stays where it is, which is what used to happen -- the iuw had been showing up in the log
    /// of unhandled messages for a while.
    ///
    /// The answer is the same as when an item leaves the bag for any other reason:
    ///
    ///   ium { f1: uid }   it goes          or   ivj, the new total, if only the quantity drops
    ///   iun               the weight, which is now lower
    /// </summary>
    public static class DestroyItemHandler
    {
        public static async Task DestroyAsync(GameSession session, Jondo.Unity.Protocol.Game.ObjectDeleteRequest request)
        {
            using var context = SessionContext.Push(session);
            var (uid, quantity) = request.Object;
            if (uid == 0) return;

            var item = Equipment.ByUid(session, uid);
            if (item == null)
            {
                Console.WriteLine($"[Inventory] Asked to destroy {uid}, which is not ours.");
                return;
            }

            // A bound item stays on whoever wears it.
            if (Equipment.IsWorn(item.Position) && BoundItems.Holds(item.Template)) return;

            int destruye = quantity <= 0 || quantity >= item.Quantity ? item.Quantity : quantity;
            int remaining = item.Quantity - destruye;

            if (!DatabaseManager.DestroyCharacterItem(Jondo.Unity.Server.Network.SessionContext.State.CharacterId, uid, destruye)) return;
            Equipment.Remove(session, uid, destruye);

            await session.SendAsync(InventoryMessages.StackRemaining(uid, remaining));
            await InventoryMessages.WeighAsync(session);

            Console.WriteLine($"[Inventory] Destroyed {destruye} of {uid}" +
                              (remaining == 0 ? " (whole)." : "."));
        }
    }
}
