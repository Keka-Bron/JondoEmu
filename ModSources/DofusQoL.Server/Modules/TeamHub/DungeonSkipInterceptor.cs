using System.Collections.Concurrent;
using DofusQoL.Core;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.TeamHub;

/// <summary>
/// Non-invasive dungeon entry interceptor registered via <see cref="IPlayerActivityPolicy"/>.
/// Never blocks admission and never touches Core or Heroes code: after a Guardian Door entry
/// moves the team into room 1, it immediately redirects Leader + active Heroes to the penultimate
/// combat room when enabled on both the server and the account.
/// </summary>
internal sealed class DungeonSkipInterceptor : IPlayerActivityPolicy
{
    private readonly QoLSettings _settings;
    private readonly ServerBridge _bridge;
    private readonly TeamHubRepository _repo;
    private readonly Func<long, string?> _getAccountLanguage;
    private readonly Action<string> _log;
    private readonly ConcurrentDictionary<long, byte> _pending = new();

    public DungeonSkipInterceptor(
        QoLSettings settings,
        ServerBridge bridge,
        TeamHubRepository repo,
        Func<long, string?> getAccountLanguage,
        Action<string> log)
    {
        _settings = settings;
        _bridge = bridge;
        _repo = repo;
        _getAccountLanguage = getAccountLanguage;
        _log = log;
    }

    public bool BlocksAutomaticEncounter(long characterId, AutomaticEncounter encounter) => false;

    public Task<bool> BlocksDuelAsync(long characterId, long otherId, string language, Func<string, Task> notify)
        => Task.FromResult(false);

    public Task<bool> BlocksActivityAsync(long characterId, PlayerActivity activity, string language, Func<string, Task>? notify)
    {
        if (activity != PlayerActivity.Dungeon || characterId <= 0)
            return Task.FromResult(false);

        if (!_settings.Snapshot.EffectiveDungeonSkip)
            return Task.FromResult(false);

        var session = SessionRegistry.FindByCharacter(characterId);
        if (session == null || session.Stream == null || !session.IsInWorld || session.AccountId <= 0)
            return Task.FromResult(false);

        if (!_repo.GetDungeonSkipEnabled(session.AccountId))
            return Task.FromResult(false);

        int guardianNpcId = session.State.OpenDialogueNpcId;
        long entranceMapId = session.State.OpenDialogueMapId != 0 ? session.State.OpenDialogueMapId : session.MapId;
        if (guardianNpcId == 0 || entranceMapId <= 0)
            return Task.FromResult(false);

        if (DungeonManager.AtEntrance(entranceMapId, guardianNpcId) == null)
            return Task.FromResult(false);

        if (_pending.TryAdd(characterId, 0))
            _ = RedirectAfterDoorEntryAsync(session, entranceMapId, guardianNpcId, language);

        return Task.FromResult(false);
    }

    private async Task RedirectAfterDoorEntryAsync(GameSession session, long entranceMapId, int guardianNpcId, string sessionLanguage)
    {
        try
        {
            using var turn = await session.EnterTurnAsync().ConfigureAwait(false);

            if (!_settings.Snapshot.EffectiveDungeonSkip)
                return;

            if (!session.IsInWorld || session.Stream == null || session.AccountId <= 0 || session.State.IsInFight)
                return;

            if (!_repo.GetDungeonSkipEnabled(session.AccountId))
                return;

            long currentMapId = session.MapId;
            if (currentMapId <= 0 || currentMapId == entranceMapId)
                return;

            var dungeon = DungeonManager.AtEntrance(entranceMapId, guardianNpcId);
            if (dungeon == null || dungeon.FirstRoom != currentMapId)
                dungeon = DungeonManager.OfRoom(currentMapId);

            if (dungeon == null
                || dungeon.FirstRoom != currentMapId
                || dungeon.EntranceMapId != entranceMapId
                || (dungeon.Authored && !dungeon.KeepsADoor))
            {
                return;
            }

            long targetRoom = ResolvePenultimateRoom(dungeon);
            if (targetRoom == 0 || targetRoom == currentMapId)
                return;

            int checkCell = MapManager.GetNearestWalkableCell(targetRoom, TeleportHandler.MapCentre);
            if (checkCell < 0 || checkCell >= 560)
                return;

            var admitted = _bridge.GetCompanionsOnMap(session, currentMapId);

            // Allow late MapInformationRequest / ContextReadyRequest for room 1 so client is never disconnected.
            _bridge.AllowSupersededMapAcknowledgements(session);

            int landedCell = await _bridge.TeleportToMapAsync(session, targetRoom, TeleportHandler.MapCentre, admitted).ConfigureAwait(false);
            if (landedCell < 0)
                return;

            _bridge.SetDungeonProgressRoom(session.CharacterId, dungeon, targetRoom);
            foreach (var companion in admitted)
                _bridge.SetDungeonProgressRoom(companion.CharacterId, dungeon, targetRoom);

            int targetRoomNumber = dungeon.Rooms.IndexOf(targetRoom) + 1;
            int totalRooms = dungeon.Rooms.Count;
            string lang = _getAccountLanguage(session.AccountId) ?? sessionLanguage;
            string notice = FormatRedirectNotice(lang, dungeon.Name, targetRoomNumber, totalRooms);

            await _bridge.SendChatNoticeAsync(session, notice).ConfigureAwait(false);
            _log($"[DungeonSkip] Redirected {session.State.CharacterName} (+{admitted.Count} hero(es)) in '{dungeon.Name}' ({dungeon.Id}) from room {currentMapId} to penultimate room {targetRoom} (room {targetRoomNumber}/{totalRooms}, cell {landedCell}).");
        }
        catch (Exception ex)
        {
            _log($"[DungeonSkip] Redirect failed for character {session.CharacterId}: {ex.Message}");
        }
        finally
        {
            _pending.TryRemove(session.CharacterId, out _);
        }
    }

