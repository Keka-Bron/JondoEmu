using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Nations;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The offerings that stand in the open: once the players have filled one between them, the event of its territory begins (<see cref="ChallengeHandler"/>).
/// What has been given stays there from one day to the next, until then. Those of the dungeons are of <see cref="CallingHandler"/>.
/// </summary>
public sealed class OfferingHandler(Scenery scenery, ItemHandler items, Travels travels, ChallengeHandler challenges, IWakfuLands lands, Action<string> log)
{
    private const short Wanting = 1, Full = 2;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<WakfuConnection> _looking = [];
    private IReadOnlyDictionary<int, Offering> _offerings = new Dictionary<int, Offering>();

    public void UseClient(string folder) => _offerings = Offering.All(folder);

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        WakfuHandler inside = handlers["ReceptacleFillRequest"];
        handlers["ReceptacleFillRequest"] = (client, body) => Beside(client) is { } here ? GiveAsync(client, here.Element, here.Offering, ReceptacleFillRequest.Read(body)) : inside(client, body);
    }

    /// <summary>How one is seen; null for all the rest.</summary>
    public ElementState? StateOf(Place place, WorldElement element) => place.Copy != 0 || !challenges.Offerings.ContainsKey(element.Id) ? null
        : Scenery.AsMade(element) with { State = challenges.IsHeld(element.Id) ? Full : Wanting, Visible = true, Usable = true };

    private (WorldElement Element, Offering Offering)? Beside(WakfuConnection client)
    {
        if (client.Character is not { Place: { Copy: 0 } place })
            return null;
        foreach (var (id, (_, _, world)) in challenges.Offerings)
            if (world == place.World && travels.AtHand(client, id) is { } element && int.TryParse(element.Parameter, out int kind) && _offerings.TryGetValue(kind, out Offering? offering))
                return (element, offering);
        return null;
    }

    /// <returns>False when there is none here.</returns>
    public async Task<bool> LookAsync(WakfuConnection client, bool opens)
    {
        if (!opens)
            return await LeaveAsync(client);
        if (Beside(client) is not { } here)
            return false;
        lock (_looking)
            _looking.Add(client);
        await client.SendAsync(ContentOf(here.Element.Id));
        return true;
    }

    /// <summary>Somebody goes on its way, and looks into nothing any more; false when it was not.</summary>
    public async Task<bool> LeaveAsync(WakfuConnection client)
    {
        lock (_looking)
            if (!_looking.Remove(client))
                return false;
        if (client.Character is { } character)
            await client.SendAsync(new LooksAway(character.Id));
        return true;
    }

    private ReceptacleContent ContentOf(long element) => new(element, 0, lands.OfferedTo(element));

    private async Task GiveAsync(WakfuConnection client, WorldElement element, Offering offering, ReceptacleFillRequest asked)
    {
        bool whole = false;
        await _gate.WaitAsync();
        try
        {
            if (!challenges.IsHeld(element.Id))
            {
                var given = lands.OfferedTo(element.Id);
                foreach (var (item, quantity) in asked.Items)
                {
                    int taken = Math.Min(quantity, offering.Wants.GetValueOrDefault(item) - given.GetValueOrDefault(item));
                    if (taken <= 0 || !await items.TakeAsync(client, item, taken))
                        continue;
                    lands.Offer(element.Id, item, taken);
                    given[item] = given.GetValueOrDefault(item) + taken;
                }

                whole = offering.Wants.All(each => given.GetValueOrDefault(each.Key) >= each.Value);
                if (whole)
                    lands.EmptyOffering(element.Id);
            }
        }
        finally
        {
            _gate.Release();
        }

        await client.SendAsync(ContentOf(element.Id));
        if (!whole)
            return;
        var (protector, challenge, _) = challenges.Offerings[element.Id];
        log($"the offering {element.Id} is full: challenge {challenge.Id} begins");
        await challenges.BeginAsync(protector, challenge.Id);
        await LeaveAsync(client);
    }

    /// <summary>The event of a territory has begun or is over: its offering is seen so.</summary>
    public async Task ChangedAsync(int protector)
    {
        foreach (var (id, what) in challenges.Offerings)
            if (what.Protector == protector && scenery.Elements?.Of(what.World).GetValueOrDefault(id) is { } element
                && new Place(what.World, element.X, element.Y, element.Altitude) is var place && StateOf(place, element) is { } state)
                await scenery.ChangeAsync(place, element, state, appears: false);
    }
}
