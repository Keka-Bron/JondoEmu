using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using MelonLoader;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace JondoOpenWorld
{
    /// <summary>
    /// Asset bundles kept for a while after the game lets them go. The game loads an actor's look by waiting for
    /// its Addressables operations on the main thread; an actor that leaves (a neighbour out of view, every actor
    /// at a map change) releases them, the bundle is unloaded, and the next actor with that look reads it from the
    /// disk again while the frame waits: a third of a second at times. Every bundle operation gets one more
    /// reference, held for the most recent ones (a bounded list); the oldest is let go when the list
    /// is full, as the game would have done. Off with the mod's open world (mode 0).
    /// Also: the game's error reporter takes a screenshot (read back and encoded) for every logged exception, a
    /// frame stall of its own; with the open world on it is closed for the session.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _keepBundles = true;
        internal static int _keptMost = 600;
        private static readonly LinkedList<(string Key, IAsyncOperation Op)> KeptOps = new LinkedList<(string, IAsyncOperation)>();
        private static readonly Dictionary<string, LinkedListNode<(string Key, IAsyncOperation Op)>> KeptByKey =
            new Dictionary<string, LinkedListNode<(string, IAsyncOperation)>>();
        public static int BundlePatches, BundlesKept, BundlesLetGo, BundleKeepErrors;
        private static bool _bundlePatched;

        private static void PatchBundles()
        {
            if (_bundlePatched) return;
            _bundlePatched = true;
            var post = new HarmonyMethod(typeof(OpenWorldMod).GetMethod(nameof(OnProvide), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static));
            _harmony ??= new HarmonyLib.Harmony("jondo.openworld");
            // The bundled asset provider cannot be patched (Harmony's trampoline fails to compile for it); a kept bundle
            // already spares the read from the disk, the asset itself loads from memory.
            foreach (var provider in new[] { typeof(AssetBundleProvider) })
            {
                try { _harmony.Patch(AccessTools.Method(provider, "Provide"), postfix: post); BundlePatches++; }
                catch (Exception ex) { MelonLogger.Warning($"[OpenWorld] bundle keeping on {provider.Name}: {ex.Message}"); }
            }
        }

        private static void OnProvide(ProvideHandle providerInterface)
        {
            if (!_keepBundles || _mode == 0) return;
            try
            {
                var op = providerInterface.InternalOp?.TryCast<IAsyncOperation>();
                if (op == null) return;
                string key = providerInterface.Location?.InternalId + "|" + providerInterface.Type?.FullName;
                if (KeptByKey.TryGetValue(key, out var old))
                {
                    // A new operation for something already kept: the kept one is let go for it.
                    KeptOps.Remove(old); KeptByKey.Remove(key);
                    LetGo(old.Value.Op);
                }
                op.IncrementReferenceCount();
                KeptByKey[key] = KeptOps.AddLast((key, op));
                BundlesKept++;
                while (KeptOps.Count > _keptMost)
                {
                    var first = KeptOps.First;
                    KeptOps.RemoveFirst(); KeptByKey.Remove(first.Value.Key);
                    LetGo(first.Value.Op);
                }
            }
            catch (Exception ex) { if (BundleKeepErrors++ < 3) MelonLogger.Warning("[OpenWorld] keep bundle: " + ex.Message); }
        }

        /// <summary>A kept operation the game still uses is touched when asked again: it moves to the end.</summary>
        private static void LetGo(IAsyncOperation op)
        {
            try { op.DecrementReferenceCount(); BundlesLetGo++; }
            catch (Exception ex) { if (BundleKeepErrors++ < 3) MelonLogger.Warning("[OpenWorld] let bundle go: " + ex.Message); }
        }

        private static void LetAllBundlesGo()
        {
            foreach (var (_, op) in KeptOps) LetGo(op);
            KeptOps.Clear(); KeptByKey.Clear();
        }

        private static bool _sentryClosed;
        private static void QuietErrorReporter()
        {
            if (_sentryClosed) return;
            _sentryClosed = true;
            try { Il2CppSentry.SentrySdk.Close(); }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] error reporter: " + ex.Message); }
        }

        /// <summary>Console "bundles [0|1] [most]".</summary>
        internal static void BundlesCommand(string[] a, StringBuilder sb)
        {
            if (a.Length > 1) { _keepBundles = a[1] == "1"; if (!_keepBundles) LetAllBundlesGo(); }
            if (a.Length > 2) _keptMost = int.Parse(a[2]);
            sb.AppendLine($"keep bundles {_keepBundles} ({BundlePatches} provider patched): {KeptOps.Count} held of {_keptMost}, {BundlesKept} kept, {BundlesLetGo} let go, {BundleKeepErrors} errors; error reporter closed {_sentryClosed}");
        }
    }
}
