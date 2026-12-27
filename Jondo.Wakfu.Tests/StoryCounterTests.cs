namespace Jondo.Wakfu.Tests;

public sealed class StoryCounterTests
{
    [Fact]
    public async Task Wins_advance_the_story_counter_without_skipping_the_goal()
    {
        if (StoryBook.Shipped is not { } book)
            return;
        await using var server = new StoryServer(book.Client);
        Played played = await StoryPlayer.PlayAsync(book, server, 4283);
        Assert.True(played.How == Outcome.Ok, $"{played.Failure} {string.Join(", ", played.Skipped)}");
        Assert.Contains(server.Said, line => line.StartsWith("fight ", StringComparison.Ordinal) && line.Contains(", won"));
    }
}
