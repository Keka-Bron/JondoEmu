using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

[CollectionDefinition("dungeon override publication", DisableParallelization = true)]
public sealed class DungeonOverridePublicationCollection { }

[Collection("dungeon override publication")]
public sealed class DungeonSparseOverrideTests
{
    private sealed class Files : IDisposable
    {
        private readonly string _directory = Path.Combine(Environment.CurrentDirectory, "dungeon-server-test-" + Guid.NewGuid().ToString("N"));
        public string Base => Path.Combine(_directory, "base.json");
        public string Authored => Path.Combine(_directory, "authored.json");

        public Files()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(Base, """{"1":{"name":"One","rooms":[3,1,2],"entrance":10,"exit":11,"bosses":[7],"keyring":1,"required":[[8,1]]},"2":{"name":"Two","rooms":[10]}}""");
        }

        public DungeonManager.Dungeon Load(string authored)
        {
            File.WriteAllText(Authored, authored);
            return DungeonManager.ReadSnapshot(Base, Authored)[1];
        }

        public void Dispose() => Directory.Delete(_directory, true);
    }

    private static void Derive(DungeonManager.Dungeon dungeon, long questBoss = 2)
    {
        var names = new Dictionary<long, string>
        {
            [1] = "Example - First Room",
            [2] = "Example - Second Room",
            [3] = "Example - Third Room",
            [4] = "Example - Fourth Room",
        };
        var links = new Dictionary<long, (long Right, long Bottom, long Left, long Top)>();
        var questRooms = new Dictionary<int, HashSet<long>> { [1] = new() { questBoss } };
        DungeonManager.OrderRoom(dungeon, names, links, questRooms);
    }

    [Fact]
    public void Sparse_changes_preserve_catalogue_derivation_and_door_behavior()
    {
        using var files = new Files();
        var unchanged = files.Load("""{"_comment":"metadata"}""");
        var changed = files.Load("""{"_overrides":{"1":{"name":"Changed","exit":99,"metadata":{"custom":true}}}}""");
        Derive(unchanged);
        Derive(changed);
        Assert.False(changed.Authored);
        Assert.Equal("Changed", changed.Name);
        Assert.Equal(99, changed.ExitMapId);
        Assert.Equal(unchanged.Rooms.ToArray(), changed.Rooms.ToArray());
        Assert.Equal(new long[] { 1, 2, 3 }, changed.Rooms);
        Assert.Equal(2, unchanged.LastRoom);
        Assert.Equal(unchanged.LastRoom, changed.LastRoom);
        Assert.True(changed.OnKeyring);
        Assert.Equal(unchanged.Required.ToArray(), changed.Required.ToArray());
    }

    [Fact]
    public void Patched_rooms_are_still_ordered_and_boss_room_is_derived()
    {
        using var files = new Files();
        var dungeon = files.Load("""{"_overrides":{"1":{"rooms":[4,3,1]}}}""");
        Derive(dungeon, questBoss: 3);
        Assert.False(dungeon.Authored);
        Assert.Equal(new long[] { 1, 3, 4 }, dungeon.Rooms);
        Assert.Equal(3, dungeon.LastRoom);
    }

    [Fact]
    public void Whole_authored_record_takes_precedence_and_keeps_written_order()
    {
        using var files = new Files();
        var dungeon = files.Load("""{"_overrides":{"1":{"exit":99}},"1":{"name":"Whole","rooms":[3,2,1],"exit":22,"door":1}}""");
        Derive(dungeon);
        Assert.True(dungeon.Authored);
        Assert.True(dungeon.KeepsADoor);
        Assert.Equal(22, dungeon.ExitMapId);
        Assert.Equal(new long[] { 3, 2, 1 }, dungeon.Rooms);
        Assert.Equal(1, dungeon.LastRoom);
    }

    [Theory]
    [InlineData("""{"_overrides":[]}""")]
    [InlineData("""{"_overrides":{"1":[]},"2":{"name":"Whole","rooms":[11]}}""")]
    [InlineData("""{"_overrides":{"1":{"rooms":"invalid"}}}""")]
    [InlineData("""{"_overrides":{"1":{"quarry":5}}}""")]
    [InlineData("""{"_overrides":{"1":{"name":5}}}""")]
    [InlineData("""{"_overrides":{"1":{"door":1}}}""")]
    [InlineData("""{"_overrides":{"1":{"name":"Changed"}},"2":{"rooms":7}}""")]
    [InlineData("""{"_overrides":""")]
    [InlineData("""{"_overrides":{"1":{"empty":["x"]}}}""")]
    [InlineData("""{"_overrides":{"1":{"sizes":[4]}}}""")]
    [InlineData("""{"_overrides":{"1":{"lineups":{"2":[]}}}}""")]
    [InlineData("""{"_overrides":{"1":{"lineups":{"0":[[7,1]]}}}}""")]
    [InlineData("""{"_overrides":{"1":{"lineups":{"2":[[7]]}}}}""")]
    [InlineData("""{"_overrides":{"1":{"lineups":{"2":[[7,7]]}}}}""")]
    [InlineData("""{"_overrides":{"1":{"lineups":{"2":[[0,2]]}}}}""")]
    [InlineData("""{"_overrides":{"1":{"sizes":{"2":[]}}}}""")]
    [InlineData("""{"_overrides":{"1":{"sizes":{"2":[0]}}}}""")]
    [InlineData("""{"_overrides":{"1":{"sizes":{"2":[4,9]}}}}""")]
    [InlineData("""{"_overrides":{"1":{"sizes":{"x":[4]}}}}""")]
    [InlineData("""{"_overrides":{"999":{"sizes":{"2":[0]}}}}""")]
    public void Invalid_overrides_fail_reload_without_publishing_or_persisting(string authored)
    {
        using var files = new Files();
        File.WriteAllText(files.Authored, authored);
        var previous = DungeonManager.All;
        bool persisted = false;
        Assert.Throws<InvalidDataException>(() => DungeonManager.InitializeFromFiles(
            files.Base, files.Authored, () => { persisted = true; throw new InvalidOperationException("Unexpected persistence."); }));
        Assert.False(persisted);
        Assert.Same(previous, DungeonManager.All);
        Assert.Throws<InvalidDataException>(() => DungeonManager.ReadSnapshot(files.Base, files.Authored));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"1":{"name":"One","rooms":[1]},"2":{"rooms":7}}""")]
    public void Failed_override_application_cannot_fallback_to_a_partial_catalogue(string catalogue)
    {
        using var files = new Files();
        File.WriteAllText(files.Base, catalogue);
        File.WriteAllText(files.Authored, """{"_overrides":{"1":{"name":"Changed"}}}""");
        var previous = DungeonManager.All;
        bool persisted = false;
        Assert.Throws<InvalidDataException>(() => DungeonManager.InitializeFromFiles(
            files.Base, files.Authored, () => { persisted = true; throw new InvalidOperationException("Unexpected persistence."); }));
        Assert.False(persisted);
        Assert.Same(previous, DungeonManager.All);
    }

    /// <summary>
    /// One content tree serves every client: a patch for a dungeon this catalogue lacks (La
    /// Source's 208-225 on a 3.6 one, which ends at 205) is left out and the rest loads.
    /// </summary>
    [Fact]
    public void A_patch_for_a_dungeon_the_catalogue_lacks_is_left_out()
    {
        using var files = new Files();
        File.WriteAllText(files.Authored, """{"_overrides":{"999":{"name":"Missing","empty":[5],"sizes":{"5":[2]}},"1":{"name":"Changed"}},"998":{"name":"Whole","rooms":[11]}}""");

        var all = DungeonManager.ReadSnapshot(files.Base, files.Authored);

        Assert.Equal("Changed", all[1].Name);
        Assert.False(all.ContainsKey(999));
        Assert.Equal("Whole", all[998].Name);
    }

    /// <summary>A catalogue dungeon's patch may empty its rooms and count a room beside its bosses.</summary>
    [Fact]
    public void A_patch_may_empty_rooms_and_count_a_room_beside_its_bosses()
    {
        using var files = new Files();
        var dungeon = files.Load("""{"_overrides":{"1":{"empty":[3],"sizes":{"2":[2,2,3,4]}}}}""");
        Assert.False(dungeon.Authored);
        Assert.Contains(3L, dungeon.EmptyRooms);
        Assert.Equal(new[] { 2, 2, 3, 4 }, dungeon.Sizes[2]);
        Assert.Equal(new long[] { 3, 1, 2 }, dungeon.Rooms);
    }

    [Theory]
    [InlineData("2147483648")]
    [InlineData("01")]
    [InlineData("-1")]
    public void Invalid_numeric_override_ids_are_reported(string id)
    {
        using var files = new Files();
        File.WriteAllText(files.Authored, "{\"_overrides\":{\"" + id + "\":{\"name\":\"Missing\"}},\"999\":{\"name\":\"Whole\",\"rooms\":[11]}}");
        var previous = DungeonManager.All;
        bool persisted = false;
        var error = Assert.Throws<InvalidDataException>(() =>
            DungeonManager.InitializeFromFiles(files.Base, files.Authored, () => { persisted = true; throw new InvalidOperationException("Unexpected persistence."); }));
        Assert.Contains(id, error.Message);
        Assert.False(persisted);
        Assert.Same(previous, DungeonManager.All);
    }

    [Fact]
    public void Absent_overrides_leave_existing_authored_loading_unchanged()
    {
        using var files = new Files();
        var dungeon = files.Load("""{"1":{"name":"Whole","rooms":[3,2,1],"door":1}}""");
        Derive(dungeon);
        Assert.True(dungeon.Authored);
        Assert.True(dungeon.KeepsADoor);
        Assert.Equal(new long[] { 3, 2, 1 }, dungeon.Rooms);
        Assert.Equal(1, dungeon.LastRoom);
    }

    [Fact]
    public void Without_sparse_overrides_a_bad_whole_record_keeps_legacy_base_fallback()
    {
        using var files = new Files();
        var dungeon = files.Load("""{"1":{"rooms":7}}""");
        Assert.False(dungeon.Authored);
        Assert.Equal("One", dungeon.Name);
        Assert.Equal(new long[] { 3, 1, 2 }, dungeon.Rooms);
    }
}
