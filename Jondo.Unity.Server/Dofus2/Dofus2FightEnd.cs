using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The fight is decided, and the blow that decided it is still to be seen. A client plays what it is told one sequence
/// after the other and only acknowledges those of its own character; the end of the fight cuts whatever it has not
/// played. So each one is given an empty sequence of its own after all the rest, and its results on the acknowledgement
/// of that one: whatever the last blow was (a cast, a bomb, a glyph, a monster's), it has been shown by then.
/// </summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>
    /// A client that has not said it is through by then has its results all the same. A monster's whole turn is played in
    /// one go and shown a second and a half a spell, so that the last of its blows may take long to be seen.
    /// </summary>
    internal static TimeSpan LongestBlowByDefault { get; set; } = TimeSpan.FromSeconds(20);

    internal TimeSpan LongestBlow { get; set; } = LongestBlowByDefault;

    /// <summary>The number of the damage is still rising when a client says that it is through: so long before the results cover it.</summary>
    internal static TimeSpan BreathByDefault { get; set; } = TimeSpan.FromMilliseconds(700);

    internal TimeSpan Breath { get; set; } = BreathByDefault;

    /// <summary>The players whose client still shows the last blow, and the action it will acknowledge when it is through.</summary>
    private readonly Dictionary<Dofus2Player, int> _playing = [];

    /// <summary>The players that are still to have their results, and those results.</summary>
    private readonly List<(Dofus2Fighter Human, bool Won, (long Experience, int Levels, Dictionary<int, int> Loot) Outcome)> _leaving = [];
    private GameFightEndMessage? _results;

    private async Task EndAsync()
    {
        if (_phase is Phase.Ending or Phase.Ended) return;
        bool begun = _phase != Phase.Placement;
        _phase = Phase.Ending;
        // Before the fight has begun a client plays no sequence, and the players the server plays by itself have nothing to show.
        foreach (var player in Present.Select(h => h.Player!).Concat(Watching).Where(p => begun && !p.Connection.Simulated).ToList())
        {
            int action = NextAction();
            _playing[player] = action;
            await player.Connection.SendAsync(
                new SequenceStartMessage { SequenceType = SpellSequence, AuthorId = player.ActorId },
                new SequenceEndMessage { ActionId = (uint)action, AuthorId = player.ActorId, SequenceType = SpellSequence });
        }
        if (_playing.Count == 0)
        {
            await EndedAsync();
            return;
        }
        Later(LongestBlow, () =>
        {
            _playing.Clear();
            return EndedAsync();
        });
    }

    /// <summary>A client has played a sequence of its character. It may be one from before the last blow: that is not the end yet.</summary>
    private async Task PlayedAsync(Dofus2Player player, GameActionAcknowledgementMessage played)
    {
        if (!_playing.TryGetValue(player, out int action) || played.ActionId != action) return;
        if (Breath == TimeSpan.Zero) await ThroughAsync();
        else Later(Breath, ThroughAsync);

        Task ThroughAsync()
        {
            _playing.Remove(player);
            return EndedAsync();
        }
    }

    /// <summary>The results to everybody who has seen it all. What fails for one does not leave the others in a fight that is over.</summary>
    private async Task LetOutAsync()
    {
        foreach (var gone in _leaving.Where(l => !_playing.ContainsKey(l.Human.Player!)).ToList())
        {
            _leaving.Remove(gone);
            await EndingAsync($"the way out of actor {gone.Human.Id}", () => SettleAsync(gone.Human, gone.Won, _results!, gone.Outcome));
        }
        await EndingAsync("its audience", () => EndWatchingAsync(_results!));
    }
}
