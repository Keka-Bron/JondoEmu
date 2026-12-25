using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Against the client's own archives when they are at hand (JONDO_WAKFU_CLIENT, or its folder beside the tree).</summary>
public sealed class MapTests
{
    internal static string? Client
    {
        get
        {
            if (Environment.GetEnvironmentVariable("JONDO_WAKFU_CLIENT") is { Length: > 0 } set)
                return set;
            for (DirectoryInfo? up = new(AppContext.BaseDirectory); up is not null; up = up.Parent)
                if (up.EnumerateDirectories("Cliente Wakfu*").FirstOrDefault() is { } found)
                    return found.FullName;
            return null;
        }
    }

    [Fact]
    public void Every_square_of_every_world_reads_and_sits_where_its_name_says()
    {
        if (Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        int squares = 0;
        Parallel.ForEach(Directory.EnumerateFiles(Path.Combine(client, "contents", "maps", "tplg"), "*.jar"), file =>
        {
            long world = long.Parse(Path.GetFileNameWithoutExtension(file));
            foreach (var ((x, y), block) in maps.BlocksOf(world))
            {
                Assert.Equal((x * MapBlock.Side, y * MapBlock.Side), (block.X, block.Y));
                for (int cell = 0; cell < MapBlock.Side * MapBlock.Side; cell++)
                    _ = block.At(block.X + cell % MapBlock.Side, block.Y + cell / MapBlock.Side).Count();
                Interlocked.Increment(ref squares);
            }
        });
        Assert.True(squares > 10_000, $"only {squares} squares");
    }

    [Fact]
    public void A_new_character_has_ground_under_its_feet()
    {
        if (Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        Assert.True(maps.CanStand(new Jondo.Wakfu.Server.WakfuSettings().Start));
        Assert.False(maps.CanStand(new Place(1071, 100_000, 0, 0)));
    }

    [Fact]
    public void A_flat_square_answers_for_all_its_cells_and_no_others()
    {
        MapBlock block = MapBlock.Read([0, 0xFF, 0xFF, 1, 0, 5, 0, 7, 0, 0, 0]);
        Assert.Equal((-18, 18), (block.X, block.Y));
        Assert.Equal(5, block.At(-1, 35).Single().Altitude);
        Assert.Throws<ArgumentOutOfRangeException>(() => block.At(0, 18));
    }
}
