using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Client;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Studio.Data
{
    internal sealed record ClientEffect(int Id, string Description, int Characteristic, int Category);

    internal static class ClientEffectCatalogue
    {
        internal static IEnumerable<ClientEffect> Read(SqliteConnection world, ClientText? text)
        {
            using var command = world.CreateCommand();
            command.CommandText = "SELECT Id, DescriptionId, Description, Characteristic, Category FROM Effects;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                string description = !reader.IsDBNull(1) && text != null
                    ? text.Of(reader.GetInt64(1)) : "";
                if (description.Length == 0 && !reader.IsDBNull(2)) description = reader.GetString(2);
                yield return new ClientEffect(reader.GetInt32(0), description,
                    reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                    reader.IsDBNull(4) ? 0 : reader.GetInt32(4));
            }
        }

        internal static IReadOnlyDictionary<long, string> Load(ClientText? text, System.Action<string> report)
        {
            try
            {
                using var world = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
                world.Open();
                return Read(world, text).ToDictionary(effect => (long)effect.Id, effect => effect.Description);
            }
            catch (SqliteException ex)
            {
                report($"world.db effects could not be read: {ex.Message}");
                return new Dictionary<long, string>();
            }
        }
    }
}
