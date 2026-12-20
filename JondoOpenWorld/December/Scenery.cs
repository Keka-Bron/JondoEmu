using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace JondoOpenWorld;

public sealed partial class OpenWorldMod
{
    private static int Order(Vector3 offset) => 100 + (int)Math.Round(-offset.y / Height) * 10;

    /// <summary>Separate map-local materials, world wind pivots and stencil rectangles.</summary>
    private static void PrepareScenery(Neighbour item, int stencil)
    {
        // Ambient particles (fog, light shafts) extend far outside their map. Keep
        // the current map's effects; neighbours contribute geometry and actors.
        foreach (var particle in item.Root.GetComponentsInChildren<ParticleSystem>(true))
        {
            particle.Stop();
            var renderer = particle.GetComponent<ParticleSystemRenderer>();
            if (renderer != null) renderer.enabled = false;
        }
        var renderers = item.Root.GetComponentsInChildren<MeshRenderer>(true).ToArray();
        var copies = new Dictionary<IntPtr, Material>();
        int firstQueue = int.MaxValue, layer = 0;
        Shader stencilShader = null;
        foreach (var renderer in renderers)
        {
            // The map shader expects mesh and world coordinates to agree. Moving
            // only the transform breaks its rotation, scale and wind animation.
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter?.sharedMesh != null && filter.sharedMesh.isReadable)
            {
                var meshCopy = UnityEngine.Object.Instantiate(filter.sharedMesh);
                item.Meshes.Add(meshCopy);
                var vertices = meshCopy.vertices;
                for (int n = 0; n < vertices.Length; n++)
                {
                    var value = vertices[n]; value.x += item.Offset.x; value.y += item.Offset.y; vertices[n] = value;
                }
                meshCopy.vertices = vertices;
                meshCopy.RecalculateBounds();
                filter.sharedMesh = meshCopy;
                var position = renderer.transform.position;
                renderer.transform.position = new Vector3(position.x-item.Offset.x, position.y-item.Offset.y, position.z);
            }
            layer = renderer.gameObject.layer;
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                var original = materials[i];
                if (original == null) continue;
                if (!copies.TryGetValue(original.Pointer, out var copy))
                {
                    copies[original.Pointer] = copy = new Material(original) { name = "Jondo neighbour " + item.Id };
                    item.Materials.Add(copy);
                    foreach (string name in new[] { "_RotationCenter", "_ScalePivot" })
                    {
                        if (!copy.HasProperty(name)) continue;
                        var value = copy.GetVector(name); value.x += item.Offset.x; value.y += item.Offset.y; copy.SetVector(name, value);
                    }
                    foreach (string name in new[] { "_WSBendCenters", "_WSBendStarts" })
                    {
                        try
                        {
                            var values = copy.GetVectorArray(name);
                            if (values == null || values.Length == 0) continue;
                            for (int n = 0; n < values.Length; n++)
                            {
                                var value = values[n]; value.x += item.Offset.x; value.y += item.Offset.y; values[n] = value;
                            }
                            copy.SetVectorArray(name, values);
                        }
                        catch { }
                    }
                    if (copy.HasProperty("_StencilRef") && copy.HasProperty("_StencilComp") && copy.HasProperty("_ColorMask"))
                    {
                        stencilShader ??= copy.shader;
                        firstQueue = Math.Min(firstQueue, copy.renderQueue);
                        copy.SetFloat("_StencilRef", stencil);
                        copy.SetFloat("_StencilComp", 3); // Equal: draw only in this map's rectangle.
                        copy.SetFloat("_StencilOp", 0);   // Keep the map number.
                    }
                }
                materials[i] = copy;
            }
            renderer.sharedMaterials = materials;
            renderer.sortingOrder = Order(item.Offset);
        }
        if (stencilShader == null) throw new InvalidOperationException("The map shader has no rectangle clipping support.");
        var writer = new Material(stencilShader) { name = "Jondo map rectangle", mainTexture = Texture2D.whiteTexture };
        item.Materials.Add(writer);
        writer.SetFloat("_ColorMask", 0);
        writer.SetFloat("_StencilRef", stencil);
        writer.SetFloat("_StencilComp", 8); // Always.
        writer.SetFloat("_StencilOp", 2);   // Replace.
        if (writer.HasProperty("_ZWrite")) writer.SetFloat("_ZWrite", 0);
        if (writer.HasProperty("_ZTestComp")) writer.SetFloat("_ZTestComp", 8);
        writer.renderQueue = Math.Max(0, firstQueue - 1);
        var go = new GameObject("Jondo map clip") { layer = layer };
        go.transform.SetParent(item.Root.transform, false);
        var mesh = item.StencilMesh = new Mesh { name = "Jondo map rectangle" };
        const float gridCentreY = 64.5f;
        mesh.vertices = new[] { new Vector3(-Width/2, gridCentreY-Height/2, 0), new Vector3(Width/2, gridCentreY-Height/2, 0),
            new Vector3(Width/2, gridCentreY+Height/2, 0), new Vector3(-Width/2, gridCentreY+Height/2, 0) };
        mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mask = go.AddComponent<MeshRenderer>();
        mask.shadowCastingMode = ShadowCastingMode.Off;
        mask.receiveShadows = false;
        mask.sortingOrder = Order(item.Offset) - 1;
        mask.sharedMaterial = writer;
    }
}
