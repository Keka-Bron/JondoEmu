using DofusQoL.Core;
using DofusQoL.Modules.TeamHub;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.UniversalWorkbench;

internal sealed class UniversalWorkbenchService
{
    private readonly QoLSettings _settings;
    private readonly ServerBridge _bridge;
    private readonly TeamHubRepository _repo;
    private readonly UniversalWorkbenchManager _manager;
    private readonly Action<string> _log;

    public UniversalWorkbenchService(
        QoLSettings settings,
        ServerBridge bridge,
        TeamHubRepository repo,
        UniversalWorkbenchManager manager,
        Action<string> log)
    {
        _settings = settings;
        _bridge = bridge;
        _repo = repo;
        _manager = manager;
        _log = log;
    }

    public ServerModControlResponse Poll(long accountId)
    {
        var flags = _settings.Snapshot;
        bool serverEnabled = flags.EffectiveUniversalWorkbench;
        bool accountEnabled = accountId > 0 && _repo.GetUniversalWorkbenchEnabled(accountId);
        bool active = serverEnabled && accountEnabled;

        var master = accountId > 0 ? _bridge.FindMasterSession(accountId) : null;
        if (master == null || master.Stream == null || !master.IsInWorld)
        {
            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                enabled = active,
                inHavenBag = false,
                inFight = false,
                havenEditing = false,
                hasWorkshopOpen = false,
                triggered = false
            });
        }

        bool inFight = master.State.IsInFight || master.State.FightId != 0;
        bool inHavenBag = !inFight && Merkasako.IsHavenBag(master.MapId);
        bool havenEditing = master.State.IsHavenBagEditing;
        bool hasWorkshopOpen = master.State.Workshop != null;

        bool triggered = _manager.TryConsumeTrigger(master.CharacterId);
        if (triggered && active && inHavenBag && !havenEditing)
        {
            var lottery = Lottery.Of(master.MapId);
            if (lottery.Id != 0)
            {
                var stations = _bridge.AsSession(master, () => UniversalWorkbenchCatalog.GetFunctionalStations(master));
                return QoLProtocol.JsonReply(200, new
                {
                    ok = true,
                    enabled = true,
                    inHavenBag = true,
                    inFight = false,
                    havenEditing = false,
                    hasWorkshopOpen,
                    triggered = true,
                    elementId = lottery.Id,
                    stations
                });
            }
        }
        else if (triggered && !active && inHavenBag)
        {
            // If another account kept the global interceptor active while this account disabled it,
            // fall back cleanly to the native lottery machine behavior.
            var lottery = Lottery.Of(master.MapId);
            if (lottery.Id != 0)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var turn = await master.EnterTurnAsync().ConfigureAwait(false);
                        if (!master.IsInWorld || master.Stream == null || master.State.IsInFight || !Merkasako.IsHavenBag(master.MapId))
                            return;
                        await LotteryHandler.DrawAsync(master, lottery.Id, Lottery.Skill).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _log($"[UniversalWorkbench] Lottery fallback error: {ex.Message}");
                    }
                });
            }
        }

        return QoLProtocol.JsonReply(200, new
        {
            ok = true,
            enabled = active,
            inHavenBag,
            inFight,
            havenEditing,
            hasWorkshopOpen,
            triggered = false
        });
    }

    public ServerModControlResponse GetCatalog(long accountId)
    {
        var flags = _settings.Snapshot;
        bool active = flags.EffectiveUniversalWorkbench && accountId > 0 && _repo.GetUniversalWorkbenchEnabled(accountId);
        if (!flags.EffectiveUniversalWorkbench)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        bool inFight = master != null && (master.State.IsInFight || master.State.FightId != 0);
        bool inHavenBag = master != null && master.IsInWorld && !inFight && Merkasako.IsHavenBag(master.MapId);

        var stations = master != null
            ? _bridge.AsSession(master, () => UniversalWorkbenchCatalog.GetFunctionalStations(master))
            : UniversalWorkbenchCatalog.GetFunctionalStations(null);

        return QoLProtocol.JsonReply(200, new
        {
            ok = true,
            enabled = active,
            inHavenBag,
            inFight,
            stations
        });
    }

    public async Task<ServerModControlResponse> OpenWorkshopAsync(long accountId, int skillId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUniversalWorkbench || !_repo.GetUniversalWorkbenchEnabled(accountId))
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (skillId <= 0 || !UniversalWorkbenchCatalog.IsSupportedSkill(skillId))
            return QoLProtocol.ErrorReply(400, "dofus_qol.workbench.error.invalid_station");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null || master.Stream == null)
            return QoLProtocol.ErrorReply(404, "dofus_qol.error.not_in_world");

        using var turn = await master.EnterTurnAsync().ConfigureAwait(false);
        using var ctx = SessionContext.Push(master);

        flags = _settings.Snapshot;
        if (!flags.EffectiveUniversalWorkbench || !_repo.GetUniversalWorkbenchEnabled(accountId))
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (!master.IsInWorld || master.Stream == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (master.State.IsInFight || master.State.FightId != 0)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

        if (!Merkasako.IsHavenBag(master.MapId))
            return QoLProtocol.ErrorReply(409, "dofus_qol.workbench.error.not_in_haven_bag");

        if (master.State.IsHavenBagEditing)
            return QoLProtocol.ErrorReply(409, "dofus_qol.workbench.error.haven_editing");

        if (master.State.Commission != null
            || master.State.Trade != null
            || master.State.Barter != null
            || master.State.Marketplace != null
            || _bridge.HasOpenTravelWindow(master)
            || (master.State.BankMapId != 0 && master.State.BankMapId == master.MapId))
        {
            return QoLProtocol.ErrorReply(409, "dofus_qol.workbench.error.busy_exchange");
        }

        if (master.State.IsChestOpen)
            await ChestHandler.CloseAsync(master).ConfigureAwait(false);

        if (master.State.Workshop != null)
            await WorkshopHandler.CloseAsync(master).ConfigureAwait(false);

        var lottery = Lottery.Of(master.MapId);
        if (lottery.Id == 0)
            return QoLProtocol.ErrorReply(409, "dofus_qol.workbench.error.not_in_haven_bag");

        await WorkshopHandler.OpenAsync(master, lottery.Id, skillId).ConfigureAwait(false);

        if (master.State.Workshop == null || master.State.Workshop.SkillId != skillId)
            return QoLProtocol.ErrorReply(409, "dofus_qol.workbench.error.open_failed");

        _log($"[UniversalWorkbench] Opened skill {skillId} for {master.State.CharacterName} (map {master.MapId}, element {lottery.Id}).");
        return QoLProtocol.OkMessage("dofus_qol.workbench.opened");
    }
}
