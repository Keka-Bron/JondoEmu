using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;
using Closer = Jondo.Unity.Server.Dofus2.Dofus2QuestContent.Closer;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Each thing that moves a 2.07 quest, on quests of the content itself. Without the client it checks nothing.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2QuestActionTests
{
    private static Closer First(Func<Closer, bool> which) =>
        Dofus2QuestContent.Closers.First(c => c.After.Count == 0 && c.Criterion.Length == 0 && which(c));

    /// <summary>A character whose quest waits for that objective, and nothing else of it done.</summary>
    private static async Task<MsgsSeat> AtAsync(Func<Closer, bool> which)
    {
        var seat = await MsgsSeat.ComeAsync();
        await UpToAsync(seat, First(which));
        return seat;
    }

    private static async Task UpToAsync(MsgsSeat seat, Closer closer)
    {
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qo={closer.Objective}");
        Assert.True(Dofus2Quests.Awaits(seat.Player, closer.Quest, closer.Objective), $"{closer.Quest}:{closer.Objective}");
    }

    private static bool Waits(MsgsSeat seat, Closer closer) => Dofus2Quests.Awaits(seat.Player, closer.Quest, closer.Objective);

    private static Task BeatAsync(MsgsSeat seat, int monster, int count, bool won = true, long map = 0)
    {
        var player = seat.Player;
        var fight = Dofus2Fight.Of(player.MapId, new Dofus2Fighter
            { Id = (int)player.ActorId, Team = 0, Look = new EntityLook(), Level = player.Level, Player = player });
        return Dofus2QuestWatch.FightOverAsync(player, fight, won, map > 0 ? map : player.MapId, Enumerable.Repeat((monster, 1), count).ToList());
    }

    [Fact]
    public async Task Kills_add_up_over_fights_won_and_survive_a_restart()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        static bool Which(Closer c) => c is { Kind: "kill", Together: false, Count: > 2, Maps.Count: 0 };
        using var seat = await AtAsync(Which);
        var closer = First(Which);
        int monster = closer.Monsters.First();
        await BeatAsync(seat, monster, closer.Count, won: false);
        await BeatAsync(seat, monster, closer.Count - 1);
        Assert.True(Waits(seat, closer));
        Dofus2QuestMemory.Reload();
        await BeatAsync(seat, monster, 1);
        Assert.False(Waits(seat, closer));

        // Taken again, it counts from nothing.
        await UpToAsync(seat, closer);
        await BeatAsync(seat, monster, 1);
        Assert.True(Waits(seat, closer));
    }

    [Fact]
    public async Task Monsters_asked_for_in_one_fight_do_not_add_up()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        static bool Which(Closer c) => c is { Kind: "kill", Together: true, Count: > 1, Maps.Count: 0 };
        using var seat = await AtAsync(Which);
        var closer = First(Which);
        for (int i = 0; i < closer.Count; i++) await BeatAsync(seat, closer.Monsters.First(), closer.Count - 1);
        Assert.True(Waits(seat, closer));
        await BeatAsync(seat, closer.Monsters.First(), closer.Count);
        Assert.False(Waits(seat, closer));
    }

    [Fact]
    public async Task A_kill_that_names_its_map_counts_nowhere_else()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        static bool Which(Closer c) => c is { Kind: "kill", Maps.Count: > 0 };
        using var seat = await AtAsync(Which);
        var closer = First(Which);
        await BeatAsync(seat, closer.Monsters.First(), closer.Count);
        Assert.True(Waits(seat, closer));
        await BeatAsync(seat, closer.Monsters.First(), closer.Count, map: closer.Maps.First());
        Assert.False(Waits(seat, closer));
    }

    [Fact]
    public async Task An_npc_takes_what_it_asked_for_only_when_it_is_all_there()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        static bool Which(Closer c) => c is { Kind: "talk", Soul: null, Take: [{ Count: > 1 }] };
        using var seat = await AtAsync(Which);
        var closer = First(Which);
        var (item, count) = closer.Take[0];
        await Dofus2Inventory.GiveAsync(seat.Player, item, count - 1);
        await Dofus2QuestWatch.TalkedAsync(seat.Player, closer.Npc);
        Assert.True(Waits(seat, closer));
        Assert.Equal(count - 1, Dofus2QuestWatch.Held(seat.Player, item));
        await Dofus2Inventory.GiveAsync(seat.Player, item, 3);
        await Dofus2QuestWatch.TalkedAsync(seat.Player, closer.Npc);
        Assert.False(Waits(seat, closer));
        Assert.Equal(2, Dofus2QuestWatch.Held(seat.Player, item));
    }

    [Fact]
    public async Task An_npc_takes_the_soul_it_asked_for_and_no_other()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        static bool Which(Closer c) => c.Soul is { Count: 1 };
        using var seat = await AtAsync(Which);
        var closer = First(Which);
        void Capture(int monster) => seat.Player.Inventory.Add(Dofus2Items.Insert(seat.Player.Character.Id, 7010, 1, Dofus2Items.Bag,
            [(Dofus2Captures.SoulEffect, monster * 16 + 1)]));
        Capture(closer.Soul!.Value.Monster + 1);
        await Dofus2QuestWatch.TalkedAsync(seat.Player, closer.Npc);
        Assert.True(Waits(seat, closer));
        Capture(closer.Soul!.Value.Monster);
        await Dofus2QuestWatch.TalkedAsync(seat.Player, closer.Npc);
        Assert.False(Waits(seat, closer));
        Assert.Equal(1, Dofus2QuestWatch.Held(seat.Player, 7010));
    }

    [Fact]
    public async Task An_item_only_shown_stays_in_the_bag()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        int objective = Dofus2QuestContent.Quests.Order().SelectMany(q => Dofus2Quests.StepsOf(q)[0].Objectives)
            .First(o => Dofus2Quests.ShownFor(o) is not null);
        int quest = Dofus2Quests.QuestOfObjective(objective);
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qo={objective}");
        var (item, count) = Dofus2Quests.ShownFor(objective)!.Value;
        int before = Dofus2QuestWatch.Held(seat.Player, item);
        if (before < count)
        {
            await Dofus2QuestWatch.HandAsync(seat.Player, quest, objective);
            Assert.True(Dofus2Quests.Awaits(seat.Player, quest, objective));
            await Dofus2Inventory.GiveAsync(seat.Player, item, count - before);
        }
        await Dofus2QuestWatch.HandAsync(seat.Player, quest, objective);
        Assert.False(Dofus2Quests.Awaits(seat.Player, quest, objective));
        Assert.Equal(Math.Max(before, count), Dofus2QuestWatch.Held(seat.Player, item));
    }

    [Fact]
    public async Task A_criterion_tells_worn_from_carried()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        const int cape = 2429;
        await Dofus2Inventory.GiveAsync(seat.Player, cape, 1);
        Assert.True(Dofus2QuestContent.Holds(seat.Player, $"PO>{cape},0"));
        Assert.False(Dofus2QuestContent.Holds(seat.Player, $"POE{cape}"));
        seat.Player.Inventory.First(i => i.Gid == cape).Position = 7;
        Assert.True(Dofus2QuestContent.Holds(seat.Player, $"POE{cape}"));
    }

    [Fact]
    public async Task An_item_made_for_one_name_is_refused_to_the_others()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        foreach (int item in new[] { 8575, 6713 })
        {
            var template = Dofus2Items.Template(item)!;
            Assert.Contains("PN~", template.Criteria);
            Assert.False(Dofus2ItemCriteria.Meets(seat.Player, template));
        }
    }

    [Fact]
    public async Task A_reply_hands_over_what_the_objective_asks()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        int objective = 0;
        foreach (int quest in Dofus2QuestContent.Quests.Order())
            if ((objective = Dofus2Quests.StepsOf(quest)[0].Objectives.FirstOrDefault(o => Dofus2Quests.BroughtFor(o) is { Count: > 1 })) != 0) break;
        Assert.NotEqual(0, objective);
        int its = Dofus2Quests.QuestOfObjective(objective);
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qo={objective}");
        var (item, count) = Dofus2Quests.BroughtFor(objective)!.Value;
        int before = Dofus2QuestWatch.Held(seat.Player, item);
        await Dofus2Inventory.GiveAsync(seat.Player, item, count - 1 - before);
        await Dofus2QuestWatch.HandAsync(seat.Player, its, objective);
        Assert.True(Dofus2Quests.Awaits(seat.Player, its, objective));
        await Dofus2Inventory.GiveAsync(seat.Player, item, 1);
        await Dofus2QuestWatch.HandAsync(seat.Player, its, objective);
        Assert.False(Dofus2Quests.Awaits(seat.Player, its, objective));
    }

    [Fact]
    public async Task Coming_to_the_map_closes_its_objective()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        static bool Which(Closer c) => c is { Kind: "enter", Need.Count: 0 };
        using var seat = await AtAsync(Which);
        var closer = First(Which);
        await Dofus2QuestWatch.MovedAsync(seat.Player);
        Assert.True(Waits(seat, closer));
        seat.Player.MapId = closer.Maps.First();
        await Dofus2QuestWatch.MovedAsync(seat.Player);
        Assert.False(Waits(seat, closer));
    }

    [Fact]
    public async Task An_element_can_be_used_while_the_quest_wants_it()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var used = Dofus2QuestContent.Closers.SelectMany(c => c.Elements.Distinct()).ToLookup(e => e);
        var closer = Dofus2QuestContent.Closers.First(c => c.Kind == "click" && c.Objective > 0 && c.Need.Count == 0 && c.Criterion.Length == 0
            && !c.Only && !c.All && c.Fight.Count == 0 && used[c.Elements[0]].Count() == 1);
        var (map, element) = closer.Elements[0];
        using var seat = await MsgsSeat.ComeAsync();
        var watch = new Dofus2QuestWatch();
        List<uint> Shown()
        {
            var message = new MapComplementaryInformationsDataMessage { InteractiveElements = [] };
            watch.Furnish(seat.Player, message);
            return message.InteractiveElements.Select(e => e.ElementId).ToList();
        }
        seat.Player.MapId = map;
        Assert.DoesNotContain((uint)element, Shown());
        await UpToAsync(seat, closer);
        foreach (int before in closer.After) await Dofus2Quests.ValidateObjectiveAsync(seat.Player, closer.Quest, before);
        seat.Player.MapId = map;
        Assert.Contains((uint)element, Shown());
        await seat.HeardAsync();
        Assert.True(await watch.UseAsync(seat.Player, element, (uint)(element * 8 + 8)));
        Assert.False(Waits(seat, closer));
        Assert.Contains(await seat.HeardAsync(), m => m is InteractiveUsedMessage used && used.ElemId == (uint)element);
        Assert.True(Dofus2QuestMemory.Has(seat.Player, element));
    }

    [Theory]
    [InlineData("gather")]
    [InlineData("craft")]
    public async Task What_the_jobs_make_counts(string kind)
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var kept = Dofus2QuestContent.Closers;
        var model = First(c => c is { Kind: "kill", Together: false, Count: > 2 });
        const int wheat = 289;
        try
        {
            Dofus2QuestContent.Closers = [new Closer(model.Quest, model.Objective, kind, "") { Item = wheat, Count = 5 }];
            await UpToAsync(seat, model);
            Task Make(int item, int count) => kind == "gather" ? Dofus2QuestWatch.GatheredAsync(seat.Player, item, count)
                : Dofus2QuestWatch.CraftedAsync(seat.Player, item, count);
            await Make(wheat + 1, 9);
            await Make(wheat, 4);
            Assert.True(Waits(seat, model));
            await Make(wheat, 1);
            Assert.False(Waits(seat, model));
        }
        finally { Dofus2QuestContent.Closers = kept; }
    }

    [Fact]
    public async Task A_resource_hides_something_while_the_quest_wants_it()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var hidden = Dofus2QuestContent.Loots.First(l => l.Resource > 0 && l.Criterion.StartsWith("Qo="));
        using var seat = await MsgsSeat.ComeAsync();
        await Dofus2QuestWatch.GatheredAsync(seat.Player, hidden.Resource, 1);
        Assert.Equal(0, Dofus2QuestWatch.Held(seat.Player, hidden.Item));
        await new Dofus2QuestPlayer(seat).MeetAsync(hidden.Criterion.Split('&')[0]);
        await Dofus2QuestWatch.GatheredAsync(seat.Player, hidden.Resource, 1);
        Assert.Equal(hidden.Count, Dofus2QuestWatch.Held(seat.Player, hidden.Item));
    }

    [Fact]
    public async Task Monsters_drop_a_quests_item_only_for_who_is_on_it()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var drop = Dofus2QuestContent.Loots.First(l => l.Monsters.Count > 0 && l.Percent >= 100 && l.Criterion.StartsWith("Qa=") && l.Criterion.EndsWith($"&PO!{l.Item}"));
        using var seat = await MsgsSeat.ComeAsync();
        int Fallen()
        {
            var loot = new Dictionary<int, int>();
            Dofus2QuestWatch.Drop(seat.Player, [(drop.Monsters.First(), 1)], loot);
            return loot.GetValueOrDefault(drop.Item);
        }
        Assert.Equal(0, Fallen());
        await new Dofus2QuestPlayer(seat).MeetAsync(drop.Criterion.Split('&')[0]);
        Assert.Equal(drop.Count, Fallen());
        await Dofus2Inventory.GiveAsync(seat.Player, drop.Item, 1);
        Assert.Equal(0, Fallen());
    }

    [Fact]
    public async Task A_quests_fight_leaves_its_marks_only_when_it_is_won()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var (key, wanted) = Dofus2QuestContent.Fights.First(f => f.Value.Marks.Count > 0);
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        await new Dofus2QuestPlayer(seat).MeetAsync(wanted.Criterion);
        player.MapId = Dofus2Monsters.HauntOf(wanted.Monsters[0].Monster) ?? 88212244;
        player.CellId = Dofus2Maps.NearestWalkable(player.MapId, 300);
        long map = player.MapId;
        await Dofus2QuestFights.StartAsync(player, key);
        var fight = Assert.IsType<Dofus2Fight>(player.Fight);
        await fight.HandleAsync(player, new GameContextQuitMessage());
        player.Fight = null;
        player.MapId = map;
        await Dofus2QuestWatch.FightOverAsync(player, fight, false, map, wanted.Monsters.ToList());
        Assert.All(wanted.Marks, m => Assert.False(Dofus2QuestMemory.Has(player, m)));

        // Somebody who only lends a hand, and is not on the quest, has nothing to remember of it.
        using var hand = await MsgsSeat.ComeAsync();
        Assert.False(Dofus2QuestFights.May(hand.Player, key));
        await Dofus2QuestWatch.FightOverAsync(hand.Player, fight, true, map, wanted.Monsters.ToList());
        Assert.All(wanted.Marks, m => Assert.False(Dofus2QuestMemory.Has(hand.Player, m)));

        await Dofus2QuestWatch.FightOverAsync(player, fight, true, map, wanted.Monsters.ToList());
        Assert.All(wanted.Marks, m => Assert.True(Dofus2QuestMemory.Has(player, m)));
    }

    [Fact]
    public async Task Lurkers_wait_for_the_quest_once_and_are_its_owners()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var lurk = Dofus2QuestContent.Lurks[0];
        using var seat = await MsgsSeat.ComeAsync();
        using var other = await MsgsSeat.ComeAsync();
        int Waiting(Dofus2Player player) => Dofus2Monsters.On(lurk.Map).Count(g => g.Owner?.Character == seat.Player.Character.Id && g.OpenTo(player));
        seat.Player.MapId = lurk.Map;
        await Dofus2QuestWatch.MovedAsync(seat.Player);
        Assert.Equal(0, Waiting(seat.Player));
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qo={lurk.Objective}");
        seat.Player.MapId = lurk.Map;
        await Dofus2QuestWatch.MovedAsync(seat.Player);
        await Dofus2QuestWatch.MovedAsync(seat.Player);
        Assert.Equal(1, Waiting(seat.Player));
        Assert.Equal(0, Waiting(other.Player));
    }
}