    internal static long ResolvePenultimateRoom(DungeonManager.Dungeon? dungeon, Func<long, bool>? mapExists = null)
    {
        if (dungeon == null || dungeon.Rooms.Count == 0 || dungeon.FirstRoom == 0)
            return 0;

        // Keep standard room 1 entry for colour-puddle dungeons (Gelexta Dimension).
        if (dungeon.Colours != null)
            return 0;

        // Keep standard room 1 entry for multi-room relic hub dungeons (e.g. Kolosso's Caverns).
        if (dungeon.Hub != null && dungeon.Hub.Then != dungeon.Hub.Room)
            return 0;

        bool hasChoiceRoom = DungeonManager.ChoiceRoom(dungeon) != 0;
        if (!hasChoiceRoom && dungeon.Rooms.Count < 3)
            return 0;
        if (hasChoiceRoom && dungeon.Rooms.Count < 2)
            return 0;

        long bossRoom = dungeon.LastRoom != 0 ? dungeon.LastRoom : dungeon.Rooms[^1];
        int bossIdx = dungeon.Rooms.IndexOf(bossRoom);
        if (bossIdx < 0)
            bossIdx = dungeon.Rooms.Count - 1;

        if (!hasChoiceRoom && bossIdx <= 1)
            return 0;
        if (hasChoiceRoom && bossIdx < 1)
            return 0;

        int startIdx = hasChoiceRoom ? bossIdx : bossIdx - 1;
        Func<long, bool> checkMap = mapExists ?? (static id => MapManager.GetMapInfo(id) != null);

        for (int i = startIdx; i >= 1; i--)
        {
            long candidate = dungeon.Rooms[i];
            if (candidate == 0 || candidate == dungeon.FirstRoom)
                continue;
            if (dungeon.EmptyRooms.Contains(candidate))
                continue;
            if (dungeon.Hub != null && dungeon.Hub.Rooms.ContainsKey(candidate))
                continue;
            if (!checkMap(candidate))
                continue;

            return candidate;
        }

        return 0;
    }

    private static string FormatRedirectNotice(string? language, string dungeonName, int roomNumber, int totalRooms)
    {
        string lang = (language ?? "").Trim().ToLowerInvariant();
        string name = string.IsNullOrWhiteSpace(dungeonName) ? "Dungeon" : dungeonName;

        return lang switch
        {
            "pt" => $"[Dofus QoL] Entrada rápida: redirecionado para a penúltima sala de {name} (sala {roomNumber} de {totalRooms}).",
            "fr" => $"[Dofus QoL] Entrée rapide : redirigé vers l'avant-dernière salle de {name} (salle {roomNumber} sur {totalRooms}).",
            "es" => $"[Dofus QoL] Entrada rápida: redirigido a la penúltima sala de {name} (sala {roomNumber} de {totalRooms}).",
            _ => $"[Dofus QoL] Quick entry: redirected to the penultimate room of {name} (room {roomNumber} of {totalRooms})."
        };
    }
}
