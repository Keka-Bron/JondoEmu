using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>Shared collector constants, appearance and defence list naming.</summary>
public static class TaxCollectorProtocol
{
    public const int Monster = 3859;
    public const int MapBones = 7312;
    public const int FightBones = 7313;
    public const int Scale = 115;
    public const int MaxPods = 1000;
    public const int Prospecting = 200;

    // AllianceFightUi.BindCharacterSlot distinguishes these two entities from players by breed.
    public const int FighterListMarker = -5;
    public const int PrismListMarker = -2;

    // Collector skins use the alliance symbol and colours 8 and 7 (symbol and background).
    public static string LookString(AllianceStore.Alliance alliance, int bones)
    {
        int skin = alliance == null ? 0 : AllianceData.SkinOfSymbol(alliance.EmblemSymbol);
        int symbolColour = alliance?.EmblemSymbolRgb ?? 0;
        int background = alliance?.EmblemBackground ?? 0;
        return $"{{{bones}|{(skin > 0 ? skin.ToString() : "")}|8={symbolColour},7={background}|{Scale}}}";
    }

    /// <summary>The seven kinds of item a tax collector wears, by the slot they go in.</summary>
    public static readonly IReadOnlyDictionary<int, int> SlotOfType = new Dictionary<int, int>
    {
        [277] = 0, [274] = 1, [275] = 2, [276] = 3, [280] = 4, [279] = 5, [273] = 6,
    };

    // ffc.bdjh parses two comma-separated base-36 IDs. Decimal text for 35,109
    // names a different collector and can prevent the client from drawing the line.
    public static string NameIds(int firstNameId, int lastNameId) => Base36(firstNameId) + "," + Base36(lastNameId);

    private static string Base36(long value)
    {
        if (value == 0) return "0";
        const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
        bool negative = value < 0;
        ulong rest = negative ? (ulong)(-value) : (ulong)value;
        var text = new System.Text.StringBuilder();
        while (rest > 0) { text.Insert(0, digits[(int)(rest % 36)]); rest /= 36; }
        return negative ? "-" + text : text.ToString();
    }

    internal static int LevelOf(int monster)
    {
        var data = MobSpawnManager.GetMonsterData(monster);
        return data == null || data.Grades.Count == 0 ? 1 : data.Grades[0].Level;
    }
}
