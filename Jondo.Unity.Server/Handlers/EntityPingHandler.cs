using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

public static class EntityPingHandler
{
    public const int MaxKind = 6;

    public static async Task PingAsync(GameSession owner, EntityPingRequest request)
    {
        if (request.PingKind is < 0 or > MaxKind || request.EntityId == 0) return;
        var standing = new FightPingsEvent(new Dictionary<int, int>(),
            new Dictionary<long, int> { [request.EntityId] = request.PingKind });
        var pinged = new EntityPingedEvent(request.EntityId, owner.CharacterId);
        async Task SendAsync(GameSession recipient)
        {
            await recipient.SendAsync(standing);
            await recipient.SendAsync(pinged);
        }

        await SendAsync(owner);
        var party = Parties.Of(owner.CharacterId);
        if (party == null) return;
        var members = Parties.MembersOf(party);
        var mates = owner.Map.Recipients(owner.Id).Where(s => members.Contains(s.CharacterId)).ToArray();
        await SessionRegistry.SendToAsync(mates, SendAsync);
    }
}
