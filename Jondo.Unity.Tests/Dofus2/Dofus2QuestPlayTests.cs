using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Every quest that an NPC of the 2.07 offers can be started and finished. Without the client it checks nothing.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2QuestPlayTests
{
    [Fact]
    public async Task Every_quest_that_starts_can_be_finished()
    {
        if (Dofus2Maps.FindClient() is null) return;
        Jondo.Unity.Server.Managers.Quests.Load(); // the alignment levels
        using (await MsgsSeat.ComeAsync()) Dofus2QuestPlayer.Learn();
        var stuck = new List<string>();
        var quests = Dofus2QuestContent.Quests.Order().ToList();
        Assert.True(quests.Count > 500, $"only {quests.Count} quests");
        // JONDO_QUEST_ONLY plays only some, to see why one gets stuck.
        if (Environment.GetEnvironmentVariable("JONDO_QUEST_ONLY") is { Length: > 0 } only) quests = [.. only.Split(',').Select(int.Parse)];
        var notes = new List<string>();
        string report = Environment.GetEnvironmentVariable("JONDO_QUEST_REPORT") ?? "";
        if (report.Length > 0) File.WriteAllText(report + ".now", "");
        var clockwork = Jondo.Unity.World.Quests.QuestCriterion.Clock;
        foreach (int quest in quests)
        {
            using var seat = await MsgsSeat.ComeAsync();
            var player = new Dofus2QuestPlayer(seat);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (!await player.PlayAsync(quest)) stuck.Add($"{quest}: {player.Trouble}{(quests.Count < 100 ? $" [{player.Trail}]" : "")}");
                else if (player.Unready.Count > 0) stuck.Add($"{quest}: asks for {string.Join(',', player.Unready)}, which nothing begins");
            }
            catch (Exception ex) { stuck.Add($"{quest}: {ex.GetType().Name} {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(":line") || l.Contains("Dofus2"))}"); }
            if (player.Shopped.Count > 0) stuck.Add($"{quest}: only the shop that sells everything has {string.Join(',', player.Shopped)}");
            if (report.Length > 0) File.AppendAllText(report + ".now", $"{quest} {clock.ElapsedMilliseconds} ms {GC.GetTotalMemory(false) >> 20} MB{Environment.NewLine}");
            if (clock.Elapsed.TotalSeconds > 5) notes.Add($"slow {quest}: {clock.Elapsed.TotalSeconds:0} s, {GC.GetTotalMemory(false) >> 20} MB");
        }
        Jondo.Unity.World.Quests.QuestCriterion.Clock = clockwork;
        if (report.Length > 0) File.WriteAllLines(report, [.. stuck, .. notes]);
        Assert.True(stuck.Count == 0, $"{stuck.Count} quests cannot be finished: {string.Join(" | ", stuck.Take(8))}");
    }
}
