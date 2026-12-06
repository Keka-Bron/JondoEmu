using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// A sidekick's relic (type 284, «Incarnation Relic», a usable consumable): «This relic contains
    /// the signal and ceremonial weapon of the sidekick of the same name». Its effects are a «Gana x#2
    /// #3» (193) of the signal, one of the ceremonial weapon and its marker alteration (2892). Mixing an
    /// alteration with items, its double click was «not handled yet» and gave nothing: the signal that
    /// calls the sidekick into its master's fights never came.
    /// </summary>
    public sealed class SidekickRelicTests
    {
        private const int DarknessRelic = 9544, DarknessSignal = 27579, TormentedSword = 28217, Marker = 152;
        private const int DarknessCompanion = 56;

        private static DatabaseManager.ItemEffectData Effect(int id, int dice = 0, int side = 0, int value = 0)
            => new() { EffectId = id, DiceNum = dice, DiceSide = side, Value = value };

        [Fact]
        public void A_relic_gives_its_signal_and_its_weapon_beside_its_marker()
        {
            var relic = new[] { Effect(2892, Marker), Effect(193, TormentedSword), Effect(193, DarknessSignal), Effect(983, 0, 0, 60) };

            Assert.False(BonusItemHandler.GivesAlterations(relic, DarknessRelic));
            Assert.Equal(new[] { (TormentedSword, 1), (DarknessSignal, 1) }, BonusItemHandler.GivenItems(relic, DarknessRelic));
            // Something else beside them is still someone else's.
            Assert.Null(BonusItemHandler.GivenItems(new[] { Effect(2892, Marker), Effect(193, DarknessSignal), Effect(110, 30) }));
        }

        [Fact]
        public async Task Double_clicking_a_relic_spends_it_and_brings_the_sidekick_s_signal()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            if (DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(DarknessRelic)).Count == 0)
                return;   // no item data

            const long account = 8_900_000_861;
            long character = DatabaseManager.CreateCharacter(account, 1, "Reliquia-Uno", 4, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 100, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(account, character, 990_100_861, "Reliquia-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    long uid = DatabaseManager.NextItemUid();
                    Assert.True(DatabaseManager.InsertCharacterItem(uid, character, DarknessRelic, 1, Equipment.Bag, ""));
                    Equipment.Add(uid, DarknessRelic, 1, Equipment.Bag, "");

                    await ItemUseHandler.UseAsync(pipe.Session, ConnectionProtocol.Push(Op.Iuu, Pb.New().Var(3, uid).Build()));

                    Assert.Null(Equipment.ByUid(uid));
                    var signal = Assert.Single(Equipment.All, i => i.Template == DarknessSignal);
                    Assert.Equal(Equipment.Bag, signal.Position);
                    Assert.Equal(DarknessCompanion, Companions.IdOf(signal.Effects));
                    Assert.Single(Equipment.All, i => i.Template == TormentedSword);
                    Assert.True(Alterations.Has(character, Marker));
                }
            }
            finally
            {
                Alterations.Lose(character, Marker);
                DatabaseManager.DeleteCharacter(character, account);
            }
        }
    }
}
