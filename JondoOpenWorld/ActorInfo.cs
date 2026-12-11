using System;
using System.Collections.Generic;
using System.Reflection;
using MelonLoader;

namespace JondoOpenWorld
{
    /// <summary>
    /// What the pointer shows over an actor (a monster group's levels and loot, an NPC's or a player's name) is
    /// built from two registries the client fills when the server describes a map's actors: each actor's
    /// information (eif, by id) and the monster groups' composition (eik). The tooltip's handler (fnl.bhby) reads
    /// both and throws when the hovered actor has none; the message bus swallows the throw, so the actor lights up
    /// under the pointer and nothing is shown.
    /// LoadMap empties both registries (eif.Reset, eik.Reset), as it clears the entities. A neighbour's load ran
    /// them too: with the open world on, every actor on the screen, the current map's included, lost its
    /// information as soon as a neighbour was loaded. Now:
    /// - a neighbour's load does not reset them (as it does not reset the other services, PatchResets);
    /// - the current map's load, while it holds entries of the neighbours' aliases, removes every other actor's
    ///   one by one with the client's own removal and leaves the aliases' (KeepAliases.cs keeps those actors
    ///   across a walked map change and the server does not describe them again). An alias loses its entries when
    ///   the client removes it (ekf.yyx does it), and a clear that destroys every alias drops them all.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _keepActorInfo = true;
        private static bool _infoPatched;
        private static int _aliasesClearedFrame = -1;
        private static Il2Cpp.eif _actorInfos;
        private static Il2Cpp.eik _groupInfos;
        public static int InfoResetsSkipped, InfoResetsPartial, InfoEntriesKept, InfoEntriesDropped;

        internal static void PatchActorInfo()
        {
            if (_infoPatched || _harmony == null) return;
            _infoPatched = true;
            foreach (var (t, prefix) in new[] { (typeof(Il2Cpp.eif), nameof(KeepActorInfo)), (typeof(Il2Cpp.eik), nameof(KeepGroupInfo)) })
                try
                {
                    var m = t.GetMethod("Reset", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
                    _harmony.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(OpenWorldMod).GetMethod(prefix)));
                    Patched.Add("info:" + t.Name);
                }
                catch (Exception ex) { MelonLogger.Warning($"[OpenWorld] patch {t.Name}.Reset: {ex.Message}"); }
        }

        /// <summary>0: the client's own reset runs; 1: a neighbour's is skipped; 2: the current map's, aliases kept.</summary>
        private static int InfoResetKind()
        {
            if (!_keepActorInfo || _mode == 0) return 0;
            if (_stepsHooked ? _stepExtra != IntPtr.Zero : _suppress) return 1;
            return _keepAliases && _liveActors && _aliasesClearedFrame != _frame ? 2 : 0;
        }

        public static bool KeepActorInfo(Il2Cpp.eif __instance)
        {
            _actorInfos = __instance;
            int kind = InfoResetKind();
            if (kind == 0) return true;
            if (kind == 1) { InfoResetsSkipped++; return false; }
            try
            {
                var ids = new List<long>();
                int kept = 0;
                foreach (var kv in __instance.dnlr) { if (kv.Key > -AliasBase) ids.Add(kv.Key); else kept++; }
                if (kept == 0) return true;
                foreach (long id in ids) __instance.ygb(id);
                InfoResetsPartial++; InfoEntriesKept += kept;
                return false;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning("[OpenWorld] actors' information kept failed, reset as usual: " + ex.Message);
                return true;
            }
        }

        public static bool KeepGroupInfo(Il2Cpp.eik __instance)
        {
            _groupInfos = __instance;
            int kind = InfoResetKind();
            if (kind == 0) return true;
            if (kind == 1) { InfoResetsSkipped++; return false; }
            try
            {
                var ids = new HashSet<long>();
                if (GroupIds(__instance, ids, alias: false) == 0) return true;
                foreach (long id in ids) __instance.yjj(id);
                return false;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning("[OpenWorld] monster groups' information kept failed, reset as usual: " + ex.Message);
                return true;
            }
        }

        /// <summary>The ids the groups' registries hold, of aliases or of the others; returns how many of the other kind there are.</summary>
        private static int GroupIds(Il2Cpp.eik groups, HashSet<long> ids, bool alias)
        {
            int others = 0;
            void Take(long id) { if ((id <= -AliasBase) == alias) ids.Add(id); else others++; }
            var a = groups.dnmm; if (a?.dnnl != null) foreach (var kv in a.dnnl) Take(kv.Key);
            var b = groups.dnmn; if (b?.dnnl != null) foreach (var kv in b.dnnl) Take(kv.Key);
            var c = groups.dnmo; if (c?.dnnl != null) foreach (var kv in c.dnnl) Take(kv.Key);
            var d = groups.dnmp; if (d?.dnnl != null) foreach (var kv in d.dnnl) Take(kv.Key);
            var e = groups.dnmq; if (e?.dnnl != null) foreach (var kv in e.dnnl) Take(kv.Key);
            return others;
        }

        /// <summary>The client is destroying every entity, the aliases too (a teleport, a fight): their entries go with them.</summary>
        private static void DropAliasInfo()
        {
            _aliasesClearedFrame = _frame;
            try
            {
                if (_actorInfos != null)
                {
                    var ids = new List<long>();
                    foreach (var kv in _actorInfos.dnlr) if (kv.Key <= -AliasBase) ids.Add(kv.Key);
                    foreach (long id in ids) _actorInfos.ygb(id);
                    InfoEntriesDropped += ids.Count;
                }
                if (_groupInfos != null)
                {
                    var ids = new HashSet<long>();
                    GroupIds(_groupInfos, ids, alias: true);
                    foreach (long id in ids) _groupInfos.yjj(id);
                }
            }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] drop of the aliases' information: " + ex.Message); }
        }

        internal static string ActorInfoStats()
            => $"actors' information {(_keepActorInfo ? "kept" : "left to the client")}: resets of neighbours' loads skipped {InfoResetsSkipped}, " +
               $"of the current map's that kept the neighbours' actors {InfoResetsPartial} ({InfoEntriesKept} entries), entries dropped with their actors {InfoEntriesDropped}";
    }
}
