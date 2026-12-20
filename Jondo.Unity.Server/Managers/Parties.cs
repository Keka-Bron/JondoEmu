using Jondo.Unity.ServerMods;
using Jondo.Unity.Server.Mods;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The parties: who goes with whom and who leads.
    ///
    /// ─── The identifier ─────────────────────────────────────────────────────────────────────
    ///
    /// A party has its own number, and it is nobody's: in the four captures 69145,
    /// 69158, 69186 and 71272 come out, consecutive and low, that is a server counter. Here it is done the same
    /// and it starts where they do, so that the numbers look the way the client expects.
    ///
    /// ─── It is not stored in the database ───────────────────────────────────────────────────
    ///
    /// A party lasts as long as the session: if the server goes down, there is no party to recover,
    /// just like in the real game. That is why it lives in memory and not in SQLite.
    ///
    /// ─── The rules that come from the captures ──────────────────────────────────────────────
    ///
    /// A party with ONE person breaks up: on declining the invitation, the real server sends the
    /// <c>iko</c> and the <c>imy</c> stuck together, in the same TCP segment. That is, inviting creates the
    /// party before the other answers, and if he says no, it breaks up on its own.
    ///
    /// And the places are eight, which is what the ing's f10 and the ijz's f3 carry.
    /// </summary>
    public static class Parties
    {
        /// <summary>How many people fit. From the ing's f10 and the ijz's f3.</summary>
        public const int MaxMembers = 8;

        /// <summary>Where the numbers start, so that they look like the real ones.</summary>
        private const int FirstId = 69000;

        public sealed class Party
        {
            public int Id { get; init; }

            /// <summary>Who leads. It is the ing's f4.</summary>
            public long LeaderId { get; set; }

            /// <summary>The ones already inside, in the order they joined.</summary>
            public List<long> Members { get; } = new();

            /// <summary>The ones with the invitation open: invitee → who invited him.</summary>
            public Dictionary<long, long> Pending { get; } = new();

            internal bool AutoFollowEnabled { get; set; } = true;
            internal HashSet<long> AutoFollowers { get; } = [];
            // The client acknowledges a server-initiated stop with its own unfollow request.
            internal HashSet<long> AwaitingStop { get; } = [];
            internal HashSet<long> TravelStopped { get; } = [];

            // A viewer may track several members independently of walking after the leader.
            internal Dictionary<(long Viewer, long Target), Marker> Markers { get; } = [];

            /// <summary>The members who pledged to stay, the window's lock (ila).</summary>
            public HashSet<long> Loyal { get; } = new();

            public object Gate { get; } = new();
        }

        private static int _next = FirstId;
        private static readonly ConcurrentDictionary<int, Party> _parties = new();

        /// <summary>Which party each character is in, whether inside or invited.</summary>
        private static readonly ConcurrentDictionary<long, int> _of = new();

        public static Party? Get(int id) => _parties.TryGetValue(id, out var p) ? p : null;

        /// <summary>A character's party, whether he is inside or has an open invitation.</summary>
        public static Party? Of(long characterId)
            => _of.TryGetValue(characterId, out int id) ? Get(id) : null;

        /// <summary>Is he INSIDE a party? Having an open invitation does not count.</summary>
        public static bool IsInParty(long characterId)
        {
            var party = Of(characterId);
            if (party == null) return false;
            lock (party.Gate) return party.Members.Contains(characterId);
        }

        /// <summary>
        /// Creates the party around whoever invites. The real server creates it on sending the ime,
        /// before the other answers: that is why the ing with a single member arrives at once.
        /// </summary>
        public static Party Create(long leaderId)
        {
            var party = new Party { Id = System.Threading.Interlocked.Increment(ref _next), LeaderId = leaderId };
            party.Members.Add(leaderId);
            _parties[party.Id] = party;
            _of[leaderId] = party.Id;
            return party;
        }

        /// <summary>
        /// Leaves the invitation open. False if the invitee is already in some party.
        ///
        /// If he already had it open and the same one invites him again, it is fine all the same and it is sent to him
        /// again: closing the little window with the cross does not tell the server, and if this were not allowed, the
        /// invitee would be stuck forever, unable to be invited again.
        /// </summary>
        public static bool Invite(Party party, long guestId, long hostId)
        {
            if (IsInParty(guestId)) return false;

            lock (party.Gate)
            {
                if (party.Pending.TryGetValue(guestId, out long antes)) return antes == hostId;
                if (party.Members.Count + party.Pending.Count >= MaxMembers) return false;
                party.Pending[guestId] = hostId;
            }
            _of[guestId] = party.Id;
            return true;
        }

        /// <summary>Accepts: goes from guest to member.</summary>
        public static bool Accept(Party party, long guestId)
        {
            lock (party.Gate)
            {
                if (!party.Pending.Remove(guestId)) return false;
                if (party.Members.Contains(guestId)) return true;
                party.Members.Add(guestId);
            }
            _of[guestId] = party.Id;
            return true;
        }

        /// <summary>Declines. Returns who had invited, or zero if there was no such invitation.</summary>
        public static long Refuse(Party party, long guestId)
        {
            long host;
            lock (party.Gate)
            {
                if (!party.Pending.TryGetValue(guestId, out host)) return 0;
                party.Pending.Remove(guestId);
            }
            _of.TryRemove(guestId, out _);
            return host;
        }

        public readonly record struct Marker(long Viewer, long Target, int X, int Y);
        public sealed record Departure(IReadOnlyList<long> Remaining, bool Dissolved, long NewLeader, Marker[] Removed);

        /// <summary>
        /// Leaves the party. Returns who has to be told and whether the party has broken up.
        ///
        /// If the one leaving was the leader, the next one who joined leads: a party without a leader the
        /// client does not understand, and leaving the lead with someone who is no longer there is worse.
        /// </summary>
        public static Departure Leave(Party party, long characterId)
        {
            bool dissolved;
            long newLeader = 0;
            List<long> remaining;
            Marker[] removed;

            lock (party.Gate)
            {
                party.Members.Remove(characterId);
                party.Pending.Remove(characterId);
                party.AutoFollowers.Remove(characterId);
                party.AwaitingStop.Remove(characterId);
                party.TravelStopped.Remove(characterId);

                // Someone's companion leads nobody: he has no client to lead from.
                if (party.LeaderId == characterId && party.Members.Count > 0)
                {
                    party.LeaderId = ServerModHooks.Get<IPartyMembershipPolicy>()?.ChoosePartyLeader(party.Members) ?? party.Members[0];
                    newLeader = party.LeaderId;
                    ResetLeader(party);
                }

                // Nor is a party of companions alone one: there is nobody left in it to play.
                dissolved = party.Members.Count <= 1 || ServerModHooks.Get<IPartyMembershipPolicy>()?.HasPartyLeader(party.Members) == false;
                remaining = new List<long>(party.Members);
                removed = party.Markers.Values.Where(m => dissolved || m.Viewer == characterId || m.Target == characterId).ToArray();
                foreach (var marker in removed) party.Markers.Remove((marker.Viewer, marker.Target));
            }

            _of.TryRemove(characterId, out _);
            if (dissolved) Dissolve(party);
            return new(remaining, dissolved, newLeader, removed);
        }

        /// <summary>Hands over the lead. False if the recipient is not inside.</summary>
        public static bool Promote(Party party, long newLeaderId)
        {
            lock (party.Gate)
            {
                if (party.LeaderId == newLeaderId || !party.Members.Contains(newLeaderId)) return false;
                party.LeaderId = newLeaderId;
                ResetLeader(party);
            }
            return true;
        }

        /// <summary>Breaks up the party and lets everyone go.</summary>
        public static Marker[] Dissolve(Party party)
        {
            long[] todos;
            Marker[] removed;
            lock (party.Gate)
            {
                todos = party.Members.Concat(party.Pending.Keys).ToArray();
                party.Members.Clear();
                party.Pending.Clear();
                ResetLeader(party);
                removed = party.Markers.Values.ToArray();
                party.Markers.Clear();
            }
            foreach (long quien in todos) _of.TryRemove(quien, out _);
            _parties.TryRemove(party.Id, out _);
            return removed;
        }

        /// <summary>The members, to send something to all of them.</summary>
        public static IReadOnlyList<long> MembersOf(Party party)
        {
            lock (party.Gate) return new List<long>(party.Members);
        }

        // ─── Following ──────────────────────────────────────────────────────────

        private static void ResetLeader(Party party)
        {
            party.AutoFollowEnabled = true;
            party.AutoFollowers.Clear();
            party.AwaitingStop.Clear();
            party.TravelStopped.Clear();
        }

        public static Party? Follow(long characterId, out bool isNew) => Follow(characterId, out isNew, out _);

        internal static Party? Follow(long characterId, out bool isNew, out bool resume)
        {
            isNew = resume = false;
            var party = Of(characterId);
            if (party == null) return null;

            lock (party.Gate)
            {
                if (!party.AutoFollowEnabled || party.LeaderId == characterId || !party.Members.Contains(characterId))
                    return null;
                isNew = party.AutoFollowers.Add(characterId);
                party.AwaitingStop.Remove(characterId);
                resume = party.TravelStopped.Remove(characterId);
            }
            return party;
        }

        public static long Unfollow(long characterId)
        {
            var party = Of(characterId);
            if (party == null) return 0;
            lock (party.Gate)
            {
                if (!party.AutoFollowers.Remove(characterId) && !party.AwaitingStop.Remove(characterId)) return 0;
                return party.LeaderId;
            }
        }

        public static IReadOnlyList<long> FollowersOf(long characterId)
        {
            var party = Of(characterId);
            if (party == null) return Array.Empty<long>();

            lock (party.Gate)
            {
                return party.LeaderId == characterId && party.AutoFollowEnabled
                    ? party.AutoFollowers.ToArray() : Array.Empty<long>();
            }
        }

        internal static Marker? Track(Party party, long viewer, long target, MapInfo map)
        {
            lock (party.Gate)
            {
                if (viewer == target || !party.Members.Contains(viewer) || !party.Members.Contains(target)) return null;
                var marker = new Marker(viewer, target, map.PosX, map.PosY);
                party.Markers[(viewer, target)] = marker;
                return marker;
            }
        }

        internal static Marker? Untrack(Party party, long viewer, long target)
        {
            lock (party.Gate) return party.Markers.Remove((viewer, target), out var old) ? old : null;
        }

        internal static Marker[] UpdateMarkers(Party party, long target, MapInfo map)
        {
            lock (party.Gate)
            {
                var updates = party.Markers.Values.Where(m => m.Target == target)
                    .Select(m => m with { X = map.PosX, Y = map.PosY }).ToArray();
                foreach (var marker in updates) party.Markers[(marker.Viewer, target)] = marker;
                return updates;
            }
        }
    }
}
