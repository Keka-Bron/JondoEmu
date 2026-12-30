using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The fights an alliance may come to defend -- its tax collectors' and its prisms' --, as
    /// its window's fights tab shows them, and the way in for its defenders.
    /// </summary>
    /// <remarks>
    /// The client keeps them in its alliance fights service (ffc): a list it is given whole when
    /// the tab opens (mdu, after a meq) and then moved one fight (meh, met, mdv) or one fighter (mdx,
    /// meu) at a time. Each fight's line has its defenders -- the tax collector or the prism first,
    /// whose look the line shows -- its attackers and a countdown while it waits; a free slot
    /// among the defenders is the button to join (mer), one's own to leave (mea). Every member
    /// connected is told every move, so the list is right whenever the tab opens.
    /// </remarks>
    public static class AllianceFights
    {
        /// <summary>A fight its alliance may defend.</summary>
        internal sealed class Defence
        {
            public SocialFightInformation Key { get; init; }
            public long AllianceId { get; init; }
            public long PlacementEndsMs { get; init; }
            public bool Fighting { get; set; }

            // Only JoiningPhase runs the tab's timer. Preserve the historical 1 -> 2 transition.
            public FightPhaseInfo Phase => Fighting ? new(0, FightPhase.PositioningPhase)
                : new(PlacementEndsMs, FightPhase.JoiningPhase);

            /// <summary>What it is that is defended, as the first defender of its line.</summary>
            public Func<Character> Defended { get; init; }
        }

        private static readonly ConcurrentDictionary<long, Defence> _open = new();

        internal static Defence Of(FightInstance fight) => fight != null && _open.TryGetValue(fight.FightId, out var d) ? d : null;

        internal static IEnumerable<Defence> All => _open.Values;

        /// <summary>
        /// A fight opening against something an alliance holds: its side will take the alliance's
        /// members, and its line will be in the alliance's fights.
        /// </summary>
        internal static Defence Open(FightInstance fight, SocialFightType kind, long mapId, long allianceId, Func<Character> defended)
        {
            fight.DefendingAllianceId = allianceId;
            var defence = new Defence
            {
                Key = new(kind, mapId, checked((int)fight.FightId)),
                AllianceId = allianceId,
                PlacementEndsMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + fight.Reglas.RelojDeColocacion * 100L,
                Defended = defended,
            };
            _open[fight.FightId] = defence;
            return defence;
        }

        /// <summary>
        /// The fight in the alliance's list: the fight (meh), what is defended as its first
        /// defender and each attacker (mdx).
        /// </summary>
        internal static async Task AnnounceAsync(FightInstance fight)
        {
            var defence = Of(fight);
            var alliance = defence == null ? null : AllianceStore.ById(defence.AllianceId);
            if (alliance == null) return;
            var key = defence.Key;
            await AllianceHandler.TellMembersAsync(alliance, new AllianceFightStartedEvent(key, defence.Phase));
            await AllianceHandler.TellMembersAsync(alliance, new AllianceFightFighterAddedEvent(defence.Defended(), key, Team.Defender));
            foreach (var attacker in fight.Azul.Where(f => !f.IsMonster && !f.EsInvocado).ToList())
            {
                await AllianceHandler.TellMembersAsync(alliance,
                    new AllianceFightFighterAddedEvent(AllianceFightMessages.Player(attacker.Id), key, Team.Challenger));
            }
        }

        /// <summary>The placement is over: the line stops waiting (met).</summary>
        internal static async Task StartedAsync(FightInstance fight)
        {
            var defence = Of(fight);
            if (defence == null) return;
            defence.Fighting = true;
            var alliance = AllianceStore.ById(defence.AllianceId);
            if (alliance == null) return;
            await AllianceHandler.TellMembersAsync(alliance, new AllianceFightPhaseUpdateEvent(defence.Key, defence.Phase));
        }

        /// <summary>The fight is over: off the list (mdv). Returns what it was, or null.</summary>
        internal static async Task<Defence> CloseAsync(FightInstance fight)
        {
            if (fight == null || !_open.TryRemove(fight.FightId, out var defence)) return null;
            var alliance = AllianceStore.ById(defence.AllianceId);
            if (alliance != null)
            {
                await AllianceHandler.TellMembersAsync(alliance, new AllianceFightFinishedEvent(defence.Key));
            }
            return defence;
        }

        /// <summary>Whether this character is of the alliance that defends this fight.</summary>
        internal static bool IsDefender(FightInstance fight, long characterId)
            => fight.DefendingAllianceId != 0 && AllianceStore.AllianceOf(characterId)?.Id == fight.DefendingAllianceId;

        /// <summary>
        /// The fights tab opened (meq): the alliance's fights, each with its defenders -- what is
        /// defended first -- its attackers and its phase (mdu).
        /// </summary>
        public static async Task ListenAsync(GameSession session)
        {
            var alliance = AllianceStore.AllianceOf(session.CharacterId);
            if (alliance == null) return;

            var lines = new List<SocialFight>();
            foreach (var defence in _open.Values.Where(d => d.AllianceId == alliance.Id).OrderBy(d => d.Key.FightId))
            {
                var fight = FightHandler.FightById(defence.Key.FightId);
                if (fight == null) continue;
                var defenders = fight.Rojo.Where(f => !f.IsMonster && !f.EsInvocado)
                    .Select(f => AllianceFightMessages.Player(f.Id)).Prepend(defence.Defended()).ToArray();
                var attackers = fight.Azul.Where(f => !f.IsMonster && !f.EsInvocado)
                    .Select(f => AllianceFightMessages.Player(f.Id)).ToArray();
                lines.Add(new(attackers, defenders, defence.Phase, defence.Key));
            }
            await session.SendAsync(new AllianceFightsInformationEvent(lines));
        }

        /// <summary>«No puedes unirte al recaudador. Estás ocupado.», info 1/217.</summary>
        private const int Busy = 217;

        /// <summary>
        /// A member comes to defend (mer, a free slot of the fight's line): into the fight on the
        /// defenders' side while it is being placed, from wherever he stands.
        /// </summary>
        public static async Task JoinAsync(GameSession session, SocialFightInformation? key, long? replace = null)
        {
            if (replace == 0 || replace == session.CharacterId || Resolve(key) is not { } defence) return;
            var fight = FightHandler.FightById(defence.Key.FightId);
            var alliance = AllianceStore.ById(defence.AllianceId);
            if (fight == null || alliance == null || AllianceStore.AllianceOf(session.CharacterId)?.Id != alliance.Id) return;
            await FightHandler.InTurnAsync(fight, () => DefendAsync(session, fight, defence, alliance, replace));
        }

        private static Defence? Resolve(SocialFightInformation? key)
            => key != null && _open.TryGetValue(key.FightId, out var defence) && defence.Key == key ? defence : null;

        /// <summary>Joining the defence, under the fight's turn: the check and the place taken at once.</summary>
        private static async Task DefendAsync(GameSession session, FightInstance fight, Defence defence,
                                              AllianceStore.Alliance alliance, long? replace)
        {
            var me = session.State;
            if (Of(fight) != defence || fight.State != FightState.Placement) return;
            if (me.IsInFight || me.FightId != 0 || FightHandler.FightOf(me.CharacterId) != null)
            {
                await session.SendAsync(InfoMessages.Error(Busy));
                return;
            }
            // SwapPlaces names a defender. With room it is an ordinary join; only a full
            // placement requires releasing that seat, after checking the requester is free.
            var refusal = fight.CanJoin(FightInstance.Rojos, FightHandler.CapOf(fight));
            if (replace is long target && refusal == FightInstance.JoinRefusal.TeamFull)
            {
                if (fight.EquipoDe(target) != FightInstance.Rojos || SessionRegistry.FindByCharacter(target) is not { } other) return;
                using (SessionContext.Push(other)) await FightHandler.LeavePlacementAsync(fight);
                refusal = fight.CanJoin(FightInstance.Rojos, FightHandler.CapOf(fight));
            }
            if (refusal != FightInstance.JoinRefusal.None) return;

            var leftMap = session.Map;
            if (!await FightHandler.JoinFightAsync(session, fight, FightInstance.Rojos, autoJoining: false)) return;
            await leftMap.SendAsync(new ContextRemoveElementEvent(me.CharacterId),
                session.Id, fightId: 0);

            await AllianceHandler.TellMembersAsync(alliance,
                new AllianceFightFighterAddedEvent(AllianceFightMessages.Player(me.CharacterId), defence.Key, Team.Defender));
            Program.LogDebug($"[AllianceFights] {me.CharacterName} comes to defend in fight #{fight.FightId}.");
        }

        /// <summary>
        /// A defender takes himself off (mea, his own slot of the line): out of the fight as
        /// anybody leaving its placement.
        /// </summary>
        public static async Task LeaveAsync(GameSession session, SocialFightInformation? key)
        {
            if (Resolve(key) is not { } defence) return;
            var fight = FightHandler.FightById(defence.Key.FightId);
            long me = session.CharacterId;
            if (fight == null) return;
            await FightHandler.InTurnAsync(fight, async () =>
            {
                if (Of(fight) != defence || fight.State != FightState.Placement
                    || fight.EquipoDe(me) != FightInstance.Rojos)
                    return;
                await FightHandler.LeavePlacementAsync(fight);
            });
        }

        /// <summary>Somebody left one of these fights in its placement: off its line (meu).</summary>
        internal static async Task FighterLeftAsync(FightInstance fight, long characterId)
        {
            var defence = Of(fight);
            var alliance = defence == null ? null : AllianceStore.ById(defence.AllianceId);
            if (alliance == null) return;
            await AllianceHandler.TellMembersAsync(alliance, new AllianceFightFighterRemovedEvent(characterId, defence.Key));
        }
    }
}
