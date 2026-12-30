using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.ServerMods;

namespace StuffHelper.Server;

/// <summary>Tells the client's StuffHelper window what the account's character in the world owns, and where. It changes nothing.</summary>
public sealed class StuffHelperMod : IServerMod
{
    public const string Route = Contract.Prefijo + "stuffhelper/storages";

    public void Initialize(IServerModHost host)
    {
        var characters = host.GetService<ICharacterWorld>();
        var storages = host.GetService<IStorageWorld>();
        host.RegisterAuthenticatedControlRoute(Route, request =>
        {
            if (request.Method != "POST") return new(405, """{"error":"method"}""");
            return characters.FindSelectedSession(request.AccountId) is { } session
                ? new(200, Json(storages.ReadStorages(session)))
                : new(409, """{"error":"world"}""");
        });
    }

    // Items as [gid, quantity] pairs: a bank holds thousands of stacks and the window asks every few seconds.
    private static string Json(CharacterStorages own) => JsonSerializer.Serialize(new
    {
        character = own.CharacterId,
        breed = own.Breed,
        level = own.Level,
        strength = own.Strength,
        intelligence = own.Intelligence,
        chance = own.Chance,
        agility = own.Agility,
        worn = Pairs(own.Worn),
        bag = Pairs(own.Bag),
        havenBag = Pairs(own.HavenBag),
        bank = Pairs(own.Bank),
    });

    private static int[][] Pairs(IReadOnlyList<StoredUnits> units)
        => units.Select(unit => new[] { unit.Gid, unit.Quantity }).ToArray();
}
