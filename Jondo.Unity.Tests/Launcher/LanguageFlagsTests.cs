using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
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

    /// <summary>The narrowest window there can be and the longest status, in every language: nothing on top of anything.</summary>
    [AvaloniaTheory]
    [InlineData(1100, "Es")]
    [InlineData(1100, "En")]
    [InlineData(1100, "Fr")]
    [InlineData(1100, "Pt")]
    [InlineData(1280, "Pt")]
    public void The_flags_are_in_the_top_bar_and_fit(int width, string language)
    {
        var window = new MainWindow { Width = width, Height = 720 };
        window.Show();
        try
        {
            var speaks = Enum.Parse<Language>(language);
            window.HablarDeMentira(speaks);
            window.MeterCuentasDeMentira(2);
            window.MostrarSeccionDeMentira("jugar");
            window.GetControl<TextBlock>("TextoEstado").Text = Textos.Estado(speaks, true) + " · 3.6.10.11";
            window.CaptureRenderedFrame();

            var flags = window.GetControl<Border>("Banderas");
            Assert.True(flags.IsEffectivelyVisible);
            var icons = flags.GetVisualDescendants().OfType<FlagIcon>().ToArray();
            Assert.Equal(["es", "en", "fr", "pt"], icons.Select(icon => icon.Code));
            Assert.All(icons, icon => Assert.True(icon.IsEffectivelyVisible && icon.Bounds.Width >= 20));
            Assert.True(In(window.GetControl<Button>("SeccionAjustes"), window).Right <= In(flags, window).X,
                $"the sections end at {In(window.GetControl<Button>("SeccionAjustes"), window).Right}, the flags start at {In(flags, window).X}");
            Assert.True(In(window.GetControl<Button>("BotonMusica"), window).Right <= width);

            string pictures = Path.Combine(LauncherShotTests.RaizDeLaSolucion(), "capturas-lanzador");
            Directory.CreateDirectory(pictures);
            window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"banderas-{width}-{language}.png"));
        }
        finally { window.Close(); }
    }

    /// <summary>The name of the active server beside its status, when there are several, and the version when there is room for it.</summary>
    [AvaloniaTheory]
    [InlineData(1100, "Pt", false)]
    [InlineData(1240, "Fr", true)]
    [InlineData(1280, "Pt", true)]
    [InlineData(1600, "Pt", true)]
    public void A_long_server_name_fits_beside_the_flags(int width, string language, bool named)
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

            Assert.Equal(named, window.GetControl<TextBlock>("CurrentServerName").IsVisible);
            double sections = In(window.GetControl<Button>("SeccionAjustes"), window).Right, flags = In(window.GetControl<Border>("Banderas"), window).X;
            Assert.True(sections <= flags, $"the sections end at {sections}, the flags start at {flags}");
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
            foreach (var (flag, word) in new[] { ("BanderaPt", "Configurações"), ("BanderaFr", "Options"), ("BanderaEn", "Settings"), ("BanderaEs", "Ajustes") })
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
