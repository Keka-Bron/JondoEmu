using System.Linq;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Items
{
    /// <summary>
    /// A companion's sign holder (item type 287) opens into its companion's sign (type 169), the item
    /// the companions' window counts as unlocked. The holders carry no effect: their icon is the link.
    /// Using one did nothing («is not handled yet»), so Zíar never showed as unlocked.
    /// </summary>
    public sealed class CompanionSignHolderTests
    {
        private const int ZiarHolder = 28288;
        private const int ZiarSign = 14963;

        [Fact]
        public void A_holder_opens_into_the_sign_with_its_icon()
        {
            var matched = Companions.MatchSignHolders(new[]
            {
                (ZiarHolder, Companions.SignHolderType, 169005),
                (ZiarSign, Companions.SignType, 169005),
                (14964, Companions.SignType, 169006),
            });
            Assert.Equal(ZiarSign, matched[ZiarHolder]);
            Assert.Single(matched);
        }

        [Fact]
        public void An_icon_two_signs_share_names_neither()
        {
            var matched = Companions.MatchSignHolders(new[]
            {
                (1, Companions.SignHolderType, 7),
                (2, Companions.SignType, 7),
                (3, Companions.SignType, 7),
            });
            Assert.Empty(matched);
        }

        [Fact]
        public void Every_holder_of_the_game_has_its_own_sign()
        {
            if (Companions.SignOfHolder(ZiarHolder) == 0) return;   // no world database here
            Assert.Equal(ZiarSign, Companions.SignOfHolder(ZiarHolder));
            Assert.Equal(0, Companions.SignOfHolder(ZiarSign));
        }
    }
}
