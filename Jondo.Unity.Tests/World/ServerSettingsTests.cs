using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The server's settings, as its Settings window saves them: the bonuses, the caps, the raid's
    /// minimum and Hardcore's monsters. At their defaults they leave the game as it is.
    /// </summary>
    [Collection("guild raids")]
    public class ServerSettingsTests
    {
        [Fact]
        public void Bonuses_and_caps_leave_the_game_alone_at_zero()
        {
            Assert.Equal(1000, ServerSettings.WithBonus(1000, 0));
            Assert.Equal(1500, ServerSettings.WithBonus(1000, 50));
            Assert.Equal(3000, ServerSettings.WithBonus(1000, 200));

            Assert.Equal(10.0, ServerSettings.ChanceWithBonus(10.0, 0));
            Assert.Equal(15.0, ServerSettings.ChanceWithBonus(10.0, 50));
            Assert.Equal(100.0, ServerSettings.ChanceWithBonus(80.0, 100));    // never over certainty

            Assert.Equal(14, ServerSettings.Capped(14, 0));
            Assert.Equal(12, ServerSettings.Capped(14, 12));
            Assert.Equal(9, ServerSettings.Capped(9, 12));
        }

        /// <summary>The raid's minimum from the settings, between one and the raid's maximum; 0 is the game's.</summary>
        [Fact]
        public void The_settings_set_the_raid_s_minimum()
        {
            var abyss = GuildRaidCatalogue.Of(Raids.Gigalodon);
            try
            {
                ServerSettings.UseForTests(new ServerSettings());
                Assert.Equal(8, GuildRaidBoard.MinPlayersOf(abyss));
                ServerSettings.UseForTests(new ServerSettings { RaidMinPlayers = 2 });
                Assert.Equal(2, GuildRaidBoard.MinPlayersOf(abyss));
                ServerSettings.UseForTests(new ServerSettings { RaidMinPlayers = 40 });
                Assert.Equal(12, GuildRaidBoard.MinPlayersOf(abyss));
            }
            finally
            {
                ServerSettings.UseForTests(new ServerSettings());
            }
        }

        /// <summary>Files saved before there was an Epic mode have the usual number written: turned on later, the client's Epic screens need theirs.</summary>
        [Theory]
        [InlineData("{\"ServerId\":290}", true)]
        [InlineData("{}", true)]
        [InlineData("{\"ServerId\":291}", false)]
        public void The_usual_server_number_is_no_choice_when_a_server_turns_epic(string file, bool follows)
        {
            var settings = ServerSettings.Read(file);
            int before = settings.ServerId;
            settings.EpicServer = new EpicSettings { Enabled = true };
            Assert.Equal(follows ? new ServerSettings { EpicServer = new EpicSettings { Enabled = true } }.ServerId : before, settings.ServerId);
        }

        /// <summary>Whoever signs up gets an account that can be used at once, unless the owner of the server says otherwise.</summary>
        [Theory]
        [InlineData("{}", true)]
        [InlineData("{\"NewAccountsActive\":true}", true)]
        [InlineData("{\"NewAccountsActive\":false}", false)]
        public void The_settings_say_whether_a_new_account_is_active(string file, bool active)
        {
            if (!System.IO.File.Exists(Paths.WorldDb)) return;
            string login = "new" + Guid.NewGuid().ToString("N")[..12];
            try
            {
                ServerSettings.UseForTests(ServerSettings.Read(file));
                string body = System.Text.Json.JsonSerializer.Serialize(new { usuario = login, clave = "a-password-1", apodo = login });
                var answer = System.Text.Json.JsonDocument.Parse(ControlApi.Responder(ControlApi.Prefijo + "crear-cuenta", "POST", body)!.Value.Json).RootElement;
                Assert.True(answer.GetProperty("bien").GetBoolean(), answer.ToString());
                Assert.Equal(active, answer.GetProperty("activo").GetBoolean());
                Assert.Equal(active, DatabaseManager.IsAccountActive(DatabaseManager.AccountIdOf(login)));
            }
            finally
            {
                ServerSettings.UseForTests(new ServerSettings());
                using var db = new Microsoft.Data.Sqlite.SqliteConnection(Paths.AuthConnectionString);
                db.Open();
                using var clean = db.CreateCommand();
                clean.CommandText = "DELETE FROM Accounts WHERE Login = $login;";
                clean.Parameters.AddWithValue("$login", login);
                clean.ExecuteNonQuery();
            }
        }

        /// <summary>Hardcore draws every monster at twice its size: scale 200 in the look's f5.</summary>
        [Fact]
        public void Hardcore_monsters_are_twice_as_big()
        {
            var normal = ProtoMessage.Parse(ConnectionProtocol.MonsterLook("{1003}", false).Build()).Fields.ToList();
            var hardcore = ProtoMessage.Parse(ConnectionProtocol.MonsterLook("{1003}", true).Build()).Fields.ToList();
            Assert.DoesNotContain(normal, f => f.FieldNumber == 5);
            var scale = hardcore.Single(f => f.FieldNumber == 5);
            Assert.Equal(new byte[] { 0xC8, 0x01 }, scale.BytesValue);      // packed 200
        }

        /// <summary>The haven bag lottery is on unless the settings turn it off, also from a file older than the setting.</summary>
        [Fact]
        public void The_haven_bag_lottery_is_on_unless_turned_off()
        {
            Assert.True(new ServerSettings().HavenBagLottery);
            Assert.True(ServerSettings.Read("{\"Hardcore\": false}").HavenBagLottery);
            Assert.False(ServerSettings.Read("{\"HavenBagLottery\": false}").HavenBagLottery);
        }

        /// <summary>
        /// Turned off, the machine answers as the captured refusal does: iwn, then jbs with the reason
        /// in f3 and no prize, and nothing new in the bag.
        /// </summary>
        [Fact]
        public async Task The_lottery_turned_off_refuses_and_gives_nothing()
        {
            const long mapId = 8_830_000_010, account = 8_830_000_011, character = 8_830_100_010;
            const int element = 516925;
            await using var pipe = await Jondo.Unity.Tests.Economy.ClientPipe.OpenAsync(account, character, mapId, "Gambler");
            try
            {
                ServerSettings.UseForTests(new ServerSettings { HavenBagLottery = false });
                using (SessionContext.Push(pipe.Session))
                {
                    int before = Equipment.All(pipe.Session).Count();
                    await LotteryHandler.DrawAsync(pipe.Session, element, Lottery.Skill);
                    Assert.Equal(new Game.InteractiveUsedEvent(true, element, 0, Lottery.Skill, character),
                        await pipe.NextEvent<Game.InteractiveUsedEvent>());
                    var refusal = await pipe.NextEvent<Game.HavenBagLotteryResultEvent>();
                    Assert.Equal(Game.DailyLotteryResult.HavenBagDailyLotteryAlreadyUsed, refusal.Result);
                    Assert.Null(refusal.PrizeItemUid);
                    Assert.Equal(before, Equipment.All(pipe.Session).Count());
                }
            }
            finally
            {
                ServerSettings.UseForTests(new ServerSettings());
            }
        }

        /// <summary>Two settings differ only in what changes the game, not in the window's language.</summary>
        [Fact]
        public void The_window_s_language_needs_no_restart()
        {
            var a = new ServerSettings { WindowLanguage = "es" };
            var b = new ServerSettings { WindowLanguage = "fr" };
            Assert.False(a.DiffersFrom(b));
            b.Hardcore = true;
            Assert.True(a.DiffersFrom(b));
        }
    }
}
