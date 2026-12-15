using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine.UIElements;
using AnimDefinition = Il2CppAnkama.Animations.AnimatedObjectDefinition;
using BreedEnum = Il2CppCore.Enums.BreedEnum;
using EntityAnimation = Il2CppCore.Rendering.Entity.Animations.EntityAnimation;
using EntityAnimator = Il2CppCore.Rendering.Entity.Animations.EntityAnimator;
using EntityDisplayer = Il2CppCore.UILogic.EntityDisplay.EntityDisplayer;
using EntityLook = Il2CppCore.Rendering.Look.EntityLook;
using GameEntity = Il2CppCore.Rendering.Entity.Entity;
using NpcDialogUi = Il2CppCore.UILogic.NpcDialog.NpcDialog;
using PlaybackValue = Il2CppCore.Rendering.Entity.Animations.EntityAnimationPlaybackModeValue;

[assembly: MelonInfo(typeof(NpcPortraits.NpcPortraitsMod), "NpcPortraits", "1.0.0", "Jondo")]
[assembly: MelonGame("Ankama", "Dofus")]

namespace NpcPortraits
{
    /// <summary>
    /// A big NPC portrait over the NPC dialogue bubble, as the Flash client had: a bust above the
    /// left part of the box, its bottom tucked under the box's top edge.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The dialogue is the client's NpcDialog (Assets/UI/RolePlay/npcDialog.uxml): a bubble
    /// (npcDialogBubble) set beside the NPC on the map, its box ctr_dialog with the name banner
    /// (lbl_npcName) and the text (lbl_text), the replies under it. The mod follows it with Harmony
    /// postfixes: Open starts a dialogue, DisplayBubbleOnNpc shows each NPC message (it has just
    /// stored the NPC's map entity in m_lockedEntity), OnClose/Unload/OnDisable end it.
    /// </para>
    /// <para>
    /// The picture, in this order: a file of the player's own, UserData/JondoNpcPortraits/&lt;npcId&gt;.png
    /// (and &lt;npcId&gt;_2.png, _3... to vary); else the NPC's own look drawn live by the client's
    /// EntityDisplayer -- the inventory's and the character selection's renderer -- with the
    /// services of the NPC's own map entity, cropped to its upper part as a bust. Nothing at all
    /// when neither can be had: the dialogue stays as the client draws it.
    /// </para>
    /// <para>
    /// Each new NPC message gives the bust another pose, never the same twice in a row: its rest,
    /// held emote poses (arms crossed, pointing the way, hands behind the back...), short gestures
    /// (waving, drawing attention...), and for creature-shaped NPCs their artwork pose and their
    /// own idle gestures. A pose is used only when the look has it (the bone's animation
    /// definition is asked through the client's look service, as the client does before playing).
    /// </para>
    /// </remarks>
    public class NpcPortraitsMod : MelonMod
    {
        // ─── Settings (UserData/MelonPreferences.cfg, [JondoNpcPortraits]) ─────────────────────

        private static MelonPreferences_Entry<bool> _enabled, _lockScale, _inFront, _verbose;
        private static MelonPreferences_Entry<float> _width, _height, _overlap, _left, _bustHumanoid, _bustCreature;
        private static MelonPreferences_Entry<string> _humanoidPoses, _creaturePoses;

        private const string DefaultHumanoidPoses =
            "rest, AnimEmoteCross_Statique, AnimEmotePoint_Statique, AnimEmoteBehind_Statique, " +
            "AnimEmoteHips_Statique, AnimEmoteMap_Statique, AnimEmoteRead_Statique, AnimEmoteBye:1.4, " +
            "AnimEmoteHello:1.4, AnimEmoteAttention:1.6, AnimEmoteHandrub:1.4, AnimEmoteForehead:1.4";

        private const string DefaultCreaturePoses =
            "rest, AnimArtwork, fun, AnimNeutreA01:2, AnimJoyeuxA01:2, AnimNeutreB01:2.5";

        /// <summary>The way the bust faces: 1, down and to the right, toward the text.</summary>
        private const int Facing = 1;

        /// <summary>The biggest side the bust's square may be given (its picture is that big).</summary>
        private const float MaxSide = 1024f;

        /// <summary>Below this, a size the client works out is not the character's yet.</summary>
        private const float MinSize = 1e-4f;

        /// <summary>The bust's own entity id: its own, never a map entity's.</summary>
        private const long PortraitIdBase = -9_000_000_000L;

        private static string PortraitDir =>
            Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "JondoNpcPortraits");

        private static readonly Random _random = new Random();

        // ─── The open dialogue's portrait ─────────────────────────────────────────────────────

        private sealed class Pose
        {
            public string Name;
            /// <summary>0: held, looping; else played once and back to rest after so many seconds.</summary>
            public float Seconds;
        }

        private enum Placement { None, Above, Left, Right }

        private sealed class Portrait
        {
            public IntPtr Dialog;
            public int NpcId;
            public long EntityId;
            public VisualElement Box, Frame, Picture;
            public bool Attached;
            public Placement Place;
            public VisualElement Host;
            public int Frames;

            // Files of the player's own.
            public List<string> Files;
            public string LastFile;

            // The live bust.
            public EntityDisplayer Displayer;
            public Il2Cpp.fes Looks;
            public uint Bone;
            public BreedEnum Breed;
            public bool Humanoid;
            public string Rest;
            public List<Pose> Poses;
            public string LastPose;
            public Pose Pending;
            public float RevertAt;

            // The bust's framing: the displayer's square side, measured once on the rest pose.
            public float Side, Fraction;
            public int FitTries, ShowAt;
            public bool Fitted, Resizing, Shown;
            public bool HasSize;
            public float Size;
            public UnityEngine.Vector3 Center;

            // For the log (Verbose): the displaying service, its ticks of the bust and the bust's renders.
            public Il2Cpp.fep Service;
            public int Ticks, Renders, Watched, Sizes;
        }

