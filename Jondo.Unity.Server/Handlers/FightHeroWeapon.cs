using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers;

/// <summary>
/// The weapon a hero of the Heroes mod holds, as its master's client sees it on the hero's turn.
/// </summary>
/// <remarks>
/// The client has one weapon, the one in its own inventory's weapon slot: putting an item in
/// slot 1 (EquipmentView.AddItem) hands it to the played character's current weapon, and the
/// action bar draws and checks the weapon cell's range with it (UIActionBar.OnWeaponUpdate).
/// The bar the server sends for a hero carries an empty weapon cell, so on a hero's turn the
/// range drawn and checked was the master's: a hero with a bow (2 to 7) behind a master with a
/// dagger (1) could not use the bow at all, though the server hit with the hero's own weapon.
/// So on a hero's turn the master's client gets the hero's weapon in its slot -- the master's
/// own moved to the bag, the hero's added in slot 1 -- and back on the master's turn and at the
/// fight's end. Only what that client shows changes; the base keeps every item where it is.
/// </remarks>
public static partial class FightHandler
{
    /// <summary>
    /// What a master's client shows in its weapon slot while a hero plays: the hero, the hero's
    /// weapon added there (0 if it fights bare-handed) and the master's own, moved to the bag
    /// (0 if he had none).
    /// </summary>
    internal sealed record HeroWeaponShown(long Hero, long HeroWeapon, long MasterWeapon);

    /// <summary>
    /// Per connection: a client that reconnects gets its inventory from the base again, so it
    /// starts with nothing swapped. The master is kept to tell another character of the same
    /// connection, whose inventory was read again too.
    /// </summary>
    private static readonly ConditionalWeakTable<GameSession, StrongBox<(long Master, HeroWeaponShown Shown)>> _heroWeaponShown = new();

    /// <summary>The item in a character's weapon slot, out of the base; null if bare-handed.</summary>
    internal static Func<long, Equipment.Item?> WeaponWornBy = id =>
        Equipment.WornItemsOf(id).FirstOrDefault(item => item.Position == 1);

    private static bool UsesCharacterEquipment(Fighter fighter)
        => fighter.Id > 0 && !fighter.IsMonster && !fighter.EsInvocado && !fighter.EsIlusion
            && !fighter.IsBot && !fighter.IsCompanion && fighter.IncarnatedMonster == 0;

    // The controller receives the packets. Only the fighter's own session can supply equipment.
    private static GameSession? EquipmentOwner(GameSession controller, Fighter fighter)
    {
        if (!UsesCharacterEquipment(fighter)) return null;
        var owner = _controlledCharacters.TryGetValue(fighter, out var hero) ? hero.Session : controller;
        return owner.CharacterId == fighter.Id ? owner : null;
    }

    private static Equipment.Item? WeaponInHand(GameSession controller, Fighter fighter)
    {
        var owner = EquipmentOwner(controller, fighter);
        // A played character without a loaded inventory can still have a persisted hand.
        if (owner == null) return fighter.IsPlayedAlly && UsesCharacterEquipment(fighter) ? WeaponWornBy(fighter.Id) : null;
        if (Equipment.InSlot(owner, 1) is { } live) return live;
        var inventory = owner.State.GetInventoryCopy();
        if (fighter.IsPlayedAlly && inventory.Count == 0 && owner.State.EquipmentItems.Count == 0) return WeaponWornBy(fighter.Id);
        var cached = inventory.FirstOrDefault(item => item.Position == 1);
        if (cached == null) return null;
        // A live move to the bag takes precedence over the login snapshot.
        if (Equipment.ByUid(owner, cached.Uid) != null) return null;
        var weapon = new Equipment.Item { Uid = cached.Uid, Template = cached.ItemId, Position = 1 };
        weapon.Effects.AddRange(Equipment.ParseEffects(cached.RawEffects));
        return weapon;
    }

    internal readonly record struct WeaponHit(int Template, SpellCombatData? Data);

