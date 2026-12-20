using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Sessions
{
    /// <summary>
    /// The achievement claim, the window and an emote, end to end through a real socket, against
    /// the frames the captures have for them.
    /// </summary>
    /// <remarks>
    /// The character is the one of the captures — 300000000001, account 60000001 — so that what
    /// comes out can be compared byte for byte with what the real server sent to it.
    /// </remarks>
    [Collection(CaptureCharacterSessions.Name)]
    public class ProgressionFlowTests
    {
        private const long Character = 300000000001;
        private const long Account = 60000001;

        private static bool Available
            => File.Exists(Paths.WorldDb) && File.Exists(Paths.AchievementsJson) && File.Exists(Paths.EmotesJson);

        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

        private static void Forget()
        {
            DatabaseManager.EnsureProgressionTables();
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                DELETE FROM CharacterAchievements WHERE CharacterId = $c;
                DELETE FROM CharacterAchievementCounters WHERE CharacterId = $c;
                DELETE FROM CharacterEmotes WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            command.ExecuteNonQuery();
        }

        /// <summary>A player connected through a loopback socket, in the world on a map of the Pandala route.</summary>
        private sealed class Connected : IAsyncDisposable
        {
            private readonly TcpListener _listener;
            private readonly TcpClient _client;
            private readonly TcpClient _server;

            public GameSession Player { get; }
            public NetworkStream ToClient { get; }
            public NetworkStream FromServer { get; }

            private Connected(TcpListener listener, TcpClient client, TcpClient server)
            {
                _listener = listener;
                _client = client;
                _server = server;
                ToClient = server.GetStream();
                FromServer = client.GetStream();

                Player = new GameSession(ToClient);
                Player.BindAccount(Account, 1);
                Player.State.CharacterId = Character;
                Player.State.CharacterName = "Test";
                Player.State.CharacterLevel = 200;
                Player.State.MapId = 207627266;
                Player.EnterWorld();
                SessionRegistry.Register(Player);
            }

            public static async Task<Connected> OpenAsync()
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
                var server = await listener.AcceptTcpClientAsync();
                return new Connected(listener, client, server);
            }

            /// <summary>
            /// The read in flight. Kept, because a read that is waited for and abandoned — which
            /// is what checking for silence does — still takes the next frame when it comes.
            /// </summary>
            private Task<byte[]>? _pending;

            private Task<byte[]> Read() => _pending ??= Jondo.Protocol.NetworkMessage.ReadFrameAsync(FromServer);

            private async Task<byte[]> NextFrameAsync()
            {
                var read = Read();
                var first = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(10)));
                Assert.True(first == read, "nothing arrived");
                _pending = null;
                return await read;
            }

            public async Task<byte[]> NextAsync(string opcode)
            {
                byte[] frame = await NextFrameAsync();
                byte[]? payload = ConnectionProtocol.ReadPayload(frame, opcode);
                Assert.True(payload != null, $"{opcode} was expected and {NetworkEnvelope.GetMessageTypeUrl(frame)} came");
                return payload!;
            }

            public async Task<GameEvent> NextEventAsync()
            {
                var frame = new GameCodec().Decode(await NextFrameAsync());
                Assert.Null(frame.Uid);
                return Assert.IsAssignableFrom<GameEvent>(frame.Content);
            }

            /// <summary>Nothing more arrives for a moment: a refusal is silence.</summary>
            public async Task NothingAsync()
            {
                var read = Read();
                var first = await Task.WhenAny(read, Task.Delay(TimeSpan.FromMilliseconds(400)));
                Assert.True(first != read, "something arrived where the capture has silence");
            }

            public ValueTask DisposeAsync()
            {
                SessionRegistry.Unregister(Player);
                _client.Dispose();
                _server.Dispose();
                _listener.Stop();
                return ValueTask.CompletedTask;
            }
        }

        [Fact]
        public async Task A_claim_pays_the_experience_and_closes_with_mfs_once()
        {
            if (!Available) return;
            Achievements.Load();
            Emotes.Load();
            Forget();

            try
            {
                await using var at = await Connected.OpenAsync();
                using (SessionContext.Push(at.Player))
                {
                    Achievements.LoadFrom(Character);
                    at.Player.State.Experience = ExperienceTable.LevelFloor(200);
                    at.Player.State.Achievements!.Restore(8992, claimed: false);

                    // Pandala route capture, frames 2643-2646: mga -1 then kub, kuf {545}, mfs.
                    // The base 520 with the character's 5 % bonus, as the capture pays it.
                    await Achievements.ClaimAsync(at.Player, -1);

                    await at.NextAsync(Op.Kub);
                    Assert.Equal(Hex("08a104"), await at.NextAsync(Op.Kuf));
                    Assert.Equal(Hex("100120a046"), await at.NextAsync(Op.Mfs));
                    Assert.Equal(ExperienceTable.LevelFloor(200) + 545, at.Player.State.Experience);

                    // Paid once: a second claim finds nothing owed and says nothing.
                    await Achievements.ClaimAsync(at.Player, 8992);
                    await at.NothingAsync();

                    Assert.Contains((8992, true), DatabaseManager.LoadAchievements(Character));
                }
            }
            finally
            {
                Forget();
            }
        }

        [Fact]
        public async Task Achievement_window_requests_dispatch_independently_in_world()
        {
            if (!Available) return;
            Achievements.Load();
            Forget();

            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, 207627266, enterWorld: false);
                using (SessionContext.Push(pipe.Session))
                {
                    Achievements.LoadFrom(Character);
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                    var almost = new AchievementsAlmostFinishedDetailedRequest();
                    var ranks = new AchievementsPioneerRanksRequest();
                    await pipe.DispatchAsync(almost, entry, 17);
                    await pipe.DispatchAsync(ranks, entry, 18);

                    // Ask for ranks first: neither request depends on its companion. Any
                    // premature reply above would precede this UID-zero response on the socket.
                    pipe.Session.EnterWorld();
                    await pipe.DispatchAsync(ranks, entry, 0);
                    Assert.Empty((await pipe.NextResponse<AchievementsPioneerRanksResponse>(0)).AchievementsPioneerRanks);
                    await pipe.DispatchAsync(almost, entry, 41);
                    await pipe.NextEvent<AchievementsAlmostFinishedDetailedEvent>();
                    await pipe.DispatchAsync(ranks, entry, -7);
                    Assert.Empty((await pipe.NextResponse<AchievementsPioneerRanksResponse>(-7)).AchievementsPioneerRanks);

                    await pipe.DispatchAsync(new AchievementsDetailedRequest(40), entry);
                    Assert.Equal(23, (await pipe.NextEvent<AchievementsDetailedEvent>()).Achievements.Count);
                    await pipe.Quiet();
                }
            }
            finally
            {
                Forget();
            }
        }

        [Fact]
        public async Task Ontoral_hands_over_today_s_offering_and_only_once_a_day()
        {
            if (!Available || !File.Exists(Paths.AlmanaxJson) || !File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            Achievements.Load();
            Almanax.Load();
            Forget();

            var clock = Almanax.Clock;
            Almanax.Clock = () => new DateTime(2026, 9, 26, 12, 0, 0);
            try
            {
                await using var at = await Connected.OpenAsync();
                using (SessionContext.Push(at.Player))
                {
                    at.Player.State.CharacterLevel = 50;
                    at.Player.State.MapId = 101450251;
                    QuestEngine.LoadFrom(Character);
                    Achievements.LoadFrom(Character);

                    // INFERRED: no capture visits the sanctuary. Ontoral Zo (NPC 1625) hands over the
                    // day's offering when told «Decirle que estás dispuesto a hacer una ofrenda»:
                    // quest 965, "PL>19&Ad=11", on 26 September. His other replies take nothing.
                    Assert.Equal(1625, Almanax.Giver);
                    at.Player.State.OpenDialogueNpcId = 1625;
                    await QuestEngine.OnReplyAsync(at.Player, 12047);
                    Assert.Null(QuestEngine.Log!.Run(965));
                    await AlmanaxOfferingHandler.ReplyAsync(at.ToClient, AlmanaxOfferingHandler.WillingToOffer);
                    // «Nueva misión» (lqn 54) goes before every ief of the tutorial capture.
                    await at.NextAsync(Op.Lqn);
                    Assert.Equal(new QuestStartedEvent(965), await at.NextEventAsync());
                    Assert.True(QuestEngine.Log!.Active(965));

                    // Once handed in, not again the same day.
                    Achievements.SetTally(Almanax.OfferingKind, 965, Almanax.DayKey(Almanax.Clock()));
                    Assert.Empty(QuestEngine.OfferedRightNowBy(1625, 101450251));
                    Assert.False(QuestEngine.CanBeTakenFrom(1625, 101450251, 966));
                }
            }
            finally
            {
                Almanax.Clock = clock;
                Almanax.Reset();
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", Character);
                try { command.ExecuteNonQuery(); } catch (SqliteException) { }
                Forget();
            }
        }

        /// <summary>
        /// «El año del dragón»: handed over with the offering, a page for each offering made while
        /// it is in hand, and the Dolmanax for the 365.
        /// </summary>
        [Fact]
        public async Task A_year_of_offerings_ends_in_the_Dolmanax()
        {
            if (!Available || !File.Exists(Paths.AlmanaxJson) || !File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            Achievements.Load();
            Almanax.Load();
            Wardrobe.Initialize();
            Titles.Initialize();
            Forget();

            void Clean()
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c; " +
                                      "DELETE FROM CharacterItems WHERE CharacterId = $c AND Gid IN (13344, 13345, 27399); " +
                                      "DELETE FROM CharacterTitles WHERE CharacterId = $c AND TitleId = 116;";
                command.Parameters.AddWithValue("$c", Character);
                try { command.ExecuteNonQuery(); } catch (SqliteException) { }
            }
            Clean();

            var clock = Almanax.Clock;
            Almanax.Clock = () => new DateTime(2026, 9, 26, 12, 0, 0);
            try
            {
                await using var at = await Connected.OpenAsync();
                using (SessionContext.Push(at.Player))
                {
                    at.Player.State.CharacterLevel = 50;
                    at.Player.State.MapId = 101450251;
                    QuestEngine.LoadFrom(Character);
                    Achievements.LoadFrom(Character);

                    // Read off the data: quest 954, 365 of item 13345.
                    Assert.Equal((954, 13345, 365), Almanax.Dragon);

                    // «Decirle que estás dispuesto a hacer una ofrenda»: the day's and the year's.
                    await AlmanaxOfferingHandler.ReplyAsync(at.ToClient, AlmanaxOfferingHandler.WillingToOffer);
                    Assert.True(QuestEngine.Log!.Active(965));
                    Assert.True(QuestEngine.Log!.Active(954));

                    // Today's offering made: one page.
                    foreach (var objective in QuestEngine.Book!.Of(965)!.Steps[0].Objectives)
                        await QuestEngine.TickAsync(at.Player, 965, objective.Id);
                    Assert.False(QuestEngine.Log!.Active(965));
                    Assert.Equal(1, Equipment.HowMany(at.Player, 13345));

                    // A year of them, brought to Ontoral: the pages go and the achievement is earned.
                    Assert.True(await Equipment.GiveAsync(at.Player, 13345, 363));
                    Assert.DoesNotContain(AlmanaxOfferingHandler.ShowThePages, AlmanaxOfferingHandler.Opening().Replies);
                    Assert.True(QuestEngine.Log!.Active(954));
                    Assert.True(await Equipment.GiveAsync(at.Player, 13345, 1));
                    await QuestEngine.OnTalkingToAsync(at.Player, 1625);
                    Assert.True(QuestEngine.Log!.Active(954));   // a hello hands nothing over
                    Assert.Contains(AlmanaxOfferingHandler.ShowThePages, AlmanaxOfferingHandler.Opening().Replies);
                    Assert.Equal(AlmanaxOfferingHandler.Proud,
                                 (await AlmanaxOfferingHandler.ReplyAsync(at.ToClient, AlmanaxOfferingHandler.ShowThePages)).Question);
                    at.Player.State.OpenDialogueMessage = AlmanaxOfferingHandler.Proud;
                    Assert.Equal(AlmanaxOfferingHandler.DolmanaxGiven,
                                 (await AlmanaxOfferingHandler.ReplyAsync(at.ToClient, AlmanaxOfferingHandler.Accept)).Question);
                    Assert.False(QuestEngine.Log!.Active(954));
                    Assert.Equal(0, Equipment.HowMany(at.Player, 13345));

                    // The client awards the Dolmanax through achievement 568, not twice via the
                    // quest hand-in and then the achievement's claimable reward.
                    const int DragonAchievement = 568;
                    Assert.Equal(0, Equipment.HowMany(at.Player, Almanax.Dolmanax));
                    Assert.True(Achievements.Log!.Has(DragonAchievement));
                    Assert.False(Achievements.Log.WasClaimed(DragonAchievement));
                    var payout = Achievements.Log.Payout(DragonAchievement, at.Player.State.CharacterLevel,
                        CombatExperience.CharacterBonusPercent);
                    Assert.Contains((Almanax.Dolmanax, 1), payout.Items);
                    Assert.Contains(116, payout.Titles);
                    long experienceBefore = at.Player.State.Experience;
                    long kamasBefore = at.Player.State.Kamas;

                    await Achievements.ClaimAsync(at.Player, DragonAchievement);
                    Assert.Equal(1, Equipment.HowMany(at.Player, Almanax.Dolmanax));
                    Assert.Equal(experienceBefore + payout.Experience, at.Player.State.Experience);
                    Assert.Equal(kamasBefore + payout.Kamas, at.Player.State.Kamas);
                    Assert.True(Achievements.Log.WasClaimed(DragonAchievement));
                    Assert.True(Titles.Knows(Character, 116));
                    Assert.Contains((DragonAchievement, true), DatabaseManager.LoadAchievements(Character));

                    // Duplicate network requests must not pay the item, XP or kamas again.
                    await Achievements.ClaimAsync(at.Player, DragonAchievement);
                    Assert.Equal(1, Equipment.HowMany(at.Player, Almanax.Dolmanax));
                    Assert.Equal(experienceBefore + payout.Experience, at.Player.State.Experience);
                    Assert.Equal(kamasBefore + payout.Kamas, at.Player.State.Kamas);
                }
            }
            finally
            {
                Almanax.Clock = clock;
                Almanax.Reset();
                Clean();
                Forget();
            }
        }

        [Fact]
        public async Task The_juggler_plays_for_the_map_and_a_second_one_too_soon_does_not()
        {
            if (!Available) return;
            Emotes.Load();
            Forget();

            try
            {
                await using var at = await ClientPipe.OpenAsync(Account, Character, 990_100_193, "Juggler");
                await using var peer = await ClientPipe.OpenAsync(60000193, 300000000193, at.Session.MapId, "Audience");
                using (SessionContext.Push(at.Session))
                {
                    Emotes.LoadFrom(Character);

                    // Not learned yet: silence, whatever the client asks.
                    await at.DispatchAsync(new EmotePlayRequest(29, false));
                    Assert.Equal(DateTime.MinValue, at.Session.State.LastEmoteUtc);

                    // Learned — as an achievement reward would teach it — and announced with khi.
                    Assert.True(await Emotes.LearnAsync(at.Session, 29));
                    Assert.Equal(new EmoteAddedEvent(29), await at.NextEvent<EmoteAddedEvent>());

                    await at.DispatchAsync(new EmotePlayRequest(29, false));
                    var played = new EmotePlayEvent(Character, 29, (int)Account, "AnimEmoteJuggle");
                    Assert.Equal(played, await at.NextEvent<EmotePlayEvent>());
                    Assert.Equal(played, await peer.NextEvent<EmotePlayEvent>());

                    // Sitting straight after is refused as the capture refuses it: no answer.
                    at.Session.State.LastEmoteUtc = DateTime.UtcNow;
                    await at.DispatchAsync(new EmotePlayRequest(1, false));
                    await at.Quiet();

                    Assert.Contains(29, DatabaseManager.LoadEmotes(Character));
                }
            }
            finally
            {
                Forget();
            }
        }

        /// <summary>
        /// An aura clicked in the attitudes is shown, not played: the character redrawn with it (jsn,
        /// its option f5 { f1 { f1 aura } }), and taken off with the next step --
        /// «Apariencias\utilizar aura de septango-luego cancelarla caminando un paso». The client's
        /// own khl (f2 set) shows only the main aura: it is how «Activer automatiquement mon aura
        /// de face» asks for it.
        /// </summary>
        [Fact]
        public async Task An_aura_from_the_attitudes_shows_until_the_next_step()
        {
            if (!Available) return;
            Emotes.Load();
            // The aura column comes with it, as the server starts: on CI's freshly unpacked base no
            // other test may have added it yet, and the aura saved below was lost in silence.
            Wardrobe.Initialize();
            const long Account = 8_900_000_042;
            const int Septango = 206;
            // A map of its own: on the shared street another test's look reaches the pipe first.
            long character = DatabaseManager.CreateCharacter(Account, 1, "Aura-Uno", 8, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 990_100_191, 200, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            bool Carries(GameRolePlayShowActorsEvent shown) => World.MapActorAssertions.Human(Assert.Single(shown.Actors))
                .Options.Any(option => option.OptionCase is HumanOptionCaseEmoteOption { Value.EmoteId: Septango });

            try
            {
                await using var pipe = await Jondo.Unity.Tests.Economy.ClientPipe.OpenAsync(Account, character, 990_100_191, "Aura-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    Emotes.LoadFrom(character);
                    // Owned already when the account is the server's administrator, who has them all.
                    if (await Emotes.LearnAsync(pipe.Session, Septango)) await pipe.NextEvent<EmoteAddedEvent>();
                    Assert.Contains(Septango, pipe.Session.State.Emotes);

                    // The client's own, f2 set: it draws that one itself, and nothing is shown for it.
                    await pipe.DispatchAsync(new EmotePlayRequest(Septango, true));
                    Assert.Equal(Wardrobe.None, Wardrobe.ShownBy(character));

                    // Clicked: the character with the aura.
                    await pipe.DispatchAsync(new EmotePlayRequest(Septango, false));
                    Assert.True(Carries(await pipe.NextEvent<GameRolePlayShowActorsEvent>()));

                    // A step: without it.
                    await SlotLookHandler.OnMovingAsync(pipe.Session);
                    Assert.False(Carries(await pipe.NextEvent<GameRolePlayShowActorsEvent>()));

                    // Once it is the main aura, the client's own khl facing the screen shows it.
                    Wardrobe.SaveAura(character, Septango);
                    await pipe.DispatchAsync(new EmotePlayRequest(Septango, true));
                    Assert.Equal(Septango, Wardrobe.ShownBy(character));
                    Assert.True(Carries(await pipe.NextEvent<GameRolePlayShowActorsEvent>()));
                }
            }
            finally
            {
                Wardrobe.StopShowing(character);
                Wardrobe.SaveAura(character, Wardrobe.None);
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }
    }
}
