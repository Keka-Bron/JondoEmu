using System;
using System.Text;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace JondoFix
{
    /// <summary>
    /// The scene's objects for the test harness («scene root prefix»): those under a named root whose
    /// name starts with the prefix, with their children, components and renderers (enabled, sorting,
    /// materials with their queues, bounds). A mod that draws beside the client's own entities needs
    /// to know how the client builds and orders them; this says it from the running client.
    /// Only TestInput calls this, so it only runs in a client started for the harness.
    /// </summary>
    internal static class SceneDump
    {
        private const int MostChars = 60000;

        internal static string Describe(string root, string prefix)
        {
            var go = GameObject.Find(root);
            if (go == null) return $"no object named {root}";
            var sb = new StringBuilder();
            var t = go.transform;
            sb.Append($"{root}: {t.childCount} children; ");
            for (int i = 0; i < t.childCount && sb.Length < MostChars; i++)
            {
                var c = t.GetChild(i);
                if (!c.name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                Walk(c, 0, sb);
            }
            return sb.ToString();
        }

        private static void Walk(Transform t, int depth, StringBuilder sb)
        {
            if (depth > 5 || sb.Length >= MostChars) return;
            var p = t.position;
            sb.Append($"[{depth}] {t.name} active={t.gameObject.activeInHierarchy} pos=({p.x:0.#},{p.y:0.#},{p.z:0.##}) scale=({t.lossyScale.x:0.##},{t.lossyScale.y:0.##}) layer={t.gameObject.layer} {{");
            foreach (var component in t.GetComponents<Component>())
            {
                if (component == null) continue;
                string kind = component.GetIl2CppType().Name;
                sb.Append(kind);
                var renderer = component.TryCast<Renderer>();
                if (renderer != null)
                {
                    var b = renderer.bounds;
                    sb.Append($"(on={renderer.enabled} sort={renderer.sortingLayerName}/{renderer.sortingOrder} bounds=({b.min.x:0},{b.min.y:0})-({b.max.x:0},{b.max.y:0}) mats=");
                    try
                    {
                        foreach (var m in renderer.sharedMaterials)
                            sb.Append(m == null ? "null;" : $"{m.name}@{m.renderQueue}/{(m.shader != null ? m.shader.name : "?")};");
                    }
                    catch (Exception ex) { sb.Append("? " + ex.Message); }
                    sb.Append(')');
                }
                var collider = component.TryCast<Collider2D>();
                if (collider != null)
                {
                    var b = collider.bounds;
                    sb.Append($"(on={collider.enabled} bounds=({b.min.x:0},{b.min.y:0})-({b.max.x:0},{b.max.y:0}))");
                }
                sb.Append(' ');
            }
            sb.Append("} ");
            for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), depth + 1, sb);
        }
    }
}
