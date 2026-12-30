using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using MelonLoader;
using StuffHelper.Core;
using UnityEngine.InputSystem;

[assembly: MelonInfo(typeof(StuffHelper.StuffHelperMod), "StuffHelper", "1.0.0", "Jondo")]
[assembly: MelonGame("Ankama", "Dofus")]

namespace StuffHelper
{
    /// <summary>What the server says the character has: the answer of its stuffhelper/storages route.</summary>
    internal sealed class Owned
    {
        public long Character;
        public int Breed, Level, Strength, Intelligence, Chance, Agility;
        private readonly List<(Place Place, int Gid, int Quantity)> _units = new List<(Place, int, int)>();

        public static Owned Read(JsonElement body)
        {
            var own = new Owned
            {
                Character = body.GetProperty("character").GetInt64(),
                Breed = body.GetProperty("breed").GetInt32(),
                Level = body.GetProperty("level").GetInt32(),
                Strength = body.GetProperty("strength").GetInt32(),
                Intelligence = body.GetProperty("intelligence").GetInt32(),
                Chance = body.GetProperty("chance").GetInt32(),
                Agility = body.GetProperty("agility").GetInt32(),
            };
            foreach (var (name, place) in new[] { ("worn", Place.Worn), ("bag", Place.Bag), ("havenBag", Place.HavenBag), ("bank", Place.Bank) })
                foreach (var pair in body.GetProperty(name).EnumerateArray())
                    own._units.Add((place, pair[0].GetInt32(), pair[1].GetInt32()));
            return own;
        }

        /// <summary>A fresh count each time: working out a craft uses it up.</summary>
        public Stock Stock()
        {
            var stock = new Stock();
            foreach (var (place, gid, quantity) in _units) stock.Add(place, gid, quantity);
            return stock;
        }
    }

    /// <summary>
    /// A window that follows the set the player wants: chosen on Dofusbook, compared with what the character wears and
    /// keeps, and worked out as resources for what is left to craft.
    /// </summary>
    public class StuffHelperMod : MelonMod
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        private static readonly ConcurrentQueue<Action> ToUnity = new ConcurrentQueue<Action>();
        private static MelonPreferences_Entry<string> _key;
        private static string _token = "", _answer;
        private static bool _asking;
        private static float _nextAsk;

