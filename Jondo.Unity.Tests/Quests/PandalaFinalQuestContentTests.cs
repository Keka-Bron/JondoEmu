using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class PandalaFinalQuestContentTests
{
    [Fact]
    public void Surivitna_requires_each_spirit_before_accepting_the_report()
    {
        using var quests = JsonDocument.Parse(File.ReadAllText(Paths.QuestsJson));
        var pending = quests.RootElement.GetProperty("steps").GetProperty("2813").GetProperty("objectives")
            .EnumerateArray().Select(objective => objective.GetInt32()).ToHashSet();
        Assert.True(pending.Remove(16651));

        using var dialogues = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/dialogues.json")));
        var report = dialogues.RootElement.GetProperty("dialogues").EnumerateArray()
            .Single(dialogue => dialogue.GetProperty("npc").GetInt32() == 5561)
            .GetProperty("lines").EnumerateArray().SelectMany(line => line.GetProperty("choices").EnumerateArray())
            .Single(choice => choice.GetProperty("reply").GetInt32() == 54488);
        var criterion = report.GetProperty("criterion").GetString()!;
        Assert.Equal(16651, report.GetProperty("completes").GetInt32());
        var valid = QuestCriterion.Judge(criterion, new SpiritFacts(pending));
        Assert.True(valid.FullyJudged);
        Assert.True(valid.Met);
        foreach (var missing in pending)
        {
            Assert.False(QuestCriterion.Judge(criterion,
                new SpiritFacts(pending.Where(objective => objective != missing).ToHashSet())).Met);
        }
        Assert.False(QuestCriterion.Judge(criterion, new SpiritFacts(pending, MapId: 207619073)).Met);
        Assert.False(QuestCriterion.Judge(criterion, new SpiritFacts(pending, ReportPending: false)).Met);
    }

    [Fact]
    public void The_haiku_cooldown_can_renew_into_exactly_the_roaming_markers()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(ItemLifetimes.AuthoredFile)));
        const int cooldown = 24129;
        Assert.Equal(120, ItemLifetimes.Parse(document.RootElement)[cooldown]);
        var renewal = ItemLifetimes.ParseRenewals(document.RootElement)[cooldown];
        Assert.Equal(Enumerable.Range(24119, 7), renewal.GivesOneOf);
        Assert.True(QuestCriterion.Judge(renewal.Criterion, new HaikuFacts(0)).Met);
        foreach (var marker in renewal.GivesOneOf.Append(24126).Append(cooldown))
        {
            Assert.False(QuestCriterion.Judge(renewal.Criterion, new HaikuFacts(marker)).Met);
        }
    }

    [Fact]
    public void Receiving_the_two_breaths_requires_the_handoff_and_the_finished_subquest()
    {
        var binding = QuestBindingContent.Load(Paths.ContentFile("quests/objectives.json")).Of(16995);
        Assert.NotNull(binding);
        Assert.Equal(2200, binding.QuestId);

        bool HandoffDone(int objectiveId) => objectiveId == 16994;
        bool SubquestFinished(string criterion) => criterion == "Qf=2201";

        Assert.False(binding.Met(_ => false, SubquestFinished));
        Assert.False(binding.Met(HandoffDone, _ => false));
        Assert.True(binding.Met(HandoffDone, SubquestFinished));
    }
    [Fact]
    public void The_suspect_reopens_on_the_combat_reply_while_the_fight_is_pending()
    {
        using var dialogues = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/dialogues.json")));
        var suspect = dialogues.RootElement.GetProperty("dialogues").EnumerateArray()
            .Single(row => row.GetProperty("npc").GetInt32() == 5959
                && row.GetProperty("map").GetInt64() == 211026178);
        Assert.Equal(43940, suspect.GetProperty("opening").GetInt32());

        var retry = suspect.GetProperty("openings").EnumerateArray().Single();
        Assert.Equal("Qa=2200&Qo>16989&Qo<16990", retry.GetProperty("criterion").GetString());
        var fightLine = suspect.GetProperty("lines").EnumerateArray()
            .Single(line => line.GetProperty("message").GetInt32() == retry.GetProperty("message").GetInt32());
        var reply = fightLine.GetProperty("choices").EnumerateArray().Single();
        Assert.Equal(57399, reply.GetProperty("reply").GetInt32());
        Assert.Equal(16989, reply.GetProperty("afterObjective").GetInt32());
        Assert.Equal(16990, reply.GetProperty("beforeObjective").GetInt32());
    }

    [Fact]
    public void The_goddess_in_the_prayer_room_appears_after_the_two_breaths()
    {
        using var spawns = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/spawns.json")));
        var goddess = spawns.RootElement.GetProperty("spawns").EnumerateArray()
            .Single(row => row.GetProperty("npc").GetInt32() == 5962
                && row.GetProperty("map").GetInt64() == 211294208
                && row.TryGetProperty("criterion", out _));
        var criterion = goddess.GetProperty("criterion").GetString()!;

        Assert.False(QuestCriterion.Judge(criterion, new PrayerRoomFacts(2200)).Met);
        Assert.True(QuestCriterion.Judge(criterion, new PrayerRoomFacts(2200, TwoBreaths: true)).Met);
        Assert.True(QuestCriterion.Judge(criterion, new PrayerRoomFacts(2202)).Met);
        Assert.True(QuestCriterion.Judge(criterion, new PrayerRoomFacts(0, Finished2200: true)).Met);
    }

    private sealed record PrayerRoomFacts(int ActiveQuest, bool TwoBreaths = false, bool Finished2200 = false)
        : IQuestFacts
    {
        public int Level => 200;
        public long MapId => 211294208;
        public bool Active(int questId) => questId == ActiveQuest;
        public bool Finished(int questId) => questId == 2200 && Finished2200;
        public bool ObjectiveDone(int objectiveId) => objectiveId == 16995 && TwoBreaths;
    }

    private sealed record SpiritFacts(HashSet<int> Done, long MapId = 207619072, bool ReportPending = true)
        : IQuestFacts
    {
        public int Level => 200;
        public bool Active(int questId) => questId == 2157;
        public bool Finished(int questId) => false;
        public bool ObjectiveDone(int objectiveId) => Done.Contains(objectiveId);
        public bool ObjectivePending(int objectiveId) => ReportPending && objectiveId == 16651;
    }

    private sealed record HaikuFacts(int Held) : IQuestFacts
    {
        public int Level => 200;
        public long MapId => 210764548;
        public bool Active(int questId) => questId == 2203;
        public bool Finished(int questId) => false;
        public bool ObjectiveDone(int objectiveId) => false;
        public long? Count(string op, long key, string flag) => op == "PO" ? (key == Held ? 1 : 0) : null;
    }
}
