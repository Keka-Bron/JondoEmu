using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.07 guilds: founding one at the temple's altar, renaming it with the potions, coming in, the guild chat and
/// the guild on the character. The members are in Dofus2GuildMembers.cs, the collectors in Dofus2TaxCollectors.cs and
/// the alignment's prisms, which stand on the maps the same way, in Dofus2Prisms.cs.
/// </summary>
internal sealed partial class Dofus2Guilds : IDofus2System
{
    private const string Tag = "guilds";

    /// <summary>The altar of the guild temple: its inner room, the burning bowl, "Use" on a "Temple of guilds".</summary>
    public const long AltarMap = 7078912;
    public const int AltarElement = 446290;
    private const int AltarType = 202, AltarSkill = 184;
    private const uint AltarSkillUid = AltarElement * 8u + 1;

    /// <summary>The stone that founds a guild, and the potions of its leader.</summary>
    public const int Guildalogem = 1575, NamePotion = 13273, OldNamePotion = 9903, EmblemPotion = 13270;
    private const int HousePotion = 8883, PaddockPotion = 9035;

    private const uint CreatorDialog = 2;

    /// <summary>The creator's window: founding, or changing the name or the shield with the potion it came from.</summary>
    private sealed record Creator(bool Name, bool Emblem, int Potion);

    private static readonly ConcurrentDictionary<Dofus2Player, Creator> Creators = new();

    /// <summary>The map a character came into the world on, until it leaves it.</summary>
    private static readonly ConcurrentDictionary<Dofus2Player, long> EntryMaps = new();

    // ----- the messages ---------------------------------------------------------------------------------------

    public bool Handles(Dofus2Player player, NetworkMessage message) => message switch
    {
        GuildCreationValidMessage or GuildModificationValidMessage or GuildModificationNameValidMessage or GuildModificationEmblemValidMessage
            or GuildInvitationMessage or GuildInvitationByNameMessage or GuildInvitationAnswerMessage
            or GuildKickRequestMessage or GuildChangeMemberParametersMessage or GuildMemberSetWarnOnConnectionMessage
            or GuildCharacsUpgradeRequestMessage or GuildSpellUpgradeRequestMessage
            or TaxCollectorHireRequestMessage or GuildFightJoinRequestMessage or GuildFightLeaveRequestMessage
            or ExchangeRequestOnTaxCollectorMessage or GameRolePlayTaxCollectorFightRequestMessage
            or PrismWorldInformationRequestMessage or PrismInfoJoinLeaveRequestMessage or PrismFightJoinLeaveRequestMessage
            or PrismFightSwapRequestMessage or PrismAttackRequestMessage or PrismUseRequestMessage
            or PrismBalanceRequestMessage or PrismCurrentBonusRequestMessage => true,
        // The estates answer for the houses and the paddocks of a guild.
        GuildGetInformationsMessage ask => ask.InfoType is not (Paddocks or Houses),
        NpcGenericActionRequestMessage act => IsCollector(act.NpcId),
        ObjectUseMessage use => Uses(player, use.ObjectUID),
        TeleportRequestMessage teleport => teleport.TeleporterType == PrismTeleporter,
        LeaveDialogRequestMessage => Creators.ContainsKey(player) || IsCollecting(player) || Flying.ContainsKey(player),
        ExchangeObjectMoveMessage or ExchangeObjectMoveKamaMessage or ExchangeObjectTransfertAllToInvMessage
            or ExchangeObjectTransfertListToInvMessage or ExchangeObjectTransfertExistingToInvMessage => IsCollecting(player),
        _ => false,
    };

    /// <summary>Whether using this object of the bag is for the guild windows to answer.</summary>
    internal static bool Uses(Dofus2Player player, long uid) => player.Inventory.Any(i => i.Uid == uid && IsOurs(i.Gid));

    private static bool IsOurs(int gid) => gid is NamePotion or OldNamePotion or EmblemPotion or HousePotion or PaddockPotion
        or PrismItem or PrismPotion || Dofus2GuildRules.IsForgetPotion(gid);

