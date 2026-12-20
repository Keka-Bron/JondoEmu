using JondoFix;
using Xunit;

namespace Jondo.Unity.Tests.Commands
{
    /// <summary>
    /// The F10 admin window of the client mod (JondoFix/AdminItemsUi.cs, Tick): F10 opens and
    /// closes it, and Escape closes it as it closes the client's own windows, never opening it.
    /// </summary>
    public class AdminWindowKeysTests
    {
        [Theory]
        [InlineData(true, false, false, AdminWindowKeys.Action.Open)]
        [InlineData(true, false, true, AdminWindowKeys.Action.Close)]
        [InlineData(false, true, true, AdminWindowKeys.Action.Close)]
        [InlineData(false, true, false, AdminWindowKeys.Action.None)]
        [InlineData(true, true, true, AdminWindowKeys.Action.Close)]
        [InlineData(true, true, false, AdminWindowKeys.Action.Open)]
        [InlineData(false, false, true, AdminWindowKeys.Action.None)]
        public void F10_toggles_the_window_and_Escape_closes_it(bool f10, bool escape, bool open, AdminWindowKeys.Action expected)
            => Assert.Equal(expected, AdminWindowKeys.For(f10, escape, open));
    }
}
