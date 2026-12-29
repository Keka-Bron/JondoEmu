using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

/// <summary>The inventory's sorting boxes on the wire. 3.6 asks the server for them; 3.8 keeps them in its own options.</summary>
public sealed class InventoryBoxProtocolTests
{
    private readonly GameCodec _codec = new();

    private static readonly GamePayload[] All =
    [
        new TagStorageCreateRequest("", 0), new TagStorageCreateResponse(""),
        new TagStorageUpdateRequest(null), new TagStorageUpdateResponse(""),
        new TagStorageDeleteRequest(""), new TagStorageDeleteResponse(""),
        new TagObjectsAddRequest([]), new TagObjectsAddResponse([]),
        new TagObjectsRemoveRequest([]), new TagObjectsRemoveResponse([]), new TagStoragesRefreshEvent([]),
    ];

#if JONDO_MODERN_PROTOCOL
    [Fact]
    public void No_message_of_the_boxes_exists_for_a_client_that_keeps_them_itself()
        => Assert.All(All, message => Assert.False(GameBindings.Carries(message)));
#else
    [Fact]
    public void Every_message_of_the_boxes_has_its_letters()
        => Assert.All(All, message => Assert.True(GameBindings.Carries(message)));

    // The fields are those the client's own code writes: eqs.bbna, bbnd, bbng, bbmu and bbmx.
    [Fact]
    public void The_five_requests_are_read_from_the_fields_the_client_writes()
    {
        Assert.Equal(new TagStorageCreateRequest("Ores", 7), Read("hlx", "0A044F7265731007"));
        Assert.Equal(new TagStorageUpdateRequest(new("ab", "Ores", 7)), Read("hme", "0A0C0A02616212044F7265731807"));
        Assert.Equal(new TagStorageDeleteRequest("ab"), Read("hlq", "0A026162"));
        Assert.Equal(new TagObject[] { new(5, "ab"), new(300, "ab") },
            Assert.IsType<TagObjectsAddRequest>(Read("hmb", "0A060805120261620A0708AC0212026162")).TagObjects);
        Assert.Equal([new TagObject(5, "ab")], Assert.IsType<TagObjectsRemoveRequest>(Read("hlz", "120608051202" + "6162")).TagObjects);
    }

    // And those its answers' readers look at: eqq.bbgq, bbha, bbgr, bbgv and bbgx.
    [Fact]
    public void The_five_answers_fill_the_field_the_client_reads_and_carry_the_request_id()
    {
        Written(new TagStorageCreateResponse("ab"), "hlp", "1A026162");
        Written(new TagStorageUpdateResponse("ab"), "hmd", "0A026162");
        Written(new TagStorageDeleteResponse("ab"), "hlr", "0A026162");
        Written(new TagObjectsAddResponse([5, 300]), "hly", "1A0305AC02");
        Written(new TagObjectsRemoveResponse([5, 300]), "hlv", "0A0305AC02");
        Written(new TagStorageCreateResponse(""), "hlp", "");
        Written(new TagObjectsAddResponse([]), "hly", "");
    }

    private GamePayload Read(string alias, string payload)
    {
        var frame = _codec.Decode(CodecTests.Frame(2, alias, Convert.FromHexString(payload), -1));
        Assert.Equal(-1, frame.Uid);
        return frame.Content;
    }

    private void Written(GameResponse answer, string alias, string payload)
    {
        var envelope = _codec.ReadEnvelope(_codec.Encode(new(answer, 42)));
        Assert.Equal((GameMessageKind.Response, 42, alias), (envelope.Kind, envelope.Uid, envelope.Alias));
        Assert.Equal(payload, Convert.ToHexString(envelope.Content.Value.ToByteArray()));
    }
#endif
}
