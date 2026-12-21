using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    // DPLN «Le pari de Minawax». The two native 24-hour alterations survive
    // reconnects. Only defeated group members count, never summons or allies.
    internal static class Minawax
    {
        private sealed class History
        {
            public bool Moved, Slowed, Punched;
        }

        private static readonly ConditionalWeakTable<Fighter, History> Targets = new();

        public static void Move(Fighter target, Fighter source)
        {
            if (source.TeamId == 0 && target.TeamId == 1) Targets.GetOrCreateValue(target).Moved = true;
        }

        public static void Slow(Fighter target, Fighter source)
        {
            if (source.TeamId == 0 && target.TeamId == 1) Targets.GetOrCreateValue(target).Slowed = true;
        }

        public static void Death(Fighter target, Fighter? killer, bool melee)
        {
            if (target.TeamId != 1 || killer is not { TeamId: 0, IsCharacter: true } || !melee) return;
            if (!Equipment.WornOf(SessionContext.Current, killer.Id).Any(x => x.Slot == Equipment.WeaponSlot))
                Targets.GetOrCreateValue(target).Punched = true;
        }

        private static int Roll(GameSession session, int first, int count) =>
            Enumerable.Range(first, count).FirstOrDefault(id => Alterations.Has(session.CharacterId, id));

        public static async Task ThrowAsync(GameSession session, long reply)
        {
            if (Quests.Log?.Active(2501) != true) return;
            if (reply == 74773 && Roll(session, 529, 10) == 0)
                await AlterationHandler.GainAsync(session, Random.Shared.Next(529, 539));
            if (reply == 74772 && Roll(session, 529, 10) != 0 && Roll(session, 539, 5) == 0)
                await AlterationHandler.GainAsync(session, Random.Shared.Next(539, 544));
        }

        public static async Task ClearAsync(GameSession session)
        {
            foreach (int id in Enumerable.Range(529, 15))
                if (Alterations.Has(session.CharacterId, id)) await AlterationHandler.LoseAsync(session, id);
        }

        // INFERRED from the native subareas and the ten region descriptions.
        internal static int Region(int area) => area switch
        {
            48 or 49 => 529,
            46 => 530,
            53 or 54 or 55 or 57 or 59 or 64 or 65 or 68 or 75 or 76 or 77 or 80 or 81 or 82 or 83 or 85 or 87 or 88 => 531,
            78 or 79 => 532,
            0 or 3 or 5 or 6 or 7 or 8 or 11 or 12 or 15 or 18 or 26 or 28 or 45 or 63 => 533,
            2 => 534,
            1 => 535,
            93 => 536,
            30 or 50 or 51 or 62 or 69 or 86 or 95 => 537,
            61 => 538,
            _ => 0
        };

        public static async Task WonAsync(GameSession session, FightInstance fight)
        {
            if (Quests.Log?.Active(2501) != true || !Quests.Log.ObjectiveDone(19144)) return;
            int missing = 10 - Equipment.HowMany(session, 30169);
            if (missing <= 0) return;
            long map = fight.RoleplayMapId == 0 ? session.State.MapId : fight.RoleplayMapId;
            int wanted = Roll(session, 529, 10);
            if (wanted == 0 || wanted != Region(Interactives.AreaOfSubArea(DatabaseManager.SubAreaOfMap(map)))) return;
            int rule = Roll(session, 539, 5);
            bool wholeTeam = rule switch
            {
                539 => Equipment.Worn(session) == 0 && Equipment.InSlot(session, Equipment.CompanionSlot) == null
                       && fight.Azul.Any(f => f.Id == session.CharacterId && f.IsAlive),
                542 => fight.Azul.Where(f => f.IsCharacter && !f.EsInvocado && !f.IsCompanion)
                           .GroupBy(f => f.Breed).All(g => g.Count() == 1),
                _ => false
            };
            bool Qualified(Fighter f) => wholeTeam || (Targets.TryGetValue(f, out var h) &&
                (rule == 540 && h.Moved || rule == 541 && h.Slowed || rule == 543 && h.Punched));
            int won = fight.Rojo.Count(f => f.BeatenAsGroupMember && f.MonsterId > 0 && Qualified(f));
            if (won > 0) await Equipment.GiveAsync(session, 30169, Math.Min(missing, won));
        }
    }
}
