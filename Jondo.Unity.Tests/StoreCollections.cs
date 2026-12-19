using Xunit;

namespace Jondo.Unity.Tests;

// These collections redirect process-wide store connection strings to temporary databases.
// Other collections also read the stores while building characters and session packets, so
// serializing only the writers within each collection is insufficient. On Linux an unrelated
// reader can retain a pooled connection to a database that a writer's teardown has unlinked.
[CollectionDefinition("alliances", DisableParallelization = true)]
public sealed class AllianceStoreCollection { }

[CollectionDefinition("guild raids", DisableParallelization = true)]
public sealed class GuildStoreCollection { }

// These tests add spawns straight into the NPC tables. Any test elsewhere that calls
// Npcs.Initialize publishes fresh tables and drops them mid-test, so the spawn never shows
// and the read of its frame times out. Running alone, nothing reloads the NPCs under them;
// they also stay apart from the MapManager collection whose maps they use.
[CollectionDefinition("npc tables", DisableParallelization = true)]
public sealed class NpcTablesCollection { }

// These tests load the harvestable resources again, which forgets every gathering under way. One takes
// three seconds, so a gathering test running beside them would wait for an end that never comes.
[CollectionDefinition("resource reload", DisableParallelization = true)]
public sealed class ResourceReloadCollection { }

// These tests write a spell's rows the test world does not have (client 3.8's) over SpellEffects.
// Any content reload drops every written row (IdolRules.Forget), so they run alone.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WrittenSpellRows
{
    public const string Name = "written spell rows";
}

// These tests put a table of their own in place of one of the server's for the length of a test
// (by reflection or a setter): the quest bindings, the scripted fights, the interactives'
// messages, the teleport routes, the map borders, the linked plates, the monster groups. The
// MapManager collection kept them from each other, but the quest tests of the Almanax clock
// collection run beside it, and they read those tables and load them again (ReloadContent,
// NpcFights.Forget, MapManager.Initialize...). One found the one-row fixture table instead of
// the real one (KalistheFateTests: NpcFights.For gave null), or put the real one back under the
// fixture (SpellVariantInteractiveRefreshFlowTests: the stove lost its skill). Running alone,
// nothing reads or reloads those tables beside them.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ReplacedServerTables
{
    public const string Name = "replaced server tables";
}

// These tests register a live session for the captures' character (300000000001) and compare what
// reaches its socket byte for byte, or expect silence. Tests of several other collections register
// a session for that same character (TradeTests, CommissionTests, FightJoinTests, PartyFollowTests,
// EntityPingTests...), and whatever the server sends to the character goes to the first session
// found: beside one of them, a frame for the other test arrived where the capture has silence.
// Running alone also keeps the Almanax clock their offering moves from any other test.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CaptureCharacterSessions
{
    public const string Name = "capture character sessions";
}

// These tests register players in the world and check every frame each of them receives, in order,
// down to «nothing else» (LobbyFlowTests' Client.Next and Quiet). Any test running beside that sends
// to every player in the world, or to everyone on map 0 where these players stand, put a frame of
// its own in their queue: «Expected: -9, Actual: null», an event where the response was due.
[CollectionDefinition("lobbies", DisableParallelization = true)]
public sealed class LobbiesCollection { }

// These tests empty the NPC shops (NpcShops.Forget) and write catalogues of their own in place.
// The shop tests of other collections read the same tables (KolizetonShopTests, NpcSaleTests,
// TebesRiktusQuestTests) and found a seller with nothing to sell; running alone, they cannot.
[CollectionDefinition("npc shops", DisableParallelization = true)]
public sealed class NpcShopsCollection { }
