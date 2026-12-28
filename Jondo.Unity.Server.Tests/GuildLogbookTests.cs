using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using static Jondo.Unity.Server.Network.GuildLogProtocol;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class GuildLogbookTests
{
    [Fact]
    public void Stored_details_survive_profile_changes_with_distinct_participants_and_selected_zero_effects()
    {
        const long actor = 9_123_456_789, target = actor + 1;
        var lines = new List<GuildStore.LogEntry>();
        void Add(int kind, byte[] payload) => lines.Add(new()
        {
            GuildId = 91, WhenMs = lines.Count + 1, Field = kind, Tab = TabOf(kind), Details = payload,
        });
        Add(ChestTabUnlocked, []);
        Add(LevelUp, LevelUpLine(7));
        Add(PlayerFlow, PlayerFlowLine(actor, "A", Flow.Left));
        Add(RankChange, RankLine(4, "R", RankAction.Created));
        Add(PlayerRank, PlayerRankLine(4, "R", target, "B", actor, "A"));
        Add(WeeklyStep, WeeklyStepLine(4, 8));
        Add(NextWeekly, NextWeeklyLine(actor, "A", 8));
        Add(MissionConfiguration, MissionConfigurationLine(actor, "A"));
        Add(MissionComplete, MissionCompleteLine(actor, "A", 17));
        Add(MissionReroll, MissionRerollLine(actor, "A", 17, 18));
        Add(RaidPurchase, RaidPurchaseLine(actor, "A", 29, "raid"));
        Add(GuildLogProtocol.RaidFinished, RaidFinishedLine(29, "raid"));
        Add(RaidDescription, RaidDescriptionLine(actor, "A", 29, "raid", "At the gate"));
        Add(RaidCaptain, RaidCaptainLine(actor, "A", target, "B", 29, "raid"));
        Add(RaidKicked, RaidKickedLine(actor, "A", target, "B", 29, "raid"));
        Add(Chest, ChestLine(actor, "A", ChestMove.Transfer, 6,
            Pb.New().Var(1, 41).Msg(2, Pb.New().Var(4, 0).Var(11, 99)).Var(3, 6).Var(4, 77), 2, 3));

        var codec = new GameCodec();
        var frame = codec.Decode(codec.Encode(new(GuildLogbookMessages.Snapshot(lines.AsEnumerable().Reverse()))));
        Assert.Null(frame.Uid);
        var book = Assert.IsType<GuildLogbookEvent>(frame.Content);
        var all = book.GlobalActivities.Concat(book.MissionActivities).Concat(book.RaidActivities).Concat(book.ChestActivities);
        Assert.Equal(Enumerable.Range(1, 16).Select(i => (long)i), all.Select(e => e.Date));
        Assert.Equal(16, all.Select(e => e.ActivityCase.GetType()).Distinct().Count());
        Assert.Equal(new GuildLogbookEntryMissionRerollActivity(17, actor, "A", 18),
            Assert.IsType<GuildLogbookEntryCaseMissionRerollActivity>(book.MissionActivities[1].ActivityCase).Value);
        Assert.Equal("At the gate", Assert.IsType<GuildLogbookEntryCaseRaidUpdateDescriptionActivity>(book.RaidActivities[2].ActivityCase).Value.Description);
        Assert.Equal(new GuildLogbookEntryRaidUpdateCaptainActivity(target, "raid", 29, "A", "B", actor),
            Assert.IsType<GuildLogbookEntryCaseRaidUpdateCaptainActivity>(book.RaidActivities[3].ActivityCase).Value);
        var move = Assert.IsType<GuildLogbookEntryCaseChestActivity>(Assert.Single(book.ChestActivities).ActivityCase).Value;
        Assert.Equal((2, 3, 6, 41, 77), (move.SourceTabId, move.DestinationTabId, move.Quantity, move.Object!.Gid, move.Object.Uid));
        Assert.Equal(new ObjectEffect(99, new ObjectEffectCaseValueInt(0)), Assert.Single(move.Object.Effects));
    }
}
