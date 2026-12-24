using UnityEngine.UIElements;

namespace Heroes;

public partial class HeroesMod
{
    private static VisualElement decemberButton;
    private static void EnsureDecemberButton()
    {
        if (!(_list is System.Text.Json.JsonElement list) || Long(list, "master") == 0 && !Bool(list, "on")) return;
        if (decemberButton?.panel != null) return;
        var layer = FindLayer();
        if (layer == null) return;
        decemberButton = Button(Do(() => { if (_window == null) Open(); else Close(); }), T("button"), true, true);
        decemberButton.name = "JondoHeroesToggle";
        decemberButton.style.position = new StyleEnum<Position>(Position.Absolute);
        decemberButton.style.width = new StyleLength(80f);
        decemberButton.style.height = new StyleLength(30f);
        decemberButton.style.right = new StyleLength(12f);
        decemberButton.style.top = new StyleLength(42f);
        decemberButton.tooltip = T("title") + " (Ctrl+Tab)";
        layer.Add(decemberButton);
    }
}
