using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher.Setup;
using Jondo.Unity.Launcher.UI.Widgets;

namespace Jondo.Unity.Launcher.UI;

public sealed partial class MainWindow
{
    private IReadOnlyList<DownloadedMod> _downloadedMods = [];
    private IReadOnlyDictionary<string, bool>? _activeMods;

    private void ReadDownloadedMods()
    {
        try
        {
            _downloadedMods = DownloadedMods.Read(VersionSetup.LayoutOf(LauncherPreferences.GameVersion).Root,
                Path.Combine(UserDirectories.Data, "Jondo", "client-mods"),
                message => Program.LogDebug($"[Launcher] Could not read mod metadata: {message}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Program.LogDebug($"[Launcher] Could not list downloaded mods: {ex.Message}");
            Avisar(ex.Message);
            _downloadedMods = [];
        }
        RenderMods();
    }

    private void RenderMods()
    {
        TextoSeccionMods.Text = ModsText.Title(_idioma);
        TituloMods.Text = ModsText.Title(_idioma);
        IntroMods.Text = ModsText.Intro(_idioma);
        ModsVacios.Text = ModsText.Empty(_idioma);
        ModsVacios.IsVisible = _downloadedMods.Count == 0;
        FilasMods.Children.Clear();
        foreach (var mod in _downloadedMods)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*,190") };
            row.Children.Add(new TextBlock
            {
                Text = DownloadedMod.Localize(mod.Title, LauncherTexts.Code(_idioma)) ?? mod.Name,
                FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
            });
            var description = new TextBlock
            {
                Text = DownloadedMod.Localize(mod.Description, LauncherTexts.Code(_idioma)) ?? ModsText.NoDescription(_idioma),
                Classes = { "desc" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 0),
            };
            Grid.SetColumn(description, 1);
            row.Children.Add(description);
            var state = CreateModStatus(_idioma, mod.ActiveOn(_activeMods));
            Grid.SetColumn(state, 2);
            row.Children.Add(state);
            FilasMods.Children.Add(new Border { Classes = { "card" }, Padding = new Thickness(18), Child = row });
        }
    }

    internal static Grid CreateModStatus(Language language, bool? active)
    {
        var state = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        state.Children.Add(new StatusDot
        {
            Online = active == true, IsVisible = active.HasValue,
            Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0),
        });
        var text = new TextBlock
        {
            Text = ModsText.State(language, active),
            Classes = { "pie" }, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(text, 1);
        state.Children.Add(text);
        return state;
    }
}

internal static class ModsText
{
    internal static string Title(Language language) => language == Language.Ru ? "Моды" : "Mods";
    internal static string Intro(Language language) => language switch
    {
        Language.En => "Downloaded mods and their status on the selected server.",
        Language.Fr => "Mods téléchargés et leur état sur le serveur sélectionné.",
        Language.Pt => "Mods baixados e seu estado no servidor selecionado.",
        Language.Ru => "Скачанные моды и их состояние на выбранном сервере.",
        _ => "Mods descargados y su estado en el servidor seleccionado.",
    };
    internal static string Empty(Language language) => language switch
    {
        Language.En => "No downloaded mods.",
        Language.Fr => "Aucun mod téléchargé.",
        Language.Pt => "Nenhum mod baixado.",
        Language.Ru => "Скачанных модов нет.",
        _ => "No hay mods descargados.",
    };
    internal static string NoDescription(Language language) => language switch
    {
        Language.En => "Description unavailable.",
        Language.Fr => "Description indisponible.",
        Language.Pt => "Descrição indisponível.",
        Language.Ru => "Описание недоступно.",
        _ => "Descripción no disponible.",
    };
    internal static string State(Language language, bool? active) => (language, active) switch
    {
        (Language.En, true) => "Server: active",
        (Language.En, false) => "Server: inactive",
        (Language.En, null) => "Server: unknown",
        (Language.Fr, true) => "Serveur : actif",
        (Language.Fr, false) => "Serveur : inactif",
        (Language.Fr, null) => "Serveur : inconnu",
        (Language.Pt, true) => "Servidor: ativo",
        (Language.Ru, true) => "Сервер: включен",
        (Language.Pt, false) => "Servidor: inativo",
        (Language.Ru, false) => "Сервер: выключен",
        (Language.Pt, null) => "Servidor: desconhecido",
        (Language.Ru, null) => "Сервер: неизвестно",
        (_, true) => "Servidor: activo",
        (_, false) => "Servidor: inactivo",
        _ => "Servidor: desconocido",
    };
}
