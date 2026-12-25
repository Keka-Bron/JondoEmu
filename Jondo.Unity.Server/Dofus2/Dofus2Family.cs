namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The family bonus the character list announces ("XP x2"): once more the experience for each character of the same
/// account and server with a higher level, four times at most, as the client itself counts it.
/// </summary>
internal static class Dofus2Family
{
    public const int Most = 4;

    public static int FactorOf(Dofus2Player player) => FactorOf(player.Level,
        DatabaseManager.GetCharactersByAccountId(player.Connection.AccountId, Dofus2Settings.CharacterServerId)
            .Where(c => c.Id != player.Character.Id).Select(c => c.Level));

    internal static int FactorOf(int level, IEnumerable<int> others) => Math.Min(Most, 1 + others.Count(o => o > level));
}
