using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The estate agents' window: the houses and the paddocks for sale, by pages and with filters.</summary>
internal static class Dofus2EstateAgency
{
    public const int PageSize = 20;

    public static async Task OpenAsync(Dofus2Player player, int agent, bool houses)
    {
        if (Dofus2Npcs.On(player.MapId).All(n => n.ActorId != agent) || Dofus2Estates.Busy(player)) return;
        var state = Dofus2Estates.Open(player, houses ? EstateWindow.HouseAgency : EstateWindow.PaddockAgency);
        state.HouseFilter = new HouseToSellFilterMessage { AreaId = -1 };
        state.PaddockFilter = new PaddockToSellFilterMessage { AreaId = -1 };
        await ShowAsync(player, houses, 1);
    }

    public static Task HandleAsync(Dofus2Player player, NetworkMessage message)
    {
        var state = Dofus2Estates.Of(player);
        switch (message)
        {
            case HouseToSellFilterMessage filter: state.HouseFilter = filter; break;
            case PaddockToSellFilterMessage filter: state.PaddockFilter = filter; break;
            // The window's list of types switches between houses and paddocks without talking to the agent again.
            case HouseToSellListRequestMessage ask when state.Window is EstateWindow.HouseAgency or EstateWindow.PaddockAgency:
                state.Window = EstateWindow.HouseAgency;
                return ShowAsync(player, true, (int)ask.PageIndex);
            case PaddockToSellListRequestMessage ask when state.Window is EstateWindow.HouseAgency or EstateWindow.PaddockAgency:
                state.Window = EstateWindow.PaddockAgency;
                return ShowAsync(player, false, (int)ask.PageIndex);
        }
        return Task.CompletedTask;
    }

    private static Task ShowAsync(Dofus2Player player, bool houses, int page)
    {
        var state = Dofus2Estates.Of(player);
        return player.Connection.SendAsync(houses ? Houses(state.HouseFilter, page) : Paddocks(state.PaddockFilter, page));
    }

    internal static HouseToSellListMessage Houses(HouseToSellFilterMessage filter, int page)
    {
        var connected = Dofus2World.Online.Select(p => p.Connection.AccountId).ToHashSet();
        var list = Dofus2EstateData.Doors.Values.Select(d => (Door: d, Deed: Dofus2HouseStore.Of(d.Id)))
            .Where(h => Dofus2Houses.PriceOf(h.Door, h.Deed) is var price && price > 0
                        && (filter.MaxPrice == 0 || price <= filter.MaxPrice)
                        && (filter.AreaId < 0 || Dofus2Interactives.AreaOf(h.Door.Map) == filter.AreaId)
                        && h.Door.Room.Rooms >= filter.AtLeastNbRoom && h.Door.Room.Chests >= filter.AtLeastNbChest
                        && (filter.SkillRequested == 0 || Dofus2Houses.SkillsIn(h.Door.Room).Contains((int)filter.SkillRequested)))
            .OrderBy(h => Dofus2Houses.PriceOf(h.Door, h.Deed)).ThenBy(h => h.Door.Id).ToList();
        var (index, pages, shown) = Page(list, page);
        return new HouseToSellListMessage
        {
            PageIndex = index, TotalPage = pages,
            HouseList = shown.Select(h => Dofus2Houses.ForSale(h.Door, h.Deed, h.Deed is not null && connected.Contains(h.Deed.AccountId))).ToList(),
        };
    }

    internal static PaddockToSellListMessage Paddocks(PaddockToSellFilterMessage filter, int page)
    {
        var list = Dofus2EstateData.Paddocks.Values
            .Where(p => Dofus2Paddocks.PriceOf(p) is var price && price > 0
                        && (filter.MaxPrice == 0 || price <= filter.MaxPrice)
                        && (filter.AreaId < 0 || Dofus2Interactives.AreaOf(p.Map) == filter.AreaId)
                        && p.Places >= filter.AtLeastNbMount && p.Places >= filter.AtLeastNbMachine)
            .OrderBy(Dofus2Paddocks.PriceOf).ThenBy(p => p.Map).ToList();
        var (index, pages, shown) = Page(list, page);
        return new PaddockToSellListMessage { PageIndex = index, TotalPage = pages, PaddockList = shown.Select(Dofus2Paddocks.ForSale).ToList() };
    }

    /// <summary>A page, counted from 1; there is always at least one.</summary>
    internal static (uint Index, uint Pages, List<T> Shown) Page<T>(List<T> all, int page)
    {
        int pages = Math.Max(1, (all.Count + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 1, pages);
        return ((uint)page, (uint)pages, all.Skip((page - 1) * PageSize).Take(PageSize).ToList());
    }
}
