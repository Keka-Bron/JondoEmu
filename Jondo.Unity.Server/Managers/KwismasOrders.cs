using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers
{
    // Félix's daily assignment. DPLN Joyeux Nowel / Préparatifs de Nowel:
    // the order, unlike the daily quest 890, can be exchanged after two hours.
    internal static class KwismasOrders
    {
        internal const int Daily = 890;
        internal const int Star = 876;
        private const int Order = 10915;
        private const int SmallCrate = 10917;
        private const int Present = 27736;
        private static readonly int[] RandomOrders = Enumerable.Range(495, 29)
            .Concat(Enumerable.Range(882, 5)).ToArray();
        private static readonly int[] Preparations = { 881, 887, 888 };

        internal static bool IsOrder(int id) => id is >= 495 and <= 523 or >= 881 and <= 888;

        internal static IEnumerable<int> Pool(QuestCatalogue book, int level, bool forStar, int except = 0)
        {
            foreach (int id in forStar ? Preparations : RandomOrders)
            {
                if (id == except || book.Of(id) is not { } quest) continue;
                // Three of the ordinary jobs also name a Preparations boss.
                if (except != 0 && book.Of(except)?.Steps[0].Objectives[0].MonsterId
                    == quest.Steps[0].Objectives[0].MonsterId) continue;
                if (level >= quest.LevelMin && (level <= quest.LevelMax || quest.LevelMax == 200))
                    yield return id;
            }
        }

        internal static int Crate(bool cape, bool hat) => SmallCrate + (cape ? 1 : 0) + (hat ? 1 : 0);
        private static int HeldCrate(GameSession session) => Enumerable.Range(SmallCrate, 3).FirstOrDefault(i => Equipment.HowMany(session, i) > 0);

        internal static async Task IssueAsync(GameSession session, bool exchange)
        {
            if (Quests.Log is not { } log || Quests.Book is not { } book || !log.Active(Daily)) return;
            var old = log.Doing().FirstOrDefault(r => IsOrder(r.QuestId));
            if (exchange)
            {
                if (old == null || old.Done.Count != 0 || !PlayerCriteria.Met($"Qt>{old.QuestId},7199", session.MapId)) return;
            }
            else if (old != null) return;

            bool forStar = !exchange && log.Active(Star) && log.Active(878);
            var choices = Pool(book, log.Level, forStar, old?.QuestId ?? 0)
                .Where(id => log.Run(id) == null || (log.Finished(id)
                    && book.Of(id)!.OpensAgain(log.Run(id)!.FinishedAt, QuestLog.Clock()))).ToArray();
            if (choices.Length == 0) return;
            int next = choices[Random.Shared.Next(choices.Length)];
            if (old != null)
            {
                // Exclude the outgoing job when evaluating the other jobs' mutual exclusions.
                await Quests.AbandonAttemptAsync(session, old.QuestId);
            }
            if (!await Quests.StartAsync(session, next)) return;

            if (Equipment.HowMany(session, Order) > 0) await QuestFollowers.TakeAsync(session.Stream, Order, 1);
            await QuestFollowers.GiveAsync(session.Stream, Order, 1);
            int boss = book.Of(next)!.Steps[0].Objectives[0].MonsterId;
            var dungeon = DungeonManager.All.Values.FirstOrDefault(d => d.Bosses.Contains(boss));
            if (dungeon != null)
            {
                DungeonKeyring.RestoreFreeEntry(session.State.CharacterId, dungeon.Id);
                await InventoryMessages.RefreshKeyringAsync(session);
            }
        }

        internal static async Task WonAsync(GameSession session)
        {
            int crate = Crate(Equipment.HowManyWorn(session, 8333) > 0, Equipment.HowManyWorn(session, 8334) > 0);
            if (await QuestFollowers.GiveAsync(session.Stream, crate, 1))
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, crate));
        }

        internal static async Task DeliveredAsync(GameSession session, int quest)
        {
            int crate = HeldCrate(session);
            if (crate == 0 || !await QuestFollowers.TakeAsync(session.Stream, crate, 1)) return;
            await QuestFollowers.TakeAsync(session.Stream, Order, 1);
            int quantity = crate - SmallCrate + 1;
            if (await QuestFollowers.GiveAsync(session.Stream, Present, quantity))
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, quantity, Present));

            // Only a fixed assignment earns a point. One delivery must never cascade
            // through all three objectives, even when the same boss is run again.
            if (Preparations.Contains(quest) && Quests.Log?.Active(Star) == true)
            {
                int point = Enumerable.Range(5387, 3).FirstOrDefault(id => !Quests.Log.ObjectiveDone(id));
                if (point != 0) await Quests.TickAsync(session, Star, point);
            }
        }
    }
}
