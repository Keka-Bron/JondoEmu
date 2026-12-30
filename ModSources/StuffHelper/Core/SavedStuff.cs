using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace StuffHelper.Core
{
    /// <summary>A character's current set, kept on the player's own computer: one small file per character.</summary>
    public sealed class SavedStuff
    {
        public string Name { get; set; } = "";
        /// <summary>Its page on Dofusbook, or null.</summary>
        public string Url { get; set; }
        /// <summary>The item of each worn slot (<see cref="StuffSlots"/>).</summary>
        public Dictionary<int, int> Slots { get; set; } = new Dictionary<int, int>();

        private static string FileOf(string folder, long character) => Path.Combine(folder, character + ".json");

        /// <summary>Null when the character has none, or its file cannot be read.</summary>
        public static SavedStuff Load(string folder, long character)
        {
            try
            {
                string file = FileOf(folder, character);
                var stuff = File.Exists(file) ? JsonSerializer.Deserialize<SavedStuff>(File.ReadAllText(file)) : null;
                if (stuff?.Slots == null || stuff.Slots.Count == 0) return null;
                stuff.Name ??= "";
                if (!Dofusbook.IsDofusbook(stuff.Url)) stuff.Url = null;
                return stuff;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        /// <summary>Written beside and then moved over, so that a crash leaves the earlier one whole.</summary>
        public void Save(string folder, long character)
        {
            Directory.CreateDirectory(folder);
            string file = FileOf(folder, character);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(file + ".tmp", file, true);
        }

        public static void Forget(string folder, long character) => File.Delete(FileOf(folder, character));
    }
}
