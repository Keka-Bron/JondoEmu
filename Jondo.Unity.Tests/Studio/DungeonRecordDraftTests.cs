using System.Text.Json.Nodes;
using Jondo.Unity.Studio.Data;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class DungeonRecordDraftTests
{
    [Fact]
    public void Editable_fields_preserve_other_data_and_validate_lists()
    {
        var source = JsonNode.Parse("""{"name":"Before","rooms":[10,11],"entrance":12,"achievements":[99],"custom":{"keep":true}}""")!.AsObject();
        var draft = new DungeonRecordDraft(source, false);
        Assert.False(draft.Editable("achievements"));
        draft.Set("name", "After");
        draft.Set("rooms", "10, 13");
        draft.Set("entrance", "");
        var result = draft.Build();
        Assert.Equal("After", result["name"]!.GetValue<string>());
        Assert.Equal(new long[] { 10, 13 }, result["rooms"]!.AsArray().Select(n => n!.GetValue<long>()));
        Assert.Null(result["entrance"]);
        Assert.True(result["custom"]!["keep"]!.GetValue<bool>());
        draft.Set("rooms", "10, invalid");
        Assert.Throws<InvalidDataException>(() => draft.Build());
    }
}
