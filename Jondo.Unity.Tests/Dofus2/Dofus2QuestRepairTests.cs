using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;
using Closer = Jondo.Unity.Server.Dofus2.Dofus2QuestContent.Closer;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Quests that a fault of the engine kept from being played as they are. Without the client it checks nothing.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2QuestRepairTests
{
    private const int BandageOfTheBeginner = 11268;

    [Fact]
    public async Task An_items_quest_term_asks_whether_the_quest_can_be_begun()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        var item = Dofus2Items.Template(BandageOfTheBeginner)!;
        Assert.Contains("Qc=599", item.Criteria);
        Assert.Equal(Dofus2Quests.CanStart(player, 599), Dofus2ItemCriteria.Meets(player, item));
        await new Dofus2QuestPlayer(seat).MeetAsync(Dofus2QuestContent.StartOf(599) ?? "");
        Assert.True(Dofus2Quests.CanStart(player, 599));
        Assert.True(Dofus2ItemCriteria.Meets(player, item));
    }

    [Fact]
    public async Task One_of_each_adds_up_over_fights_and_the_same_one_counts_once()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var closer = Dofus2QuestContent.Closers.First(c => c is { Kind: "kill", Every: true, Together: false, After.Count: 0, Criterion.Length: 0 });
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qo={closer.Objective}");
        var kinds = closer.Monsters.ToList();
        Task Beat(int monster) => Dofus2QuestWatch.FightOverAsync(player, Dofus2Fight.Of(player.MapId, new Dofus2Fighter
            { Id = (int)player.ActorId, Team = 0, Look = new EntityLook(), Level = player.Level, Player = player }), true, player.MapId, [(monster, 1)]);
        for (int n = 0; n < kinds.Count + 1; n++) await Beat(kinds[0]);
        foreach (int kind in kinds.Skip(1))
        {
            Assert.True(Dofus2Quests.Awaits(player, closer.Quest, closer.Objective), $"closed without {kind}");
            await Beat(kind);
        }
        Assert.False(Dofus2Quests.Awaits(player, closer.Quest, closer.Objective));
    }

    [Fact]
    public async Task An_npc_two_quests_bring_to_a_map_stands_there_once()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        const long map = 54531097;
        const int kristina = 1290;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        var places = Dofus2Npcs.On(map).Where(n => n.NpcId == kristina).ToList();
        Assert.True(places.Count > 1);
        foreach (var quest in places.Select(p => p.Criterion).Distinct()) await new Dofus2QuestPlayer(seat).MeetAsync(quest);
        player.MapId = map;
        Assert.True(places.Count(p => Dofus2QuestContent.Holds(player, p.Criterion)) > 1, "the test wants both quests under way");
        var there = Assert.Single(Dofus2Npcs.ShownTo(player), n => n.NpcId == kristina);
        Assert.Equal(there, Assert.Single(Dofus2Npcs.OnScreen(player), n => n.NpcId == kristina));
        Assert.Empty(Dofus2Npcs.Turnover(player).Come);
    }

    [Fact]
    public async Task Whoever_asks_for_a_friend_waits_for_one()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        using var other = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        var before = Dofus2QuestContent.Closers;
        var talk = before.First(c => c.Objective == 782);
        try
        {
            Dofus2QuestContent.Closers = [.. before.Where(c => c.Objective != 782), new Closer(talk.Quest, 782, "talk", "Xf>0") { Npc = talk.Npc }];
            await new Dofus2QuestPlayer(seat).MeetAsync("Qo=782");
            Assert.True(Dofus2Quests.Awaits(player, talk.Quest, 782));
            await seat.DoAsync(new FriendAddRequestMessage { Name = "Nobody" + MsgsSeat.Letters() });
            await Dofus2QuestWatch.TalkedAsync(player, talk.Npc);
            Assert.True(Dofus2Quests.Awaits(player, talk.Quest, 782));
            await seat.DoAsync(new FriendAddRequestMessage { Name = other.Name });
            await Dofus2QuestWatch.TalkedAsync(player, talk.Npc);
            Assert.False(Dofus2Quests.Awaits(player, talk.Quest, 782));
        }
        finally { Dofus2QuestContent.Closers = before; }
    }

    [Fact]
    public async Task A_race_against_the_clock_is_lost_and_begun_again()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        const int race = 857;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        var clock = Dofus2QuestMemory.Clock;
        var now = DateTimeOffset.UtcNow;
        try
        {
            Dofus2QuestMemory.Clock = () => now;
            Assert.False(Dofus2QuestContent.Holds(player, $"Qt<{race},421"));
            await new Dofus2QuestPlayer(seat).MeetAsync($"Qa={race}");
            Assert.True(Dofus2QuestContent.Holds(player, $"Qt<{race},421"));
            now += TimeSpan.FromSeconds(421);
            Assert.False(Dofus2QuestContent.Holds(player, $"Qt<{race},421"));
            Assert.True(Dofus2QuestContent.Holds(player, $"Qt>{race},420"));
            await Dofus2Quests.DropAsync(player, race);
            Assert.False(Dofus2Quests.IsActive(player, race));
            await new Dofus2QuestPlayer(seat).MeetAsync(Dofus2QuestContent.StartOf(race));
            await Dofus2Quests.StartAsync(player, race);
            Assert.True(Dofus2Quests.IsActive(player, race));
            Assert.True(Dofus2QuestContent.Holds(player, $"Qt<{race},421"));
        }
        finally { Dofus2QuestMemory.Clock = clock; }
    }

    /// <summary>The next quest it offers was said first, and the lost one could not be given up.</summary>
    [Fact]
    public async Task Who_lost_a_race_can_say_so_before_being_offered_another_quest()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        const int race = 857, next = 874, giver = 1527, about = 10691;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        var clock = Dofus2QuestMemory.Clock;
        var now = DateTimeOffset.UtcNow;
        try
        {
            Dofus2QuestMemory.Clock = () => now;
            await new Dofus2QuestPlayer(seat).MeetAsync(Dofus2QuestContent.StartOf(next));
            await new Dofus2QuestPlayer(seat).MeetAsync($"Qa={race}");
            Assert.True(Dofus2Quests.CanStart(player, next));
            now += TimeSpan.FromSeconds(421);
            var (map, npc) = Dofus2Npcs.PlacesOf(giver)[0];
            player.MapId = map;
            var heard = await seat.DoAsync(new NpcGenericActionRequestMessage { NpcId = npc.ActorId, NpcActionId = 3, NpcMapId = (int)map });
            Assert.Equal((uint)about, Assert.Single(heard.OfType<NpcDialogQuestionMessage>()).MessageIdValue);
        }
        finally { Dofus2QuestMemory.Clock = clock; }
    }

    [Fact]
    public async Task The_companions_of_a_quests_fight_stand_with_the_character()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        const int foe = 3221, ally = 3222;
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        player.MapId = 88212244;
        player.CellId = Dofus2Maps.NearestWalkable(player.MapId, 300);
        var group = Dofus2Monsters.Ambush(player.MapId, player.CellId, [(Dofus2Monsters.Kind(foe)!, 1)], [(Dofus2Monsters.Kind(ally)!, 1)], alliesMustLive: true)!;
        await Dofus2Fight.StartAsync(player, group);
        var fight = Assert.IsType<Dofus2Fight>(player.Fight);
        var fighters = fight.Everybody;
        Assert.Equal([ally], fighters.Where(f => f.Team == 0 && f.Kind is not null).Select(f => f.Kind!.Id));
        Assert.Equal([foe], fighters.Where(f => f.Team == 1).Select(f => f.Kind!.Id));
        Assert.Equal(fighters.Count, fighters.Select(f => f.Cell).Distinct().Count());
        Assert.False(fight.Decided);
        fighters.Single(f => f.Kind?.Id == ally).Life = 0;
        Assert.True(fight.Decided, "the companion had to live");
        fight.HandleAsync(player, new GameContextQuitMessage()).Wait();
    }

    [Theory]
    [InlineData(80219144, 290, 362)]
    public async Task A_monster_goes_round_what_stands_between(long map, int at, int foe)
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        const int chafer = 54;
        var kind = Dofus2Monsters.Kind(chafer)!;
        var player = new Dofus2Fighter { Id = 1, Team = 0, Look = new EntityLook(), Level = 50, Cell = foe, Life = 50000, MaxLife = 50000 };
        var monster = new Dofus2Fighter { Id = -1, Team = 1, Kind = kind, Grade = 1, Look = new EntityLook(), Level = 20, Cell = at,
            Life = 500, MaxLife = 500, Ap = 6, MaxAp = 6, Mp = 3, MaxMp = 3 };
        var fight = Dofus2Fight.Of(map, player, monster);
        for (int turn = 0; turn < 12 && Dofus2Maps.Distance(monster.Cell, foe) > 1; turn++)
        {
            int before = monster.Cell, life = player.Life;
            monster.StartTurn();
            (monster.Ap, monster.Mp) = (monster.MaxAp, monster.MaxMp);
            await fight.AiTurnAsync(monster);
            Assert.True(before != monster.Cell || player.Life < life, $"did nothing on {before} in turn {turn}");
        }
        // Beside it is enough: the blow of the turn it arrives in may miss.
        Assert.True(player.Life < player.MaxLife || Dofus2Maps.Distance(monster.Cell, foe) <= 1, "it never reached the character");
    }

    [Theory]
    [InlineData(929, 5657)]
    [InlineData(929, 5658)]
    [InlineData(937, 5688)]
    [InlineData(937, 5689)]
    public async Task The_hand_in_of_one_camp_ends_the_quest(int quest, int own)
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var seat = await MsgsSeat.ComeAsync();
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qo={own}");
        foreach (int kill in Dofus2Quests.ObjectivesOf(seat.Player, quest).Where(o => o == 5622).ToList())
            await Dofus2Quests.ValidateObjectiveAsync(seat.Player, quest, kill);
        await Dofus2Quests.ValidateObjectiveAsync(seat.Player, quest, own);
        await Dofus2QuestWatch.MovedAsync(seat.Player);
        Assert.False(Dofus2Quests.IsActive(seat.Player, quest));
        Assert.True(Dofus2Quests.IsFinished(seat.Player, quest));
    }

    [Theory]
    [InlineData(464122, 205, 12731)]
    [InlineData(464123, 203, 12729)]
    [InlineData(464124, 199, 12732)]
    [InlineData(464125, 204, 12730)]
    public void The_cellar_of_the_crafts_has_its_four_machines(int element, int skill, int makes)
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        var machine = Dofus2Interactives.On(83889158).Single(e => e.Id == element);
        Assert.Equal([(skill, true)], machine.Skills);
        Assert.Contains(makes, Dofus2JobData.Skills[skill].Crafts);
    }

    [Fact]
    public async Task What_a_fight_leaves_outlives_it_and_an_older_boost_wears_off()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        const int quest = 29, trophy = 6870, older = 8938; // Both go to a slot of their own, for so many fights.
        using var seat = await MsgsSeat.ComeAsync();
        var player = seat.Player;
        var drop = Dofus2QuestContent.Loots.First(l => l.Item == trophy && l.Percent >= 100 && l.Monsters.Count > 0);
        await new Dofus2QuestPlayer(seat).MeetAsync($"Qa={quest}");
        foreach (var had in player.Inventory.Where(i => i.Gid == trophy).ToList()) player.Inventory.Remove(had);
        Assert.True(Dofus2QuestContent.Holds(player, drop.Criterion));
        await Dofus2Inventory.GiveAsync(player, older, 1);
        Dofus2ItemEffects.Set(player.Inventory.Single(i => i.Gid == older), Dofus2ItemEffects.FightsLeft, 1);
        player.MapId = 88212244;
        player.CellId = Dofus2Maps.NearestWalkable(player.MapId, 300);
        await Dofus2Fight.StartAsync(player, Dofus2Monsters.Ambush(player.MapId, player.CellId, [(Dofus2Monsters.Kind(drop.Monsters.First())!, 1)])!);
        var fight = Assert.IsType<Dofus2Fight>(player.Fight);
        // The monster may go first, and it would be the end of somebody of the first level.
        fight.Board.First(f => f.Player == player).Shield = 1_000_000;
        await fight.HandleAsync(player, new GameFightReadyMessage { IsReady = true });
        await fight.WinAsync(player);
        for (int wait = 0; wait < 100 && player.Fight is not null; wait++) await Task.Delay(50);
        Assert.Null(player.Fight);
        Assert.DoesNotContain(player.Inventory, i => i.Gid == older);
        Assert.Single(player.Inventory, i => i.Gid == trophy);
    }

    [Fact]
    public async Task Healing_raises_who_was_a_tomb()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var staff = await MsgsSeat.ComeAsync(role: Roles.Administrador);
        Dofus2Souls.Set(staff.Player, 1);
        await Dofus2Souls.DefeatedAsync(staff.Player, there: true);
        Assert.True(Dofus2Souls.IsTomb(staff.Player));
        staff.Player.Life = 1;
        await staff.DoAsync(new AdminCommandMessage { Content = "heal" });
        Assert.False(Dofus2Souls.IsDead(staff.Player));
        Assert.Equal(staff.Player.MaxLife, staff.Player.Life);
    }

    [Fact]
    public async Task The_staff_takes_its_own_job_to_a_level()
    {
        if (!Dofus2QuestPlayer.Ready()) return;
        using var staff = await MsgsSeat.ComeAsync(role: Roles.Administrador);
        using var player = await MsgsSeat.ComeAsync();
        int job = Dofus2JobData.Jobs.Keys.First(j => Dofus2Jobs.CanLearn(staff.Player, j));
        async Task<string[]> Say(MsgsSeat who, string line) =>
            (await who.DoAsync(new AdminCommandMessage { Content = line })).OfType<ConsoleMessage>().Select(m => m.Content).ToArray();
        await Say(staff, $"joblevel {job} 40");
        Assert.Equal(40, Dofus2Jobs.LevelOf(staff.Player, job));
        await Say(staff, $"joblevel {job} 100");
        Assert.Equal(100, Dofus2Jobs.LevelOf(staff.Player, job));
        Assert.Equal([Dofus2Commands.Shown(CommandTexts.Get(Dofus2Commands.LanguageOf(staff.Player), "usage.joblevel"))], await Say(staff, "joblevel 1"));
        await Say(player, $"joblevel {job} 100");
        Assert.Equal(0, Dofus2Jobs.LevelOf(player.Player, job));
        Assert.Equal(CommandHandlerRole(".level"), CommandHandlerRole(".joblevel"));

        static int CommandHandlerRole(string command) => Dofus2StaffDesk.RequiredRole(command);
    }
}
