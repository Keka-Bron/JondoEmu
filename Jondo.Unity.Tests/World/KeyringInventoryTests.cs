using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class KeyringInventoryTests
{
    private static Equipment.ItemEffect Key(int id) => new(814, id, 0, 0);

    [Fact]
    public void Unlimited_projection_adds_dark_court_once_without_changing_the_saved_ring()
    {
        var throne = new DungeonManager.Dungeon { Id = 83, OnKeyring = false };
        throne.Required.Add((15475, 1));
        var stored = new[] { Key(9248), new Equipment.ItemEffect(123, 7, 0, 0) };
        var projected = InventoryMessages.UnlimitedKeys(stored, [throne, throne]).ToArray();
        Assert.Equal(3, projected.Length);
        Assert.Equal(15475, projected.Last().Value);
        Assert.Equal(814, projected.Last().Effect);
        Assert.Equal(stored, projected.Take(2));
        Assert.DoesNotContain(stored, e => e.Value == 15475);
    }

    [Fact]
    public void Inner_room_does_not_consume_the_outer_doors_key_or_unrelated_effects()
    {
        var outer = new DungeonManager.Dungeon { Id = 11, OnKeyring = true };
        outer.Required.Add((9248, 1));
        var inner = new DungeonManager.Dungeon { Id = 49, OnKeyring = true };
        inner.Required.AddRange([(9254, 1), (9248, 1)]);
        var excluded = new DungeonManager.Dungeon { Id = 77 };
        excluded.Required.Add((1234, 1));
        var catalogue = new[] { outer, inner, excluded }.ToDictionary(d => d.Id);
        var other = new Equipment.ItemEffect(123, 9254, 0, 0);
        Equipment.ItemEffect[] stored = [Key(9254), Key(9248), other, Key(1234)];

        var visible = InventoryMessages.AvailableKeys(stored, new HashSet<int> { 49, 77, 999 }, catalogue);
        Assert.Equal(new[] { Key(9248), other, Key(1234) }, visible);
        Assert.Equal(new[] { Key(9254), other, Key(1234) },
            InventoryMessages.AvailableKeys(stored, new HashSet<int> { 11 }, catalogue));
        Assert.Equal(4, stored.Length);
    }

    [Fact]
    public void A_spent_entry_changes_only_this_characters_tooltip_and_returns_on_reset_or_restore()
    {
        const long character = 9_702_061_117;
        const int royal = 54;
        var now = DateTime.Now;
        if (!DungeonManager.IsLoaded) DungeonManager.Initialize();
        var state = new SessionState { CharacterId = character };
        var ring = new Equipment.Item { Uid = 97, Template = 10207, Position = Equipment.Bag };
        ring.Effects.AddRange([Key(11174), Key(11175)]);
        state.EquipmentItems.Add(ring.Uid, ring);
        int[] Shown() => InventoryMessages.FromCatalogue.Snapshot(state).Objects.Single().Item.Effects
            .Select(effect => Assert.IsType<ObjectEffectCaseValueInt>(effect.EffectCase).Value).ToArray();

        try
        {
            DungeonKeyring.SpendFreeEntry(character, royal, now);
            Assert.Equal(new[] { 11175 }, Shown());
            Assert.Equal(DungeonKeyring.NextReset(now), state.KeyringRefreshAt);
            Assert.Equal(2, ring.Effects.Count);
            Assert.Empty(DungeonKeyring.SpentDungeons(character, DungeonKeyring.NextReset(now)));
            state.CharacterId++;
            Assert.Equal(new[] { 11174, 11175 }, Shown());
            state.CharacterId--;
            DungeonKeyring.RestoreFreeEntry(character, royal);
            Assert.Equal(new[] { 11174, 11175 }, Shown());
            Assert.Null(state.KeyringRefreshAt);
        }
        finally { DungeonKeyring.RestoreFreeEntry(character, royal); }
    }
}
