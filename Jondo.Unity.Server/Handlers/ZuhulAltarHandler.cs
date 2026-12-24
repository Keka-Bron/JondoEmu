using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Zuhul's altar used (<see cref="ZuhulAltar"/>): the choice of reinforcements offered, the
    /// answer turned into alterations, and, when the fight on the summit is launched, one Revancha
    /// spent for each reinforcement every fighter bears.
    /// </summary>
    public static class ZuhulAltarHandler
    {
        /// <summary>The characters the altar's choice is open for.</summary>
        private static readonly ConcurrentDictionary<long, byte> _offered = new();

        /// <summary>
        /// An element used: when it is the altar of this world, the use is shown and the choice
        /// offered. Whether it was the altar.
        /// </summary>
        public static async Task<bool> OnUsedAsync(GameSession session, long mapId, int elementId)
        {
            if (!ZuhulAltar.Is(mapId, elementId)) return false;
            var choice = TravelData.ChoiceOf(ZuhulAltar.Choice);
            await session.SendAsync(InteractiveUseMessages.Started(session, elementId, QuestBinding.DefaultSkill));
            await session.SendAsync(InteractiveUseMessages.Ended(elementId));
            _offered[session.CharacterId] = 0;
            await session.SendAsync(ChoiceMessages.Offer(choice, several: true));
            Console.WriteLine($"[ZuhulAltar] The altar offers its reinforcements on {mapId}.");
            return true;
        }

        /// <summary>
        /// An answer to a choice: when the altar's is open for the character, the reinforcements
        /// chosen are put on (those whose Revancha is held) and the others taken off. Whether the
        /// answer was the altar's.
        /// </summary>
        public static async Task<bool> AnswerAsync(GameSession session, Jondo.Unity.Protocol.Game.ChoiceAnswerRequest answer)
        {
            long me = session.CharacterId;
            if (!_offered.ContainsKey(me)) return false;
            var choice = TravelData.ChoiceOf(ZuhulAltar.Choice);
            if (choice == null || ZuhulAltar.Chosen(choice, answer) is not { } chosen) return false;
            _offered.TryRemove(me, out _);
            using var context = SessionContext.Push(session);
            var (gain, lose) = ZuhulAltar.Settle(chosen, ZuhulAltar.Borne(me), gid => Equipment.HowMany(session, gid));
            foreach (int alteration in lose) await AlterationHandler.LoseAsync(session, alteration);
            foreach (int alteration in gain) await AlterationHandler.GainAsync(session, alteration);
            Console.WriteLine($"[ZuhulAltar] Reinforcements: +[{string.Join(",", gain)}] -[{string.Join(",", lose)}].");
            return true;
        }

        /// <summary>The choice closed without an answer.</summary>
        public static void Cancel(GameSession session) => _offered.TryRemove(session.CharacterId, out _);

        /// <summary>Whether the altar's choice is open for this character; for the tests.</summary>
        internal static bool IsOffered(long characterId) => _offered.ContainsKey(characterId);

        /// <summary>For the tests: forgets every open choice.</summary>
        internal static void Clear() => _offered.Clear();

        /// <summary>
        /// The fight on the summit launched, for one of the people in it, read from that person's session:
        /// each reinforcement their fighter bears spends its Revancha, won or lost; one with no
        /// Revancha left is taken off, its spell with it. Only fighters pay: whoever watches does not.
        /// </summary>
        public static async Task SpendAtLaunchAsync(GameSession session, FightInstance fight)
        {
            if (fight.RoleplayMapId != ZuhulAltar.Map) return;
            using var context = SessionContext.Push(session);
            long me = session.CharacterId;
            var fighter = fight.Azul.Concat(fight.Rojo).FirstOrDefault(f => f.Id == me && !f.IsMonster);
            if (fighter == null) return;
            var borne = ZuhulAltar.Borne(me);
            if (borne.Count == 0) return;
            var (spend, unpaid) = ZuhulAltar.AtLaunch(borne, gid => Equipment.HowMany(session, gid));
            var spent = new System.Collections.Generic.List<int>();
            var drop = unpaid.ToList();
            foreach (int item in spend)
            {
                if (await Equipment.TakeAsync(session, item, 1)) spent.Add(item);
                else drop.AddRange(ZuhulAltar.RevanchaOf.Where(p => p.Value == item).Select(p => p.Key));
            }
            foreach (int alteration in drop)
            {
                await AlterationHandler.LoseAsync(session, alteration);
                foreach (int spell in AlterationSpells.Of(alteration)) fighter.Buffs.QuitarActitud(spell);
            }
            Console.WriteLine($"[ZuhulAltar] The fight is launched: Revanchas [{string.Join(",", spent)}] spent" +
                              (drop.Count > 0 ? $", reinforcements [{string.Join(",", drop)}] taken off with none to spend." : "."));
        }
    }
}
