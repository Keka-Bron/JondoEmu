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
