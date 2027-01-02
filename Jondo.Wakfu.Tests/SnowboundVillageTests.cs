using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Tests;

/// <summary>The Snowbound Village, where a quest is begun by what is read, found or looked at closely.</summary>
public sealed class SnowboundVillageTests
{
    /// <summary>The flasks are for the distillery: having the five ends the goal and leaves them in the bags.</summary>
    [Fact]
    public async Task The_flasks_of_rum_are_kept_for_the_distillery()
    {
        Assert.Equal(new Dictionary<int, int> { [15853] = 5 }, QuestContent.Load(new WakfuSettings().ContentFolder).Goals[2144].Hold);
        await PlayAsync(1186, 1187, 1188);
    }

    /// <summary>"You can launch a quest using this item": the ice fragment of a Northern Chafer, once it is looked at closely.</summary>
    [Fact]
    public Task The_ice_fragment_begins_a_quest_when_it_is_used() => PlayAsync(1217, 1220, 1221);

    private static async Task PlayAsync(params int[] quests)
    {
        if (StoryBook.Shipped is not { } book)
            return;
        await using var server = new StoryServer(book.Client);
        foreach (int quest in quests)
        {
            Played played = await StoryPlayer.PlayAsync(book, server, quest);
            Assert.True(played.How == Outcome.Ok, $"quest {quest}: {played.Failure} {string.Join(", ", played.Skipped)}");
        }
    }
}
