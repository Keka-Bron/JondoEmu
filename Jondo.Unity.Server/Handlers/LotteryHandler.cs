using System;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;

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
        public static async Task DrawAsync(NetworkStream stream, int elementId, int skillId)
        {
            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                ConnectionProtocol.Push(Op.Iwn, ConnectionProtocol.BuildElementInUse(
                    elementId, skillId, Jondo.Unity.Server.Network.SessionContext.State.CharacterId)));

            // Turned off in the server's settings: the machine refuses, as the real one does once
            // it has been used that day, and nothing comes out.
            if (!ServerSettings.Current.HavenBagLottery)
            {
                Console.WriteLine("[Lottery] Off in the server's settings; the machine refuses.");
                await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                    ConnectionProtocol.Push(Op.Jbs, ConnectionProtocol.BuildLotteryRefused()));
                return;
            }

            var prize = Lottery.Draw(Jondo.Unity.Server.Network.SessionContext.State.CharacterId);
            if (prize == null)
            {
                Console.WriteLine("[Lottery] The draw gave nothing.");
                ActivityJournal.Current.Write("lottery.empty",
                    Jondo.Unity.Server.Network.SessionContext.Current.AccountId,
                    Jondo.Unity.Server.Network.SessionContext.State.CharacterId,
                    new { elementId, skillId });
                return;
            }

            ActivityJournal.Current.Write("lottery.prize",
                Jondo.Unity.Server.Network.SessionContext.Current.AccountId,
                Jondo.Unity.Server.Network.SessionContext.State.CharacterId,
                new { elementId, skillId, uid = prize.Uid, gid = prize.Gid, quantity = prize.Quantity });

            // What the machine answers, in the capture's shape.
            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                ConnectionProtocol.Push(Op.Jbs, ConnectionProtocol.BuildLotteryResult(prize.Uid)));

            // And the prize to the BAG, which is the iua. The itd is the one that puts it in the chest,
            // and sending that one the item was created in the database but appeared nowhere.
            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                ConnectionProtocol.Push(ChestHandler.ArrivesInBag,
                    ConnectionProtocol.BuildItemArrived(
                        ChestHandler.FieldOf(ChestHandler.ArrivesInBag), prize)));

            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(stream,
                ConnectionProtocol.Push(Op.Iun,
                    ConnectionProtocol.BuildPods(ConnectionProtocol.Carried(Jondo.Unity.Server.Network.SessionContext.State), ConnectionProtocol.Capacity(Jondo.Unity.Server.Network.SessionContext.State))));
        }
    }
}
