using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers;

/// <summary>Guira's personal fire maze; positions come from the client staging targets.</summary>
internal static class SourceMemoryFlames
{
    internal const long Map = 243531776;
    internal const string File = "maps/source_memory_flames.json";
    private sealed record Board(int ReturnCell, HashSet<int> Cells);
    private static Board? _board;
    private static readonly object Gate = new();
    internal static void Forget() { lock (Gate) _board = null; }
    private static Board Load()
    {
        lock (Gate)
        {
            if (_board != null) return _board;
            string path = Paths.ContentFile(File);
            if (!System.IO.File.Exists(path)) return _board = new(-1, []);
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
            var root = doc.RootElement;
            int reset = root.GetProperty("returnCell").GetInt32();
            var cells = root.GetProperty("cells").EnumerateArray().Select(c => c.GetInt32()).ToHashSet();
            if (!MapGeometry.IsValid(reset) || cells.Contains(reset) || cells.Any(c => !MapGeometry.IsValid(c)))
                throw new InvalidDataException("Invalid Source fire maze.");
            return _board = new(reset, cells);
        }
    }
    internal static bool Active(GameSession session)
        => session.MapId == Map && !session.State.IsInFight
            && session.State.Quests?.Active(2552) == true && !session.State.Quests.ObjectiveDone(19651);
    internal static bool IsFire(int cell) => Load().Cells.Contains(cell);
    internal static bool CanReachGuira(GameSession session)
    {
        if (!Active(session)) return true;
        var (x, y) = MapGeometry.CellToPoint(session.State.CellId);
        var (gx, gy) = MapGeometry.CellToPoint(205);
        return !IsFire(session.State.CellId) && !session.State.CrossedCells.Any(IsFire)
            && Math.Abs(x - gx) + Math.Abs(y - gy) <= 2;
    }
    internal static async Task<bool> WalkedAsync(GameSession session, long map, IReadOnlyCollection<int> crossed)
    {
        if (map != Map || !Active(session) || !crossed.Any(IsFire)) return false;
        int reset = Load().ReturnCell;
        if (!MapManager.WalkableCells.TryGetValue(Map, out var walkable) || !walkable.Contains(reset))
            throw new InvalidDataException("The Source fire maze return cell is not walkable.");
        // Client text 1779 describes being consumed and reconstituted further away.
        // No guessed HP loss, quest completion or reward is attached to the reset.
        await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage, 1779, []));
        Console.WriteLine($"[SourceMemory] Guira flames reset {session.CharacterId} from {session.State.CellId} to {reset}.");
        await TeleportHandler.ToMapAsync(session, Map, reset);
        return true;
    }
}
