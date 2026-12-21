using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Harvest = Jondo.Unity.Server.Managers.ScriptedElementHarvests;

namespace Jondo.Unity.Tests.World;

/// <summary>Actual handlers and codecs with private catalogues/characters.
/// Fixture progress and controlled dice are test preconditions, never native quest evidence.</summary>
[Collection("ValoniaEngineOptIns")]
public sealed class ValoniaFollowerHarvestTests
{
    private static long _nextCharacter = 8_906_248_200;
    private static readonly Jondo.Unity.Protocol.Game.Wire.GameCodec Codec = new();
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Actual_follower_handover_removes_the_recovery_actor_after_item_delivery(bool marthos, bool occupied)
    {
        using var fixture = new Fixture();
        long map = marthos ? 224788995 : 224658181;
        int npc = marthos ? 6953 : 6951, item = marthos ? 27750 : 27751;
        int objective = marthos ? 18828 : 18819;
        int[] done = marthos ? [18823, 18827, 18825, 18826] : [18816];
        await using var pipe = await fixture.Open(map, done);
        using var context = SessionContext.Push(pipe.Session);
        if (!marthos) Assert.True(await Equipment.GiveAsync(pipe.Session, 27745, 1));
        if (occupied) Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, 27750, 1));
        var existingItem = occupied ? Equipment.All(pipe.Session).Single(x => x.Template == 27750) : null;
        long actor = Npcs.Of(map).Single(n => n.NpcId == (marthos ? 6953 : 6952)).ContextualId;
        long original = Npcs.Of(map).Single(n => n.NpcId == npc).ContextualId;
        Assert.Contains(Npcs.OnMap(map), n => n.ContextualId == original);
        await NpcHandler.InteractAsync(pipe.Session, new NpcGenericActionRequest(Npcs.Talk, map, checked((int)original)));
        foreach (int reply in marthos ? new[] { 69826, 69825 } : Array.Empty<int>())
        {
            Assert.Contains(reply, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(reply));
        }
        int last = marthos ? 69824 : 69818;
        Assert.Contains(last, pipe.Session.State.LastNpcReplies);
        await Frames(pipe);
        var economy = (pipe.Session.State.Experience, pipe.Session.State.Kamas);
        await NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(last));
        var frames = await Frames(pipe);
        Assert.True(QuestEngine.Log!.ObjectiveDone(objective));
        Assert.Equal(1, Equipment.HowMany(pipe.Session, item));
        if (!marthos) Assert.Equal(0, Equipment.HowMany(pipe.Session, 27745));
        Assert.False(QuestEngine.Log.ObjectiveDone(marthos ? 18829 : 18818));
        Assert.False(QuestEngine.Log.Finished(2482));
        Assert.Equal(economy, (pipe.Session.State.Experience, pipe.Session.State.Kamas));
        Assert.DoesNotContain(Npcs.OnMap(map), n => n.ContextualId == actor);
        int gain = frames.FindIndex(x => x.Opcode == "iua" && HasInt(x.Content, item));
        int show = frames.FindIndex(x => x.Opcode == "jsn" && HasInt(x.Content, actor));
        int remove = frames.FindLastIndex(x => x.Opcode == "kmu" && HasInt(x.Content, actor));
        Assert.True(gain >= 0);
        if (!marthos)
        {
            Assert.True(show >= 0 && show < gain, "The original recovery spawn is announced before the grant.");
            Assert.True(remove > gain, "The grant must remove the stale recovery actor afterwards.");
            Assert.Contains(frames, x => x.Opcode == "ios" && HasInt(x.Content, 52046));
            Assert.Equal(6951, pipe.Session.State.OpenDialogueNpcId);
            await NpcHandler.CloseAsync(pipe.Session);
            Assert.Contains(await Frames(pipe), x => x.Opcode == "kld" && x.Content is DialogLeaveEvent);
            Assert.Equal(0, pipe.Session.State.OpenDialogueNpcId);
            Assert.Equal(0, pipe.Session.State.LastNpcQuestion);
            Assert.Empty(pipe.Session.State.LastNpcReplies);
        }
        else Assert.True(remove >= 0 && remove > show);
        if (occupied)
        {
            Assert.Equal(existingItem!.Uid, Equipment.All(pipe.Session).Single(x => x.Template == 27750).Uid);
            var slots = BonusSlots.SlotsFor(Forgemagic.TemplateOf(27750)!.Type);
            Assert.Contains(existingItem!.Position, slots);
            Assert.DoesNotContain(Equipment.All(pipe.Session).Single(x => x.Template == 27751).Position, slots);
        }
        int before = Equipment.HowMany(pipe.Session, item);
        var objectives = QuestEngine.Log.Run(2482)!.Done.Order().ToArray();
        // An adversarial stale reply, not another native interaction.
        pipe.Session.State.OpenDialogueNpcId = npc;
        pipe.Session.State.OpenDialogueMapId = map;
        pipe.Session.State.OpenDialogueMessage = marthos ? 52055 : 52045;
        pipe.Session.State.LastNpcQuestion = pipe.Session.State.OpenDialogueMessage;
        pipe.Session.State.LastNpcReplies = [last];
        await NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(last));
        await Frames(pipe);
        Assert.Equal(before, Equipment.HowMany(pipe.Session, item));
        Assert.Equal(objectives, QuestEngine.Log.Run(2482)!.Done.Order().ToArray());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Serpyn_cannot_be_granted_without_both_the_previous_objective_and_serpe(bool previous, bool serpe)
    {
        using var fixture = new Fixture();
        await using var pipe = await fixture.Open(224658181, previous ? [18816] : []);
        using var context = SessionContext.Push(pipe.Session);
        if (serpe) Assert.True(await Equipment.GiveAsync(pipe.Session, 27745, 1));
        var actor = Npcs.OnMap(224658181).Single(x => x.NpcId == 6951);
        await NpcHandler.InteractAsync(pipe.Session, new NpcGenericActionRequest(Npcs.Talk, 224658181, checked((int)actor.ContextualId)));
        await NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(69818));
        await Frames(pipe);
        Assert.False(QuestEngine.Log!.ObjectiveDone(18819));
        Assert.Equal(0, Equipment.HowMany(pipe.Session, 27751));
        Assert.Equal(serpe ? 1 : 0, Equipment.HowMany(pipe.Session, 27745));
    }

    [Theory]
    [InlineData("no-quest")]
    [InlineData("before-report")]
    [InlineData("craft-finished")]
    public async Task Ineligible_native_click_returns_an_error_without_scenery_or_quest_credit(string phase)
    {
        using var fixture = new Fixture();
        int[] done = phase == "craft-finished" ? [18823, 18827, 18825] : phase == "before-report" ? [18823] : [];
        await using var pipe = await fixture.Open(224790532, done, phase != "no-quest");
        using var context = SessionContext.Push(pipe.Session);
        await Click(pipe.Session, 529508);
        var output = await Frames(pipe);
        Assert.Contains(output, x => x.Content is InteractiveUseErrorEvent && HasInt(x.Content, 529508));
        Assert.Equal(0, pipe.Session.State.FightId);
        Assert.Equal(0, Equipment.HowMany(pipe.Session, 27748));
        Assert.DoesNotContain(529508, pipe.Session.State.ElementsUsed);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(49, 1)]
    [InlineData(50, 0)]
    [InlineData(99, 0)]
    public async Task Click_bonus_is_independent_of_real_encounter_loot_and_never_completes_the_quest(int roll, int quantity)
    {
        using var fixture = new Fixture();
        var site = Site();
        await using var pipe = await fixture.Open(site.Map, [18823, 18827]);
        using var context = SessionContext.Push(pipe.Session);
        var state = fixture.NewState();
        var fight = Definition(site);
        var before = (pipe.Session.State.Experience, pipe.Session.State.Kamas);
        await Harvest.UseAsync(pipe.Session, site, fight, state, _ => roll,
            () => ScriptedFightHandler.StartAsync(pipe.Session, fight, site.Map),
            () => Equipment.GiveAsync(pipe.Session, site.Item, 1));
        await Frames(pipe);
        AssertFight(pipe.Session);
        Assert.Equal(quantity, Equipment.HowMany(pipe.Session, 27748));
        Assert.Equal(ResourceState.Depleted, state.StateOf(site, pipe.Session.CharacterId));
        Assert.False(QuestEngine.Log!.ObjectiveDone(18825));
        Assert.False(QuestEngine.Log.Finished(2482));
        Assert.Equal(0, Equipment.HowMany(pipe.Session, 27746));
        Assert.Equal(before, (pipe.Session.State.Experience, pipe.Session.State.Kamas));
    }

    [Theory]
    [InlineData("false-before-start")]
    [InlineData("throw-before-start")]
    [InlineData("throw-after-created")]
    [InlineData("throw-after-delivery")]
    public async Task Failed_start_releases_the_site_but_an_actual_fight_or_delivered_bonus_cannot_be_rerolled(string fault)
    {
        using var fixture = new Fixture();
        var site = Site();
        await using var pipe = await fixture.Open(site.Map, [18823, 18827]);
        using var context = SessionContext.Push(pipe.Session);
        var state = fixture.NewState();
        var fight = Definition(site);
        async Task<bool> Start()
        {
            if (fault == "false-before-start") return false;
            if (fault == "throw-before-start") throw new IOException("Private pre-start failure");
            bool result = await ScriptedFightHandler.StartAsync(pipe.Session, fight, site.Map);
            if (fault == "throw-after-created") throw new IOException("Private post-creation failure");
            return result;
        }
        async Task<bool> Give()
        {
            await Equipment.GiveAsync(pipe.Session, site.Item, 1);
            throw new IOException("Private notification failure after delivery");
        }
        if (fault == "false-before-start")
            await Harvest.UseAsync(pipe.Session, site, fight, state, _ => 0, Start, Give);
        else
            await Assert.ThrowsAsync<IOException>(() => Harvest.UseAsync(pipe.Session, site, fight, state, _ => 0, Start, Give));
        bool created = fault.StartsWith("throw-after", StringComparison.Ordinal);
        Assert.Equal(created, pipe.Session.State.FightId != 0);
        Assert.Equal(created ? ResourceState.Depleted : ResourceState.Full, state.StateOf(site, pipe.Session.CharacterId));
        Assert.Equal(fault == "throw-after-delivery" ? 1 : 0, Equipment.HowMany(pipe.Session, 27748));
        var output = await Frames(pipe);
        if (fault == "false-before-start")
            Assert.Contains(output, x => x.Content is InteractiveUseErrorEvent && HasInt(x.Content, site.Element));
        EndPlacement(pipe.Session, site.Map);
        if (created)
        {
            int calls = 0;
            await Harvest.UseAsync(pipe.Session, site, fight, state, _ => 0,
                () => { calls++; return Task.FromResult(true); },
                () => { calls++; return Task.FromResult(true); });
            Assert.Equal(0, calls);
            Assert.Contains(await Frames(pipe), x => x.Content is InteractiveUseErrorEvent);
        }
    }

    [Fact]
    public async Task Real_dispatch_spends_each_native_site_once_and_content_reload_preserves_the_world_cooldown()
    {
        using var fixture = new Fixture();
        await using var observer = await fixture.Open(224790532, [18823, 18827]);
        foreach (int element in new[] { 529508, 529509, 529506 })
        {
            var site = Site(element);
            await using var pipe = await fixture.Open(site.Map, [18823, 18827]);
            using var context = SessionContext.Push(pipe.Session);
            if (element == 529508)
            {
                await InteractiveActionHandler.UseAsync(pipe.Session,
                    new InteractiveUseRequest(Interactives.SkillInstanceOf(element) + 1, element, null));
                Assert.Equal(0, pipe.Session.State.FightId);
                Assert.Equal(0, Equipment.HowMany(pipe.Session, site.Item));
            }
            await Click(pipe.Session, element);
            await Frames(pipe);
            AssertFight(pipe.Session);
            int bonus = Equipment.HowMany(pipe.Session, site.Item);
            Assert.InRange(bonus, 0, 1);
            EndPlacement(pipe.Session, site.Map);
            await Click(pipe.Session, element);
            Assert.Contains(await Frames(pipe), x => x.Content is InteractiveUseErrorEvent && HasInt(x.Content, element));
            Assert.Equal(0, pipe.Session.State.FightId);
            Assert.Equal(bonus, Equipment.HowMany(pipe.Session, site.Item));
            var snapshot = MapInteractiveMessages.Snapshot(site.Map, pipe.Session.AccountId);
            Assert.Empty(snapshot.Elements.Single(x => x.ElementId == element).EnabledSkills);
            Assert.Equal(1, snapshot.States.Single(x => x.ElementId == element).State);
        }
        using (SessionContext.Push(observer.Session))
        {
            Harvest.ForgetDefinitions();
            var snapshot = MapInteractiveMessages.Snapshot(observer.Session.MapId, observer.Session.AccountId);
            Assert.Empty(snapshot.Elements.Single(x => x.ElementId == 529508).EnabledSkills);
            Assert.Equal(1, snapshot.States.Single(x => x.ElementId == 529508).State);
        }
    }

    private static Harvest.Site Site(int element = 529508)
        => new(element == 529506 ? 224790021 : 224790532, element, 27748, 50, 300, Harvest.CooldownScope.World);
    private static Task Click(GameSession session, int element)
        => InteractiveActionHandler.UseAsync(session, new InteractiveUseRequest(Interactives.SkillInstanceOf(element), element, null));
    private static NpcFights.Fight Definition(Harvest.Site site)
        => NpcFights.ForElement(site.Map, site.Element, SessionContext.State.ElementsUsed.Contains)!;
    private static void AssertFight(GameSession session)
    {
        var fight = FightHandler.FightById(session.State.FightId);
        Assert.NotNull(fight);
        Assert.Equal(new[] { 7300, 7301, 7301, 7301, 7301, 7301, 7301, 7301 }, fight!.Rojo.Select(x => x.MonsterId).Order());
        Assert.All(fight.Rojo, x => { Assert.True(x.CurrentHP > 0); Assert.Equal(x.MaxHP, x.CurrentHP); Assert.False(x.EsInvocado); });
        Assert.Empty(fight.WinItems);
        fight.CancelPlacementTimer();
    }
    private static void EndPlacement(GameSession session, long map)
    {
        var active = (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler).GetField("_activeFights", PrivateStatic)!.GetValue(null)!;
        if (active.TryRemove(session.State.FightId, out var fight)) { fight.CancelPlacementTimer(); fight.CancelTurnTimer(); }
        session.State.IsInFight = false; session.State.FightId = 0; session.State.MapId = map; session.State.CellId = 300;
    }
    private static bool HasInt(object? value, long number, HashSet<object>? seen = null)
    {
        if (value is null) return false;
        if (value is int i) return i == number;
        if (value is long l) return l == number;
        if (value is Google.Protobuf.IMessage raw)
            return raw.Descriptor.Fields.InFieldNumberOrder().Any(f => HasInt(f.Accessor.GetValue(raw), number, seen));
        var type = value.GetType();
        if (value is string || type.IsPrimitive || type.IsEnum) return false;
        seen ??= new(ReferenceEqualityComparer.Instance);
        if (!seen.Add(value)) return false;
        if (value is IEnumerable values) return values.Cast<object?>().Any(x => HasInt(x, number, seen));
        if (type.Namespace == null || !type.Namespace.StartsWith("Jondo.Unity.Protocol", StringComparison.Ordinal)) return false;
        return type.GetProperties().Where(x => x.GetIndexParameters().Length == 0).Any(x => HasInt(x.GetValue(value), number, seen));
    }
    private sealed record Packet(string Opcode, object Content);
    private static async Task<List<Packet>> Frames(ClientPipe pipe)
    {
        var sentinel = Codec.Encode(new(new DocumentReadingBeginEvent(248200001), null));
        await pipe.Session.SendAsync(new DocumentReadingBeginEvent(248200001));
        var result = new List<Packet>();
        for (int i = 0; i < 256; i++)
        {
            var frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
            if (frame.SequenceEqual(sentinel)) return result;
            string op = ConnectionProtocol.ReadOpcode(frame) ?? "";
            object content;
            try { content = Codec.Decode(frame).Content; }
            catch (GameConversionException) when (op is "lzs" or "lzp")
            { content = Codec.DecodeRawPayload(op, Codec.ReadEnvelope(frame).Content.Value.Span); }
            result.Add(new(op, content));
        }
        throw new InvalidOperationException("Private fixture sentinel missing");
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ValoniaEngineFixture _actors;
        private readonly FieldInfo _fightField = typeof(NpcFights).GetField("_fights", PrivateStatic)!;
        private readonly FieldInfo _siteField = typeof(Harvest).GetField("_sites", PrivateStatic)!;
        private readonly object? _oldFights, _oldSites;
        private readonly List<GameSession> _sessions = [];
        private readonly List<long> _characters = [];
        private readonly List<Harvest.HarvestState> _states = [];
        private readonly List<(IDictionary Dictionary, DictionaryEntry[] Original)> _globalState = [];
        internal Fixture()
        {
            DatabaseManager.EnsureProgressionTables();
            EffectFields.Initialize(); Interactives.Initialize(); SkillManager.Initialize();
            QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); NpcDialogues.Reload();
            MapManager.Initialize(); DungeonManager.Initialize(); TeleportManager.Initialize();
            MobSpawnManager.EnsureMonsterData(); Resources.Initialize();
            NpcFights.Forget(); NpcFights.OnMap(224790532).ToList();
            _oldFights = _fightField.GetValue(null); _oldSites = _siteField.GetValue(null);
            var shared = (Harvest.HarvestState)typeof(Harvest).GetField("State", PrivateStatic)!.GetValue(null)!;
            foreach (string field in new[] { "_busy", "_spent" })
            {
                var dictionary = (IDictionary)typeof(Harvest.HarvestState).GetField(field, PrivateInstance)!.GetValue(shared)!;
                _globalState.Add((dictionary, dictionary.Keys.Cast<object>().Select(key => new DictionaryEntry(key, dictionary[key])).ToArray()));
                dictionary.Clear();
            }
            _actors = new ValoniaEngineFixture(Catalogue);
            using var document = JsonDocument.Parse(Catalogue);
            _fightField.SetValue(null, document.RootElement.GetProperty("fights").EnumerateArray().Select(NpcFights.Parse).ToList());
            _siteField.SetValue(null, new[] { Site(529508), Site(529509), Site(529506) });
            InteractiveRegistry.Initialize();
        }
        internal Harvest.HarvestState NewState()
        {
            var state = new Harvest.HarvestState(() => DateTimeOffset.UtcNow);
            _states.Add(state); return state;
        }
        internal async Task<ClientPipe> Open(long map, int[] done, bool active = true)
        {
            long id = Interlocked.Increment(ref _nextCharacter);
            _characters.Add(id);
            using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                db.Open(); using var command = db.CreateCommand();
                command.CommandText = "INSERT INTO Characters(Id,AccountId,Name,Breed,Sex,Level,MapId,CellId,Kamas,Experience) VALUES($id,$id,$n,1,0,200,$map,300,1000,1000000);";
                command.Parameters.AddWithValue("$id", id); command.Parameters.AddWithValue("$n", "FollowerHarvestFixture" + id);
                command.Parameters.AddWithValue("$map", map); command.ExecuteNonQuery();
            }
            var pipe = await ClientPipe.OpenAsync(id, id, map, "FollowerHarvestFixture");
            _sessions.Add(pipe.Session);
            using (SessionContext.Push(pipe.Session))
            {
                pipe.Session.State.CharacterLevel = 200; pipe.Session.State.CellId = 300;
                QuestEngine.LoadFrom(id);
                if (active) QuestEngine.Log!.Restore(2482, 3139, string.Join(",", done), false);
            }
            return pipe;
        }
        public void Dispose()
        {
            foreach (var session in _sessions) EndPlacement(session, session.MapId);
            foreach (var state in _states)
                foreach (string field in new[] { "_busy", "_spent" })
                    ((IDictionary)typeof(Harvest.HarvestState).GetField(field, PrivateInstance)!.GetValue(state)!).Clear();
            foreach (var row in _globalState)
            {
                row.Dictionary.Clear();
                foreach (var entry in row.Original) row.Dictionary.Add(entry.Key, entry.Value);
            }
            _fightField.SetValue(null, _oldFights); _siteField.SetValue(null, _oldSites);
            _actors.Dispose();
            foreach (long id in _characters)
            {
                foreach (int quest in FollowedQuests.Of(id)) FollowedQuests.Unfollow(id, quest);
                using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$id; DELETE FROM CharacterItems WHERE CharacterId=$id; " +
                    "DELETE FROM CharacterElements WHERE CharacterId=$id; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$id; " +
                    "DELETE FROM Characters WHERE Id=$id;";
                command.Parameters.AddWithValue("$id", id); command.ExecuteNonQuery();
            }
        }
    }
    private const string Catalogue = """
{"bindings":[{"quest":2482,"objective":18816,"kind":"reply","anyOrder":true,"npc":6951,"map":224658181,"replies":[69814]},{"quest":2482,"objective":18819,"kind":"reply","anyOrder":true,"npc":6951,"map":224658181,"replies":[69818],"afterObjectives":[18816]},{"quest":2482,"objective":18818,"kind":"enter","anyOrder":true,"map":224790533,"requires":[{"item":27751,"count":1}],"spends":true,"afterObjectives":[18819]},{"quest":2482,"objective":18817,"kind":"reply","anyOrder":true,"npc":6950,"map":224789506,"replies":[69822]},{"quest":2482,"objective":18820,"kind":"beat","anyOrder":true,"map":224789506,"npc":6950,"monster":7299,"afterObjectives":[18817]},{"quest":2482,"objective":18823,"kind":"click","anyOrder":true,"map":224788995,"elements":[{"map":224788995,"element":529510}],"stayOnMap":true},{"quest":2482,"objective":18827,"kind":"reply","anyOrder":true,"map":224790533,"npc":6954,"replies":[69804],"afterObjectives":[18823]},{"quest":2482,"objective":18825,"kind":"order","anyOrder":true,"map":224790533,"afterObjectives":[18827]},{"quest":2482,"objective":18826,"kind":"click","anyOrder":true,"map":224788995,"elements":[{"map":224788995,"element":529510}],"stayOnMap":true,"requires":[{"item":27746,"count":1}],"spends":true,"showsNpc":6953,"afterObjectives":[18825]},{"quest":2482,"objective":18828,"kind":"reply","anyOrder":true,"map":224788995,"npc":6953,"replies":[69824],"afterObjectives":[18826]},{"quest":2482,"objective":18829,"kind":"enter","anyOrder":true,"map":224790533,"requires":[{"item":27750,"count":1}],"spends":true,"afterObjectives":[18828]},{"quest":2482,"objective":18830,"kind":"reply","anyOrder":false,"map":224790533,"npc":6954,"replies":[69808,69809],"afterObjectives":[18816,18819,18818,18817,18820,18823,18827,18825,18826,18828,18829]}],"dialogues":[{"npc":6951,"map":224658181,"opening":52042,"openings":[{"quest":2482,"objective":18819,"pending":18818,"message":52046},{"quest":2482,"objective":18816,"pending":18819,"message":52045}],"lines":[{"message":52042,"choices":[{"reply":69816,"next":52043,"quest":2482,"beforeObjective":18816}]},{"message":52043,"choices":[{"reply":69815,"next":52044,"quest":2482,"beforeObjective":18816}]},{"message":52044,"choices":[{"reply":69814,"next":52045,"quest":2482,"beforeObjective":18816,"completes":18816,"params":[[30,18816]]}]},{"message":52045,"choices":[{"reply":69818,"next":52046,"quest":2482,"afterObjective":18816,"beforeObjective":18819,"completes":18819,"gives":27751,"params":[[30,18819]]},{"reply":69813,"quest":2482,"afterObjective":18816,"beforeObjective":18819}]},{"message":52046,"choices":[{"reply":69817,"quest":2482,"afterObjective":18819,"beforeObjective":18818,"leaves":true}]}]},{"npc":6952,"map":224658181,"opening":52047,"lines":[{"message":52047,"choices":[{"reply":69819,"quest":2482,"afterObjective":18819,"beforeObjective":18818,"gives":27751,"criterion":"PO!27751","leaves":true}]}]},{"npc":6953,"map":224788995,"opening":52053,"openings":[{"quest":2482,"objective":18828,"pending":18829,"message":52055}],"lines":[{"message":52053,"choices":[{"reply":69826,"next":52054,"quest":2482,"afterObjective":18826,"beforeObjective":18828}]},{"message":52054,"choices":[{"reply":69825,"next":52055,"quest":2482,"afterObjective":18826,"beforeObjective":18828}]},{"message":52055,"choices":[{"reply":69824,"quest":2482,"afterObjective":18826,"beforeObjective":18828,"completes":18828,"gives":27750,"params":[[30,18828]],"leaves":true},{"reply":69827,"quest":2482,"afterObjective":18828,"beforeObjective":18829,"gives":27750,"criterion":"PO!27750","leaves":true}]}]}],"spawns":[{"map":224658181,"npc":6951,"cell":344,"orientation":1,"criterion":"Qa=2482&Qo<18819"},{"map":224658181,"npc":6952,"cell":344,"orientation":1,"criterion":"Qa=2482&Qo>18819&Qo<18818&PO!27751"},{"map":224788995,"npc":6953,"cell":287,"orientation":1,"criterion":"Qa=2482&Qo>18826&Qo<18829&PO!27750"}],"passages":[],"fights":[{"map":224790532,"element":529508,"type":-1,"solo":false,"monsters":[{"monster":7300,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1}],"criterion":"Qa=2482&Qo>18827&Qo<18825"},{"map":224790532,"element":529509,"type":-1,"solo":false,"monsters":[{"monster":7300,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1}],"criterion":"Qa=2482&Qo>18827&Qo<18825"},{"map":224790021,"element":529506,"type":-1,"solo":false,"monsters":[{"monster":7300,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1},{"monster":7301,"grade":1}],"criterion":"Qa=2482&Qo>18827&Qo<18825"}]}
""";
}
