using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.UI;
using Xunit;

namespace Jondo.Unity.Server.Tests;

/// <summary>
/// Rich package settings: dotted keys into nested objects, a defaults file shipped in the package, only the owner's
/// changes kept, and the window drawing tabs, tables and conditional fields.
/// </summary>
public sealed class ModSettingsSchemaTests : IDisposable
{
    private readonly DirectoryInfo _package = Directory.CreateTempSubdirectory();

    private ServerModConfiguration Schema()
    {
        File.WriteAllText(Path.Combine(_package.FullName, "config.json"), """
            {
              // shipped by the package
              "buyback": { "instant": false, "minDelayMinutes": 1, "message": "Bought back up to {price} kamas." },
              "pricing": { "craft": { "percent": 20, "min": 1000 }, "perfect": { "percent": 100, "min": 200000 } },
              "keepMe": [1, 2],
            }
            """);
        var manifest = JsonDocument.Parse("""
            {
              "id": "economy",
              "settings": {
                "name": "Economy",
                "activationSetting": "Enabled",
                "defaultsFile": "config.json",
                "tabs": [
                  { "id": "buyback", "label": { "en": "Buyback" } },
                  { "id": "houses", "label": { "en": "Houses" }, "tabs": [ { "id": "equipment", "label": { "en": "Equipment" } } ] }
                ],
                "fields": [
                  { "key": "Enabled", "default": true },
                  { "key": "buyback.instant", "type": "bool", "tab": "buyback", "label": { "en": "Instant" } },
                  { "key": "buyback.safetySeconds", "type": "integer", "default": 10, "minimum": 0, "maximum": 600, "unit": "s",
                    "tab": "buyback", "visibleWhen": { "key": "buyback.instant", "equals": true } },
                  { "key": "buyback.minDelayMinutes", "type": "integer", "minimum": 0, "maximum": 60, "tab": "buyback",
                    "visibleWhen": { "key": "buyback.instant", "equals": false } },
                  { "key": "buyback.unit", "type": "choice", "default": "day", "tab": "buyback",
                    "options": [ { "value": "hour" }, { "value": "day" } ] },
                  { "key": "pricing", "type": "table", "tab": "houses/equipment", "fixedRows": true,
                    "columns": [
                      { "key": "$key", "type": "label", "options": [ { "value": "craft", "label": { "en": "Craft roll" } } ] },
                      { "key": "percent", "type": "integer", "minimum": 0, "maximum": 1000, "unit": "%" },
                      { "key": "min", "type": "integer", "minimum": 0, "maximum": 1000000000 }
                    ] }
                ]
              }
            }
            """);
        return ServerModConfiguration.Read(manifest.RootElement, _package.FullName)!;
    }

    [Fact]
    public void Defaults_come_from_the_shipped_file_then_the_fields_and_the_owner_keeps_only_changes()
    {
        var schema = Schema();
        var settings = new ServerSettings();

        var effective = ServerModConfiguration.Resolve(settings, "economy", schema);
        Assert.Equal(1, effective.GetProperty("buyback").GetProperty("minDelayMinutes").GetInt32());
        Assert.Equal(10, effective.GetProperty("buyback").GetProperty("safetySeconds").GetInt32());
        Assert.Equal(2, effective.GetProperty("keepMe").GetArrayLength());

        var values = ServerModConfiguration.Editable(settings, schema);
        ServerModConfiguration.SetPath(values, "buyback.instant", JsonValue.Create(true));
        ((JsonObject)ServerModConfiguration.GetPath(values, "pricing.perfect")!)["percent"] = 120;
        ServerModConfiguration.Store(settings, schema, values);

        var stored = settings.ModSettings["economy"];
        Assert.Equal("""{"buyback":{"instant":true},"pricing":{"perfect":{"percent":120}}}""", stored.GetRawText());
        effective = ServerModConfiguration.Resolve(settings, "economy", schema);
        Assert.True(effective.GetProperty("buyback").GetProperty("instant").GetBoolean());
        Assert.Equal(200000, effective.GetProperty("pricing").GetProperty("perfect").GetProperty("min").GetInt32());
    }

    [Fact]
    public void A_value_of_the_wrong_shape_falls_back_to_the_default()
    {
        var schema = Schema();
        var settings = ServerSettings.Read("""{ "economy": { "buyback": { "safetySeconds": "ten", "instant": true } } }""");

        var effective = ServerModConfiguration.Resolve(settings, "economy", schema).GetProperty("buyback");

        Assert.Equal(10, effective.GetProperty("safetySeconds").GetInt32());
        Assert.True(effective.GetProperty("instant").GetBoolean());
    }

    [Fact]
    public void A_defaults_file_outside_the_package_is_refused()
    {
        var manifest = JsonDocument.Parse("""{ "id": "x", "settings": { "defaultsFile": "../server_settings.json", "fields": [] } }""");
        Assert.Null(ServerModConfiguration.Read(manifest.RootElement, _package.FullName));
    }

