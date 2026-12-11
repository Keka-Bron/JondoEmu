using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;

namespace JondoOpenWorld
{
    /// <summary>
    /// At each map change the client's LoadMap clears its role-play entity service (ekf.yyv): every entity is
    /// destroyed and the registry emptied, the neighbours' aliases too. The mod then asked the server for every
    /// neighbour again, and the game built a few hundred actors over the next second (frames of 80-140 ms) and
    /// made the garbage of all of them (a 140 ms collection at the next stop). When the map being loaded is a
    /// drawn neighbour (a walk across an edge), the clear keeps the aliases: only the real actors go. After the
    /// load the aliases of the map just entered are removed (its actors come under their own ids), the old map's
    /// actors are asked for as a neighbour's, and the server keeps the rest of the view (OpenWorldView.Arrived).
    /// A teleport or a fight clears everything, as the client does.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _keepAliases = true;
        private static long _keptFor;
        private static int _aliasTrialFrame;                    // the map whose load kept the aliases
        private static Il2Cpp.ekf _rpService;
        public static int AliasTrialsDropped;
        public static int AliasesKept, AliasClearsKept, AliasesDroppedOnEntry;

        /// <summary>Called from the reset prefix (SkipResetOfExtra) for the current map's clear of an entity service.</summary>
        private static bool KeepAliasesOnClear(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase service)
        {
            if (!_keepAliases || _mode == 0 || !_liveActors) return true;
            try
            {
                string cls = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(
                    Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(service.Pointer)));
                if (cls != "RoleplayEntitiesService") return true;
                var __instance = service.TryCast<Il2Cpp.ekf>();
                if (__instance == null) return true;
                var main = Main();
                if (main == null) return true;
                // LoadMap clears the service twice in one frame: first while the old map is still the target, then
                // for the map being loaded. The first keeps the aliases on trial; the second keeps them only for a
                // drawn neighbour (a walk across an edge). A clear that no second one follows (a fight, the same map
                // again) drops them the next frame (AliasTrialTick), as the client would have.
                bool neighbour = _mainTarget != 0 && _mainTarget != main.dfkf && ByMap.ContainsKey(_mainTarget) && Viewed.Count > 0;
                if (!neighbour)
                {
                    if (_aliasTrialFrame == _frame) { _aliasTrialFrame = 0; DropAliasInfo(); return true; }
                    _aliasTrialFrame = _frame;
                }
                else { _aliasTrialFrame = 0; _keptFor = _mainTarget; }
                var reg = __instance.dobi;
                var all = new List<Il2CppCore.Rendering.Entity.Entity>();
                foreach (var e in reg.dggf) if (e != null) all.Add(e);
                int mode = __instance.dobl, kept = 0;
                __instance.dobj = true;
                foreach (var e in all)
                {
                    if (e.dgdl <= -AliasBase) { kept++; continue; }
                    reg.Remove(e);
                    e.qtc(mode);
                }
                __instance.dobj = false;
                _rpService = __instance;
                if (neighbour) { AliasesKept += kept; AliasClearsKept++; }
                return false;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning("[OpenWorld] keep aliases failed, cleared as usual: " + ex.Message);
                DropAliasInfo();
                return true;
            }
        }

        /// <summary>A clear kept the aliases on trial and no load of a neighbour followed: they go now.</summary>
        private static void AliasTrialTick()
        {
            if (_aliasTrialFrame == 0 || _frame <= _aliasTrialFrame) return;
            _aliasTrialFrame = 0;
            DropAliasesOf(-1);
            AliasTrialsDropped++;
        }

        /// <summary>The aliases of a map (all of them for -1) go, through the client's own single removal.</summary>
        private static void DropAliasesOf(long mapId)
        {
            var service = _rpService ?? Main()?.dfjr?.TryCast<Il2Cpp.ekf>();
            if (service == null || _entitiesRoot == null) return;
            try
            {
                // Not every actor stands in the service's list (dobi): the entities' objects name them all.
                var ids = new List<long>();
                for (int i = 0; i < _entitiesRoot.childCount; i++)
                {
                    string name = _entitiesRoot.GetChild(i).name;
                    long map = AliasMapOf(name);
                    if (map == 0 || (mapId >= 0 && map != mapId)) continue;
                    int dash = name.LastIndexOf('-');
                    if (dash >= 0 && long.TryParse(name.Substring(dash), out long id) && id <= -AliasBase) ids.Add(id);
                }
                _lingerDropping = true;
                try { foreach (long id in ids) service.yyx(id); } finally { _lingerDropping = false; }
                AliasesDroppedOnEntry += ids.Count;
            }
            catch (Exception ex) { MelonLogger.Warning("[OpenWorld] drop aliases of " + mapId + ": " + ex.Message); }
        }

    }
}
