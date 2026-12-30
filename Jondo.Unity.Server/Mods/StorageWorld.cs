using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Mods;

/// <summary><see cref="IStorageWorld"/> over the session's bag, <see cref="HavenBagStore"/> and <see cref="Bank"/>.</summary>
internal sealed class StorageWorld : IStorageWorld
{
    public CharacterStorages ReadStorages(ICharacterSession character)
    {
        var session = (GameSession)character;
        var state = session.State;
        var carried = state.GetInventoryCopy();
        return new(session.CharacterId, state.Breed, state.CharacterLevel,
            state.StatStrength, state.StatIntelligence, state.StatChance, state.StatAgility,
            Units(carried.Where(item => Equipment.IsWorn(item.Position)).Select(item => (item.ItemId, item.Quantity))),
            Units(carried.Where(item => item.Position == Equipment.Bag).Select(item => (item.ItemId, item.Quantity))),
            Units(HavenBagStore.ChestOf(session.CharacterId).Select(item => (item.Gid, item.Quantity))),
            Units(Bank.ItemsOf(AccountOnServer.Of(session)).Select(item => (item.Gid, item.Quantity))));
    }

    private static StoredUnits[] Units(IEnumerable<(int Gid, int Quantity)> stacks)
        => stacks.GroupBy(stack => stack.Gid)
            .Select(same => new StoredUnits(same.Key, (int)Math.Min(int.MaxValue, same.Sum(stack => (long)stack.Quantity)))).ToArray();
}
