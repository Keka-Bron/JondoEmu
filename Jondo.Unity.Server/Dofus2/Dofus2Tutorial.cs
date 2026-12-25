using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.x client's tutorial: quest 489 on three platforms of its own subarea. The client validates by itself the steps
/// it can see (walking, equipping, the moves of a fight); talking, changing map and winning are the server's. The
/// platforms where a fight is won have a second map for afterwards.
/// </summary>
internal static class Dofus2Tutorial
{
    public const int QuestId = 489;
    private const int SubArea = 536;

    private const long First = 81002496, SecondBefore = 81003520, SecondAfter = 81003522, ThirdBefore = 81004544, ThirdAfter = 81004546;

    // The quest's steps the server acts on, from the client's Quests.d2o.
    private const int StepChangeMap = 1045, StepStartFight = 1046, StepWin = 1051, StepTalkAgain = 1052, StepEquipAll = 1060,
                      StepFindBoss = 1053, StepKillBoss = 1061, StepSuccess = 1059;

    /// <summary>The objectives the client announces: its tutorial module watches for them.</summary>
    private static readonly HashSet<int> ClientObjectives = [3499, 3502, 3504, 3507, 3508, 3509, 3510, 3530, 3513];

    /// <summary>The practice dummy of the second platform and the boss of the third, each on its own cell.</summary>
    private static readonly Dictionary<long, (int Monster, int Cell)> Foes = new()
    {
        [SecondBefore] = (2785, 272),
        [ThirdBefore] = (2781, 330),
    };

    /// <summary>Where a character stands when it arrives on each map.</summary>
    internal static readonly Dictionary<long, int> Arrival = new()
    {
        [First] = 285, [SecondBefore] = 184, [SecondAfter] = 255, [ThirdBefore] = 184, [ThirdAfter] = 254,
    };

    public static bool Is(long mapId) => Dofus2Maps.SubAreaOf(mapId) == SubArea;

    /// <summary>The group that waits on a platform, always the same one: several characters may fight it at once.</summary>
    public static (int Monster, int Cell)? FoeOn(long mapId) => Foes.TryGetValue(mapId, out var foe) ? foe : null;

    /// <summary>The objectives of the quest that the client may announce as done.</summary>
    public static Task ValidateAsync(Dofus2Player player, int questId, int objectiveId) =>
        questId == QuestId && ClientObjectives.Contains(objectiveId)
            ? Dofus2Quests.ValidateObjectiveAsync(player, questId, objectiveId)
            : Task.CompletedTask;

    /// <summary>The map a character goes on with, after the step it is on.</summary>
    public static long MapOf(int step) => step switch
    {
        >= StepStartFight and <= StepWin => SecondBefore,
        StepTalkAgain or StepEquipAll or StepFindBoss => SecondAfter,
        StepKillBoss => ThirdBefore,
        StepSuccess => ThirdAfter,
        _ => First,
    };

    /// <summary>"Back to the tutorial": the quest starts if it had not, and the character goes where it left it.</summary>
    public static async Task ReturnAsync(Dofus2Player player)
    {
        if (player.Fight is not null || Dofus2Quests.IsFinished(player, QuestId)) return;
        if (Dofus2Quests.CanStart(player, QuestId)) await Dofus2Quests.StartAsync(player, QuestId);
        await GoAsync(player, MapOf(Dofus2Quests.StepOf(player, QuestId)));
    }

    /// <summary>A new character that chose the tutorial comes into the world on its first platform.</summary>
    public static void BeginAt(Dofus2Player player)
    {
        if (!Dofus2Quests.CanStart(player, QuestId)) return;
        player.MapId = First;
        player.CellId = Arrival[First];
        Dofus2World.Save(player);
    }

    /// <summary>Coming into the world on a platform with the quest not yet taken starts it.</summary>
    public static Task EnterAsync(Dofus2Player player) =>
        Is(player.MapId) && player.Fight is null && Dofus2Quests.CanStart(player, QuestId)
            ? Dofus2Quests.StartAsync(player, QuestId)
            : Task.CompletedTask;

    /// <summary>Out of the tutorial, to where characters start.</summary>
    public static Task QuitAsync(Dofus2Player player) =>
        player.Fight is not null || !Is(player.MapId)
            ? Task.CompletedTask
            : Dofus2World.TeleportAsync(player, Dofus2Maps.Start.MapId, Dofus2Maps.Start.CellId);

    /// <summary>
    /// The way from one platform to the next. The client's files link their edges to a strip of scenery, and what
    /// comes next depends on the tutorial. False when the edge leads nowhere special.
    /// </summary>
    public static async Task<bool> CrossAsync(Dofus2Player player)
    {
        switch (player.MapId)
        {
            case First:
                await GoAsync(player, SecondBefore);
                await Dofus2Quests.CompleteThroughAsync(player, QuestId, StepChangeMap);
                return true;
            case SecondAfter:
                await GoAsync(player, ThirdBefore);
                await Dofus2Quests.CompleteThroughAsync(player, QuestId, StepEquipAll);
                return true;
            default:
                return false;
        }
    }

    private static Task GoAsync(Dofus2Player player, long mapId) => Dofus2World.TeleportAsync(player, mapId, Arrival[mapId]);

    /// <summary>A won fight leaves the character on the platform's second map.</summary>
    public static void MoveAfterWin(Dofus2Player player, long mapId)
    {
        long next = mapId switch { SecondBefore => SecondAfter, ThirdBefore => ThirdAfter, _ => 0 };
        if (next == 0) return;
        player.MapId = next;
        player.CellId = Arrival[next];
        Dofus2World.Save(player);
    }

    /// <summary>
    /// The steps a won fight proves: a foe that falls on the first turn leaves the ones about moving or passing undone.
    /// </summary>
    public static Task WonAsync(Dofus2Player player, long mapId) => mapId switch
    {
        SecondBefore => Dofus2Quests.CompleteThroughAsync(player, QuestId, StepWin),
        ThirdBefore => Dofus2Quests.CompleteThroughAsync(player, QuestId, StepKillBoss),
        _ => Task.CompletedTask,
    };
}
