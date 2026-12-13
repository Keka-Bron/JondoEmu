using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The look of the REAL EQUIPMENT worn: which skin each real item (weapon, hat, cape...) puts into the
    /// f6 of the character's look.
    ///
    /// Not to be confused with <see cref="Cosmetics"/>, which is about appearance garments (Merkasako):
    /// those are indexed by the cosmetic garment's gid, and this by the real item's TEMPLATE ID
    /// (ItemTemplates.Id), measured on the tournament server's captures with
    /// tools/extraer_equipo_real.py. See equipment_skins.json.
    /// </summary>
    public static class EquipmentSkins
    {
        private static readonly Dictionary<int, int> _skins = new Dictionary<int, int>();
        /// <summary>
        /// Whether the table is filled in and safe to read. Volatile because the fast path in
        /// <see cref="EnsureLoaded"/> reads it outside the lock.
        /// </summary>
        private static volatile bool _loaded;
        private static readonly object _lock = new object();

        /// <summary>
        /// Reads the file, once per run. Kept as a separate call so the server can pay for it at
        /// boot, with its log line, rather than on whoever builds the first look.
        /// </summary>
        /// <remarks>
        /// CALLING IT AGAIN DOES NOTHING, ON PURPOSE. It used to clear the table and read the file
        /// afresh, and while it did that -- holding a lock no reader takes -- everybody building a
        /// look saw an empty table, or worse, one being written under them. equipment_skins.json is
        /// a measurement that does not change while the server is up, so there was nothing to
        /// reload.
        /// </remarks>
        public static void Initialize() => EnsureLoaded();

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                try
                {
                    Load();
                    Console.WriteLine($"[Equipment] {_skins.Count} real items with their skin.");
                }
                finally
                {
                    // Raised last, so the fast path above never lets a reader onto a half-filled
                    // table; and in a finally so a missing file counts as tried.
                    _loaded = true;
                }
            }
        }

        private static void Load()
        {
            string path = Paths.EquipmentSkinsJson;
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Equipment] {Path.GetFileName(path)} is missing.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("skins", out var skins)) return;

                foreach (var entry in skins.EnumerateObject())
                {
                    if (!int.TryParse(entry.Name, out int templateId)) continue;
                    if (entry.Value.TryGetInt32(out int skinId)) _skins[templateId] = skinId;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Equipment] Could not read the equipment's look: {ex.Message}");
            }
        }

        /// <summary>The item type -- hat 16, cape 17, shield 82 -- whose piece puts this skin on, or zero.</summary>
        public static int TypeOfSkin(int skin)
        {
            EnsureLoaded();
            var byType = _typeOfSkin;
            if (byType == null)
            {
                byType = new Dictionary<int, int>();
                foreach (var (template, itsSkin) in _skins)
                {
                    int type = Forgemagic.TemplateOf(template)?.Type ?? 0;
                    if (type != 0) byType.TryAdd(itsSkin, type);
                }
                _typeOfSkin = byType;
            }
            return byType.TryGetValue(skin, out int found) ? found : 0;
        }

        private static Dictionary<int, int>? _typeOfSkin;

        /// <summary>Every real item with its skin measured.</summary>
        public static IReadOnlyDictionary<int, int> All { get { EnsureLoaded(); return _skins; } }

        /// <summary>The skin that real item puts in, or zero if we do not have it measured.</summary>
        public static int SkinOf(int templateId)
        {
            EnsureLoaded();
            return _skins.TryGetValue(templateId, out int skin) ? skin : 0;
        }
    }
}