        private static Portrait _current;

        /// <summary>Whether a bone has an animation (facing the bust's way), by "bone|animation".</summary>
        private static readonly Dictionary<string, bool> _hasAnimation = new Dictionary<string, bool>();
        private static readonly Dictionary<string, UnityEngine.Texture2D> _textures = new Dictionary<string, UnityEngine.Texture2D>();
        private static readonly HashSet<string> _told = new HashSet<string>();

        public override void OnInitializeMelon()
        {
            var category = MelonPreferences.CreateCategory("JondoNpcPortraits");
            _enabled = category.CreateEntry("Enabled", true, "Show a portrait over the NPC dialogues");
            _width = category.CreateEntry("Width", 210f, "Portrait width, in the dialogue's pixels");
            _height = category.CreateEntry("Height", 210f, "Portrait height, in the dialogue's pixels");
            _overlap = category.CreateEntry("Overlap", 30f, "How far the portrait goes under the box's top edge");
            _left = category.CreateEntry("LeftOffset", 12f, "Distance from the box's left edge");
            _bustHumanoid = category.CreateEntry("BustFraction", 0.68f, "Share of a humanoid's height shown (0.68: head and torso, as big as their heads are)");
            _bustCreature = category.CreateEntry("CreatureBustFraction", 0.75f, "Share of a creature-shaped NPC's height shown");
            _lockScale = category.CreateEntry("LockScale", true, "Keep the rest pose's scale and centre for every pose");
            _inFront = category.CreateEntry("InFront", false, "Draw the portrait over the box instead of tucked behind its edge");
            _humanoidPoses = category.CreateEntry("HumanoidPoses", DefaultHumanoidPoses,
                "Poses for humanoid looks: rest, an animation (held), or animation:seconds (played once)");
            _creaturePoses = category.CreateEntry("CreaturePoses", DefaultCreaturePoses,
                "Poses for other looks; 'fun' adds the NPC's own idle gestures");
            _verbose = category.CreateEntry("Verbose", false, "Log every portrait and pose");
            var harnessPorts = category.CreateEntry("HarnessInputPorts", "",
                "Test harness only: clients started with JONDO_INPUT_PORT run the mod only if their port is listed here (comma-separated)");

            if (!_enabled.Value)
            {
                LoggerInstance.Msg("[NpcPortraits] Off (Enabled = false in MelonPreferences.cfg).");
                return;
            }
            // Harness clients share one client folder; a portrait over their dialogues would change what
            // the automated players see, so only the listed ones get it.
            string inputPort = System.Environment.GetEnvironmentVariable("JONDO_INPUT_PORT");
            if (!string.IsNullOrEmpty(inputPort)
                && Array.IndexOf((harnessPorts.Value ?? "").Replace(" ", "").Split(','), inputPort) < 0)
            {
                LoggerInstance.Msg($"[NpcPortraits] Off on harness input port {inputPort} (not in HarnessInputPorts).");
                return;
            }
            Patch("Open", nameof(OpenPostfix));
            Patch("DisplayBubbleOnNpc", nameof(MessagePostfix));
            Patch("OnClose", nameof(ClosedPostfix));
            Patch("Unload", nameof(ClosedPostfix));
            Patch("OnDisable", nameof(ClosedPostfix));
            if (_lockScale.Value) try
            {
                var size = AccessTools.Method(typeof(EntityDisplayer), "GetSizeFromAnimationData");
                if (size != null && SizeOffset() > 0)
                    HarmonyInstance.Patch(size, postfix: new HarmonyMethod(typeof(NpcPortraitsMod), nameof(SizePostfix)));
            }
            catch (Exception ex) { LoggerInstance.Warning($"[NpcPortraits] The scale lock is off: {ex.Message}"); }
            if (_verbose.Value) try
            {
                // For the log: whether the displaying service ticks the bust (Update) and it draws itself (Render).
                HarmonyInstance.Patch(AccessTools.Method(typeof(EntityDisplayer), "Update"),
                                      postfix: new HarmonyMethod(typeof(NpcPortraitsMod), nameof(TickPostfix)));
                HarmonyInstance.Patch(AccessTools.Method(typeof(EntityDisplayer), "Render"),
                                      postfix: new HarmonyMethod(typeof(NpcPortraitsMod), nameof(RenderPostfix)));
            }
            catch (Exception ex) { LoggerInstance.Warning($"[NpcPortraits] The bust's ticks cannot be followed: {ex.Message}"); }
            LoggerInstance.Msg($"[NpcPortraits] Ready; portraits of your own in {PortraitDir}.");
        }

        private void Patch(string method, string postfix)
        {
            try
            {
                var target = AccessTools.Method(typeof(NpcDialogUi), method);
                if (target == null) { LoggerInstance.Warning($"[NpcPortraits] NpcDialog.{method} not found."); return; }
                HarmonyInstance.Patch(target, postfix: new HarmonyMethod(typeof(NpcPortraitsMod), postfix));
            }
            catch (Exception ex)
            {
                LoggerInstance.Warning($"[NpcPortraits] NpcDialog.{method} could not be followed: {ex.Message}");
            }
        }

        // ─── The dialogue's hooks ──────────────────────────────────────────────────────────────

        private static void OpenPostfix(NpcDialogUi __instance, short npcId, long entityId)
        {
            try
            {
                if (!_enabled.Value || __instance == null) return;
                // A new dialogue: the last one's portrait goes, this one starts afresh.
                Dispose();
                _current = new Portrait { Dialog = __instance.Pointer, NpcId = npcId, EntityId = entityId };
            }
            catch (Exception ex) { Once("open", $"A dialogue's opening: {ex.Message}"); }
        }

