using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What the estates need to know of a guild.</summary>
internal sealed record EstateGuild(long Id, string Name, int Level, GuildEmblem Emblem)
{
    public GuildInformations Informations => new() { GuildId = (uint)Id, GuildName = Name, GuildEmblem = Emblem };
}

/// <summary>What a member may do in the guild's paddocks.</summary>
[Flags]
internal enum PaddockRights { None = 0, Use = 1, Organize = 2, TakeOthersMounts = 4, Leader = 8 }

/// <summary>The guilds as the estates see them: the 2.07 guilds and the rights their window gives.</summary>
internal static class Dofus2EstateGuilds
{
    public const int LevelsPerEstate = 10;

    public static Func<long, EstateGuild?> Of { get; set; } = character => From(Dofus2GuildStore.GuildOf(character));
    public static Func<long, EstateGuild?> ById { get; set; } = id => From(Dofus2GuildStore.Guild(id));
    public static Func<long, IEnumerable<long>> Members { get; set; } = id => Dofus2GuildStore.Members(id).Select(m => m.CharacterId);
    public static Func<long, PaddockRights> RightsOf { get; set; } = character => Dofus2GuildStore.Member(character) is not { } member
        ? PaddockRights.None
        : (member.May(Dofus2GuildRules.UsePaddocks) ? PaddockRights.Use : 0)
          | (member.May(Dofus2GuildRules.OrganizePaddocks) ? PaddockRights.Organize : 0)
          | (member.May(Dofus2GuildRules.TakeOthersMounts) ? PaddockRights.TakeOthersMounts : 0)
          | (member.May(Dofus2GuildRules.Boss) ? PaddockRights.Leader : 0);

    private static EstateGuild? From(Dofus2Guild? guild) =>
        guild is null ? null : new EstateGuild(guild.Id, guild.Name, guild.Level, guild.Emblem);

    /// <summary>The connected members of a guild.</summary>
    public static IEnumerable<Dofus2Player> Online(long guildId)
    {
        var members = Members(guildId).ToHashSet();
        return Dofus2World.Online.Where(p => members.Contains(p.Character.Id)).ToList();
    }
}

/// <summary>Where the money of a sale and what was left in a sold house's chests go: the bank of the owner's account.</summary>
internal static class Dofus2EstateBank
{
    public static NetworkMessage Pay(long account, long kamas) => Dofus2Bank.Credit(account, kamas);

    public static NetworkMessage Store(long account, Dofus2Item item, int quantity) => Dofus2Bank.Store(account, item, quantity);

    /// <summary>Tells whoever has that bank open, once the move is done.</summary>
    public static async Task ShowAsync(long account, IEnumerable<NetworkMessage> arrived)
    {
        foreach (var message in arrived) await Dofus2Bank.ShowAsync(account, message);
    }
}
