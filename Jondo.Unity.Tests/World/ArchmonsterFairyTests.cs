using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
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
public sealed class ArchmonsterFairyTests
{
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 2)]
    [InlineData(false, false, -1)]
    public async Task Fairy_is_spent_and_points_only_at_the_nearest_available_archmonster_in_the_zone(
        bool present, bool nearIsFighting, int targetOffset)
    {
        const long map = 2_000_321_800, account = 8_923_000_625;
        MapManager.Initialize(); // before its own maps go in: the first read, by a test beside it, would drop them
        using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
        {
            db.Open();
            Archimonsters.Initialize(db);
        }
        var groups = (Dictionary<long, List<MobSpawnManager.MobGroup>>)typeof(MobSpawnManager)
            .GetField("_mapMobs", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var fights = (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
            .GetField("_activeFights", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var busy = new FightInstance(account, map + 1) { DefenderLeaderId = -map - 1 };
        long character = DatabaseManager.CreateCharacter(account, 1, "Archi-Fairy", 5, 0, 1,
            [-1, -1, -1, -1, -1], map, 300, 0, 0, []);
        Assert.True(character > 0);
        try
        {
            for (int i = 0; i < 4; i++)
            {
                MapManager.Maps[map + i] = new MapInfo { MapId = map + i, PosX = i == 2 ? 3 : i == 3 ? 0 : i,
                    PosY = 0, SubAreaId = i == 3 ? 89_322 : 89_321 };
                groups[map + i] = [new MobSpawnManager.MobGroup { MobId = -map - i,
                    Criterion = i == 0 ? "PL>9999" : "",
                    Members = [new MobSpawnManager.MobMember { Monster = new MobSpawnManager.MonsterData
                        { Id = present || i == 3 ? 2342 : 147 } }] }];
            }
            if (nearIsFighting) Assert.True(fights.TryAdd(busy.FightId, busy));
            await using var pipe = await ClientPipe.OpenAsync(account, character, map);
            using var context = SessionContext.Push(pipe.Session);
            var fairy = Equipment.Create(CompassItemHandler.ArchmonsterFairy, 2, []);
            Assert.NotNull(fairy);
            long before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var elapsed = Stopwatch.StartNew();
            await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)fairy.Uid)));
            var completion = Assert.IsAssignableFrom<Task>(pipe.Session.ArchmonsterFairyUse);
            Assert.False(completion.IsCompleted);
            Assert.Equal(2, Equipment.ByUid(fairy.Uid)!.Quantity);
            Assert.Equal(2, PersistedFairyQuantity(character));
            var start = ProtoMessage.Parse(await pipe.Next("hpp"));
            Assert.Equal(CompassItemHandler.ArchmonsterFairy, Number(start, 1));
            Assert.InRange(Number(start, 2), before + 3000, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 3000);
            Assert.Equal((int)Jondo.Unity.Protocol.Game.DelayedActionType.ObjectUse, Number(start, 3));
            Assert.Equal(character, Number(start, 5));
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(elapsed.Elapsed >= TimeSpan.FromMilliseconds(2900), $"Use finished after {elapsed.Elapsed}.");
            var finish = ProtoMessage.Parse(await pipe.Next("hpq"));
            Assert.Equal(character, Number(finish, 1));
            Assert.Equal(1, Equipment.ByUid(fairy.Uid)!.Quantity);
            Assert.Equal(1, PersistedFairyQuantity(character));
            await pipe.NextEvent<ObjectQuantityEvent>();
            await pipe.NextEvent<InventoryWeightEvent>();
            if (targetOffset >= 0)
            {
                var compass = ProtoMessage.Parse(await pipe.Next("lsd"));
                var coordinates = ProtoMessage.Parse(Assert.Single(compass.Fields, field => field.FieldNumber == 4).BytesValue);
                var target = MapManager.GetMapInfo(map + targetOffset)!;
                Assert.Equal(target.PosX, Assert.Single(coordinates.Fields, field => field.FieldNumber == 1).VarIntValue);
                var notice = await pipe.NextEvent<TextInformationEvent>();
                Assert.Equal(InfoMessages.MonsterDetected, notice.MessageId);
                Assert.Equal(new[] { target.MapId.ToString() }, notice.Parameters);
            }
            else
            {
                var notice = await pipe.NextEvent<TextInformationEvent>();
                Assert.Equal(InfoMessages.NoMonsterDetected, notice.MessageId);
                Assert.Empty(notice.Parameters);
            }
        }
        finally
        {
            fights.TryRemove(busy.FightId, out _);
            for (int i = 0; i < 4; i++)
            {
                groups.Remove(map + i);
                MapManager.Maps.Remove(map + i);
            }
            DatabaseManager.DeleteCharacter(character, account);
        }
    }

    [Theory]
    [InlineData("movement")]
    [InlineData("map-return")]
    [InlineData("fight")]
    [InlineData("disconnect")]
    public async Task Interrupted_fairy_use_finishes_its_display_without_spending_or_searching(string interruption)
    {
        const long map = 2_000_321_800, account = 8_923_000_626;
        long character = DatabaseManager.CreateCharacter(account, 1, "Fairy-Interrupted", 5, 0, 1,
            [-1, -1, -1, -1, -1], map, 300, 0, 0, []);
        Assert.True(character > 0);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(account, character, map);
            // Not the next id: the base gives that one to a character another test makes meanwhile.
            await using var observer = await ClientPipe.OpenAsync(account + 1, character + 1_000_000_000, map);
            using var context = SessionContext.Push(pipe.Session);
            var fairy = Equipment.Create(CompassItemHandler.ArchmonsterFairy, 2, []);
            Assert.NotNull(fairy);
            await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)fairy.Uid)));
            var completion = Assert.IsAssignableFrom<Task>(pipe.Session.ArchmonsterFairyUse);
            await pipe.Next("hpp");
            Assert.Equal(character, Number(ProtoMessage.Parse(await observer.Next("hpp")), 5));

            if (interruption == "movement")
            {
                await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)fairy.Uid)));
                Assert.Same(completion, pipe.Session.ArchmonsterFairyUse);
                Assert.Equal(InfoMessages.RequirementsNotMet, (await pipe.NextEvent<TextInformationEvent>()).MessageId);
                pipe.Session.State.CellId++;
                pipe.Session.State.CellId--;
            }
            else if (interruption == "map-return")
            {
                pipe.Session.State.MapId++;
                pipe.Session.State.MapId--;
            }
            else if (interruption == "fight")
            {
                pipe.Session.State.IsInFight = true;
                pipe.Session.State.FightId = 1;
            }
            else Assert.True(SessionRegistry.Unregister(pipe.Session));

            await completion.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(character, Number(ProtoMessage.Parse(await observer.Next("hpq")), 1));
            if (interruption is "movement" or "map-return") await pipe.Next("hpq");
            Assert.Equal(2, Equipment.ByUid(fairy.Uid)!.Quantity);
            Assert.Equal(2, PersistedFairyQuantity(character));
            Assert.False(pipe.FromServer.DataAvailable);
            Assert.False(observer.FromServer.DataAvailable);
        }
        finally
        {
            DatabaseManager.DeleteCharacter(character, account);
        }
    }

    // Database initialization can grant the character a keyring while these tests run.
    private static int PersistedFairyQuantity(long character)
        => Assert.Single(DatabaseManager.LoadInventory(character),
            item => item.ItemId == CompassItemHandler.ArchmonsterFairy).Quantity;

    private static long Number(ProtoMessage message, int field)
        => Assert.Single(message.Fields, f => f.FieldNumber == field).VarIntValue;
}
