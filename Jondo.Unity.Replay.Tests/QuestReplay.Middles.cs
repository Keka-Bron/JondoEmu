using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Replay.Tests
{
    /// <summary>
    /// A talk shut half way: what one reply took, gave or ticked is done, and what its next lines held has to
    /// be there still on coming back. Shaman Sekismeth took the seven marks three lines before she handed
    /// over «The Sacred Union» (2533), and whoever left between the two had neither.
    /// </summary>
    internal sealed partial class QuestReplay
    {
        /// <summary>The talks are had by somebody who shuts the window after each reply that does something, and comes back.</summary>
        internal static bool HangsUp { get; set; }

        /// <summary>And the server keeps nothing of where he left, as it did not before CharacterTalksLeft: JONDO_MIDDLES_OLD=1.</summary>
        internal static bool LeavesNoNote { get; } = System.Environment.GetEnvironmentVariable("JONDO_MIDDLES_OLD") == "1";

        private static void ForgetTalksLeft(long character)
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterTalksLeft WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", character);
            command.ExecuteNonQuery();
        }

        /// <param name="Trying">The objective wanted, or 0 for the quest itself.</param>
        /// <param name="Said">The replies after which he went away.</param>
        /// <param name="Lost">What he could not come back to: the goal of the talk, or the reply and what it does.</param>
        internal sealed record Middle(int Quest, int Trying, int Npc, long Map, string Said, string Lost);

        /// <summary>Every talk shut half way in which the goal was reached all the same, and those in which it was not.</summary>
        internal static readonly List<Middle> Recovered = new(), Stuck = new();

        private static bool DoesSomething(DialogueChoice said) => Effects(said).Any();

        /// <summary>What a reply does to who says it, one word each.</summary>
        private static IEnumerable<string> Effects(DialogueChoice said)
        {
            if (said.Takes != 0 || said.TakesAll.Count > 0 || said.Trades != 0) yield return "takes";
            if (said.BuysItem != 0 || said.BuysPrice != 0) yield return "charges";
            if (said.Gives != 0 || said.AlsoGives.Count > 0 || said.GiftStacks.Count > 0 || said.GivesOneOf.Count > 0) yield return "gives";
            if (said.Objectives().Any()) yield return "ticks";
            if (said.QuestsItStarts().Any()) yield return "starts";
            if (said.Marks != 0 || said.Unmarks.Count > 0 || said.MarksBelow.Count > 0 || said.MarksReached.Count > 0 || said.OpensGate != 0) yield return "marks";
            if (said.GivesAlteration != 0 || said.TakesAlterations.Count > 0) yield return "alters";
            if (QuestEngine.Bindings.NamesReply(said.Reply)) yield return "order";
        }

        /// <summary>
        /// How the first talk with each NPC about each objective went, had straight through: the replay also talks
        /// to who has nothing to do with it, and what fails so fails for another reason.
        /// </summary>
        internal static readonly Dictionary<(int Quest, int Trying, int Npc), bool> Straight = new();
        private static readonly HashSet<(int, int, int)> _hungBefore = new();

        internal static void ForgetMiddles() { Recovered.Clear(); Stuck.Clear(); Straight.Clear(); _hungBefore.Clear(); }

        private void NoteHungUp(int npc, List<(long Map, DialogueChoice Said)> hung, bool done)
        {
            if (!HangsUp) Straight.TryAdd((_playing, _trying, npc), done);
            // Only the first time: a later one is had after the replay has put back what he lacked.
            if (!HangsUp || hung.Count == 0 || !_hungBefore.Add((_playing, _trying, npc))) return;
            // A draw lost is offered again (whoever won it is in DialogueResumeTests), and one of several quests
            // handed out by luck is not always the one this replay is after (Darwin Chester's five hunts).
            if (!done && (hung[^1].Said.Chance != 0 || hung[^1].Said.StartsQuestOneOf.Count > 0)) return;
            (done ? Recovered : Stuck).Add(new Middle(_playing, _trying, npc, hung[^1].Map, Told(hung.Select(one => one.Said)), _trying == 0 ? "the quest" : "the objective"));
        }

        private static string Told(IEnumerable<DialogueChoice> said) => string.Join(" ", said.Select(one => $"{one.Reply}:{string.Join("+", Effects(one))}"));

        /// <summary>
        /// What the lines after a reply that did an objective hold besides, for whoever left at it: a gift a quest in
        /// hand asks for, a mark, an alteration. Each has to be on the way again from his greeting.
        /// </summary>
        private async Task NoteLostAfterAsync(NpcDialogue tree, Npcs.Spawn spawn, long map, DialogueChoice said)
        {
            var later = new List<DialogueChoice>();
            var seen = new HashSet<long>();
            var left = new Queue<long>();
            if (said.Next != 0) left.Enqueue(said.Next);
            while (left.TryDequeue(out long at))
            {
                if (!seen.Add(at) || tree.Line(at) is not { } line) continue;
                foreach (var choice in line.Choices.Where(NpcHandler.SeLeOfrece))
                {
                    var does = Effects(choice).Where(one => one is "marks" or "alters" or "gives").ToList();
                    if (does.Count > 0 && (does.Any(one => one != "gives") || Gifts(choice).Any(item => QuestEngine.AsksFor(_session, item).Any() && Equipment.HowMany(_session, item) == 0))) later.Add(choice);
                    else if (choice.Next != 0) left.Enqueue(choice.Next);
                }
            }
            foreach (var choice in later)
            {
                bool there = false;
                if (Npcs.OnMap(map).FirstOrDefault(one => one.NpcId == spawn.NpcId) is { } again)
                {
                    State.CellId = again.Cell;
                    await NpcHandler.InteractAsync(_session, new NpcGenericActionRequest(Npcs.Talk, map, checked((int)again.ContextualId)));
                    there = State.OpenDialogueNpcId == spawn.NpcId && Towards(tree, State.LastNpcQuestion, State.LastNpcReplies, one => Same(one, choice), new()) != 0;
                    await NpcHandler.CloseAsync(_session);
                }
                (there ? Recovered : Stuck).Add(new Middle(_playing, _trying, spawn.NpcId, map, Told([said]), Told([choice])));
            }
        }

        /// <summary>The same reply, or another that gives the same or marks the same.</summary>
        private static bool Same(DialogueChoice one, DialogueChoice other)
            => one.Reply == other.Reply || Gifts(other).Any() && Gifts(other).All(Gifts(one).Contains) || other.Marks != 0 && one.Marks == other.Marks;

        private static IEnumerable<int> Gifts(DialogueChoice choice)
            => choice.AlsoGives.Append(choice.Gives).Concat(choice.GiftStacks.Select(one => one.Item)).Where(item => item != 0);
    }
}