    public Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        GuildCreationValidMessage valid => FoundAsync(player, valid.GuildName, valid.GuildEmblem),
        GuildModificationValidMessage valid => ModifyAsync(player, valid.GuildName, valid.GuildEmblem),
        GuildModificationNameValidMessage valid => ModifyAsync(player, valid.GuildName, null),
        GuildModificationEmblemValidMessage valid => ModifyAsync(player, null, valid.GuildEmblem),
        GuildInvitationMessage ask => InviteAsync(player, Dofus2World.Online.FirstOrDefault(p => p.ActorId == ask.TargetId)),
        GuildInvitationByNameMessage ask => InviteAsync(player, Dofus2World.Named(ask.Name)),
        GuildInvitationAnswerMessage answer => AnswerAsync(player, answer.Accept),
        GuildGetInformationsMessage ask => InformAsync(player, ask.InfoType),
        GuildKickRequestMessage kick => KickAsync(player, Dofus2Ids.CharacterOf(kick.KickedId)),
        GuildChangeMemberParametersMessage change => ChangeAsync(player, change),
        GuildMemberSetWarnOnConnectionMessage warn => SetWarnedAsync(player, warn.Enable),
        GuildCharacsUpgradeRequestMessage up => UpgradeAsync(player, g => Dofus2GuildRules.Upgrade(g, (int)up.CharaTypeTarget)),
        GuildSpellUpgradeRequestMessage up => UpgradeAsync(player, g => Dofus2GuildRules.UpgradeSpell(g, (int)up.SpellId)),
        TaxCollectorHireRequestMessage => HireAsync(player),
        GuildFightTakePlaceRequestMessage take => JoinDefenceAsync(player, take.TaxCollectorId, Dofus2Ids.CharacterOf(take.ReplacedCharacterId)),
        GuildFightJoinRequestMessage join => JoinDefenceAsync(player, join.TaxCollectorId, 0),
        GuildFightLeaveRequestMessage leave => LeaveDefenceAsync(player, leave.TaxCollectorId, Dofus2Ids.CharacterOf(leave.CharacterId)),
        ExchangeRequestOnTaxCollectorMessage ask => CollectAsync(player, ask.TaxCollectorId),
        GameRolePlayTaxCollectorFightRequestMessage ask => AttackCollectorAsync(player, ask.TaxCollectorId),
        NpcGenericActionRequestMessage act => TalkAsync(player, act.NpcId),
        ExchangeObjectMoveMessage move => TakeAsync(player, move.Quantity < 0 ? [(move.ObjectUID, -move.Quantity)] : []),
        ExchangeObjectMoveKamaMessage move => TakeKamasAsync(player, -(long)move.Quantity),
        ExchangeObjectTransfertAllToInvMessage => TakeAsync(player, null),
        ExchangeObjectTransfertListToInvMessage some => TakeAsync(player, some.Ids.Select(i => ((long)i, int.MaxValue)).ToList()),
        ExchangeObjectTransfertExistingToInvMessage => TakeAsync(player, null, onlyKnown: true),
        ObjectUseMessage use => UseItemAsync(player, use.ObjectUID),
        LeaveDialogRequestMessage => LeaveDialogAsync(player),
        PrismWorldInformationRequestMessage ask => ask.Join ? SendConquestAsync(player) : Task.CompletedTask,
        PrismInfoJoinLeaveRequestMessage ask => PrismInfoAsync(player, ask.Join),
        PrismFightJoinLeaveRequestMessage ask => PrismJoinAsync(player, ask.Join),
        PrismFightSwapRequestMessage swap => PrismSwapAsync(player, swap.TargetId),
        PrismAttackRequestMessage => AttackPrismAsync(player),
        PrismUseRequestMessage => UsePrismAsync(player),
        TeleportRequestMessage teleport => FlyAsync(player, teleport.MapId),
        PrismBalanceRequestMessage => SendBalanceAsync(player),
        PrismCurrentBonusRequestMessage => SendBonusAsync(player),
        _ => Task.CompletedTask,
    };

    // ----- coming, going and being seen -----------------------------------------------------------------------

    public async Task EnterAsync(Dofus2Player player)
    {
        Prepare();
        EntryMaps[player] = player.MapId;
        await player.Connection.SendAsync(SidesOf());
        await TellSiegesAsync(player);
        if (Dofus2GuildStore.Member(player.Character.Id) is not { } member || Dofus2GuildStore.Guild(member.GuildId) is not { } guild) return;
        await player.Connection.SendAsync(MembershipOf(guild, member), new GuildMemberWarnOnConnectionStateMessage { Enable = member.Warned });
        await SayPresenceAsync(player, guild.Id, online: true);
    }

    private static async Task SayPresenceAsync(Dofus2Player player, long guildId, bool online)
    {
        foreach (var other in OnlineMembers(guildId).Where(p => p != player))
        {
            await other.Connection.SendAsync(new GuildMemberOnlineStatusMessage { MemberId = (uint)player.ActorId, Online = online });
            if (online && Dofus2GuildStore.Member(other.Character.Id) is { Warned: true })
                await other.Connection.SendAsync(Line(0, 224, player.Character.Name));
        }
    }

    public async Task LeaveMapAsync(Dofus2Player player)
    {
        EntryMaps.TryRemove(player, out _);
        await LeaveForFightAsync(player);
    }

    /// <summary>The map it came into the world on is still that one after a fight.</summary>
    public async Task LeaveForFightAsync(Dofus2Player player)
    {
        Creators.TryRemove(player, out _);
        Flying.TryRemove(player, out _);
        await EndCollectingAsync(player);
    }

    public async Task ForgetAsync(Dofus2Player player)
    {
        await LeaveMapAsync(player);
        await ForgetInvitationsAsync(player);
        await ForgetDefencesAsync(player);
        if (Dofus2GuildStore.Member(player.Character.Id) is not { } member) return;
        member.LastSeen = DateTime.UtcNow;
        Dofus2GuildStore.Save(member);
        await SayPresenceAsync(player, member.GuildId, online: false);
    }

    /// <summary>A deleted character leaves its guild; the leader's place goes to the next in rank.</summary>
    public static Task CharacterDeletedAsync(long characterId) =>
        Dofus2GuildStore.Member(characterId) is { } member ? RemoveMemberAsync(member, kicked: false) : Task.CompletedTask;

    public void Dress(Dofus2Player player, GameRolePlayCharacterInformations actor)
    {
        if (Dofus2GuildStore.GuildOf(player.Character.Id) is not { } guild || actor.HumanoidInfo is not HumanInformations human) return;
        actor.HumanoidInfo = new HumanWithGuildInformations
        {
            FollowingCharactersLook = human.FollowingCharactersLook, EmoteId = human.EmoteId, EmoteStartTime = human.EmoteStartTime,
            Restrictions = human.Restrictions, TitleId = human.TitleId, TitleParam = human.TitleParam, GuildInformations = guild.Informations,
        };
    }

    public IEnumerable<GameRolePlayActorInformations> ActorsOn(long mapId)
    {
        if (Dofus2GuildStore.CollectorOn(mapId) is { } collector && !InFight(collector) && ActorOf(collector) is { } actor) yield return actor;
        if (Dofus2GuildStore.PrismIn(Dofus2Maps.SubAreaOf(mapId)) is { } prism && prism.MapId == mapId && !InFight(prism)) yield return ActorOf(prism);
    }

    public void Furnish(Dofus2Player player, MapComplementaryInformationsDataMessage map)
    {
        if (Dofus2GuildStore.PrismIn((int)map.SubAreaId) is { } prism) map.SubareaAlignmentSide = prism.Side;
        if (map.MapId != AltarMap) return;
        map.InteractiveElements.RemoveAll(e => e.ElementId == AltarElement);
        map.InteractiveElements.Add(new InteractiveElement
        {
            ElementId = AltarElement, ElementTypeId = AltarType, EnabledSkills = [new InteractiveElementSkill { SkillId = AltarSkill, SkillInstanceUid = AltarSkillUid }],
        });
    }

    // ----- helpers --------------------------------------------------------------------------------------------

    /// <summary>A line of the client's InfoMessages.d2o: 0 information, 1 error.</summary>
    private static TextInformationMessage Line(int type, int id, params string[] parameters) =>
        new() { MsgType = (uint)type, MsgId = (uint)id, Parameters = [.. parameters] };

    private static Task SayAsync(Dofus2Player player, int type, int id, params string[] parameters) => player.Connection.SendAsync(Line(type, id, parameters));

    public static IEnumerable<Dofus2Player> OnlineMembers(long guildId) =>
        Dofus2World.Online.Where(p => Dofus2GuildStore.Member(p.Character.Id)?.GuildId == guildId);

    /// <summary>To every connected member. The houses and paddocks can tell the guild their news with it.</summary>
    public static async Task ToGuildAsync(long guildId, params NetworkMessage[] messages)
    {
        foreach (var member in OnlineMembers(guildId).ToList()) await member.Connection.SendAsync(messages);
    }

    private static GuildMembershipMessage MembershipOf(Dofus2Guild guild, Dofus2GuildMember member) =>
        new() { GuildInfo = guild.Informations, MemberRights = member.Rights, Enabled = true };

    private static bool IsBusy(Dofus2Player p) =>
        !p.InWorld || p.Fight is not null || p.Dialog != 0 || Dofus2Duels.Busy(p) || Dofus2Trades.Busy(p);

    /// <summary>Takes kamas from the purse and shows it; false when there are not enough.</summary>
    private static async Task<bool> PayAsync(Dofus2Player player, long cost)
    {
        var purse = Dofus2Ledger.Together(() => player.Progress.Kamas < cost ? null : Dofus2Commerce.Pay(player, -cost), player);
        if (purse is null)
        {
            await SayAsync(player, 1, 82);
            return false;
        }
        await player.Connection.SendAsync(purse, Line(0, 46, $"{cost}"));
        return true;
    }

    private static volatile bool _ready;
    private static readonly object Preparing = new();

    /// <summary>What the client knows of guilds, collectors and territories, read at the first need of it.</summary>
    internal static void Prepare()
    {
        if (_ready || Dofus2Maps.FindClient() is not { } client) return;
        // Two characters may be the first to come in, and at once.
        lock (Preparing)
        {
            if (_ready) return;
            Dofus2GuildRules.Open(client);
            Dofus2Territories.Open(client);
            _ready = true;
        }
    }

    // ----- the altar and the creator --------------------------------------------------------------------------

    public async Task<bool> UseAsync(Dofus2Player player, int element, uint skillInstance)
    {
        if (player.MapId != AltarMap || element != AltarElement) return false;
        await player.Connection.SendAsync(
            new InteractiveUsedMessage { EntityId = (uint)player.ActorId, ElemId = AltarElement, SkillId = AltarSkill, Duration = 0 },
            new InteractiveUseEndedMessage { ElemId = AltarElement, SkillId = AltarSkill });
        if (IsBusy(player)) return true;
        uint refusal = Dofus2GuildStore.GuildOf(player.Character.Id) is not null ? Dofus2GuildRules.AlreadyInGuild
            : player.Inventory.All(i => i.Gid != Guildalogem) ? Dofus2GuildRules.Unmet : 0;
        if (refusal != 0)
        {
            await player.Connection.SendAsync(new GuildCreationResultMessage { Result = refusal });
            return true;
        }
        Creators[player] = new Creator(true, true, Guildalogem);
        player.Dialog = CreatorDialog;
        await player.Connection.SendAsync(new GuildCreationStartedMessage());
        return true;
    }

    private static async Task LeaveDialogAsync(Dofus2Player player)
    {
        if (IsCollecting(player))
        {
            await EndCollectingAsync(player);
            return;
        }
        uint dialog = player.Dialog;
        Creators.TryRemove(player, out _);
        Flying.TryRemove(player, out _);
        player.Dialog = 0;
        await player.Connection.SendAsync(new LeaveDialogMessage { DialogType = dialog });
    }

    private static async Task FoundAsync(Dofus2Player player, string name, GuildEmblem emblem)
    {
        if (!Creators.TryGetValue(player, out var creator) || creator.Potion != Guildalogem) return;
        var gem = player.Inventory.FirstOrDefault(i => i.Gid == Guildalogem);
        uint result = Dofus2GuildStore.GuildOf(player.Character.Id) is not null ? Dofus2GuildRules.AlreadyInGuild
            : gem is null ? Dofus2GuildRules.Unmet
            : Dofus2GuildRules.Check(name, emblem);
        var messages = new List<NetworkMessage>();
        // The guild and the gem it costs: both or none.
        var guild = result != Dofus2GuildRules.Ok ? null : Dofus2Ledger.Together(() =>
        {
            if (!player.Inventory.Contains(gem!) || Dofus2GuildStore.Create(name, emblem, player.Character.Id) is not { } founded) return null;
            Dofus2Inventory.Take(player, gem!, 1, messages);
            return founded;
        }, player);
        if (result == Dofus2GuildRules.Ok && guild is null) result = Dofus2GuildRules.NameTaken;
        if (guild is null)
        {
            await player.Connection.SendAsync(new GuildCreationResultMessage { Result = result });
            return;
        }
        CloseCreator(player);
        await Dofus2Inventory.LostAsync(player, gem!, false, default, messages);
        var member = Dofus2GuildStore.Member(player.Character.Id)!;
        await player.Connection.SendAsync(new GuildCreationResultMessage { Result = result },
            new GuildJoinedMessage { GuildInfo = guild.Informations, MemberRights = member.Rights, Enabled = true },
            new GuildMemberWarnOnConnectionStateMessage { Enable = member.Warned });
        await Dofus2World.ShowAgainAsync(player);
        Dofus2Log.Info(Tag, $"guild {guild.Id} founded");
    }

    private static void CloseCreator(Dofus2Player player)
    {
        Creators.TryRemove(player, out _);
        if (player.Dialog == CreatorDialog) player.Dialog = 0;
    }

    private static async Task ModifyAsync(Dofus2Player player, string? name, GuildEmblem? emblem)
    {
        if (!Creators.TryGetValue(player, out var creator) || creator.Potion == Guildalogem) return;
        if (!creator.Name) name = null;
        if (!creator.Emblem) emblem = null;
        if (name is null && emblem is null) return;
        var potion = player.Inventory.FirstOrDefault(i => i.Gid == creator.Potion);
        var guild = Dofus2GuildStore.GuildOf(player.Character.Id);
        uint result = guild is null || potion is null || Dofus2GuildStore.Member(player.Character.Id)!.Rank != Dofus2GuildRules.LeaderRank
            ? Dofus2GuildRules.Unmet : Dofus2GuildRules.Check(name, emblem, guild.Id);
        if (result != Dofus2GuildRules.Ok)
        {
            await player.Connection.SendAsync(new GuildCreationResultMessage { Result = result });
            return;
        }
        CloseCreator(player);
        var messages = new List<NetworkMessage>();
        Dofus2Ledger.Together(() =>
        {
            Dofus2Inventory.Take(player, potion!, 1, messages);
            Dofus2GuildStore.Keep(guild!);
            if (name is not null) guild!.Name = name;
            if (emblem is not null)
            {
                guild!.SymbolShape = emblem.SymbolShape; guild.SymbolColor = emblem.SymbolColor;
                guild.BackgroundShape = emblem.BackgroundShape; guild.BackgroundColor = emblem.BackgroundColor;
            }
            Dofus2GuildStore.Save(guild!);
        }, player);
        await Dofus2Inventory.LostAsync(player, potion!, false, default, messages);
        await player.Connection.SendAsync(new GuildCreationResultMessage { Result = result });
        foreach (var online in OnlineMembers(guild!.Id).ToList())
        {
            await online.Connection.SendAsync(MembershipOf(guild, Dofus2GuildStore.Member(online.Character.Id)!));
            await Dofus2World.ShowAgainAsync(online);
        }
        foreach (var collector in Dofus2GuildStore.CollectorsOf(guild.Id)) await ShowCollectorAsync(collector);
    }

    // ----- the items ------------------------------------------------------------------------------------------

    private static async Task UseItemAsync(Dofus2Player player, long uid)
    {
        if (player.Inventory.FirstOrDefault(i => i.Uid == uid) is not { } item || player.Fight is not null) return;
        if (item.Gid == PrismItem) { await PlacePrismAsync(player, item); return; }
        if (item.Gid == PrismPotion) { await RecallAsync(player, item); return; }
        if (Dofus2GuildStore.GuildOf(player.Character.Id) is not { } guild) { await SayAsync(player, 1, 135); return; }
        if (item.Gid is HousePotion or PaddockPotion)
        {
            // The potion opens the guild's list of houses or of paddocks; the teleport asked from there spends it.
            await player.Connection.SendAsync(new GuildUIOpenedMessage { Type = item.Gid == HousePotion ? 1u : 2u });
            return;
        }
        if (Dofus2GuildStore.Member(player.Character.Id)!.Rank != Dofus2GuildRules.LeaderRank) { await SayAsync(player, 1, 101); return; }
        if (Dofus2GuildRules.IsForgetPotion(item.Gid))
        {
            var messages = new List<NetworkMessage>();
            bool forgot = Dofus2Ledger.Together(() =>
            {
                Dofus2GuildStore.Keep(guild);
                if (!Dofus2GuildRules.Forget(guild, item.Gid)) return false;
                Dofus2GuildStore.Save(guild);
                Dofus2Inventory.Take(player, item, 1, messages);
                return true;
            }, player);
            if (!forgot) { await SayAsync(player, 1, 34); return; }
            await Dofus2Inventory.LostAsync(player, item, false, default, messages);
            await ToGuildAsync(guild.Id, BoostsOf(guild));
            return;
        }
        if (IsBusy(player)) return;
        bool emblem = item.Gid == EmblemPotion;
        Creators[player] = new Creator(!emblem, emblem, item.Gid);
        player.Dialog = CreatorDialog;
        await player.Connection.SendAsync(new GuildModificationStartedMessage { CanChangeName = !emblem, CanChangeEmblem = emblem });
    }
}
