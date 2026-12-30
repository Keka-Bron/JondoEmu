using Game = Jondo.Unity.Protocol.Game;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Jondo.Unity.Protocol;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The portals of a fight on the wire: laid (1181), switched off (1183), gone through by a
    /// walk, a push or a Teleportal (1182), and a spell cast at one projected out of another.
    /// The rules they follow are <see cref="PortalNetwork"/>'s; here is what each one sends.
    /// </summary>
    /// <remarks>
    /// <para>What is measured, all of it in the six Selatrop captures:</para>
    /// <list type="bullet">
    /// <item>Laying one: the oldest of four out first ("jwe 310"), then "jwe 401" with f11 when
    /// it is on; a portal laid off is followed by its own "1181 off", and every other portal whose
    /// state the new one changes by its "1181" ("poner portales de selatrop", frames 109-110,
    /// 131-132, 234-235).</item>
    /// <item>Walking in: inside the walk's own sequence, after its 129 -- "307" on the portal
    /// walked into, "1181 off" for it and for the way out, "jwe 4" in the walker's name, "307"
    /// on the way out, and the walk stops there ("pegar a traves de diferentes portales",
    /// frames 185-189 and three more). Pushed in, the same, behind the push (Odisea, frames
    /// 92-97).</item>
    /// <item>A Teleportal: the same without the first 307, the one it teleports named in the
    /// jwe 4 and every 1181 in the owner's ("trascendencia y resonancia", frames 225-229).</item>
    /// <item>A turn beginning: every portal it brings back, "1181 on" in the name of whoever
    /// begins it, in a sequence of kind 2 right behind the jzc (frames 261-264).</item>
    /// <item>Aimed at a portal, a spell goes out of the network's last portal, the cast frame
    /// naming the portals and the cell it landed on, and the Selatrop's passive goes off after it
    /// (PST).</item>
    /// </list>
    /// </remarks>
    public static partial class FightHandler
    {
        // ─── Laying and switching off ─────────────────────────────────────────────────────────

        /// <summary>For the test harness: every portal off the board, each told gone, so a scenario starts from none.</summary>
        internal static async Task TestClearPortalsAsync(FightInstance fight)
        {
            foreach (var portal in fight.Portales.All.ToList())
            {
                fight.Portales.Remove(portal);
                await ATodosAsync(fight, CombatActions.GlyphGone(portal.Owner, portal.Id));
            }
        }

        /// <summary>A portal laid by a 1181: see the remarks of the class.</summary>
        internal static async Task LayPortalAsync(FightInstance fight, Fighter owner, Outcome c)
        {
            int cell = c.PortalAt;
            // One portal a cell. INFERRED: no capture lays one on another.
            if (owner == null || fight.Portales.At(cell) != null) return;

            var displaced = fight.Portales.Displaced(owner.Id, owner.TeamId);
            if (displaced != null)
            {
                fight.Portales.Remove(displaced);
                await ATodosAsync(fight, CombatActions.GlyphGone(owner.Id, displaced.Id));
            }

            var portal = new Portal
            {
                Id = fight.SiguienteMarca(),
                Owner = owner.Id,
                Team = owner.TeamId,
                Cell = cell,
                LayingSpell = c.HechizoOrigen,
                Grade = c.NivelOrigen,
                DiceNum = c.Efecto.DiceNum,
                DiceSide = c.Efecto.DiceSide,
                Value = c.Efecto.Value,
            };
            fight.Portales.Add(portal);

            // Whoever stood on the cell when the spell laid it counts, wherever a later row of the
            // same cast has sent him since. Its owner standing on it does not keep it off as it
            // is laid -- Estela's goes down on under its Selatrop and off right after -- somebody
            // else does (Resonancia's).
            long then = c.PortalOccupant;
            long OccupantThen(int where) => where == cell ? then : fight.OccupantOf(where);
            portal.Active = fight.Portales.ShouldBeActive(portal, OccupantThen, ignoring: owner.Id);
            await ATodosAsync(fight, CombatMarks.Portal(portal));
            if (!portal.Active)
            {
                await ATodosAsync(fight, CombatActions.PortalState(owner.Id, portal.Id, active: false));
            }
            Program.LogDebug($"[Portal] {owner.Id} lays portal {portal.Id} on {cell} " +
                             $"({(portal.Active ? "on" : "off")}){(displaced != null ? $", portal {displaced.Id} goes" : "")}.");

            await RefreshPortalsAsync(fight, occupantOf: OccupantThen);
        }

        /// <summary>A 4007: the portals of its cells leave the board, each told gone in its owner's name.</summary>
        internal static async Task RemovePortalsAsync(FightInstance fight, IEnumerable<int> cells)
        {
            bool any = false;
            foreach (int cell in cells)
            {
                var portal = fight.Portales.At(cell);
                if (portal == null) continue;
                fight.Portales.Remove(portal);
                await ATodosAsync(fight, CombatActions.GlyphGone(portal.Owner, portal.Id));
                any = true;
            }
            if (any) await RefreshPortalsAsync(fight);
        }

        /// <summary>
        /// Somebody has fallen: his portals leave the board with him, each told gone -- «Les portails
        /// d'un Eliotrope disparaissent lorsqu'il meurt», the client's own sheet of the portals. In
        /// the sequence the death is told in, as his glyphs (MarksGoneAsync).
        /// </summary>
        internal static async Task PortalsOfTheDeadAsync(FightInstance fight, Fighter dead)
        {
            var his = fight.Portales.All.Where(p => p.Owner == dead.Id).ToList();
            if (his.Count == 0) return;
            foreach (var portal in his) fight.Portales.Remove(portal);
            await DentroDeUnaSecuenciaAsync(fight, dead, async () =>
            {
                foreach (var portal in his) await ATodosAsync(fight, CombatActions.GlyphGone(portal.Owner, portal.Id));
                await RefreshPortalsAsync(fight);
            });
            Program.LogDebug($"[Portal] The {his.Count} portal(s) of {dead.Id} go with him.");
        }

        /// <summary>A 1183: the portals of its cells off until the caster's next turn begins.</summary>
        internal static async Task SwitchPortalsOffAsync(FightInstance fight, Fighter caster, IEnumerable<int> cells)
        {
            bool any = false;
            foreach (int cell in cells)
            {
                var portal = fight.Portales.At(cell);
                if (portal == null) continue;
                portal.NeutralisedBy = caster.Id;
                any = true;
            }
            if (any) await RefreshPortalsAsync(fight);
        }

        /// <summary>
        /// Every portal whose state has changed, told in its number's order, in the name of its
        /// owner -- or of <paramref name="author"/>, at a turn start.
        /// </summary>
        internal static async Task RefreshPortalsAsync(FightInstance fight, long author = 0,
                                                       System.Func<int, long> occupantOf = null)
        {
            if (fight.Portales.Count == 0) return;
            foreach (var portal in fight.Portales.Refresh(occupantOf ?? fight.OccupantOf))
            {
                await ATodosAsync(fight, CombatActions.PortalState(author != 0 ? author : portal.Owner, portal.Id, portal.Active));
            }
        }

        /// <summary>
        /// A turn begins: what was gone through comes back, and what the one beginning switched
        /// off; told in a sequence of kind 2 in his name, right behind the jzc.
        /// </summary>
        internal static async Task PortalsAtTurnStartAsync(FightInstance fight, Fighter fighter)
        {
            if (fight.Portales.Count == 0) return;
            fight.Portales.TurnBegins(fighter.Id);
            var changed = fight.Portales.Refresh(fight.OccupantOf);
            if (changed.Count == 0) return;

            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.GlyphTrap));
            foreach (var portal in changed)
            {
                await ATodosAsync(fight, CombatActions.PortalState(fighter.Id, portal.Id, portal.Active));
            }
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), fighter.Id));
        }

        // ─── Going through ────────────────────────────────────────────────────────────────────

        /// <summary>Whether this fighter may go through a portal at all: "Teleportal Imposible" keeps him out.</summary>
        internal static bool CanUsePortals(Fighter fighter)
            => fighter != null && fighter.IsAlive && !fighter.EstaCargado && !fighter.EsIlusion
               && !SpellStates.KeepsOutOfPortals(fighter);

        /// <summary>
        /// Whether a walker or a pushed fighter arriving on this cell goes through a portal: one
        /// that was on before he stepped on it.
        /// </summary>
        internal static bool PortalCatches(FightInstance fight, Fighter fighter, int cell)
        {
            var portal = fight.Portales.At(cell);
            return portal != null && portal.Active && !GuildRaidReina.InJailPhase(fight) && CanUsePortals(fighter);
        }

        /// <summary>
        /// The one standing on a portal goes through the network: see the remarks of the class
        /// for what goes out. <paramref name="walkedIn"/> for a walk or a push, which send the 307
        /// of the portal entered; false for a Teleportal, which goes from under his feet and sends
        /// none. Returns whether he went.
        /// </summary>
        internal static async Task<bool> CrossPortalAsync(NetworkStream stream, FightInstance fight,
                                                         Fighter traveller, bool walkedIn)
        {
            if (GuildRaidReina.InJailPhase(fight) || !CanUsePortals(traveller)) return false;
            var entry = fight.Portales.At(traveller.CellId);
            if (entry == null) return false;
            if (walkedIn ? !entry.Active : !PortalNetwork.Usable(entry, fight.OccupantOf, ignoring: traveller.Id))
                return false;

            var chain = fight.Portales.Chain(entry, fight.OccupantOf, traveller.Id);
            if (chain.Count < 2) return false;
            var exit = chain[chain.Count - 1];

            if (walkedIn)
            {
                await ATodosAsync(fight, CombatActions.GlyphTriggered(entry.Owner, entry.Id, entry.Cell, traveller.Id, walkedIn: false));
            }

            entry.Used = true;
            exit.Used = true;
            foreach (var portal in new[] { entry, exit })
            {
                if (!portal.Active) continue;
                portal.Active = false;
                await ATodosAsync(fight, CombatActions.PortalState(portal.Owner, portal.Id, active: false));
            }

            int from = traveller.CellId;
            traveller.MoverA(exit.Cell);
            CarriedFollows(fight, traveller);
            await ATodosAsync(fight, CombatActions.Teleport(traveller.Id, traveller.Id, exit.Cell));
            await RefreshPortalsAsync(fight);
            await ATodosAsync(fight, CombatActions.GlyphTriggered(exit.Owner, exit.Id, exit.Cell, traveller.Id, walkedIn: false));

            Program.LogDebug($"[Portal] {traveller.Id} goes through portals {string.Join(", ", chain.Select(p => p.Id))}: " +
                             $"{from} to {exit.Cell}.");

            // Crossed (PT), and a portal of his crossed (CPT) for the owner.
            await DispararAsync(stream, fight, traveller, EffectEngine.AlCruzarUnPortal);
            var owner = fight.Buscar(entry.Owner);
            if (owner != null)
                await ChallengeWatcher.ForcedMoveAsync(fight, owner, traveller, true);
            if (owner != null && owner.IsAlive)
            {
                var before = fight.TriggeringAttacker;
                fight.TriggeringAttacker = traveller;
                await DispararAsync(stream, fight, owner, EffectEngine.AlCruzarseSuPortal);
                fight.TriggeringAttacker = before;
            }
            return true;
        }

        /// <summary>
        /// Cuts a walk short on the first cell of it that holds a portal he would go through: the
        /// walk stops there, and the portal takes him on. Every walk into a portal of the captures
        /// ends on it; that one going past it stops on it too is INFERRED.
        /// </summary>
        internal static IReadOnlyList<int> StopAtThePortal(FightInstance fight, Fighter walker, IReadOnlyList<int> path)
        {
            if (fight.Portales.Count == 0 || path == null) return path;
            for (int i = 1; i < path.Count; i++)
            {
                if (PortalCatches(fight, walker, path[i])) return path.Take(i + 1).ToList();
            }
            return path;
        }

        /// <summary>How many portals one push goes through at most: a network holds four a Selatrop.</summary>
        private const int MaxPortalLegs = 8;

        /// <summary>
        /// A push or a pull that has just slid somebody: if it left him on a portal that is on, he
        /// goes through it, and the cells the push had left go on from the way out, the same
        /// way, as a slide of their own -- into the next portal, if one is in their path.
        /// </summary>
        /// <remarks>
        /// Odisea measures the first part: stepped back onto the portal on 215, the Selatrop goes
        /// through it right behind the slide, 307 and all (frames 74-79). Its step is one cell,
        /// so nothing was left to go on with. That a longer push goes on from the way out is the
        /// class's rule as played: before, the push slid over the portal and never went through.
        /// </remarks>
        internal static async Task ThroughThePortalsAsync(NetworkStream stream, FightInstance fight,
                                                         Fighter pusher, int spell, Outcome leg)
        {
            for (int legs = 0; leg != null && legs < MaxPortalLegs; legs++)
            {
                var moved = leg.Sobre;
                if (!moved.IsAlive || !DisplacementCrossesPortals(leg.Efecto.EffectId)
                    || !PortalCatches(fight, moved, moved.CellId)
                    || !await CrossPortalAsync(stream, fight, moved, walkedIn: true))
                {
                    await RefreshPortalsAsync(fight);
                    return;
                }

                leg = EffectEngine.PastThePortal(fight, pusher, leg);
                if (leg == null) return;
                await ATodosAsync(fight, CombatActions.Displacement(pusher.Id, FightProtocol.Alejarse, moved.Id, leg.CasillaDesde, leg.CasillaHasta));
                Program.LogDebug($"[Portal] Spell {spell} goes on moving {moved.Id} from the way out, " +
                                 $"{leg.CasillaDesde} to {leg.CasillaHasta}.");
                await DanoDeColisionAsync(stream, fight, pusher, leg);
            }
        }

        /// <summary>
        /// The effects whose displacement takes a fighter through a portal he is moved onto: the
        /// pushes, the pulls, the steps back and forward. Measured on the step back (1041) of
        /// Odisea; the rest of the family INFERRED alike. A teleport onto a portal does not.
        /// </summary>
        internal static bool DisplacementCrossesPortals(int effect)
            => effect is World.Combat.EffectSupport.Push or World.Combat.EffectSupport.Pull
                      or World.Combat.EffectSupport.PushWithoutDamage
                      or World.Combat.EffectSupport.PushToTargetCell or World.Combat.EffectSupport.PullToTargetCell
                      or 1041 or 1042 or 1021 or 1022;

        // ─── Casting through ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// Where a spell aimed at a portal comes out, and through which portals: null when it is
        /// not projected -- no portal on the cell, the portal off, a level flagged <see cref="SpellLevelFlags.PortalProjectionForbidden"/>, or a spell that
        /// switches portals off (Neutral aimed at one switches it off: "usar neutral", frames 2,
        /// 14, 72 and 85, four portals out of four).
        /// </summary>
        /// <remarks>
        /// Portal itself goes through, and lays its portal where it comes out. The client draws it
        /// so when a Portal is aimed at a portal, and its level carries no
        /// PortalProjectionForbidden; it was kept out with Neutral, as "a spell about portals",
        /// and laid nothing -- the aimed cell already held one. No capture casts it so.
        /// <para>
        /// "Teleportal Imposible" (678, on the Selatrop's enemies for the first turn) keeps its
        /// bearer from crossing, not his spells: the client asks no state of the caster before it
        /// projects (flc.bgga, 3.6.10.11), and drew beyond the portals a spell that here fell on
        /// the portal itself.
        /// </para>
        /// The cell is -1 when the aim leads off the board.
        /// </remarks>
        internal static (List<Portal> Chain, int Cell)? Projection(FightInstance fight, Fighter caster, int cell,
                                                                     IEnumerable<SpellEffect> effects, int flags = 0)
        {
            if (fight.Portales.Count == 0 || caster == null || GuildRaidReina.InJailPhase(fight)) return null;
            if ((flags & SpellLevelFlags.PortalProjectionForbidden) != 0) return null;
            var entry = fight.Portales.At(cell);
            if (entry == null || !entry.Active || !caster.IsAlive) return null;
            if (effects != null && effects.Any(e => e.EffectId == EffectEngine.DesactivaUnPortal)) return null;

            var chain = fight.Portales.Chain(entry, fight.OccupantOf);
            if (chain.Count < 2) return null;
            return (chain, PortalNetwork.Projection(caster.CellId, entry.Cell, chain[chain.Count - 1].Cell));
        }

        /// <summary>
        /// Whether a projected spell may land where it does: on ground of the board and, when it
        /// needs sight, on a cell seen from the way out. The client offers the portal only then
        /// (flc.bgge and bggi), and says so: «Les restrictions de lignes de vue sur les sorts
        /// s'appliquent même s'ils sont lancés au travers du réseau et que la cellule d'arrivée
        /// théorique se trouve derrière un obstacle».
        /// </summary>
        internal static Game.TextInformationEvent RefusedBeyondThePortals(FightInstance fight, IReadOnlyList<Portal> chain,
                                                                          int lands, bool needsSight)
        {
            if (!MapGeometry.IsValid(lands) || !PisableEnCombate(fight, lands)) return CastRefusal.CellNotValid;
            int exit = chain[chain.Count - 1].Cell;
            return needsSight && lands != exit && !BoardOf(fight).Sees(exit, lands) ? CastRefusal.OutOfSight : null;
        }

        // ─── Following ────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// "Sigue al lanzador" (2184): the follower walks up to his leader, as far as the effect's
        /// die, and stops in contact. His own walk in his name, inside the cast -- jto 4, jsj, jwi
        /// -- with no MP spent and the leader's facing: "jsj f1=[287, 273] f2=3 f5=-12" at frame
        /// 2125 of the Osamodas capture, his summon following him to 260.
        /// </summary>
        internal static async Task FollowAsync(FightInstance fight, Fighter follower, Fighter leader, int steps)
        {
            if (follower == null || leader == null || !follower.IsAlive || !leader.IsAlive) return;
            if (MapGeometry.Distance(follower.CellId, leader.CellId) <= 1) return;
            // Made to walk by another's spell: an Indesplazable one, or one rooted, stays put.
            if (EffectEngine.NoSeDejaMover(follower)) return;

            var walkable = MapManager.GetFightWalkable(fight);
            var occupied = new HashSet<int>(fight.DisabledCells);
            foreach (var other in fight.Todos)
                if (other != null && other.IsAlive && !other.EstaCargado && other != follower) occupied.Add(other.CellId);

            List<int> best = null;
            foreach (int beside in MapGeometry.GetNeighbors(leader.CellId))
            {
                if (occupied.Contains(beside)) continue;
                if (walkable != null && !walkable.Contains(beside)) continue;
                var path = MapGeometry.FindShortestPath(follower.CellId, beside, walkable, occupied);
                if (path.Count < 2) continue;
                if (best == null || path.Count < best.Count) best = path;
            }
            if (best == null) return;
            if (best.Count - 1 > steps) best = best.Take(steps + 1).ToList();

            int facing = leader.LastFacing >= 0 ? leader.LastFacing : StepOrientation(best[best.Count - 2], best[best.Count - 1]);
            await ATodosAsync(fight, new Game.SequenceStartEvent(Game.SequenceType.Move));
            // Unseen, to his own side alone, as his own steps (AnnounceStretchAsync).
            var followed = new Game.GameMapMovementEvent(best.ToArray(), follower.Id, false);
            if (MonsterTactics.IsInvisible(follower)) await ASuBandoAsync(fight, follower.TeamId, followed);
            else await ATodosAsync(fight, followed);
            await ATodosAsync(fight, new Game.SequenceEndEvent(fight.SiguienteAccion(), follower.Id));
            follower.MoverA(best[best.Count - 1]);
            follower.LastFacing = facing;
            CarriedFollows(fight, follower);
            Program.LogDebug($"[Fight] {follower.Id} follows {leader.Id}: {best[0]} to {best[best.Count - 1]}.");
            await RefreshPortalsAsync(fight);
        }

        /// <summary>
        /// "Sigue al objetivo" (2187): the walker goes up to the target by the shortest way to a
        /// free cell beside him, as far as the MP he holds, and spends them: his own walk
        /// (WalkPathAsync -- tackles paid, the MP left told). The guide's Prismantique "dépense
        /// ses PM pour se rapprocher de l'attaquant". Not his being moved: a statue that cannot
        /// be moved still walks (its 7185 is cantBeMoved).
        /// </summary>
        /// <remarks>
        /// It goes off when he is hit (DBE), in somebody else's turn, where the MP in his hand are
        /// what his last turn left: he walks with the MP that count for him then, the ones his
        /// next turn starts with (EffectEngine.PuntosQueCuentan). INFERRED: whether MP spent
        /// out of his turn are owed by the next one -- the guide's "puis récupère ses PM de base",
        /// the +100 % MP row (2848) that follows, says they are -- is not known; here they are not.
        /// </remarks>
        internal static async Task ApproachAsync(NetworkStream stream, FightInstance fight, Fighter walker, Fighter target)
        {
            if (walker == null || target == null || !walker.IsAlive || !target.IsAlive || walker == target) return;
            if (walker.EstaCargado) return;
            if (fight.CurrentFighter != walker)
                walker.CurrentMP = Managers.EffectEngine.PuntosQueCuentan(fight, walker, Fighter.CaracteristicaDePuntosDeMovimiento, fight.RoundNumber);
            if (walker.CurrentMP <= 0) return;
            if (MapGeometry.Distance(walker.CellId, target.CellId) <= 1
                || target.ExtraCells.Any(c => MapGeometry.Distance(walker.CellId, c) <= 1)) return;

            var path = ApproachPath(fight, walker, target);
            if (path == null) return;
            if (path.Count - 1 > walker.CurrentMP) path = path.Take(walker.CurrentMP + 1).ToList();
            var walked = await WalkPathAsync(fight, walker, path, stream: stream);
            Program.LogDebug($"[Fight] {walker.Id} goes up to {target.Id} (2187): {path[0]} to {walked[walked.Count - 1]}.");
        }

        /// <summary>The shortest way from the walker to a free ground cell beside the target, or null.</summary>
        internal static List<int> ApproachPath(FightInstance fight, Fighter walker, Fighter target)
        {
            var walkable = MapManager.GetFightWalkable(fight);
            var occupied = new HashSet<int>(fight.DisabledCells);
            foreach (var other in fight.Todos)
                if (other != null && other.IsAlive && !other.EstaCargado && other != walker)
                {
                    occupied.Add(other.CellId);
                    occupied.UnionWith(other.ExtraCells);
                }

            List<int> best = null;
            foreach (int body in target.ExtraCells.Prepend(target.CellId))
                foreach (int beside in MapGeometry.GetNeighbors(body))
                {
                    if (occupied.Contains(beside)) continue;
                    if (walkable != null && !walkable.Contains(beside)) continue;
                    var path = MapGeometry.FindShortestPath(walker.CellId, beside, walkable, occupied);
                    if (path.Count < 2) continue;
                    if (best == null || path.Count < best.Count) best = path;
                }
            return best;
        }
    }
}
