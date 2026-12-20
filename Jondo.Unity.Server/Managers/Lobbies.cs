using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The party search's announcements («Búsqueda de grupo», the client's lobbies): a player posts
    /// one for an activity and others apply to it, or join it outright when it says so.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read off the client (Core.UILogic.GroupSearch.Lobbies, the services fgk and fgr) and the
    /// capture «busqueda de grupo-crear anuncio-postularse a otro-autoeliminacion de mi anuncio».
    /// The kinds are the client's LobbyType: 1 dungeon, 2 quest, 3 raid, 4 wanted notice,
    /// 5 archmonster, 6 Kolizeum, 7 Infinite Dream. The owner is a member of his own announcement,
    /// as the capture's lists have him in both f11 and f12.
    /// </para>
    /// <para>
    /// The result codes are the client's own: each answer's handler turns them into its text, and
    /// those texts say what each one means (fgr.beqw, bequ, beqv, bera, beqx).
    /// </para>
    /// <para>
    /// Announcements live in memory, as a party does: a restart empties the board. An owner who is
    /// not connected has his announcement left off the board until he is back.
    /// </para>
    /// </remarks>
    public static class Lobbies
    {
        /// <summary>A player as an announcement shows him (joa).</summary>
        public sealed record Player(long CharacterId, string Uid, string Name, int Breed, int Level, int Sex, DateTime Since);

        public sealed class Lobby
        {
            public string Uid { get; init; } = Guid.NewGuid().ToString();
            public int Type { get; init; }
            public int ActivityId { get; init; }
            public int GroupSize { get; init; }
            public bool AutoJoin { get; init; }
            public List<int> Tags { get; set; } = new();
            public List<int> Successes { get; init; } = new();
            public int MinLevel { get; init; }
            public string Description { get; set; } = "";
            public DateTime Created { get; init; } = DateTime.UtcNow;
            public Player Owner { get; init; }
            public List<Player> Members { get; } = new();
            public List<Player> Applicants { get; } = new();
            public List<Player> Rejected { get; } = new();

            public bool IsFull => Members.Count >= GroupSize;
        }

        /// <summary>What an announcement asks for, as the creation form (jnv) sends it.</summary>
        public sealed record Spec(int Type, int ActivityId, int GroupSize, bool AutoJoin, IReadOnlyList<int> Tags,
                                  IReadOnlyList<int> Successes, int MinLevel, string Description);

        // ─── Limits ─────────────────────────────────────────────────────────

        /// <summary>The kinds the client knows (LobbyType 1 to 7).</summary>
        public const int FirstType = 1, LastType = 7;

        /// <summary>A party is two to eight.</summary>
        public const int MinGroupSize = 2, MaxGroupSize = 8;

        /// <summary>
        /// INFERRED: how many applications an announcement takes and a player sends at once -- the
        /// client has a text for each limit (lobbyFullApply, playerFullApply) but no figure.
        /// </summary>
        public const int MaxApplicants = 20, MaxApplications = 10;

        public const int MaxDescription = 300;

        private static readonly List<Lobby> _all = new();
        private static readonly object _lock = new();
        private static readonly ConcurrentDictionary<long, string> _uids = new();

        /// <summary>
        /// A character's own uid on the board (joa f5): the same in every announcement, as the
        /// capture's «6917336a-…» is in his own and in the one he joined.
        /// </summary>
        public static string UidOf(long characterId) => _uids.GetOrAdd(characterId, _ => Guid.NewGuid().ToString());

        public static void Clear()
        {
            lock (_lock) _all.Clear();
        }

        /// <summary>
        /// Something read off the announcements while nobody changes them: their lists are changed
        /// by every player's session, and writing one out while another session adds to it throws.
        /// </summary>
        public static T Read<T>(Func<T> read)
        {
            lock (_lock) return read();
        }

        /// <summary>The board: every announcement whose owner is on, the oldest first.</summary>
        public static List<Lobby> Board(Func<long, bool> online)
        {
            lock (_lock) return _all.Where(l => online(l.Owner.CharacterId)).OrderBy(l => l.Created).ToList();
        }

        public static Lobby ByUid(string uid)
        {
            lock (_lock) return _all.FirstOrDefault(l => l.Uid == uid);
        }

        public static Lobby OwnedBy(long characterId)
        {
            lock (_lock) return _all.FirstOrDefault(l => l.Owner.CharacterId == characterId);
        }

        /// <summary>The announcement a character is a member of, not as its owner.</summary>
        public static Lobby JoinedBy(long characterId)
        {
            lock (_lock)
                return _all.FirstOrDefault(l => l.Owner.CharacterId != characterId &&
                                                l.Members.Any(m => m.CharacterId == characterId));
        }

        /// <summary>The announcements a character has applied to and is waiting on.</summary>
        public static List<Lobby> AppliedBy(long characterId)
        {
            lock (_lock) return _all.Where(l => l.Applicants.Any(a => a.CharacterId == characterId)).ToList();
        }

        /// <summary>
        /// A player posts an announcement; he is its owner and first member. One at a time, and not
        /// while he is someone else's member.
        /// </summary>
        public static (LobbyWriteResult Code, Lobby? Lobby) Create(Player owner, Spec spec, bool clearApplications = true,
            IReadOnlyList<Player>? party = null)
        {
            if (spec.Type < FirstType || spec.Type > LastType) return (LobbyWriteResult.InvalidActivityType, null);
            if (spec.GroupSize < MinGroupSize || spec.GroupSize > MaxGroupSize) return (LobbyWriteResult.InvalidGroupSize, null);
            if ((spec.Description ?? "").Length > MaxDescription) return (LobbyWriteResult.InvalidDescription, null);
            if (spec.MinLevel < 0) return (LobbyWriteResult.InvalidLevel, null);
            lock (_lock)
            {
                if (OwnedBy(owner.CharacterId) != null) return (LobbyWriteResult.AlreadyOwned, null);
                if (JoinedBy(owner.CharacterId) != null) return (LobbyWriteResult.AlreadyMember, null);
                if (!clearApplications && AppliedBy(owner.CharacterId).Count != 0) return (LobbyWriteResult.AlreadyApplying, null);

                var lobby = new Lobby
                {
                    Type = spec.Type,
                    ActivityId = spec.ActivityId,
                    GroupSize = spec.GroupSize,
                    AutoJoin = spec.AutoJoin,
                    Tags = (spec.Tags ?? Array.Empty<int>()).ToList(),
                    Successes = (spec.Successes ?? Array.Empty<int>()).ToList(),
                    MinLevel = spec.MinLevel,
                    Description = spec.Description ?? "",
                    Owner = owner,
                };
                lobby.Members.Add(owner);
#if JONDO_MODERN_PROTOCOL
                // Only the author can consent to clearing their applications. Leave other
                // players' commitments intact, and keep a seat open for recruitment.
                foreach (var member in party ?? [])
                {
                    long id = member.CharacterId;
                    if (member.Level < spec.MinLevel || lobby.Members.Any(m => m.CharacterId == id)
                        || _all.Any(l => l.Members.Any(m => m.CharacterId == id) || l.Applicants.Any(a => a.CharacterId == id)))
                        continue;
                    lobby.Members.Add(member);
                    if (lobby.IsFull) return (LobbyWriteResult.FullWithPartyMembers, null);
                }
#endif
                foreach (var other in _all) other.Applicants.RemoveAll(a => a.CharacterId == owner.CharacterId);
                _all.Add(lobby);
                return (LobbyWriteResult.Success, lobby);
            }
        }

        /// <summary>The owner edits his announcement: its tags and its text (jov).</summary>
        public static (LobbyWriteResult Code, Lobby? Lobby) Edit(long ownerId, IReadOnlyList<int> tags, string description)
        {
            if ((description ?? "").Length > MaxDescription) return (LobbyWriteResult.InvalidDescription, null);
            lock (_lock)
            {
                var lobby = _all.FirstOrDefault(l => l.Owner.CharacterId == ownerId);
                if (lobby == null) return (LobbyWriteResult.NotOwned, null);
                lobby.Tags = (tags ?? Array.Empty<int>()).ToList();
                lobby.Description = description ?? "";
                return (LobbyWriteResult.Success, lobby);
            }
        }

        /// <summary>The owner takes his announcement down; whoever was in it or waiting on it is out.</summary>
        public static (LobbyDeleteResult Code, Lobby? Lobby) Delete(long ownerId, string uid)
        {
            lock (_lock)
            {
                var lobby = _all.FirstOrDefault(l => l.Uid == uid);
                if (lobby == null || lobby.Owner.CharacterId != ownerId) return (LobbyDeleteResult.NotAuthor, null);
                _all.Remove(lobby);
                return (LobbyDeleteResult.Success, lobby);
            }
        }

        /// <summary>
        /// A player applies to an announcement: in at once when it takes anyone (AutoJoin), waiting
        /// for the owner's answer otherwise.
        /// </summary>
        public static (LobbyApplyResult Code, Lobby? Lobby) Apply(Player player, string uid)
        {
            lock (_lock)
            {
                var lobby = _all.FirstOrDefault(l => l.Uid == uid);
                if (lobby == null) return (LobbyApplyResult.InvalidAnnouncement, null);
                long id = player.CharacterId;
                if (_all.Any(l => l.Owner.CharacterId == id)) return (LobbyApplyResult.AlreadyOwner, lobby);
                if (_all.Any(l => l.Members.Any(m => m.CharacterId == id))) return (LobbyApplyResult.AlreadyMember, lobby);
                if (lobby.Applicants.Any(a => a.CharacterId == id)) return (LobbyApplyResult.AlreadyApplying, lobby);
                if (lobby.Rejected.Any(r => r.CharacterId == id)) return (LobbyApplyResult.Blacklisted, lobby);
                if (player.Level < lobby.MinLevel) return (LobbyApplyResult.CriteriaNotMet, lobby);
                if (lobby.IsFull) return (LobbyApplyResult.MembersFull, lobby);

                if (lobby.AutoJoin)
                {
                    foreach (var other in _all) other.Applicants.RemoveAll(a => a.CharacterId == id);
                    lobby.Members.Add(player);
                    return (LobbyApplyResult.Joined, lobby);
                }
                if (lobby.Applicants.Count >= MaxApplicants) return (LobbyApplyResult.ApplicationsFull, lobby);
                if (_all.Count(l => l.Applicants.Any(a => a.CharacterId == id)) >= MaxApplications)
                    return (LobbyApplyResult.PlayerApplicationsFull, lobby);
                lobby.Applicants.Add(player);
                return (LobbyApplyResult.Pending, lobby);
            }
        }

        /// <summary>
        /// A player leaves an announcement he is a member of, or takes his application back (jny).
        /// What he was in it, for whom to tell.
        /// </summary>
        public static (LobbyLeaveResult Code, Lobby? Lobby, Player? Was, bool WasMember) Leave(long characterId, string uid)
        {
            lock (_lock)
            {
                var lobby = _all.FirstOrDefault(l => l.Uid == uid);
                if (lobby == null) return (LobbyLeaveResult.InvalidAnnouncement, null, null, false);
                if (lobby.Owner.CharacterId == characterId) return (LobbyLeaveResult.NotInLobby, lobby, null, false);
                var member = lobby.Members.FirstOrDefault(m => m.CharacterId == characterId);
                if (member != null)
                {
                    lobby.Members.Remove(member);
                    return (LobbyLeaveResult.Success, lobby, member, true);
                }
                var applicant = lobby.Applicants.FirstOrDefault(a => a.CharacterId == characterId);
                if (applicant != null)
                {
                    lobby.Applicants.Remove(applicant);
                    return (LobbyLeaveResult.Success, lobby, applicant, false);
                }
                return (LobbyLeaveResult.NotInLobby, lobby, null, false);
            }
        }

        /// <summary>
        /// The owner answers an applicant (jom): in as a member, or out to the rejected, who cannot
        /// apply again until the owner throws them away (<see cref="Free"/>).
        /// </summary>
        public static (LobbyAnswerApplicationResult Code, Lobby? Lobby, Player? Applicant) Answer(long ownerId, string applicantUid, bool accept)
        {
            lock (_lock)
            {
                var lobby = _all.FirstOrDefault(l => l.Owner.CharacterId == ownerId);
                if (lobby == null) return (LobbyAnswerApplicationResult.NotOwned, null, null);
                var applicant = lobby.Applicants.FirstOrDefault(a => a.Uid == applicantUid);
                if (applicant == null) return (LobbyAnswerApplicationResult.NoApplicant, lobby, null);
                if (accept && lobby.IsFull) return (LobbyAnswerApplicationResult.ApplicantsFull, lobby, applicant);

                lobby.Applicants.Remove(applicant);
                if (!accept)
                {
                    lobby.Rejected.Add(applicant);
                    return (LobbyAnswerApplicationResult.Rejected, lobby, applicant);
                }
                if (_all.Any(l => l.Owner.CharacterId == applicant.CharacterId || l.Members.Any(m => m.CharacterId == applicant.CharacterId)))
                    return (LobbyAnswerApplicationResult.NoApplicant, lobby, applicant);
                foreach (var other in _all) other.Applicants.RemoveAll(a => a.CharacterId == applicant.CharacterId);
                var joined = applicant with { Since = DateTime.UtcNow };
                lobby.Members.Add(joined);
                return (LobbyAnswerApplicationResult.Accepted, lobby, joined);
            }
        }

        /// <summary>The owner throws rejected applicants away (joh): they may apply again.</summary>
        public static List<Player>? Free(long ownerId, IEnumerable<string> uids)
        {
            var wanted = uids.ToHashSet();
            lock (_lock)
            {
                var lobby = _all.FirstOrDefault(l => l.Owner.CharacterId == ownerId);
                if (lobby == null) return null;
                var freed = lobby.Rejected.Where(r => wanted.Contains(r.Uid)).ToList();
                lobby.Rejected.RemoveAll(r => wanted.Contains(r.Uid));
                return freed;
            }
        }
    }
}
