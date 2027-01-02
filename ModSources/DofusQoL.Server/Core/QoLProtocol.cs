using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Core;

internal static class QoLProtocol
{
    public const string RoutePrefix = Contract.Prefijo + "dofus-qol/";

    public static ServerModControlResponse JsonReply(int statusCode, object payload)
        => new(statusCode, JsonSerializer.Serialize(payload));

    public static ServerModControlResponse ErrorReply(int statusCode, string messageKey, params object[] args)
        => JsonReply(statusCode, new
        {
            ok = false,
            messageKey,
            messageArgs = args
        });

    public static ServerModControlResponse OkMessage(string messageKey, params object[] args)
        => JsonReply(200, new
        {
            ok = true,
            messageKey,
            messageArgs = args
        });

    public static long ReadLong(string body, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var val)
                && val.TryGetInt64(out long num))
                return num;
        }
        catch { }
        return 0;
    }

    public static int ReadInt(string body, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var val)
                && val.TryGetInt32(out int num))
                return num;
        }
        catch { }
        return 0;
    }

    public static string ReadString(string body, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var val)
                && val.ValueKind == JsonValueKind.String)
                return val.GetString() ?? "";
        }
        catch { }
        return "";
    }

    public static bool ReadBool(string body, string property, bool fallback = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var val))
            {
                if (val.ValueKind == JsonValueKind.True) return true;
                if (val.ValueKind == JsonValueKind.False) return false;
            }
        }
        catch { }
        return fallback;
    }

    public static List<long> ReadLongList(string body, string property)
    {
        var result = new List<long>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var val)
                && val.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in val.EnumerateArray())
                {
                    if (el.TryGetInt64(out long id) && id > 0 && !result.Contains(id))
                        result.Add(id);
                }
            }
        }
        catch { }
        return result;
    }

    public static List<int> ReadIntList(string body, string property)
    {
        var result = new List<int>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var val)
                && val.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in val.EnumerateArray())
                {
                    if (el.TryGetInt32(out int id) && id > 0 && !result.Contains(id))
                        result.Add(id);
                }
            }
        }
        catch { }
        return result;
    }

    public static List<(long CharacterId, long Uid)> ReadTargetItems(string body, string property = "items")
    {
        var result = new List<(long CharacterId, long Uid)>();
        var seen = new HashSet<(long, long)>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var val)
                && val.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in val.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object) continue;
                    long charId = el.TryGetProperty("characterId", out var cEl) && cEl.TryGetInt64(out long cid) ? cid : 0;
                    long uid = el.TryGetProperty("uid", out var uEl) && uEl.TryGetInt64(out long u) ? u : 0;
                    if (charId > 0 && uid > 0 && seen.Add((charId, uid)))
                        result.Add((charId, uid));
                }
            }
        }
        catch { }
        return result;
    }
}
