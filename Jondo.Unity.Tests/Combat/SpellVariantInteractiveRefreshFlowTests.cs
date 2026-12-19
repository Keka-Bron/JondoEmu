using System.Collections.Concurrent;
using System.Reflection;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Combat;

/// <summary>
/// Calls the actual handler and map snapshot through an owned semantic session, without a socket.
/// Spell and map catalogues are read from the test runner's isolated root; no character choice is persisted.
/// </summary>
[Collection(ReplacedServerTables.Name)]
public sealed class SpellVariantInteractiveRefreshFlowTests
{
    private const long Character = 8_906_247_109, House = 225968899, PlacementFight = 8_906_247_109;
    private const int Stove = 529206, Pair = 484, Active = 350, Inactive = 24006;
    private static readonly FieldInfo FightsField = typeof(NpcFights).GetField("_fights", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly ConcurrentDictionary<long, HashSet<int>> Learned =
        (ConcurrentDictionary<long, HashSet<int>>)typeof(LearnedSpells).GetField("_known", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    private static readonly ConcurrentDictionary<long, FightInstance> ActiveFights =
        (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler).GetField("_activeFights", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    [Fact]
    public async Task Selecting_Flamiche_refreshes_the_already_drawn_stove_after_activation_without_reentering()
    {
        using var f = new Fixture();
        Assert.Empty(f.StoveSnapshot().EnabledSkills);
        long map = f.Session.MapId;
        await f.Select(Active);
        Assert.Equal(map, f.Session.MapId);
        Assert.Equal(Active, f.Session.State.ChosenSpells[Pair]);
        Assert.Collection(f.Codec.Frames,
            frame => Assert.Equal(new SpellVariantActivationEvent(Active, true), frame.Content),
            frame => Assert.Equal(Stove, Assert.IsType<StatedElementUpdatedEvent>(frame.Content).StatedElement!.ElementId),
            frame => {
                var shown = Assert.IsType<InteractiveElementUpdatedEvent>(frame.Content).InteractiveElement!;
                Assert.Equal(Stove, shown.ElementId);
                var skill = Assert.Single(shown.EnabledSkills);
                Assert.Equal(Jondo.Unity.World.Quests.QuestBinding.DefaultSkill, skill.SkillId);
                Assert.Equal(Interactives.SkillInstanceOf(Stove), skill.SkillInstanceUid);
                Assert.Empty(shown.DisabledSkills);
            });
        Assert.All(f.Codec.Frames, frame => Assert.Null(frame.Uid));
        Assert.Equal(0, f.Codec.Decodes);
        Assert.Equal(0, f.Session.State.SpellChoicesCharacterId);
    }

    [Fact]
    public async Task Returning_to_Flameche_removes_the_stove_skill_on_the_same_map()
    {
        using var f = new Fixture();
        f.Session.State.ChosenSpells[Pair] = Active;
        Assert.Single(f.StoveSnapshot().EnabledSkills);
        await f.Select(Inactive);
        Assert.Equal(Inactive, f.Session.State.ChosenSpells[Pair]);
        Assert.Collection(f.Codec.Frames,
            frame => Assert.Equal(new SpellVariantActivationEvent(Inactive, true), frame.Content),
            frame => {
                var shown = Assert.IsType<InteractiveElementUpdatedEvent>(frame.Content).InteractiveElement!;
                Assert.Equal(Stove, shown.ElementId);
                Assert.Empty(shown.EnabledSkills);
                Assert.Empty(shown.DisabledSkills);
            });
        Assert.Equal(House, f.Session.MapId);
    }

    [Fact]
    public async Task Choosing_an_unrelated_spell_pair_sends_no_map_updates()
    {
        using var f = new Fixture();
        var unrelated = SpellTable.PairsOf(f.Session.State.Breed).First();
        Assert.False(unrelated.Holds(Active));
        Assert.NotEqual(Pair, unrelated.Id);
        await f.Select(unrelated.Variant);
        Assert.Equal(new SpellVariantActivationEvent(unrelated.Variant, true), Assert.Single(f.Codec.Frames).Content);
        Assert.Equal(Inactive, f.Session.State.ChosenSpells[Pair]);
        Assert.Empty(f.StoveSnapshot().EnabledSkills);
    }

    [Fact]
    public async Task A_real_placement_fight_accepts_the_variant_but_never_refreshes_roleplay_elements()
    {
        using var f = new Fixture();
        var fight = new FightInstance(PlacementFight, House);
        fight.AddPlayer(new Fighter { Id = Character, Level = 200, CurrentHP = 100, MaxHP = 100 });
        Assert.Equal(FightState.Placement, fight.State);
        Assert.True(ActiveFights.TryAdd(PlacementFight, fight));
        try
        {
            f.Session.State.IsInFight = true;
            f.Session.State.FightId = PlacementFight;
            await f.Select(Active);
            Assert.Equal(Active, f.Session.State.ChosenSpells[Pair]);
            Assert.Equal(new SpellVariantActivationEvent(Active, true), f.Codec.Frames[0].Content);
            Assert.DoesNotContain(f.Codec.Frames, frame => frame.Content is InteractiveElementUpdatedEvent or StatedElementUpdatedEvent);
        }
        finally
        {
            Assert.True(ActiveFights.TryRemove(PlacementFight, out var removed));
            Assert.Same(fight, removed);
            f.Session.State.IsInFight = false;
            f.Session.State.FightId = 0;
        }
    }

    [Fact]
    public async Task A_false_encounter_criterion_keeps_the_stove_passive_after_selecting_Flamiche()
    {
        using var f = new Fixture("PL>200");
        Assert.Equal(200, f.Session.State.CharacterLevel);
        await f.Select(Active);
        Assert.Equal(Active, f.Session.State.ChosenSpells[Pair]);
        Assert.Collection(f.Codec.Frames,
            frame => Assert.Equal(new SpellVariantActivationEvent(Active, true), frame.Content),
            frame => {
                var shown = Assert.IsType<InteractiveElementUpdatedEvent>(frame.Content).InteractiveElement!;
                Assert.Equal(Stove, shown.ElementId);
                Assert.Empty(shown.EnabledSkills);
                Assert.Empty(shown.DisabledSkills);
            });
        Assert.Empty(f.StoveSnapshot().EnabledSkills);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly RecordingCodec Codec = new();
        internal readonly GameSession Session;
        private readonly object? _previousFights;
        private readonly HashSet<int>? _previousLearned;

        internal Fixture(string criterion = "")
        {
            SpellTable.Initialize();
            Interactives.Initialize();
            InteractiveRegistry.Initialize();
            QuestEngine.Load();
            Assert.Equal(Pair, SpellTable.CommonPairOf(Active)!.Id);
            Assert.True(SpellTable.GradeFor(Active, 200) > 0);
            Assert.Equal(Stove, Interactives.ByElementId(House, Stove).Id);
            _previousFights = FightsField.GetValue(null);
            FightsField.SetValue(null, new List<NpcFights.Fight> {
                new() { MapId = House, ElementId = Stove, ActiveSpell = Active, Criterion = criterion }
            });
            Learned.TryGetValue(Character, out _previousLearned);
            Learned[Character] = new HashSet<int> { Active };
            Session = new GameSession(Codec, _ => Task.CompletedTask);
            // No authenticated account is needed to call the semantic handler. AccountId=0
            // avoids administration-role lookup; SpellChoicesCharacterId=0 prevents persistence.
            Session.State.CharacterId = Character;
            Session.State.CharacterLevel = 200;
            Session.State.Breed = 7;
            Session.State.MapId = House;
            Session.State.SpellChoicesCharacterId = 0;
            Session.State.ChosenSpells[Pair] = Inactive;
        }

        internal InteractiveElement StoveSnapshot()
        {
            using var context = SessionContext.Push(Session);
            return Assert.Single(MapInteractiveMessages.Snapshot(House, Session.AccountId).Elements, element => element.ElementId == Stove);
        }

        internal async Task Select(int spell)
        {
            var wrong = GameSession.SinSocket();
            wrong.State.MapId = House + 1;
            using var context = SessionContext.Push(wrong);
            using var turn = await Session.EnterTurnAsync();
            await SpellHandler.HandleVariantAsync(Session, new(spell)).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Same(wrong, SessionContext.Actual);
            Assert.Equal(0, Session.UnoCadaVez.CurrentCount);
            Assert.Null(Session.Stream);
        }

        public void Dispose()
        {
            FightsField.SetValue(null, _previousFights);
            if (_previousLearned == null) Learned.TryRemove(Character, out _);
            else Learned[Character] = _previousLearned;
        }
    }

    private sealed class RecordingCodec : IGameCodec
    {
        internal readonly List<GameFrame> Frames = [];
        internal int Decodes;
        public byte[] Encode(GameFrame frame)
        {
            Frames.Add(frame);
            return [0x71, checked((byte)Frames.Count)];
        }
        public GameFrame Decode(ReadOnlySpan<byte> payload)
        {
            Decodes++;
            throw new InvalidOperationException("Unexpected decoding in semantic variant refresh");
        }
    }
}
