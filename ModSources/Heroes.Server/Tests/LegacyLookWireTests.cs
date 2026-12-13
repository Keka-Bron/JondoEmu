using Xunit;

namespace Heroes.Client.Tests;

public sealed class LegacyLookWireTests
{
    [Fact]
    public void Http_appearance_tags_are_adapted_to_the_December_schema()
    {
        byte[] source = Convert.FromHexString("0A020305100318012A016432020709");
        byte[] expected = Convert.FromHexString("1A020305200338013201640A020709");
        Assert.Equal(expected, LegacyLookWire.ToDecember(source));
    }

    [Fact]
    public void Attachment_look_index_and_raw_hook_category_are_preserved()
    {
        // Legacy: subentity(7) { look(1) { type(2)=3,bones(3)=42 }, index(3)=2,hook(4)=5 }.
        // December: subentity(5) { look(3) { type(4)=3,bones(7)=42 }, index(1)=2,hook(2)=5 }.
        Assert.Equal(Convert.FromHexString("2A0A1A042003382A08021005"),
            LegacyLookWire.ToDecember(Convert.FromHexString("3A0A0A041003182A18022005")));
    }

    [Fact]
    public void Truncated_contract_data_does_not_reach_the_native_parser()
        => Assert.Throws<System.IO.InvalidDataException>(() => LegacyLookWire.ToDecember(new byte[] { 10, 4, 1 }));
}
