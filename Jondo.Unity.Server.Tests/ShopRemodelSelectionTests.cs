using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ShopRemodelSelectionTests
{
    private static readonly GameCodec Codec = new();
    private const long CharacterId = 9_130_000_001;
    private static readonly CharacterRemodelingInformation Model = new("Remodeled", 1, [0x01112233],
        null, 0, Gender.Female, 8);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(16, 23)]
    [InlineData(8, 31)]
    public void Pending_selection_keeps_every_basic_card_and_a_separate_detached_remodel(int required, int allowed)
    {
        int[] colors = [0x01112233];
        int[] lookColors = [0x01445566];
        var model = Model with { Colors = colors, CharacterToRemodelInformation = new(required, allowed) };
        var projection = new CharacterListMessages(_ => new(lookColors, 3, 1, [100], [], []),
            character => character.Id == CharacterId ? model : null);
        DbCharacter[] source = [
            new() { Id = CharacterId + 1, Name = "Ordinary", Breed = 1, Sex = 1, Level = 42 },
            new() { Id = CharacterId, Name = "Original", Breed = 8, Sex = 0, Level = 77,
                LastConnection = "2026-12-13T10:00:00Z" }];
        var snapshot = Assert.IsType<CharacterListWithRemodelingEvent>(projection.SelectionSnapshot(source));
        colors[0] = 0;
        lookColors[0] = 0;
        source[1].Name = "Changed after snapshot";
        Assert.Equal(new[] { CharacterId, CharacterId + 1 }, snapshot.Characters.Select(character => character.Id));
        // The native card builder reads the basic oneof unconditionally, including pending characters.
        Assert.All(snapshot.Characters, character => Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(character.ComplementCase));
        var basic = Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(snapshot.Characters[0].ComplementCase).Value;
        Assert.Equal("Original", basic.Name);
        Assert.Equal(77, basic.Level);
        var appearance = Assert.IsType<CharacterBasicInformationComplementCaseCharacterLook>(basic.ComplementCase).Value;
        Assert.Equal(8, appearance.BreedId);
        Assert.Equal(new[] { 0x01445566 }, appearance.Look.Colors);
        Assert.Equal(Gender.Male, Assert.IsType<CharacterLookComplementCaseBaseInformation>(appearance.ComplementCase).Value.Gender);
        var character = Assert.Single(snapshot.CharactersToRemodel);
        Assert.Equal(CharacterId, character.Id);
        var offered = Assert.IsType<CharacterComplementCaseCharacterRemodelingInformation>(character.ComplementCase).Value;
        Assert.Equal("Remodeled", offered.Name);
        Assert.Equal(new[] { 0x01112233 }, offered.Colors);
        Assert.Equal(new CharacterToRemodelInformation(required, allowed), offered.CharacterToRemodelInformation);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(16, 23)]
    [InlineData(8, 31)]
    public async Task Selection_service_sends_the_native_two_list_event_when_a_change_is_pending(int required, int allowed)
    {
        var frames = new List<byte[]>();
        var session = new GameSession(Codec, bytes => { frames.Add(bytes.ToArray()); return Task.CompletedTask; });
        session.BindAccount(9_130_000_002, 290);
        var projection = new CharacterListMessages(_ => new([], 3, 1, [], [], []),
            character => character.Id == CharacterId ? Model with { CharacterToRemodelInformation = new(required, allowed) } : null);
        var service = new CharacterListService(projection,
            new(_ => throw new Exception("No gifts on list-only delivery"), _ => [], () => [], _ => { }));
        await service.SendAsync(session, [new() { Id = CharacterId, Name = "Original", Breed = 8, Level = 77 },
            new() { Id = CharacterId + 1, Name = "Ordinary", Breed = 1, Level = 42 }], withInitialization: false);
        var frame = Assert.Single(frames);
        var envelope = Codec.ReadEnvelope(frame);
        Assert.Equal("kvq", envelope.Alias);
        Assert.Equal(GameMessageKind.Event, envelope.Kind);
        Assert.Null(envelope.Uid);
        var payload = Assert.IsType<CharacterListWithRemodelingEvent>(Codec.Decode(frame).Content);
        Assert.Equal(2, payload.Characters.Count);
        Assert.All(payload.Characters, character => Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(character.ComplementCase));
        Assert.Equal(CharacterId, Assert.Single(payload.CharactersToRemodel).Id);
    }

    [Fact]
    public void Selection_without_pending_changes_keeps_the_ordinary_list_event()
    {
        var projection = new CharacterListMessages(_ => new([], 3, 1, [], [], []), _ => null);
        var snapshot = Assert.IsType<CharacterListEvent>(projection.SelectionSnapshot(
            [new() { Id = CharacterId, Name = "Original", Breed = 8, Level = 77 }]));
        Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(Assert.Single(snapshot.Characters).ComplementCase);
        Assert.Equal("kvi", Codec.ReadEnvelope(Codec.Encode(new(snapshot))).Alias);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Only_authenticated_selection_phase_can_apply(bool authenticated, bool inWorld)
    {
        var session = new GameSession(Codec, _ => throw new Exception("No frame expected"));
        if (authenticated) session.BindAccount(9_130_000_002, 290);
        if (inWorld) { session.State.CharacterId = CharacterId; session.EnterWorld(); }
        var backend = new Backend();
        var result = await new GameEntryService(session, backend).HandleAsync(new(Request(), -42));
        Assert.Equal(GameEntryResult.Close, result);
        Assert.Empty(backend.Calls);
    }

    [Theory]
    [InlineData(9_130_000_099, true, false)]
    [InlineData(0, false, true)]
    public async Task Invalid_identity_or_unearned_change_never_selects(long nestedId, bool allowed, bool callsApply)
    {
        var frames = new List<GamePayload>();
        var session = new GameSession(Codec, bytes => { frames.Add(Codec.Decode(bytes).Content); return Task.CompletedTask; });
        session.BindAccount(9_130_000_002, 290);
        var backend = new Backend { Allow = allowed };
        var result = await new GameEntryService(session, backend).HandleAsync(new(Request(nestedId), 0));
        Assert.Equal(GameEntryResult.Handled, result);
        Assert.Equal(callsApply ? new[] { "apply" } : Array.Empty<string>(), backend.Calls);
        Assert.IsType<CharacterSelectionEventCaseError>(Assert.Single(frames));
        Assert.False(session.HasCharacter);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(CharacterId)]
    public async Task Successful_remodel_commits_before_selection_and_world_entry(long nestedId)
    {
        var session = new GameSession(Codec, _ => Task.CompletedTask);
        session.BindAccount(9_130_000_002, 290);
        var backend = new Backend { Allow = true };
        Assert.Equal(GameEntryResult.Handled,
            await GameNodeProxy.DispatchTypedAsync(session, new(Request(nestedId), -42),
                new GameEntryService(session, backend)));
        Assert.Equal(new[] { "apply", "select", "abandon" }, backend.Calls);
        Assert.Equal(CharacterId, session.CharacterId);
        Assert.True(session.IsInWorld);
    }

    private static CharacterSelectionWithRemodelRequest Request(long nestedId = 0)
        => new(new(nestedId, new CharacterComplementCaseCharacterRemodelingInformation(Model)), CharacterId);

    private sealed class Backend : IGameEntryBackend
    {
        public bool Allow { get; init; }
        public List<string> Calls { get; } = [];
        public bool RemodelCharacter(GameSession session, long id, CharacterRemodelingInformation model)
        { Assert.Equal(CharacterId, id); Assert.Equal(Model, model); Calls.Add("apply"); return Allow; }
        public bool SelectCharacter(GameSession session, long id)
        { Calls.Add("select"); session.State.CharacterId = id; return true; }
        public Task AbandonFightAsync(long id) { Calls.Add("abandon"); return Task.CompletedTask; }
        public DbCharacter? FindCharacter(long id) => new() { Id = id, AccountId = 9_130_000_002, ServerId = 290, Name = "Remodeled" };
        public void LoadCharacterState(GameSession session, DbCharacter character) { }
        public bool BindTicket(GameSession session, IdentificationRequest request) => false;
        public Task CloseOtherSessionsAsync(GameSession session) => Task.CompletedTask;
        public IReadOnlyList<DbCharacter> GetCharacters(GameSession session) => [];
        public bool CanResumeFight(long id) => false;
        public bool ResumeFight(GameSession session, long id) => false;
        public Task SendWelcomeAsync(GameSession session, IReadOnlyList<DbCharacter> characters, bool withList) => Task.CompletedTask;
        public Task SendCharacterListAsync(GameSession session, IReadOnlyList<DbCharacter> characters, bool withInitialization) => Task.CompletedTask;
        public Task AnnounceMapPresenceAsync(GameSession session, DbCharacter character) => Task.CompletedTask;
        public Task SendInitialStateAsync(GameSession session, DbCharacter character) => Task.CompletedTask;
        public Task RestoreGuildRaidAsync(GameSession session) => Task.CompletedTask;
        public Task NotifyGuildConnectionAsync(long id) => Task.CompletedTask;
        public Task NotifyFriendsAsync(long id) => Task.CompletedTask;
        public Task RestoreRemodelAsync(GameSession session, DbCharacter character) => Task.CompletedTask;
        public Task SendMapInitializationAsync(GameSession session, DbCharacter character) => Task.CompletedTask;
        public Task<bool> TrySendFightMapAsync(GameSession session, GameRequest request) => Task.FromResult(false);
        public Task SendMapInformationAsync(GameSession session, DbCharacter character) => Task.CompletedTask;
        public Task TickAlterationsAsync(GameSession session) => Task.CompletedTask;
        public Task SendReturnToSelectionAsync(GameSession session) => Task.CompletedTask;
        public void PrepareReturnToSelection(GameSession session) { }
        public Task RemoveFromMapAsync(GameSession session) => Task.CompletedTask;
        public string WelcomeMessage => "";
    }
}
