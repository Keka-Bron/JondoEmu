using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>The bars' «vaciar» (iuz): every slot emptied with its ivr, and an emptied spell bar stays empty.</summary>
    public sealed class ShortcutBarClearTests
    {
        [Fact]
        public async Task Both_bars_are_emptied_slot_by_slot()
        {
            const long character = 8_900_100_101;
            ItemShortcuts.Forget(character);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(8_900_000_101, character, 990_100_101, "Vaciar-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    // The item bar: two slots, emptied with ivr { 2 slot } each.
                    ItemShortcuts.Put(character, new(3, new ShortcutCaseShortcutObjectItem(new(289, 1))));
                    ItemShortcuts.Put(character, new(7, new ShortcutCaseShortcutObjectItem(new(289, 2))));
                    SpellChoices.PutInBar(1, 12736);
                    SpellChoices.PutInBar(4, 12738);
                    await ItemBarHandler.ClearAsync(pipe.Session, new(ShortcutBar.General));
                    Assert.Equal(new ShortcutBarRemovedEvent(ShortcutBar.General, 3), await pipe.NextEvent<ShortcutBarRemovedEvent>());
                    Assert.Equal(new ShortcutBarRemovedEvent(ShortcutBar.General, 7), await pipe.NextEvent<ShortcutBarRemovedEvent>());
                    Assert.Empty(ItemShortcuts.Of(character));

                    // The spell bar: ivr { 1 1, 2 slot }, and nothing left saved.
                    Assert.Equal(12736, SpellChoices.SpellInSlot(1));
                    await ItemBarHandler.ClearAsync(pipe.Session, new(ShortcutBar.Spell));
                    Assert.Equal(new ShortcutBarRemovedEvent(ShortcutBar.Spell, 1), await pipe.NextEvent<ShortcutBarRemovedEvent>());
                    Assert.Equal(new ShortcutBarRemovedEvent(ShortcutBar.Spell, 4), await pipe.NextEvent<ShortcutBarRemovedEvent>());
                    Assert.Empty(SpellChoices.Bar);
                }
            }
            finally
            {
                ItemShortcuts.Forget(character);
            }
        }

        [Fact]
        public void An_emptied_bar_is_not_filled_again_and_a_new_one_is()
        {
            var known = new[] { new SpellTable.KnownSpell(12736, 12736, 1), new SpellTable.KnownSpell(12738, 12738, 1) };
            var empty = new System.Collections.Generic.Dictionary<int, int>();

            // Never written: every known spell, and the fist.
            Assert.Equal(3, FightSpellLayout.Build(known, empty).Bar.Count);
            // Emptied by the player: nothing, not even the fist, which is saved and taken off like a spell.
            var emptied = FightSpellLayout.Build(known, empty, seed: false);
            Assert.Empty(emptied.Bar);
        }
    }
}
