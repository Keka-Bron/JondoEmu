using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("forgemagic")]
public sealed class PresetTests
{
    private const long Account = 8_900_000_041;

    [Fact]
    public async Task A_build_is_made_edited_saved_put_on_and_deleted()
    {
        long character = DatabaseManager.CreateCharacter(Account, 1, "Conjunto-Uno", 8, 0, 1,
            [-1, -1, -1, -1, -1], 191105026, 200, 0, 0, []);
        Assert.True(character > 0);
        CharacterPresets.Forget(character);
        try
        {
            var actions = new PresetActions();
            await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_041, "Conjunto-Uno", actions);
            using var context = SessionContext.Push(pipe.Session);
            var state = pipe.Session.State;
            state.CharacterLevel = 200;
            state.Breed = 8;
            state.ScrolledStrength = 100;
            const int template = 70; // Amulet: position zero.
            long amulet = DatabaseManager.NextItemUid();
            const string effects = "[[118,30,0,0]]";
            Assert.True(DatabaseManager.InsertCharacterItem(amulet, character, template, 1, Equipment.Bag, effects));
            Equipment.Add(amulet, template, 1, Equipment.Bag, effects);

            var own = (await actions.Ask<CharacterPresetCurrentStateResponse>(pipe, new CharacterPresetCurrentStateRequest())).Preset!;
            Assert.Equal(CharacterPresets.PlayerStateName, own.Name);
            Assert.Equal(Outfits.EquippedOf(character), own.OutfitUuid);
            Assert.Equal(100, own.CharacteristicsInfo!.CharacteristicDetailsById[Stat.Strength].FromInitialBonus);
            Assert.Contains(0, own.CharacteristicsInfo.CharacteristicDetailsById.Keys);

            var made = await actions.Ask<CharacterPresetCreateResponse>(pipe,
                new CharacterPresetCreateRequest(new(new PresetOriginCaseEmpty(new())), 4, "Conjunto (1)"), -1);
            var info = Assert.IsType<CharacterPresetCreateResultSuccess>(made.ResultCase).Value.PresetInfo!;
            string uuid = info.Uuid;
            Assert.Equal(("Conjunto (1)", 4), (info.Name, info.SymbolId));
            Assert.Empty(info.EquipmentByPosition);

            await actions.Ask<PresetRenameResponse>(pipe, new PresetRenameRequest(uuid, "Fuerza"), 40);
            Assert.True((await actions.Ask<PresetSymbolUpdateResponse>(pipe, new PresetSymbolUpdateRequest(uuid, 7), 41)).IsSuccess);
            Assert.Equal("Conjunto (1)", CharacterPresets.Find(character, uuid)!.Name);

            Task<PresetEquipmentUpdateResponse> Place(int item) => actions.Ask<PresetEquipmentUpdateResponse>(pipe,
                new PresetEquipmentUpdateRequest(uuid, new PresetEquipmentActionSetItem(new(0, item))));
            var placed = await Place(checked((int)amulet));
            Assert.True(placed.IsSuccess);
            var columns = placed.EquipmentRefresh!.CharacteristicsInfo!.CharacteristicDetailsById;
            Assert.Equal(30, columns[Stat.Strength].FromEquipment);
            Assert.Equal(5 * 130, columns[Stat.Pods].FromBonus);
            Assert.Equal(ConnectionProtocol.PodsBeforeStrength(state), columns[Stat.Pods].FromBase);
            Assert.True((await Place(0)).IsSuccess);
            Assert.Empty(CharacterPresets.ForEdit(character, uuid)!.Items);
            Assert.True((await Place(checked((int)amulet))).IsSuccess);

            var valid = await actions.Ask<PresetStatUpdateResponse>(pipe, new PresetStatUpdateRequest(uuid,
                new Dictionary<int, int> { [Stat.Strength] = 50 }));
            Assert.True(valid.IsSuccess);
            Assert.Equal(50, valid.CharacteristicsInfo!.CharacteristicDetailsById[Stat.Strength].FromAllocated);
            var spells = new SpellPreset(new Dictionary<int, SpellPositions> { [0] = new([]) });
            Assert.True((await actions.Ask<PresetSpellUpdateResponse>(pipe, new PresetSpellUpdateRequest(spells, uuid))).IsSuccess);
            Assert.True((await actions.Ask<PresetSaveResponse>(pipe, new PresetSaveRequest(uuid), 42)).IsSuccess);
            var saved = CharacterPresets.Find(character, uuid)!;
            Assert.Equal(("Fuerza", 7, amulet, 50), (saved.Name, saved.Icon, saved.Items[0], saved.Points[Stat.Strength]));
            Assert.Empty(saved.Spells[0]);

            foreach (int wisdom in new[] { -1, 5000, 1_431_655_766, int.MaxValue })
            {
                var refused = await actions.Ask<PresetStatUpdateResponse>(pipe, new PresetStatUpdateRequest(uuid,
                    new Dictionary<int, int> { [Stat.Strength] = 60, [Stat.Wisdom] = wisdom }), 71);
                Assert.False(refused.IsSuccess);
                Assert.Equal(50, refused.CharacteristicsInfo!.CharacteristicDetailsById[Stat.Strength].FromAllocated);
                Assert.Equal(50, Assert.Single(CharacterPresets.ForEdit(character, uuid)!.Points).Value);
                Assert.Equal(50, Assert.Single(CharacterPresets.Find(character, uuid)!.Points).Value);
            }
            await actions.Ask<PresetRenameResponse>(pipe, new PresetRenameRequest(uuid, "Descartado"));
            var reset = await actions.Ask<CharacterPresetSetResponse>(pipe, new CharacterPresetResetRequest(uuid));
#if JONDO_PROTOCOL_DECEMBER
            Assert.True(reset.IsSuccess);
            Assert.Null(reset.PresetInfo);
#else
            Assert.Equal("Fuerza", reset.PresetInfo!.Name);
#endif
            Assert.False(CharacterPresets.HasDraft(character, uuid));

            var frames = await actions.Send(pipe, new PresetUseRequest(uuid), -7);
            Assert.IsType<CharacterCharacteristicsEvent>(frames[0].Content);
            Assert.Contains(frames, f => f.Content is ObjectMovementEvent { Position: 0 } m && m.ObjectUid == amulet);
            Assert.IsType<CharacterCharacteristicsEvent>(frames[^2].Content);
            PresetActions.AssertEquipped(frames[^1], -7);
            var sheets = frames.Select(f => f.Content).OfType<CharacterCharacteristicsEvent>().ToArray();
            Assert.Equal(2, sheets.Length);
            Assert.All(sheets, sheet => Assert.Equal(945, Assert.IsType<CharacterCharacteristicCaseDetailed>(
                sheet.Stats.Characteristics.Single(value => value.CharacteristicId == Stat.RemainingPoints).CharacteristicCase).Value.Base));
            Assert.Equal(0, Equipment.ByUid(amulet)!.Position);
            Assert.Equal(50, state.StatStrength);

            var updated = await actions.Ask<CharacterPresetInfoResponse>(pipe, new CharacterPresetInfoRequest(uuid));
            Assert.Equal(checked((int)amulet), updated.Info!.EquipmentByPosition[0].Uid);
            Assert.True((await actions.Ask<PresetDeleteResponse>(pipe, new PresetDeleteRequest(uuid))).IsSuccess);
            Assert.Empty(CharacterPresets.Of(character));
        }
        finally
        {
            CharacterPresets.Forget(character);
            DatabaseManager.DeleteCharacter(character, Account);
        }
    }

    [Fact]
    public async Task Create_uses_the_selected_origin_and_requires_a_character_in_world()
    {
        long character = DatabaseManager.CreateCharacter(Account, 1, "Conjunto-Origen", 8, 0, 1,
            [-1, -1, -1, -1, -1], 191105026, 200, 0, 0, []);
        Assert.True(character > 0);
        try
        {
            var actions = new PresetActions();
            await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_043, "Conjunto-Origen", actions, enterWorld: false);
            var playerCopy = new CharacterPresetCreateRequest(new(new PresetOriginCasePlayer(new())), 8, "Player copy");
            Assert.Empty(await actions.Send(pipe, playerCopy, 1));
            Assert.Empty(CharacterPresets.Of(character));

            pipe.Session.State.CharacterLevel = 200;
            pipe.Session.State.StatStrength = 12;
            pipe.Session.EnterWorld();
            var made = await actions.Ask<CharacterPresetCreateResponse>(pipe, playerCopy, 2);
            var original = Assert.IsType<CharacterPresetCreateResultSuccess>(made.ResultCase).Value.PresetInfo!;
            pipe.Session.State.StatStrength = 0;
            var clone = await actions.Ask<CharacterPresetCreateResponse>(pipe,
                new CharacterPresetCreateRequest(new(new PresetOriginCaseClone(new(original.Uuid))), 3, "Clone"), 3);
            var copy = Assert.IsType<CharacterPresetCreateResultSuccess>(clone.ResultCase).Value.PresetInfo!;
            Assert.NotEqual(original.Uuid, copy.Uuid);
            Assert.Equal(12, copy.CharacteristicsInfo!.CharacteristicDetailsById[Stat.Strength].FromAllocated);
            Assert.Equal(("Clone", 3), (copy.Name, copy.SymbolId));
            Assert.Empty(await actions.Send(pipe, new CharacterPresetCreateRequest(new(new PresetOriginCaseClone(new("missing"))), 0, ""), 4));
            Assert.Equal(2, CharacterPresets.Of(character).Count);
        }
        finally
        {
            CharacterPresets.Forget(character);
            DatabaseManager.DeleteCharacter(character, Account);
        }
    }

    [Fact]
    public async Task Equipping_a_persisted_overflowing_distribution_keeps_the_characters_allocation()
    {
        long character = DatabaseManager.CreateCharacter(Account, 1, "Conjunto-Invalido", 8, 0, 1,
            [-1, -1, -1, -1, -1], 191105026, 200, 0, 0, []);
        Assert.True(character > 0);
        try
        {
            var preset = CharacterPresets.Create(character, new() { Name = "Old invalid", Points = new() { [Stat.Wisdom] = 1_431_655_766 } })!;
            var actions = new PresetActions();
            await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_045, "Conjunto-Invalido", actions);
            var state = pipe.Session.State;
            state.CharacterLevel = 200;
            state.StatStrength = 41;
            state.StatWisdom = 17;
            state.CharacterRemainingPoints = 903;
            var frames = await actions.Send(pipe, new PresetUseRequest(preset.Uuid), 72);
            Assert.Collection(frames, f => Assert.IsType<CharacterCharacteristicsEvent>(f.Content),
                f => Assert.IsType<ShortcutBarContentEvent>(f.Content), f => Assert.IsType<CharacterCharacteristicsEvent>(f.Content),
                f => PresetActions.AssertEquipped(f, 72));
            Assert.Equal((41, 17, 903), (state.StatStrength, state.StatWisdom, state.CharacterRemainingPoints));
        }
        finally
        {
            CharacterPresets.Forget(character);
            DatabaseManager.DeleteCharacter(character, Account);
        }
    }

    [Fact]
    public async Task The_item_bar_keeps_a_build_until_it_is_taken_off()
    {
        const long character = 8_900_100_041;
        ItemShortcuts.Forget(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_042, "Barra-Uno");
            using var actor = SessionContext.Push(pipe.Session);
            var shortcut = new Shortcut(18, new ShortcutCaseShortcutPreset(new("00000000-0000-4000-8000-000000000009")));
            await ItemBarHandler.SetAsync(pipe.Session, new(shortcut, ShortcutBar.General));
            Assert.Equal(new ShortcutBarRefreshEvent(shortcut, ShortcutBar.General), await pipe.NextEvent<ShortcutBarRefreshEvent>());
            Assert.Equal(new[] { 18 }, ItemShortcuts.Of(character).Keys);
            await ItemBarHandler.SwapAsync(pipe.Session, new(18, 3, ShortcutBar.General));
            Assert.Equal(new ShortcutBarRemovedEvent(ShortcutBar.General, 18), await pipe.NextEvent<ShortcutBarRemovedEvent>());
            Assert.Equal(shortcut with { SlotId = 3 }, (await pipe.NextEvent<ShortcutBarRefreshEvent>()).Shortcut);
            Assert.Equal(new[] { 3 }, ItemShortcuts.Of(character).Keys);
            var bar = ShortcutBarMessages.Live.GeneralBar(pipe.Session);
            Assert.Equal(ShortcutBar.General, bar.BarType);
            Assert.Equal(shortcut with { SlotId = 3 }, Assert.Single(bar.Shortcuts));
            await ItemBarHandler.RemoveAsync(pipe.Session, new(ShortcutBar.General, 3));
            Assert.Equal(new ShortcutBarRemovedEvent(ShortcutBar.General, 3), await pipe.NextEvent<ShortcutBarRemovedEvent>());
            Assert.Empty(ItemShortcuts.Of(character));
        }
        finally { ItemShortcuts.Forget(character); }
    }
}
