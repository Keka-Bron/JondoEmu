using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The Gigalodón's salt deposits: crystals on its floors that give a salt of the depths each
    /// to the raid's shared pool, and grow back in five to ten minutes (the guides).
    /// </summary>
    /// <remarks>
    /// The client names the pieces: interactive type 464 is "Sal de las profundidades" and skill
    /// 470 is "Recolectar sal de las profundidades", of job 1 (anyone), giving item 32464 with the
    /// pickaxe's animation. Which graphic stands for them is the server's to say, and no capture
    /// enters a raid: they are graphic 6943, a crystal cluster whose animation cracks it open --
    /// what a pickaxe does -- and the one interactive of the floors spread over them in numbers,
    /// 23 deposits drawn 34 times across 25 maps on floors -1 to -5. A crystal reaching
    /// across the border shares its harvest and regrowth with the copy on the next map.
    ///
    /// The salt is the raid's, not the gatherer's: it goes into the pool the luminomachines burn,
    /// the same one the monsters' salt goes into.
    /// </remarks>
    public static class GuildRaidSaltDeposits
    {
        /// <summary>The deposits' graphic in the client's maps.</summary>
        public const int DepositGfx = 6943;

        /// <summary>The client's interactive type "Sal de las profundidades".</summary>
        public const int DepositType = 464;

        /// <summary>The client's skill "Recolectar sal de las profundidades".</summary>
        public const int GatherSkill = 470;

        /// <summary>What a deposit gives, and how soon it is back (the guides).</summary>
        public const int SaltPerDeposit = 1;
        public static readonly TimeSpan FewestRegrowth = TimeSpan.FromMinutes(5);
        public static readonly TimeSpan MostRegrowth = TimeSpan.FromMinutes(10);

        /// <summary>The deposits on the abyss's floors, as gatherable resources.</summary>
        public static List<Resources.Resource> Read()
        {
            var deposits = new List<Resources.Resource>();
            var abyss = Raids.Of(Raids.Gigalodon);
            if (abyss == null) return deposits;

            var (job, item, level) = SkillOf(GatherSkill);
            foreach (int subArea in abyss.Floors)
            foreach (long mapId in DatabaseManager.MapsOfSubArea(subArea))
            foreach (var element in Interactives.ElementsOf(mapId))
            {
                if (element.Gfx != DepositGfx || element.Cell == 0) continue;
                deposits.Add(new Resources.Resource
                {
                    MapId = mapId,
                    ElementId = element.Id,
                    Cell = element.Cell,
                    Gfx = element.Gfx,
                    Type = DepositType,
                    SkillId = GatherSkill,
                    JobId = job,
                    ItemId = item,
                    LevelMin = level,
                    HomeMapId = element.HomeMapId,
                    HomeCell = element.HomeCell,
                    HomeDx = element.HomeDx,
                    HomeDy = element.HomeDy,
                });
            }
            return deposits;
        }

        /// <summary>A skill's job, the item it gathers and the level it asks, from the client's catalogue.</summary>
        private static (int Job, int Item, int Level) SkillOf(int skill)
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT ParentJobId, GatheredResourceItem, LevelMin FROM Skills WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", skill);
                using var reader = command.ExecuteReader();
                if (reader.Read()) return (reader.GetInt32(0), reader.GetInt32(1), Math.Max(1, reader.GetInt32(2)));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Raids] Could not read skill {skill}: {ex.Message}");
            }
            return (1, Luminomachine.SaltItem, 1);
        }

        public static bool IsDeposit(Resources.Resource resource)
            => resource != null && resource.Type == DepositType && resource.SkillId == GatherSkill;

        // The crystal at [2,6] stands in the water. Its eight neighbours are
        // all blocked in the client. A normal click uses it from the bank,
        // three steps away. Only those three cells lie this close to it.
        internal static bool OnBank(Resources.Resource resource, int cell)
            => resource.MapId == 239080200 && resource.ElementId == 541656
                && !resource.IsCopy && IsDeposit(resource) && cell is 462 or 463 or 464;

        /// <summary>How long a gathered deposit takes to grow back: five to ten minutes.</summary>
        public static TimeSpan Regrowth(Random dice)
            => FewestRegrowth + TimeSpan.FromSeconds(dice.Next(0, (int)(MostRegrowth - FewestRegrowth).TotalSeconds + 1));

        // The Salt achievement (9054) is for the shared stock shown on the raid
        // panel. Count its actual snapshot, including earlier spending. A guild
        // member following the panel from outside the raid does not participate.
        internal const int SaltMark = 99018300;

        internal static long[] EligibleForSalt(RaidInstance raid, IReadOnlyDictionary<int, int> variables)
            => raid.Running && raid.RaidId == Raids.Gigalodon
                && variables.TryGetValue(Luminomachine.SaltVariable, out int salt) && salt >= 100
                ? raid.Members.ToArray() : Array.Empty<long>();

        internal static async Task CreditSaltAsync(long id)
        {
            var member = SessionRegistry.FindByCharacter(id);
            if (member == null)
            {
                DatabaseManager.RememberElement(id, SaltMark);
                return;
            }

            // Do not wait for another player's turn while holding the gatherer's
            // (or a shared fight). Persist a busy participant's mark before deferring.
            if (member == SessionContext.Current)
                await MarkAsync(member, id);
            else
            {
                using var turn = await member.TryEnterTurnAsync(TimeSpan.Zero);
                if (turn != null) await MarkAsync(member, id);
                else
                {
                    DatabaseManager.RememberElement(id, SaltMark);
                    _ = AfterTurnAsync(member, id);
                }
            }
        }

        private static async Task AfterTurnAsync(GameSession member, long id)
        {
            try
            {
                using var turn = await member.EnterTurnAsync();
                await MarkAsync(member, id);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Raids] Could not announce the saved salt achievement to {id}: {ex.Message}");
            }
        }

        private static async Task MarkAsync(GameSession member, long id)
        {
            if (member.CharacterId != id || !member.IsInWorld || SessionRegistry.FindByCharacter(id) != member)
            {
                DatabaseManager.RememberElement(id, SaltMark);
                return;
            }
            // Whoever was away when it was earned has the mark and not the achievement: the next deposit tells them.
            if (member.State.ElementsUsed.Add(SaltMark)) DatabaseManager.RememberElement(id, SaltMark);
            await Achievements.AfterMarkAsync(member, SaltMark);
        }

        /// <summary>A deposit's salt into the pool of the gatherer's raid. False outside one.</summary>
        public static bool IntoThePool(long characterId, int salt)
        {
            var raid = GuildRaidManager.RaidOf(characterId);
            if (raid == null || raid.RaidId != Raids.Gigalodon || salt <= 0) return false;
            raid.Add(RaidInstance.SaltVariable, salt);
            return true;
        }
    }
}
