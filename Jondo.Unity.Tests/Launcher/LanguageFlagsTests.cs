using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Jondo.Unity.Launcher.Setup;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Launcher.UI.Widgets;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>A flag for each of the launcher's languages, always in the top bar.</summary>
[Collection("Launcher preferences")]
public sealed class LanguageFlagsTests
{
    private static Rect In(Control control, Window window)
        => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);

    /// <summary>The sections end before the flags start, and the last button is inside the window.</summary>
    private static void Fits(MainWindow window, int width)
    {
        double sections = In(window.GetControl<Button>("SeccionAjustes"), window).Right, flags = In(window.GetControl<Border>("Banderas"), window).X;
        Assert.True(sections <= flags, $"the sections end at {sections}, the flags start at {flags}");
        double music = In(window.GetControl<Button>("BotonMusica"), window).Right;
        Assert.True(music <= width, $"the music's button ends at {music} of {width}");
    }

    /// <summary>The narrowest window there can be and the longest status, in every language: nothing on top of anything, not with wide letters either.</summary>
    [AvaloniaTheory]
    [InlineData(1100, "Es")]
    [InlineData(1100, "En")]
    [InlineData(1100, "Fr")]
    [InlineData(1100, "Pt")]
    [InlineData(1280, "Pt")]
    [InlineData(1600, "Pt")]
    [InlineData(1100, "Ru")]
    [InlineData(1280, "Ru")]
    [InlineData(1600, "Ru")]
    [InlineData(1100, "Es", "Verdana")]
    [InlineData(1100, "En", "Verdana")]
    [InlineData(1100, "Fr", "Verdana")]
    [InlineData(1100, "Pt", "Verdana")]
    [InlineData(1100, "Ru", "Verdana")]
    [InlineData(1280, "Ru", "Verdana")]
    [InlineData(1280, "Fr", "Verdana")]
    [InlineData(1600, "Fr", "Verdana")]
    public void The_flags_are_in_the_top_bar_and_fit(int width, string language, string? letters = null)
    {
        var window = new MainWindow { Width = width, Height = 720 };
        if (letters != null) window.FontFamily = new FontFamily(letters);
        window.Show();
        try
        {
            var speaks = Enum.Parse<Language>(language);
            window.HablarDeMentira(speaks);
            window.MeterCuentasDeMentira(2);
            window.MostrarSeccionDeMentira("jugar");
            window.EnLineaDeMentira(Jondo.Unity.Launcher.GameVersion.Stable.Protocol);
            window.CaptureRenderedFrame();

            var flags = window.GetControl<Border>("Banderas");
            Assert.True(flags.IsEffectivelyVisible);
            var icons = flags.GetVisualDescendants().OfType<FlagIcon>().ToArray();
            Assert.Equal(["es", "en", "fr", "pt", "ru"], icons.Select(icon => icon.Code));
            Assert.All(icons, icon => Assert.True(icon.IsEffectivelyVisible && icon.Bounds.Width >= 20));
            Fits(window, width);
            // Font widths differ between systems: the version may make way at 1280 but remains in the tooltip.
            string version = Jondo.Unity.Launcher.GameVersion.Stable.Client;
            Assert.Contains(version, Assert.IsType<string>(ToolTip.GetTip(window.GetControl<Border>("PildoraEstado"))));
            if (width >= 1600) Assert.EndsWith(version, window.GetControl<TextBlock>("TextoEstado").Text);

            string pictures = Path.Combine(LauncherShotTests.RaizDeLaSolucion(), "capturas-lanzador");
            Directory.CreateDirectory(pictures);
            window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"banderas-{width}-{language}{letters}.png"));
        }
        finally { window.Close(); }
    }

    /// <summary>
    /// One server has all the worlds: with the Flash client or Wakfu chosen, the status names that version, and not the
    /// number of its Dofus 3, which stays in the tooltip.
    /// </summary>
    [AvaloniaFact]
    public void The_status_names_the_version_that_is_chosen()
    {
        var before = LauncherPreferences.GameVersion;
        var window = new MainWindow { Width = 1600, Height = 900 };
        window.Show();
        try
        {
            window.HablarDeMentira(Language.Es);
            window.MeterCuentasDeMentira(1);
            window.MostrarSeccionDeMentira("jugar");
            foreach (var chosen in new[] { Jondo.Unity.Launcher.GameVersion.Flash, Jondo.Unity.Launcher.GameVersion.Wakfu, Jondo.Unity.Launcher.GameVersion.Experimental })
            {
                LauncherPreferences.GameVersion = chosen;
                window.EnLineaDeMentira(Jondo.Unity.Launcher.GameVersion.Experimental.Protocol);
                window.CaptureRenderedFrame();
                Assert.True(window.GetControl<Border>("PildoraEstado").IsEffectivelyVisible);
                Assert.EndsWith(" \u00b7 " + chosen.Client, window.GetControl<TextBlock>("TextoEstado").Text);
                Assert.Contains(Jondo.Unity.Launcher.GameVersion.Experimental.Client, (string)ToolTip.GetTip(window.GetControl<Border>("PildoraEstado"))!);
                string pictures = Path.Combine(LauncherShotTests.RaizDeLaSolucion(), "capturas-lanzador");
                Directory.CreateDirectory(pictures);
                window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"estado-{chosen.Key}.png"));
            }
        }
        finally
        {
            LauncherPreferences.GameVersion = before;
            window.Close();
        }
    }

    /// <summary>A newer release is offered and not imposed: below the button that updates, another one plays without it, and back.</summary>
    [AvaloniaTheory]
    [InlineData("Es")]
    [InlineData("Ru")]
    public void A_newer_release_does_not_keep_anybody_from_playing(string language)
    {
        var window = new MainWindow { Width = 1280, Height = 720 };
        window.Show();
        try
        {
            window.HablarDeMentira(Enum.Parse<Language>(language));
            window.MeterCuentasDeMentira(2);
            window.MostrarSeccionDeMentira("jugar");
            window.EnLineaDeMentira(Jondo.Unity.Launcher.GameVersion.Stable.Protocol);
            window.CaptureRenderedFrame();
            var without = window.GetControl<Button>("BotonSinActualizar");
            string Plays() => window.GetVisualDescendants().OfType<SpacedText>().Single(each => each.Name == "TextoJugar").Text ?? "";
            string play = Plays();
            Assert.False(without.IsEffectivelyVisible);

            window.SalirVersionDeMentira(new UpdateCheck(new Release("v9.9.9", "", "", DateTime.UnixEpoch, []), new ReleaseManifest(), new UpdatePlan(), null));
            window.CaptureRenderedFrame();
            Assert.Contains("9.9.9", Plays());
            Assert.True(without.IsEffectivelyVisible && without.IsEffectivelyEnabled);
            Fits(window, 1280);
            string pictures = Path.Combine(LauncherShotTests.RaizDeLaSolucion(), "capturas-lanzador");
            Directory.CreateDirectory(pictures);
            window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"sin-actualizar-{language}.png"));

            without.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"sin-actualizar-{language}-2.png"));
            Assert.Equal(play, Plays());
            Assert.Contains("9.9.9", window.GetControl<TextBlock>("TextoSinActualizar").Text);

            without.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Contains("9.9.9", Plays());
        }
        finally { window.Close(); }
    }

    /// <summary>The name of the active server beside its status, when there are several, and the version when there is room for it.</summary>
    [AvaloniaTheory]
    [InlineData(1100, "Pt")]
    [InlineData(1100, "Ru")]
    [InlineData(1280, "Ru")]
    [InlineData(1240, "Fr")]
    [InlineData(1280, "Pt")]
    [InlineData(1600, "Pt")]
    public void A_long_server_name_fits_beside_the_flags(int width, string language)
    {
        var first = new LauncherPreferences.SavedServer { Name = new string('W', 60), Host = "one.example" };
        var second = new LauncherPreferences.SavedServer { Name = "Second", Host = "two.example" };
        var window = new MainWindow { Width = width, Height = 720 };
        window.Show();
        try
        {
            window.DisplayServerProfiles(new([first, second], first.Id));
            window.HablarDeMentira(Enum.Parse<Language>(language));
            window.MeterCuentasDeMentira(2);
            window.MostrarSeccionDeMentira("jugar");
            window.CaptureRenderedFrame();

            if (width >= 1600) Assert.True(window.GetControl<TextBlock>("CurrentServerName").IsVisible);
            Fits(window, width);
            string pictures = Path.Combine(LauncherShotTests.RaizDeLaSolucion(), "capturas-lanzador");
            Directory.CreateDirectory(pictures);
            window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"servidores-{width}-{language}.png"));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void A_flag_changes_the_launcher_s_language()
    {
        var before = LauncherPreferences.Language;
        var window = new MainWindow { Width = 1280, Height = 720 };
        window.Show();
        try
        {
            window.HablarDeMentira(Language.Es);
            foreach (var (flag, word) in new[] { ("BanderaRu", "Настройки"), ("BanderaPt", "Configurações"), ("BanderaFr", "Options"), ("BanderaEn", "Settings"), ("BanderaEs", "Ajustes") })
            {
                window.GetControl<Button>(flag).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(word, window.GetControl<TextBlock>("TextoSeccionAjustes").Text);
                Assert.Contains("on", window.GetControl<Button>(flag).Classes);
            }
        }
        finally
        {
            window.Close();
            LauncherPreferences.Language = before;
        }
    }
}
