using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The way into other people's fights (the swords on the map, the list of fights to watch), the dungeon party
/// finder, souls, spell forgetting, notifications and reports.
/// </summary>
internal sealed class Dofus2FightOptions : IDofus2System
{
    public bool Handles(Dofus2Player player, NetworkMessage message) => message
        is MapRunningFightListRequestMessage or MapRunningFightDetailsRequestMessage or StopToListenRunningFightRequestMessage
        or GameRolePlayFreeSoulRequestMessage or ValidateSpellForgetMessage
        or NotificationResetMessage or NotificationUpdateFlagMessage
        or CharacterReportMessage or ChatMessageReportMessage
        or BasicPingMessage or BasicLatencyStatsMessage or QuestStartRequestMessage
        || Dofus2PartyFinder.Handles(message)
        || message is GameFightJoinRequestMessage && player.Fight is null;

    public Task HandleAsync(Dofus2Player player, NetworkMessage message)
    {
        switch (message)
        {
            case GameFightJoinRequestMessage join:
                return Dofus2Fight.JoinFromMapAsync(player, join.FighterId, join.FightId);
            case MapRunningFightListRequestMessage:
                return player.Connection.SendAsync(Dofus2Fight.ListOf(player.MapId));
            case MapRunningFightDetailsRequestMessage details:
                // A fight that has ended since the window opened: the list again, without it.
                return Dofus2Fight.Get(player.MapId, (int)details.FightId) is { } fight
                    ? player.Connection.SendAsync(fight.Details())
                    : player.Connection.SendAsync(Dofus2Fight.ListOf(player.MapId));
            case GameRolePlayFreeSoulRequestMessage:
                return Dofus2Souls.FreeAsync(player);
            case ValidateSpellForgetMessage forget:
                return Dofus2SpellForget.ForgetAsync(player, (int)forget.SpellId);
            case NotificationUpdateFlagMessage closed:
                Dofus2Notices.Close(player.Character.Id, (int)closed.Index);
                return Task.CompletedTask;
            case NotificationResetMessage:
                Dofus2Notices.Reset(player.Character.Id);
                return Task.CompletedTask;
            case CharacterReportMessage report:
                Dofus2Reports.Store(player, report);
                return Task.CompletedTask;
            case ChatMessageReportMessage report:
                Dofus2Reports.Store(player, report);
                return Task.CompletedTask;
            case BasicPingMessage ping:
                return player.Connection.SendAsync(new BasicPongMessage { Quiet = ping.Quiet });
            case BasicLatencyStatsMessage stats:
                Dofus2Log.Info("game", $"character {player.Character.Id}: {stats.Latency} ms over {stats.SampleCount} samples");
                return Task.CompletedTask;
            case QuestStartRequestMessage quest:
                return player.Fight is null && Dofus2Npcs.Offers(player, (int)quest.QuestId)
                    ? Dofus2Quests.StartAsync(player, (int)quest.QuestId)
                    : Task.CompletedTask;
            default:
                // Nothing is sent to who has the fights' list open, so there is nothing to stop: only the finder is left.
                return Dofus2PartyFinder.Handles(message) ? Dofus2PartyFinder.HandleAsync(player, message) : Task.CompletedTask;
        }
    }

    public async Task EnterAsync(Dofus2Player player)
    {
        await player.Connection.SendAsync(new NotificationListMessage { Flags = Dofus2Notices.Of(player.Character.Id) }, new BasicLatencyStatsRequestMessage());
        await Dofus2Souls.EnterAsync(player);
    }

    public Task MapShownAsync(Dofus2Player player)
    {
        int fights = Dofus2Fight.On(player.MapId).Count();
        return fights == 0 ? Task.CompletedTask : player.Connection.SendAsync(new MapFightCountMessage { FightCount = (uint)fights });
    }

    public void Furnish(Dofus2Player player, MapComplementaryInformationsDataMessage map) => map.Fights.AddRange(Dofus2Fight.SwordsOn(player.MapId));

    public async Task<bool> UseAsync(Dofus2Player player, int element, uint skillInstance)
    {
        int index = (int)skillInstance - element * 8 - 1;
        if (Dofus2Interactives.On(player.MapId).FirstOrDefault(e => e.Id == element) is not { } statue
            || index < 0 || index >= statue.Skills.Count || statue.Skills[index].Skill != Dofus2Souls.RiseSkill) return false;
        await player.Connection.SendAsync(new InteractiveUsedMessage
            { EntityId = (uint)player.ActorId, ElemId = (uint)element, SkillId = Dofus2Souls.RiseSkill, Duration = 0 });
        await Dofus2Souls.RiseAsync(player);
        await player.Connection.SendAsync(new InteractiveUseEndedMessage { ElemId = (uint)element, SkillId = Dofus2Souls.RiseSkill });
        return true;
    }

    public async Task ForgetAsync(Dofus2Player player)
    {
        await Dofus2PartyFinder.Forget(player);
        Dofus2Souls.Left(player);
        if (player.Fight is { } fight) await fight.KeepPlaceAsync(player);
    }
}
