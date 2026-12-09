using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace JondoOpenWorld
{
    /// <summary>
    /// Each map brings a global post-process volume (its bloom). A neighbour's renderer brings its own copy, and
    /// every global volume is blended each frame for the same picture: only the current map's is kept on.
    /// </summary>
    public partial class OpenWorldMod
    {
        internal static bool _neighbourVolumesOff = true;
        private static int _volumesChecked = -1000;
        public static int VolumesTurnedOff;

        internal static void VolumeTick()
        {
            if (_frame - _volumesChecked < 20) return;
            _volumesChecked = _frame;
            if (!_neighbourVolumesOff || _mode == 0) return;
            foreach (var v in UnityEngine.Object.FindObjectsOfType<Volume>())
            {
                if (!v.enabled || !FromNeighbour(v.transform)) continue;
                v.enabled = false;
                VolumesTurnedOff++;
            }
        }

        private static bool FromNeighbour(Transform t)
        {
            for (var up = t; up != null; up = up.parent)
                if (up.name.StartsWith("OpenWorld Map Renderer", StringComparison.Ordinal)) return true;
            return false;
        }

        internal static void VolumesCommand(string[] a, StringBuilder sb)
        {
            if (a.Length > 1 && a[1] != "detail")
            {
                _neighbourVolumesOff = a[1] != "0";
                if (!_neighbourVolumesOff)
                    foreach (var v in UnityEngine.Object.FindObjectsOfType<Volume>(true))
                        if (FromNeighbour(v.transform)) v.enabled = true;
                _volumesChecked = -1000;
            }
            sb.AppendLine($"neighbour volumes off {_neighbourVolumesOff}, turned off so far {VolumesTurnedOff}");
            foreach (var v in UnityEngine.Object.FindObjectsOfType<Volume>(true))
            {
                string path = v.gameObject.name;
                for (var up = v.transform.parent; up != null; up = up.parent) path = up.name + "/" + path;
                bool own = v.HasInstantiatedProfile();
                var p = own ? v.profile : v.sharedProfile;
                sb.AppendLine($"{path}: enabled {v.enabled} global {v.isGlobal} priority {v.priority} weight {v.weight:0.00} profile {(p != null ? p.name + " " + p.Pointer.ToString("X") : "none")} own {own} components {(p != null ? p.components.Count : -1)}");
                if (p == null || a.Length < 2 || a[1] != "detail") continue;
                foreach (var c in p.components)
                {
                    if (c == null) continue;
                    var vals = new List<string>();
                    var pars = c.parameters;
                    for (int k = 0; k < pars.Count; k++)
                    {
                        var par = pars[k];
                        if (par != null && par.overrideState) vals.Add(par.ToString());
                    }
                    sb.AppendLine($"    {c.GetIl2CppType().Name} active {c.active}: {string.Join("; ", vals)}");
                }
            }
        }
    }
}
