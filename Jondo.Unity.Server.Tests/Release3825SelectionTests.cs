#if JONDO_PROTOCOL_3_8_2_5
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class Release3825SelectionTests
{
    [Fact]
    public async Task Selection_bootstrap_keeps_characters_with_their_own_account_and_server()
    {
        var codec = new GameCodec();
        var firstPackets = new List<byte[]>();
        var secondPackets = new List<byte[]>();
        var first = new GameSession(codec, packet => { firstPackets.Add(packet); return Task.CompletedTask; });
        var second = new GameSession(codec, packet => { secondPackets.Add(packet); return Task.CompletedTask; });
        first.BindAccount(9_900_001, 290, "fr");
        second.BindAccount(9_900_002, 290, "en");
        var characters = new DbCharacter[]
        {
            new() { Id = 4_000_000_001, AccountId = first.AccountId, ServerId = 290, Name = "First", Breed = 21, Sex = 1, Level = 200 },
            new() { Id = 4_000_000_002, AccountId = second.AccountId, ServerId = 290, Name = "Second", Breed = 1, Sex = 0, Level = 42 },
            new() { Id = 4_000_000_003, AccountId = first.AccountId, ServerId = 291, Name = "OtherServer", Breed = 2, Sex = 0, Level = 10 },
        };
        var messages = new CharacterListMessages(_ => new EntityLook([0x01000001], 0, 1, [100], [42], []));
        using var ambient = SessionContext.Push(second);

        await SelectionBootstrapMessages.SendAsync(first, characters, withList: true, messages);
        await SelectionBootstrapMessages.SendAsync(second, characters, withList: true, messages);

        Assert.Same(second, SessionContext.Actual);
        Assert.Equal(new[] { "ksr", "kyd", "ktd" }, firstPackets.Select(p => codec.ReadEnvelope(p).Alias));
        Assert.Equal(new[] { "ksr", "kyd", "ktd" }, secondPackets.Select(p => codec.ReadEnvelope(p).Alias));
        Assert.All(firstPackets.Concat(secondPackets), packet =>
        {
            var envelope = codec.ReadEnvelope(packet);
            Assert.Equal(GameMessageKind.Event, envelope.Kind);
            Assert.Null(envelope.Uid);
        });
        var firstList = Assert.IsType<CharacterSelectionListEvent>(codec.Decode(firstPackets[1]).Content);
        var secondList = Assert.IsType<CharacterSelectionListEvent>(codec.Decode(secondPackets[1]).Content);
        Assert.Equal(characters[0].Id, Assert.Single(firstList.Characters).Id);
        Assert.Equal(characters[1].Id, Assert.Single(secondList.Characters).Id);
        var basic = Assert.IsType<SelectionCharacterCaseBasic>(firstList.Characters[0].Content).Value;
        Assert.Equal("First", basic.Name);
        Assert.Equal(200, basic.Level);
        var appearance = Assert.IsType<SelectionBasicCaseAppearance>(basic.Content).Value;
        Assert.Equal(21, appearance.BreedId);
        Assert.Equal(Gender.Female, Assert.IsType<SelectionAppearanceCaseIdentity>(appearance.Content).Value.Gender);
        Assert.Equal(new[] { 42 }, appearance.Look.Skins);
        Assert.False(first.HasCharacter);
        Assert.False(first.IsInWorld);
    }

    [Fact]
    public async Task An_account_without_characters_gets_a_real_empty_list()
    {
        var codec = new GameCodec();
        var packets = new List<byte[]>();
        var session = new GameSession(codec, packet => { packets.Add(packet); return Task.CompletedTask; });
        session.BindAccount(9_900_003, 290);
        var messages = new CharacterListMessages(_ => throw new InvalidOperationException("No look should be read"));
        await SelectionBootstrapMessages.SendAsync(session, [], withList: true, messages);
        Assert.Empty(Assert.IsType<CharacterSelectionListEvent>(codec.Decode(packets[1]).Content).Characters);
        Assert.Equal("kyd", codec.ReadEnvelope(packets[1]).Alias);
    }

    [Fact]
    public void The_startup_guard_checks_the_release_envelope_and_identification()
        => ConnectionProtocolSelfTest.Run();
}
#endif
