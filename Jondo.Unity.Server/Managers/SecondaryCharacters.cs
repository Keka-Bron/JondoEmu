using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The experience of a character who is not his account's highest: x2 with one character above
    /// him on the same server, x3 with two, x4 with three or more.
    /// </summary>
    /// <remarks>
    /// The client says the rule in its own texts (Translations 1095146: «maximum bonus: x 4») and
    /// shows it on the character list, on the end screen («Experience bonus: x{0}», the
    /// ReRollExperienceMultiplier of each row) and in the experience bar («ui.banner.xpBonus», the
    /// ServerExperienceModifierEvent).
    ///
    /// Read off the captures:
    ///   - an account with characters of levels 354, 236, 210 and 165: their rows say 1, 2, 3 and 4.
    ///     So the levels are the whole ones, Omega included, and only the ones above count;
    ///   - a level 1 beside a level 173 enters the world with 210 and 210 in the modifier event,
    ///     where an account's highest has 105: the bonuses multiply, 2 x 1.05;
    ///   - achievement 423 pays a x2 character 109: 51.9 x 2.1.
    ///
    /// What it raises, by the devblog that announced it: every gain of the character's own -- fights,
    /// quests, Kolossium, scrolls --, and neither the guild's nor the mounts'. The jobs are not named,
    /// so they stay as they are.
    /// </remarks>
    public static class SecondaryCharacters
    {
        public const int HighestMultiplier = 4;

        /// <summary>What a character of that level multiplies his experience by, beside the others of his account.</summary>
        public static int Multiplier(int level, IEnumerable<int> others)
            => Math.Min(HighestMultiplier, 1 + others.Count(other => other > level));

        /// <summary>
        /// The whole of it for somebody: one more per higher character of his account, and on an Epic
        /// server -- where the first is off unless its settings say otherwise -- what catching up after a death adds to that (<see cref="EpicMode.CatchUpExtra"/>).
        /// </summary>
        public static int Multiplier(SessionState state)
            => (EpicMode.SecondaryBonus ? Multiplier(state.CharacterLevel, state.AccountLevels.Values) : 1)
            + EpicMode.CatchUpExtra(state.CharacterId, state.CharacterLevel);

        /// <summary>The multiplier of somebody in the world; 1 for who is not.</summary>
        public static int MultiplierOf(long characterId)
            => SessionRegistry.FindByCharacter(characterId) is { } session ? Multiplier(session.State) : 1;

        /// <summary>Some experience of the character's own that has no other bonus: a scroll's, the Kolossium's.</summary>
        public static long WithMultiplier(long experience, SessionState state) => experience * Multiplier(state);

        /// <summary>The levels of the other characters of his account on his server, by character.</summary>
        internal static Dictionary<long, int> OthersOf(SqliteConnection connection, long characterId)
        {
            var levels = new Dictionary<long, int>();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT o.Id, o.Level FROM Characters me
                JOIN Characters o ON o.AccountId = me.AccountId AND o.Id <> me.Id
                     AND COALESCE(o.ServerId, $server) = COALESCE(me.ServerId, $server)
                WHERE me.Id = $id;";
            command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$server", DatabaseManager.DefaultServerId);
            using var reader = command.ExecuteReader();
            while (reader.Read()) levels[reader.GetInt64(0)] = reader.GetInt32(1);
            return levels;
        }

        /// <summary>
        /// A character's level changed: his own bonus is told again if he caught another one up, and
        /// the characters of his account who are in the world with him count him at his new level.
        /// </summary>
        /// <param name="before">His <see cref="CombatExperience.BonusPercent"/> before the level.</param>
        public static async Task LevelChangedAsync(GameSession session, int before)
        {
            await ExperienceLimitHandler.BonusChangedAsync(session, before);
            foreach (var other in SessionRegistry.InWorld())
            {
                if (other == session || other.AccountId != session.AccountId || other.ServerId != session.ServerId
                    || !other.State.AccountLevels.ContainsKey(session.CharacterId)) continue;
                int had = CombatExperience.BonusPercent(other.State);
                other.State.AccountLevels[session.CharacterId] = session.State.CharacterLevel;
                await ExperienceLimitHandler.BonusChangedAsync(other, had);
            }
        }
    }
}