        private static void MessagePostfix(NpcDialogUi __instance, long npcId)
        {
            try
            {
                if (!_enabled.Value || __instance == null) return;
                var p = _current;
                if (p == null || p.Dialog != __instance.Pointer)
                {
                    Dispose();
                    p = _current = new Portrait { Dialog = __instance.Pointer };
                }
                if (p.NpcId <= 0)
                {
                    try { p.NpcId = __instance.m_npc?.id ?? 0; } catch { }
                }
                p.EntityId = npcId;
                if (!Attach(p, __instance)) return;

                p.Files ??= Files(p.NpcId);
                if (p.Files.Count > 0)
                {
                    ShowFile(p);
                    return;
                }
                if (p.Displayer == null && !MakeBust(p, __instance)) return;
                NextPose(p);
            }
            catch (Exception ex) { Once("message", $"An NPC message: {ex}"); }
        }

        private static void ClosedPostfix(NpcDialogUi __instance)
        {
            try
            {
                if (_current != null && __instance != null && _current.Dialog == __instance.Pointer) Dispose();
            }
            catch (Exception ex) { Once("close", $"A dialogue's closing: {ex.Message}"); }
        }

        /// <summary>
        /// Every size the client works out for one of its displayers; for the bust's, after the first
        /// (its rest), that first one again, so the poses neither grow nor shrink nor move it.
        /// </summary>
        private static void SizePostfix(EntityDisplayer __instance)
        {
            try
            {
                var p = _current;
                if (p?.Displayer == null || __instance == null || __instance.Pointer != p.Displayer.Pointer || !_lockScale.Value) return;
                var (size, center) = ReadSize(__instance);
                if (_verbose.Value && ++p.Sizes <= 6)
                    MelonLogger.Msg($"[NpcPortraits] Size worked out: {size} at {center}{(p.HasSize ? $", kept {p.Size}" : "")}.");
                if (!p.HasSize)
                {
                    // Before the character is on show the client works out a size of next to nothing
                    // (then starts again from zero): only a real one is kept.
                    if (!(size >= MinSize) || float.IsInfinity(size)) return;
                    p.Size = size;
                    p.Center = center;
                    p.HasSize = true;
                    return;
                }
                WriteSize(__instance, p.Size, p.Center);
            }
            catch (Exception ex) { Once("size", $"The scale lock: {ex.Message}"); }
        }

        // EntityDisplayer.m_sizeAndCenter, a (float size, Vector3 centre) tuple, read and written in
        // place: the interop's boxed copy of that generic struct does not read it right.
        private static int _sizeOffset = -1;

        private static int SizeOffset()
        {
            if (_sizeOffset >= 0) return _sizeOffset;
            _sizeOffset = 0;
            try
            {
                var field = IL2CPP.GetIl2CppField(Il2CppClassPointerStore<EntityDisplayer>.NativeClassPtr, "m_sizeAndCenter");
                if (field != IntPtr.Zero) _sizeOffset = (int)IL2CPP.il2cpp_field_get_offset(field);
            }
            catch (Exception ex) { Once("size-field", $"EntityDisplayer.m_sizeAndCenter not found, the scale lock is off: {ex.Message}"); }
            return _sizeOffset;
        }

        private static (float Size, UnityEngine.Vector3 Center) ReadSize(EntityDisplayer displayer)
        {
            IntPtr at = displayer.Pointer + SizeOffset();
            float F(int i) => BitConverter.Int32BitsToSingle(System.Runtime.InteropServices.Marshal.ReadInt32(at, 4 * i));
            return (F(0), new UnityEngine.Vector3(F(1), F(2), F(3)));
        }

        private static void WriteSize(EntityDisplayer displayer, float size, UnityEngine.Vector3 center)
        {
            IntPtr at = displayer.Pointer + SizeOffset();
            void F(int i, float v) => System.Runtime.InteropServices.Marshal.WriteInt32(at, 4 * i, BitConverter.SingleToInt32Bits(v));
            F(0, size); F(1, center.x); F(2, center.y); F(3, center.z);
        }

        private static void TickPostfix(EntityDisplayer __instance)
        {
            var p = _current;
            if (p?.Displayer == null || __instance == null || __instance.Pointer != p.Displayer.Pointer) return;
            p.Ticks++;
        }

        private static void RenderPostfix(EntityDisplayer __instance)
        {
            var p = _current;
            if (p?.Displayer == null || __instance == null || __instance.Pointer != p.Displayer.Pointer) return;
            p.Renders++;
        }

        // ─── Each frame ───────────────────────────────────────────────────────────────────────

        public override void OnUpdate()
        {
            var p = _current;
            if (p?.Frame == null) return;
            try
            {
                if (p.Frame.panel == null)
                {
                    // Taken off with the dialogue.
                    if (p.Attached) Dispose();
                    return;
                }
                p.Attached = true;
                Place(p);
                if (_verbose.Value && ++p.Frames == 90)
                    MelonLogger.Msg($"[NpcPortraits] After 90 frames: box {p.Box?.worldBound} shown {p.Box?.resolvedStyle.display}/{p.Box?.resolvedStyle.visibility}, "
                        + $"host {p.Host?.name} {p.Host?.worldBound}, frame {p.Frame.worldBound} left {p.Frame.resolvedStyle.left} top {p.Frame.resolvedStyle.top}, "
                        + $"displayer {(p.Displayer == null ? "none" : p.Displayer.worldBound.ToString())}, character {(p.Displayer?.character == null ? "none" : "yes")}.");
                if (p.Displayer == null) return;
                if (_verbose.Value && p.Displayer.character != null)
                {
                    ++p.Watched;
                    if (p.Watched == 20 || p.Watched == 120 || p.Watched == 600) Diagnose(p, $"After {p.Watched} frames");
                }
                if (!p.Shown) FitBust(p);
                if (p.Pending != null && p.Displayer.character != null && p.Shown)
                {
                    var pose = p.Pending;
                    p.Pending = null;
                    Play(p, pose);
                }
                if (p.RevertAt > 0f && UnityEngine.Time.unscaledTime >= p.RevertAt)
                {
                    p.RevertAt = 0f;
                    Play(p, new Pose { Name = p.Rest });
                }
            }
            catch (Exception ex) { Once("update", $"The portrait's upkeep: {ex.Message}"); }
        }

