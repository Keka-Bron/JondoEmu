using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Mods;

/// <summary>
/// A package's settings as its manifest describes them: fields (a dotted key reaches into nested objects), optional
/// tabs, and an optional defaults file shipped in the package. The effective settings are the defaults (the file, then
/// each field's <c>default</c>) with the owner's settings on top; what the owner saves keeps only what differs from the
/// defaults, so a package update brings its new defaults without undoing the owner's choices.
/// </summary>
internal sealed record ServerModConfiguration(string Id, string? Name, string? ActivationSetting,
    ServerModSetting[] Fields, LocalizedModText? Title = null, ServerModTab[]? Tabs = null, string? DefaultsFile = null,
    JsonElement Defaults = default)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonNodeOptions Nodes = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The package folder, where <see cref="DefaultsFile"/> is read from.</summary>
    [JsonIgnore]
    internal string? PackageDirectory { get; init; }

    internal static ServerModConfiguration? Read(JsonElement manifest, string? packageDirectory = null)
    {
        if (!manifest.TryGetProperty("settings", out var metadata)) return null;
        try
        {
            var schema = metadata.Deserialize<ServerModConfiguration>(Json);
            if (schema?.Fields == null || schema.Fields.Any(field => field == null || !field.IsWellFormed))
                return null;
            if (schema.DefaultsFile is { } file && (Path.IsPathRooted(file) || file.Split('/', '\\').Contains("..")))
                return null;
            if (schema.Defaults.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object) ||
                (schema.DefaultsFile != null && schema.Defaults.ValueKind == JsonValueKind.Object))
                return null;
            return schema with { Id = manifest.GetProperty("id").GetString()!, PackageDirectory = packageDirectory };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// What of it is shown for one game: the fields for all of them and its own, and the tabs that have some. All are kept in the same file, each under
    /// its key, so that those of a game are changed without touching the others.
    /// </summary>
    internal ServerModConfiguration For(GameVersion? game)
    {
        if (game is null || Fields.All(field => field.Games is not { Length: > 0 })) return this;
        var fields = Fields.Where(field => field.Games is not { Length: > 0 } || ModGames.IsFor(field.Games, game)).ToArray();
        string first = Tabs is { Length: > 0 } ? Tabs[0].Id : "";
        bool Under(ServerModSetting field, string tab) => (field.Tab ?? first) is var own && (own.Equals(tab, StringComparison.OrdinalIgnoreCase) || own.StartsWith(tab + "/", StringComparison.OrdinalIgnoreCase));
        bool Kept(string tab) => fields.Any(field => Under(field, tab)) || !Fields.Any(field => Under(field, tab));
        return this with
        {
            // The first tab has what says none, and stays the first one for it.
            Fields = [.. fields.Select(field => Tabs is { Length: > 0 } && field.Tab is null ? field with { Tab = first } : field)],
            Tabs = Tabs?.Where(tab => Kept(tab.Id)).Select(tab => tab with { Tabs = tab.Tabs?.Where(sub => Kept(tab.Id + "/" + sub.Id)).ToArray() }).ToArray(),
        };
    }

    /// <summary>The effective settings of a package: defaults, then the owner's settings.</summary>
    internal static JsonElement Resolve(ServerSettings settings, string id, ServerModConfiguration? schema)
        => JsonSerializer.SerializeToElement(Effective(settings, id, schema, out _));

    internal static bool IsActive(ServerModConfiguration? schema, JsonElement configuration) =>
        schema?.ActivationSetting is not { } activation ||
        !configuration.TryGetProperty(activation, out var enabled) || enabled.ValueKind != JsonValueKind.False;

    internal static void Set<T>(ServerSettings settings, ServerModConfiguration schema, string key, T value)
    {
        var values = Effective(settings, schema.Id, schema, out _);
        SetPath(values, key, JsonSerializer.SerializeToNode(value));
        Store(settings, schema, values);
    }

    /// <summary>Keeps in the owner's settings only what differs from the package's defaults.</summary>
    internal static void Store(ServerSettings settings, ServerModConfiguration schema, JsonObject values)
    {
        Effective(new ServerSettings(), schema.Id, schema, out var defaults);
        settings.ModSettings[schema.Id] = JsonSerializer.SerializeToElement(Difference(values, defaults) ?? new JsonObject());
    }

    /// <summary>The effective settings as an editable object, for the settings window.</summary>
    internal static JsonObject Editable(ServerSettings settings, ServerModConfiguration schema)
        => Effective(settings, schema.Id, schema, out _);

    private static JsonObject Effective(ServerSettings settings, string id, ServerModConfiguration? schema, out JsonObject defaults)
    {
        defaults = schema?.ReadDefaults() ?? new JsonObject(Nodes);
        foreach (var field in schema?.Fields ?? [])
        {
            if (!field.HasValue || field.Default.ValueKind == JsonValueKind.Undefined) continue;
            if (GetPath(defaults, field.Key) is not { } shipped || !field.Accepts(shipped))
                SetPath(defaults, field.Key, JsonNode.Parse(field.Default.GetRawText(), Nodes));
        }

        var values = (JsonObject)defaults.DeepClone();
        bool hasSection = settings.ModSettings.TryGetValue(id, out var existing) && existing.ValueKind == JsonValueKind.Object;
        var section = hasSection ? (JsonObject)JsonNode.Parse(existing.GetRawText(), Nodes)! : null;
        if (section != null) Overlay(values, section);

        foreach (var field in schema?.Fields ?? [])
        {
            if (!field.HasValue) continue;
            var configured = section == null ? null : GetPath(section, field.Key);
            if (configured != null)
            {
                // A value of the wrong shape falls back to the default.
                if (!field.Accepts(configured)) SetPath(values, field.Key, GetPath(defaults, field.Key)?.DeepClone());
            }
            else if (section == null && field.LegacyKey is { } legacy && settings.ModSettings.TryGetValue(legacy, out var migrated)
                && JsonNode.Parse(migrated.GetRawText(), Nodes) is { } old && field.Accepts(old))
                SetPath(values, field.Key, old);
        }
        return values;
    }

    private JsonObject? ReadDefaults()
    {
        if (Defaults.ValueKind == JsonValueKind.Object)
            return (JsonObject)JsonNode.Parse(Defaults.GetRawText(), Nodes)!;
        if (DefaultsFile == null || PackageDirectory == null) return null;
        try
        {
            string path = Path.Combine(PackageDirectory, DefaultsFile);
            return File.Exists(path)
                ? JsonNode.Parse(File.ReadAllText(path), Nodes, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Objects merge key by key; anything else replaces what is under it.</summary>
    private static void Overlay(JsonObject target, JsonObject source)
    {
        foreach (var (key, value) in source.ToArray())
        {
            if (value is JsonObject inner && target[key] is JsonObject existing) Overlay(existing, inner);
            else target[key] = value?.DeepClone();
        }
    }

    /// <summary>What in <paramref name="values"/> differs from <paramref name="defaults"/>; null when nothing does.</summary>
    private static JsonObject? Difference(JsonObject values, JsonObject defaults)
    {
        var result = new JsonObject(Nodes);
        foreach (var (key, value) in values)
        {
            var shipped = defaults[key];
            if (value is JsonObject inner && shipped is JsonObject innerDefault)
            {
                if (Difference(inner, innerDefault) is { } changed) result[key] = changed;
            }
            else if (!JsonNode.DeepEquals(value, shipped)) result[key] = value?.DeepClone();
        }
        return result.Count == 0 ? null : result;
    }

    internal static JsonNode? GetPath(JsonObject root, string key)
    {
        JsonNode? node = root;
        foreach (string part in key.Split('.'))
        {
            if (node is not JsonObject obj || !obj.TryGetPropertyValue(part, out node)) return null;
        }
        return node;
    }

    internal static void SetPath(JsonObject root, string key, JsonNode? value)
    {
        string[] parts = key.Split('.');
        var obj = root;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (obj[parts[i]] is not JsonObject next) obj[parts[i]] = next = new JsonObject(Nodes);
            obj = next;
        }
        obj[parts[^1]] = value;
    }
}

/// <summary>
/// A setting of a package. <see cref="Type"/> is one of bool, integer, number, text, choice, multichoice, list, table,
/// order (the options in an order the owner sets, <see cref="RankValues"/> shown beside each rank), note (text shown without a value), status and action; without it, the type comes from <see cref="Default"/> as in the first manifests
/// (a Boolean or a bounded integer). <see cref="Tab"/> is a tab path ("prices" or "houses/resources") and
/// <see cref="Group"/> titles the card the field goes in. A table's rows are objects described by <see cref="Columns"/>.
/// A status field shows the lines the running package gives for its key; an action field is a button that runs its key.
/// <see cref="Games"/> keeps it to some of the games of a mod that is for several.
/// </summary>
internal sealed record ServerModSetting(string Key, JsonElement Default, LocalizedModText? Label, LocalizedModText? Hint,
    string? LegacyKey, decimal? Minimum, decimal? Maximum, decimal? Step, string? Unit,
    string? Type = null, string? Tab = null, LocalizedModText? Group = null, ServerModOption[]? Options = null,
    ServerModSetting[]? Columns = null, ServerModCondition? VisibleWhen = null, bool FixedRows = false, string? ItemType = null,
    LocalizedModText? Confirm = null, decimal? Scale = null, JsonElement Member = default, ServerModRowFilter? Rows = null,
    string? Labels = null, decimal[]? RankValues = null, string[]? Games = null)
{
    /// <summary>A switch that puts <see cref="Member"/> in the array at <see cref="Key"/>, or takes it out.</summary>
    internal bool IsMembership => Member.ValueKind != JsonValueKind.Undefined;

    internal string Kind => Type?.ToLowerInvariant() ?? Default.ValueKind switch
    {
        JsonValueKind.True or JsonValueKind.False => "bool",
        JsonValueKind.Number when Default.TryGetInt32(out _) && Step > 0 && Minimum <= Maximum => "integer",
        _ => "",
    };

    /// <summary>Whether the field holds a value: every keyed field does, even one the window cannot edit.</summary>
    internal bool HasValue => Kind is not ("note" or "label" or "status" or "action") && !string.IsNullOrWhiteSpace(Key);

    /// <summary>Shown in the window without holding a value: a text, a package status, an action button.</summary>
    internal bool IsDisplay => Kind is "note" or "status" or "action";

    /// <summary>Whether the settings window can edit it: a known type.</summary>
    internal bool IsEditable => HasValue && Kind != "";

    internal bool IsWellFormed => Kind == "note" || Type == "label" || !string.IsNullOrWhiteSpace(Key);

    /// <summary>Whether a value has this field's shape: a wrong one falls back to the default.</summary>
    internal bool Accepts(JsonNode value) => Kind switch
    {
        "bool" when IsMembership => value.GetValueKind() == JsonValueKind.Array,
        "bool" => value.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
        "integer" => value.GetValueKind() == JsonValueKind.Number
            && long.TryParse(value.ToJsonString(), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out _),
        "number" => value.GetValueKind() == JsonValueKind.Number,
        "text" => value.GetValueKind() == JsonValueKind.String,
        "choice" => value.GetValueKind() is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False,
        "multichoice" or "list" => value.GetValueKind() == JsonValueKind.Array,
        // Every option once, in any order: a set that changed (an option added by a new version) falls back to the default.
        "order" => value is JsonArray order && order.Count == (Options?.Length ?? 0) && Options!.All(o => order.Count(item => JsonNode.DeepEquals(item, JsonNode.Parse(o.Value.GetRawText()))) == 1),
        "table" => value.GetValueKind() is JsonValueKind.Array or JsonValueKind.Object,
        // Untyped fields keep the first manifests' rule: the value has the default's kind.
        _ => Default.ValueKind switch
        {
            JsonValueKind.Undefined => true,
            JsonValueKind.True or JsonValueKind.False => value.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
            JsonValueKind.Number when Default.TryGetInt32(out _) => value.GetValueKind() == JsonValueKind.Number
                && int.TryParse(value.ToJsonString(), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out _),
            var kind => value.GetValueKind() == kind,
        },
    };
}

/// <summary>A value to pick, its label, and in a table's label column a line under the label.</summary>
internal sealed record ServerModOption(JsonElement Value, LocalizedModText? Label, LocalizedModText? Hint = null);

/// <summary>
/// Shows only the rows of a table whose value under <see cref="Key"/> is in <see cref="In"/>, or not in <see cref="NotIn"/>;
/// <c>$key</c> filters the entries of an object by their name.
/// </summary>
internal sealed record ServerModRowFilter(string Key, string[]? In = null, string[]? NotIn = null)
{
    internal bool Keeps(JsonNode? row, string? rowKey = null)
    {
        string value = Key == "$key" ? rowKey ?? "" : row is JsonObject obj && obj[Key] is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : v.ToJsonString()) : "";
        return (In == null || In.Contains(value, StringComparer.OrdinalIgnoreCase)) && (NotIn == null || !NotIn.Contains(value, StringComparer.OrdinalIgnoreCase));
    }
}

/// <summary>Shows a field only while another one holds a value (<c>equals</c>), or while an array holds one (<c>contains</c>).</summary>
internal sealed record ServerModCondition(string Key, [property: JsonPropertyName("equals")] JsonElement Is, JsonElement Contains = default)
{
    internal bool Holds(JsonNode? value) => Contains.ValueKind != JsonValueKind.Undefined
        ? value is JsonArray array && array.Any(item => JsonNode.DeepEquals(item, JsonNode.Parse(Contains.GetRawText())))
        : JsonNode.DeepEquals(value, JsonNode.Parse(Is.GetRawText()));
}

/// <summary>A tab: its label, a description shown above its content, and its sub-tabs.</summary>
internal sealed record ServerModTab(string Id, LocalizedModText? Label, ServerModTab[]? Tabs, LocalizedModText? Hint = null);

internal sealed record LocalizedModText(string? Es, string? En, string? Fr, string? Pt = null, string? Ru = null);
