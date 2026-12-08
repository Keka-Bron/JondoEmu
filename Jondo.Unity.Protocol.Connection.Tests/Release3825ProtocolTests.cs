#if JONDO_PROTOCOL_3_8_2_5
using Jondo.Unity.Protocol.Connection.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Connection.Tests;

public sealed class Release3825ProtocolTests
{
    private readonly ConnectionCodec _codec = new();

    [Fact]
    public void Token_identification_uses_the_reviewed_connection_branches()
    {
        // mku.request(1), mkw.identification(3), mlf.token(3), mli.token(1).
        byte[] wire = Convert.FromHexString("0A0F0A01611A0A0A01641A050A03746F6B");
        var expected = new ConnectionRequest("a", new IdentificationRequest("d", new TokenIdentification("tok", null)));
        Assert.Equal(expected, _codec.Decode(wire));
        Assert.Equal(wire, _codec.Encode(expected));
        wire[10] = 0x12;
        Assert.Throws<ConnectionConversionException>(() => _codec.Decode(wire));
    }

    [Fact]
    public void Selection_and_redirect_preserve_the_account_correlation()
    {
        Assert.Equal(new ConnectionRequest("s", new SelectServerRequest(290)),
            _codec.Decode(Convert.FromHexString("0A080A0173220308A202")));
        var reply = new ConnectionResponse("s", new SelectServerResponse(new SelectServerSuccess("t", "h", [5555])));
        Assert.Equal(Convert.FromHexString("12110A0173220C0A0A0A01741201681A02B32B"), _codec.Encode(reply));
    }

    [Fact]
    public void The_server_not_allowed_value_is_four_and_unknown_values_fail()
    {
        var expected = new ConnectionResponse("a", new SelectServerResponse(new SelectServerError(SelectServerErrorReason.ServerNotAllowed)));
        Assert.Equal(expected, _codec.Decode(Convert.FromHexString("1207220210040A0161")));
        Assert.Equal(Convert.FromHexString("12070A016122021004"), _codec.Encode(expected));
        Assert.Throws<ConnectionConversionException>(() => _codec.Decode(Convert.FromHexString("1207220210050A0161")));
    }

    [Theory]
    [InlineData(null, "12090A01611A0412020807")]
    [InlineData("", "120B0A01611A06120408071200")]
    public void Ban_end_date_distinguishes_absent_and_present_empty(string? date, string hex)
    {
        var expected = new ConnectionResponse("a", new IdentificationResponse(new IdentificationError(IdentificationErrorReason.WrongCredentials, date)));
        byte[] wire = Convert.FromHexString(hex);
        Assert.Equal(expected, _codec.Decode(wire));
        Assert.Equal(wire, _codec.Encode(expected));
    }
}
#endif
