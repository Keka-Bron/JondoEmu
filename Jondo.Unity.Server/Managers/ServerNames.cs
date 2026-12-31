namespace Jondo.Unity.Server;

/// <summary>Server IDs from the 3.6.10.11 client catalogue.</summary>
public enum ServerId
{
    Ombre = 50,
    Tournois = 99,
    TalKasha = 290,
    Imagiro = 291,
    Orukam = 292,
    Tylezia = 293,
    HellMina = 294,
    Draconiros = 295,
    Rafal = 350,
    Brial = 351,
    Salar = 352,
    Dakal = 353,
    Mikhal = 354,
    Kourial = 355,
    Kidibom = 501,
    Tynril = 502,
    Shukrute = 800,
    SpeedRush1 = 909,
    SpeedRush2 = 910,
    SpeedRush3 = 911,
    SpeedRush4 = 912,
    SpeedRush5 = 913,
    SpeedRush6 = 914,
    SpeedRush7 = 915,
    SpeedRush8 = 916,
    SpeedRush9 = 917,
    SpeedRush10 = 918
}

internal static class ServerNames
{
    internal static string Name(int id, string language)
    {
        string lang = language.Trim().ToLowerInvariant().Split('-', '_')[0];
        return (ServerId)id switch
        {
            ServerId.Ombre => lang switch
            {
                "en" => "Shadow", "es" or "pt" => "Sombra", "ru" => "Тень", "de" => "Schatten", _ => "Ombre"
            },
            ServerId.Tournois => lang switch
            {
                "en" or "de" => "Tournaments", "es" => "Torneos", "pt" => "Torneios", "ru" => "Турниры", _ => "Tournois"
            },
            ServerId.TalKasha => "Tal Kasha",
            ServerId.Imagiro => "Imagiro",
            ServerId.Orukam => "Orukam",
            ServerId.Tylezia => "Tylezia",
            ServerId.HellMina => "Hell Mina",
            ServerId.Draconiros => "Draconiros",
            ServerId.Rafal => "Rafal",
            ServerId.Brial => "Brial",
            ServerId.Salar => "Salar",
            ServerId.Dakal => "Dakal",
            ServerId.Mikhal => "Mikhal",
            ServerId.Kourial => "Kourial",
            ServerId.Kidibom => lang == "en" ? "Kideebom" : "Kidibom",
            ServerId.Tynril => "Tynril",
            ServerId.Shukrute => lang == "fr" ? "Shukrute" : "[!] Shukrute",
            >= ServerId.SpeedRush1 and <= ServerId.SpeedRush10
                => (id == (int)ServerId.SpeedRush7 && lang == "de" ? "[!] " : "") + $"Speed Rush {id - 908}",
            _ => "Server " + id
        };
    }

    internal static string ServerLanguage => Jondo.Unity.Launcher.UI.LauncherTexts.Code(
        UI.ServerPreferences.Of(ServerSettings.Current.WindowLanguage));
}
