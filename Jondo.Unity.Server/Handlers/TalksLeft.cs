using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Where a talk was left. Many NPCs take what they asked for, or are paid, and do their part some lines
    /// later: Shaman Sekismeth took the seven marks three replies before handing over «The Sacred Union». The
    /// item was gone with the first of them, so whoever shut the window or lost the connection in between had
    /// nothing left to say, and the quest stayed there for good.
    /// </summary>
    /// <remarks>
    /// The line after such a reply is kept (table CharacterTalksLeft), and he opens on it the next time while it
    /// leads to something still owed that his own greeting does not: nothing is taken, paid or marked twice.
    /// </remarks>
    internal static class TalksLeft
    {
        private static readonly object _gate = new();
        private static volatile bool _tableReady;

        /// <summary>A reply said: the line it leads to, when it did something and there is more to come.</summary>
        internal static void Remember(GameSession session, NpcDialogue? tree, long map, DialogueChoice said, long next)
        {
            if (tree == null || next == 0 || !DoesSomething(said) || !Leads(tree, next)) return;
            Execute("INSERT OR IGNORE INTO CharacterTalksLeft (CharacterId, NpcId, MapId, Line) VALUES ($c, $n, $m, $l);",
                session.CharacterId, tree.NpcId, map, next);
        }

        /// <summary>The line he goes on from, or null: nothing was left half way, or his greeting leads to it all the same.</summary>
        internal static DialogueLine? LineFor(GameSession session, NpcDialogue tree, DialogueLine? greeting, long map)
        {
            if (session.State.Quests is not { } log) return null;
            HashSet<(int Quest, int What)>? covered = null;
            foreach (long at in Kept(session.CharacterId, tree.NpcId, map))
            {
                if (at == greeting?.Message) continue;
                if (tree.Line(at) is not { } line || WentPast(session, tree, at) || !Ahead(tree, at).Any(choice => Owed(session, choice, log).Any()))
                {
                    Execute("DELETE FROM CharacterTalksLeft WHERE CharacterId = $c AND NpcId = $n AND MapId = $m AND Line = $l;",
                        session.CharacterId, tree.NpcId, map, at);
                    continue;
                }
                covered ??= FreeFrom(session, tree, greeting).SelectMany(choice => Owed(session, choice, log)).ToHashSet();
                var more = FreeFrom(session, tree, line).SelectMany(choice => Owed(session, choice, log)).Where(one => !covered.Contains(one)).ToList();
                if (more.Count == 0) continue;
                // A gift or a mark he went on without waits while the greeting does an objective of the same quest:
                // Turtoga's training shell (2189) is no use any more once the blows are given.
                if (more.All(one => one.What < 0) && covered.Any(one => one.What > 0 && more.Any(left => left.Quest == 0 || left.Quest == one.Quest))) continue;
                return line;
            }
            return HandedBefore(session, tree, greeting, log);
        }

        /// <summary>
        /// The same for whoever left before any of this was kept: the line after a reply that takes an item he can
        /// only have handed over there already. An objective done gave it to him, nothing else gives it, he has it
        /// no more, and what that line leads to is still to be done.
        /// </summary>
        private static DialogueLine? HandedBefore(GameSession session, NpcDialogue tree, DialogueLine? greeting, Jondo.Unity.World.Quests.QuestLog log)
        {
            HashSet<(int, int)>? covered = null;
            foreach (var choice in tree.Lines.SelectMany(line => line.Choices))
            {
                if (choice.Next == 0 || choice.Chance != 0 || choice.Objectives().Any() || choice.QuestsItStarts().Any()) continue;
                var taken = choice.TakesAll.Append(choice.Takes).Where(item => item != 0).ToList();
                if (taken.Count == 0 || taken.Any(item => Equipment.HowMany(session, item) > 0) || tree.Line(choice.Next) is not { } line
                    || WentPast(session, tree, choice.Next)) continue;
                var due = From(session, tree, line, paying: true).SelectMany(next => DialogueResume.Does(next, log)).Where(one => one.Objective != 0).ToList();
                if (due.Count == 0) continue;
                covered ??= From(session, tree, greeting, paying: true).SelectMany(next => DialogueResume.Does(next, log)).ToHashSet();
                if (due.Any(one => !covered.Contains(one) && taken.All(item => CameFrom(one.Quest, item, log)))) return line;
            }
            return null;
        }

        /// <summary>Whether an item came from an objective of that quest already done, and can be had no other way.</summary>
        private static bool CameFrom(int quest, int item, Jondo.Unity.World.Quests.QuestLog log)
        {
            if (Recycling.IsDropped(item) || RecipeManager.TryGetByResult(item, out _) || Quests.Book?.Of(quest) is not { } book) return false;
            bool Done(int objective) => log.ObjectiveDone(objective) && Quests.Book.Step(Quests.Book.Objective(objective)?.StepId ?? 0)?.QuestId == quest;
            return NpcDialogues.ObjectivesGiving(item).Any(ids => ids.All(Done))
                || book.Steps.SelectMany(step => step.Objectives).Any(objective => Done(objective.Id)
                    && Quests.Bindings.Of(objective.Id) is { } row && row.Gives.Any(gift => gift.Item == item));
        }

        /// <summary>
        /// What a line of his leads to by the replies on screen, those to be said again included, and without paying:
        /// the Sandman asks a million for his shortcut, and had it already from whoever left before taking it.
        /// </summary>
        private static IEnumerable<DialogueChoice> FreeFrom(GameSession session, NpcDialogue tree, DialogueLine? from)
            => From(session, tree, from, paying: false);

        private static IEnumerable<DialogueChoice> From(GameSession session, NpcDialogue tree, DialogueLine? from, bool paying)
        {
            if (from == null) yield break;
            var again = DialogueResume.SaidAgain(tree, from, tree.NpcId);
            var seen = new HashSet<long>();
            var left = new Queue<DialogueChoice>(from.Choices.Concat(DialogueResume.Elsewhere(tree, from, tree.NpcId).Select(one => one.Choice)));
            while (left.TryDequeue(out var choice))
            {
                if (NpcHandler.ChoiceBlocker(session, choice, tree.NpcId) != null && !again.Contains(choice)) continue;
                yield return choice;
                if (choice.Next == 0 || (!paying && (choice.BuysPrice != 0 || choice.BuysItem != 0)) || !seen.Add(choice.Next) || tree.Line(choice.Next) is not { } line) continue;
                foreach (var next in line.Choices) left.Enqueue(next);
            }
        }

        /// <summary>What a reply would still do for a quest in hand: an objective, a quest to begin (0), and below zero an item it asks for or a mark of its own.</summary>
        private static IEnumerable<(int Quest, int What)> Owed(GameSession session, DialogueChoice choice, Jondo.Unity.World.Quests.QuestLog log)
        {
            foreach (var one in DialogueResume.Does(choice, log)) yield return one;
            foreach (int item in choice.AlsoGives.Append(choice.Gives).Append(choice.BuysItem).Concat(choice.GiftStacks.Select(one => one.Item)).Where(item => item != 0))
                if (Equipment.HowMany(session, item) == 0)
                    foreach (var asking in Quests.AsksFor(session, item)) yield return (asking.Quest, -item);
            if (choice.Marks != 0 && (choice.Quest == 0 || log.Active(choice.Quest)) && !session.State.ElementsUsed.Contains(choice.Marks))
                yield return (choice.Quest, -1_000_000_000 - Math.Abs(choice.Marks));
        }

        /// <summary>
        /// Whether he chose further on already, as a mark of a later reply tells: who took the hour's wait of
        /// Pandarin Sudopong (2156) is told how long is left, not asked again how he wants to pay.
        /// </summary>
        private static bool WentPast(GameSession session, NpcDialogue tree, long from)
            => Ahead(tree, from).Any(choice => choice.Marks != 0 && session.State.ElementsUsed.Contains(choice.Marks));

        private static bool DoesSomething(DialogueChoice said)
            => said.Takes != 0 || said.TakesAll.Count > 0 || said.Trades != 0 || said.BuysItem != 0 || said.BuysPrice != 0
               || said.Gives != 0 || said.AlsoGives.Count > 0 || said.GiftStacks.Count > 0 || said.GivesOneOf.Count > 0
               || said.Marks != 0 || said.Unmarks.Count > 0 || said.Objectives().Any() || said.QuestsItStarts().Any()
               || Quests.Bindings.NamesReply(said.Reply);

        private static bool Leads(NpcDialogue tree, long from)
            => Ahead(tree, from).Any(choice => choice.Objectives().Any() || choice.QuestsItStarts().Any() || choice.Gives != 0
                || choice.AlsoGives.Count > 0 || choice.GiftStacks.Count > 0 || choice.Marks != 0 || choice.BuysItem != 0
                || Quests.Bindings.NamesReply(choice.Reply));

        /// <summary>Every reply from a line on, whatever it asks for.</summary>
        private static IEnumerable<DialogueChoice> Ahead(NpcDialogue tree, long from)
        {
            var seen = new HashSet<long>();
            var left = new Queue<long>();
            left.Enqueue(from);
            while (left.TryDequeue(out long at))
            {
                if (!seen.Add(at) || tree.Line(at) is not { } line) continue;
                foreach (var choice in line.Choices)
                {
                    yield return choice;
                    if (choice.Next != 0) left.Enqueue(choice.Next);
                }
            }
        }

        private static List<long> Kept(long character, int npc, long map)
        {
            var lines = new List<long>();
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Line FROM CharacterTalksLeft WHERE CharacterId = $c AND NpcId = $n AND MapId = $m ORDER BY rowid DESC;";
                command.Parameters.AddWithValue("$c", character);
                command.Parameters.AddWithValue("$n", npc);
                command.Parameters.AddWithValue("$m", map);
                using var reader = command.ExecuteReader();
                while (reader.Read()) lines.Add(reader.GetInt64(0));
            }
            catch (SqliteException error) { Console.WriteLine($"[NPC] Could not read the talks left half way: {error.Message}"); }
            return lines;
        }

        private static void Execute(string sql, long character, int npc, long map, long line)
        {
            if (character <= 0) return;
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.Parameters.AddWithValue("$c", character);
                command.Parameters.AddWithValue("$n", npc);
                command.Parameters.AddWithValue("$m", map);
                command.Parameters.AddWithValue("$l", line);
                command.ExecuteNonQuery();
            }
            catch (SqliteException error) { Console.WriteLine($"[NPC] Could not keep a talk left half way: {error.Message}"); }
        }

        private static SqliteConnection Open()
        {
            var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            if (_tableReady) return connection;
            lock (_gate)
            {
                if (_tableReady) return connection;
                using var create = connection.CreateCommand();
                create.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterTalksLeft (
                        CharacterId INTEGER NOT NULL,
                        NpcId       INTEGER NOT NULL,
                        MapId       INTEGER NOT NULL,
                        Line        INTEGER NOT NULL,
                        PRIMARY KEY (CharacterId, NpcId, MapId, Line));";
                create.ExecuteNonQuery();
                _tableReady = true;
            }
            return connection;
        }
    }
}
