using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Dofus2.Data;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>What the NPCs say about a quest when coming to them closes an objective, and while something is missing.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2QuestLinesTests
{
    private static List<Dofus2QuestContent.Closer> Lines() => Dofus2QuestContent.Closers.Where(c => c.Says > 0).ToList();

    private static List<(int Message, string Criterion)> Openings(int npc)
    {
        string file = Paths.ContentFile($"dofus2/quests/dialogs/{npc}.json");
        return !File.Exists(file) ? [] : JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("start").EnumerateArray()
            .Select(o => (o.GetProperty("message").GetInt32(), o.TryGetProperty("criterion", out var c) ? c.GetString()! : "")).ToList();
    }

    /// <summary>The message the NPC opens with, coming to it on a map where it stands for the character; null if it is on none.</summary>
    private static async Task<NpcDialogQuestionMessage?> TalkAsync(MsgsSeat seat, int npc)
    {
        foreach (long map in Dofus2Npcs.Peopled.Order().Where(m => Dofus2Npcs.On(m).Any(n => n.NpcId == npc)))
        {
            seat.Player.MapId = map;
            if (Dofus2Npcs.OnScreen(seat.Player).Find(n => n.NpcId == npc) is not { } there) continue;
            await seat.HeardAsync();
            await Dofus2Npcs.ActAsync(seat.Player, there.ActorId, 3);
            var asked = (await seat.HeardAsync()).OfType<NpcDialogQuestionMessage>().LastOrDefault();
            await Dofus2Npcs.CloseAsync(seat.Player);
            return asked;
        }
        return null;
    }

    [Fact]
    public void Every_line_is_one_of_its_npcs_in_the_client()
    {
        if (Dofus2Maps.FindClient() is not { } client || !Dofus2QuestPlayer.Ready()) return;
        var messages = D2oFile.Open(Path.Combine(client, "data", "common", "Npcs.d2o")).ReadAll().ToDictionary(n => Convert.ToInt32(n["id"]),
            n => ((IList)n["dialogMessages"]!).Cast<IList>().Select(m => Convert.ToInt32(m[0])).ToHashSet());
        Assert.NotEmpty(Lines());
        Assert.All(Lines(), c => Assert.True(c.Kind == "talk" && messages[c.Npc].Contains(c.Says), $"NPC {c.Npc}, objective {c.Objective}: {c.Says}"));
    }

    /// <summary>The objective closes, and the NPC says its line, another it says for a quest, or an opening; never its own greeting.</summary>
    [Fact]
    public async Task An_npc_says_its_line_when_it_closes_the_objective()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        int own = 0, met = 0;
        var wrong = new List<string>();
        foreach (var closer in Lines())
        {
            using var seat = await MsgsSeat.ComeAsync();
            var player = new Dofus2QuestPlayer(seat);
            if (closer.Criterion.Length > 0) await player.MeetAsync(closer.Criterion);
            await player.MeetAsync($"Qo={closer.Objective}");
            foreach (int before in closer.After) await player.MeetAsync($"Xd={before}");
            foreach (var (item, count) in closer.Need) await player.MeetAsync($"PO>{item},{count - 1}");
            Assert.True(Dofus2Quests.Awaits(seat.Player, closer.Quest, closer.Objective), $"objective {closer.Objective} is not awaited");
            if (await TalkAsync(seat, closer.Npc) is not { } asked) continue;
            met++;
            Assert.False(Dofus2Quests.Awaits(seat.Player, closer.Quest, closer.Objective), $"NPC {closer.Npc} does not close {closer.Objective}");
            if (asked.MessageIdValue == closer.Says) own++;
            else if (!Lines().Any(c => c.Npc == closer.Npc && c.Says == asked.MessageIdValue) && Openings(closer.Npc).All(o => o.Message != asked.MessageIdValue))
                wrong.Add($"{closer.Npc}:{closer.Objective} {closer.Says}->{asked.MessageIdValue}");
        }
        Assert.True(wrong.Count == 0, string.Join(" | ", wrong));
        Assert.True(own * 10 > met * 9, $"only {own} of {met} say their own line");
    }

    /// <summary>An opening that waits for something of a quest is what the NPC says until it is brought, and nothing closes.</summary>
    [Theory]
    [InlineData(486, 74, 2153)]
    [InlineData(462, 42, 1923)]
    [InlineData(739, 469, 3062)]
    [InlineData(84, 879, 3962)]
    public async Task An_npc_reminds_of_what_is_missing(int npc, int objective, int message)
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qo={objective}");
        int quest = Dofus2QuestContent.Closers.First(c => c.Objective == objective).Quest;
        for (int visit = 0; visit < 2; visit++)
        {
            Assert.Equal(message, (int)(await TalkAsync(seat, npc))!.MessageIdValue);
            Assert.True(Dofus2Quests.Awaits(seat.Player, quest, objective));
        }
    }
}
