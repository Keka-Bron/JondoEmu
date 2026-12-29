#if JONDO_PROTOCOL_DECEMBER
using Google.Protobuf;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

/// <summary>The card's switches and the marriage in the letters and fields the 3.8.2.5 client's code reads.</summary>
public sealed class DecemberSocialTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void CardSwitchesAreHeardAndAnswered()
    {
        var asked = _codec.Encode(new GameFrame(new PlayerCardVisibilityRequest([PlayerCardTab.General, PlayerCardTab.Ranking]), -1));
        Assert.Equal("ldc", _codec.ReadEnvelope(asked).Alias);
        Assert.Equal([PlayerCardTab.General, PlayerCardTab.Ranking],
            Assert.IsType<PlayerCardVisibilityRequest>(_codec.Decode(asked).Content).Tabs);
        var reply = _codec.ReadEnvelope(_codec.Encode(new GameFrame(new PlayerCardVisibilityEvent(
            new PlayerCardVisibilityCaseSuccess(new([PlayerCardTab.General, PlayerCardTab.Ranking]))))));
        Assert.Equal("kzw", reply.Alias);
        Assert.Equal("12040A020002", Convert.ToHexString(reply.Content.Value.ToByteArray()));
    }

    [Fact]
    public void SpouseRequestsAndInformationUseTheClientsFields()
    {
        foreach (var (request, alias) in new (GameRequest, string)[] { (new SpouseInformationRequest(), "hof"),
            (new SpouseJoinRequest(), "hnr"), (new SpouseFollowRequest(true), "hpd") })
        {
            var frame = _codec.Encode(new GameFrame(request, -1));
            Assert.Equal(alias, _codec.ReadEnvelope(frame).Alias);
            Assert.Equal(request, _codec.Decode(frame).Content);
        }
        var information = new SpouseInformationEvent(Alignment.Angel,
            new SpouseOnlineInformation(SubAreaId: 10, Following: true, PvpGrade: 3, MapId: 20, InFight: false),
            "Example", new EntityLook([], 0, 1, [], [], []), 9, Gender.Female, 0, null, 120, 0, null);
        var sent = _codec.ReadEnvelope(_codec.Encode(new GameFrame(information)));
        Assert.Equal("hnu", sent.Alias);
        var said = Convert.ToHexString(sent.Content.Value.ToByteArray());
        // hns: grade 2, following 3, map 4, sub-area 5. hnu: online 4, breed 8, level 10.
        Assert.Contains("22081003180120" + "14280A", said);
        Assert.Contains("4009", said);
        Assert.Contains("5078", said);
    }
}
#endif
