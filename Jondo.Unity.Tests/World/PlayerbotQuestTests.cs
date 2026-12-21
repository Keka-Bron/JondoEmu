using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using QuestObjective = Jondo.Unity.World.Quests.QuestObjective;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>Planner regressions: no live account, world database, sockets or server startup.</summary>
public sealed class PlayerbotQuestTests
{
    private static NpcDialogue Dialogue(params DialogueLine[] lines) => new() { Opening = lines[0].Message, Lines = lines };
    private static DialogueLine Line(long message, params DialogueChoice[] choices) => new() { Message = message, Choices = choices };
    private static SimulatedPlayer.Step Border(long to) => new(SimulatedPlayer.StepKind.Border, to, Array.Empty<int>(), 0, 0, 0);

    [Fact]
    public async Task Only_native_progress_events_of_the_selected_protocol_update_quest_status()
    {
        var bot = new SimulatedPlayer(1, 900001) { IsPlayerbotManaged = true };
        var codec = new GameCodec();
        async Task Deliver(GameEvent message, int count, bool changed)
        {
            if (ClientGameProtocol.Read(codec.Encode(new(message))) is { } content) await bot.OnFrameAsync(content);
            Assert.Equal(count, bot.QuestProgressCount);
            Assert.Equal(changed, bot.TakeQuestChange());
            Assert.False(bot.TakeQuestChange());
        }
        await Deliver(new QuestStartedEvent(1), 0, true);
        await Deliver(new QuestObjectiveValidatedEvent(1, 2), 1, true);
        await Deliver(new QuestStepValidatedEvent(1, 3), 2, true);
        await Deliver(new QuestValidatedEvent(1), 2, true);
        await Deliver(new QuestObjectiveUpdatedEvent(2, null, 1), 2, false);
    }

    [Fact]
    public void A_dialogue_follows_the_useful_branch_instead_of_the_first_goodbye()
    {
        var tree = Dialogue(
            Line(100, new DialogueChoice { Reply = 1 }, new DialogueChoice { Reply = 2, Next = 200 }),
            Line(200, new DialogueChoice { Reply = 3, Next = 300 }),
            Line(300, new DialogueChoice { Reply = 4, StartsQuest = 77 }));

        long reply = SimulatedPlayer.QuestDialogueReply(tree, 100, new long[] { 1, 2 },
            choice => choice.QuestsItStarts().Contains(77));

        Assert.Equal(2, reply);
        Assert.Equal(0, SimulatedPlayer.QuestDialogueReply(tree, 100, new long[] { 1 },
            choice => choice.QuestsItStarts().Contains(77)));
    }

    [Fact]
    public void A_single_refusal_is_never_interpreted_as_acceptance()
    {
        var tree = Dialogue(Line(100, new DialogueChoice { Reply = 1 }));
        Assert.Equal(0, SimulatedPlayer.QuestDialogueReply(tree, 100, new long[] { 1 },
            choice => choice.QuestsItStarts().Contains(77)));
    }

    [Fact]
    public void Reused_reply_ids_are_disambiguated_by_the_native_visibility_filter()
    {
        var hidden = new DialogueChoice { Reply = 10, StartsQuest = 77, Criterion = "PL>199" };
        var shown = new DialogueChoice { Reply = 10 };
        var tree = Dialogue(Line(100, hidden, shown, new DialogueChoice { Reply = 20, Next = 200 }),
            Line(200, new DialogueChoice { Reply = 30, StartsQuest = 77 }));

        long reply = SimulatedPlayer.QuestDialogueReply(tree, 100, new long[] { 10, 20 },
            choice => choice.QuestsItStarts().Contains(77), currentChoice: choice => !ReferenceEquals(choice, hidden));

        Assert.Equal(20, reply);
    }

    [Fact]
    public void A_quest_forfeit_is_not_a_route_to_the_reward()
    {
        var tree = Dialogue(Line(100, new DialogueChoice { Reply = 1, Forfeits = 77, Completes = 900 },
            new DialogueChoice { Reply = 2, Completes = 900 }));

        Assert.Equal(2, SimulatedPlayer.QuestDialogueReply(tree, 100, new long[] { 1, 2 },
            choice => choice.Objectives().Contains(900)));
    }

    [Fact]
    public void Cyclic_or_unrelated_dialogue_ends_without_guessing_an_answer()
    {
        var tree = Dialogue(Line(100, new DialogueChoice { Reply = 1, Next = 200 }),
            Line(200, new DialogueChoice { Reply = 2, Next = 100 }));
        int evaluated = 0;

        Assert.Equal(0, SimulatedPlayer.QuestDialogueReply(tree, 100, new long[] { 1 }, choice =>
        {
            evaluated++;
            return false;
        }, maximumLines: 4));
        Assert.InRange(evaluated, 1, 4);
    }