    [AvaloniaFact]
    public void The_window_draws_tabs_conditional_fields_and_tables_and_stores_only_changes()
    {
        var schema = Schema();
        var settings = new ServerSettings();
        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = new ModSettingsDialog(Language.En, "Economy", schema, settings);
            dialog.Show(owner);

            Assert.False(ParentRow(dialog, "economy_buyback.safetySeconds").IsVisible);
            Assert.True(ParentRow(dialog, "economy_buyback.minDelayMinutes").IsVisible);
            Find<ToggleSwitch>(dialog, "economy_buyback.instant").IsChecked = true;
            Assert.True(ParentRow(dialog, "economy_buyback.safetySeconds").IsVisible);
            Assert.False(ParentRow(dialog, "economy_buyback.minDelayMinutes").IsVisible);

            var safety = Find<NumericUpDown>(dialog, "economy_buyback.safetySeconds");
            safety.Text = "601";
            Assert.False(Find<Button>(dialog, "ApplyModSettings").IsEnabled);
            safety.Text = "30";
            Assert.True(Find<Button>(dialog, "ApplyModSettings").IsEnabled);

            Click(dialog, dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Houses")));
            Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text == "Craft roll");
            Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text == "percent (%)");

            Click(dialog, Find<Button>(dialog, "ApplyModSettings"));
            Assert.Equal("""{"buyback":{"instant":true,"safetySeconds":30}}""", settings.ModSettings["economy"].GetRawText());
        }
        finally { owner.Close(); }
    }

    /// <summary>A fraction shown in percent, a switch over an array member, and a table showing only some rows.</summary>
    [AvaloniaFact]
    public void Scaled_numbers_membership_switches_and_row_filters()
    {
        File.WriteAllText(Path.Combine(_package.FullName, "config.json"), """
            { "chance": 0.005, "houses": [1261, 1263], "rows": [ { "stat": "vita", "count": 2 }, { "stat": "pa", "count": 1 } ] }
            """);
        var manifest = JsonDocument.Parse("""
            { "id": "m", "settings": { "defaultsFile": "config.json", "fields": [
              { "key": "chance", "type": "number", "minimum": 0, "maximum": 1, "scale": 100, "unit": "%" },
              { "key": "houses", "type": "bool", "member": 1265 },
              { "key": "rows", "type": "table", "rows": { "key": "stat", "notIn": ["pa"] },
                "columns": [ { "key": "stat", "type": "label" }, { "key": "count", "type": "integer", "minimum": 0, "maximum": 9 } ] } ] } }
            """);
        var schema = ServerModConfiguration.Read(manifest.RootElement, _package.FullName)!;
        var settings = new ServerSettings();
        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = new ModSettingsDialog(Language.En, "M", schema, settings);
            dialog.Show(owner);
            var chance = Find<NumericUpDown>(dialog, "m_chance");
            Assert.Equal("0.5", chance.Text);
            chance.Text = "1.5";
            Find<ToggleSwitch>(dialog, "m_houses").IsChecked = true;
            var labels = dialog.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains("vita", labels);
            Assert.DoesNotContain("pa", labels);
            Click(dialog, Find<Button>(dialog, "ApplyModSettings"));
            var effective = ServerModConfiguration.Resolve(settings, "m", schema);
            Assert.Equal(0.015m, effective.GetProperty("chance").GetDecimal());
            Assert.Equal([1261, 1263, 1265], effective.GetProperty("houses").EnumerateArray().Select(e => e.GetInt32()));
        }
        finally { owner.Close(); }
    }

    /// <summary>An object's entries filtered by name, and options put in order with the arrows; a changed set falls back to the default.</summary>
    [AvaloniaFact]
    public void Entries_filtered_by_name_and_options_reordered()
    {
        File.WriteAllText(Path.Combine(_package.FullName, "config.json"), """
            { "goals": { "vita": { "count": 2 }, "pa": { "count": 1 } }, "ranking": ["pods", "soins", "sag"] }
            """);
        var manifest = JsonDocument.Parse("""
            { "id": "m", "settings": { "defaultsFile": "config.json", "fields": [
              { "key": "goals", "type": "table", "fixedRows": true, "rows": { "key": "$key", "in": ["vita"] },
                "columns": [ { "key": "$key", "type": "label", "options": [ { "value": "vita", "label": { "en": "Vitality" } }, { "value": "pa", "label": { "en": "AP" } } ] },
                             { "key": "count", "type": "integer", "minimum": 0, "maximum": 9 } ] },
              { "key": "ranking", "type": "order", "rankValues": [3.5, 3, 1.1],
                "options": [ { "value": "pods", "label": { "en": "Pods" } }, { "value": "soins", "label": { "en": "Heals" } }, { "value": "sag", "label": { "en": "Wisdom" } } ] } ] } }
            """);
        var schema = ServerModConfiguration.Read(manifest.RootElement, _package.FullName)!;
        var ranking = schema.Fields.Single(f => f.Key == "ranking");
        Assert.True(ranking.Accepts(JsonNode.Parse("""["sag","pods","soins"]""")!));
        Assert.False(ranking.Accepts(JsonNode.Parse("""["sag","pods"]""")!));
        Assert.False(ranking.Accepts(JsonNode.Parse("""["sag","pods","pods"]""")!));
        var settings = new ServerSettings();
        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = new ModSettingsDialog(Language.En, "M", schema, settings);
            dialog.Show(owner);
            var labels = dialog.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains("Vitality", labels);
            Assert.DoesNotContain("AP", labels);
            Assert.Contains("3.50", labels);
            Assert.False(Find<Button>(dialog, "m_ranking_up_0").IsEnabled);
            Click(dialog, Find<Button>(dialog, "m_ranking_down_0"));
            Click(dialog, Find<Button>(dialog, "m_ranking_up_2"));
            Click(dialog, Find<Button>(dialog, "ApplyModSettings"));
            Assert.Equal("""{"ranking":["soins","sag","pods"]}""", settings.ModSettings["m"].GetRawText());
        }
        finally { owner.Close(); }
    }

    /// <summary>A tab's title and description, a field shown while an array holds a value, a table without a title, a mod-supplied label.</summary>
    [AvaloniaFact]
    public void Tab_descriptions_contains_conditions_and_untitled_tables()
    {
        File.WriteAllText(Path.Combine(_package.FullName, "config.json"), """
            { "levels": ["min"], "prices": { "min": 5, "max": 9 }, "rows": { "a": { "on": true } } }
            """);
        var manifest = JsonDocument.Parse("""
            { "id": "m", "settings": { "defaultsFile": "config.json",
              "tabs": [ { "id": "main", "label": { "en": "Main" }, "hint": { "en": "What this tab does." } } ],
              "fields": [
                { "key": "levels", "type": "multichoice", "tab": "main", "label": { "en": "Levels" }, "options": [ { "value": "min" }, { "value": "max" } ] },
                { "key": "prices.min", "type": "integer", "tab": "main", "minimum": 0, "maximum": 9, "visibleWhen": { "key": "levels", "contains": "min" } },
                { "key": "prices.max", "type": "integer", "tab": "main", "minimum": 0, "maximum": 9, "visibleWhen": { "key": "levels", "contains": "max" } },
                { "key": "rows", "type": "table", "tab": "main", "fixedRows": true, "columns": [
                  { "key": "on", "type": "bool", "label": { "en": "On" } },
                  { "key": "$key", "type": "label", "label": { "en": "Name" }, "options": [ { "value": "a", "label": { "en": "Alpha" }, "hint": { "en": "first letter" } } ] } ] } ] } }
            """);
        var schema = ServerModConfiguration.Read(manifest.RootElement, _package.FullName)!;
        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = new ModSettingsDialog(Language.En, "M", schema, new ServerSettings());
            dialog.Show(owner);
            var texts = dialog.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains("What this tab does.", texts);
            Assert.Equal("Main", Find<TextBlock>(dialog, "m_tab_title").Text);
            Assert.Contains("Alpha", texts);
            Assert.Contains("first letter", texts);
            Assert.DoesNotContain("rows", texts);
            Assert.True(ParentRow(dialog, "m_prices.min").IsVisible);
            Assert.False(ParentRow(dialog, "m_prices.max").IsVisible);
            dialog.GetLogicalDescendants().OfType<CheckBox>().Single(b => Equals(b.Content, "max")).IsChecked = true;
            Assert.True(ParentRow(dialog, "m_prices.max").IsVisible);
        }
        finally { owner.Close(); }
    }

    /// <summary>A table without fixed rows: a row added with its columns' defaults, then removed.</summary>
    [AvaloniaFact]
    public void Rows_are_added_with_defaults_and_removed()
    {
        File.WriteAllText(Path.Combine(_package.FullName, "config.json"), """{ "profiles": [] }""");
        var manifest = JsonDocument.Parse("""
            { "id": "m", "settings": { "defaultsFile": "config.json", "fields": [
              { "key": "profiles", "type": "table", "columns": [
                { "key": "name", "type": "text" },
                { "key": "detection", "type": "choice", "options": [ { "value": "pp" }, { "value": "sag" } ] },
                { "key": "copies", "type": "integer", "default": 2, "minimum": 0, "maximum": 9 } ] } ] } }
            """);
        var schema = ServerModConfiguration.Read(manifest.RootElement, _package.FullName)!;
        var settings = new ServerSettings();
        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = new ModSettingsDialog(Language.En, "M", schema, settings);
            dialog.Show(owner);
            Click(dialog, dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Add")));
            Click(dialog, dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Add")));
            Click(dialog, Find<Button>(dialog, "m_profiles_remove_0"));
            Click(dialog, Find<Button>(dialog, "ApplyModSettings"));
            Assert.Equal("""{"profiles":[{"name":"","detection":"pp","copies":2}]}""", settings.ModSettings["m"].GetRawText());
        }
        finally { owner.Close(); }
    }

    private static Control ParentRow(Control root, string name)
    {
        Control control = Find<Control>(root, name);
        while (control.Parent is Control parent && parent is not StackPanel { Spacing: 14 }) control = parent;
        return control;
    }

    private static T Find<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Click(Control root, Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    public void Dispose() => _package.Delete(recursive: true);
}
