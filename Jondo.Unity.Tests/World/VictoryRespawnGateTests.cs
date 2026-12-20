using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Fights;
using Xunit;
using G = Jondo.Unity.Server.Managers.VictoryRespawnGates;
using Face = Jondo.Unity.Server.Managers.LinkedPlateCircuits.Face;

namespace Jondo.Unity.Tests.World;

/// <summary>QA candidate regressions; these are not native quest/door evidence.</summary>
[Collection(ReplacedServerTables.Name)]
public sealed class VictoryRespawnGateTests
{
    private static G.Rule Rule(Face[]? faces = null) => new("tabasma-test", 175641857, -2183300, 4763,
        TimeSpan.FromDays(1), faces ?? []);
    private static MobSpawnManager.MobGroup Group() => new()
    {
        MobId = -2183300, CellId = 312, Modular = true,
        Members = [new() { Monster = new() { Id = 4763 }, GradeIndex = 1, Level = 203 }]
    };
    private static FightInstance Fight() => new(9183300, 175641857, 175244804)
    {
        DefenderLeaderId = -2183300
    };

    private sealed class Fixture(G.Rule rule) : IDisposable
    {
        private readonly FieldInfo _field = typeof(G).GetField("_entries", BindingFlags.Static | BindingFlags.NonPublic)!;
        private object? _old;
        internal G.Entry Entry { get; } = new(rule);
        internal Fixture Install()
        {
            _old = _field.GetValue(null);
            _field.SetValue(null, new[] { Entry });
            return this;
        }
        public void Dispose()
        {
            Entry.Window.Reset();
            _field.SetValue(null, _old);
        }
    }

    [Theory]
    [InlineData(0)] // loss
    [InlineData(1)] // different roleplay map, same arena
    [InlineData(2)] // wrong defeated monster
    [InlineData(3)] // ordinary summoned Tabasma
    [InlineData(4)] // target still alive
    [InlineData(5)] // another world group
    [InlineData(6)] // non-modular/wrong encounter source
    public async Task Only_a_real_win_over_the_configured_world_encounter_can_open(int failure)
    {
        using var fixture = new Fixture(Rule()).Install();
        var group = Group(); var fight = Fight();
        fight.Rojo.Add(new Fighter { Id = -1, MonsterId = failure == 2 ? 4740 : 4763,
            IsMonster = true, CurrentHP = failure == 4 ? 1 : 0, Invocador = failure == 3 ? 2 : 0 });
        if (failure == 1) fight.RoleplayMapId = 175641603;
        if (failure == 5) fight.DefenderLeaderId = -2183301;
        if (failure == 6) group.Modular = false;
        Assert.False(await G.TryOpenAsync(fight, failure != 0, group));
        Assert.False(fixture.Entry.Window.IsOpen);
    }

    [Fact]
    public async Task The_roleplay_map_win_opens_once_and_does_not_extend_on_a_duplicate_callback()
    {
        using var fixture = new Fixture(Rule()).Install();
        var fight = Fight();
        fight.Rojo.Add(new Fighter { Id = -1, MonsterId = 4763, IsMonster = true, CurrentHP = 0 });
        Assert.NotEqual(fight.MapId, fight.RoleplayMapId);
        Assert.True(await G.TryOpenAsync(fight, true, Group()));
        DateTime deadline = fixture.Entry.Window.Until;
        Assert.True(fixture.Entry.Window.IsOpen);
        Assert.True(await G.TryOpenAsync(fight, true, Group()));
        Assert.Equal(deadline, fixture.Entry.Window.Until);
    }


