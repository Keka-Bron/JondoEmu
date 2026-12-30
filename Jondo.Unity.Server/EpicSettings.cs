using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jondo.Unity.Server;

/// <summary>
/// The Epic server's rules, as «EpicServer» in config\server_settings.json: <c>true</c>, <c>false</c>,
/// or an object with what differs from the defaults, which turns the mode on unless it says
/// <c>"Enabled": false</c>.
/// </summary>
[JsonConverter(typeof(EpicSettingsConverter))]
public sealed record EpicSettings
{
    /// <summary>
    /// What the experience, job experience and drop bonuses are on an Epic server when the file names
    /// none. It is what comes ON TOP of the ordinary gain: 200 is the official server's x3.
    /// </summary>
    public const int DefaultBonusPercent = 200;

    /// <summary>The one server the client itself knows as Epic (its game type 4): Ombre.</summary>
    public const int ClientServerId = 50;

    /// <summary>Most a dead character's experience can be multiplied by while he catches up.</summary>
    public const int MostCatchUp = 100;

    public bool Enabled { get; init; }

    /// <summary>A fight lost against monsters kills the character for good.</summary>
    public bool PermanentDeath { get; init; } = true;

    /// <summary>
    /// Whether the tactical fights -- a quest's, played as somebody else
    /// (<see cref="Managers.NpcFights.Fight.Tactical"/>) -- kill for good too, those that cost
    /// nothing to lose included.
    /// </summary>
    public bool TacticalFightDeath { get; init; }

    /// <summary>
    /// What a character who died multiplies his experience by until the highest level he died at:
    /// 2, the official server's x3 turned into x6. 1 turns it off.
    /// </summary>
    public int CatchUpMultiplier { get; init; } = 2;

    /// <summary>
    /// Whether the higher characters of the account raise his experience, as on a classic server
    /// (<see cref="Managers.SecondaryCharacters"/>). They do not on the official Epic one. On, it adds
    /// to the catching up.
    /// </summary>
    public bool SecondaryCharacterBonus { get; init; }
}

/// <summary>Reads and writes «EpicServer» as a switch, or as an object once a rule is not the default one.</summary>
internal sealed class EpicSettingsConverter : JsonConverter<EpicSettings>
{
    public override bool HandleNull => true;

    public override EpicSettings Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.True: return new() { Enabled = true };
            case JsonTokenType.False or JsonTokenType.Null: return new();
            case JsonTokenType.StartObject: break;
            default: throw new JsonException("EpicServer must be true, false or an object.");
        }
        using var document = JsonDocument.ParseValue(ref reader);
        var read = new EpicSettings { Enabled = true };
        foreach (var property in document.RootElement.EnumerateObject())
            read = property.Name.ToLowerInvariant() switch
            {
                "enabled" => read with { Enabled = Switch(property) },
                "permanentdeath" => read with { PermanentDeath = Switch(property) },
                "tacticalfightdeath" => read with { TacticalFightDeath = Switch(property) },
                "secondarycharacterbonus" => read with { SecondaryCharacterBonus = Switch(property) },
                "catchupmultiplier" => read with { CatchUpMultiplier = Multiplier(property) },
                // A misspelt rule must not pass for a rule that is on.
                _ => throw new JsonException($"EpicServer has no setting called {property.Name}."),
            };
        return read;
    }

    public override void Write(Utf8JsonWriter writer, EpicSettings value, JsonSerializerOptions options)
    {
        value ??= new();
        if (value == new EpicSettings { Enabled = value.Enabled })
        {
            writer.WriteBooleanValue(value.Enabled);
            return;
        }
        writer.WriteStartObject();
        writer.WriteBoolean(nameof(EpicSettings.Enabled), value.Enabled);
        writer.WriteBoolean(nameof(EpicSettings.PermanentDeath), value.PermanentDeath);
        writer.WriteBoolean(nameof(EpicSettings.TacticalFightDeath), value.TacticalFightDeath);
        writer.WriteNumber(nameof(EpicSettings.CatchUpMultiplier), value.CatchUpMultiplier);
        writer.WriteBoolean(nameof(EpicSettings.SecondaryCharacterBonus), value.SecondaryCharacterBonus);
        writer.WriteEndObject();
    }

    private static bool Switch(JsonProperty property) => property.Value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new JsonException($"EpicServer.{property.Name} must be true or false."),
    };

    private static int Multiplier(JsonProperty property)
        => property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out int value)
           && value is >= 1 and <= EpicSettings.MostCatchUp
            ? value : throw new JsonException($"EpicServer.{property.Name} must be a whole number from 1 to {EpicSettings.MostCatchUp}.");
}