        /// <summary>
        /// The bust framed once its rest is drawn: the character's outline read off the client's
        /// picture, then the square made as big as needed for the top part of the character (its
        /// share, BustFraction) to fill the frame's height, and moved so the character's top sits at
        /// the frame's top and its head (a creature: its middle) at the frame's middle. Shown then.
        /// </summary>
        private static void FitBust(Portrait p)
        {
            var displayer = p.Displayer;
            if (displayer.character == null) return;
            ++p.FitTries;
            if (p.Fitted)
            {
                if (!p.Resizing && p.FitTries >= p.ShowAt) Show(p);
                else if (p.FitTries > p.ShowAt + 60) Show(p);
                return;
            }
            if (p.FitTries > 120)
            {
                Once("fit", "The bust's outline could not be read: shown as the client draws it.");
                p.Fitted = true;
                Show(p);
                return;
            }
            if (_lockScale.Value && !p.HasSize) return;
            var picture = displayer.m_renderTexture;
            if (picture == null || p.FitTries < 3) return;
            if (!Outline(picture, p.Humanoid, p.Fraction, out float top, out float height, out float middle)) return;

            float perPixel = p.Side / picture.width;
            float zoom = Math.Clamp(_height.Value / (p.Fraction * height * perPixel), 0.5f, 3f);
            float side = Math.Clamp(p.Side * zoom, _height.Value, MaxSide);
            zoom = side / p.Side;
            float pad = _height.Value * 0.04f;
            var style = displayer.style;
            style.left = new StyleLength(_width.Value / 2f - middle * perPixel * zoom);
            style.top = new StyleLength(pad - top * perPixel * zoom);
            if (Math.Abs(side - p.Side) >= 2f)
            {
                p.Resizing = true;
                style.width = new StyleLength(side);
                style.height = new StyleLength(side);
                p.Side = side;
            }
            p.Fitted = true;
            p.ShowAt = p.FitTries + 4;
            if (_verbose.Value)
                MelonLogger.Msg($"[NpcPortraits] NPC {p.NpcId}: outline top {top}, height {height}, middle {middle} of {picture.width}; zoom {zoom:0.00}, side {side:0}.");
        }

        private static void Show(Portrait p)
        {
            p.Shown = true;
            p.Displayer.style.opacity = new StyleFloat(1f);
        }

        /// <summary>
        /// The drawn part of a picture (its pixels not see-through): its top row and height, from the
        /// top, and the middle of its head (the top fifth of a humanoid) or of its shown part.
        /// </summary>
        private static bool Outline(UnityEngine.RenderTexture picture, bool humanoid, float fraction,
                                    out float top, out float height, out float middle)
        {
            top = height = middle = 0f;
            int w = picture.width, h = picture.height;
            var before = UnityEngine.RenderTexture.active;
            var read = new UnityEngine.Texture2D(w, h, UnityEngine.TextureFormat.RGBA32, false);
            Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Color32> pixels;
            try
            {
                UnityEngine.RenderTexture.active = picture;
                read.ReadPixels(new UnityEngine.Rect(0, 0, w, h), 0, 0);
                read.Apply(false);
                pixels = read.GetPixels32();
            }
            finally
            {
                UnityEngine.RenderTexture.active = before;
                UnityEngine.Object.Destroy(read);
            }
            // Rows counted from the top. The picture read back starts with its top row where the
            // graphics API puts texture coordinates' origin at the top (Direct3D, Metal, Vulkan),
            // with its bottom row elsewhere (OpenGL). Every other pixel is enough.
            bool topFirst = UnityEngine.SystemInfo.graphicsUVStartsAtTop;
            int Row(int fromTop) => topFirst ? fromTop : h - 1 - fromTop;
            const int Step = 2;
            const byte Solid = 24;
            int first = -1, last = -1;
            for (int fromTop = 0; fromTop < h; fromTop += Step)
                for (int x = 0, y = Row(fromTop); x < w; x += Step)
                    if (pixels[y * w + x].a > Solid)
                    {
                        if (first < 0) first = fromTop;
                        last = fromTop;
                        break;
                    }
            if (first < 0 || last - first < 8) return false;
            top = first;
            height = last - first + 1;
            // The head, or the shown part, from side to side.
            int bandEnd = first + (int)(height * (humanoid ? 0.2f : fraction));
            float sum = 0f;
            int count = 0, left = int.MaxValue, right = -1;
            for (int fromTop = first; fromTop <= bandEnd && fromTop < h; fromTop += Step)
            {
                int y = Row(fromTop);
                for (int x = 0; x < w; x += Step)
                    if (pixels[y * w + x].a > Solid)
                    {
                        sum += x;
                        count++;
                        if (x < left) left = x;
                        if (x > right) right = x;
                    }
            }
            if (count == 0) return false;
            middle = humanoid ? sum / count : (left + right) / 2f;
            return true;
        }

