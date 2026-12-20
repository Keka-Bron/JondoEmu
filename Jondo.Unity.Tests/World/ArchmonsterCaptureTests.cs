using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class ArchmonsterCaptureTests
{
    [Theory]
    [InlineData(true, true, 100, false, false, 80, true)]
    [InlineData(true, true, 150, false, false, 80, false)]
    [InlineData(true, true, 50, false, false, 80, false)]
    [InlineData(true, false, 100, false, false, 80, false)]
    [InlineData(false, true, 100, false, false, 80, false)]
    [InlineData(true, true, 100, true, false, 80, false)]
    [InlineData(true, true, 100, false, true, 80, false)]
    [InlineData(true, true, 100, false, false, 101, false)]
    [InlineData(true, true, 150, false, false, 101, true)]
    [InlineData(true, true, 100, false, false, 80, true, true)]
    [InlineData(true, true, 100, false, false, 151, false)]
    public async Task Capture_is_shared_only_with_eligible_allies_and_non_capturers_receive_one_truk(
        bool casts, bool knowsSpell, int power, bool arena, bool gone, int groupLevel, bool followerCaptures,
        bool observerCaptures = false)
    {
        const long account = 8_923_000_624, map = 190318592;
        using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
        {
            db.Open();
            Archimonsters.Initialize(db);
        }
        DungeonManager.Initialize();
        if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
        var characters = Enumerable.Range(0, 3).Select(i => DatabaseManager.CreateCharacter(account, 1,
            $"Archi-Capture-{i}", 5, 0, 1, [-1, -1, -1, -1, -1], map, 300, 0, 0, [])).ToArray();
        Assert.All(characters, id => Assert.True(id > 0));
        var fight = new FightInstance(characters[0], map) { SoulStoneFight = arena };
        try
        {
            await using var observer = await ClientPipe.OpenAsync(account, characters[0], map);
            await using var follower = await ClientPipe.OpenAsync(account + 1, characters[1], map);
            await using var caster = await ClientPipe.OpenAsync(account + 2, characters[2], map);
            var pipes = new[] { observer, follower, caster };
            foreach (var pipe in pipes)
            {
                pipe.Session.State.CharacterLevel = 200;
                pipe.Session.State.IsInFight = true;
                pipe.Session.State.RoleplayMapId = map;
                pipe.Session.State.RoleplayCellId = 300;
                fight.AddPlayer(new Fighter { Id = pipe.Session.CharacterId, Level = 200,
                    CellId = 300, MaxHP = 100, CurrentHP = 100 });
            }
            if (casts) fight.Buscar(characters[2])!.Buffs.PonerEstado(SoulCapture.SeekerState);
            if (gone) fight.Gone.Add(characters[1]);
            var equipped = new[] { (follower, power), (caster, 150) }.AsEnumerable();
            if (observerCaptures) equipped = equipped.Append((observer, 100));
            foreach (var (pipe, stonePower) in equipped)
            {
                using var context = SessionContext.Push(pipe.Session);
                if (pipe == caster || knowsSpell) Assert.True(LearnedSpells.Learn(pipe.Session.CharacterId, SoulCapture.Spell));
                int template = stonePower == 50 ? 9686 : stonePower == 100 ? 9687 : 9688;
                var empty = Equipment.Create(pipe.Session, template, 1, [new(SoulCapture.PowerEffect, stonePower, 100, 0)]);
                Assert.NotNull(empty);
                Assert.True(Equipment.Move(pipe.Session, empty.Uid, SoulCapture.Slot));
            }
            fight.AddMonster(new Fighter { Id = -1, MonsterId = 2342, IsMonster = true,
                GradeIndex = 0, Level = 15, MaxHP = 100, CurrentHP = 0 });
            fight.AddMonster(new Fighter { Id = -2, MonsterId = 2354, IsMonster = true,
                GradeIndex = 0, Level = 10, MaxHP = 100, CurrentHP = 0 });
            fight.AddMonster(new Fighter { Id = -3, MonsterId = 147, IsMonster = true,
                GradeIndex = 0, Level = groupLevel, MaxHP = 100, CurrentHP = 0 });

            using (SessionContext.Push(observer.Session))
            {
                FightHandler.PlanRewards(fight);
                await FightHandler.SettleSoulCapturesAsync(fight);
                await FightHandler.SettleSoulCapturesAsync(fight);
            }
            bool casterCaptures = casts && !arena && groupLevel <= 150;
            bool anyCapture = casterCaptures || followerCaptures;
            foreach (var (pipe, captured) in new[] { (observer, observerCaptures), (follower, followerCaptures), (caster, casterCaptures) })
            {
                using var context = SessionContext.Push(pipe.Session);
                var stones = Equipment.All(pipe.Session).Where(item => item.Effects.Any(SoulCapture.IsSoulEffect)).ToArray();
                if (captured)
                {
                    var stone = Assert.Single(stones);
                    Assert.Equal(1, stone.Quantity);
                    Assert.Equal(new[] { 2342L, 2354L }, stone.Effects.Where(SoulCapture.IsSoulEffect).Select(SoulCapture.MonsterOf));
                    Assert.Null(Equipment.InSlot(pipe.Session, SoulCapture.Slot));
                }
                else Assert.Empty(stones);
                var reward = FightHandler.RewardOf(fight, pipe.Session.CharacterId);
                if (gone && pipe == follower) Assert.Null(reward);
                else
                {
                    Assert.NotNull(reward);
                    Assert.Equal(captured, reward.CapturedSoulStone.HasValue);
                    Assert.Equal(anyCapture && !captured ? 1 : 0, reward.Loot.GetValueOrDefault(SoulCapture.DivineTruk));
                }
            }

            var finish = typeof(FightHandler).GetMethod("TerminarParaUnoAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
            await (Task)finish.Invoke(null, new object[] { observer.Session, fight, true, true })!;
            var codec = new GameCodec();
            FightEndEvent? result = null;
            for (int n = 0; n < 100 && result == null; n++)
            {
                var frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(observer.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
                result = codec.Decode(frame).Content as FightEndEvent;
            }
            Assert.NotNull(result);
            foreach (var (character, captured) in new[] { (characters[0], observerCaptures), (characters[1], followerCaptures), (characters[2], casterCaptures) })
            {
                if (gone && character == characters[1]) continue;
                var row = Assert.Single(result.Results, row => row.Fighter.FighterId == character);
                var loot = row.Rewards.LootGroups.SelectMany(group => group.Objects).ToArray();
                Assert.Equal(anyCapture && !captured ? 1 : 0, loot.Where(item => item.Id == SoulCapture.DivineTruk).Sum(item => item.Quantity));
                int? capturedItem = FightHandler.RewardOf(fight, character)!.CapturedSoulStone;
                if (capturedItem.HasValue) Assert.Equal(1, Assert.Single(loot, item => item.Id == capturedItem).Quantity);
            }
            Assert.Equal(anyCapture && !observerCaptures ? 1 : 0, DatabaseManager.LoadInventory(characters[0])
                .Where(item => item.ItemId == SoulCapture.DivineTruk).Sum(item => item.Quantity));
        }
        finally
        {
            typeof(FightHandler).GetMethod("ForgetRewards", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object[] { fight });
            foreach (long character in characters) DatabaseManager.DeleteCharacter(character, account);
        }
    }
}
