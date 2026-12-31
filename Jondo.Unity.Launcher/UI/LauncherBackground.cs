using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Launcher.UI
{
    /// <summary>A picture that the player can have behind the launcher, with who made it.</summary>
    /// <param name="Key">What is kept in the preferences; empty is the one it has always had.</param>
    /// <param name="File">The file of launcher_assets, which the executable carries too.</param>
    /// <param name="Artist">Who made it for Jondo; empty for its own.</param>
    internal sealed record LauncherBackground(string Key, string File, string Artist = "")
    {
        internal static readonly IReadOnlyList<LauncherBackground> All =
        [
            new("", "dofus_bg_upscaled.jpg"),
            new("siege", "background_siege.jpg", "GVOZDЬ"),
            new("heroes", "background_heroes.jpg", "GVOZDЬ"),
        ];

        /// <summary>The one of a key; the first when it is of none, such as one that a later version had.</summary>
        internal static LauncherBackground Of(string key) => All.FirstOrDefault(each => each.Key == key) ?? All[0];

        internal static string Title(Language language) => language switch
        {
            Language.En => "Background",
            Language.Fr => "Fond d'écran",
            Language.Pt => "Imagem de fundo",
            Language.Ru => "Фон",
            _ => "Imagen de fondo",
        };

        internal string Name(Language language) => (Key, language) switch
        {
            ("siege", Language.En) => "The siege",
            ("siege", Language.Fr) => "Le siège",
            ("siege", Language.Pt) => "O cerco",
            ("siege", Language.Ru) => "Осада",
            ("siege", _) => "El asedio",
            ("heroes", Language.En) => "The heroes",
            ("heroes", Language.Fr) => "Les héros",
            ("heroes", Language.Pt) => "Os heróis",
            ("heroes", Language.Ru) => "Герои",
            ("heroes", _) => "Los héroes",
            (_, Language.En) => "Jondo's own",
            (_, Language.Fr) => "Celui de Jondo",
            (_, Language.Pt) => "A do Jondo",
            (_, Language.Ru) => "Как в Jondo",
            _ => "La de Jondo",
        };

        /// <summary>What the list says: its name and, when somebody made it for Jondo, who.</summary>
        internal string Label(Language language) => Artist.Length == 0 ? Name(language) : Name(language) + " - " + language switch
        {
            Language.En => $"Made by {Artist}",
            Language.Fr => $"Fait par {Artist}",
            Language.Pt => $"Feito por {Artist}",
            Language.Ru => $"Автор: {Artist}",
            _ => $"Hecho por {Artist}",
        };
    }
}