        /// <summary>The bust's drawing state, for the log.</summary>
        private static void Diagnose(Portrait p, string when)
        {
            var d = p.Displayer;
            var sb = new System.Text.StringBuilder($"[NpcPortraits] {when}: ticks {p.Ticks}, renders {p.Renders}");
            void Part(string label, Func<string> value)
            {
                try { sb.Append($"; {label} {value()}"); }
                catch (Exception ex) { sb.Append($"; {label} ?({ex.GetType().Name})"); }
            }
            Part("service", () => d.m_entityDisplayerService == null ? "none"
                : d.m_entityDisplayerService.Pointer == p.Service?.Pointer ? "the entity's" : "another");
            Part("kept", () =>
            {
                var kept = p.Service?.bdvz();
                return kept == null ? "?" : $"{kept.Contains(d.Cast<Il2CppCore.UILogic.EntityDisplay.IEntityDisplayer>())} of {kept.Count}";
            });
            Part("paused", () => d.m_isPaused.ToString());
            Part("frozen", () => d.freezeUpdate.ToString());
            Part("lastFrame", () => d.m_lastFrame.ToString());
            Part("lastAnim", () => d.m_lastAnimation ?? "null");
            Part("collector", () => d.m_collectorId.ToString());
            Part("fading", () => d.m_isFading.ToString());
            Part("autosize", () => d.autosize.ToString());
            Part("texture", () =>
            {
                var rt = d.m_renderTexture;
                return rt == null ? "none" : $"{rt.width}x{rt.height} created {rt.IsCreated()}";
            });
            Part("picture", () =>
            {
                var e = d.m_entity;
                if (e == null) return "none";
                var bg = e.style.backgroundImage.value;
                return $"{e.worldBound} under {e.hierarchy.parent?.name} rt {(bg.renderTexture != null)} tex {(bg.texture != null)} "
                       + $"opacity {e.resolvedStyle.opacity} {e.resolvedStyle.display}/{e.resolvedStyle.visibility}";
            });
            Part("pixels", () =>
            {
                var rt = d.m_renderTexture;
                if (rt == null) return "none";
                var before = UnityEngine.RenderTexture.active;
                UnityEngine.RenderTexture.active = rt;
                var read = new UnityEngine.Texture2D(rt.width, rt.height, UnityEngine.TextureFormat.RGBA32, false);
                read.ReadPixels(new UnityEngine.Rect(0, 0, rt.width, rt.height), 0, 0);
                read.Apply();
                UnityEngine.RenderTexture.active = before;
                var all = read.GetPixels32();
                int seen = 0;
                for (int i = 0; i < all.Length; i++) if (all[i].a > 8) seen++;
                UnityEngine.Object.Destroy(read);
                return $"{seen} of {all.Length} drawn";
            });
            Part("size", () => SizeOffset() > 0 ? $"{ReadSize(d).Size} at {ReadSize(d).Center}" : "?");
            Part("resolved", () => $"{d.resolvedStyle.width}x{d.resolvedStyle.height} opacity {d.resolvedStyle.opacity}");
            Part("character", () =>
            {
                var c = d.character;
                return c == null ? "none" : $"display {(c.dgdc != null)} animator {(c.dgdb != null)} provider-same {(c.dgcy?.dlga?.Pointer == p.Service?.Pointer)}";
            });
            Part("other displayers", () => OtherServices(p));
            MelonLogger.Msg(sb.ToString());
        }

        /// <summary>The displaying services of the client's own displayers on screen, against the bust's.</summary>
        private static string OtherServices(Portrait p)
        {
            int same = 0, other = 0;
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            void Walk(VisualElement element, int depth)
            {
                if (element == null || depth > 40) return;
                var displayer = element.TryCast<EntityDisplayer>();
                if (displayer != null && displayer.Pointer != p.Displayer.Pointer && displayer.m_entityDisplayerService != null)
                {
                    if (displayer.m_entityDisplayerService.Pointer == p.Service?.Pointer) same++; else other++;
                }
                var portrait = element.TryCast<Il2CppCore.UILogic.Components.Figma.EntityPortrait>();
                if (portrait?.m_entityDisplayerService != null)
                {
                    if (portrait.m_entityDisplayerService.Pointer == p.Service?.Pointer) same++; else other++;
                }
                int count = element.hierarchy.childCount;
                for (int i = 0; i < count; i++) Walk(element.hierarchy[i], depth + 1);
            }
            for (int i = 0; i < documents.Length; i++) Walk(documents[i]?.TryCast<UIDocument>()?.rootVisualElement, 0);
            return $"same {same}, other {other}";
        }

        // ─── The frame on the dialogue ─────────────────────────────────────────────────────────

        /// <summary>The dialogue's box (ctr_dialog), and the portrait's frame on it.</summary>
        private static bool Attach(Portrait p, NpcDialogUi dialog)
        {
            var box = Box(dialog);
            if (box == null)
            {
                Once("box", "The dialogue's box (ctr_dialog) was not found: no portrait.");
                return false;
            }
            if (p.Frame != null && p.Box != null && p.Box.Pointer == box.Pointer && p.Frame.hierarchy.parent != null) return true;
            p.Frame?.RemoveFromHierarchy();
            p.Box = box;

            // The bubble's own ancestors clip what leaves them, so the frame goes next to the bubble,
            // in the container the bubble moves in, and follows the box from there each frame.
            VisualElement bubble = box;
            while (bubble != null && bubble.name != "npcDialogBubble") bubble = bubble.hierarchy.parent;
            if (bubble == null) bubble = box.hierarchy.parent ?? box;
            var host = bubble.hierarchy.parent ?? bubble;
            p.Host = host;

            var frame = new VisualElement { name = "JondoNpcPortrait" };
            frame.pickingMode = PickingMode.Ignore;
            frame.style.position = Position.Absolute;
            frame.style.width = new StyleLength(_width.Value);
            frame.style.height = new StyleLength(_height.Value);
            frame.style.overflow = Overflow.Hidden;
            if (_verbose.Value) frame.style.backgroundColor = new StyleColor(new UnityEngine.Color(1f, 0f, 0f, 0.35f));
            int at = host == bubble ? 0 : host.IndexOf(bubble);
            if (_inFront.Value || at < 0) host.Add(frame);
            else host.Insert(at, frame);
            p.Frame = frame;
            p.Place = Placement.None;
            Place(p);
            return true;
        }

