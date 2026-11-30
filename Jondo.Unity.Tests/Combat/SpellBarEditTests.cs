using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public class SpellBarEditTests
{
    [Fact]
    public async Task Weapon_moves_to_empty_slot_until_explicitly_cleared()
    {
        await using var pipe = await ClientPipe.OpenAsync(8900000511, 8900100511, 1);
        using var context = SessionContext.Push(pipe.Session);
        var weapon = new Shortcut(0, new ShortcutCaseShortcutSpell(new(0)));
        await ItemBarHandler.SetAsync(pipe.Session, new(weapon, ShortcutBar.Spell));
        Assert.Equal(weapon, (await pipe.NextEvent<ShortcutBarRefreshEvent>()).Shortcut);
        await ItemBarHandler.SwapAsync(pipe.Session, new(0, 7, ShortcutBar.Spell));
        Assert.Equal(new ShortcutBarRemovedEvent(ShortcutBar.Spell, 0), await pipe.NextEvent<ShortcutBarRemovedEvent>());
        Assert.Equal(weapon with { SlotId = 7 }, (await pipe.NextEvent<ShortcutBarRefreshEvent>()).Shortcut);
        Assert.Equal(0, SpellChoices.SpellInSlot(7));
        await ItemBarHandler.SetAsync(pipe.Session, new(new(7, new ShortcutCaseNone()), ShortcutBar.Spell));
        Assert.Equal(new ShortcutBarRemovedEvent(ShortcutBar.Spell, 7), await pipe.NextEvent<ShortcutBarRemovedEvent>());
        Assert.Empty(SpellChoices.Bar);
    }

    [Fact]
    public async Task Both_slots_are_replaced_before_variant_activation()
    {
        await using var pipe = await ClientPipe.OpenAsync(8900000512, 8900100512, 1);
        using var context = SessionContext.Push(pipe.Session);
        pipe.Session.State.CharacterLevel = 200;
        var pair = SpellTable.PairsOf(1)[0];
        SpellChoices.PutInBar(5, pair.Base);
        SpellChoices.PutInBar(2, pair.Base);
        await SpellHandler.HandleVariantAsync(pipe.Session, new(pair.Variant));
        foreach (int slot in new[] { 2, 5 })
        {
            Assert.Equal(new ShortcutBarReplacedEvent(new(slot, new ShortcutCaseShortcutSpell(new(pair.Variant))), ShortcutBar.Spell),
                await pipe.NextEvent<ShortcutBarReplacedEvent>());
            Assert.Equal(pair.Variant, SpellChoices.SpellInSlot(slot));
        }
        Assert.Equal(new SpellVariantActivationEvent(pair.Variant, true), await pipe.NextEvent<SpellVariantActivationEvent>());
    }
}
