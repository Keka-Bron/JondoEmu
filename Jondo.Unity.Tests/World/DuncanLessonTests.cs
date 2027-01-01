using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.Tests.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Duncan, behind the boss of the Blacksmiths' dungeon (issue 557, dungeon 21), teaches the weapon mastery to
    /// whoever asks him and lets them out. An administrator has every spell already, and learns nothing from him.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class DuncanLessonTests
    {
        private const long Character = 8_900_193_902, ExitRoom = 87297539, Entrance = 88086786;
        private const int Duncan = 2030, WeaponMastery = 3506, Ask = 17189, Leave = 17188;

        [Fact]
        public async Task Duncan_teaches_an_ordinary_player_his_weapon_mastery_and_lets_him_out()
        {
            DatabaseManager.EnsureProgressionTables();
            LearnedSpells.Of(Character);   // on a new base nobody has made its table yet
            Clean();
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            Interactives.Initialize();
            Npcs.Initialize();
            DungeonManager.Initialize();
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, ExitRoom);
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 60;
                QuestEngine.LoadFrom(Character);
                Assert.False(AdminSpells.Para(SessionContext.Current!.AccountId));
                Assert.DoesNotContain(WeaponMastery, LearnedSpells.OfSession());

                var duncan = Assert.Single(Npcs.OnMap(ExitRoom), n => n.NpcId == Duncan);
                await NpcHandler.InteractAsync(pipe.Session,
                    new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, ExitRoom, (int)duncan.ContextualId));
                Assert.Contains((long)Ask, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new(Ask));
                Assert.Contains(WeaponMastery, LearnedSpells.OfSession());
                Assert.Equal(1, Kept());

                Assert.Contains((long)Leave, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new(Leave));
                Assert.Equal(Entrance, pipe.Session.State.MapId);
            }
            finally { Clean(); }
        }

        private static long Kept()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM CharacterLearnedSpells WHERE CharacterId=$c AND SpellId=$s";
            command.Parameters.AddWithValue("$c", Character);
            command.Parameters.AddWithValue("$s", WeaponMastery);
            return (long)command.ExecuteScalar()!;
        }

        private static void Clean()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM CharacterLearnedSpells WHERE CharacterId=$c";
            command.Parameters.AddWithValue("$c", Character);
            command.ExecuteNonQuery();
        }
    }
}
