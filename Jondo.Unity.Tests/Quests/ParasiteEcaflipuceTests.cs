using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// «Se piquer au jeu» (1713): the gnawed map that infests its user, the parasite Ecaflipuce that comes
/// into his fights to bite him, and the remedy.
/// </summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class ParasiteEcaflipuceTests
{
    const long Character = 8_900_171_301, Outpost = 161218564, Lair = 161222914;
    const int Quest = 1713, Step = 2350, GnawedMap = 17727, Remedy = 17726, Biscuit = 17567, Parasites = 92;
    const int Hatching = 6550, Bite = 6552, Flea = 4367, Fizik = 3095, GrathMutant = 3188;

    static string UpTo(int last) => string.Join(',', Enumerable.Range(10689, last - 10689 + 1));

    /// <summary>Used, the gnawed map starts the quest, is spent and leaves the parasites, whose flea hatches in every fight.</summary>
    [Fact]
    public Task The_gnawed_map_infests_its_user() => With(Outpost, null, async (p, log) =>
    {
        Assert.Empty(Alterations.FightAttitudes(Character));
        await Use(p, GnawedMap);
        Assert.True(QuestEngine.Log!.Active(Quest));
        Assert.Equal(0, Equipment.HowMany(p.Session, GnawedMap));
        Assert.True(Alterations.Has(Character, Parasites));
        Assert.Contains(Hatching, Alterations.FightAttitudes(Character));
    });

    /// <summary>The remedy only works on the infested: otherwise it is kept, and Fizik sells parasites for two biscuits.</summary>
    [Fact]
    public Task The_remedy_needs_parasites_and_fizik_sells_them() => With(Outpost, UpTo(10697), async (p, log) =>
    {
        Assert.True(await Equipment.GiveAsync(p.Session, Biscuit, 2));
        await Use(p, Remedy);
        Assert.False(log.ObjectiveDone(10698));
        Assert.Equal(1, Equipment.HowMany(p.Session, Remedy));

        var fizik = Npcs.OnMap(Outpost).Single(n => n.NpcId == Fizik);
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, Outpost, (int)fizik.ContextualId));
        foreach (int reply in new[] { 27853, 27852, 27851 })
        {
            Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session, new(reply));
        }
        Assert.Equal(0, Equipment.HowMany(p.Session, Biscuit));
        Assert.True(Alterations.Has(Character, Parasites));

        await Use(p, Remedy);
        Assert.True(log.ObjectiveDone(10698));
        Assert.Equal(0, Equipment.HowMany(p.Session, Remedy));
        Assert.False(Alterations.Has(Character, Parasites));
    });

    /// <summary>The Grath Mutant is not fought without the parasites, and his board is the guide's.</summary>
    [Fact]
    public Task The_mutant_is_fought_infested_on_the_cells_of_the_guide() => With(Lair, UpTo(10693), (p, log) =>
    {
        Assert.Null(NpcFights.For(GrathMutant, Lair, 27855));
        Assert.NotNull(Alterations.Gain(Character, Parasites, DateTime.UtcNow));
        Assert.NotNull(NpcFights.For(GrathMutant, Lair, 27855));

        var board = MapPlacements.Fitting(Lair, 1, 1);
        Assert.NotNull(board);
        Assert.Equal(12, board!.Value.Blue.Count);
        Assert.Equal(12, board.Value.Red.Count);
        Assert.Contains(347, board.Value.Blue);
        Assert.Contains(385, board.Value.Red);
        var walkable = MapManager.GetFightWalkable(Lair);
        if (walkable != null) Assert.All(board.Value.Blue.Concat(board.Value.Red), cell => Assert.Contains(cell, walkable));
        return Task.CompletedTask;
    });

    /// <summary>Her bite names the players of her own side alone; a blow for enemies, or for a whole side, is not one.</summary>
    [Fact]
    public void Only_a_blow_for_its_own_players_makes_an_own_side_biter()
    {
        if (SpellEffects.De(Bite, 1).Count == 0) return;   // no spell data
        Assert.Equal("h,m,d", OwnSideBiters.BlowOf(Bite, 1));
        Assert.True(OwnSideBiters.Is(new[] { (Bite, 1) }));
        Assert.False(OwnSideBiters.Is(Array.Empty<(int, int)>()));
        Assert.False(OwnSideBiters.Is(new[] { (Bite, 1), (6345, 1) }));
        Assert.Null(OwnSideBiters.BlowOf(6345, 1));
        Assert.Null(OwnSideBiters.BlowOf(15443, 1));   // «a»: the Bichicoral's
    }

    /// <summary>She bites the character who bears her, an enemy beside her or not, and is not his to play.</summary>
    [Fact]
    public void The_flea_bites_her_bearer_and_not_the_enemy()
    {
        if (SpellEffects.De(Bite, 1).Count == 0) return;
        var (flea, bearer, board) = Scene(bearerAt: 2);
        var spells = FightHandler.TacticsOf(flea);
        Assert.True(flea.PlaysOnItsOwn);

        var bite = MonsterTactics.Next(board, flea, spells);
        Assert.NotNull(bite);
        Assert.Equal((Bite, bearer.Id), (bite!.Spell.Id, bite.Target.Id));
        Assert.Equal(1, MapGeometry.Distance(bite.From, bearer.CellId));
    }

    /// <summary>Out of reach she bites nobody and walks after him, all the way her MP take her.</summary>
    [Fact]
    public void Out_of_reach_she_goes_after_him()
    {
        if (SpellEffects.De(Bite, 1).Count == 0) return;
        var (flea, bearer, board) = Scene(bearerAt: 8);
        var spells = FightHandler.TacticsOf(flea);
        Assert.Null(MonsterTactics.Next(board, flea, spells));
        var way = MonsterTactics.Reposition(board, flea, spells);
        Assert.Equal(8 - flea.MaxMP, MapGeometry.Distance(way[^1], bearer.CellId));
    }

    static (Fighter Flea, Fighter Bearer, MonsterTactics.Board Board) Scene(int bearerAt)
    {
        const int centre = 300;
        int At(int distance) => Enumerable.Range(0, MapGeometry.MaxCells).First(c => MapGeometry.Distance(centre, c) == distance);
        var bearer = new Fighter { Id = 10, TeamId = 0, CellId = At(bearerAt), Level = 200, MaxHP = 4000, CurrentHP = 4000, MaxAP = 10, CurrentAP = 10, MaxMP = 5, CurrentMP = 5 };
        int beside = Enumerable.Range(0, MapGeometry.MaxCells).Last(c => MapGeometry.Distance(centre, c) == 1);
        var enemy = new Fighter { Id = -1, TeamId = 1, CellId = beside, IsMonster = true, MonsterId = 4365, Level = 200, MaxHP = 8200, CurrentHP = 8200 };
        var flea = new Fighter
        {
            Id = -2, TeamId = 0, CellId = centre, IsMonster = true, MonsterId = Flea, Invocador = bearer.Id, Level = 200,
            MaxHP = 900, CurrentHP = 900, MaxAP = 5, CurrentAP = 5, MaxMP = 3, CurrentMP = 3,
            HechizosDeInvocado = new[] { (Bite, 1) },
        };
        flea.Autonomous = OwnSideBiters.Is(flea.HechizosDeInvocado);
        return (flea, bearer, new MonsterTactics.Board { Fighters = new[] { bearer, flea, enemy } });
    }

    static async Task Use(ClientPipe p, int item)
    {
        if (Equipment.HowMany(p.Session, item) == 0) Assert.True(await Equipment.GiveAsync(p.Session, item, 1));
        await ItemUseHandler.UseAsync(p.Session, new(checked((int)Equipment.All(p.Session).First(i => i.Template == item).Uid)));
    }

    static async Task With(long map, string? done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); Npcs.Initialize(); NpcFights.Forget();
        MobSpawnManager.EnsureMonsterData();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            if (done != null) log.Restore(Quest, Step, done, finished: false);
            await play(p, log);
        }
        finally { Clean(); }
    }

    static void Clean()
    {
        Alterations.Lose(Character, Parasites);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
