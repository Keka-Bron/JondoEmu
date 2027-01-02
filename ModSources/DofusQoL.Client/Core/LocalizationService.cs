using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using MelonLoader;

namespace DofusQoL.Client.Core
{
    internal static class LocalizationService
    {
        private static readonly string[] SupportedLanguages = { "pt", "fr", "en", "es" };
        private static readonly Dictionary<string, Dictionary<string, string>> Dictionaries =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private static string _activeLanguage;
        private static bool _initialized;

        public static string ActiveLanguage
        {
            get
            {
                EnsureInitialized();
                DetectRuntimeLanguage();
                return _activeLanguage;
            }
        }

        public static void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;

            var asm = Assembly.GetExecutingAssembly();
            foreach (string lang in SupportedLanguages)
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string suffix = $".Localization.{lang}.json";
                string resName = null;
                foreach (string name in asm.GetManifestResourceNames())
                {
                    if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    {
                        resName = name;
                        break;
                    }
                }

                if (resName != null)
                {
                    try
                    {
                        using var stream = asm.GetManifestResourceStream(resName);
                        if (stream != null)
                        {
                            using var doc = JsonDocument.Parse(stream);
                            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                            {
                                foreach (var prop in doc.RootElement.EnumerateObject())
                                {
                                    if (prop.Value.ValueKind == JsonValueKind.String)
                                        map[prop.Name] = prop.Value.GetString() ?? prop.Name;
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        MelonLogger.Warning($"[DofusQoL] Failed loading localization resource {resName}: {ex.Message}");
                    }
                }

                Dictionaries[lang] = map;
            }

            _activeLanguage = ReadCommandLineLanguage() ?? "en";
        }

        public static string NormalizeLanguage(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "en";
            string code = raw.Trim().ToLowerInvariant();
            if (code.StartsWith("pt")) return "pt";
            if (code.StartsWith("fr")) return "fr";
            if (code.StartsWith("es")) return "es";
            if (code.StartsWith("en")) return "en";
            return "en";
        }

        private static string ReadCommandLineLanguage()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i + 1 < args.Length; i++)
                {
                    if (string.Equals(args[i], "--langCode", StringComparison.OrdinalIgnoreCase))
                        return NormalizeLanguage(args[i + 1]);
                }
            }
            catch { }
            return null;
        }

        private static void DetectRuntimeLanguage()
        {
            try
            {
                // Observe Dofus runtime config language if changed dynamically, otherwise keep CLI --langCode
                string detected = ReadCommandLineLanguage();
                if (!string.IsNullOrEmpty(detected))
                    _activeLanguage = detected;
            }
            catch { }
        }

        public static string T(string key, params object[] args)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(key)) return "";

            string lang = ActiveLanguage;
            string template = null;

            if (Dictionaries.TryGetValue(lang, out var ownDict) && ownDict.TryGetValue(key, out var ownText))
                template = ownText;
            else if (Dictionaries.TryGetValue("en", out var enDict) && enDict.TryGetValue(key, out var enText))
                template = enText;

            if (template == null) return key;
            if (args == null || args.Length == 0) return template;

            try
            {
                return string.Format(CultureInfo.InvariantCulture, template, args);
            }
            catch
            {
                return template;
            }
        }

        public static string FormatServerMessage(JsonElement body, string fallbackKey = "dofus_qol.server_error")
        {
            string key = body.TryGetProperty("messageKey", out var kEl) && kEl.ValueKind == JsonValueKind.String
                ? (kEl.GetString() ?? "")
                : "";
            if (string.IsNullOrEmpty(key))
                return T(fallbackKey);

            var args = new List<object>();
            if (body.TryGetProperty("messageArgs", out var aEl) && aEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in aEl.EnumerateArray())
                {
                    switch (item.ValueKind)
                    {
                        case JsonValueKind.Number:
                            if (item.TryGetInt64(out long l)) args.Add(FormatNumber(l));
                            else args.Add(item.GetRawText());
                            break;
                        case JsonValueKind.String:
                            args.Add(item.GetString() ?? "");
                            break;
                        case JsonValueKind.True:
                        case JsonValueKind.False:
                            args.Add(item.GetBoolean());
                            break;
                        default:
                            args.Add(item.ToString());
                            break;
                    }
                }
            }

            return T(key, args.ToArray());
        }

        public static string FormatNumber(long value)
        {
            string sep = ActiveLanguage == "en" ? "," : " ";
            string raw = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
            var sb = new System.Text.StringBuilder(raw.Length + 6);
            if (value < 0) sb.Append('-');
            for (int i = 0; i < raw.Length; i++)
            {
                if (i > 0 && (raw.Length - i) % 3 == 0)
                    sb.Append(sep);
                sb.Append(raw[i]);
            }
            return sb.ToString();
        }
    }
}
