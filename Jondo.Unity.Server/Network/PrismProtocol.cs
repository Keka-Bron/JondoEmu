using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>Shared prism gameplay constants and appearance. World-list events use PrismMessages.</summary>
public static class PrismProtocol
{
    public const int Monster = 3451;
    public const int Teleporter = 2;
    public const int DestinationKind = 2;
    public const int MaxCrystals = 4;

    // The slot UID belongs to the prism, never to the bag item consumed when installing it.
    public static long CrystalUid(PrismStore.Prism prism) => 2_000_000_000L + prism.Id;

    public static string LookString(AllianceStore.Alliance alliance)
        => LookString(alliance, MobSpawnManager.GetMonsterData(Monster)?.Look);

    // In the Alliance2 capture the prism keeps the monster's first colour, wears skin
    // 2673 for symbol 104 and uses colours 9 and 10 for the emblem background and symbol.
    public static string LookString(AllianceStore.Alliance alliance, string monsterLook)
    {
        var variant = string.IsNullOrEmpty(monsterLook) ? null : Npcs.Variantes(monsterLook).FirstOrDefault();
        long bones = variant?.Bones ?? 0;
        long first = variant?.Colors.FirstOrDefault(c => (c >> 24) == 1) ?? 0;
        string colour1 = first == 0 ? "" : $"1={first & 0xFFFFFF},";
        int skin = alliance == null ? 0 : AllianceData.PrismSkinOfSymbol(alliance.EmblemSymbol);
        string skins = skin > 0 ? skin.ToString() : "";
        return $"{{{bones}|{skins}|{colour1}9={alliance?.EmblemBackground ?? 0},10={alliance?.EmblemSymbolRgb ?? 0}}}";
    }
}
