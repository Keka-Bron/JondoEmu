using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

public static class GuildProtocol
{
    // Historical packed storage for recruitment, rights and preferences is profile-independent.
    internal static byte[] StoredIds(IReadOnlyList<int> ids)
    {
        using var bytes = new MemoryStream();
        foreach (int id in ids) NetworkEnvelope.WriteVarInt(bytes, unchecked((ulong)id));
        return bytes.ToArray();
    }

    internal static byte[] StoredPreferences(GuildMissionPreferences? preferences)
        => preferences == null ? [] : Pb.New()
            .BytesIfNotEmpty(1, StoredIds(preferences.SuperCategoryIds))
            .BytesIfNotEmpty(2, StoredIds(preferences.Ranks)).Build();

    // Nested blocks still embedded in legacy house and raid messages.
    public static Pb GuildBlock(GuildStore.Guild guild)
        => Pb.New().Msg(1, Pb.New().Msg(3, Emblem(guild)))
            .Var(2, guild.Id).Str(3, guild.Name).Var(4, guild.Level);

    internal static Pb Emblem(GuildStore.Guild guild)
        => Pb.New().Var(1, guild.EmblemSymbol).Var(2, guild.EmblemSymbolColor)
            .Var(3, guild.EmblemBackground).Var(5, guild.EmblemSymbolRgb);

    public static GuildWeeklyResetDateResponse BuildWeeklyReset(DateTime utcNow)
        => new(NextWeeklyReset(utcNow).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));

    internal static DateTime NextWeeklyReset(DateTime utcNow)
    {
        int ahead = ((int)DayOfWeek.Tuesday - (int)utcNow.DayOfWeek + 7) % 7;
        var reset = DateTime.SpecifyKind(utcNow.Date.AddDays(ahead).AddHours(5), DateTimeKind.Utc);
        return reset > utcNow ? reset : reset.AddDays(7);
    }
}
