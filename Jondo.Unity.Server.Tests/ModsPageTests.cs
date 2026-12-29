using System.Collections.Immutable;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.UI;
using Jondo.Unity.Server.UI.Pages;
using Jondo.Unity.Tests.Launcher;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ModsPageTests
{
    [AvaloniaFact]
    public void StartupIssuesAppearWhileThePageHasUnsavedChanges()
    {
        var running = new ServerSettings { ServerMods = ["sample", "dependent"] };
        var issues = ImmutableDictionary.Create<string, ServerModStartupIssue>(StringComparer.OrdinalIgnoreCase);
        var page = new ModsPage(Language.En, () => running, () => running,
            () => [new("sample", "Sample", "1.0", null, null), new("dependent", "Dependent", "1.0", null, null)],
            () => [], () => issues);
        page.EnsureBuilt();
        Find<ToggleSwitch>(page, "Active.Server.dependent").IsChecked = false;

        issues = issues.Add("SAMPLE", new(false, "Incompatible API."))
            .Add("dependent", new(true, "Required mod 'sample' did not initialize."));
        page.Tick();

        var labels = page.GetLogicalDescendants().OfType<TextBlock>().ToArray();
        Assert.Equal("Incompatible API.", ToolTip.GetTip(Assert.Single(labels, label => label.Text == "Failed to start")));
        Assert.Contains(labels, label => label.Text == "Skipped");
        Assert.True(Find<ToggleSwitch>(page, "Active.Server.sample").IsChecked);
        Assert.Equal(["sample"], page.Editor!.Edited.ServerMods);
        Assert.True(page.Editor.Dirty);
    }

    [AvaloniaFact]
    public void Package_activation_order_and_dialog_changes_are_staged_until_save()
    {
        var schema = new ServerModConfiguration("sample", "Sample", "Enabled",
        [
            new ServerModSetting("Enabled", JsonSerializer.SerializeToElement(true), null, null, "LegacyToggle", 0, 0, 0, null),
            new ServerModSetting("Minutes", JsonSerializer.SerializeToElement(15), null, null, null, 1, 120, 5, "min"),
            new ServerModSetting("CustomOption", JsonSerializer.SerializeToElement(false), null, null, null, 0, 0, 0, null),
        ]);
        var running = ServerSettings.Read("""
            {"ServerMods":["sample","other"],"ClientMods":["Sample.dll","JondoFix.dll","Missing.dll"],
              "LegacyToggle":false,"uninstalled":{"Enabled":false,"CustomValue":3}}
            """);
        var latest = running.Copy();
        var page = new ModsPage(Language.En, () => latest, () => running,
            () => [new("sample", schema.Name, "1.2.3", "Sample.dll", schema, Author: "Example author"), new("other", "Other", "2.0.0", null, null),
                new("LooseServer.dll", null, null, null, null, IsStandalone: true)],
            () => ["Sample.dll", "JondoFix.dll", "Extra.dll", "LooseServer.dll"])
        { Write = settings => latest = settings };
        var window = new Window { Content = page };
        try
        {
            page.EnsureBuilt();
            window.Show();
            Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text == "1.2.3");
            Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text == "Example author");
            page.ApplyLanguage(Language.Fr);
            Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text == "AUTEUR");
            page.ApplyLanguage(Language.En);
            Assert.DoesNotContain(page.GetLogicalDescendants(), control => control is ToggleSwitch { Name: "Active.Client.Sample.dll" });
            Assert.DoesNotContain(page.GetLogicalDescendants(), control => control is ToggleSwitch { Name: "Active.Client.LooseServer.dll" });
            Assert.True(Find<ToggleSwitch>(page, "Active.Server.LooseServer.dll").IsEnabled);
            Assert.False(Find<ToggleSwitch>(page, "Active.Server.sample").IsChecked);
            Assert.False(Find<Button>(page, "Settings.Server.other").IsEnabled);
            Find<ToggleSwitch>(page, "Active.Server.sample").IsChecked = true;
            Assert.Equal(["other", "sample"], page.Editor!.Edited.ServerMods);
            Click(page, "Up.Server.sample");
            Assert.Equal(["sample", "other"], page.Editor.Edited.ServerMods);
            Assert.DoesNotContain(page.GetLogicalDescendants(), control => control is ToggleSwitch { Name: "Active.Client.JondoFix.dll" });
            Find<ToggleSwitch>(page, "Active.Client.Extra.dll").IsChecked = true;
            Click(page, "Up.Client.Extra.dll");

            Click(page, "Settings.Server.sample");
            var dialog = Assert.IsType<ModSettingsDialog>(Assert.Single(window.OwnedWindows));
            Assert.DoesNotContain(dialog.GetLogicalDescendants(), control => control is ToggleSwitch { Name: "sample_Enabled" });
            Find<NumericUpDown>(dialog, "sample_Minutes").Value = 25;
            Click(dialog, "CancelModSettings");
            Assert.Equal(15, ServerModConfiguration.Resolve(page.Editor.Edited, "sample", schema).GetProperty("Minutes").GetInt32());

            Click(page, "Settings.Server.sample");
            dialog = Assert.IsType<ModSettingsDialog>(Assert.Single(window.OwnedWindows));
            var minutes = Find<NumericUpDown>(dialog, "sample_Minutes");
            minutes.Text = "121";
            Assert.False(Find<Button>(dialog, "ApplyModSettings").IsEnabled);
            minutes.Text = "30";
            Find<ToggleSwitch>(dialog, "sample_CustomOption").IsChecked = true;
            Click(dialog, "ApplyModSettings");
            Assert.False(latest.ModSettings.ContainsKey("sample"));
            Assert.False(page.Editor.Pending);

            latest.ExperienceBonusPercent = 55;
            Click(page, "SaveMods");
            Assert.False(page.Editor.Dirty);
            Assert.True(page.Editor.Pending);
            Assert.True(Find<Button>(page, "RestartMods").IsEnabled);
            Assert.Equal(55, latest.ExperienceBonusPercent);
            Assert.Equal(["Extra.dll", "Missing.dll"], latest.ClientMods);
            Assert.Equal(["sample", "other"], latest.ServerMods);
            // Only what differs from the defaults is kept: the activation (default true) leaves no trace but wins over the legacy flag.
            Assert.False(latest.ModSettings["sample"].TryGetProperty("Enabled", out _));
            Assert.True(ServerModConfiguration.Resolve(latest, "sample", schema).GetProperty("Enabled").GetBoolean());
            Assert.True(latest.ModSettings["sample"].GetProperty("CustomOption").GetBoolean());
            Assert.Equal(30, latest.ModSettings["sample"].GetProperty("Minutes").GetInt32());
            Assert.True(JsonElement.DeepEquals(running.ModSettings["uninstalled"], latest.ModSettings["uninstalled"]));

            Click(page, "RestartMods");
            Assert.Equal("YES, RESTART", Find<Button>(page, "RestartMods").Content);
            Click(page, "CloseMods");
            Assert.Equal("SAVE AND RESTART", Find<Button>(page, "RestartMods").Content);
        }
        finally { window.Close(); }
    }

    /// <summary>With nothing else waiting on the page, the settings window saves at once instead of staging.</summary>
    [AvaloniaFact]
    public void The_settings_window_saves_at_once_when_the_page_has_no_other_change()
    {
        var schema = new ServerModConfiguration("sample", "Sample", "Enabled",
        [
            new ServerModSetting("Enabled", JsonSerializer.SerializeToElement(true), null, null, null, 0, 0, 0, null),
            new ServerModSetting("Minutes", JsonSerializer.SerializeToElement(15), null, null, null, 1, 120, 5, "min"),
        ]);
        var running = ServerSettings.Read("""{"ServerMods":["sample"]}""");
        var latest = running.Copy();
        var page = new ModsPage(Language.En, () => latest, () => running, () => [new("sample", "Sample", "1.0", null, schema)], () => [])
            { Write = settings => latest = settings };
        var window = new Window { Content = page };
        try
        {
            page.EnsureBuilt();
            window.Show();
            Click(page, "Settings.Server.sample");
            var dialog = Assert.IsType<ModSettingsDialog>(Assert.Single(window.OwnedWindows));
            Assert.Equal("SAVE", Find<Button>(dialog, "ApplyModSettings").Content);
            Find<NumericUpDown>(dialog, "sample_Minutes").Text = "30";
            Click(dialog, "ApplyModSettings");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(30, latest.ModSettings["sample"].GetProperty("Minutes").GetInt32());
            Assert.False(page.Editor!.Dirty);
            Assert.True(page.Editor.Pending);   // no running loader in a test: the change waits for a restart
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Saving_general_settings_preserves_mods_saved_while_the_form_was_open()
    {
        var running = new ServerSettings();
        var latest = running.Copy();
        var page = new SettingsPage(Language.En, () => latest, () => running) { Write = settings => latest = settings };
        var window = new Window { Content = page };
        try
        {
            page.EnsureBuilt();
            window.Show();
            Find<NumericUpDown>(page, "Xp").Value = 25;
            latest.ServerMods = ["sample"];
            latest.ClientMods = [];
            latest.FailOnServerModError = true;
            latest.ModSettings["sample"] = JsonSerializer.SerializeToElement(new { Minutes = 30 });
            Click(page, "SaveSettings");
            Assert.False(page.View!.Editor.Dirty);
            Assert.Equal(25, latest.ExperienceBonusPercent);
            Assert.Equal(["sample"], latest.ServerMods);
            Assert.Empty(latest.ClientMods);
            Assert.True(latest.FailOnServerModError);
            Assert.Equal(30, latest.ModSettings["sample"].GetProperty("Minutes").GetInt32());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void The_open_world_row_is_the_settings_switch_and_never_a_client_mod()
    {
        // An older file may still list the open-world DLL among the client mods.
        var running = ServerSettings.Read($$"""{"ClientMods":["{{ServerSettings.OpenWorldClientDll}}"]}""");
        var latest = running.Copy();
        var page = new ModsPage(Language.Es, () => latest, () => running, () => [],
            () => ["NpcPortraits.dll", ServerSettings.OpenWorldClientDll]) { Write = settings => latest = settings };
        var window = new Window { Content = page };
        try
        {
            page.EnsureBuilt();
            window.Show();
            Assert.False(Find<ToggleSwitch>(page, "Active.Client.JondoOpenWorld.dll").IsChecked);
            Assert.True(Find<ToggleSwitch>(page, "Active.Client.JondoOpenWorld.dll").IsEnabled);
            Assert.False(Find<ToggleSwitch>(page, "Active.Client.NpcPortraits.dll").IsChecked);
            Assert.Single(page.GetLogicalDescendants().OfType<ToggleSwitch>(), toggle => toggle.Name == "Active.Client.JondoOpenWorld.dll");
            AssertTitles(page, "Mundo abierto (experimental)", "Retratos de PNJ");
            page.ApplyLanguage(Language.Fr);
            AssertTitles(page, "Monde ouvert (expérimental)", "Portraits des PNJ");
            page.ApplyLanguage(Language.En);
            AssertTitles(page, "Open world (experimental)", "NPC portraits");

            Find<ToggleSwitch>(page, "Active.Client.JondoOpenWorld.dll").IsChecked = true;
            Assert.True(page.Editor!.Edited.OpenWorld);
            Assert.True(page.Editor.Dirty);
            Assert.False(Find<Button>(page, "Up.Client.JondoOpenWorld.dll").IsEnabled);
            Assert.False(Find<Button>(page, "Down.Client.JondoOpenWorld.dll").IsEnabled);
            Click(page, "SaveMods");
            Assert.True(latest.OpenWorld);
            Assert.Empty(latest.ClientMods);
            Assert.Equal([ServerSettings.OpenWorldClientDll], latest.ServedClientMods());
            Assert.False(page.Editor.Dirty);
            Assert.True(page.Editor.Pending);

            // The Settings page's switch shows what the row saved, and the row what the switch saves.
            var settings = new SettingsPage(Language.En, () => latest, () => running) { Write = saved => latest = saved };
            var settingsWindow = new Window { Content = settings };
            try
            {
                settings.EnsureBuilt();
                settingsWindow.Show();
                Assert.True(Find<ToggleSwitch>(settings, "OpenWorld").IsChecked);
                Find<ToggleSwitch>(settings, "OpenWorld").IsChecked = false;
                Click(settings, "SaveSettings");
                Assert.False(latest.OpenWorld);
                page.EnsureBuilt();
                Assert.False(Find<ToggleSwitch>(page, "Active.Client.JondoOpenWorld.dll").IsChecked);
                Assert.Empty(latest.ClientMods);
            }
            finally { settingsWindow.Close(); }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Open_world_saved_on_one_page_stays_when_the_other_saves_its_own_changes()
    {
        var running = new ServerSettings();
        var latest = running.Copy();
        var mods = new ModsPage(Language.En, () => latest, () => running, () => [],
            () => [ServerSettings.OpenWorldClientDll, "NpcPortraits.dll"]) { Write = saved => latest = saved };
        var settings = new SettingsPage(Language.En, () => latest, () => running) { Write = saved => latest = saved };
        var windows = new[] { new Window { Content = mods }, new Window { Content = settings } };
        try
        {
            mods.EnsureBuilt();
            settings.EnsureBuilt();
            foreach (var window in windows) window.Show();

            // Turned on in Settings while the Mods page holds another change.
            Find<ToggleSwitch>(mods, "Active.Client.NpcPortraits.dll").IsChecked = true;
            Find<NumericUpDown>(settings, "Xp").Value = 25;
            Find<ToggleSwitch>(settings, "OpenWorld").IsChecked = true;
            Click(settings, "SaveSettings");
            mods.EnsureBuilt();
            Click(mods, "SaveMods");
            Assert.True(latest.OpenWorld);
            Assert.Equal(["NpcPortraits.dll"], latest.ClientMods);
            Assert.Equal(25, latest.ExperienceBonusPercent);
            Assert.True(Find<ToggleSwitch>(mods, "Active.Client.JondoOpenWorld.dll").IsChecked);
            Assert.False(mods.Editor!.Dirty);

            // Turned off in the Mods page while Settings holds another change.
            Find<NumericUpDown>(settings, "Xp").Value = 30;
            Find<ToggleSwitch>(mods, "Active.Client.JondoOpenWorld.dll").IsChecked = false;
            Click(mods, "SaveMods");
            settings.EnsureBuilt();
            Click(settings, "SaveSettings");
            Assert.False(latest.OpenWorld);
            Assert.Equal(30, latest.ExperienceBonusPercent);
            Assert.Equal(["NpcPortraits.dll"], latest.ClientMods);
            Assert.False(Find<ToggleSwitch>(settings, "OpenWorld").IsChecked);
            Assert.False(settings.View!.Editor.Dirty);
        }
        finally
        {
            foreach (var window in windows) window.Close();
        }
    }

    [AvaloniaFact]
    public void The_bundled_dynamic_economy_is_listed_but_off_on_a_fresh_install()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            const string file = "DynamicEconomy.dll";
            File.Copy(Path.Combine(AppContext.BaseDirectory, "ServerModFixture", file), Path.Combine(folder.FullName, file));
            var fresh = ServerSettings.Read("{}");
            Assert.DoesNotContain("dynamic-economy", fresh.ServerMods, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain("dynamic-economy", new ServerSettings().ServerMods, StringComparer.OrdinalIgnoreCase);

            var page = new ModsPage(Language.Es, () => fresh, () => fresh,
                () => ServerModLoader.ListInstalled(folder.FullName), () => ClientModCatalog.ListAvailable(folder.FullName));
            page.EnsureBuilt();
            var toggle = Find<ToggleSwitch>(page, "Active.Server.dynamic-economy");
            Assert.False(toggle.IsChecked);
            Assert.True(toggle.IsEnabled);
            Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text == "Economía dinámica");
            Assert.DoesNotContain(page.GetLogicalDescendants(), control => control is ToggleSwitch { Name: "Active.Client." + file });
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>A mod of another version's client is said to be so, and the game is not given it; its server part still runs.</summary>
    [AvaloniaFact]
    public void A_mod_built_for_another_client_is_told_and_not_served()
    {
        string other = GameVersion.Compiled == GameVersion.Stable ? GameVersion.Experimental.Client : GameVersion.Stable.Client;
        var folder = Directory.CreateTempSubdirectory("jondo-other-client-");
        try
        {
            string package = folder.CreateSubdirectory("heroes").FullName;
            File.WriteAllText(Path.Combine(package, "manifest.json"),
                """{"id":"heroes","version":"1.0","serverApiVersion":2,"serverAssembly":"Heroes.Server.dll","clientAsset":"Heroes.dll"}""");
            File.WriteAllBytes(Path.Combine(package, "Heroes.dll"), ClientModDll.For(other));
            File.WriteAllBytes(Path.Combine(folder.FullName, "Loose.dll"), ClientModDll.For(other));
            File.WriteAllBytes(Path.Combine(folder.FullName, "Fits.dll"), ClientModDll.For(GameVersion.Compiled.Client));
            var settings = new ServerSettings { ServerMods = ["heroes"], ClientMods = ["Fits.dll", "NpcPortraits.dll"] };
            var page = new ModsPage(Language.En, () => settings, () => settings, () => ServerModLoader.ListInstalled(folder.FullName),
                () => ClientModCatalog.ListAvailable(folder.FullName), otherClientOf: name => ClientModCatalog.OtherClientOf(Path.Combine(folder.FullName, name)));
            page.EnsureBuilt();

            string note = $"Its client part is for {other}: not loaded with {GameVersion.Compiled.Client}";
            Assert.Equal(2, page.GetLogicalDescendants().OfType<TextBlock>().Count(text => text.Text == note)); // Heroes and Loose.dll
            // Ours that has no build for the newer client: not somebody's missing file.
            AssertTitles(page, GameVersion.Compiled == GameVersion.Stable ? "NPC portraits (missing)" : $"NPC portraits (not made for {GameVersion.Compiled.Client})");
            Assert.True(Find<ToggleSwitch>(page, "Active.Server.heroes").IsEnabled);
            Assert.False(Find<ToggleSwitch>(page, "Active.Client.Loose.dll").IsEnabled);
            Assert.True(Find<ToggleSwitch>(page, "Active.Client.Fits.dll").IsEnabled);

            var catalog = new ClientModCatalog(folder.FullName, ["Loose.dll", "Fits.dll"], [new(folder.FullName, Path.Combine("heroes", "Heroes.dll"))]);
            Assert.Equal("Fits.dll", Assert.Single(catalog.CreateManifest().Mods).Name);
        }
        finally { folder.Delete(recursive: true); }
    }

    private static void AssertTitles(Control page, params string[] titles)
    {
        var texts = page.GetLogicalDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
        foreach (string title in titles) Assert.Contains(title, texts);
    }

    private static T Find<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Click(Control root, string name) =>
        Find<Button>(root, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
