using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TimeBirdTests
{
    private const long Character = 8_900_171_614;

    private const long Stone = 148898305, Entrance = 144969990, Well = 143396353;

    [Theory]
    [InlineData(4, false, true)]
    [InlineData(3, true, true)]
    [InlineData(3, false, false)]
    [InlineData(1, false, false)]
    [InlineData(5, false, false)]
    public void The_bird_counts_the_party_once_and_never_counts_a_summon(int players, bool companion, bool survives)
    {
        MapManager.Initialize();
        var fight = new FightInstance(Character, Stone, 143138827);
        var bird = new Fighter { Id = -1, MonsterId = 3970, TeamId = 1, CellId = 300,
            IsMonster = true, CurrentHP = 10000, MaxHP = 10000 };
        fight.Rojo.Add(bird);
        for (int i = 0; i < players; i++)
            fight.Azul.Add(new Fighter { Id = Character + i, TeamId = 0, CellId = 310 + i,
                CurrentHP = 100, MaxHP = 100 });
        if (companion)
            fight.Azul.Add(new Fighter { Id = -2, CompanionId = 1, TeamId = 0, CellId = 315,
                IsMonster = true, CurrentHP = 100, MaxHP = 100 });
        fight.Azul.Add(new Fighter { Id = -3, Invocador = Character, TeamId = 0, CellId = 316,
            IsMonster = true, CurrentHP = 100, MaxHP = 100 });
        var results = EffectEngine.Resolver(fight, bird, 5502, 2, bird, "I", 1, celdaApuntada: bird.CellId);
        // The handler applies the immediate kill after resolution.
        Assert.All(fight.Azul.Where(f => !f.EsInvocado),
            f => Assert.Equal(!survives, results.Any(r => r.Sobre == f && r.Fulmina)));
        Assert.Equal(survives ? 1 : 0, results.Count(r => r.Sobre == bird && r.Buff?.EmpiezaEnRonda == 17));
        Assert.True(bird.IsAlive);
    }

    [Fact]
    public async Task Finding_the_guide_is_required_and_only_the_bird_opens_the_following_conversations()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        NpcFights.Forget();
        MapManager.Initialize();
        Interactives.Initialize();
        InteractiveMessages.Load();
        InteractiveRegistry.Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Stone);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            Assert.Contains(Npcs.OnMap(Well), n => n.NpcId == 2657);
            Assert.DoesNotContain(Npcs.OnMap(Well), n => n.NpcId == 2701);

            int[] dial = [283, 243, 246, 291, 362, 446, 515, 554, 551, 507, 435, 351];
            var clock = Almanax.Clock;
            try
            {
                pipe.Session.State.MapId = 143139847;
                log.Restore(1614, 2234, "", false);
                bool Opens(int cell) => PuzzleHandler.Pick(FloorRiddles.SpotOf(143139847, cell)!.Cases)?.ToMap == Stone;
                Assert.DoesNotContain(dial, Opens);
                log.Restore(1614, 2234, "9499", false);
                for (int hour = 0; hour < 24; hour++)
                {
                    var now = new System.DateTime(2026, 12, 17, hour, 15, 0, System.DateTimeKind.Utc);
                    Almanax.Clock = () => now;
                    Assert.Equal(dial[(hour + 1) % 12], Assert.Single(dial, Opens));
                }
            }
            finally { Almanax.Clock = clock; }
            pipe.Session.State.MapId = Stone;
            Assert.Null(NpcFights.For(2821, Stone, 24460));
            await Talk(Stone, 2804, 24190, 24189);
            Assert.True(log.ObjectiveDone(9500));
            Assert.False(log.ObjectiveDone(9501));
            var battle = Assert.IsType<NpcFights.Fight>(NpcFights.For(2821, Stone, 24460));
            Assert.Equal(4, battle.PeopleCap);
            Assert.False(battle.Solo);
            await Talk(Stone, 2821, 24150, 24461);
            Assert.False(log.ObjectiveDone(9501));
            await Victory(Stone, 3852);
            Assert.False(log.ObjectiveDone(9501));
            await Victory(Stone, 3970);
            Assert.True(log.ObjectiveDone(9501));
            Assert.Null(NpcFights.For(2821, Stone, 24460));
            await Talk(Stone, 2807, 24155, 24154, 24153, 24152, 24151, 24149);
            Assert.True(log.ObjectiveDone(9502));
            await Talk(Stone, 2804, 24194, 24193, 24192, 24191);
            Assert.True(log.ObjectiveDone(9503));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 16139));
            Assert.DoesNotContain(Npcs.OnMap(Well), n => n.NpcId == 2657);
            await Talk(Well, 2701, 23428, 24202, 24201, 24200, 24199);
            Assert.True(log.ObjectiveDone(9504));
            Assert.False(log.ObjectiveDone(9505));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 16139));
            Assert.DoesNotContain(Npcs.OnMap(Well), n => n.NpcId is 2657 or 2701);
            await Talk(Well, 2804);
            Assert.Contains(24204L, pipe.Session.State.LastNpcReplies);

            async Task Talk(long map, int npc, params int[] replies)
            {
                pipe.Session.State.MapId = map;
                var spawn = Assert.Single(Npcs.OnMap(map), n => n.NpcId == npc);
                await NpcHandler.InteractAsync(pipe.Session,
                    new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)spawn.ContextualId));
                foreach (int reply in replies)
                {
                    Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
                    await NpcHandler.ReplyAsync(pipe.Session, new(reply));
                }
            }

            async Task Victory(long map, params int[] monsters)
            {
                pipe.Session.State.MapId = map;
                var fight = new FightInstance(Character, map, 0);
                fight.AddPlayer(new Fighter { Id = Character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
                long id = -1;
                foreach (int monster in monsters)
                    fight.AddMonster(new Fighter { Id = id--, MonsterId = monster, GradeIndex = 0,
                        IsMonster = true, MaxHP = 100, CurrentHP = 0, Level = 200 });
                Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
            }
        }
        finally { Clean(); }
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            DELETE FROM CharacterQuests WHERE CharacterId=$c;
            DELETE FROM CharacterItems WHERE CharacterId=$c;
            DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;
            DELETE FROM CharacterElements WHERE CharacterId=$c;
            """;
        cmd.Parameters.AddWithValue("$c", Character);
        cmd.ExecuteNonQuery();
    }
}
