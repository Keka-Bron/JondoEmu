using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Network
{
    /// <summary>
    /// The test routes' on/off flags are read from the JSON body, so the harness's
    /// «"on": true» (with a space, as Python writes it) counts like «"on":true».
    /// </summary>
    public class BodyFlagTests
    {
        [Theory]
        [InlineData("{\"on\":true}", true)]
        [InlineData("{\"on\": true}", true)]
        [InlineData("{ \"on\" : true }", true)]
        [InlineData("{\"on\": false}", false)]
        [InlineData("{\"on\": \"true\"}", false)]
        [InlineData("{}", false)]
        [InlineData("", false)]
        [InlineData("not json", false)]
        public void A_flag_is_read_from_the_json(string body, bool expected)
            => Assert.Equal(expected, ControlApi.BodyFlag(body, "on"));
    }
}