        private static VisualElement Box(NpcDialogUi dialog)
        {
            // The dialogue's own bindings first.
            try
            {
                var box = dialog.dwpp?.ctr_dialog;
                if (box != null) return box;
            }
            catch { }
            try
            {
                var root = dialog.dwpq;
                var bubble = root == null ? null : UQueryExtensions.Q(root, "npcDialogBubble", (string)null);
                var box = bubble == null ? null : UQueryExtensions.Q(bubble, "ctr_dialog", (string)null);
                if (box != null) return box;
            }
            catch { }
            // Else by name, in whatever document shows a bubble.
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            for (int i = 0; i < documents.Length; i++)
            {
                var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                var bubble = root == null ? null : UQueryExtensions.Q(root, "npcDialogBubble", (string)null);
                if (bubble == null || bubble.panel == null) continue;
                var box = UQueryExtensions.Q(bubble, "ctr_dialog", (string)null);
                if (box != null) return box;
            }
            return null;
        }

        /// <summary>
        /// Above the box's left part when there is room; else beside it, left or right, so the bubble
        /// near the top of the screen does not push the bust out of sight.
        /// </summary>
        private static void Place(Portrait p)
        {
            var box = p.Box;
            if (box?.panel == null) return;
            float w = _width.Value, h = _height.Value, overlap = _overlap.Value, left = _left.Value;
            var bounds = box.worldBound;
            var screen = box.panel.visualTree.worldBound;
            float laid = box.resolvedStyle.width;
            float scale = laid > 1f && !float.IsNaN(laid) ? bounds.width / laid : 1f;
            var want = Placement.Above;
            if (bounds.yMin - (h - overlap) * scale < screen.yMin)
                want = bounds.xMin - (w + 8f) * scale >= screen.xMin ? Placement.Left : Placement.Right;
            p.Place = want;
            // Where the frame's top left corner goes, in screen space, then in the host's own space.
            float x, y;
            switch (want)
            {
                case Placement.Above:
                    x = bounds.xMin + left * scale;
                    y = bounds.yMin - (h - overlap) * scale;
                    break;
                case Placement.Left:
                    x = bounds.xMin - (w + 8f) * scale;
                    y = bounds.yMin;
                    break;
                default:
                    x = bounds.xMax + 8f * scale;
                    y = bounds.yMin;
                    break;
            }
            var host = p.Host ?? p.Frame.hierarchy.parent;
            if (host == null) return;
            var local = host.WorldToLocal(new UnityEngine.Vector2(x, y));
            var s = p.Frame.style;
            s.left = new StyleLength(local.x);
            s.top = new StyleLength(local.y);
            if (_verbose.Value) Once("placed", $"Box {bounds}, scale {scale}, host {host.name} {host.worldBound}, frame at {local}.");
        }

        // ─── Files of the player's own ─────────────────────────────────────────────────────────