    [Fact]
    public void A_nearby_route_prefers_walking_to_a_more_expensive_zaap()
    {
        var graph = new Dictionary<long, IReadOnlyList<SimulatedPlayer.Step>>
        {
            [1] = new[] { new SimulatedPlayer.Step(SimulatedPlayer.StepKind.Zaap, 4, Array.Empty<int>(), 0, 0, 0), Border(2) },
            [2] = new[] { Border(3) },
            [3] = new[] { Border(4) },
            [4] = Array.Empty<SimulatedPlayer.Step>(),
        };
        var route = SimulatedPlayer.QuestRouteTo(1, map => map == 4, map => graph[map]);

        Assert.NotNull(route);
        Assert.Equal(new long[] { 2, 3, 4 }, route!.Select(step => step.To));
    }

    [Fact]
    public void An_unreachable_goal_has_a_strict_map_budget()
    {
        int expanded = 0;
        var route = SimulatedPlayer.QuestRouteTo(1, map => map == 10_000, map =>
        {
            expanded++;
            return new[] { Border(map + 1), Border(Math.Max(1, map - 1)) };
        }, maximumMaps: 32);

        Assert.Null(route);
        Assert.Equal(32, expanded);
    }

    [Fact]
    public void A_refused_passage_is_not_retried_by_the_next_route()
    {
        var graph = new Dictionary<long, IReadOnlyList<SimulatedPlayer.Step>>
        {
            [1] = new[] { Border(2), Border(3) },
            [2] = Array.Empty<SimulatedPlayer.Step>(),
            [3] = new[] { Border(2) },
        };
        var route = SimulatedPlayer.QuestRouteTo(1, map => map == 2, map => graph[map],
            avoid: new HashSet<(long, long)> { (1, 2) });

        Assert.Equal(new long[] { 3, 2 }, route!.Select(step => step.To));
    }

    [Fact]
    public void Reservations_sum_consumed_deliveries_and_keep_reusable_tools()
    {
        var reserves = SimulatedPlayer.QuestReserveCounts(new[]
        {
            (Item: 10, Count: 4, Consumed: true), (10, 7, true), (10, 2, false),
            (20, 1, false), (20, 1, false), (20, 3, false),
            (0, 10, true), (30, -1, true),
        });

        Assert.Equal(13, reserves[10]);
        Assert.Equal(3, reserves[20]);
        Assert.Equal(2, reserves.Count);
    }

    [Fact]
    public void Huge_reservations_saturate_instead_of_becoming_sellable_negative_counts()
    {
        var reserves = SimulatedPlayer.QuestReserveCounts(new[]
        {
            (Item: 10, Count: int.MaxValue, Consumed: true), (10, int.MaxValue, true), (10, 1, false),
        });
        Assert.Equal(int.MaxValue, reserves[10]);
    }

    [Fact]
    public void Only_pending_and_future_steps_reserve_items_and_future_usage_tools_survive_sales()
    {
        static QuestObjective HandIn(int id, int item, int count) => new()
        {
            Id = id, TypeId = QuestCatalogue.BringItems, Parameters = new[] { 5, item, count },
        };
        var quest = new Quest
        {
            Id = 77,
            Steps = new[]
            {
                new QuestStep { Id = 100, Objectives = new[] { HandIn(1, 1000, 10) } },
                new QuestStep { Id = 200, Objectives = new[] { HandIn(2, 2000, 2), HandIn(3, 3000, 3) } },
                new QuestStep { Id = 300, Objectives = new[] { HandIn(4, 3000, 5), new QuestObjective { Id = 5 } } },
            },
        };
        var bindings = new QuestBindingBook();
        bindings.Add(new QuestBinding { ObjectiveId = 5, QuestId = 77, Kind = QuestBindingKind.Read, ItemId = 9000 });
        var requirements = SimulatedPlayer.QuestRequirements(quest, 200, new HashSet<int> { 2 }, bindings);
        var reserves = SimulatedPlayer.QuestReserveCounts(requirements);

        Assert.False(reserves.ContainsKey(1000));
        Assert.False(reserves.ContainsKey(2000));
        Assert.Equal(8, reserves[3000]);
        Assert.Equal(1, reserves[9000]);
        Assert.Empty(SimulatedPlayer.QuestRequirements(quest, 999, new HashSet<int>(), bindings));
    }
}
