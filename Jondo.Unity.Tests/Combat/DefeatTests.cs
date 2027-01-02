using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// What losing a fight against monsters costs, against the four defeats of the captures: the
    /// energy, half the life, the message, and the way back beside the save point's zaap.
    /// </summary>
    // Asks the dream's maps (a defeat in a dream costs nothing), which the dream tests share.
    [Collection("MapManager")]
    public class DefeatTests
    {
        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

        // ─── The numbers ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The level 354 -- a 200 with Omega 154 -- loses 2,000 each time (10 × 200), and the
        /// last 1,000 lose 999: the gauge stops at one.
        /// </summary>
        [Theory]
        [InlineData(354, 10000, 2000)]   // ruta muy larga zonas pandala-sidimote: 10000 -> 8000
        [InlineData(354, 5000, 2000)]    // entrar a combate-cerrar juego: 5000 -> 3000
        [InlineData(354, 3000, 2000)]    // submarino steamer-...-dopeul-perder: 3000 -> 1000
        [InlineData(354, 1000, 999)]     // vestigio de zaap-...-abandonar: 1000 -> 1
        [InlineData(354, 1, 0)]
        [InlineData(50, 10000, 500)]     // "10 veces su nivel", Translations 1156704
        [InlineData(1, 10000, 10)]
        public void The_energy_a_defeat_costs(int level, int energy, int lost)
        {
            Assert.Equal(lost, DefeatPenalty.EnergyLost(level, energy));
        }

        /// <summary>Half the maximum missing: 576 of 1,153 in four defeats, 3,096 of 6,192 in Pandala.</summary>
        [Theory]
        [InlineData(1153, 576)]
        [InlineData(6192, 3096)]
        public void Half_the_life_missing(int maxLife, int missing)
        {
            Assert.Equal(missing, DefeatPenalty.MissingLifeAfter(maxLife));
        }

        /// <summary>"Has perdido 2000 puntos de energía." and "... 999 ...", byte for byte.</summary>
        [Fact]
        public void The_message_is_the_capture_s()
        {
            // Pandala 8829, the Dopeul 2496, "entrar a combate-cerrar juego" 293.
            Assert.Equal(Hex("1022220432303030"),
                         ConnectionProtocol.BuildSystemMessage(InfoMessages.EnergyLost, "2000"));
            // The anomaly, 767.
            Assert.Equal(Hex("10222203393939"),
                         ConnectionProtocol.BuildSystemMessage(InfoMessages.EnergyLost, "999"));
        }

        // ─── Who pays ────────────────────────────────────────────────────────────────────────

        [Fact]
        public void Only_a_fight_against_monsters_costs()
        {
            if (MapManager.GetMapInfo(TutorialCombatGate.GobballMap) == null) MapManager.Initialize();
            Assert.True(FightRules.ContraMonstruos.DefeatCosts);
            Assert.False(FightRules.Desafio.DefeatCosts);
            Assert.False(FightRules.Koliseo.DefeatCosts);
            Assert.False(FightRules.Entrenamiento.DefeatCosts);

            Assert.True(FightHandler.DefeatCostsIn(new FightInstance(1, 120195585)));
            Assert.False(FightHandler.DefeatCostsIn(new FightInstance(2, 120195585) { Reglas = FightRules.Desafio }));

            // A dream's room: its capture loses with the energy at 10000 and the life whole.
            Assert.False(FightHandler.DefeatCostsIn(new FightInstance(3, Dreams.MapaDeEntrada)));

            // The gobballs' pen of the guided tutorial: sent to a zaap, the beginner could not go on with it.
            Assert.False(FightHandler.DefeatCostsIn(new FightInstance(5, TutorialCombatGate.GobballMap)));
            Assert.True(FightHandler.DefeatCostsIn(new FightInstance(6, FightHandler.IncarnamZaap)));
        }

        /// <summary>
        /// A quest fight the guide says is free to lose: the prophetic fire before the receptacle
        /// («vous ne perdez pas d'énergie et vous restez sur la map»).
        /// </summary>
        [Fact]
        public void A_fight_marked_free_to_lose_costs_nothing()
        {
            Assert.False(FightHandler.DefeatCostsIn(new FightInstance(4, 120195585) { DefeatFree = true }));

            var fire = NpcFights.For(5770, 207619080, 54525);
            Assert.NotNull(fire);
            Assert.True(fire!.DefeatFree);
            // The tavern's drunks, the same quest's other fight, cost as usual.
            var drunks = NpcFights.For(5564, 207623170, 52810);
            Assert.NotNull(drunks);
            Assert.False(drunks!.DefeatFree);
        }

        /// <summary>
        /// A written fight can leave a mark when it is lost («loseMarks»), as «marks» does for a
        /// win: the nightmare hunter beaten at a search place goes back to be fetched.
        /// </summary>
        [Fact]
        public void A_written_fight_reads_the_mark_its_defeat_leaves()
        {
            using var doc = JsonDocument.Parse("{\"npc\":1,\"map\":1,\"reply\":1,\"monsters\":[],\"marks\":-7,\"loseMarks\":-8}");
            var fight = NpcFights.Parse(doc.RootElement);
            Assert.Equal(-7, fight.Marks);
            Assert.Equal(-8, fight.LoseMarks);

            using var none = JsonDocument.Parse("{\"npc\":1,\"map\":1,\"reply\":1,\"monsters\":[]}");
            Assert.Equal(0, NpcFights.Parse(none.RootElement).LoseMarks);
        }

        // ─── What it does to the character ───────────────────────────────────────────────────

        private const long Loser = 8_950_000_001;

        private static void ForgetEnergy()
        {
            Energy.Forget(Loser);
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE IF NOT EXISTS CharacterEnergy (CharacterId INTEGER PRIMARY KEY, Energy INTEGER NOT NULL);" +
                                  "DELETE FROM CharacterEnergy WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Loser);
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// The capture's character, 1,153 of life (50 + 5 × 200 + 103 of vitality): the defeat
        /// leaves 576 missing and the energy 2,000 lower, stored, and sends him to the save point.
        /// </summary>
        [Fact]
        public void A_defeat_takes_the_energy_and_half_the_life()
        {
            ForgetEnergy();
            var session = GameSession.SinSocket();
            try
            {
                using (SessionContext.Push(GameSession.SinSocket()))
                {
                    SetUpTheCaptureCharacter(session);
                    Assert.Equal(DefeatPenalty.MaxEnergy, Energy.Of(Loser));

                    var defeat = FightHandler.ApplyDefeat(session);

                    Assert.Equal(2000, defeat.EnergyLost);
                    Assert.Equal(8000, defeat.EnergyLeft);
                    Assert.Equal(576, defeat.MissingLife);
                    Assert.Equal(CharacterCreationHandler.StartingMap, defeat.SavePointMap);

                    // Stored: read again from the base.
                    Energy.Forget(Loser);
                    Assert.Equal(8000, Energy.Of(Loser));

                    // And the sheet says so: 29 the energy, 47 the gauge, 97 the life missing.
                    session.State.RegenerationStartedUtc = DateTime.UtcNow;
                    Assert.Equal(8000, CharacteristicsMessages.Live.ValueOf(Stat.EnergyPoints, 200, session));
                    Assert.Equal(10000, CharacteristicsMessages.Live.ValueOf(Stat.MaxEnergyPoints, 200, session));
                    Assert.Equal(-576, CharacteristicsMessages.Live.ValueOf(Stat.HitPointLoss, 200, session));

                    // The next fight takes the life he has.
                    Assert.Equal(577, FightHandler.BuildPlayerFighter(session, new FightInstance(9, 120195585)).CurrentHP);
                }
            }
            finally
            {
                RestingLife.Clear(Loser);
                ForgetEnergy();
            }
        }

        /// <summary>
        /// A defeat takes half the maximum whatever the fighter had left at the end: the life he
        /// ended a lost fight with does not change it.
        /// </summary>
        [Fact]
        public void A_defeat_takes_half_the_life_whatever_was_left()
        {
            ForgetEnergy();
            var session = GameSession.SinSocket();
            try
            {
                using (SessionContext.Push(session))
                {
                    SetUpTheCaptureCharacter(session);
                    var fight = new FightInstance(11, 120195585);
                    fight.Azul.Add(new Fighter { Id = Loser, Breed = 8, CurrentHP = 0, MaxHP = 1153 });

                    var defeat = FightHandler.ApplyDefeat(session);

                    Assert.Equal(576, defeat.MissingLife);
                    Assert.Equal(576, RestingLife.MissingAt(Loser, DateTime.UtcNow));
                }
            }
            finally
            {
                RestingLife.Clear(Loser);
                ForgetEnergy();
            }
        }

        // ─── What a won fight leaves ─────────────────────────────────────────────────────────

        private static void SetUpTheCaptureCharacter(GameSession session)
        {
            session.State.CharacterId = Loser;
            session.State.CharacterLevel = 200;
            session.State.StatVitality = 3;
            session.State.ScrolledVitality = 100;
            Assert.Equal(1153, session.Combat.GetPlayerMaxHp());
        }

        /// <summary>
        /// A winner leaves with the life he ended the fight with, not his whole life: 1,153 less
        /// the 300 taken is 300 missing, on the sheet's characteristic 97, and the next fight
        /// starts from there. The energy is untouched.
        /// </summary>
        [Fact]
        public void A_won_fight_keeps_the_damage_taken()
        {
            ForgetEnergy();
            var session = GameSession.SinSocket();
            try
            {
                using (SessionContext.Push(GameSession.SinSocket()))
                {
                    SetUpTheCaptureCharacter(session);
                    var fight = new FightInstance(12, 120195585);
                    fight.Azul.Add(new Fighter { Id = Loser, Breed = 8, CurrentHP = 853, MaxHP = 1153 });

                    Assert.Equal(300, FightHandler.ApplyVictory(session, fight));

                    Assert.Equal(300, RestingLife.MissingAt(Loser, DateTime.UtcNow));
                    Assert.Equal(DefeatPenalty.MaxEnergy, Energy.Of(Loser));
                    session.State.RegenerationStartedUtc = DateTime.UtcNow;
                    Assert.Equal(-300, CharacteristicsMessages.Live.ValueOf(Stat.HitPointLoss, 200, session));
                    Assert.Equal(853, FightHandler.BuildPlayerFighter(session, new FightInstance(13, 120195585)).CurrentHP);
                }
            }
            finally
            {
                RestingLife.Clear(Loser);
                ForgetEnergy();
            }
        }

        /// <summary>
        /// Erosion lowers the fighter's maximum, not the character's: what is missing is counted
        /// from the maximum out of the fight. And a fight's vitality buff above it leaves him whole.
        /// </summary>
        [Theory]
        [InlineData(700, 900, 453)]     // eroded to 900, ended on 700: 1,153 - 700
        [InlineData(1300, 1500, 0)]     // buffed to 1,500, ended on 1,300: capped, nothing missing
        [InlineData(1153, 1153, 0)]     // untouched
        public void A_won_fight_counts_from_the_maximum_out_of_it(int life, int fightMax, int missing)
        {
            var fighter = new Fighter { Id = 1, CurrentHP = life, MaxHP = fightMax };
            Assert.Equal(missing, FightHandler.MissingLifeAfterWin(fighter, 1153));
        }

        /// <summary>
        /// The wound was counted with his gear on, and a transformation takes it off: what is missing is never
        /// more than all his life but one point, on the sheet, in a fight or for a bread. With the gear back, as before.
        /// </summary>
        [Fact]
        public void A_wound_bigger_than_his_whole_life_leaves_him_one_point()
        {
            var session = GameSession.SinSocket();
            try
            {
                using (SessionContext.Push(session))
                {
                    SetUpTheCaptureCharacter(session);
                    var now = DateTime.UtcNow;
                    session.State.RegenerationStartedUtc = now;
                    RestingLife.Set(Loser, 2192, now);
                    Assert.Equal(-1152, CharacteristicsMessages.Live.ValueOf(Stat.HitPointLoss, 200, session));
                    Assert.Equal(1152, RestingLife.MissingAt(Loser, 1153, now));
                    Assert.Equal(1, RestingLife.LifeAt(Loser, 1153, now));
                    Assert.Equal(2192, RestingLife.MissingAt(Loser, 2600, now));

                    // Sixty ticks later he has those on top of the point, and with the gear on is as hurt as he was.
                    var later = now.AddMilliseconds(60 * 100 * ConnectionProtocol.RegenerationRateNow());
                    Assert.Equal(61, RestingLife.LifeAt(Loser, 1153, later));
                    Assert.Equal(2192 - 60, RestingLife.MissingAt(Loser, 2600, later));
                }
            }
            finally { RestingLife.Clear(Loser); }
        }

        /// <summary>An ally who fell on the winning side comes back with one life point.</summary>
        [Fact]
        public void An_ally_dead_in_a_won_fight_leaves_with_one_life()
        {
            var session = GameSession.SinSocket();
            try
            {
                using (SessionContext.Push(session))
                {
                    SetUpTheCaptureCharacter(session);
                    var fight = new FightInstance(14, 120195585);
                    fight.Azul.Add(new Fighter { Id = Loser, Breed = 8, CurrentHP = 0, MaxHP = 1153 });
                    fight.Azul.Add(new Fighter { Id = Loser + 1, Breed = 8, CurrentHP = 500, MaxHP = 1153 });

                    Assert.Equal(1152, FightHandler.ApplyVictory(session, fight));
                    Assert.Equal(1, RestingLife.LifeAt(Loser, 1153, DateTime.UtcNow));
                }
            }
            finally
            {
                RestingLife.Clear(Loser);
            }
        }

        /// <summary>
        /// An incarnation fights with its own life, not the character's: winning with it leaves
        /// him whole, as every win did before.
        /// </summary>
        [Fact]
        public void A_won_fight_as_an_incarnation_leaves_the_life_whole()
        {
            var session = GameSession.SinSocket();
            try
            {
                using (SessionContext.Push(session))
                {
                    SetUpTheCaptureCharacter(session);
                    RestingLife.Set(Loser, 200, DateTime.UtcNow);
                    var fight = new FightInstance(15, 120195585);
                    fight.Azul.Add(new Fighter { Id = Loser, Breed = 8, IncarnatedMonster = 1, CurrentHP = 40, MaxHP = 400 });

                    Assert.Equal(0, FightHandler.ApplyVictory(session, fight));
                    Assert.Equal(0, RestingLife.MissingAt(Loser, DateTime.UtcNow));
                }
            }
            finally
            {
                RestingLife.Clear(Loser);
            }
        }

        // ─── The life comes back ─────────────────────────────────────────────────────────────

        /// <summary>
        /// "entrar a combate-cerrar juego": the collector's defeat left 576 missing, and the fight
        /// entered nine and a half minutes later reads 1,153 of 1,153 after 1,138 ticks in its kuq.
        /// </summary>
        [Fact]
        public void The_life_comes_back_with_the_regeneration()
        {
            const long someone = 8_950_000_002;
            var wounded = new DateTime(2026, 8, 20, 0, 0, 0, DateTimeKind.Utc);
            try
            {
                RestingLife.Set(someone, 576, wounded);

                Assert.Equal(576, RestingLife.MissingAt(someone, wounded));
                Assert.Equal(577, RestingLife.LifeAt(someone, 1153, wounded));
                // A hundred seconds are two hundred ticks of half a second.
                Assert.Equal(1153 - 376, RestingLife.LifeAt(someone, 1153, wounded.AddSeconds(100)));
                Assert.Equal(1153, RestingLife.LifeAt(someone, 1153, wounded.AddMilliseconds(1138 * ConnectionProtocol.RegenerationTickMs)));

                RestingLife.Clear(someone);
                Assert.Equal(0, RestingLife.MissingAt(someone, wounded));
            }
            finally
            {
                RestingLife.Clear(someone);
            }
        }

        // ─── Where he comes back ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Beside the zaap, on the side it lands its travellers: the defeats on the saved zaap
        /// 73400320 come back on 299 by its 286; the zaap arrivals of the captures land on 272 by
        /// the Castillo's 259, on 286 by 272, and on 315 by Bonta's 300.
        /// </summary>
        [Collection("MapManager")]
        public class Arrival
        {
            [Theory]
            [InlineData(73400320, 299)]
            [InlineData(68552706, 272)]
            [InlineData(54172969, 286)]
            [InlineData(212600323, 315)]
            public void Beside_the_zaap(long map, int cell)
            {
                Interactives.Initialize();
                LoadWalkable(map);

                Assert.Equal(cell, FightHandler.ZaapArrivalCell(map));
            }

            /// <summary>
            /// Travelling by zaap lands by the same rule, in front of the zaap: at the Pueblo de
            /// Amakna, 219 by its 205, where the nearest walkable cell by row and column was 204, at
            /// its side and hidden by its drawing.
            /// </summary>
            [Fact]
            public void A_zaap_traveller_lands_in_front_of_it()
            {
                Interactives.Initialize();
                LoadWalkable(88213271);

                Assert.Equal(205, Interactives.ZaapElements(88213271)[0].Cell);
                Assert.Equal(204, MapManager.GetNearestWalkableCell(88213271, 205));
                Assert.Equal(219, FightHandler.CellBeside(88213271, 205));
                Assert.True(219 / 14 > 205 / 14);           // a row further down the screen
            }

            /// <summary>The walkable cells of one map, the ones MapManager.Initialize would load for it.</summary>
            private static void LoadWalkable(long map)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Jondo.Unity.Launcher.Paths.WalkableCellsJson));
                var cells = doc.RootElement.GetProperty(map.ToString()).EnumerateArray().Select(e => e.GetInt32()).ToHashSet();
                lock (MapManager.WalkableCells) MapManager.WalkableCells[map] = cells;
            }
        }
    }
}
