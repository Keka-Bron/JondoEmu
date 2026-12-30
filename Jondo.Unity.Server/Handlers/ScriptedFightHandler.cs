using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The fights written in npc_fights.json, started the same way whatever starts them: an NPC's
    /// reply, or an element of the map used (a row with «element»). A row may chain to the next
    /// fight («then»): the Xelorium's old chest ambushes whoever opens it, first in waves and then,
    /// once those are beaten, again with a Krosmoglob at his side. The next fight starts when the
    /// character is back on the map after winning; a lost fight ends the chain, and the element
    /// starts it over.
    /// </summary>
    public static class ScriptedFightHandler
    {
        /// <summary>A chained fight waiting for the one before it to end, per character.</summary>
        private sealed record Pending(long FightId, NpcFights.Fight Next, long MapId, bool Ready);

        private static readonly ConcurrentDictionary<long, Pending> _pending = new();

        /// <summary>
        /// Starts <paramref name="fight"/> for the session's character on <paramref name="mapId"/>:
        /// the monsters (at his level when the row says so), what the fight is to carry (incarnation,
        /// waves, quest rules), and, when the fight did start and chains to another, the next one
        /// set aside for when this one is won. Whether a fight started.
        /// </summary>
        public static async Task<bool> StartAsync(GameSession session, NpcFights.Fight fight, long mapId)
        {
            using var scope = SessionContext.Push(session);
            // On a map in adventure mode a monster with an adventure grade stands at it, whatever
            // the row says: the engine's one rule (AdventureMode), as for the groups of the map.
            long board = fight.ArenaMapId != 0 ? fight.ArenaMapId : mapId;
            IReadOnlyList<(int Monster, int Grade)> AtHisLevel(IReadOnlyList<(int Monster, int Grade)> members)
                => (fight.ByLevel
                        ? members.Select(m => (m.Monster, MobSpawnManager.GradeForLevel(m.Monster, SessionContext.State.CharacterLevel))).ToList()
                        : members)
                   .Select(m => (m.Monster, AdventureMode.GradeOn(board, MobSpawnManager.GetMonsterData(m.Monster)) ?? m.Grade))
                   .ToList();
            // His allies too: the bodyguard of «La bande des Toxines» has a grade every 20 levels.
            var group = MobSpawnManager.ComposeOffMap(AtHisLevel(fight.DrawMonsters()));
            if (group == null) return false;
            group.WinItems = fight.WinItems;
            long characterId = GameState.CharacterId;
            // The monster he fights as: the Entrenador of «Barnabé en el espacio».
            if (fight.Incarnates != 0)
                FightHandler.IncarnateInNextFight(characterId, fight.Incarnates, fight.IncarnationGrade, fight.IncarnationInvulnerable,
                                                  fight.IncarnationActionPoints);
            // And the waves that come in later (Dark Vlad's chafers, the allies some bring), at his
            // level as the first ones are.
            if (fight.Waves.Count > 0)
                FightHandler.WavesInNextFight(characterId,
                    fight.Waves.Select(w => w with { Monsters = AtHisLevel(w.Monsters), Allies = AtHisLevel(w.Allies) }).ToList());
            // And what the quest adds to it: the Yokai Nana lent, Kuatinbe's Pandasiman.
            if (!fight.Rules.IsEmpty) FightHandler.RulesInNextFight(characterId, fight.Rules);
            long before = SessionContext.State.FightId;
            await FightHandler.InitiateFightFromMobCollision(session.Stream, group, mapId,
                arenaMapId: fight.ArenaMapId, allies: MobSpawnManager.ComposeMembers(AtHisLevel(fight.Allies)),
                alliesMustLive: fight.AlliesMustLive,
                winMapId: fight.WinMapId, winCellId: fight.WinCellId, winMarks: fight.Marks,
                alliesPlayedBy: fight.AlliesPlayed ? characterId : 0,
                defeatFree: fight.DefeatFree, solo: fight.Solo, allowCompanion: fight.AllowCompanion, peopleCap: fight.PeopleCap,
                loseMapId: fight.LoseMapId, loseCellId: fight.LoseCellId,
                startCells: fight.Start, loseMarks: fight.LoseMarks,
                protectedAlly: fight.ProtectedAlly, surviveUntilRound: fight.SurviveUntilRound,
                invulnerableEnemies: fight.InvulnerableEnemies, wagerKamas: fight.WagerKamas, questFight: true, tactical: fight.Tactical);
            // Taken by the fight when it was built; one that did not start leaves none for the next.
            FightHandler.TakeNextIncarnation(characterId);
            FightHandler.TakeNextWaves(characterId);
            FightHandler.TakeNextRules(characterId);
            long started = SessionContext.State.FightId;
            if (started == 0 || started == before) return false;
            if (fight.Then != null)
                _pending[characterId] = new Pending(started, fight.Then, fight.WinMapId != 0 ? fight.WinMapId : mapId, false);
            else
                _pending.TryRemove(characterId, out _);
            return true;
        }

        /// <summary>
        /// An element of the map used: the fight it starts for this character (a row with
        /// «element», its criterion met and its chain not yet behind him). Whether it started one.
        /// </summary>
        public static async Task<bool> TryElementAsync(GameSession session, long mapId, int elementId)
        {
            using var scope = SessionContext.Push(session);
            var used = SessionContext.State.ElementsUsed;
            var fight = NpcFights.ForElement(mapId, elementId, used.Contains);
            if (fight == null) return false;
            if (!fight.BreaksOut(Random.Shared.Next))
            {
                await SpareAsync(session, fight, elementId);
                return true;
            }
            Console.WriteLine($"[ScriptedFight] Element {elementId} of {mapId} starts its fight for {SessionContext.State.CharacterName}.");
            // What it spends goes before the fight takes the character off the map, and comes back if none starts.
            int spent = await SpendAsync(session, fight);
            if (await StartAsync(session, fight, mapId)) return true;
            if (spent != 0) await QuestFollowers.GiveAsync(session.Stream, spent, 1);
            return false;
        }

        /// <summary>The element's fight did not break out this time: it takes what it takes and gives its prize at once.</summary>
        private static async Task SpareAsync(GameSession session, NpcFights.Fight fight, int elementId)
        {
            Console.WriteLine($"[ScriptedFight] Element {elementId} of {fight.MapId} spares its fight this time.");
            await session.SendAsync(InteractiveUseMessages.Started(session, elementId, Jondo.Unity.World.Quests.QuestBinding.DefaultSkill));
            await SpendAsync(session, fight);
            foreach (int item in fight.Spared)
                if (await Equipment.GiveAsync(session, item, 1))
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, item));
            // The mark a win would have left: this is done as well.
            if (fight.Marks != 0 && SessionContext.State.ElementsUsed.Add(fight.Marks))
                DatabaseManager.RememberElement(SessionContext.State.CharacterId, fight.Marks);
            await session.SendAsync(InteractiveUseMessages.Ended(elementId));
        }

        /// <summary>Takes the first of the fight's «takes» the character holds, and says which; a follower leaves his slot with it.</summary>
        private static async Task<int> SpendAsync(GameSession session, NpcFights.Fight fight)
        {
            int held = fight.Takes.FirstOrDefault(item => Equipment.HowMany(session, item) > 0);
            return held != 0 && await QuestFollowers.TakeAsync(session.Stream, held, 1) ? held : 0;
        }

        /// <summary>
        /// A fight is over for <paramref name="characterId"/>: the chained fight it was waiting for
        /// is ready if he won, and dropped if he lost.
        /// </summary>
        public static void FightEnded(long characterId, long fightId, bool won)
        {
            if (!_pending.TryGetValue(characterId, out var pending) || pending.FightId != fightId) return;
            if (won) _pending[characterId] = pending with { Ready = true };
            else _pending.TryRemove(characterId, out _);
        }

        /// <summary>
        /// The character is back on a map: the chained fight that was ready starts here, if this
        /// is the map it was to be fought on; anywhere else, the chain is left. With no chain
        /// waiting, the ambush of the map's «enter» row, when one waits for him there.
        /// </summary>
        public static async Task OnMapLoadedAsync(GameSession session)
        {
            using var scope = SessionContext.Push(session);
            long characterId = session.CharacterId, mapId = session.MapId;
            if (_pending.TryGetValue(characterId, out var pending))
            {
                if (!pending.Ready) return;
                _pending.TryRemove(characterId, out _);
                if (pending.MapId != mapId) return;
                Console.WriteLine($"[ScriptedFight] The next fight of the chain starts on {mapId}.");
                await StartAsync(session, pending.Next, mapId);
                return;
            }

            var state = SessionContext.State;
            if (state.IsInFight || state.FightId != 0) return;
            // A guarded click was deliberately withheld while its fight was unresolved.
            // The victory mark is persisted by FightHandler, so this also recovers a
            // disconnect between winning and returning to the roleplay map. The original
            // scenery use must exist, and only idempotent distinct-element bindings qualify.
            foreach (var guard in NpcFights.OnMap(mapId))
            {
                if (!guard.BeforeQuest || guard.WinElement <= 0 || guard.WinElement != guard.ElementId
                    || !guard.Done(state.ElementsUsed.Contains)
                    || !state.ElementsUsed.Contains(guard.ElementId)
                    || !Quests.Bindings.At(mapId, guard.WinElement).Any(binding => binding.AllElements))
                    continue;
                await Quests.OnInteractiveUsedAsync(session, mapId, guard.WinElement,
                    Interactives.SkillInstanceOf(guard.WinElement));
            }

            var ambush = NpcFights.ForEntry(mapId, state.ElementsUsed.Contains);
            if (ambush == null || !ambush.BreaksOut(Random.Shared.Next)) return;
            Console.WriteLine($"[ScriptedFight] {state.CharacterName} is ambushed coming onto {mapId}.");
            await StartAsync(session, ambush, mapId);
        }

        /// <summary>
        /// The character has finished a walk over <paramref name="crossed"/>: an NPC on watch it came
        /// too close to attacks (a row with «reach»). Whether a fight started.
        /// </summary>
        public static async Task<bool> OnWalkedAsync(GameSession session, long mapId, IReadOnlyCollection<int> crossed)
        {
            using var scope = SessionContext.Push(session);
            var state = SessionContext.State;
            if (state.IsInFight || state.FightId != 0) return false;
            var watch = NpcFights.ForWalk(mapId, crossed, state.ElementsUsed.Contains);
            if (watch == null || !watch.BreaksOut(Random.Shared.Next)) return false;
            Console.WriteLine($"[ScriptedFight] {state.CharacterName} walks too close to NPC {watch.NpcId} on {mapId}.");
            return await StartAsync(session, watch, mapId);
        }

        /// <summary>Whether a chained fight waits for this character, ready or not; for the tests.</summary>
        internal static bool Waits(long characterId, out bool ready)
        {
            ready = _pending.TryGetValue(characterId, out var pending) && pending.Ready;
            return _pending.ContainsKey(characterId);
        }

        /// <summary>For the tests: sets a chained fight aside as <see cref="StartAsync"/> does.</summary>
        internal static void Chain(long characterId, long fightId, NpcFights.Fight next, long mapId)
            => _pending[characterId] = new Pending(fightId, next, mapId, false);

        /// <summary>For the tests: forgets every chain.</summary>
        internal static void Clear() => _pending.Clear();
    }
}