    [Fact]
    public async Task The_real_respawn_path_restores_the_authored_group_before_closing_and_preserves_other_groups()
    {
        const long map = 175641857;
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var loaded = (Dictionary<long, List<MobSpawnManager.MobGroup>>)typeof(MobSpawnManager).GetField("_asLoaded", flags)!.GetValue(null)!;
        var present = (Dictionary<long, List<MobSpawnManager.MobGroup>>)typeof(MobSpawnManager).GetField("_mapMobs", flags)!.GetValue(null)!;
        object sync = typeof(MobSpawnManager).GetField("_candado", flags)!.GetValue(null)!;
        List<MobSpawnManager.MobGroup>? oldLoaded, oldPresent;
        var original = Group();
        var unrelated = new MobSpawnManager.MobGroup { MobId = -2183399, CellId = 350 };
        using var fixture = new Fixture(Rule() with { Respawn = TimeSpan.FromMilliseconds(50) }).Install();
        lock (sync)
        {
            loaded.TryGetValue(map, out oldLoaded); present.TryGetValue(map, out oldPresent);
            loaded[map] = [original, unrelated]; present[map] = [unrelated];
        }
        try
        {
            var fight = Fight();
            fight.Rojo.Add(new Fighter { Id = -1, MonsterId = 4763, IsMonster = true, CurrentHP = 0 });
            Assert.True(await G.TryOpenAsync(fight, true, original));
            for (int i = 0; i < 200 && fixture.Entry.Window.IsOpen; i++) await Task.Delay(10);
            Assert.False(fixture.Entry.Window.IsOpen);
            var restored = Assert.IsType<MobSpawnManager.MobGroup>(MobSpawnManager.GetMobGroupById(original.MobId));
            Assert.NotSame(original, restored);
            Assert.Equal(original.CellId, restored.CellId);
            Assert.True(restored.Modular);
            Assert.Equal(4763, Assert.Single(restored.Members).Monster.Id);
            Assert.Same(unrelated, MobSpawnManager.GetMobGroupById(unrelated.MobId));
        }
        finally
        {
            // Wait for the entry's restoration turn before restoring shared fixture state.
            await fixture.Entry.Turn.WaitAsync();
            try
            {
                fixture.Entry.Window.Reset();
                lock (sync)
                {
                    if (oldLoaded == null) loaded.Remove(map); else loaded[map] = oldLoaded;
                    if (oldPresent == null) present.Remove(map); else present[map] = oldPresent;
                }
            }
            finally { fixture.Entry.Turn.Release(); }
        }
    }

    [Fact]
    public void Clock_elapsed_alone_does_not_claim_a_respawn_and_an_obsolete_owner_cannot_close_a_new_window()
    {
        var w = new G.Window(); var at = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        object first = Assert.IsType<object>(w.Won(at, TimeSpan.FromSeconds(10)));
        Assert.True(w.IsOpen);
        Assert.Null(w.Won(at.AddHours(1), TimeSpan.FromSeconds(10)));
        Assert.True(w.Close(first)); // same operation that restores the group
        object second = Assert.IsType<object>(w.Won(at.AddHours(1), TimeSpan.FromSeconds(10)));
        Assert.False(w.Close(first));
        Assert.True(w.IsOpen);
        Assert.True(w.Close(second));
        Assert.False(w.IsOpen);
    }

    [Fact]
    public void All_declared_faces_and_passage_aliases_share_the_same_victory_window()
    {
        Face[] faces =
        [
            new(175640579, [509638,509639], [509639], [191], 0, 1),
            new(175637508, [509658], [509658], [535], 0, 1)
        ];
        using var fixture = new Fixture(Rule(faces)).Install();
        Assert.False(G.MayPass(175640579, 509638));
        Assert.True(G.TryState(175640579, 509639, out int front)); Assert.Equal(0, front);
        Assert.True(G.TryState(175637508, 509658, out int back)); Assert.Equal(0, back);
        Assert.False(G.TryState(175640579, 509638, out _)); // passive bbox is not redrawn
        Assert.True(G.MayPass(175640579, 999999)); // ordinary route unchanged
        object token = Assert.IsType<object>(fixture.Entry.Window.Won(DateTime.UtcNow, TimeSpan.FromSeconds(1)));
        Assert.True(G.MayPass(175640579, 509638));
        Assert.True(G.TryState(175640579, 509639, out front)); Assert.Equal(1, front);
        Assert.True(G.TryState(175637508, 509658, out back)); Assert.Equal(1, back);
        Assert.True(fixture.Entry.Window.Close(token));
        Assert.False(G.MayPass(175640579, 509638));
    }