    internal static WeaponHit WeaponFor(GameSession controller, Fighter fighter)
        => WeaponInHand(controller, fighter) is { } item
            ? new(item.Template, DatabaseManager.WeaponFromEffects(item.Template, item.Effects)) : default;

    /// <summary>
    /// The messages that take a client from what it shows (<paramref name="shown"/>; null, its
    /// own weapon) to the weapon of <paramref name="hero"/> (null, the master's own again), and
    /// what it shows after them.
    /// </summary>
    internal static (List<Game.GameEvent> Messages, HeroWeaponShown? Now) HeroWeaponSwap(
        HeroWeaponShown? shown, long masterWeapon, long hero, Equipment.Item? heroWeapon,
        Func<Equipment.Item, Game.ObjectItemInventory> asMessage)
    {
        var messages = new List<Game.GameEvent>();
        if (hero == 0)
        {
            if (shown == null) return (messages, null);
            if (shown.HeroWeapon != 0) messages.Add(new Game.ObjectDeletedEvent(checked((int)shown.HeroWeapon)));
            if (shown.MasterWeapon != 0) messages.Add(new Game.ObjectMovementEvent(checked((int)shown.MasterWeapon), 1));
            return (messages, null);
        }
        if (shown?.Hero == hero) return (messages, shown);

        long moved = shown?.MasterWeapon ?? masterWeapon;
        if (shown == null && moved != 0)
            messages.Add(new Game.ObjectMovementEvent(checked((int)moved), Equipment.Bag));
        if (shown != null && shown.HeroWeapon != 0)
            messages.Add(new Game.ObjectDeletedEvent(checked((int)shown.HeroWeapon)));
        if (heroWeapon != null)
            messages.Add(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined, asMessage(heroWeapon)));
        return (messages, new HeroWeaponShown(hero, heroWeapon?.Uid ?? 0, moved));
    }

    /// <summary>
    /// At a turn that <paramref name="session"/> plays: the weapon of the fighter whose turn it is
    /// in that client's weapon slot -- a hero's own, or the master's back.
    /// </summary>
    private static async Task ShowWeaponOfAsync(GameSession session, Fighter playing)
    {
        long master = session.State.CharacterId;
        if (master <= 0) return;
        long hero = playing.Id == master ? 0
                  : playing.IsPlayedAlly && playing.IsCharacter && playing.Id > 0 && !playing.IsBot ? playing.Id
                  : -1;
        if (hero < 0) return;
        await SwapHeroWeaponAsync(session, master, hero == 0 ? null : playing);
    }

    /// <summary>The master's own weapon back in its client's slot, if a hero's was shown there.</summary>
    internal static Task GiveMasterWeaponBackAsync(GameSession session)
    {
        long master = session.State.CharacterId;
        return master > 0 && _heroWeaponShown.TryGetValue(session, out _) ? SwapHeroWeaponAsync(session, master, null) : Task.CompletedTask;
    }

    private static async Task SwapHeroWeaponAsync(GameSession session, long master, Fighter? playing)
    {
        long hero = playing?.Id ?? 0;
        var shown = _heroWeaponShown.TryGetValue(session, out var box) && box.Value.Master == master ? box.Value.Shown : null;
        if (hero == 0 && shown == null) return;
        long masterWeapon = shown == null
            ? session.State.EquipmentItems.Values.FirstOrDefault(item => item.Position == 1)?.Uid ?? 0
            : 0;
        var heroWeapon = playing != null && shown?.Hero != hero ? WeaponInHand(session, playing) : null;
        string language = session.State.Language;
        var (messages, now) = HeroWeaponSwap(shown, masterWeapon, hero, heroWeapon,
            item => InventoryMessages.FromCatalogue.InventoryItem(item, language));
        if (now == null) _heroWeaponShown.Remove(session);
        else _heroWeaponShown.AddOrUpdate(session, new StrongBox<(long, HeroWeaponShown)>((master, now)));
        foreach (var message in messages) await session.SendAsync(message);
    }
}
