using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

// Only the catalogues are shared. Each checkpoint still creates its own session,
// restores its own quest log and cleans up its character. The exit registry alone
// needs none of this setup.
public sealed class FrigostReviewFixture
{
    private bool _loaded;

    internal void Load()
    {
        if (_loaded) return;
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        if (MapManager.Maps.Count == 0) MapManager.Initialize();
        DungeonManager.Initialize();
        Npcs.Initialize();
        NpcDialogues.Reload();
        _loaded = true;
    }
}

/// <summary>Focused server/protocol revalidation of the altered Frigost objective routes.
/// Previous objectives are restored as a checkpoint, not reported as newly played.
/// The changed transition itself must be performed by the production event handler.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class FrigostReviewMigrationTests(FrigostReviewFixture world) : IClassFixture<FrigostReviewFixture>
{
    private static void Clean(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$character; " +
                          "DELETE FROM CharacterItems WHERE CharacterId=$character; " +
                          "DELETE FROM CharacterAchievementCounters WHERE CharacterId=$character;";
        cmd.Parameters.AddWithValue("$character", character);
        cmd.ExecuteNonQuery();
    }

    private Task At(int quest, int objective, long map, Func<ClientPipe,Task> test)
        => AtCheckpoint(quest, objective, map, async pipe =>
        {
            await test(pipe);
            Assert.True(QuestEngine.Log!.ObjectiveDone(objective), $"quest {quest}, objective {objective} did not advance");
        });

    private async Task AtCheckpoint(int quest, int objective, long map, Func<ClientPipe,Task> test)
    {
        world.Load();
        long character = 8_906_200_000L + objective;
        Clean(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, map);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(character);
            var step = QuestEngine.Book!.Step(QuestEngine.Book.Objective(objective)!.StepId)!;
            var run = QuestEngine.Log!.Restore(quest, step.Id, null, false);
            run.Done.UnionWith(step.Objectives.TakeWhile(o => o.Id != objective).Select(o => o.Id));
            Assert.False(QuestEngine.Log.ObjectiveDone(objective));
            await test(pipe);
        }
        finally { Clean(character); }
    }

    [Theory]
    [InlineData(597,4432,61868034L)]
    [InlineData(598,4437,62128646L)]
    [InlineData(598,4439,62129668L)]
    [InlineData(598,4441,62130692L)]
    [InlineData(598,4443,62130690L)]
    [InlineData(598,4445,62129666L)]
    [InlineData(598,4447,62128640L)]
    [InlineData(598,4449,62131712L)]
    [InlineData(598,4452,62129922L)]
    [InlineData(598,4458,62132994L)]
    [InlineData(1323,7485,111150345L)]
    [InlineData(1326,7275,111284486L)]
    [InlineData(1333,7498,112460037L)]
    public Task Native_arrival_credits_only_its_destination(int quest,int objective,long map)
        => At(quest,objective,map,async p =>
        {
            await QuestEngine.OnMapEnteredAsync(p.Session, map+1, 0);
            Assert.False(QuestEngine.Log!.ObjectiveDone(objective));
            await QuestEngine.OnMapEnteredAsync(p.Session, map, 0);
        });

    [Theory]
    [InlineData(598,4459,1405,62132994L)]
    [InlineData(678,4179,1379,57279745L)]
    [InlineData(678,4185,1380,57279745L)]
    [InlineData(678,4187,1380,57279745L)]
    [InlineData(678,4188,1378,57279745L)]
    [InlineData(1325,7233,2000,108791296L)]
    [InlineData(1325,7234,2001,108791296L)]
    [InlineData(1325,7235,1999,108922368L)]
    [InlineData(1325,7236,2003,108922368L)]
    [InlineData(1325,7241,2003,108922368L)]
    [InlineData(1325,7245,1999,108922368L)]
    public Task Native_hello_credits_the_correct_actor(int quest,int objective,int npc,long map)
        => At(quest,objective,map,async p =>
        {
            await QuestEngine.OnTalkingToAsync(p.Session, 1);
            Assert.False(QuestEngine.Log!.ObjectiveDone(objective));
            Assert.Contains(Npcs.Of(map), actor => actor.NpcId == npc);
            await QuestEngine.OnTalkingToAsync(p.Session, npc);
        });

    [Theory]
    [InlineData(634,3959,2928,54166335L)]
    [InlineData(1322,7415,3432,108007948L)]
    [InlineData(1323,7483,3437,108004876L)]
    [InlineData(1324,7511,3440,112592142L)]
    [InlineData(1327,7497,3416,112203523L)]
    [InlineData(1333,7425,3434,112592134L)]
    [InlineData(1333,7427,3435,112461068L)]
    [InlineData(1333,7429,3436,112461062L)]
    public Task Native_fight_requires_the_original_encounter(int quest,int objective,int monster,long map)
        => At(quest,objective,map,async p =>
        {
            FightInstance Fight(int target,long where)
            {
                var fight = new FightInstance(9_906_200_000L+objective, where);
                fight.AddPlayer(new Fighter { Id=p.Session.State.CharacterId,TeamId=0,MaxHP=500,CurrentHP=500 });
                fight.AddMonster(new Fighter { Id=-1,TeamId=1,IsMonster=true,MonsterId=target,MaxHP=1,CurrentHP=0 });
                return fight;
            }
            await QuestWatcher.FightEndedAsync(p.Session,Fight(monster,map),won:false);
            Assert.False(QuestEngine.Log!.ObjectiveDone(objective));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(147,map),won:true);
            Assert.False(QuestEngine.Log.ObjectiveDone(objective));
            p.Session.State.MapId=1;
            await QuestWatcher.FightEndedAsync(p.Session,Fight(monster,1),won:true);
            Assert.False(QuestEngine.Log.ObjectiveDone(objective));
            p.Session.State.MapId=map;
            await QuestWatcher.FightEndedAsync(p.Session,Fight(monster,map),won:true);
        });

    private static async Task Open(ClientPipe pipe,int npc,long map,int? cell = null)
    {
        pipe.Session.State.MapId=map;
        var spawn=Assert.Single(Npcs.OnMap(map), a=>a.NpcId==npc && (cell is null || a.Cell==cell));
        await NpcHandler.InteractAsync(pipe.Session,new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk,map,(int)spawn.ContextualId));
    }
    private static async Task Reply(ClientPipe pipe,int reply)
    {
        Assert.Contains((long)reply,pipe.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(pipe.Session,new(reply));
    }

    [Fact]
    public Task Willy_reply_is_not_replaced_by_a_hello_to_the_other_actor()
        => At(598,4457,62129672L,async p =>
        {
            await QuestEngine.OnTalkingToAsync(p.Session,1405);
            Assert.False(QuestEngine.Log!.ObjectiveDone(4457));
            await Open(p,1394,62129672L);
            await Reply(p,8698);
        });

    [Fact]
    public Task The_native_exchange_takes_exactly_one_item_and_grants_one_reward()
        => At(1327,7464,112204547L,async p =>
        {
            await Open(p,2047,112204547L);
            await Reply(p,17547);
            await Reply(p,17546);
            await NpcHandler.ReplyAsync(p.Session,new(17545));
            Assert.False(QuestEngine.Log!.ObjectiveDone(7464));
            Assert.NotNull(Equipment.Create(p.Session, 14018,2,[]));
            await Open(p,2047,112204547L);
            await Reply(p,17547);
            await Reply(p,17546);
            await Reply(p,17545);
            Assert.Equal(1,Equipment.HowMany(p.Session, 14018));
            Assert.Equal(1,Equipment.HowMany(p.Session, 14240));
        });

    [Fact]
    public Task The_map_specific_reply_preserves_the_original_dialogue_route()
        => At(1592,9145,91753989L,async p =>
        {
            await Open(p,1590,91753989L);
            await Reply(p,22951);
            Assert.Equal(1,Equipment.HowMany(p.Session, 15871));
        });

    [Fact]
    public async Task The_canonical_start_line_starts_quest_1327()
    {
        world.Load();
        const long character=8_906_201_327L,map=109577731L;
        Clean(character);
        try
        {
            await using var p=await ClientPipe.OpenAsync(character,character,map);
            using var context=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(character);
            QuestEngine.Log!.Restore(1326,0,null,true);
            await Open(p,2028,map);
            foreach(int reply in new[]{17328,17326,17327,17325})await Reply(p,reply);
            Assert.True(QuestEngine.Log.Active(1327));
        }
        finally {Clean(character);}
    }

    [Theory]
    [InlineData(56,56365056L,56365058L,1357,8216,54163796L)]
    [InlineData(57,57155841L,57157377L,1358,8220,56890883L)]
    [InlineData(62,57938689L,57939713L,1363,8147,54159661L)]
    public async Task The_boss_exit_room_and_guard_route_are_both_reachable(int dungeon,long boss,long room,int npc,int reply,long destination)
    {
        world.Load();
        DungeonExitRooms.Forget();
        var exit=DungeonExitRooms.AfterBoss(boss);
        Assert.NotNull(exit);
        Assert.Equal(dungeon,exit!.Dungeon);
        Assert.Equal(room,exit.MapId);
        Assert.Equal(npc,exit.Npc);
        Assert.Same(exit,DungeonExitRooms.At(room));
        long character=8_906_202_000L+dungeon;
        Clean(character);
        try
        {
            await using var p=await ClientPipe.OpenAsync(character,character,room);
            using var context=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(character);
            await Open(p,npc,room);
            await Reply(p,reply);
            Assert.Equal(destination,p.Session.State.MapId);
        }
        finally {Clean(character);}
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task Brikke_bucket_only_gives_the_water_needed_for_the_current_attempt(bool retry, int expected)
    {
        const int quest = 2011, objective = 14284, water = 19987, element = 516411;
        const long map = 194775300;
        long character = 8_906_214_284L + expected;
        world.Load();
        Clean(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, map);
            using var context = SessionContext.Push(pipe.Session);
            QuestEngine.LoadFrom(character);
            var step = QuestEngine.Book!.Step(QuestEngine.Book.Objective(objective)!.StepId)!;
            var run = QuestEngine.Log!.Restore(quest, step.Id, null, false);
            run.Done.UnionWith(step.Objectives.TakeWhile(o => o.Id != objective).Select(o => o.Id));
            if (retry) pipe.Session.State.ElementsUsed.Add(-201114284);

            for (int i = 0; i < expected; i++)
            {
                Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, element, 0));
                var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
                var expectedEnd = InteractiveUseMessages.Ended(element);
                for (int frame = 0; frame < 12; frame++)
                {
                    var packet = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer)
                        .WaitAsync(TimeSpan.FromSeconds(2));
                    if (Equals(codec.Decode(packet).Content, expectedEnd)) break;
                    Assert.True(frame < 11, "The client never received the end of the bucket interaction.");
                }
            }
            await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, element, 0);

            Assert.Equal(expected, Equipment.HowMany(pipe.Session, water));
            Assert.False(QuestEngine.Log.ObjectiveDone(objective));
        }
        finally { Clean(character); }
    }

    [Fact]
    public Task Brikke_retry_exchanges_the_broken_hammer_after_both_pours()
        => At(2011, 14284, 194775300L, async pipe =>
        {
            const int bucket = 516411, water = 19987, broken = 19934, repaired = 19939;
            Assert.True(await Equipment.GiveAsync(pipe.Session, broken, 1));
            await QuestEngine.OnInteractiveUsedAsync(pipe.Session, 194775300L, bucket, 0);
            await Open(pipe, 4501, 194775300L, cell: 287);
            foreach (int reply in new[] { 38639, 38635, 38650, 38646 })
                await Reply(pipe, reply);

            Assert.Equal(0, Equipment.HowMany(pipe.Session, water));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, repaired));
            await QuestEngine.OnInteractiveUsedAsync(pipe.Session, 194775300L, bucket, 0);
            await QuestEngine.OnInteractiveUsedAsync(pipe.Session, 194775300L, bucket, 0);
            await Open(pipe, 4501, 194775300L, cell: 287);
            foreach (int reply in new[] { 38724, 38720, 38717, 38716, 38713, 38708, 38705, 38704, 38703, 38702, 38701 })
                await Reply(pipe, reply);

            Assert.Equal(0, Equipment.HowMany(pipe.Session, water));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, broken));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, repaired));
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Maya_resolves_on_either_outcome_but_only_a_win_awards_the_scarf(bool won)
        => At(598, 5244, 62132994L, async pipe =>
        {
            var fight = Assert.IsType<NpcFights.Fight>(NpcFights.For(1405, 62132994L, 8699));
            Assert.Equal(new[] { 12077 }, fight.WinItems);
            Assert.Equal(new[] { 8241, 8241, 8241 }, fight.Monsters.Select(m => m.Monster));
            await QuestEngine.OnMapEnteredAsync(pipe.Session, 62132994L, 753);
            Assert.False(QuestEngine.Log!.ObjectiveDone(5244));
            int result = won ? fight.Marks : fight.LoseMarks;
            Assert.NotEqual(0, result);
            pipe.Session.State.ElementsUsed.Add(result);
            await QuestEngine.OnMapEnteredAsync(pipe.Session, 62132994L, 753);
            Assert.True(QuestEngine.Log.ObjectiveDone(5244));
            // Lost, the quest ends there; won, Maya is spoken to once more.
            Assert.Equal(!won, QuestEngine.Log.ObjectiveDone(4460));
            if (!won) Assert.True(QuestEngine.Log.Run(598)!.Finished);
        });

    [Fact]
    public Task Kasper_faces_the_five_armutins_until_round_eleven()
        => At(1322, 7415, 108007948L, async pipe =>
        {
            var fight = Assert.IsType<NpcFights.Fight>(NpcFights.For(2043, 108007948L, 17476));
            Assert.Equal(new[] { 3385, 3386, 3387, 3389, 3432 }, fight.Monsters.Select(m => m.Monster).Order());
            Assert.Equal(3433, Assert.Single(fight.Allies).Monster);
            Assert.Equal(3433, fight.ProtectedAlly);
            Assert.True(fight.InvulnerableEnemies);
            Assert.Equal(11, fight.SurviveUntilRound);
            var result = new FightInstance(9_906_307_415L, 108007948L);
            result.AddPlayer(new Fighter { Id = pipe.Session.State.CharacterId, TeamId = 0, MaxHP = 500, CurrentHP = 500 });
            int id = -1;
            foreach (var member in fight.Monsters)
                result.AddMonster(new Fighter { Id = id--, TeamId = 1, IsMonster = true, MonsterId = member.Monster, MaxHP = 1, CurrentHP = 0 });
            await QuestWatcher.FightEndedAsync(pipe.Session, result, won: true);
        });

    [Fact]
    public Task The_logs_unlock_the_armutin_ambush_only_after_the_metal_is_spent()
        => At(2019, 14299, 194775046L, async pipe =>
        {
            const long map = 194775046L;
            const int logs = 516412;
            var state = pipe.Session.State;
            NpcFights.Fight? Ambush() => NpcFights.ForElement(map, logs, state.ElementsUsed.Contains);
            Assert.Null(Ambush());
            await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, logs, 0);
            Assert.False(QuestEngine.Log!.ObjectiveDone(14299));
            Assert.Null(Ambush());
            Assert.True(await Equipment.GiveAsync(pipe.Session, 19937, 1));
            await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, logs, 0);
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 19937));
            Assert.Null(NpcFights.For(4506, map, 38752));
            var fight = Assert.IsType<NpcFights.Fight>(Ambush());
            Assert.Equal(14299, fight.AfterClickObjective);
            Assert.Equal(new[] { 5327, 5327, 5328, 5329, 5329, 5330, 5330, 5331 }, fight.Monsters.Select(m => m.Monster).Order());
            Assert.Equal(new[] { 5324, 5325, 5326, 5351, 5352 }, fight.Allies.Select(m => m.Monster).Order());
            QuestEngine.Log.Run(2019)!.Done.Add(14300);
            Assert.Null(Ambush());
        });

    [Theory]
    [InlineData(8166, 0)]
    [InlineData(8167, 1000)]
    [InlineData(8168, 2000)]
    [InlineData(8169, 3000)]
    [InlineData(8170, 4000)]
    [InlineData(8171, 5000)]
    public Task Chuck_offers_six_opponents_and_pays_only_the_winning_stake(int reply, int stake)
        => At(656, 4016, 54791183L, async pipe =>
        {
            var row = Assert.IsType<NpcFights.Fight>(NpcFights.For(1365, 54791183L, reply));
            Assert.Equal(stake, row.WagerKamas);
            Assert.Equal(new[] { 2947, 2948, 2949, 2984, 2990, 2991 }, row.MonsterPool.Select(m => m.Monster));
            Assert.Contains(Assert.Single(row.DrawMonsters()), row.MonsterPool);
            foreach (bool won in new[] { false, true })
            {
                var fight = new FightInstance(910000 + reply, 54791183L) { OpenerId = 78 };
                Assert.False(fight.TryStake(stake, stake - 1));
                Assert.Equal(stake > 0, fight.TryStake(stake, stake));
                Assert.False(fight.TryStake(stake, stake));
                Assert.Equal(0L, fight.SettleStake(79, true));
                Assert.Equal(won ? 2L * stake : 0L, fight.SettleStake(78, won));
                Assert.Equal(0L, fight.SettleStake(78, true));
            }
            pipe.Session.State.ElementsUsed.Add(row.Marks);
            Assert.True(await Equipment.GiveAsync(pipe.Session, 11534, 1));
            await Open(pipe, 1365, 54791183L);
            await Reply(pipe, 8172);
        });

    [Fact]
    public Task Henual_dial_requires_a_previous_crossing_and_declining_stays_at_the_entrance()
        => At(1333, 7419, 99090955L, async pipe =>
        {
            const long entrance = 99090955L;
            var state = pipe.Session.State;
            Assert.DoesNotContain(Npcs.OnMap(entrance), npc => npc.NpcId == 7842);
            state.ElementsUsed.Add(474860);
            Assert.DoesNotContain(Npcs.OnMap(entrance), npc => npc.NpcId == 7842);
            state.ElementsUsed.Add(474857);
            await Open(pipe, 7842, entrance);
            await Reply(pipe, 81524);
            Assert.Equal(entrance, state.MapId);
            await Open(pipe, 7842, entrance);
            await Reply(pipe, 81523);
            Assert.Equal(99094027L, state.MapId);
            Assert.False(QuestEngine.Log!.ObjectiveDone(7419));
            await Open(pipe, 646, state.MapId);
            foreach (int reply in new[] { 17581, 17584, 17583 }) await Reply(pipe, reply);
        });

    [Fact]
    public Task The_diversion_requires_the_two_species_in_Idrissas_encounter()
        => At(1320, 7297, 108794654L, async pipe =>
        {
            var fight = Assert.IsType<NpcFights.Fight>(NpcFights.For(2033, 108794654L, 17290));
            Assert.Equal(new[] { 3407, 3407, 3408 }, fight.Monsters.Select(m => m.Monster));
            var binding = QuestEngine.Bindings.Of(7297)!;
            Assert.False(binding.NamesOneOf(id => id == 3407));
            Assert.False(binding.NamesOneOf(id => id == 3408));
            Assert.True(await Equipment.GiveAsync(pipe.Session, 14181, 1));
            var result = new FightInstance(9_906_307_297L, 108794654L);
            result.AddPlayer(new Fighter { Id = pipe.Session.State.CharacterId, TeamId = 0, MaxHP = 100, CurrentHP = 100 });
            int id = -1;
            foreach (var member in fight.Monsters)
                result.AddMonster(new Fighter { Id = id--, TeamId = 1, IsMonster = true, MonsterId = member.Monster, MaxHP = 1, CurrentHP = 0 });
            await QuestWatcher.FightEndedAsync(pipe.Session, result, won: true);
        });

    [Fact]
    public Task The_Alma_ambush_matches_the_four_pirates_in_the_guide()
        => AtCheckpoint(592, 3932, 54162771L, async pipe =>
        {
            var marks = pipe.Session.State.ElementsUsed;
            NpcFights.Fight? Entry() => NpcFights.ForEntry(54162771L, marks.Contains);
            Assert.Null(Entry());
            Assert.True(await Equipment.GiveAsync(pipe.Session, 34132, 1));
            var fight = Assert.IsType<NpcFights.Fight>(Entry());
            Assert.Equal(new[] { 2878, 2875, 2876, 2881 }, fight.Monsters.Select(m => m.Monster));
            Assert.Equal(-592001, fight.Marks);
            marks.Add(fight.Marks);
            Assert.Null(Entry());
            Assert.False(QuestEngine.Log!.ObjectiveDone(3932));
        });

    [Fact]
    public Task The_third_log_trip_matches_the_pictured_forest_group()
        => AtCheckpoint(616, 3766, 54166322L, async pipe =>
        {
            NpcFights.Fight? Trip() => NpcFights.For(1298, 54166322L, 7855);
            var fight = Assert.IsType<NpcFights.Fight>(Trip());
            Assert.Equal(new[] { 2847, 2845, 2845 }, fight.Monsters.Select(m => m.Monster));
            Assert.True(await Equipment.GiveAsync(pipe.Session, 11259, 1));
            Assert.Null(Trip());
            Assert.False(QuestEngine.Log!.ObjectiveDone(3766));
        });

    [Theory]
    [InlineData(13965)]
    [InlineData(13966)]
    [InlineData(13967)]
    [InlineData(13968)]
    [InlineData(13969)]
    [InlineData(13970)]
    public Task Mel_explains_every_suit_but_does_not_accept_raw_fur(int suit)
        => At(583, 7149, 54165815L, async pipe =>
        {
            Assert.True(await Equipment.GiveAsync(pipe.Session, 13963, 1));
            await Open(pipe, 1273, 54165815L);
            Assert.DoesNotContain(16527L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.CloseAsync(pipe.Session);
            Assert.True(await Equipment.GiveAsync(pipe.Session, suit, 1));
            await Open(pipe, 1273, 54165815L);
            await Reply(pipe, 16527);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, suit));
        });

    [Theory]
    [InlineData(0, 13965)]
    [InlineData(1, 13966)]
    [InlineData(2, 13967)]
    [InlineData(3, 13968)]
    [InlineData(4, 13969)]
    [InlineData(5, 13969)]
    [InlineData(6, 13970)]
    public Task Mac_grades_the_suit_and_each_fighter_borrows_their_own_spell(int upgrades, int suit)
        => At(583, 7142, 54163769L, async pipe =>
        {
            (int Npc, long Map, int Item, int Show)[] trades =
            [
                (1280, 54165306, 13951, 16511), (1278, 54531101, 13953, 16514),
                (1278, 54531101, 13955, 16517), (1360, 54531105, 13957, 16520),
                (1253, 54534159, 13959, 16523), (1298, 54166322, 13963, 16526)
            ];
            for (int i = 0; i < trades.Length; i++)
            {
                var (npc, map, item, show) = trades[i];
                int count = item == 13963 ? 1 : 4;
                Assert.True(await Equipment.GiveAsync(pipe.Session, item, count));
                if (i >= upgrades) continue;
                await Open(pipe, npc, map);
                await Reply(pipe, show);
                await Reply(pipe, show - 2);
                Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
                Assert.Equal(count, Equipment.HowMany(pipe.Session, item + 1));
                await NpcHandler.CloseAsync(pipe.Session);
            }

            Assert.True(await Equipment.GiveAsync(pipe.Session, 13961, 1));
            await Open(pipe, 1279, 54163769L);
            Assert.DoesNotContain(16507L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.CloseAsync(pipe.Session);
            Assert.True(await Equipment.GiveAsync(pipe.Session, 13962, 1));
            await Open(pipe, 1279, 54163769L);
            await Reply(pipe, 16507);
            await NpcHandler.CloseAsync(pipe.Session);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 13962));
            await Open(pipe, 1279, 54163769L);
            await Reply(pipe, 16507);
            await Reply(pipe, 16506);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 13961));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 13962));
            foreach (var t in trades)
                Assert.Equal(0, Equipment.HowMany(pipe.Session, t.Item) + Equipment.HowMany(pipe.Session, t.Item + 1));
            for (int i = 7142; i <= 7148; i++) Assert.True(QuestEngine.Log!.ObjectiveDone(i), $"objective {i}");
            Assert.Equal(1, Equipment.HowMany(pipe.Session, suit));
            Assert.Equal(1, Enumerable.Range(13965, 6).Sum(gid => Equipment.HowMany(pipe.Session, gid)));
            await NpcHandler.CloseAsync(pipe.Session);
            await Open(pipe, 1279, 54163769L);
            Assert.DoesNotContain(16507L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.CloseAsync(pipe.Session);

            await using var other = await ClientPipe.OpenAsync(8906299981L, 8906299981L, 54163769L);
            var fight = new FightInstance(1, 1);
            Fighter Player(long id, int cell) => new() { Id = id, CellId = cell, Breed = 1, Level = 200, MaxHP = 100, CurrentHP = 100 };
            var wearer = Player(pipe.Session.CharacterId, 100);
            var helper = Player(other.Session.CharacterId, 120);
            fight.AddPlayer(wearer);
            fight.AddPlayer(helper);
            fight.AddMonster(new Fighter { Id = -1, CellId = 330, MaxHP = 100, CurrentHP = 100,
                Level = 150, IsMonster = true, MonsterId = 3370, TeamId = 1 });
            fight.StartFight();
            MonsterLentSpells.OnFightStarts(fight);
            Assert.Equal(suit - 13964, Assert.Single(wearer.GrantedSpells, s => s.Spell == 3449).Grade);
            Assert.Equal(1, Assert.Single(helper.GrantedSpells, s => s.Spell == 3449).Grade);
            Assert.Equal(suit - 13964, FightHandler.LimitesDelQueLanza(pipe.Session, wearer, 3449).Grade);
            Assert.Equal(1, FightHandler.LimitesDelQueLanza(other.Session, helper, 3449).Grade);
        });

    [Fact]
    public Task Mac_preserves_old_hand_ins()
        => At(583, 7147, 54163769L, async pipe =>
        {
            Assert.True(await Equipment.GiveAsync(pipe.Session, 13962, 1));
            Assert.True(await Equipment.GiveAsync(pipe.Session, 13963, 1));
            await Open(pipe, 1279, 54163769L);
            await Reply(pipe, 16506);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 13966));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 13962) + Equipment.HowMany(pipe.Session, 13963));
        });

    [Fact]
    public Task Agnes_keeps_the_players_short_stack_intact()
        => AtCheckpoint(583, 7142, 54165306L, async pipe =>
        {
            Assert.True(await Equipment.GiveAsync(pipe.Session, 13951, 3));
            await Open(pipe, 1280, 54165306L);
            await Reply(pipe, 16511);
            await Reply(pipe, 16509);
            Assert.Equal(14191, pipe.Session.State.OpenDialogueMessage);
            Assert.Equal(3, Equipment.HowMany(pipe.Session, 13951));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 13952));
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Dazak_requires_the_repaired_hammer_before_the_book_starts_2013(bool longer)
        => At(2011, 14287, 195040256L, async pipe =>
        {
            const long map = 195040256L;
            const int book = 516415;
            await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, book, 0);
            Assert.False(QuestEngine.Log!.Active(2013));
            async Task Audience()
            {
                await Open(pipe, 4500, map);
                foreach (int reply in new[] { 38735, 38734, 38733, 38732, 38731 })
                    await Reply(pipe, reply);
                if (longer)
                {
                    await Reply(pipe, 38730);
                    await Reply(pipe, 38729);
                }
                else await Reply(pipe, 38728);
                await Reply(pipe, 38727);
                await Reply(pipe, 38727);
            }
            await Open(pipe, 4500, map);
            await Reply(pipe, 38735);
            Assert.DoesNotContain(38734L, pipe.Session.State.LastNpcReplies);
            Assert.DoesNotContain(38726L, pipe.Session.State.LastNpcReplies);
            Assert.False(QuestEngine.Log.ObjectiveDone(14287));
            await NpcHandler.CloseAsync(pipe.Session);
            Assert.True(await Equipment.GiveAsync(pipe.Session, 19939, 1));
            await Audience();
            await Reply(pipe, 38726);
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 19939));
            Assert.True(QuestEngine.Log.ObjectiveDone(14287));
            Assert.False(QuestEngine.Log.Active(2013));
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, map, book, 0));
            Assert.True(QuestEngine.Log.Active(2013));
            Assert.True(QuestEngine.Log.Active(2011));
            Assert.False(QuestEngine.Log.ObjectiveDone(14288));
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Freed_Dourak_explains_the_theft_instead_of_the_hostage_greeting(bool knowsDragon)
        => At(2011, 14273, 194778112L, async pipe =>
        {
            QuestEngine.Log!.Restore(2012, 0, null, true);
            if (knowsDragon) QuestEngine.Log.Restore(1869, 0, null, true);
            await Open(pipe, 4507, 194778112L);
            Assert.Equal(31883, pipe.Session.State.OpenDialogueMessage);
            await Reply(pipe, 38581);
            await Reply(pipe, 38580);
            Assert.DoesNotContain(knowsDragon ? 38582L : 38579L, pipe.Session.State.LastNpcReplies);
            foreach (var reply in knowsDragon ? new[] { 38579, 38578, 38577 } : new[] { 38582, 38584, 38583 })
                await Reply(pipe, reply);
        });

    [Fact]
    public Task Crating_Ystrion_replaces_the_only_actor_on_his_cell()
        => AtCheckpoint(2013, 14330, 194776324L, async pipe =>
        {
            const long map = 194776324L;
            Assert.True(await Equipment.GiveAsync(pipe.Session, 19946, 1));
            Assert.DoesNotContain(Npcs.OnMap(map), a => a.NpcId == 4549);
            var original = Assert.Single(Npcs.OnMap(map), a => a.NpcId == 4529);
            await Open(pipe, 4529, map);
            await Reply(pipe, 38823);
            Assert.DoesNotContain(Npcs.OnMap(map), a => a.NpcId == 4529);
            var crate = Assert.Single(Npcs.OnMap(map), a => a.NpcId == 4549);
            Assert.Equal(original.Cell, crate.Cell);
            Assert.False(QuestEngine.Log!.ObjectiveDone(14330));

            // The old actor was still clickable until the player re-entered the map.
            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            bool removed = false;
            for (int i = 0; i < 16; i++)
            {
                var packet = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer)
                    .WaitAsync(TimeSpan.FromSeconds(2));
                var message = codec.Decode(packet).Content;
                if (Equals(message, new Jondo.Unity.Protocol.Game.ContextRemoveElementEvent(original.ContextualId)))
                    removed = true;
                if (message is Jondo.Unity.Protocol.Game.GameRolePlayShowActorsEvent shown &&
                    shown.Actors.Any(a => a.ActorId == crate.ContextualId))
                {
                    Assert.True(removed);
                    return;
                }
            }
            Assert.Fail("The client never received the replacement crate.");
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Umo_checks_the_whole_banquet_before_taking_each_pending_lot_once(bool previousBread)
        => At(2013, 14320, 195040256L, async pipe =>
        {
            var run = QuestEngine.Log!.Run(2013)!;
            run.Done.Remove(14315);
            if (previousBread) run.Done.Add(14321);
            int[] items = [11510, 11503, 11568, 11370];
            foreach (int item in items)
                if (item != 11503 || !previousBread)
                    Assert.True(await Equipment.GiveAsync(pipe.Session, item, item == 11370 ? 19 : 20));

            await Open(pipe, 4502, 195040256L);
            Assert.DoesNotContain(38813L, pipe.Session.State.LastNpcReplies);
            Assert.Equal(previousBread ? 0 : 20, Equipment.HowMany(pipe.Session, 11503));
            Assert.Equal(20, Equipment.HowMany(pipe.Session, 11568));
            Assert.Equal(19, Equipment.HowMany(pipe.Session, 11370));
            Assert.False(run.Done.Contains(14322));

            Assert.True(await Equipment.GiveAsync(pipe.Session, 11370, 1));
            await Open(pipe, 4502, 195040256L);
            Assert.Equal(20, Equipment.HowMany(pipe.Session, 11510));
            await Reply(pipe, 38813);
            foreach (int objective in Enumerable.Range(14320, 4)) Assert.Contains(objective, run.Done);
            foreach (int item in items) Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
            await Open(pipe, 4502, 195040256L);
            Assert.DoesNotContain(38813L, pipe.Session.State.LastNpcReplies);
        });

    [Fact]
    public Task Doc_takes_the_sonic_screwdriver_only_with_ten_memory_fragments()
        => At(1592, 9148, 145229323L, async pipe =>
        {
            Assert.True(await Equipment.GiveAsync(pipe.Session, 15871, 1));
            Assert.True(await Equipment.GiveAsync(pipe.Session, 15879, 9));
            await Open(pipe, 2652, 145229323L);
            Assert.DoesNotContain(22954L, pipe.Session.State.LastNpcReplies);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 15871));
            Assert.Equal(9, Equipment.HowMany(pipe.Session, 15879));
            Assert.True(await Equipment.GiveAsync(pipe.Session, 15879, 1));
            await Open(pipe, 2652, 145229323L);
            await Reply(pipe, 22954);
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 15871));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 15879));
            await Open(pipe, 2652, 145229323L);
            await Reply(pipe, 22955);
            Assert.True(QuestEngine.Log!.Run(1592)!.Finished);
        });

    [Fact]
    public Task Albert_sees_the_request_for_Francis_before_the_wood_is_delivered()
        => At(597, 4424, 54174025L, async pipe =>
        {
            QuestEngine.Log!.Run(597)!.Done.ExceptWith(new[] { 4422, 4423 });
            await Open(pipe, 1373, 54174025L);
            await Reply(pipe, 8666);
            Assert.False(QuestEngine.Log.ObjectiveDone(4422));
        });

    [Fact]
    public Task Albert_offers_Maya_without_the_convoy_or_doll_quests()
        => AtCheckpoint(597, 4435, 54174025L, async pipe =>
        {
            QuestEngine.Log!.Restore(597, 0, null, true);
            QuestEngine.Log.Restore(625, 0, null, true);
            await Open(pipe, 1373, 54174025L);
            await Reply(pipe, 8691);
            await Reply(pipe, 8692);
            Assert.True(QuestEngine.Log.Active(598));
        });

    [Fact]
    public Task Albert_hears_about_the_honey_after_the_pipes()
        => At(598, 4456, 54174025L, async pipe =>
        {
            await Open(pipe, 1373, 54174025L);
            await Reply(pipe, 8697);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Supplies_for_Francis_can_go_to_either_crafter_first(bool asseloFirst)
        => AtCheckpoint(597, 4426, 54171975L, async pipe =>
        {
            var run = QuestEngine.Log!.Run(597)!;
            run.Done.ExceptWith(new[] { 4422, 4423 });
            Assert.True(await Equipment.GiveAsync(pipe.Session, 11107, 35));
            foreach (int item in Enumerable.Range(12047, 7))
                Assert.True(await Equipment.GiveAsync(pipe.Session, item, 10));

            foreach (bool asselo in new[] { asseloFirst, !asseloFirst })
            {
                await Open(pipe, asselo ? 1372 : 1371, asselo ? 54171975L : 54171467L);
                await Reply(pipe, asselo ? 8668 : 8665);
                Assert.Equal(1, Equipment.HowMany(pipe.Session, asselo ? 12055 : 12054));
                Assert.Equal(0, Equipment.HowMany(pipe.Session, asselo ? 12048 : 11107));
            }
            Assert.Equal(1286, QuestEngine.Log.Run(597)!.StepId);
            foreach (int item in Enumerable.Range(12047, 7)) Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
            foreach (int item in Enumerable.Range(12054, 3)) Assert.Equal(1, Equipment.HowMany(pipe.Session, item));
        });

    [Fact]
    public Task The_Brakmar_archive_is_upstairs_and_not_on_the_return_stair()
        => AtCheckpoint(634, 3949, 214436868L, async pipe =>
        {
            Interactives.Initialize();
            TeleportManager.Initialize();
            Assert.True(TeleportManager.TryGet(214436866L, 523137, out var up));
            Assert.Equal(214436868L, up.DestinationMapId);
            Assert.True(TeleportManager.TryGet(214436868L, 523136, out var down));
            Assert.Equal(214436866L, down.DestinationMapId);
            await QuestEngine.OnInteractiveUsedAsync(pipe.Session, 214436868L, 523136, 0);
            Assert.False(QuestEngine.Log!.ObjectiveDone(3949));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 11412));
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, 214436868L, 539678, 0));
            Assert.True(QuestEngine.Log.ObjectiveDone(3949));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 11412));
            await QuestEngine.OnInteractiveUsedAsync(pipe.Session, 214436868L, 539678, 0);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 11412));
        });

    [Fact]
    public Task The_truth_serum_needs_two_snowdrops_before_any_ingredient_is_taken()
        => At(634, 3940, 54531089L, async pipe =>
        {
            int[] items = [11406, 11407, 11102, 1324];
            foreach (int item in items)
                Assert.True(await Equipment.GiveAsync(pipe.Session, item, 1));
            await Open(pipe, 1260, 54531089L);
            Assert.DoesNotContain(8038L, pipe.Session.State.LastNpcReplies);
            foreach (int item in items) Assert.Equal(1, Equipment.HowMany(pipe.Session, item));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 11408));
            Assert.True(await Equipment.GiveAsync(pipe.Session, 11102, 1));
            await Open(pipe, 1260, 54531089L);
            await Reply(pipe, 8038);
            foreach (int item in items) Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
            foreach (int objective in Enumerable.Range(3940, 4))
                Assert.True(QuestEngine.Log!.ObjectiveDone(objective));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 11408));
        });

    [Theory]
    [InlineData(7301, false)]
    [InlineData(7302, true)]
    [InlineData(7303, true)]
    [InlineData(7316, true)]
    public Task Cavern_can_be_reentered_to_weave_the_veil(int pending, bool canEnter)
        => AtCheckpoint(1326, pending, 54171984L, async p =>
        {
            await Open(p, 2026, 54171984L);
            if (canEnter)
            {
                await Reply(p, 17069);
                Assert.Equal(111673344L, p.Session.State.MapId);
            }
            else
                Assert.DoesNotContain(17069L, p.Session.State.LastNpcReplies);
            Assert.False(QuestEngine.Log!.ObjectiveDone(pending));
        });

    [Fact]
    public Task Cavern_exit_requires_the_veil_and_keeps_it_for_the_Nordes()
        => At(1326, 7303, 54171984L, async p =>
        {
            await QuestEngine.OnMapEnteredAsync(p.Session, 54171984L, 0);
            Assert.False(QuestEngine.Log!.ObjectiveDone(7303));
            Assert.NotNull(Equipment.Create(p.Session, 14038, 1, []));
            await QuestEngine.OnMapEnteredAsync(p.Session, 54171984L, 0);
            Assert.True(QuestEngine.Log.ObjectiveDone(7303));
            Assert.Equal(1, Equipment.HowMany(p.Session, 14038));
            await Open(p, 2026, 54171984L);
            Assert.DoesNotContain(17069L, p.Session.State.LastNpcReplies);
        });

    [Theory]
    [InlineData(1326, 7318, false)]
    [InlineData(1326, 7319, true)]
    [InlineData(1327, 7458, true)]
    [InlineData(1327, 7462, true)]
    [InlineData(1327, 7463, false)]
    public Task Andre_offers_a_return_only_after_the_first_meeting(int quest, int pending, bool canReturn)
        => AtCheckpoint(quest, pending, 108794630L, async p =>
        {
            if (quest == 1327)
                QuestEngine.Log!.Restore(1326, 0, null, true);
            await Open(p, 2004, 108794630L);
            if (canReturn)
            {
                await Reply(p, 17334);
                Assert.Equal(109577731L, p.Session.State.MapId);
            }
            else
                Assert.DoesNotContain(17334L, p.Session.State.LastNpcReplies);
            Assert.False(QuestEngine.Log!.ObjectiveDone(pending));
        });

    [Theory]
    [InlineData(7459, false)]
    [InlineData(7460, true)]
    [InlineData(7462, false)]
    public Task Waldos_offers_the_mine_before_the_optional_lake_quest_only_during_extraction(int pending, bool mine)
        => AtCheckpoint(1327, pending, 54165815L, async p =>
        {
            QuestEngine.Log!.Restore(583, 0, null, true);
            await Open(p, 1300, 54165815L);
            if (mine)
            {
                await Reply(p, 17336);
                Assert.Equal(111674368L, p.Session.State.MapId);
                Assert.False(QuestEngine.Log.Active(1286));
            }
            else
                Assert.DoesNotContain(17336L, p.Session.State.LastNpcReplies);
        });

    [Fact]
    public Task The_summit_has_one_Djaul_and_one_Jiva_after_the_Count()
        => AtCheckpoint(1327, 7467, 112204547L, async p =>
        {
            const long map = 112204547L;
            Assert.Single(Npcs.Of(map), actor => actor.NpcId == 2052);
            Assert.Single(Npcs.Of(map), actor => actor.NpcId == 2051);
            Assert.Single(Npcs.OnMap(map), actor => actor.NpcId == 2051);
            await Open(p, 2052, map);
            await Reply(p, 17603);
            Assert.Contains(17620L, p.Session.State.LastNpcReplies);
        });

    [Fact]
    public void The_exit_registry_contains_all_five_restored_post_boss_rooms()
    {
        DungeonExitRooms.Forget();
        foreach(var (boss,room) in new (long,long)[]{(56365056,56365058),(57155841,57157377),(57938689,57939713),(140776448,140777472),(195039232,195040256)})
            Assert.Equal(room,DungeonExitRooms.AfterBoss(boss)?.MapId);
    }
}
