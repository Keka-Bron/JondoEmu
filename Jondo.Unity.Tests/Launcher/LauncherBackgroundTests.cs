using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Xunit;

namespace Jondo.Unity.Tests.Launcher
{
    /// <summary>The picture behind the launcher: each one is there, is kept once chosen and says whose it is.</summary>
    [Collection("Desktop profile environment")]
    public sealed class LauncherBackgroundTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("jondo-background-").FullName;
        private readonly string? _profile = Environment.GetEnvironmentVariable("JONDO_PROFILE_ROOT");

        public LauncherBackgroundTests() => Environment.SetEnvironmentVariable("JONDO_PROFILE_ROOT", _root);

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("JONDO_PROFILE_ROOT", _profile);
            Directory.Delete(_root, recursive: true);
        }

        [AvaloniaFact]
        public void Each_picture_is_shown_kept_and_credited()
        {
            string? shots = Environment.GetEnvironmentVariable("JONDO_LAUNCHER_SHOTS");
            for (int which = LauncherBackground.All.Count - 1; which >= 0; which--)
            {
                var picture = LauncherBackground.All[which];
                var window = new MainWindow { Width = 1280, Height = 760 };
                try
                {
                    window.Show();
                    window.FindControl<ComboBox>("BackgroundSelector")!.SelectedIndex = which;
                    Assert.Equal(picture.Key, LauncherPreferences.Background);
                    var shown = Assert.IsAssignableFrom<Bitmap>(window.FindControl<Image>("Fondo")!.Source);
                    Assert.Same(LauncherSkin.LoadImage(picture.File), shown);
                    Assert.Equal(16 / 9d, shown.Size.AspectRatio, 2);
                    var credit = window.FindControl<TextBlock>("BackgroundCredit")!;
                    Assert.Equal(picture.Artist.Length > 0, credit.IsVisible);
                    Assert.Contains(picture.Artist, credit.Text ?? "");
                    foreach (string section in new[] { "jugar", "ajustes" })
                    {
                        window.MostrarSeccionDeMentira(section, instalado: true);
                        using var frame = window.CaptureRenderedFrame();
                        if (shots is { Length: > 0 }) frame!.Save(Path.Combine(shots, $"background-{which}-{section}.png"));
                    }
                }
                finally { window.Close(); }

                // The next start has it, whatever language it is in.
                var again = new MainWindow();
                try { Assert.Equal(which, again.FindControl<ComboBox>("BackgroundSelector")!.SelectedIndex); }
                finally { again.Close(); }
            }
        }

        [Fact]
        public void Each_is_named_and_credited_in_every_language()
        {
            foreach (var language in Enum.GetValues<Language>())
            {
                Assert.Equal(LauncherBackground.All.Count, LauncherBackground.All.Select(each => each.Name(language)).Distinct().Count());
                Assert.All(LauncherBackground.All.Where(each => each.Artist.Length > 0), each =>
                {
                    Assert.Contains("Ankama", each.Credit(language));
                    Assert.Contains(each.Artist, each.Credit(language));
                });
            }

            Assert.Same(LauncherBackground.All[0], LauncherBackground.Of("of a later version"));
        }
    }
}
