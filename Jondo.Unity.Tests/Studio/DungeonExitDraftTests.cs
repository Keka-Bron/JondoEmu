using System.Text.Json.Nodes;
using Jondo.Unity.Studio.Data;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class DungeonExitDraftTests
{
    private static DungeonExitDraft Draft() => new((JsonObject)JsonNode.Parse(
        """{"dungeon":1,"bossRoom":10,"room":11,"cell":12,"npc":5,"replies":[8,9],"why":"source","unknown":{"keep":true}}""")!);

    [Fact]
    public void Typed_edits_keep_unknown_fields_and_unselected_reply_ids()
    {
        var draft = Draft();
        draft.Cell = "34";
        draft.Replies = "8, 9, 123456";
        var row = draft.Build();
        Assert.Equal(34, row["cell"]!.GetValue<long>());
        Assert.Equal(new long[] { 8, 9, 123456 }, row["replies"]!.AsArray().Select(n => n!.GetValue<long>()).ToArray());
        Assert.True(row["unknown"]!["keep"]!.GetValue<bool>());
        Assert.Equal("source", row["why"]!.GetValue<string>());
    }

    [Fact]
    public void Invalid_fields_and_duplicate_or_unbound_replies_are_rejected()
    {
        var draft = Draft();
        draft.Cell = "560";
        Assert.Throws<InvalidDataException>(() => draft.Build());
        draft.Cell = "1";
        draft.Replies = "8, not-a-number";
        Assert.Throws<InvalidDataException>(() => draft.Build());
        draft.Replies = "8,8";
        Assert.Throws<InvalidDataException>(() => draft.Build());
        draft.Npc = "0";
        draft.Replies = "8";
        Assert.Throws<InvalidDataException>(() => draft.Build());
    }
}
