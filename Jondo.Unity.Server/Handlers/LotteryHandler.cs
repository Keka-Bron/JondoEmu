using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;
using Jondo.Unity.World.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The haven bag's lottery machine, with an optional daily account-gift catalogue.
    ///
    /// From the two real captures of using it, one with a prize and the other refused for having
    /// already used it that day:
    ///
    ///   client   iwo { f1: skill uid, f2: element }
    ///   server   iwn { f1: 1, f2: element, f4: 184, f5: who }
    ///   server   jbs { f2: 406096900 }    with a prize
    ///   server   jbs { f3: 1 }            refused
    ///
    /// The result carries the prize identifier or the refusal reason.
    /// Daily rewards go into pending account gifts. The equipment lottery delivers its prize directly.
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

            if (ServerSettings.Current.HavenBagLotteryPrizes is { Count: > 0 } prizes)
            {
                await DrawDailyAsync(session, prizes);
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
            await session.SendAsync(new Game.HavenBagLotteryResultEvent(prize.Uid));

            // And the prize to the BAG, which is the iua. The itd is the one that puts it in the chest,
            // and sending that one the item was created in the database but appeared nowhere.
            await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined, InventoryMessages.FromCatalogue.StoredItem(prize)));

            await session.SendAsync(new Game.InventoryWeightEvent(checked((int)ConnectionProtocol.Carried(session.State)), checked((int)ConnectionProtocol.Capacity(session.State))));
        }

        private static async Task DrawDailyAsync(GameSession session, IReadOnlyDictionary<int, int> prizes)
        {
            var now = DateTimeOffset.UtcNow;
            int giftId = 0;
            if (session.State.CharacterLevel >= 10 &&
                DateTimeOffset.TryParse(Subscription.EndDateFor(session.AccountId), CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out var expiry) && expiry > now)
            {
                var possible = prizes.Where(p => p.Key > 0 && p.Value > 0 &&
                    DatabaseManager.GetItemTemplateType(p.Key) > 0).ToArray();
                long weight = possible.Sum(p => (long)p.Value);
                if (weight > 0)
                {
                    long roll = Random.Shared.NextInt64(weight);
                    foreach (var prize in possible)
                    {
                        roll -= prize.Value;
                        if (roll >= 0) continue;
                        var day = DateOnly.FromDateTime(QuestCriterion.OnParisClock(now.UtcDateTime));
                        giftId = Gifts.GrantHavenBagLottery(session.AccountId, prize.Key, day);
                        break;
                    }
                }
            }
            if (giftId == 0)
            {
                await session.SendAsync(ConnectionProtocol.Push(Op.Jbs, ConnectionProtocol.BuildLotteryRefused()));
                return;
            }

            await session.SendAsync(new Game.HavenBagLotteryResultEvent(giftId));
            await GiftHandler.TellAsync(session.AccountId);
        }
    }
}
