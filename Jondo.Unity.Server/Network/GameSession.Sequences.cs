using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Network
{
    /// <summary>
    /// The sequences of a fight as this client is told them: a sequence that brings it nothing is not told at all.
    /// </summary>
    /// <remarks>
    /// A fight opens a sequence for everybody, and part of what goes inside is only for some: a fighter's points
    /// for those who fight, a trap for its side, a bar for its owner. The rest were left with a start and an end
    /// and nothing between, and the client (3.6.10.11) waits for such a sequence for ever: whoever watched a fight
    /// saw its first step and nothing after it, no spell, no blow, while the turns went on.
    ///
    /// So a start waits here until something of the fight follows it. A sequence of this session's own fighter is
    /// told even when it is empty: that client asked for it and answers it.
    /// </remarks>
    public sealed partial class GameSession
    {
        private readonly List<SequenceStartEvent> _heldStarts = [];

        /// <summary>Whether this message stays here: a start that waits, or the end of one that brought nothing.</summary>
        private async Task<bool> HoldsSequenceAsync(GameEvent message)
        {
            SequenceStartEvent[] due;
            lock (_heldStarts)
            {
                switch (message)
                {
                    case ContextDestroyEvent:
                        _heldStarts.Clear();
                        return false;
                    case SequenceStartEvent start:
                        _heldStarts.Add(start);
                        return true;
                    case SequenceEndEvent end when _heldStarts.Count > 0 && end.AuthorId != CharacterId:
                        _heldStarts.RemoveAt(_heldStarts.Count - 1);
                        return true;
                }
                if (_heldStarts.Count == 0 || !BelongsToTheFight(message)) return false;
                due = [.. _heldStarts];
                _heldStarts.Clear();
            }
            foreach (var start in due) await SendAsync(_codec.Encode(new GameFrame(start)));
            return false;
        }

        /// <summary>What other players write or do meanwhile is no part of the sequence, and does not open it.</summary>
        private static bool BelongsToTheFight(GameEvent message)
            => message is SequenceEndEvent or GameActionFightEvent
               || message.GetType().Name is var name
                  && !name.StartsWith("Chat", System.StringComparison.Ordinal)
                  && !name.StartsWith("Party", System.StringComparison.Ordinal)
                  && !name.StartsWith("Friend", System.StringComparison.Ordinal)
                  && !name.StartsWith("Guild", System.StringComparison.Ordinal)
                  && !name.StartsWith("Alliance", System.StringComparison.Ordinal);
    }
}
