using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What an item asks of who wears or uses it (Items.d2o's criteria), read with the shared criterion reader.</summary>
internal static class Dofus2ItemCriteria
{
    public static bool Meets(Dofus2Player player, Dofus2ItemTemplate template) =>
        template.Criteria.Length == 0 || QuestCriterion.Judge(Startable(template.Criteria), new Facts(player, template)).Met;

    /// <summary>
    /// On an item Qc is "the quest can be started": the letters that begin one say «Qc=599», and 11133 «Qc=555&amp;Qa!555».
    /// The shared reader takes it for "finished", so it goes under the name the 2.07 quests give that question.
    /// </summary>
    private static string Startable(string criteria) => criteria.Replace("Qc", "Xc", StringComparison.Ordinal);

    /// <summary>The same facts for the conditions of the quests, which speak of no item.</summary>
    internal static IQuestFacts FactsOf(Dofus2Player player) => new Facts(player, null);

    /// <summary>The facts of a character. What this server does not keep (seasons, monsters beaten) is null: let through.</summary>
    private sealed class Facts(Dofus2Player player, Dofus2ItemTemplate? template) : IQuestFacts
    {
        public int Level => player.Level;
        public long MapId => player.MapId;
        public bool Finished(int questId) => Dofus2Quests.IsFinished(player, questId);
        public bool Active(int questId) => Dofus2Quests.IsActive(player, questId);
        public bool ObjectiveDone(int objectiveId) => Dofus2Quests.QuestOf(player, objectiveId, done: true) > 0;
        public bool ObjectivePending(int objectiveId) => Dofus2Quests.QuestOf(player, objectiveId, done: false) > 0;

        public long? Scalar(string op) => op switch
        {
            // Capitals are the whole characteristic, small letters what the scrolls gave of it.
            "CS" => player.Total("strength"), "CI" => player.Total("intelligence"), "CA" => player.Total("agility"),
            "CV" => player.Total("vitality"), "CC" => player.Total("chance"), "CW" => player.Total("wisdom"),
            "Cs" => Scrolled(607), "Ci" => Scrolled(611), "Ca" => Scrolled(609),
            "Cv" => Scrolled(610), "Cc" => Scrolled(608), "Cw" => Scrolled(606),
            "CP" => player.ActionPoints, "CM" => player.MovementPoints,
            "PG" => player.Character.Breed, "PS" => player.Character.Sex,
            "Ps" => Dofus2Alignment.SideOf(player), "Pa" => Dofus2Alignment.ValueOf(player),
            "PP" => Dofus2Alignment.Of(player).AlignmentGrade,
            "PB" => Dofus2Maps.SubAreaOf(player.MapId), "Po" => Dofus2Interactives.AreaOf(player.MapId),
            "PK" => player.Progress.Kamas, "Pm" => player.MapId, "PX" => PrivilegeOf(player),
            // Everybody has the subscription, nobody is in the "not subscribed" case, and BI marks what cannot be used.
            "PZ" => 1, "Pz" => 0, "BI" => 0,
            _ => null,
        };

        public long? Count(string op, long key, string flag) => op switch
        {
            "PO" => player.Inventory.Where(i => i.Gid == key).Sum(i => (long)i.Quantity),
            "PJ" or "Pj" => Dofus2JobHooks.LevelOf(player, (int)key),
            "Xc" => Dofus2Quests.CanStart(player, (int)key) ? 1 : 0,
            "PE" => Dofus2ItemUse.HasEmote(player, (int)key) ? 1 : 0,
            "Pg" => Dofus2AlignmentGifts.LevelOf((int)Dofus2Alignment.RankOf(player), (int)key),
            // The map is numbered as in Dofus 1, which the client no longer has: it is the one the item leads to.
            "MK" => template is not null && Dofus2ItemUseMore.BossPlaceOf(template) is { } place ? Dofus2World.CountOn(place.Map) : null,
            _ => null,
        };

        public bool? Text(string op, char comparison, string value) => op == "PN"
            ? string.Equals(player.Character.Name, value, StringComparison.OrdinalIgnoreCase) == (comparison != '!')
            : null;

        /// <summary>The criteria only ask for 3 and 4, the staff.</summary>
        private static long PrivilegeOf(Dofus2Player player) => Jondo.Unity.Launcher.Roles.AlMenos(
            DatabaseManager.GetAccountRole(player.Connection.AccountId), Jondo.Unity.Launcher.Roles.Moderador) ? 3 : 0;

        private int Scrolled(int effect) => Dofus2CharacterExtras.Of(player.Character.Id).Scrolled.GetValueOrDefault(effect);
    }
}
