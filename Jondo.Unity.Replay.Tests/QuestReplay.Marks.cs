using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Replay.Tests
{
    /// <summary>The marks over the NPCs' heads against what the replay really takes and hands in there.</summary>
    internal sealed partial class QuestReplay
    {
        /// <summary>
        /// What was taken from or handed in to an NPC who carried no mark for it when he was walked up to, as
        /// «quest take npc map» and «quest objective npc map».
        /// </summary>
        public static readonly SortedSet<string> Unmarked = new(StringComparer.Ordinal);

        /// <summary>Every mark seen on the way, with JONDO_REPLAY_MARKS: for comparing two versions of the rule.</summary>
        private static readonly StreamWriter? Seen =
            Environment.GetEnvironmentVariable("JONDO_REPLAY_MARKS") is { Length: > 0 } path ? new StreamWriter(path) { AutoFlush = true } : null;

        /// <summary>The marks of a map as it is come to.</summary>
        private void SeeMarks(long map)
        {
            if (Seen == null) return;
            foreach (var npc in Npcs.OnMap(map))
            {
                var (offers, waiting) = QuestEngine.MarksOver(npc, map);
                if (offers.Count + waiting.Count > 0)
                    Seen.WriteLine($"{_playing} {map} {npc.NpcId} take {string.Join(',', offers)} hand {string.Join(',', waiting)}");
            }
        }

        /// <summary>
        /// Every mark in the world for a few characters with nothing done, and every objective that sends the
        /// client's flag to a place where its NPC is not. Two versions of the rule are compared by their lists.
        /// </summary>
        public static IEnumerable<string> WorldMarks(long character)
        {
            foreach (var (level, side, breed) in new[] { (1, 0, 8), (40, 0, 9), (100, 1, 1), (100, 2, 12), (200, 0, 4), (200, 1, 11), (200, 2, 20) })
            {
                var session = new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => Task.CompletedTask);
                session.BindAccount(Account, 1);
                (session.State.CharacterId, session.State.CharacterLevel, session.State.Breed) = (character, level, breed);
                session.EnterWorld();
                using var context = SessionContext.Push(session);
                Wipe(character);
                Equipment.LoadFrom(session);
                Achievements.LoadFrom(character);
                QuestEngine.LoadFrom(character);
                Alignments.Set(character, Alignments.Neutral + side, 0);
                foreach (long map in Npcs.Maps.Order())
                {
                    session.State.MapId = map;
                    foreach (var npc in Npcs.OnMap(map))
                    {
                        var (offers, waiting) = QuestEngine.MarksOver(npc, map);
                        foreach (int quest in offers) yield return $"{level}/{side}/{breed} {map} {npc.NpcId} take {quest}";
                        foreach (int quest in waiting) yield return $"{level}/{side}/{breed} {map} {npc.NpcId} hand {quest}";
                    }
                }
            }
            Wipe(character);
        }

        /// <summary>What working out a subarea's marks takes, the dearest first: milliseconds, NPCs, and the marks found.</summary>
        /// <param name="veteran">With half the quests of the game done and forty under way, instead of none.</param>
        public static IEnumerable<string> WhatMarksCost(long character, bool veteran)
        {
            var session = new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => Task.CompletedTask);
            session.BindAccount(Account, 1);
            (session.State.CharacterId, session.State.CharacterLevel, session.State.Breed) = (character, 200, 8);
            session.EnterWorld();
            using var context = SessionContext.Push(session);
            Wipe(character);
            Equipment.LoadFrom(session);
            Achievements.LoadFrom(character);
            QuestEngine.LoadFrom(character);
            if (veteran)
            {
                foreach (var quest in Book.All().Where(quest => quest.Steps.Count > 0))
                    if (quest.Id % 48 == 0) QuestEngine.Log!.Restore(quest.Id, quest.Steps[0].Id, null, false);
                    else if (quest.Id % 2 == 0) QuestEngine.Log!.Restore(quest.Id, 0, null, true, DateTime.UtcNow);
            }
            var costs = new List<(double Ms, string Line)>();
            foreach (var subArea in Npcs.Maps.ToLookup(map => MapManager.GetMapInfo(map)?.SubAreaId ?? 0).Where(one => one.Key != 0))
            {
                long map = session.State.MapId = subArea.First();
                QuestEngine.MarksSnapshot(session, map);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 20; i++) QuestEngine.MarksSnapshot(session, map);
                double ms = watch.Elapsed.TotalMilliseconds / 20;
                costs.Add((ms, $"{ms:0.00} ms subarea {subArea.Key} maps {subArea.Count()} npcs {subArea.Sum(one => Npcs.Of(one).Count)} marks {QuestEngine.MarksSnapshot(session, map)!.MapInformation.Sum(one => one.NpcsWithQuests.Count)}"));
            }
            return costs.OrderByDescending(one => one.Ms).Select(one => one.Line).ToList();
        }

        /// <summary>The objectives whose NPC stands nowhere the client's own flag points: the map's place in the world, and where he is.</summary>
        public static IEnumerable<string> FlagsAstray()
        {
            static (int, int, int)? Place(long map) => MapManager.GetMapInfo(map) is { } info ? (info.PosX, info.PosY, info.WorldMap) : null;
            foreach (var quest in Book.All().OrderBy(q => q.Id))
                foreach (var objective in quest.Steps.SelectMany(step => step.Objectives))
                {
                    if (objective.NpcId == 0 || objective.MapId == 0 || !MapsOfNpc.Value.TryGetValue(objective.NpcId, out var stands)) continue;
                    if (stands.Contains(objective.MapId)) continue;
                    var flag = Place(objective.MapId);
                    bool near = stands.Any(map => Place(map) is { } at && flag is { } there && at.Item1 == there.Item1 && at.Item2 == there.Item2);
                    yield return $"{quest.Id} {objective.Id} npc {objective.NpcId} flag {objective.MapId} {flag} stands {string.Join(' ', stands.Select(map => $"{map}{Place(map)}"))}{(near ? " same place" : "")}";
                }
        }

        /// <summary>An NPC as he was marked when the talk with him began, and the journal then.</summary>
        private sealed class Talk
        {
            internal readonly int Npc;
            internal readonly long Map;
            internal readonly bool Shown;
            internal readonly HashSet<int> Offers, Waiting, Had;
            internal readonly Dictionary<int, HashSet<int>> Done;

            /// <summary>His objectives that could be done when the talk began: what the talk itself opens has no mark to begin with.</summary>
            internal readonly HashSet<int> Open;

            internal Talk(Npcs.Spawn npc, long map, QuestLog log)
            {
                (Npc, Map, Shown) = (npc.NpcId, map, npc.Bones != Npcs.NoFigure);
                var (offers, waiting) = QuestEngine.MarksOver(npc, map);
                (Offers, Waiting) = (offers.ToHashSet(), waiting.ToHashSet());
                Had = log.Runs.Values.Where(run => !run.Finished).Select(run => run.QuestId).ToHashSet();
                Done = log.Doing().ToDictionary(run => run.QuestId, run => run.Done.ToHashSet());
                Open = log.Doing().SelectMany(run => Book.Step(run.StepId)?.Objectives ?? []).Where(one => one.NpcId == npc.NpcId)
                    .Select(one => one.Id).Where(one => !QuestEngine.NotYetRevealed(one)).ToHashSet();
            }
        }

        /// <summary>What a reply of the talk did, against the marks it began with.</summary>
        private void CheckMarks(Talk talk, IEnumerable<int> handedOver)
        {
            if (!talk.Shown) return;
            foreach (int quest in handedOver)
                if (!talk.Had.Contains(quest) && Log.Active(quest) && !talk.Offers.Contains(quest))
                    Unmarked.Add($"{quest} take {talk.Npc} {talk.Map}");
            foreach (var (quest, before) in talk.Done)
            {
                if (talk.Waiting.Contains(quest) || Log.Run(quest) is not { Finished: false } run) continue;
                foreach (int objective in run.Done.Where(one => !before.Contains(one)))
                    if (talk.Open.Contains(objective)) Unmarked.Add($"{quest} {objective} {talk.Npc} {talk.Map}");
            }
        }
    }
}