    [Fact]
    public void The_real_snapshot_keeps_passive_aliases_unplaced_and_registers_both_animated_faces()
    {
        MapManager.Initialize(); Interactives.Initialize(); TeleportManager.Initialize(); Resources.Initialize();
        InteractiveMessages.Forget(); InteractiveRegistry.Initialize();
        Face[] faces =
        [
            new(175640579, [509638,509639], [509639], [191], 0, 1),
            new(175637508, [509658], [509658], [535], 0, 1)
        ];
        using var fixture = new Fixture(Rule(faces)).Install();
        var viewer = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        viewer.BindAccount(900183350, 1); viewer.State.CharacterId = 900183350;
        viewer.State.MapId = 175640579; viewer.State.CellId = 219; viewer.EnterWorld();
        using var context = SessionContext.Push(viewer);
        var sourceType = typeof(MapInformationMessages).GetNestedType("LiveSource", BindingFlags.NonPublic)!;
        var source = (IMapInformationSource)Activator.CreateInstance(sourceType, true)!;
        void Observe(bool open)
        {
            foreach (var face in faces)
            {
                viewer.State.MapId = face.Map;
                var snapshot = MapInteractiveMessages.Snapshot(face.Map, viewer.AccountId);
                foreach (int id in face.Drawn)
                    Assert.Equal(new StatedElement(id, Interactives.ByElementId(face.Map, id).Cell, open ? 1 : 0, true),
                        Assert.Single(snapshot.States, state => state.ElementId == id));
                Assert.DoesNotContain(snapshot.States, state => state.ElementId == 509638 || state.ElementId == 509668);
                Assert.Contains(new MapObstacle(face.Obstacles.Single(), open ? MapObstacleState.ObstacleOpened : MapObstacleState.ObstacleClosed),
                    source.Obstacles(face.Map));
            }
        }
        Observe(false);
        object token = Assert.IsType<object>(fixture.Entry.Window.Won(DateTime.UtcNow, TimeSpan.FromMinutes(1)));
        Observe(true); Assert.True(fixture.Entry.Window.Close(token)); Observe(false);
    }

    [Fact]
    public void Missing_or_ambiguous_activation_data_is_rejected_instead_of_producing_an_unguarded_passage()
    {
        const string valid = """
            {"gates":[{"id":"fixture","map":175641857,"group":-2183300,"monster":4763,"respawnSeconds":10,
              "faces":[{"map":175640579,"elements":[509638,509639],"drawn":[509639],
               "obstacles":[191],"closedState":0,"openState":1}]}]}
            """;
        Assert.Single(G.Parse(valid));
        Assert.ThrowsAny<Exception>(() => G.Parse(valid.Replace("\"respawnSeconds\":10,", "")));
        Assert.Throws<InvalidDataException>(() => G.Parse(valid.Replace("\"respawnSeconds\":10", "\"respawnSeconds\":0")));
        Assert.Throws<InvalidDataException>(() => G.Parse(valid.Replace("-2183300", "-1027471")));
        Assert.Throws<InvalidDataException>(() => G.Parse(valid.Replace("[509638,509639]", "[509638,509638]")));
    }

    [Fact]
    public void An_authored_modular_group_survives_roundtrip_and_keeps_existing_four_to_eight_scaling()
    {
        string path = Path.Combine(Path.GetTempPath(), "victory-gate-group-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var members = Enumerable.Range(0, 8).Select(i => new MobMemberSpec { MonsterId = i == 0 ? 4763 : 4741, Grade = 1 }).ToArray();
            MobGroupContent.Save(path, [new MobGroupSpawn { MapId = 175641857, GroupId = -2183300,
                Cell = 312, Modular = true, Members = members }], []);
            var store = MobGroupContent.Load(path);
            Assert.True(store.TryGet(new(175641857, -2183300), out var row));
            Assert.True(row.Value.Modular);
            Assert.Empty(row.Value.WinItems);
            var group = Group();
            group.Members = members.Select(m => new MobSpawnManager.MobMember { Monster = new() { Id = m.MonsterId }, GradeIndex = m.Grade }).ToList();
            Assert.Equal(4, MobSpawnManager.MembersFor(group, 1).Count);
            Assert.Equal(5, MobSpawnManager.MembersFor(group, 5).Count);
            Assert.Equal(8, MobSpawnManager.MembersFor(group, 8).Count);
            Assert.All(new[] { 1, 5, 8 }, size => Assert.Equal(4763, MobSpawnManager.MembersFor(group, size)[0].Monster.Id));
        }
        finally { File.Delete(path); }
    }
}
