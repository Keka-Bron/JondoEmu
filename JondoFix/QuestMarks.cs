using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>
    /// The mark of a quest over the head of somebody else. The client loads an NPC's mark apart and, when his
    /// figure is not drawn yet, waits for it before putting the mark over him. It never looks again at whether
    /// it still has to: an NPC that leaves in the meantime gives his place back, whoever comes next takes it
    /// -- the player himself on the next map -- and the mark lands on him and stays. Somebody with no figure
    /// at all, as the voice of the tutorial's first room, is waited for until the map changes, so there it
    /// happened nearly every time.
    /// </summary>
    /// <remarks>
    /// Seen in 3.8.2.5, which hands a figure out again under another id. 3.6.10.11 makes a new one for each actor and it
    /// was not seen there in seven tries; it waits the same way, so it has the same check.
    ///
    /// Each wait is noted the first time it asks, with who it is for and the map. Once either is another it
    /// is told to go on, for it to end, and what it was about to put on is thrown away: the client goes
    /// from the answer to putting the mark in the same breath.
    /// </remarks>
    internal static class QuestMarks
    {
        private readonly struct Asked
        {
            public Asked(long actor, int visit) { Actor = actor; Visit = visit; }
            public readonly long Actor;
            public readonly int Visit;
        }

        private static readonly Dictionary<IntPtr, Asked> Waits = new Dictionary<IntPtr, Asked>();
        private static long _map;
        private static int _visit;
        private static int _refusedOn = -1;
        private static int _warnings;

        internal static void Install()
        {
            try
            {
                var harmony = new HarmonyLib.Harmony("com.jondo.fix.questmarks");
                var asks = new HarmonyMethod(typeof(QuestMarks), nameof(AfterAsking));
                foreach (string name in ClientNames.QuestMarkAsks)
                    harmony.Patch(AccessTools.DeclaredMethod(typeof(QuestMarkWait), name, Type.EmptyTypes) ?? throw new MissingMethodException(name), postfix: asks);
                harmony.Patch(ClientNames.PutsMarkOn(), prefix: new HarmonyMethod(typeof(QuestMarks), nameof(BeforePutting)));
                MelonLogger.Msg("[JondoFix] Quest marks stay with whom they are for.");
            }
            catch (Exception e) { MelonLogger.Warning("[JondoFix] Quest marks left as they are: " + e.Message); }
        }

        /// <summary>The map the client has been told it is on.</summary>
        internal static void OnMap(long map)
        {
            if (map == _map) return;
            _map = map;
            _visit++;
        }

        /// <summary>Whether what was asked for one actor on one map is for somebody else by now.</summary>
        internal static bool IsPast(long asked, int askedOn, long now, int on) => asked != now || askedOn != on;

        private static void AfterAsking(QuestMarkWait __instance, ref bool __result)
        {
            try
            {
                IntPtr wait = __instance.Pointer;
                long actor = __instance.ActorId();
                if (!Waits.TryGetValue(wait, out Asked asked)) Waits[wait] = asked = new Asked(actor, _visit);
                if (IsPast(asked.Actor, asked.Visit, actor, _visit))
                {
                    __result = true;
                    _refusedOn = Time.frameCount;
                }
                if (__result) Waits.Remove(wait);
            }
            catch (Exception e) { Warn(e); }
        }

        private static bool BeforePutting(Il2CppObjectBase __1)
        {
            if (_refusedOn < 0) return true;
            bool refused = _refusedOn == Time.frameCount;
            _refusedOn = -1;
            if (!refused) return true;
            try { UnityEngine.Object.Destroy(ClientNames.ObjectOfMark(__1)); }
            catch (Exception e) { Warn(e); }
            return false;
        }

        private static void Warn(Exception exception)
        {
            if (_warnings++ < 3) MelonLogger.Warning("[JondoFix] Quest marks: " + exception.Message);
        }
    }
}
