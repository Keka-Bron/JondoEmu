using System.Collections.Generic;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Watches a fight finish and counts what the achievements count: every monster beaten, and
    /// every monster beaten in a fight where a challenge was won.
    /// </summary>
    /// <remarks>
    /// Hooked in beside <see cref="ChallengeWatcher"/> and <see cref="QuestWatcher"/>, after both,
    /// because there is one place a fight really ends and the challenge verdicts have to be in by
    /// then: "Vencer a los siguientes monstruos superando un reto" — 1,887 objectives written as
    /// <c>Ef&gt;monster,0</c> — needs to know whether one was won.
    ///
    /// The same three rules as the quest watcher: summons do not count, the monster is the
    /// template and never the fighter, and losing counts for nothing.
    /// </remarks>
    public static class AchievementWatcher
    {
        public static void FightEnded(GameSession session, FightInstance fight, bool won)
        {
            // A dream's fight: its fragments, won or with the Fin du rêve's waves down, and what
            // it beat, at its intensity.
            if (fight.Reglas is IvoryTrial trial)
            {
                if (won) trial.Credit(session.CharacterId);
                return;
            }
            using var context = SessionContext.Push(session); // Legacy achievement counters and quest hooks.
            CountTheDream(fight, won);

            // Only a real fight against monsters: a duel, the Koliseo and a training session at
            // the kanojedo hand out nothing, and beating a practice puch is not beating a monster.
            if (!won || !fight.Reglas.ReparteBotin) return;

            var beaten = new Dictionary<int, int>();
            foreach (var monster in fight.Rojo)
            {
                if (!monster.BeatenAsGroupMember) continue;
                if (monster.MonsterId <= 0) continue;

                beaten.TryGetValue(monster.MonsterId, out int already);
                beaten[monster.MonsterId] = already + 1;
            }

            if (beaten.Count == 0) return;

            // A colour dungeon's room leaves a puddle of the colour beaten, and its boss room
            // forgets them (the Gelatinous Dimension, DungeonPuddles).
            DungeonPuddles.AfterAWin(session.CharacterId, fight.RoleplayMapId, beaten);

            TemporisWaves.Won(fight.RoleplayMapId, beaten);
            bool atLeastPlayerLevel = Achievements.HighLevelChallengeGroup(
                ChallengeHandler.GroupLevel(fight), session.State.CharacterLevel);
            IvoryColumns.Won(fight.RoleplayMapId, beaten);
            // La Source's adventure mode counts its own monsters beaten (Eb, Ek).
            // Expedition variants can use the regular boss ID. Keep general monster
            // progress, but never award the ordinary dungeon's victory for this map.
            bool dungeon = DungeonManager.IsRoom(fight.RoleplayMapId) && !Expeditions.IsExpeditionRoom(fight.RoleplayMapId);
            Achievements.AfterFight(beaten, dungeon,
                                    ChallengeWatcher.WonIn(fight), atLeastPlayerLevel,
                                    AdventureMode.IsAdventureMap(fight.RoleplayMapId));
        }

        /// <summary>
        /// The Infinite Dreams' achievements: the dream fragments a fight paid (ET), and the same
        /// without a Draconiros arena used (EY), without a fountain bought from (EW) or neither (EZ);
        /// the monsters (Et) and dungeon guardians (Ez) beaten -- all at the dream's intensity.
        /// </summary>
        private static void CountTheDream(FightInstance fight, bool won)
        {
            var pay = DreamHandler.PayOf(fight, won);
            var dream = pay == null ? null : DreamHandler.DreamOf(fight);
            if (pay == null || dream == null) return;

            int monsters = 0, guardians = 0;
            if (won)
            {
                foreach (var monster in fight.Rojo)
                {
                    if (!monster.BeatenAsGroupMember || monster.MonsterId <= 0) continue;
                    monsters++;
                    if (DungeonManager.IsBoss(monster.MonsterId)) guardians++;
                }
            }
            Achievements.AfterDream(pay.Difficulty, monsters, guardians, pay.Fragments, dream.SpentSands, dream.BoughtAtFountain);
        }
    }
}
