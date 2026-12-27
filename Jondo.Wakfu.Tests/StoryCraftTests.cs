namespace Jondo.Wakfu.Tests;

public sealed class StoryCraftTests
{
    [Fact]
    public async Task The_recipe_goal_is_completed_at_a_workstation()
    {
        if (StoryBook.Shipped is not { } book)
            return;
        await using var server = new StoryServer(book.Client);
        Played played = await StoryPlayer.PlayAsync(book, server, 5156);
        Assert.True(played.How == Outcome.Ok, $"{played.Failure} {string.Join(", ", played.Skipped)}");
    }
}
