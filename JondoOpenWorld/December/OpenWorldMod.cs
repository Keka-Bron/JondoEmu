using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppAleCore.Data.UnityClient;
using Il2CppCore.Rendering.Map.GameObjects;
using Il2CppCysharp.Threading.Tasks;
using MelonLoader;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

[assembly: MelonInfo(typeof(JondoOpenWorld.OpenWorldMod), "JondoOpenWorld", "1.1.0", "Jondo")]
[assembly: MelonGame("Ankama", "Dofus")]

namespace JondoOpenWorld;

/// <summary>
/// December renderer: map presentation is now uj, owned by erf. Neighbours use their
/// own presentation objects, never the main loading service or its network locks.
/// </summary>
public sealed partial class OpenWorldMod : MelonMod
{
    private const float Width = 1204f, Height = 860f;
    private sealed class Neighbour
    {
        internal long Id;
        internal Vector3 Offset;
        internal Il2Cpp.uj Renderer;
        internal AsyncOperationHandle<ClientMapData> Asset;
        internal UniTask Task;
        internal int Stage;
        internal float Started;
        internal GameObject Root;
        internal readonly List<Material> Materials = new();
        internal Mesh StencilMesh;
        internal readonly List<Mesh> Meshes = new();
        internal Color CameraBackground;
    }
    private readonly Dictionary<long, Neighbour> maps = new();
    private readonly Queue<(long id, Vector3 offset)> queue = new();
    private readonly Dictionary<IntPtr, float> zooms = new();
    private readonly HashSet<long> failed = new();
    private readonly List<Neighbour> retired = new();
    private readonly Dictionary<IntPtr, Renderer> masks = new();
    private float nextMasks;
    private Transform entities;
    private sealed class Actor
    {
        internal Vector3 Offset, Last;
        internal bool Placed;
    }
    private readonly Dictionary<IntPtr, Actor> actors = new();
    private Il2Cpp.erf main;
    private Neighbour loading;
    private long centre;
    private float nextScan;
    private float mapReadyAt;
    private bool enabled;
    private int mode = 1;
    private MelonPreferences_Entry<int> modePreference;

    public override void OnInitializeMelon()
    {
        modePreference = MelonPreferences.CreateCategory("JondoOpenWorld").CreateEntry("Mode", 1);
        mode = Math.Clamp(modePreference.Value, 0, 2);
        enabled = mode != 0;
        LoggerInstance.Msg("[OpenWorld 3.8.2.5] Ready; F9 toggles, Ctrl+F9 changes zoom.");
    }

