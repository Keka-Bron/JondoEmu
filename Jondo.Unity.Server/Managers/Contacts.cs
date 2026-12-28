using System.Collections.Generic;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The friends window's in-game lists, per account: the contacts one has added, the players
    /// one has blocked and the ones one ignores.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A contact is one-way: adding someone puts him in one's own list only. Two accounts that
    /// have added each other are mutual friends, and only they see each other playing (character,
    /// level, class, whether in a fight); a one-way contact shows his account and nothing else.
    /// That is the split the client draws between its «mutual friends» and «contacts» sections,
    /// and the real server's lists keep them apart.
    /// </para>
    /// <para>
    /// Contacts and blocks are kept in world.db, in a table created at first use:
    /// </para>
    /// <code>
    ///   AccountContacts (AccountId, OtherId, Kind)   Kind 0 contact, 1 blocked
    ///   AccountConnectionWarnings (AccountId)        warned when a mutual friend connects
    ///   AccountAchievementWarnings (AccountId)       warned when a contact completes an achievement
    ///   AccountPermanentDeathWarnings (AccountId)    warned when a contact dies for good
    /// </code>
    /// <para>
    /// Ignoring lasts the session: it is kept in memory and forgotten when the account leaves.
    /// </para>
    /// </remarks>
    public static class Contacts
    {
        public const int Contact = 0;
        public const int Blocked = 1;

        private static readonly ContactBook World = new(() => DatabaseManager.WorldConnectionString);

        /// <summary>The accounts this one has added, oldest first.</summary>
        public static IReadOnlyList<long> ContactsOf(long accountId) => World.ContactsOf(accountId);

        /// <summary>The accounts this one has blocked, oldest first.</summary>
        public static IReadOnlyList<long> BlockedOf(long accountId) => World.BlockedOf(accountId);

        /// <summary>The accounts this one ignores this session.</summary>
        public static IReadOnlyList<long> IgnoredOf(long accountId) => World.IgnoredOf(accountId);

        /// <summary>The accounts that have this one among their contacts.</summary>
        public static IReadOnlyList<long> ListedBy(long accountId) => World.ListedBy(accountId);

        public static bool IsContact(long accountId, long otherId) => World.IsContact(accountId, otherId);

        public static bool IsBlocked(long accountId, long otherId) => World.IsBlocked(accountId, otherId);

        public static bool IsIgnored(long accountId, long otherId) => World.IsIgnored(accountId, otherId);

        /// <summary>Both have added each other: they see each other playing.</summary>
        public static bool AreMutual(long a, long b) => World.AreMutual(a, b);

        /// <summary>Whether a player keeps another away: blocked, or ignored this session.</summary>
        public static bool Shuts(long accountId, long otherId) => World.Shuts(accountId, otherId);

        /// <summary>Puts another account in one of the lists; false if it was there already.</summary>
        public static bool Add(long accountId, long otherId, int kind) => World.Add(accountId, otherId, kind);

        /// <summary>Takes another account out of one of the lists; false if it was not there.</summary>
        public static bool Remove(long accountId, long otherId, int kind) => World.Remove(accountId, otherId, kind);

        /// <summary>Ignores another account until this one leaves; false if it was ignored already.</summary>
        public static bool Ignore(long accountId, long otherId) => World.Ignore(accountId, otherId);

        /// <summary>Stops ignoring another account; false if it was not ignored.</summary>
        public static bool Unignore(long accountId, long otherId) => World.Unignore(accountId, otherId);

        /// <summary>
        /// Whether the account wants to hear when a mutual friend connects: the friends window's
        /// «Avertir quand mes amis se connectent», kept in world.db as AccountConnectionWarnings.
        /// </summary>
        public static bool WarnsOnConnection(long accountId) => World.WarnsOnConnection(accountId);

        public static void SetWarnsOnConnection(long accountId, bool warns) => World.SetWarnsOnConnection(accountId, warns);

        /// <summary>
        /// Whether the account wants to hear when a contact completes an achievement: a toggle of
        /// Options' game category (kpb), kept in world.db as AccountAchievementWarnings.
        /// </summary>
        public static bool WarnsOnAchievement(long accountId) => World.WarnsOnAchievement(accountId);

        public static void SetWarnsOnAchievement(long accountId, bool warns) => World.SetWarnsOnAchievement(accountId, warns);

        /// <summary>
        /// Whether the account wants to hear when a contact's character dies for good (the hardcore
        /// servers' permanent death): a toggle of Options' game category (koc), kept in world.db as
        /// AccountPermanentDeathWarnings.
        /// </summary>
        public static bool WarnsOnPermanentDeath(long accountId) => World.WarnsOnPermanentDeath(accountId);

        public static void SetWarnsOnPermanentDeath(long accountId, bool warns) => World.SetWarnsOnPermanentDeath(accountId, warns);

        /// <summary>The account left: the session's ignored list goes with it.</summary>
        public static void ForgetSession(long accountId) => World.ForgetSession(accountId);
    }
}
