using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Launcher.UI
{
    /// <summary>A picture that the player can have behind the launcher, with who made it.</summary>
    /// <param name="Key">What is kept in the preferences; empty is the one it has always had.</param>
    /// <param name="File">The file of launcher_assets, which the executable carries too.</param>
    /// <param name="Artist">Who retouched it for Jondo; empty when nobody did.</param>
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

        internal static string Label(Language language) => language switch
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

        /// <summary>Whose it is: the art of the game, and who worked on it for the launcher.</summary>
        internal string Credit(Language language) => Artist.Length == 0 ? "" : language switch
        {
            Language.En => $"Dofus art by Ankama, retouched by {Artist}",
            Language.Fr => $"Illustration de Dofus par Ankama, retouchée par {Artist}",
            Language.Pt => $"Arte de Dofus da Ankama, retocada por {Artist}",
            Language.Ru => $"Иллюстрация Dofus от Ankama, доработал {Artist}",
            _ => $"Arte de Dofus de Ankama, retocada por {Artist}",
        };
    }
}
