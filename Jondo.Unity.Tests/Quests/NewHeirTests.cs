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
public sealed class NewHeirTests
{
    private const long Character = 8_900_172_044;
    private const long Forge = 173015560, Tower = 187957512, Pond = 154010112, Square = 195302402;

    [Theory]
    [InlineData(5519, 519, 14)]
    [InlineData(5388, 530, 8)]
    public void The_race_tracks_follow_adjacent_cells_to_the_egg(int monster, int start, int length)
    {
        int cell = start;
        for (int step = 0; step < length; step++)
        {
            int next = HeirTrial.Next(monster, cell);
            Assert.Equal(1, Jondo.Unity.World.Maps.MapGeometry.Distance(cell, next));
            cell = next;
        }
        Assert.Equal(498, cell);
        Assert.Equal(-1, HeirTrial.Next(monster, cell));
        Assert.Equal(-1, HeirTrial.Next(monster, 188));
        Assert.Equal(-1, HeirTrial.Next(0, start));
    }

    [Fact]
    public void A_good_turn_moves_the_hatchling_and_a_bad_one_moves_the_dragon()
    {
        MapManager.Initialize();
        var fight = new FightInstance(101, Square, 195303938);
        var dragon = new Fighter { Id = -1, MonsterId = 5388, TeamId = 1, CellId = 530,
            IsMonster = true, CurrentHP = 10000, MaxHP = 10000 };
        var child = new Fighter { Id = -2, MonsterId = 5519, TeamId = 0, CellId = 519,
            IsMonster = true, Invocador = -1, CurrentHP = 10000, MaxHP = 10000 };
        var egg = new Fighter { Id = -3, MonsterId = 5637, TeamId = 1, CellId = 498,
            IsMonster = true, Invocador = -1, CurrentHP = 10000, MaxHP = 10000 };
        fight.Azul.Add(child);
        fight.Rojo.AddRange([dragon, egg]);
        void Cast(int spell, Fighter target) =>
            EffectEngine.Resolver(fight, dragon, spell, 1, target, "I", 3, celdaApuntada: target.CellId);
        Cast(11605, child);
        Cast(11607, dragon);
        Cast(11655, dragon);
        Assert.Equal(506, child.CellId);
        Assert.Equal(530, dragon.CellId);
        Cast(11760, dragon);
        Cast(11655, dragon);
        Assert.Equal(506, child.CellId);
        Assert.Equal(516, dragon.CellId);
        var player = new Fighter { Id = Character, CellId = 188, CasillaAlEmpezarTurno = 188,
            MaxHP = 100, CurrentHP = 100 };
        fight.Azul.Add(player);
        Cast(11606, dragon);
        Cast(11655, dragon);
        Assert.Equal(506, child.CellId);
        Assert.Equal(501, dragon.CellId);
        player.CellId = 202;
        Assert.True(HeirTrial.MissedMove(player, 2));
        Assert.False(HeirTrial.MissedMove(player, 3));
        player.CellId = 216;
        Assert.True(HeirTrial.Recharges(player, 2));
        Assert.False(HeirTrial.Recharges(player, 3));
        Assert.True(HeirTrial.MissedMove(player, 3));
    }

    [Fact]
    public async Task The_trial_opens_with_the_pillars_on_the_board()
    {
        MapManager.Initialize();
        var fight = new FightInstance(102, Square, 195303938);
        var player = new Fighter { Id = Character, Level = 200, MaxHP = 5500, CurrentHP = 5500 };
        var dragon = new Fighter { Id = -1, MonsterId = 5388, IsMonster = true, MaxHP = 11000, CurrentHP = 11000 };
        fight.AddPlayer(player);
        fight.AddMonster(dragon);
        player.CellId = 246;
        dragon.CellId = 300;
        fight.StartFight();
        dragon.Conducta = (11739, 1);
        await FightHandler.LanzarLaConductaAsync(null, fight, dragon);

        Assert.Equal(530, dragon.CellId);
        Assert.Equal(188, player.CellId);
        // 11552 is cast on the dragon once he is at his end of the track, and draws the four corners.
        foreach (int pillar in new[] { 5504, 5505, 5506, 5507 })
            Assert.Contains(fight.Todos, f => f.MonsterId == pillar);
    }

    [Fact]
    public void A_white_glyph_over_a_pillar_gives_its_spell_a_use_back()
    {
        MapManager.Initialize();
        var fight = new FightInstance(103, Square, 195303938);
        int id = -1;
        Fighter Stand(int monster, int cell)
        {
            var one = new Fighter { Id = id--, MonsterId = monster, TeamId = 1, CellId = cell,
                IsMonster = true, CurrentHP = 10000, MaxHP = 10000 };
            fight.Rojo.Add(one);
            return one;
        }
        var dragon = Stand(5388, 530);
        Stand(5637, 498);
        Stand(5508, 395); Stand(5510, 397); Stand(5512, 400); Stand(5514, 402);
        var counters = new[] { Stand(5509, 462), Stand(5511, 451), Stand(5513, 472), Stand(5515, 474) };
        // The first pattern is black on the four cells beside and white on the four corners.
        var player = new Fighter { Id = Character, TeamId = 0, CellId = 246, CasillaAlEmpezarTurno = 188, MaxHP = 100, CurrentHP = 100 };
        fight.Azul.Add(player);
        Stand(5506, 218); Stand(5506, 274); Stand(5507, 245); Stand(5504, 300);
        EffectEngine.Resolver(fight, dragon, 11655, 1, dragon, "I", 2, celdaApuntada: dragon.CellId);
        Assert.Equal(new[] { 462, 451, 443, 460 }, counters.Select(c => c.CellId));
    }

