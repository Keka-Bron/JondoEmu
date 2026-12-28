using System.Text;
using System.Text.Json;
using Jondo.Unity.Server;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class MapCellDataTests
{
    [Fact]
    public void Generated_tables_are_read_during_backup_and_handed_off_only_once()
    {
        var preload = new MapManager.CellPreload();
        var data = new MapCellData();
        var messages = new List<string>();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var limit = TimeSpan.FromSeconds(10);
        preload.DuringBackup(() =>
        {
            try
            {
                Assert.True(started.Wait(limit));
                Assert.Null(preload.Take(messages.Add));
                Assert.Empty(messages);
            }
            finally { release.Set(); }
        }, report =>
        {
            report("fight");
            started.Set();
            if (!release.Wait(limit)) throw new TimeoutException();
            data.ReadEdges("""{"1":[3]}"""u8);
            report("edge");
            return data;
        });

        Assert.Same(data, preload.Take(messages.Add));
        Assert.Equal(3, Assert.Single(data.Edge[1]));
        Assert.Null(preload.Take(messages.Add));
        Assert.Equal(new[] { "fight", "edge" }, messages);
    }

    [Fact]
    public void Backup_failure_drains_the_reader_and_remains_the_startup_error()
    {
        var preload = new MapManager.CellPreload();
        var failure = new IOException("backup failed");
        using var release = new ManualResetEventSlim();
        bool finished = false;
        var thrown = Assert.Throws<IOException>(() => preload.DuringBackup(() =>
        {
            release.Set();
            throw failure;
        }, report =>
        {
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            report("not published");
            finished = true;
            throw new InvalidDataException();
        }));
        Assert.Same(failure, thrown);
        Assert.True(finished);
        Assert.Null(preload.Take(_ => Assert.Fail("failed startup published cells")));
    }

    [Fact]
    public void Unexpected_reader_failure_leaves_the_synchronous_load_available()
    {
        var preload = new MapManager.CellPreload();
        bool backedUp = false;
        preload.DuringBackup(() => backedUp = true, _ => throw new IOException());
        Assert.True(backedUp);
        Assert.Null(preload.Take(_ => Assert.Fail("failed read published cells")));
    }

    [Fact]
    public void Membership_and_iteration_match_every_position_in_the_grid()
    {
        var data = new MapCellData();
        int[] all = Enumerable.Range(0, MapGeometry.MaxCells).ToArray();
        int[] sparse = [0, 1, 63, 64, 127, 128, 511, 512, 559];
        data.ReadFight(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<long, object>
        {
            [9000000001] = new { b = sparse, f = all },
            [2] = new { f = sparse, b = Array.Empty<int>() },
        }));
        var floor = data.Fight[9000000001];
        var opaque = data.Sight[9000000001];
        Assert.Equal(all.Length, floor.Count);
        Assert.Equal(all, floor.ToArray());
        Assert.Equal(sparse, opaque.ToArray());
        Assert.True(opaque.SetEquals(data.Fight[2]));
        Assert.False(opaque.SetEquals(floor));
        Assert.False(data.Sight.ContainsKey(2));
        for (int i = -1; i <= 576; i++)
        {
            Assert.Equal(MapGeometry.IsValid(i), floor.Contains(i));
            Assert.Equal(sparse.Contains(i), opaque.Contains(i));
        }
    }

    [Fact]
    public void Preserves_first_occurrence_order_and_ignores_unknown_fields()
    {
        var data = new MapCellData();
        data.ReadFight("""
            {"comment":{"f":[100]}, "1":{"extra":{"f":[50]},"f":[1,1,65,66,2,65],"b":[0,0,559]}}
            """u8);
        Assert.Single(data.Fight);
        Assert.Equal(new[] { 1, 65, 66, 2 }, data.Fight[1].ToArray());
        Assert.Equal(2, data.Sight[1].Count);
        Assert.Equal(new[] { 0, 559 }, data.Sight[1].ToArray());
    }

    [Fact]
    public void Patches_preserve_missing_versus_empty_rows_and_do_not_create_border_coverage()
    {
        var data = new MapCellData();
        data.ReadWalkable("""{"1":[2,5],"2":[],"3":[0,1,2]}"""u8);
        data.ReadEdges("""{"1":[3,4],"2":[]}"""u8);
        data.ReadFight("""{"1":{"f":[2],"b":[5]},"2":{"f":[]}}"""u8);
        var unchanged = data.Walkable[3];
        data.Apply([
            new() { MapId = 1, Cell = 2, WalkableInFight = false },
            new() { MapId = 1, Cell = 3, Walkable = false },
            new() { MapId = 1, Cell = 1, Walkable = true, BlocksSight = true },
            new() { MapId = 2, Cell = 8, Walkable = true },
            new() { MapId = 4, Cell = 7, BlocksSight = false },
        ]);
        Assert.Same(unchanged, data.Walkable[3]);
        Assert.Equal(new[] { 2, 5, 1 }, data.Walkable[1].ToArray());
        Assert.Empty(data.Fight[1]);
        Assert.True(data.Sight[1].SetEquals([1, 5]));
        Assert.True(data.Edge[1].SetEquals([1, 4]));
        Assert.Equal(8, Assert.Single(data.Walkable[2]));
        Assert.False(data.Edge.ContainsKey(2));
        Assert.False(data.Fight.ContainsKey(2));
        Assert.Empty(data.Sight[4]);
    }

    [Fact]
    public void Invalid_file_does_not_publish_a_partial_table()
    {
        var data = new MapCellData();
        data.ReadEdges(Encoding.UTF8.GetBytes("\uFEFF{\"1\":[559]}"));
        Assert.ThrowsAny<JsonException>(() => data.ReadEdges("""{"2":[1,2],"3":[3"""u8));
        Assert.False(data.Edge.ContainsKey(2));
        Assert.Equal(559, Assert.Single(data.Edge[1]));
    }
}