        internal static string Folder => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "StuffHelper");
        internal static Shortcut Key { get; private set; } = Shortcut.Default;

        /// <summary>Null until the server has answered for a character in the world; <see cref="Problem"/> says why.</summary>
        internal static Owned Owned { get; private set; }
        internal static string Problem { get; private set; } = "loading";

        public override void OnInitializeMelon()
        {
            _token = (Environment.GetEnvironmentVariable("JONDO_PLAYER_TOKEN")
                      ?? Environment.GetEnvironmentVariable("JONDO_CONTROL_TOKEN") ?? "").Trim();
            var settings = MelonPreferences.CreateCategory("StuffHelper");
            _key = settings.CreateEntry("Shortcut", Shortcut.Default.ToString());
            Key = Shortcut.Parse(_key.Value);
            try { ClientNames.Install(HarmonyInstance); }
            catch (Exception ex) { LoggerInstance.Warning($"[StuffHelper] No encyclopedia links: {ex.Message}"); }
            LoggerInstance.Msg(_token.Length > 0
                ? $"[StuffHelper] Ready: {Key} opens the window."
                : "[StuffHelper] No session token from the launcher: the window stays closed.");
        }

        public override void OnUpdate()
        {
            if (_token.Length == 0) return;
            while (ToUnity.TryDequeue(out var action)) Try(action);

            if (StuffWindow.Capturing) Try(Capture);
            else if (Pressed(Key)) Try(StuffWindow.Toggle);
            else if (StuffWindow.IsOpen && Down(UnityEngine.InputSystem.Key.Escape)) StuffWindow.Close();

            if (!StuffWindow.IsOpen) return;
            Try(StuffWindow.Tick);
            if (!_asking && UnityEngine.Time.unscaledTime >= _nextAsk) Ask();
        }

        private static void Try(Action action)
        {
            try { action(); }
            catch (Exception ex) { MelonLogger.Warning($"[StuffHelper] {ex}"); }
        }

        /// <summary>Fetches pages of Huz's sets one after the other, and hands back each answer, or null for one that failed.</summary>
        internal static void Fetch(IReadOnlyList<string> urls, Action<List<(List<HuzStuff> Stuffs, bool More)?>> done)
        {
            Task.Run(async () =>
            {
                var answers = new List<(List<HuzStuff>, bool)?>();
                foreach (string url in urls)
                {
                    try
                    {
                        using var response = await Site.GetAsync(url);
                        response.EnsureSuccessStatusCode();
                        answers.Add(Huzounet.Read(await response.Content.ReadAsStringAsync()));
                    }
                    catch (Exception ex)
                    {
                        MelonLogger.Warning($"[StuffHelper] {url}: {ex.Message}");
                        answers.Add(null);
                    }
                }
                ToUnity.Enqueue(() => done(answers));
            });
        }

        // It says what it is, and nothing about the player.
        private static readonly HttpClient Site = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = 4 << 20,
            DefaultRequestHeaders = { { "User-Agent", "StuffHelper/1.0" } },
        };

        internal static void AskNow() => _nextAsk = 0f;

        private static void Ask()
        {
            _asking = true;
            Task.Run(async () =>
            {
                int code = 0;
                string text = "";
                Owned own = null;
                try
                {
                    using var content = new StringContent(JsonSerializer.Serialize(new { token = _token }), Encoding.UTF8, "application/json");
                    using var response = await Http.PostAsync(Jondo.Unity.Launcher.LaunchPorts.Current.ApiUrl + "stuffhelper/storages", content);
                    text = await response.Content.ReadAsStringAsync();
                    code = (int)response.StatusCode;
                    if (code == 200)
                    {
                        using var parsed = JsonDocument.Parse(text);
                        own = Owned.Read(parsed.RootElement);
                    }
                }
                catch (Exception ex)
                {
                    code = 0;
                    text = ex.Message;
                }
                ToUnity.Enqueue(() =>
                {
                    _asking = false;
                    _nextAsk = UnityEngine.Time.unscaledTime + (own != null ? 4f : 8f);
                    // The same answer changes nothing: the window is not drawn again under the player's pointer.
                    string answer = code + text;
                    if (answer == _answer) return;
                    _answer = answer;
                    Owned = own;
                    Problem = own != null ? null : code switch { 409 => "world", 404 => "off", _ => "unreachable" };
                    StuffWindow.OwnedChanged();
                });
            });
        }

        // ─── The shortcut ────────────────────────────────────────────────────────────────

        private static bool Down(Key key)
        {
            try { return Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame; }
            catch { return false; }
        }

        private static bool Held(Func<Keyboard, UnityEngine.InputSystem.Controls.ButtonControl> modifier)
        {
            try { return Keyboard.current != null && modifier(Keyboard.current).isPressed; }
            catch { return false; }
        }

        private static (bool Ctrl, bool Alt, bool Shift) Modifiers()
            => (Held(k => k.ctrlKey), Held(k => k.altKey), Held(k => k.shiftKey));

        private static bool Pressed(Shortcut shortcut)
            => Enum.TryParse<Key>(shortcut.Key, out var key) && Down(key) &&
               Modifiers() == (shortcut.Ctrl, shortcut.Alt, shortcut.Shift);

        /// <summary>While the window waits for a new shortcut: the first usable one pressed is it.</summary>
        private static void Capture()
        {
            if (Down(UnityEngine.InputSystem.Key.Escape))
            {
                StuffWindow.EndCapture();
                return;
            }
            var (ctrl, alt, shift) = Modifiers();
            foreach (var key in Enum.GetValues<Key>())
            {
                var shortcut = new Shortcut(ctrl, alt, shift, key.ToString());
                if (!shortcut.Usable || !Down(key)) continue;
                Key = shortcut;
                _key.Value = shortcut.ToString();
                MelonPreferences.Save();
                StuffWindow.EndCapture();
                return;
            }
        }
    }
}
