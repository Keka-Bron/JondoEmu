using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Items;

/// <summary>What is eaten, drunk or put on: items that work by their effects on who uses them.</summary>
public sealed class Consumables(ItemHandler items, QuestHandler quests, WorldStates states, Action<string> log)
{

    /// <summary>Whether somebody lies dead and can use nothing.</summary>
    public Func<WakfuConnection, bool> IsDead { get; set; } = _ => false;

    public void AddTo(Dictionary<string, WakfuHandler> handlers) =>
        handlers["ItemEffectsRequest"] = (client, body) => UseAsync(client, ItemEffectsRequest.Read(body));

    private async Task UseAsync(WakfuConnection client, ItemEffectsRequest asked)
    {
        if (client is not { Character: { } character } || items.With(client, asked.Uid) is not { } belongings || belongings.Find(asked.Uid) is not { Bag: > 0 } item || belongings.KindOf(item) is not { Actions.Count: 0 } kind)
            return;
        if (items.IsBusy(client) || IsDead(client) || !quests.Allows(client, belongings.Owner, kind.ToUse))
            log($"character {character.Id} cannot use item {kind.Id} now");
        else if (!await ConsumeAsync(client, belongings, item, kind))
            log($"character {character.Id}: item {kind.Id} does nothing here");
    }

    /// <summary>One of an item is spent for what it does; false, and it stays, when that is nothing.</summary>
    private async Task<bool> ConsumeAsync(WakfuConnection client, Belongings belongings, OwnedItem item, Item kind)
    {
        IReadOnlyList<SpellEffect> effects = [.. (items.Effects?.UsesOf(kind) ?? []).Where(effect => !effect.Critical && effect.IsAt(kind.Level))
            .OrderByDescending(WorldStates.EndsOthers)];     // what was eaten before goes first
        if (!effects.Any(states.DoesSomething))
            return false;
        if (belongings.Owner != client.Character?.Id)
        {
            // Whoever has it is who takes it.
            if (effects.Count(effect => states.Keep(client, belongings.Owner, effect, kind.Level)) == 0)
                return false;
            await client.SendAsync(new InventoryChanges(belongings.Remove(item.Uid, 1), Announced: false));
            await quests.UsedItemAsync(client, kind.Id);
            return true;
        }

        await client.SendAsync(new InventoryChanges(belongings.Remove(item.Uid, 1), Announced: false));
        foreach (SpellEffect effect in effects)
            await states.DoAsync(client, effect, kind.Level, keeps: true);
        await quests.UsedItemAsync(client, kind.Id);
        return true;
    }

    /// <summary>Uses the first thing in the bags that takes a state away.</summary>
    public async Task<bool> CureAsync(WakfuConnection client, int state)
    {
        if (!client.States.ContainsKey(state) || client.Belongings is not { } belongings || items.Effects is not { } effects)
            return false;
        foreach (OwnedItem item in belongings.Bags.ToList().SelectMany(bag => belongings.In(bag.Uid)).ToList())
            if (belongings.KindOf(item) is { Actions.Count: 0, ActionPoints: 0 } kind && effects.UsesOf(kind).Any(effect => states.Ends(effect, state)))
                return await ConsumeAsync(client, belongings, item, kind);
        return false;
    }
}
