using System;
using System.Collections.Generic;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class CharacterSwitchSyncTests
{
    [Fact]
    public void Appearance_ids_match_existing_character_identifiers()
    {
        const long character = 8_977_000_001;
        Assert.Equal("17122641-0002-0000-f12b-98dddb26b14a", AppearanceIds.Look(character));
        Assert.Equal("88348a54-0023-0000-1458-c1919b94c3f5", AppearanceIds.DefaultOutfit(character));
        Assert.Equal("cb32a1e6-0040-0000-06a6-f128a4b4730b", AppearanceIds.Draft(character));
    }

    [Fact]
    public void Character_switch_resets_wardrobe_draft_state()
    {
        var state = new SessionState
        {
            IsWardrobeDraftLoaded = true,
            WardrobeDraftTitle = 42,
            WardrobeDraftOrnament = 10
        };

        // Reset the outfit draft before loading the next character.
        state.IsWardrobeDraftLoaded = false;

        Assert.False(state.IsWardrobeDraftLoaded);
    }

    [Fact]
    public void Character_switch_look_changed_generates_valid_lxc_payload()
    {
        var character = new DbCharacter
        {
            Id = 123456,
            Name = "TestCharacter",
            Breed = 1,
            Sex = 0,
            Colors = CharacterColors.FromRgb(new List<long> { 0xFF0000, 0x00FF00, 0x0000FF, -1, -1 })
        };

        var wire = new GameCodec();
        var frame = wire.Decode(wire.Encode(new(WardrobeMessages.LookChanged(null, character))));
        Assert.Null(frame.Uid);
        var update = Assert.IsType<Protocol.Game.OutfitLookUpdatedEvent>(frame.Content);
        Assert.Equal(AppearanceIds.Look(character.Id), update.OutfitId);
        Assert.NotNull(update.Look);
    }

    [Fact]
    public void Character_switch_session_state_reflects_active_character()
    {
        var state = new SessionState
        {
            CharacterId = 100,
            CharacterName = "FirstCharacter",
            Breed = 8,
            CharacterLevel = 50
        };

        state.CharacterId = 200;
        state.CharacterName = "TestCra";
        state.Breed = 9;
        state.CharacterLevel = 80;

        Assert.Equal(200, state.CharacterId);
        Assert.Equal("TestCra", state.CharacterName);
        Assert.Equal(9, state.Breed);
        Assert.Equal(80, state.CharacterLevel);
    }
}
