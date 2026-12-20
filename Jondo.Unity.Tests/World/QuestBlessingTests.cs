using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// A blessing a quest hands over (an element's or a reply's «gives») goes to its bonus slot, where
    /// the fights count it off, not to the bag: the big fumerole's «Souffle d'airgile» of «Jusqu'à leur
    /// dernier soupir», good for four fights.
    /// </summary>
    [Collection("MapManager")]
    public sealed class QuestBlessingTests
    {
        private const int Blessing = 23635;

        [Fact]
        public async Task A_blessing_a_quest_hands_over_goes_to_its_slot()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            Assert.Equal(BonusSlots.BlessingType, Forgemagic.TemplateOf(Blessing)?.Type);
            const long account = 8_970_000_318;
            long character = DatabaseManager.CreateCharacter(account, 1, "Soplo-Uno", 4, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 100, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(account, character, 990_100_178, "Soplo-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, Blessing, 1));
                    var held = Equipment.All(pipe.Session).Single(i => i.Template == Blessing);
                    Assert.Contains(held.Position, BonusSlots.SlotsFor(BonusSlots.BlessingType));
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, account);
            }
        }
    }
}