    [Theory]
    [InlineData(1, false, 1)]
    [InlineData(1, true, 2)]
    [InlineData(4, true, 4)]
    [InlineData(4, false, 4)]
    public void The_extra_place_is_only_for_an_allowed_companion(int cap, bool allowed, int expected)
    {
        var fight = new FightInstance(Character, Pond) { PeopleCap = cap };
        Assert.Equal(expected, FightHandler.CompanionCap(fight, allowed));
        Assert.Equal(cap, FightHandler.CapOf(fight));
    }

    [Fact]
    public async Task Twenty_souls_before_Solar_then_the_egg_the_hatchling_and_the_trial()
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
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Forge);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(2044, 2696, "", false);
            void Give(int item, int count = 1)
            {
                long id = DatabaseManager.NextItemUid();
                Assert.True(DatabaseManager.InsertCharacterItem(id, Character, item, count, Equipment.Bag, ""));
                Equipment.Add(pipe.Session, id, item, count, Equipment.Bag, "");
            }
            Give(20213);
            Give(20205);
            await Talk(Forge, 3923, 40930, 40929, 40928, 40927);
            Assert.True(log.ObjectiveDone(14562));
            await Victory(Tower, 5100);
            Assert.False(log.ObjectiveDone(14574));
            Give(20685, 19);
            async Task UseSouls()
            {
                var one = Equipment.All(pipe.Session).First(i => i.Template == 20685);
                await ItemUseHandler.UseAsync(pipe.Session, new Game.ObjectUseRequest(checked((int)one.Uid)));
            }
            await UseSouls();
            Assert.False(log.ObjectiveDone(14563));
            Assert.Equal(19, Equipment.HowMany(pipe.Session, 20685));
            Give(20685);
            await UseSouls();
            Assert.True(log.ObjectiveDone(14563));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 20685));
            await Victory(Tower, 5100);
            Assert.True(log.ObjectiveDone(14574));
            await Talk(Forge, 3923, 40933, 40932, 40931);
            Assert.True(log.ObjectiveDone(14575));
            Assert.True(QuestEngine.Bindings.Of(14566)!.Fight!.Solo);
            log.Restore(2044, 2696, "14562,14563,14574,14575,14564,14565", false);
            await Victory(154011397, 5445);
            Assert.True(log.ObjectiveDone(14566));
            pipe.Session.State.MapId = Pond;
            Assert.Null(NpcFights.For(4779, Pond, 40939));
            await InteractiveActionHandler.UseAsync(pipe.Session, new Game.InteractiveUseRequest(
                Interactives.SkillInstanceOf(516759), 516759, null));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 20205));
            Assert.True(log.ObjectiveDone(14567));
            var gloots = Assert.IsType<NpcFights.Fight>(NpcFights.For(4779, Pond, 40939));
            Assert.True(gloots.Solo);
            Assert.True(gloots.AllowCompanion);
            Assert.Equal(2, gloots.Monsters.Count);
            Assert.Equal(3, gloots.Waves.Count);
            Assert.All(gloots.Waves, w => Assert.Equal(2, w.Monsters.Count));
            Assert.DoesNotContain(Npcs.OnMap(Pond), n => n.NpcId == 4632);
            await Victory(Pond, 5446, 5446);
            Assert.True(log.ObjectiveDone(14568));
            await Talk(Pond, 4632, 40941, 40940);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 20681));
            await Talk(Forge, 3923, 40935, 40934);
            Assert.True(log.ObjectiveDone(14570));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 20213));
            log.Restore(2044, 2696, "14562,14563,14574,14575,14564,14565,14566,14567,14568,14569,14570,14571", false);
            await Talk(Square, 4700, 40949, 40948, 40947, 40946, 40945, 40944, 40943);
            Assert.False(log.ObjectiveDone(14572));
            Assert.DoesNotContain(Npcs.OnMap(Square), n => n.NpcId == 4784);
            var trial = Assert.IsType<NpcFights.Fight>(NpcFights.For(4700, Square, 40942));
            Assert.True(trial.Solo);
            Assert.False(trial.AllowCompanion);
            Assert.Equal(5516, trial.Incarnates);
            Assert.Equal(195303938, trial.ArenaMapId);
            Assert.Equal(-2044002, trial.Marks);
            await Talk(Square, 4700);
            Assert.Contains(40942L, pipe.Session.State.LastNpcReplies);
            Assert.DoesNotContain(40952L, pipe.Session.State.LastNpcReplies);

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
