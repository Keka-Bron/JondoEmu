namespace Jondo.Wakfu.Tests;

public sealed class StoryLevelTests
{
    [Theory]
    [InlineData(1647, false)]
    [InlineData(2715, true)]
    [InlineData(2771, true)]
    [InlineData(2930, true)]
    public async Task Level_goals_are_reached_without_skipping_the_required_action(int quest, bool requiresWin)
    {
        if (StoryBook.Shipped is not { } book)
            return;
        await using var server = new StoryServer(book.Client);
        Played played = await StoryPlayer.PlayAsync(book, server, quest);
        Assert.True(played.How == Outcome.Ok, $"{played.Failure} {string.Join(", ", played.Skipped)}");
        if (requiresWin)
            Assert.Contains(server.Said, line => line.StartsWith("fight ", StringComparison.Ordinal) && line.Contains(", won"));
    }
}
