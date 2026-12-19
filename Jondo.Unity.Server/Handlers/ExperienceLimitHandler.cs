using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The limit on earned experience, set from the characteristics panel (see <see cref="ExperienceLimit"/>).
    ///
    ///   C  kts { f1: the percent }
    ///   S  hox { f1, f2, f4: the percent }       the character's experience settings, again
    ///
    /// Measured in the two captures «desde panel caracteristicas limitar experiencia obtenida»:
    /// 100 to 50 is kts 0832 and hox 086910692032, and back is kts 0864 and hox 086910692064. Nothing
    /// else goes; the kqy around them answer the heartbeat.
    /// </summary>
    public static class ExperienceLimitHandler
    {
        /// <summary>The kts: the limit is stored and the client told it, as the real server does.</summary>
        public static Task SetAsync(GameSession session, int percentage)
        {
            return session.SendAsync(Settings(ExperienceLimit.Set(session.CharacterId, percentage),
                                              CombatExperience.BonusPercent(session.State)));
        }

        /// <summary>
        /// The hox again when what he wears changed his experience bonus: the Dofus de la Fuente
        /// put on or taken off. The client's tooltips and sheet read the bonus from it alone.
        /// </summary>
        public static async Task BonusChangedAsync(GameSession session, int before)
        {
            int now = CombatExperience.BonusPercent(session.State);
            if (now == before) return;
            await session.SendAsync(Settings(ExperienceLimit.Of(session.CharacterId), now));
            Program.LogDebug($"[Experience] Bonus {before} % -> {now} % for character {session.CharacterId}.");
        }

        /// <summary>
        /// f2 − 100 of the hox, which the client keeps beside the experience bonus (eet +536). It is 5
        /// in every capture too; what it is, nothing in the client's tooltip says.
        /// </summary>
        private const int SecondBonusPercent = 5;

        /// <summary>
        /// The character's experience settings (hox): 100 + his experience bonus in f1 (see
        /// <see cref="CombatExperience.BonusPercent"/>, which the fights, quests and achievements
        /// pay), 100 + the other bonus in f2, and his limit in f4.
        /// </summary>
        internal static ServerExperienceModifierEvent Settings(int limit, int bonus = CombatExperience.CharacterBonusPercent)
            => new(ExperienceLimit.Full + bonus, ExperienceLimit.Full + SecondBonusPercent, limit);

    }
}
