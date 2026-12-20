using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;
using Effect = Jondo.Unity.Server.Managers.Equipment.ItemEffect;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// An item whose lines smithmagic failures took down to nothing: the lines are gone for good,
    /// in the database, after a reload, in the bag's message and on the character's sheet, and
    /// the item never joins a stack of fresh copies.
    /// </summary>
    [Collection("forgemagic")]
    public class SmithmagicWipeTests
    {
        private const int Vitality = 125, Initiative = 174, Wisdom = 124, MP = 128;
        private const int Cape = 900_040, Loose = 900_041, CapeSlot = 7;
        private const long Character = 8_810_100_190;

        /// <summary>A Random that always loses on a failure and always takes the first line.</summary>
        private sealed class Losing : System.Random
        {
            public override double NextDouble() => 0.9;
            public override int Next(int maxValue) => 0;
            public override int Next(int minValue, int maxValue) => minValue;
        }

        private static Forgemagic.Template Declare(int gid, int type)
        {
            Forgemagic.Declare(Vitality, 0.2);
            Forgemagic.Declare(Initiative, 0.1);
            Forgemagic.Declare(Wisdom, 3);
            Forgemagic.Declare(MP, 90, useDice: false);
            var template = new Forgemagic.Template
            {
                Gid = gid, Level = 20, Type = type,
                Lines = new List<Forgemagic.TemplateLine> { new(Vitality, 40, 40, 0), new(Initiative, 200, 200, 0), new(Wisdom, 10, 50, 0) },
            };
            Forgemagic.Declare(template);
            return template;
        }

        private static List<Effect> Rolled() => new() { new(Vitality, 40, 0, 0), new(Initiative, 200, 0, 0), new(Wisdom, 50, 0, 0) };

        private static string? StoredEffects(long uid)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Effects FROM CharacterItems WHERE CharacterId = $c AND Uid = $uid;";
            command.Parameters.AddWithValue("$c", Character);
            command.Parameters.AddWithValue("$uid", uid);
            return command.ExecuteScalar() as string;
        }

        private static long Sheet(GameSession session, int effect)
            => EffectTable.TryGet(effect, out var what) && Equipment.Bonuses(session).TryGetValue(what.Characteristic, out long value)
                ? value : 0;

        [Fact]
        public void Lines_failures_took_to_zero_stay_gone_after_a_reload()
        {
            var template = Declare(Cape, type: 17);
            var rune = new Forgemagic.Rune(1558, MP, 1);
            var session = GameSession.SinSocket();
            session.State.CharacterId = Character;
            RecyclingTests.ClearBag(Character);
            try
            {
                using var context = SessionContext.Push(session);
                var cape = Equipment.Create(session, Cape, 1, Rolled())!;

                // One failure takes vitality and initiative to nothing and wisdom down to 29;
                // the second takes the rest. A line at 0 is no line.
                var first = Forgemagic.Resolve(template, cape.Effects, rune, Forgemagic.Outcome.Failure, new Forgemagic.Odds(0, 0, 1), new Losing());
                Assert.Equal(new Effect(Wisdom, 29, 0, 0), Assert.Single(first.Effects, e => e.Effect > 0));
                Assert.True(Equipment.Rewrite(session, cape, 1, first.Effects));

                Equipment.LoadFrom(session);
                var reloaded = Equipment.ByUid(session, cape.Uid)!;
                Assert.Equal(new Effect(Wisdom, 29, 0, 0), Assert.Single(reloaded.Effects, e => e.Effect > 0));
                var shown = InventoryMessages.FromCatalogue.InventoryItem(reloaded).Item.Effects;
                Assert.Equal(Wisdom, Assert.Single(shown).Action);

                // Worn, the sheet counts what is stored and nothing the template could roll.
                reloaded.Position = CapeSlot;
                Assert.Equal(29, Sheet(session, Wisdom));
                Assert.Equal(0, Sheet(session, Initiative));
                reloaded.Position = Equipment.Bag;

                var second = Forgemagic.Resolve(template, reloaded.Effects, rune, Forgemagic.Outcome.Failure, new Forgemagic.Odds(0, 0, 1), new Losing());
                Assert.Empty(second.Effects);
                Assert.True(Equipment.Rewrite(session, reloaded, 1, second.Effects));
                Assert.Equal("[]", StoredEffects(cape.Uid));

                // Reloaded and shown, it has no effects: nothing fills it from its template.
                Equipment.LoadFrom(session);
                var wiped = Equipment.ByUid(session, cape.Uid)!;
                Assert.Empty(wiped.Effects);
                Assert.Empty(InventoryMessages.FromCatalogue.InventoryItem(wiped).Item.Effects);
                wiped.Position = CapeSlot;
                Assert.Equal(0, Sheet(session, Initiative));
                Assert.Equal(0, Sheet(session, Wisdom));
                Assert.Equal(0, Sheet(session, Vitality));
                wiped.Position = Equipment.Bag;

                // A fresh copy is a stack of its own, and the wiped one never joins it.
                var fresh = Equipment.Create(session, Cape, 1, Rolled())!;
                Assert.NotEqual(cape.Uid, Equipment.StackFor(session, Cape, Forgemagic.Serialize(Rolled()))?.Uid);
                Assert.Empty(Equipment.ByUid(session, cape.Uid)!.Effects);
                Assert.Equal(3, Equipment.ByUid(session, fresh.Uid)!.Effects.Count);
            }
            finally { RecyclingTests.ClearBag(Character); }
        }

        [Fact]
        public void The_stacking_key_is_the_effects()
        {
            // A template that stacks (not worn): copies join only a stack with the same effects,
            // and an item with none never joins one that has lines, nor the other way round.
            Declare(Loose, type: 0);
            var session = GameSession.SinSocket();
            session.State.CharacterId = Character;
            RecyclingTests.ClearBag(Character);
            try
            {
                using var context = SessionContext.Push(session);
                var full = Equipment.Create(session, Loose, 2, Rolled())!;
                var empty = Equipment.Create(session, Loose, 1, new List<Effect>())!;

                Assert.Equal(full.Uid, Equipment.StackFor(session, Loose, Forgemagic.Serialize(Rolled()))?.Uid);
                Assert.Equal(empty.Uid, Equipment.StackFor(session, Loose, "[]")?.Uid);
                Assert.Equal(empty.Uid, Equipment.StackFor(session, Loose, "")?.Uid);
                Assert.Null(Equipment.StackFor(session, Loose, Forgemagic.Serialize(Rolled().Take(2))));

                // Taken off a slot, the effectless one goes back to its own stack, never onto the full one.
                empty.Position = CapeSlot;
                Assert.Null(Equipment.MergeIntoBag(session, empty));
                Assert.Equal(2, Equipment.ByUid(session, full.Uid)!.Quantity);
            }
            finally { RecyclingTests.ClearBag(Character); }
        }
    }
}
