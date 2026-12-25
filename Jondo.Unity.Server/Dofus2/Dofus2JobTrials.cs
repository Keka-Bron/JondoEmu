using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a teacher asks to be done against the clock before teaching a job: the fisherman's baits fetched in five
/// minutes, the hunter's gobball beaten in two. It lasts as long as the character is connected.
/// </summary>
internal static class Dofus2JobTrials
{
    private sealed class Trial
    {
        public int Job { get; init; }
        public DateTime Started { get; } = DateTime.UtcNow;
        public Dofus2Fight? Fight { get; set; }
        /// <summary>How long it took, once done.</summary>
        public TimeSpan? Took { get; set; }
    }

    private static readonly ConditionalWeakTable<Dofus2Player, Trial> _trials = [];

    private static Trial? Of(Dofus2Player player, int job) =>
        _trials.TryGetValue(player, out var trial) && trial.Job == job ? trial : null;

    public static void Start(Dofus2Player player, int job) => _trials.AddOrUpdate(player, new Trial { Job = job });

    public static bool Done(Dofus2Player player, int job) => Of(player, job)?.Took is not null;

    /// <summary>Whether the trial was done, or is still going, within that many seconds.</summary>
    public static bool Within(Dofus2Player player, int job, int seconds) =>
        Of(player, job) is { } trial && (trial.Took ?? DateTime.UtcNow - trial.Started).TotalSeconds <= seconds;

    /// <summary>The trial is a fight against one monster, in the highest grade the character's level reaches.</summary>
    public static async Task FightAsync(Dofus2Player player, int job, int monster)
    {
        if (player.Fight is not null || Dofus2Monsters.Kind(monster) is not { Grades.Count: > 0 } kind) return;
        int grade = ResourceProtectors.GradeFor(kind.Grades.Select(g => g.Level).ToList(), player.Level);
        if (Dofus2Monsters.Ambush(player.MapId, player.CellId, kind, grade) is not { } group) return;
        var trial = new Trial { Job = job };
        _trials.AddOrUpdate(player, trial);
        await Dofus2Fight.StartAsync(player, group);
        trial.Fight = player.Fight;
    }

    /// <summary>A fight is over: if it was the trial's, it was passed or it has to be asked for again.</summary>
    public static void FightOver(Dofus2Player player, Dofus2Fight fight, bool won)
    {
        if (!_trials.TryGetValue(player, out var trial) || trial.Fight != fight) return;
        if (won) trial.Took = DateTime.UtcNow - trial.Started;
        else _trials.Remove(player);
    }
}
