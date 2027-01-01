using System.Collections.Concurrent;
using System.Text.Json;

namespace Jondo.Wakfu.Tests;

/// <summary>
/// The quests of our stories, played against the server as a player would. Those that pass, whole or with some goal
/// skipped, are listed beside the tests, in story_baseline.json, and none of them may do worse: some of each story are played every time, and with JONDO_PLAY_STORIES
/// all of them (or those numbered in it). JONDO_PLAY_REPORT is a folder that gets what came of each one, a line for a quest.
/// </summary>
public abstract class StoryPlays(int part) : IAsyncLifetime
{
    private const int Parts = 6;

    /// <summary>One of so many of the quests that pass is played every time.</summary>
    private const int Sample = 5;

    private static readonly Lazy<Dictionary<string, Dictionary<string, int[]>>> Passing = new(() =>
        JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, int[]>>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "story_baseline.json")))!);

    private StoryServer? _server;

    private static string Wanted => Environment.GetEnvironmentVariable("JONDO_PLAY_STORIES") ?? "";

    protected static TheoryData<string> Of(int part) => [.. StoryBook.Shipped is not { } book ? ["none"] : InParts(book)[part]];

    /// <summary>So shared that every part has about as much to do.</summary>
    private static List<string>[] InParts(StoryBook book)
    {
        List<string>[] parts = [.. Enumerable.Range(0, Parts).Select(_ => new List<string>())];
        int[] sizes = new int[Parts];
        foreach (var (story, quests) in book.Stories.OrderByDescending(each => each.Value.Count).ThenBy(each => each.Key))
        {
            int least = Array.IndexOf(sizes, sizes.Min());
            parts[least].Add(story);
            sizes[least] += quests.Count + 1;
        }

        return parts;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_server is { } server)
            await server.DisposeAsync();
    }

    protected async Task PlayAsync(string story)
    {
        if (StoryBook.Shipped is not { } book)
            return;
        _ = part;
        Dictionary<int, Outcome> passing = Passing.Value.Values.SelectMany(each => each).SelectMany(each => each.Value, (each, quest) => (quest, How: Enum.Parse<Outcome>(each.Key))).ToDictionary(each => each.quest, each => each.How);
        int[] only = [.. Wanted.Split(',').Select(each => int.TryParse(each, out int quest) ? quest : 0).Where(quest => quest != 0)];
        IEnumerable<int> chosen = only.Length > 0 ? book.Stories[story].Where(only.Contains) : Wanted.Length > 0 ? book.Stories[story] 
            : Passing.Value.GetValueOrDefault(story, []).Values.SelectMany(each => each).Order().Where((_, index) => index % Sample == 0);
        string? report = Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } folder ? Path.Combine(folder, $"{story}.jsonl") : null;
        if (report is not null)
            File.Delete(report);
        List<string> broken = [];
        foreach (int quest in chosen)
        {
            // A targeted replay can leave almost all story partitions empty.
            _server ??= new StoryServer(book.Client);
            Played each = await StoryPlayer.PlayAsync(book, _server, quest);
            bool Worse() => passing.TryGetValue(quest, out Outcome before) && each.How > before && (each.How == Outcome.Failed || !each.Skipped.All(what => what.StartsWith(StoryPlayer.RulesOfAFight, StringComparison.Ordinal)));
            if (Worse())
                each = await StoryPlayer.PlayAsync(book, _server, quest);              // a fight may have gone badly
            if (quest is 5146 or 5161)
            {
                Assert.Equal(Outcome.Ok, each.How);
                Assert.Empty(each.Skipped);
                Assert.DoesNotContain(".strength", each.Commands.Keys);
                Assert.Contains(each.Scenes, scene => scene is { Scene: 2548, Moment: 22532, Acknowledged: 22532 });
                Assert.Contains(quest, each.Completions);
            }
            if (Worse())
                broken.Add($"quest {quest}: {each.How} {each.Failure}{string.Join("; ", each.Skipped)}");
            if (report is not null)
                await File.AppendAllLinesAsync(report, [JsonSerializer.Serialize(new { each.Quest, How = each.How.ToString(), each.Skipped, each.Notes, each.Failure, each.PlayedQuest, each.Scenes, each.Dialogs, each.Completions, each.Commands, Took = (int)each.Took.TotalMilliseconds })]);
        }

        Assert.True(broken.Count == 0, $"{story} does worse: {string.Join(Environment.NewLine, broken)}");
    }
}

public sealed class StoryPlay1Tests() : StoryPlays(0)
{
    [Fact]
    public void Full_survey_has_one_route_per_visible_client_quest()
    {
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_STORIES") != "catalogue") return;
        var book = Assert.IsType<StoryBook>(StoryBook.Shipped);
        int[] selected = [.. book.Stories.Values.SelectMany(ids => ids)];
        Assert.Equal(selected.Length, selected.Distinct().Count());
        var visible = book.Quests.Quests.Values.Where(q => q.Visible && q.Kind is >= 1 and <= 5)
            .Select(q => new { q.Id, q.Category, q.Level }).OrderBy(q => q.Id).ToArray();
        Assert.NotEmpty(visible);
        Assert.Empty(visible.Select(q => q.Id).Except(selected));
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } path)
            File.WriteAllText(Path.Combine(path, "catalogue.json"), JsonSerializer.Serialize(visible));
    }

    public static TheoryData<string> Stories => Of(0);

    [Theory, MemberData(nameof(Stories))]
    public Task Its_quests_are_played_to_the_end(string story) => PlayAsync(story);
}

public sealed class StoryPlay2Tests() : StoryPlays(1)
{
    public static TheoryData<string> Stories => Of(1);

    [Theory, MemberData(nameof(Stories))]
    public Task Its_quests_are_played_to_the_end(string story) => PlayAsync(story);
}

public sealed class StoryPlay3Tests() : StoryPlays(2)
{
    public static TheoryData<string> Stories => Of(2);

    [Theory, MemberData(nameof(Stories))]
    public Task Its_quests_are_played_to_the_end(string story) => PlayAsync(story);
}

public sealed class StoryPlay4Tests() : StoryPlays(3)
{
    public static TheoryData<string> Stories => Of(3);

    [Theory, MemberData(nameof(Stories))]
    public Task Its_quests_are_played_to_the_end(string story) => PlayAsync(story);
}

public sealed class StoryPlay5Tests() : StoryPlays(4)
{
    public static TheoryData<string> Stories => Of(4);

    [Theory, MemberData(nameof(Stories))]
    public Task Its_quests_are_played_to_the_end(string story) => PlayAsync(story);
}

public sealed class StoryPlay6Tests() : StoryPlays(5)
{
    public static TheoryData<string> Stories => Of(5);

    [Theory, MemberData(nameof(Stories))]
    public Task Its_quests_are_played_to_the_end(string story) => PlayAsync(story);
}
