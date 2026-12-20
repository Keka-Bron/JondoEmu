using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The estate agency: the agents' «Consultar las casas» (NPC action 9) lists the houses on sale
    /// -- put on sale by their owner, or nobody's -- in the client's UIEstateAgency, searched and
    /// paged.
    /// </summary>
    /// <remarks>
    /// Read off the client, not captured. The list is izy { f1: houses, f2: page, f3: pages }, the
    /// first page 1 (UIEstateAgency.FirstPageIndex); a house is izw { f1: owner, f2: chests,
    /// f3 { f1: x, f2: y }, f4: owned, f5: price, f6: instance, f7: owner's tag, f8: rooms, f9: locked,
    /// f11: model, f13: skills, f14: subarea }, as the client's cd reads it (cd.mpq) and its
    /// estate window shows it. The search is jaj { f1: highest price, f2: fewest rooms, f3: skill,
    /// f4: area, f5: fewest chests, f6: order }, a page jam { f1: page }, and the window's X a kla.
    /// The order is the client's EstateSortEnum: price, area or name, up or down. INFERRED: ten to a
    /// page, and zero or less meaning «any» in the search. A building of many copies is listed once
    /// per copy its owner sells and once for its first free copy, as its street shows it.
    /// </remarks>
    public static class EstateAgencyHandler
    {
        /// <summary>«Consultar las casas», the agents' action.</summary>
        public const int Action = 9;

        public const int PageSize = 10, FirstPage = 1;

        /// <summary>The client's EstateSortEnum.</summary>
        public enum Order { PriceUp = 0, PriceDown = 1, AreaUp = 2, AreaDown = 3, NameUp = 4, NameDown = 5 }

        /// <summary>What a search asks.</summary>
        public sealed record Filter(long MaxPrice, int Rooms, int Skill, int Area, int Chests, Order Order)
        {
            public static readonly Filter Any = new(0, 0, 0, 0, 0, Order.PriceUp);
        }

        /// <summary>A house on sale, as the agency lists it: one copy of a building.</summary>
        public sealed record Listing(int HouseId, int Instance, int Model, string Name, long Price, int Rooms, int Chests,
                                     int SubArea, int Area, int X, int Y, long OwnerAccount, bool Locked);

        /// <summary>Every house on sale now: the first free copy of each building, and the copies their owners sell.</summary>
        public static List<Listing> OnSale()
        {
            var owned = HouseStore.AllOwned().ToLookup(h => (h.MapId, h.ElementId));
            var listings = new List<Listing>();
            foreach (var door in Houses.AllHouses())
            {
                if (!door.IsOwnable) continue;
                var copies = owned[(door.MapId, door.ElementId)].Where(h => door.HasCopy(h.Instance)).ToList();
                var shown = copies.Where(h => h.ForSale).ToList();
                for (int instance = Houses.FirstInstance; instance <= door.Copies; instance++)
                {
                    if (copies.Any(h => h.Instance == instance)) continue;
                    shown.Add(new HouseStore.House { MapId = door.MapId, ElementId = door.ElementId, Instance = instance });
                    break;
                }

                int chests = Houses.ChestCountOf(door.InteriorMapId);
                foreach (var house in shown.OrderBy(h => h.Instance))
                {
                    // Where the house is placed: the street its owner bought it at (HouseStore.House.Street).
                    var street = MapManager.GetMapInfo(house.Street);
                    int subArea = street?.SubAreaId ?? 0;
                    listings.Add(new Listing(Houses.HouseIdOf(door.MapId, door.ElementId), house.Instance, door.Model, door.Name,
                        HouseStore.AskingPrice(house, door.Price), door.Rooms, chests,
                        subArea, Interactives.AreaOfSubArea(subArea), street?.PosX ?? 0, street?.PosY ?? 0,
                        house.AccountId, house.Owned && house.Locked));
                }
            }
            return listings;
        }

        /// <summary>The houses a search wants, in its order. Zero or less in a field means any.</summary>
        public static List<Listing> Search(IEnumerable<Listing> houses, Filter filter)
        {
            var found = houses.Where(h => (filter.MaxPrice <= 0 || h.Price <= filter.MaxPrice)
                                          && h.Rooms >= filter.Rooms
                                          && h.Chests >= filter.Chests
                                          && (filter.Area <= 0 || h.Area == filter.Area)
                                          && filter.Skill <= 0);   // no house keeps a workshop
            return (filter.Order switch
            {
                Order.PriceDown => found.OrderByDescending(h => h.Price),
                Order.AreaUp => found.OrderBy(h => h.Area).ThenBy(h => h.Price),
                Order.AreaDown => found.OrderByDescending(h => h.Area).ThenBy(h => h.Price),
                Order.NameUp => found.OrderBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Price),
                Order.NameDown => found.OrderByDescending(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Price),
                _ => found.OrderBy(h => h.Price),
            }).ThenBy(h => h.HouseId).ThenBy(h => h.Instance).ToList();
        }

        /// <summary>One page of a result, from 1, and how many pages there are -- one, at least.</summary>
        public static (List<Listing> Page, int Pages) PageOf(IReadOnlyList<Listing> found, int page)
        {
            int pages = Math.Max(1, (found.Count + PageSize - 1) / PageSize);
            page = Math.Clamp(page, FirstPage, pages);
            return (found.Skip((page - FirstPage) * PageSize).Take(PageSize).ToList(), pages);
        }

        /// <summary>An agent's «Consultar las casas»: every house on sale, its first page.</summary>
        internal static Task OpenAsync(GameSession session)
        {
            session.State.EstateFilter = Filter.Any;
            return SendPageAsync(session, Filter.Any, FirstPage);
        }

        /// <summary>jaj: a search, its first page.</summary>
        internal static Task SearchAsync(GameSession session, Game.HousesToSellFiltersRequest request)
        {
            if (session.State.EstateFilter == null) return Task.CompletedTask;
            var filter = new Filter(request.PriceMax, request.AtLeastRoomNumber, request.SkillRequested, request.AreaId,
                request.AtLeastChestNumber, request.OrderBy == Game.RealEstateOrder.PriceDsc ? Order.PriceDown : Order.PriceUp);
            session.State.EstateFilter = filter;
            return SendPageAsync(session, filter, FirstPage);
        }

        /// <summary>jam: another page of the last search.</summary>
        internal static Task PageAsync(GameSession session, int page) => session.State.EstateFilter is { } filter
            ? SendPageAsync(session, filter, page) : Task.CompletedTask;

        /// <summary>The window's X (kla): the empty answer of a conversation's. False when it is not open.</summary>
        public static async Task<bool> CloseAsync(GameSession session)
        {
            if (session.State.EstateFilter == null) return false;
            session.State.EstateFilter = null;
            await session.SendAsync(new Protocol.Game.DialogLeaveEvent(Protocol.Game.DialogType.DialogDialog));
            return true;
        }

        private static Task SendPageAsync(GameSession session, Filter filter, int page)
        {
            var found = Search(OnSale(), filter);
            var (shown, pages) = PageOf(found, page);
            var owners = new Dictionary<long, (string Name, string Tag)>();
            foreach (var house in shown.Where(h => h.OwnerAccount > 0))
                owners[house.OwnerAccount] = HouseHandler.AccountTagOf(house.OwnerAccount);
            page = Math.Clamp(page, FirstPage, pages);
            Console.WriteLine($"[Estate] {session.State.CharacterName}: {found.Count} house(s) on sale, page {page} of {pages}.");
            return session.SendAsync(new Game.HousesToSellEvent(shown.Select(house =>
            {
                owners.TryGetValue(house.OwnerAccount, out var owner);
                return new Game.HouseForSale(owner.Name ?? "", house.Chests, new(house.X, house.Y), house.OwnerAccount > 0,
                    house.Price, house.Instance, owner.Tag ?? "", house.Rooms, house.Locked, house.Model, house.SubArea);
            }).ToArray(), page, pages));
        }
    }
}
