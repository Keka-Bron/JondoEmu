using System;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The haven bag's lottery machine. No limit on draws: you click and something comes out.
    ///
    /// From the two real captures of using it, one with a prize and the other refused for having
    /// already used it that day:
    ///
    ///   client   iwo { f1: skill uid, f2: element }
    ///   server   iwn { f1: 1, f2: element, f4: 184, f5: who }
    ///   server   jbs { f2: 406096900 }    with a prize
    ///   server   jbs { f3: 1 }            refused
    ///
    /// f2 has the shape of an item identifier, so the prize's goes there. f3 is the refusal reason: the
    /// machine does not run out here, so it only refuses when the server's settings turn it off
    /// (<see cref="ServerSettings.HavenBagLottery"/>).
    ///
    /// After it the item goes to the bag, which is our business -- the real server delivers it by
    /// another road the capture does not get to show --, and the weight.
    ///
    /// What comes out carries effects no item of the game has -- +3 AP, +3 MP, five hundred-odd of a
    /// characteristic -- and is signed by #LOTTERY#, which is how the client draws an exomage: effect
    /// 988 is "Fabricado por: #4" (Crafted by: #4).
    /// </summary>
    public static class LotteryHandler
    {
        public static async Task DrawAsync(GameSession session, int elementId, int skillId)
        {
            using var context = SessionContext.Push(session); // Lottery.Draw adds the prize through Equipment.
            await session.SendAsync(InteractiveUseMessages.Started(session, elementId, skillId));

            // Turned off in the server's settings: the machine refuses, as the real one does once
            // it has been used that day, and nothing comes out.
            if (!ServerSettings.Current.HavenBagLottery)
            {
                Console.WriteLine("[Lottery] Off in the server's settings; the machine refuses.");
                await session.SendAsync(ConnectionProtocol.Push(Op.Jbs, ConnectionProtocol.BuildLotteryRefused()));
                return;
            }

            var prize = Lottery.Draw(session.CharacterId);
            if (prize == null)
            {
                Console.WriteLine("[Lottery] The draw gave nothing.");
                ActivityJournal.Current.Write("lottery.empty",
                    session.AccountId, session.CharacterId,
                    new { elementId, skillId });
                return;
            }

            ActivityJournal.Current.Write("lottery.prize",
                session.AccountId, session.CharacterId,
                new { elementId, skillId, uid = prize.Uid, gid = prize.Gid, quantity = prize.Quantity });

            // What the machine answers, in the capture's shape.
            await session.SendAsync(ConnectionProtocol.Push(Op.Jbs, ConnectionProtocol.BuildLotteryResult(prize.Uid)));

            // And the prize to the BAG, which is the iua. The itd is the one that puts it in the chest,
            // and sending that one the item was created in the database but appeared nowhere.
            await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined, InventoryMessages.FromCatalogue.StoredItem(prize)));

            await session.SendAsync(new Game.InventoryWeightEvent(checked((int)ConnectionProtocol.Carried(session.State)), checked((int)ConnectionProtocol.Capacity(session.State))));
        }
    }
}
