using System.IO;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Tests.Social;

// Test expectations come from the installed client's reference tables, independently of
// HeadTable/BodyTable's eligibility code: 3.8 offers some formerly payable looks at creation.
internal static class AppearanceCatalogue
{
    internal static bool CreationHead(int id) => Creation(Paths.HeadsJson, "heads", id);
    internal static bool CreationBody(int id) => Creation(Paths.BodiesJson, "bodies", id);

    private static bool Creation(string path, string group, int id)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty(group).GetProperty(id.ToString())
            .GetProperty("creation").GetInt32() != 0;
    }
}
