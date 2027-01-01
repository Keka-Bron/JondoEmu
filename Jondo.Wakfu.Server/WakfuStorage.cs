using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Companions;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Gobgobs;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Ladders;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.Nations;
using Jondo.Wakfu.Server.Pacts;
using Jondo.Wakfu.Server.Prizes;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.Trade;

namespace Jondo.Wakfu.Server;

/// <summary>Everything the server keeps of its players from one day to the next.</summary>
public sealed record WakfuStorage(IWakfuCharacters Characters, IWakfuItems Items, IWakfuBuilds Builds, IWakfuQuests Quests, IWakfuCrafts Crafts, IWakfuContacts Contacts, IWakfuDeals Deals, IWakfuChests Chests, IWakfuGuilds Guilds, IWakfuHavenBags HavenBags, IWakfuRanches Ranches, IWakfuFurniture Furniture, IWakfuLooks Looks, IWakfuCompanions Companions, IWakfuFeats Feats, IWakfuNations Nations, IWakfuPacts Pacts, IWakfuPrizes Prizes, IWakfuHavenWorlds HavenWorlds, IWakfuLands Lands, IWakfuGobgobs Gobgobs, IWakfuTraits Traits, IWakfuShortcuts Shortcuts, IWakfuGround Ground)
{
    /// <summary>All of it in tables of its own of one SQLite database.</summary>
    public static WakfuStorage In(string connectionString)
    {
        WakfuDatabase.KeepALog(connectionString);
        return new(new SqliteCharacters(connectionString), new SqliteItems(connectionString), new SqliteBuilds(connectionString),
            new SqliteQuests(connectionString), new SqliteCrafts(connectionString), new SqliteContacts(connectionString), new SqliteDeals(connectionString), new SqliteChests(connectionString), new SqliteGuilds(connectionString), new SqliteHavenBags(connectionString), new SqliteRanches(connectionString), new SqliteFurniture(connectionString), new SqliteLooks(connectionString), new SqliteCompanions(connectionString), new SqliteFeats(connectionString), new SqliteNations(connectionString), new Pacts.SqlitePacts(connectionString), new SqlitePrizes(connectionString), new SqliteHavenWorlds(connectionString), new SqliteLands(connectionString), new SqliteGobgobs(connectionString), new SqliteTraits(connectionString), new SqliteShortcuts(connectionString), new SqliteGround(connectionString));
    }
}
