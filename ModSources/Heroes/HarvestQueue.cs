using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using MelonLoader;

namespace Heroes
{
    /// <summary>
    /// The client's own queue of resources, shared with the heroes: what waits behind the resource the master is on
    /// is offered to the server, and what a hero takes leaves the queue. The rest stays in it, the master's.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Client 3.6.10.x only (HeroesMod.December.cs has none of it: the names below are another client's there). The
    /// queue is the «autotrip» service, <c>eoh</c>: <c>dpgd</c> its items, <c>eoe</c> the ones that are an interactive
    /// element, <c>bagq</c> what takes an item's mark off the map -- as <c>eoh.bagh</c> does before removing it.
    /// Read in the client's code, not in a capture.
    /// </para>
    /// <para>Nothing is patched and nothing is asked until the server says the setting is on.</para>
    /// </remarks>
    internal static class HarvestQueue
    {
        private const float Every = 0.5f;
        /// <summary>As many as the server reads in one request.</summary>
        private const int MostOffered = 64;

        private static Il2Cpp.eoh _queue;
        private static bool _installed, _broken, _asking;
        private static volatile bool _on;
        private static float _next;
        private static int _waiting;
        private static volatile HashSet<long> _heroes = new HashSet<long>();

        internal static void Watch(float now, JsonElement? list)
        {
            if (_broken || now < _next) return;
            _next = now + Every;
            _on = ReadGroup(list);
            if (!_on) { _waiting = 0; return; }
            if (!_installed) Install();

            var items = _queue?.dpgd;
            if (items == null) return;
            int count = items.Count;
            // Its items go one at a time as they are gathered: several gone at once is the player emptying it.
            if (_waiting > 1 && count == 0) Cancel(null);
            _waiting = count;
            if (_asking || count < 2) return;

            var offered = new List<int>();
            for (int i = 1; i < count && offered.Count < MostOffered; i++)
                if (ElementOf(items[i]) is int element) offered.Add(element);
            if (offered.Count > 0) Offer(offered);
        }

        internal static void GiveUp(Exception ex)
        {
            _broken = true;
            _on = false;
            MelonLogger.Warning($"[Heroes] The heroes will not gather from the queue: {ex.Message}");
        }

        /// <summary>Whether there is somebody to share the queue with.</summary>
        private static bool ReadGroup(JsonElement? list)
        {
            if (!(list is JsonElement body) || body.ValueKind != JsonValueKind.Object
                || !body.TryGetProperty("simultaneousHarvesting", out var on) || on.ValueKind != JsonValueKind.True
                || body.TryGetProperty("inFight", out var fight) && fight.ValueKind == JsonValueKind.True
                || !body.TryGetProperty("characters", out var characters)) return false;
            var heroes = new HashSet<long>();
            foreach (var one in characters.EnumerateArray())
                if (one.GetProperty("hero").ValueKind == JsonValueKind.True) heroes.Add(one.GetProperty("id").GetInt64());
            _heroes = heroes;
            return heroes.Count > 0;
        }

        private static void Install()
        {
            _installed = true;
            var harmony = new HarmonyLib.Harmony("jondo.heroes.harvests");
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eoh), "bafz"),
                postfix: new HarmonyLib.HarmonyMethod(typeof(HarvestQueue).GetMethod(nameof(Queued))));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(Il2Cpp.eoh), "bagh"),
                prefix: new HarmonyLib.HarmonyMethod(typeof(HarvestQueue).GetMethod(nameof(OnlyTheMasters))));
        }

        private static int? ElementOf(Il2Cpp.eob item) => item?.TryCast<Il2Cpp.eoe>()?.dpfc?.dbdc;

        private static void Offer(List<int> elements)
        {
            _asking = true;
            Task.Run(async () =>
            {
                var (code, body) = await HeroesMod.AskAsync("heroes/harvest", new Dictionary<string, object> { ["elements"] = elements });
                HeroesMod.OnUnity(() =>
                {
                    _asking = false;
                    if (code != 200 || !(body is JsonElement answer) || !answer.TryGetProperty("accepted", out var taken)) return;
                    try { TakeOut(taken.EnumerateArray().Select(one => one.GetInt32()).ToHashSet()); }
                    catch (Exception ex) { GiveUp(ex); }
                });
            });
        }

        /// <summary>The resources the heroes took, out of the queue.</summary>
        private static void TakeOut(HashSet<int> taken)
        {
            var items = _queue?.dpgd;
            if (items == null || taken.Count == 0) return;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                var item = items[i];
                if (!(ElementOf(item) is int element) || !taken.Contains(element)) continue;
                // The queue moved on while the server answered and the master is on it: it is his.
                if (i == 0) { Cancel(new List<int> { element }); continue; }
                _queue.bagq(item);
                items.RemoveAt(i);
            }
            _waiting = items.Count;
        }

        /// <summary>The heroes let go of these resources, or of all of them.</summary>
        private static void Cancel(List<int> elements)
            => Task.Run(() => HeroesMod.AskAsync("heroes/harvest/cancel",
                new Dictionary<string, object> { ["elements"] = elements ?? new List<int>() }));

        /// <summary>eoh.bafz(csn): a resource clicked goes to the queue, which is how the queue is found.</summary>
        public static void Queued(Il2Cpp.eoh __instance)
        {
            if (_queue == null || _queue.Pointer != __instance.Pointer) _queue = __instance;
        }

        /// <summary>
        /// eoh.bagh(iwn): a gesture starting moves the queue on, whoever makes it (<c>frsm</c>). A hero's is not
        /// the master's.
        /// </summary>
        public static bool OnlyTheMasters(Il2Cpp.iwn __0, ref bool __result)
        {
            try
            {
                if (!_on || !_heroes.Contains(__0.frsm)) return true;
                __result = false;
                return false;
            }
            catch { return true; }
        }
    }
}