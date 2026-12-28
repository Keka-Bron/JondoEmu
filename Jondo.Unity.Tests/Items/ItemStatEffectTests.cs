using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Items
{
    /// <summary>What an item's effects move on the sheet, against the client's own text for each.</summary>
    [Collection("MapManager")]
    public sealed class ItemStatEffectTests
    {
        /// <summary>
        /// Every effect that moves a characteristic moves it the way its text reads; the four damage
        /// taken multipliers go the other way round, a resistance lowering what is taken.
        /// Left out: 122, «+N critical failures», which the client marks as a malus for being a rise of
        /// something bad, and no item carries.
        /// </summary>
        [Fact]
        public void Every_effect_moves_its_characteristic_the_way_its_text_reads()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT Id, Characteristic, Description FROM Effects WHERE Characteristic > 0 AND BonusType <> 0 AND Id <> 122;";
            var wrong = new List<int>();
            int checkedRows = 0;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                string text = reader.IsDBNull(2) ? "" : reader.GetString(2).TrimStart();
                // Only the rows written as a figure: states and words carry no sign to read.
                if (!text.StartsWith('#') && !text.StartsWith("-#")) continue;
                int id = reader.GetInt32(0), characteristic = reader.GetInt32(1);
                int expected = text.StartsWith('-') ? -1 : 1;
                if (DamagePercentages.IsTaken(characteristic)) expected = -expected;
                checkedRows++;
                if (!EffectTable.TryGet(id, out var what) || what.Characteristic != characteristic || what.Sign != expected)
                    wrong.Add(id);
            }
            Assert.True(checkedRows > 100);
            Assert.Empty(wrong);
        }

        /// <summary>
        /// The hunting weapon with «3 a 5 % resistencia CaC» (2803): the piece carries it, and worn it lowers
        /// the melee damage taken multiplier (124), not the melee damage dealt (125).
        /// </summary>
        [Fact]
        public void A_weapons_melee_resistance_lowers_the_melee_damage_taken()
        {
            const int Weapon = 31787, MeleeResistance = 2803;
            EffectFields.Initialize();
            Forgemagic.Initialize();
            var template = Forgemagic.TemplateOf(Weapon);
            Assert.NotNull(template);
            string effects = Forgemagic.Serialize(Forgemagic.Roll(template!, new Random(1)));

            var session = GameSession.SinSocket();
            Equipment.Add(session, 1, Weapon, 1, 1, effects);
            var rolled = Assert.Single(Equipment.ByUid(session, 1)!.Effects, e => e.Effect == MeleeResistance);
            Assert.InRange(rolled.Sheet, 3, 5);

            var bonuses = Equipment.Bonuses(session);
            Assert.Equal(-rolled.Sheet, bonuses[DamagePercentages.MeleeTaken]);
            Assert.False(bonuses.ContainsKey(DamagePercentages.Melee));
        }

        [Fact]
        public void Pods_taken_away_are_taken()
        {
            Assert.True(EffectTable.TryGet(159, out var what));
            Assert.Equal((Stat.Pods, -1), (what.Characteristic, what.Sign));
        }
    }
}
