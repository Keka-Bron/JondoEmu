using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>The simulated players of a party are where its leader is in a dungeon, whatever stands between them.</summary>
[Collection("Dungeon refusal fixture")]
public sealed class DungeonCompanyTests
{
    /// <summary>Sylargh.s Carrier, in the third part of Frigost: level 190, and nothing leads to it on foot from where bots live.</summary>
    private readonly DungeonManager.Dungeon _dungeon;

    public DungeonCompanyTests()
    {
        if (!DungeonManager.IsLoaded) DungeonManager.Initialize();
        _dungeon = DungeonManager.Get(67)!;
        if (MapManager.GetMapInfo(_dungeon.FirstRoom) == null) MapManager.Initialize();
    }

    private static SimulatedPlayer PlayedBy(MatchmakingClient character)
    {
        var bot = new SimulatedPlayer(1, character.Id) { IsPlayerbotManaged = true };
        typeof(SimulatedPlayer).GetField("_characterId", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bot, character.Id);
        return bot;
    }

    /// <summary>His conversation is written, with the key and the keyring alone: the call was missing from it, as at most doors.</summary>
    [Fact]
    public async Task The_keeper_offers_to_call_the_party_to_whoever_has_one()
    {
        Npcs.Initialize();
        DungeonDoor.Initialize();
        const int keeper = 2005;
        long map = _dungeon.EntranceMapId, call = DungeonDoor.For(keeper).PartyCall;
        Assert.NotEqual(0, call);
        var actor = Npcs.Of(map).First(npc => npc.NpcId == keeper);
        using var leader = new MatchmakingClient(65);
        using var member = new MatchmakingClient(66);
        async Task<long[]> TalkAsync()
        {
            leader.Session.State.MapId = map;
            await leader.Send(new NpcGenericActionRequest(Npcs.Talk, map, checked((int)actor.ContextualId)));
            var offered = leader.Session.State.LastNpcReplies.Select(reply => (long)reply).ToArray();
            await leader.Send(new DialogLeaveRequest());
            return offered;
        }

        Assert.DoesNotContain(call, await TalkAsync());
        leader.PartyWith(member);
        member.Session.State.MapId = CharacterCreationHandler.StartingMap;
        Assert.Single(await TalkAsync(), call);

        await leader.Send(new NpcGenericActionRequest(Npcs.Talk, map, checked((int)actor.ContextualId)));
        await leader.Send(new NpcDialogReplyRequest(checked((int)call)));
        Assert.Equal(map, member.Session.MapId);
    }

    [Fact]
    public async Task A_simulated_member_without_a_key_comes_in_from_afar_goes_on_and_comes_out()
    {
        using var leader = new MatchmakingClient(61);
        using var member = new MatchmakingClient(62);
        leader.PartyWith(member);
        leader.Session.State.CellId = 300;
        member.Session.State.MapId = CharacterCreationHandler.StartingMap;
        var bot = PlayedBy(member);

        leader.Session.State.MapId = _dungeon.FirstRoom;
        Assert.True(await bot.TryPartyAsync(member.Session, CancellationToken.None));
        Assert.Equal(_dungeon.FirstRoom, member.Session.MapId);
        Assert.Equal(_dungeon.FirstRoom, DungeonProgress.SavedRoom(member.Id, _dungeon));

        leader.Session.State.MapId = _dungeon.Rooms[1];
        await bot.TryPartyAsync(member.Session, CancellationToken.None);
        Assert.Equal(_dungeon.Rooms[1], member.Session.MapId);

        leader.Session.State.MapId = _dungeon.EntranceMapId;
        await bot.TryPartyAsync(member.Session, CancellationToken.None);
        Assert.Null(DungeonManager.OfRoom(member.Session.MapId));
    }

    [Fact]
    public void A_bot_stays_in_the_koliseo_queue_its_party_was_signed_up_for()
    {
        using var leader = new MatchmakingClient(67);
        using var member = new MatchmakingClient(68);
        var bot = PlayedBy(member);
        Assert.False(bot.FightsKoliseoWithItsParty);
        leader.PartyWith(member);
        Assert.True(bot.FightsKoliseoWithItsParty);
    }

    [Fact]
    public async Task One_below_the_dungeons_level_stays_out_and_the_leader_is_told_once()
    {
        using var leader = new MatchmakingClient(63);
        using var member = new MatchmakingClient(64);
        leader.PartyWith(member);
        member.Session.State.CharacterLevel = _dungeon.MinLevel - 1;
        long home = member.Session.State.MapId = CharacterCreationHandler.StartingMap;
        var bot = PlayedBy(member);
        leader.Session.State.MapId = _dungeon.FirstRoom;

        await bot.TryPartyAsync(member.Session, CancellationToken.None);
        await bot.TryPartyAsync(member.Session, CancellationToken.None);
        Assert.Equal(home, member.Session.MapId);
        Assert.Contains(_dungeon.MinLevel.ToString(), Assert.Single(leader.Next<TextInformationEvent>().Parameters));
        leader.Quiet();
    }
}