    public override void OnUpdate()
    {
        try
        {
            foreach (var item in retired.ToArray())
                if (item.Task.GetAwaiter().IsCompleted) { Release(item); retired.Remove(item); }
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && keyboard.f9Key.wasPressedThisFrame)
            {
                if (keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed)
                { mode = mode == 2 ? 1 : 2; enabled = true; }
                else enabled = !enabled;
                modePreference.Value = enabled ? mode : 0;
                MelonPreferences.Save();
                if (!enabled) Clear();
                centre = 0;
                LoggerInstance.Msg("[OpenWorld 3.8.2.5] " + (enabled ? "on" : "off"));
            }
            if (!enabled) return;
            if (centre != 0 && main?.dqly != null && main.dqly.id != centre) Recenter(main.dqly);
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 1f;
                FindMain();
                if (main == null || main.dqly == null || main.dqlx?.dhzy == null) return;
                if (main.dqly.id != centre) Recenter(main.dqly);
            }
            if (main == null || main.dqly == null || centre == 0) return;
            Pump();
            if (maps.Count > 0 && Time.unscaledTime >= nextMasks)
            {
                nextMasks = Time.unscaledTime + 2f;
                foreach (var renderer in Object.FindObjectsOfType<Renderer>(true))
                    for (var parent = renderer.transform; parent != null; parent = parent.parent)
                        if (parent.name == "WorldMaskContainer" || parent.name == "FrustumContainer")
                        {
                            if (renderer.enabled) { masks[renderer.Pointer] = renderer; renderer.enabled = false; }
                            break;
                        }
            }
        }
        catch (Exception error)
        {
            LoggerInstance.Warning("[OpenWorld 3.8.2.5] " + error.Message);
            if (loading != null) { failed.Add(loading.Id); Destroy(loading); loading = null; }
            nextScan = Time.unscaledTime + 3f;
        }
    }

    public override void OnLateUpdate()
    {
        // Loading is asynchronous: native Load enables its roots before completing.
        // Keep that unfinished presentation out of the current map on every frame.
        if (loading?.Renderer != null)
        {
            foreach (var root in Roots(loading.Renderer)) root.SetActive(false);
            if (loading.Renderer.diaa != null) loading.Renderer.diaa.enabled = false;
        }
        if (!enabled || centre == 0 || maps.Count == 0 || main?.dqlx == null) return;
        try
        {
            MoveActors();
            var camera = main.dqlx.diaj.dqiq;
            if (camera == null || !camera.orthographic) return;
            if (!zooms.ContainsKey(camera.Pointer)) zooms[camera.Pointer] = camera.orthographicSize;
            camera.orthographicSize = mode == 2 ? 1000f : 750f;
        }
        catch { }
    }

    private void FindMain()
    {
        foreach (var controller in Object.FindObjectsOfType<MapController>())
        {
            var service = controller.ditc?.TryCast<Il2Cpp.erf>();
            if (service != null && service.dqly != null) { main = service; return; }
        }
        main = null;
    }

    private void Recenter(ClientMapData data)
    {
        Clear();
        centre = data.id;
        // The current map owns the initial atlas loads. Let them finish before
        // opening another presentation that requests those same sprite assets.
        mapReadyAt = Time.unscaledTime + 3f;
        failed.Clear();
        var information = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot.GetMapInformationById(centre);
        // Interiors must not reveal unrelated maps that happen to share coordinates.
        if (information == null || (Convert.ToInt64(information.m_flags) & 2097152) == 0) return;
        Add(data.rightNeighbourId, new Vector3(Width, 0, 0));
        Add(data.bottomNeighbourId, new Vector3(0, -Height, 0));
        Add(data.leftNeighbourId, new Vector3(-Width, 0, 0));
        Add(data.topNeighbourId, new Vector3(0, Height, 0));
        LoggerInstance.Msg($"[OpenWorld 3.8.2.5] Map {centre}: {queue.Count} neighbours queued.");
    }

    private void Add(long id, Vector3 offset)
    {
        if (id <= 0 || id == centre || failed.Contains(id) || maps.ContainsKey(id) || queue.Any(x => x.id == id) || maps.Count + queue.Count >= 8) return;
        var origin = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot.GetMapInformationById(centre);
        var info = Il2CppCore.DataCenter.DataCenterModule.mapsInformationDataRoot.GetMapInformationById(id);
        if (origin == null || info == null || origin.worldMap != info.worldMap || (Convert.ToInt64(info.m_flags) & 2097152) == 0) return;
        int dx = info.posX - origin.posX, dy = info.posY - origin.posY;
        if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1 || Math.Abs(dx * Width - offset.x) > 1 || Math.Abs(-dy * Height - offset.y) > 1) return;
        queue.Enqueue((id, offset));
    }

    private void Pump()
    {
        if (loading == null)
        {
            if (queue.Count == 0 || retired.Count != 0 || Time.unscaledTime < mapReadyAt) return;
            var next = queue.Dequeue();
            loading = new Neighbour { Id = next.id, Offset = next.offset, Started = Time.unscaledTime };
            loading.Asset = Addressables.LoadAssetAsync<ClientMapData>(new Il2CppSystem.Object(
                Il2CppInterop.Runtime.IL2CPP.ManagedStringToIl2Cpp($"map_{next.id}.asset")));
            return;
        }
        var item = loading;
        if (Time.unscaledTime - item.Started > 60) throw new TimeoutException($"Neighbour {item.Id} load timed out");
        if (item.Stage == 0)
        {
            if (!item.Asset.IsDone) return;
            if (item.Asset.Status != AsyncOperationStatus.Succeeded || item.Asset.Result == null)
                throw new InvalidOperationException($"Map asset {item.Id} unavailable");
            var shader = main.dqlx.diac.dian.diba.shader;
            item.Renderer = new Il2Cpp.uj(shader, main.dqld, main.dqkz, main.dqlk, main.dqlg, main.dqlc, main.dqlj, main.dqku, main.dqln);
            item.Renderer.diam.dhyn = main.dqlx.diam.dhyn;
            item.Renderer.diam.dhyo = main.dqlx.diam.dhyo;
            item.Renderer.diam.dhyp = main.dqlx.diam.dhyp;
            var controller = main.dqlx.dhzz;
            item.Task = item.Renderer.qrl(controller.ditc, controller.ditd, controller.dite, controller.ditf, controller.ditg, controller.diti, controller.dith);
            item.Stage = 1;
            return;
        }
        var awaiter = item.Task.GetAwaiter();
        if (!awaiter.IsCompleted) return;
        awaiter.GetResult();
        if (item.Stage == 1)
        {
            if (item.Renderer.dhzz != null) item.Renderer.dhzz.enabled = false;
            if (item.Renderer.dhzy != null) item.Renderer.dhzy.SetActive(false);
            // Names verified against the client's AsyncStateMachineAttribute:
            // qrl GenerateRootElements, qrm CreatePostProcessVolume,
            // qrn Preload, qro CreateBaseMaterials, qrp Load.
            item.Task = item.Renderer.qrm();
            item.Stage = 2;
            return;
        }
        if (item.Stage == 2)
        {
            if (item.Renderer.diaa != null) item.Renderer.diaa.enabled = false;
            item.Task = item.Renderer.qrn(item.Asset.Result, item.Id);
            item.Stage = 3;
            return;
        }
        if (item.Stage == 3)
        {
            item.Task = item.Renderer.qro(item.Asset.Result);
            item.Stage = 4;
            return;
        }
        if (item.Stage == 4)
        {
            item.CameraBackground = main.dqlx.diaj.dqiq.backgroundColor;
            item.Task = item.Renderer.qrp(main.dqlx.diaj.dqiq);
            item.Stage = 5;
            return;
        }
        item.Root = new GameObject("JondoOpenWorld-" + item.Id);
        foreach (var root in Roots(item.Renderer))
            root.transform.SetParent(item.Root.transform, true);
        item.Root.transform.position = item.Offset;
        main.dqlx.diaj.dqiq.backgroundColor = item.CameraBackground;
        if (item.Renderer.diaa != null) item.Renderer.diaa.enabled = false;
        PrepareScenery(item, maps.Count + 1);
        foreach (var root in Roots(item.Renderer)) root.SetActive(true);
        maps.Add(item.Id, item);
        var data = item.Asset.Result;
        Add(data.rightNeighbourId, item.Offset + new Vector3(Width, 0, 0));
        Add(data.bottomNeighbourId, item.Offset + new Vector3(0, -Height, 0));
        Add(data.leftNeighbourId, item.Offset + new Vector3(-Width, 0, 0));
        Add(data.topNeighbourId, item.Offset + new Vector3(0, Height, 0));
        LoggerInstance.Msg($"[OpenWorld 3.8.2.5] Neighbour {item.Id} rendered at {item.Offset.x},{item.Offset.y}.");
        AskActors(item.Id);
        loading = null;
    }

    private void Destroy(Neighbour item)
    {
        // A running native task may still own the renderer. Do not destroy objects beneath it.
        if (item.Renderer != null) foreach (var root in Roots(item.Renderer)) root.SetActive(false);
        if (item.Renderer == null || item.Task.GetAwaiter().IsCompleted) Release(item);
        else retired.Add(item);
    }

    private static void Release(Neighbour item)
    {
        if (item.Root != null) Object.Destroy(item.Root);
        else if (item.Renderer != null) foreach (var root in Roots(item.Renderer)) Object.Destroy(root);
        if (item.Asset.IsValid()) Addressables.Release(item.Asset);
        foreach (var material in item.Materials) if (material != null) Object.Destroy(material);
        if (item.StencilMesh != null) Object.Destroy(item.StencilMesh);
        foreach (var mesh in item.Meshes) if (mesh != null) Object.Destroy(mesh);
    }

    private static IEnumerable<GameObject> Roots(Il2Cpp.uj renderer)
    {
        var roots = new[] { renderer.dhzy, renderer.diab?.dhyv, renderer.diab?.dhyx,
            renderer.diab?.dhyz, renderer.diab?.dhzb, renderer.diae?.dhye,
            renderer.diad?.diau, renderer.diad?.diaw, renderer.diaa?.gameObject }.Where(g => g != null)
            .GroupBy(g => g.Pointer).Select(g => g.First()).ToArray();
        return roots.Where(g => !roots.Any(parent => parent.Pointer != g.Pointer && g.transform.IsChildOf(parent.transform))).ToArray();
    }

    private void Clear()
    {
        if (maps.Count > 0) { try { AskActors(0); } catch { } }
        actors.Clear();
        if (loading != null) { Destroy(loading); loading = null; }
        foreach (var item in maps.Values) Destroy(item);
        maps.Clear();
        queue.Clear();
        foreach (var renderer in masks.Values) if (renderer != null) renderer.enabled = true;
        masks.Clear();
        foreach (var camera in Camera.allCameras)
            if (zooms.TryGetValue(camera.Pointer, out float size)) camera.orthographicSize = size;
        zooms.Clear();
    }

    private void AskActors(long id)
    {
        if (main == null) return;
        var request = new Il2Cpp.jsq { fyyk = checked((int)id) };
        main.dqlm.yna(request.Cast<Il2CppGoogle.Protobuf.IMessage>());
    }

    private void MoveActors()
    {
        if (entities == null) entities = GameObject.Find("entities")?.transform;
        if (entities == null) return;
        for (int i = 0; i < entities.childCount; i++)
        {
            var transform = entities.GetChild(i);
            string name = transform.name;
            int minus = name.IndexOf('-');
            if (minus < 0) continue;
            int end = minus + 1;
            while (end < name.Length && char.IsDigit(name[end])) end++;
            if (!long.TryParse(name.Substring(minus, end-minus), out long alias) || alias > -1_000_000_000_000_000) continue;
            long map = (-alias - 1_000_000_000_000_000) / 1_000_000;
            Vector3 offset = maps.TryGetValue(map, out var item) ? item.Offset : new Vector3(200000, 200000, 0);
            if (!actors.TryGetValue(transform.Pointer, out var actor)) actors[transform.Pointer] = actor = new Actor();
            Vector3 position = transform.position;
            var applied = actor.Placed ? actor.Offset : new Vector3(0, 0, 0);
            float Distance(Vector3 a, Vector3 b) { float x=a.x-b.x, y=a.y-b.y; return x*x+y*y; }
            var withoutOffset = new Vector3(actor.Last.x - actor.Offset.x, actor.Last.y - actor.Offset.y, actor.Last.z);
            if (actor.Placed && Distance(position, withoutOffset) < Distance(position, actor.Last)) applied = new Vector3(0, 0, 0);
            position = new Vector3(position.x + offset.x - applied.x, position.y + offset.y - applied.y, position.z);
            transform.position = position;
            foreach (var renderer in transform.GetComponentsInChildren<Renderer>(true))
                renderer.sortingOrder = maps.TryGetValue(map, out var drawn) ? Order(drawn.Offset) : 0;
            actor.Offset = offset; actor.Last = position; actor.Placed = true;
        }
    }

    public override void OnDeinitializeMelon() => Clear();
}
