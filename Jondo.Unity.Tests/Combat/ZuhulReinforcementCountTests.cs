using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// How many reinforcements Zuhul was fought with: 33649 counts the states 7216-7221 its rows
    /// wait for and leaves one of 7407-7412 on the whole board, which the drops of his dracorunes and
    /// of his vertebra ask for. It has to be in place before the players' reinforcement spells
    /// (33093-33098) put those states (content/fights/opening_spells.json). Client 3.8.2.5 rows
    /// (ZuhulReinforcementRows.json, from world.db SpellLevels), written over the test world.
    /// </summary>
    [Collection(WrittenSpellRows.Name)]
    public class ZuhulReinforcementCountTests
    {
        private const int Zuhul = 8427, Counter = 33649, FirstReinforcement = 33093, FirstCount = 7407;

        private static void WriteRows()
        {
            string path = Path.Combine(System.AppContext.BaseDirectory, "Combat", "ZuhulReinforcementRows.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var row in doc.RootElement.EnumerateObject())
            {
                var key = row.Name.Split(':');
                SpellEffects.Write(int.Parse(key[0]), int.Parse(key[1]), row.Value.GetRawText());
            }
        }

        [Fact]
        public void The_counter_is_laid_through_Zuhul_and_through_nobody_else()
        {
            OpeningSpells.Reload();
            Assert.Equal(new[] { (Counter, 1) }, OpeningSpells.Of(Zuhul).ToArray());
            Assert.Empty(OpeningSpells.Of(8431));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public async Task The_state_of_the_count_is_on_the_player_and_it_is_the_only_one(int reinforcements)
        {
            WriteRows();
            OpeningSpells.Reload();
            try
            {
                var fight = new FightInstance(1, 243139584, 243013122);
                var zuhul = new Fighter
                {
                    Id = -1, TeamId = 1, CellId = 166, IsMonster = true, MonsterId = Zuhul, Level = 1600,
                    MaxHP = 100000, CurrentHP = 100000, MaxAP = 11, CurrentAP = 11,
                };
                var player = new Fighter
                {
                    Id = 10, TeamId = 0, CellId = 300, Level = 200, Breed = 8,
                    MaxHP = 50000, CurrentHP = 50000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
                };
                fight.AddPlayer(player); fight.AddOpponent(zuhul);
                fight.StartFight();

                await FightHandler.TheOpeningSpellsAsync(null, fight);
                for (int i = 0; i < reinforcements; i++)
                    await FightHandler.LanzarLaConductaAsync(null, fight, player, (FirstReinforcement + i, 1));

                // His own behaviour lays the counter again afterwards (33104 g6): the count stays.
                await FightHandler.LanzarLaConductaAsync(null, fight, zuhul, (Counter, 1));

                var counts = Enumerable.Range(FirstCount, 6).Where(player.Buffs.TieneEstado).ToArray();
                Assert.Equal(reinforcements == 0 ? new int[0] : new[] { FirstCount + reinforcements - 1 }, counts);
            }
            finally { SpellEffects.ForgetWritten(); }
        }
    }
}