        /// <summary>&lt;npcId&gt;.png and &lt;npcId&gt;_&lt;n&gt;.png in UserData/JondoNpcPortraits.</summary>
        private static List<string> Files(int npcId)
        {
            var found = new List<string>();
            if (npcId <= 0) return found;
            try
            {
                if (!Directory.Exists(PortraitDir)) return found;
                string one = Path.Combine(PortraitDir, npcId + ".png");
                if (File.Exists(one)) found.Add(one);
                var more = new Regex("^" + npcId + @"_\d+\.png$", RegexOptions.IgnoreCase);
                found.AddRange(Directory.GetFiles(PortraitDir, npcId + "_*.png")
                    .Where(f => more.IsMatch(Path.GetFileName(f))).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception ex) { Once("files", $"The portrait folder: {ex.Message}"); }
            return found;
        }

        private static void ShowFile(Portrait p)
        {
            var choices = p.Files.Where(f => f != p.LastFile).ToList();
            if (choices.Count == 0) choices = p.Files;
            string file = choices[_random.Next(choices.Count)];
            var texture = Texture(file);
            if (texture == null) return;
            p.LastFile = file;
            if (p.Picture == null)
            {
                var picture = new VisualElement { name = "JondoNpcPortraitFile" };
                picture.pickingMode = PickingMode.Ignore;
                picture.style.position = Position.Absolute;
                picture.style.left = new StyleLength(0f);
                picture.style.top = new StyleLength(0f);
                picture.style.width = new StyleLength(new Length(100f, LengthUnit.Percent));
                picture.style.height = new StyleLength(new Length(100f, LengthUnit.Percent));
                picture.style.backgroundSize = new StyleBackgroundSize(new BackgroundSize(BackgroundSizeType.Contain));
                picture.style.backgroundPositionY = new StyleBackgroundPosition(new BackgroundPosition(BackgroundPositionKeyword.Bottom));
                p.Frame.Add(picture);
                p.Picture = picture;
            }
            p.Picture.style.backgroundImage = new StyleBackground(texture);
            if (_verbose.Value) MelonLogger.Msg($"[NpcPortraits] NPC {p.NpcId}: {Path.GetFileName(file)}.");
        }

        private static UnityEngine.Texture2D Texture(string file)
        {
            if (_textures.TryGetValue(file, out var known) && known != null) return known;
            try
            {
                var texture = new UnityEngine.Texture2D(2, 2);
                if (!UnityEngine.ImageConversion.LoadImage(texture, File.ReadAllBytes(file))) return null;
                texture.hideFlags = UnityEngine.HideFlags.DontUnloadUnusedAsset;
                _textures[file] = texture;
                return texture;
            }
            catch (Exception ex)
            {
                Once("png:" + file, $"{Path.GetFileName(file)} could not be read: {ex.Message}");
                return null;
            }
        }

        // ─── The live bust ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The NPC's look drawn by a displayer of the client's own, with the services of the NPC's
        /// map entity (its provider: the displaying, entities' and looks' services). False when
        /// the NPC has no entity on the map or its look cannot be had.
        /// </summary>
        private static bool MakeBust(Portrait p, NpcDialogUi dialog)
        {
            GameEntity entity = null;
            try { entity = dialog.m_lockedEntity; } catch { }
            if (entity == null)
            {
                try { entity = dialog.GetEntity(p.EntityId); } catch { }
            }
            if (entity == null)
            {
                Once("entity", "An NPC with no entity on the map: no portrait unless a file is given.");
                return false;
            }

            Il2Cpp.feo provider;
            Il2Cpp.fep displayers;
            Il2Cpp.feu entities;
            EntityLook look;
            try
            {
                provider = entity.dgcy;
                displayers = provider?.dlga;
                entities = provider?.dlfk;
                p.Looks = provider?.dlfq;
                look = entity.dgdb?.fhtm;
            }
            catch (Exception ex)
            {
                Once("services", $"The NPC entity's services could not be had: {ex.Message}");
                return false;
            }
            if (displayers == null || entities == null || look == null)
            {
                Once("services-null", $"The NPC entity gave no displaying service, entities' service or look " +
                                      $"({displayers != null}/{entities != null}/{look != null}).");
                return false;
            }
            try { look = look.qqy() ?? look; } catch { }

            p.Bone = BoneOf(look, dialog);
            p.Humanoid = p.Bone == 1;
            try { p.Breed = Il2Cpp.ejt.yua(look); } catch { p.Breed = default; }
            try { p.Rest = Il2Cpp.so.pwt(look, false); } catch { }
            if (string.IsNullOrEmpty(p.Rest)) p.Rest = "AnimStatique";
            p.Poses = Poses(p, dialog);
            if (_verbose.Value && Once("anims-" + p.Bone, null))
            {
                try
                {
                    var all = p.Looks?.LoadDefinitionFromMappedBone(p.Bone, p.Breed, p.Rest, true)?.animations;
                    var names = new List<string>();
                    if (all != null) for (int i = 0; i < all.Length; i++) names.Add(all[i]?.name);
                    MelonLogger.Msg($"[NpcPortraits] Bone {p.Bone}, with its rest's definition: {string.Join(" ", names)}");
                }
                catch (Exception ex) { MelonLogger.Msg($"[NpcPortraits] Bone {p.Bone}'s animations not listed: {ex.Message}"); }
            }

            float fraction = Math.Clamp(p.Humanoid ? _bustHumanoid.Value : _bustCreature.Value, 0.2f, 1f);
            try
            {
                var displayer = new EntityDisplayer();
                displayer.name = "JondoNpcPortraitLook";
                displayer.pickingMode = PickingMode.Ignore;
                // The client draws the character, fitted, into a square picture as big as the
                // displayer's smaller side: a square so big that its top part, as high as the
                // frame, holds the head and torso, centred on the frame, which cuts off the rest.
                float side = _height.Value / fraction;
                p.Side = side;
                p.Fraction = fraction;
                // Hidden until framed (FitBust), so it does not show at first in the wrong place.
                displayer.style.opacity = new StyleFloat(0f);
                displayer.style.position = Position.Absolute;
                displayer.style.left = new StyleLength((_width.Value - side) / 2f);
                displayer.style.top = new StyleLength(0f);
                displayer.style.width = new StyleLength(side);
                displayer.style.height = new StyleLength(side);
                displayer.Init(displayers, entities);
                displayer.autosize = true;
                // Back on screen, it is the displaying service's again (it lets go of a displayer taken off).
                displayer.RegisterCallback<AttachToPanelEvent>(DelegateSupport.ConvertDelegate<EventCallback<AttachToPanelEvent>>(
                    new Action<AttachToPanelEvent>(_ =>
                    {
                        try { displayers.bdvx(displayer.Cast<Il2CppCore.UILogic.EntityDisplay.IEntityDisplayer>()); displayer.SetPause(false); }
                        catch (Exception ex) { Once("attach", $"The bust could not be handed back to the displaying service: {ex}"); }
                    })), TrickleDown.NoTrickleDown);
                // Sized to its box once the box has its size.
                displayer.RegisterCallback<GeometryChangedEvent>(DelegateSupport.ConvertDelegate<EventCallback<GeometryChangedEvent>>(
                    new Action<GeometryChangedEvent>(e =>
                    {
                        if (Math.Abs(e.oldRect.width - e.newRect.width) < 1f && Math.Abs(e.oldRect.height - e.newRect.height) < 1f) return;
                        try
                        {
                            if (p.Resizing)
                            {
                                // The client makes its picture once, as big as the displayer then: let
                                // go of it, for one of the new size on the next drawing.
                                p.Resizing = false;
                                var old = displayer.m_renderTexture;
                                if (old != null)
                                {
                                    displayer.m_renderTexture = null;
                                    old.Release();
                                    UnityEngine.Object.Destroy(old);
                                }
                                p.ShowAt = p.FitTries + 4;
                            }
                            displayer.ForceRefreshSize();
                        }
                        catch (Exception ex) { Once("resize", $"The bust's picture could not be resized: {ex.Message}"); }
                    })), TrickleDown.NoTrickleDown);
                displayer.GenerateEntity(PortraitIdBase - p.NpcId, look, Animation(p.Rest, true), false,
                                         (Il2Cpp.rc)Facing, "", false, false, false);
                p.Frame.Add(displayer);
                p.Displayer = displayer;
                p.Service = displayers;
                if (_verbose.Value || Once("made", null))
                    MelonLogger.Msg($"[NpcPortraits] NPC {p.NpcId}: bone {p.Bone}, rest «{p.Rest}», " +
                                    $"{p.Poses.Count} pose(s) to try.");
                return true;
            }
            catch (Exception ex)
            {
                Once("displayer", $"The client's displayer refused the NPC's look: {ex}");
                return false;
            }
        }

        /// <summary>The look's bone, out of its text form «{bone|skins|colours|scale}», else the NPC's data.</summary>
        private static uint BoneOf(EntityLook look, NpcDialogUi dialog)
        {
            foreach (var text in new Func<string>[] { () => look.ToString(), () => dialog.m_npc?.look })
            {
                try
                {
                    var m = Regex.Match(text() ?? "", @"^\s*\{(\d+)");
                    if (m.Success && uint.TryParse(m.Groups[1].Value, out uint bone)) return bone;
                }
                catch { }
            }
            return 0;
        }

        /// <summary>The poses this NPC may take, from the settings: humanoid or creature-shaped.</summary>
        private static List<Pose> Poses(Portrait p, NpcDialogUi dialog)
        {
            var poses = new List<Pose>();
            string list = p.Humanoid ? _humanoidPoses.Value : _creaturePoses.Value;
            foreach (string raw in (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (raw.Equals("rest", StringComparison.OrdinalIgnoreCase))
                {
                    poses.Add(new Pose { Name = p.Rest });
                    continue;
                }
                if (raw.Equals("fun", StringComparison.OrdinalIgnoreCase))
                {
                    // The NPC's own idle gestures, as the map plays them (NpcData.animFunList).
                    try
                    {
                        var fun = dialog.m_npc?.animFunList;
                        if (fun != null)
                            for (int i = 0; i < fun.Count; i++)
                            {
                                string name = fun[i]?.animName;
                                if (!string.IsNullOrEmpty(name) && poses.All(x => x.Name != name))
                                    poses.Add(new Pose { Name = name, Seconds = 2f });
                            }
                    }
                    catch { }
                    continue;
                }
                var parts = raw.Split(':');
                float seconds = 0f;
                if (parts.Length > 1) float.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                                                     System.Globalization.CultureInfo.InvariantCulture, out seconds);
                if (poses.All(x => x.Name != parts[0])) poses.Add(new Pose { Name = parts[0], Seconds = Math.Max(0f, seconds) });
            }
            if (poses.All(x => x.Name != p.Rest)) poses.Insert(0, new Pose { Name = p.Rest });
            return poses;
        }

        /// <summary>Another pose than the last, at random, among those the look has.</summary>
        private static void NextPose(Portrait p)
        {
            var options = p.Poses.Where(x => x.Name != p.LastPose).OrderBy(_ => _random.Next()).ToList();
            foreach (var pose in options)
            {
                if (pose.Name != p.Rest && Has(p, pose.Name) == false) continue;
                Play(p, pose);
                return;
            }
            Play(p, new Pose { Name = p.Rest });
        }

        /// <summary>
        /// Whether the look's bone has an animation facing the bust's way: the definition the
        /// client would play it from (the bone index maps a humanoid's emotes to their own bundles),
        /// asked of the looks' service quietly, and its animations' names read, «name_1» (or «_3»,
        /// which the client draws mirrored from it). Null when it cannot be asked: the pose is then
        /// tried, and the animator's answer (Play) decides.
        /// </summary>
        private static bool? Has(Portrait p, string animation)
        {
            string key = p.Bone + "|" + animation;
            if (_hasAnimation.TryGetValue(key, out bool known)) return known;
            if (p.Looks == null) return null;
            bool has = false;
            try
            {
                AnimDefinition definition = p.Looks?.LoadDefinitionFromMappedBone(p.Bone, p.Breed, animation, true);
                var all = definition?.animations;
                if (all != null)
                    for (int i = 0; i < all.Length && !has; i++)
                    {
                        string name = all[i]?.name;
                        has = name == animation + "_" + Facing || name == animation + "_" + (4 - Facing);
                    }
            }
            catch (Exception ex)
            {
                Once("has", $"An animation could not be looked for ({animation}), the animator decides: {ex.Message}");
                return null;
            }
            _hasAnimation[key] = has;
            if (_verbose.Value) MelonLogger.Msg($"[NpcPortraits] Bone {p.Bone} {(has ? "has" : "lacks")} {animation}.");
            return has;
        }

        /// <summary>
        /// A pose on the bust's character, through its animator as the dialogue animates the NPC on
        /// the map (EntityAnimator.rph); later if the character is still being made.
        /// </summary>
        private static void Play(Portrait p, Pose pose)
        {
            var displayer = p.Displayer;
            if (displayer == null) return;
            p.LastPose = pose.Name;
            p.RevertAt = 0f;
            var character = displayer.character;
            if (character == null || !p.Shown)
            {
                p.Pending = pose;
                return;
            }
            bool loop = pose.Seconds <= 0f;
            bool played = false;
            try
            {
                EntityAnimator animator = character.dgdb;
                played = animator != null && animator.rph(pose.Name, loop, false, true, false, (Il2Cpp.yb)0, default(PlaybackValue), false);
            }
            catch (Exception ex) { Once("play", $"A pose could not be played ({pose.Name}): {ex.Message}"); }
            if (!played)
            {
                // Not to be tried again on this bone; the rest instead.
                _hasAnimation[p.Bone + "|" + pose.Name] = false;
                if (pose.Name != p.Rest) Play(p, new Pose { Name = p.Rest });
                return;
            }
            if (!loop) p.RevertAt = UnityEngine.Time.unscaledTime + pose.Seconds;
            if (_verbose.Value) MelonLogger.Msg($"[NpcPortraits] NPC {p.NpcId}: {pose.Name}{(loop ? "" : $" for {pose.Seconds} s")}.");
        }

        private static EntityAnimation Animation(string name, bool loop) =>
            new EntityAnimation(name, (Il2Cpp.rc)Facing, loop, false, true, false, (Il2Cpp.yb)0, default(PlaybackValue),
                                false, false, new Il2CppSystem.Nullable<float>());

        // ─── The end ──────────────────────────────────────────────────────────────────────────

        private static void Dispose()
        {
            var p = _current;
            _current = null;
            if (p == null) return;
            try { p.Displayer?.Release(); } catch { }
            try { p.Frame?.RemoveFromHierarchy(); } catch { }
        }

        /// <summary>A message logged once per kind; true the first time.</summary>
        private static bool Once(string kind, string message)
        {
            if (!_told.Add(kind)) return false;
            if (message != null) MelonLogger.Warning("[NpcPortraits] " + message);
            return true;
        }
    }
}
