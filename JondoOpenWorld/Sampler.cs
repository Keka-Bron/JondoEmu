using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Il2CppInterop.Runtime;

namespace JondoOpenWorld
{
    /// <summary>
    /// A diagnostic, off unless asked for: a thread that samples the main thread's native stack while the game
    /// holds a frame longer than a threshold outside the mod's own callbacks, so a stall the mod does not cause
    /// can be put on the game's function (IL2CPP methods by name, the engine by module offset). Nothing is
    /// allocated while the main thread is suspended.
    /// Console "sampler 1 [threshold ms]" starts it, "sampler 0" stops it, "sampler report [n]" prints the
    /// heaviest functions and stacks, "sampler clear" forgets the samples.
    /// </summary>
    public partial class OpenWorldMod
    {
        private const int SampleDepth = 48, MostSamples = 8192;
        private static readonly ulong[] SampleStacks = new ulong[SampleDepth * MostSamples];
        private static readonly byte[] SampleLengths = new byte[MostSamples];
        private static int _samples, _samplerThresholdMs = 25;
        private static volatile bool _samplerOn;
        private static Thread _samplerThread;
        private static IntPtr _mainThread, _sampleContext;
        private static ulong _stackLow, _stackHigh;
        private static long _sampLastCallback;
        private static volatile int _sampInMod;
        // "sampler step": samples only while the client's own load or metadata step runs (Loads.cs sets the flag).
        private static volatile bool _samplerStepOnly;
        private static volatile bool _samplerWindow;
        internal static volatile int _inMainStep;

        [DllImport("kernel32")] private static extern IntPtr GetCurrentThread();
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] private static extern bool DuplicateHandle(IntPtr sp, IntPtr sh, IntPtr tp, out IntPtr th, uint access, bool inherit, uint options);
        [DllImport("kernel32")] private static extern void GetCurrentThreadStackLimits(out ulong low, out ulong high);
        [DllImport("kernel32")] private static extern uint SuspendThread(IntPtr thread);
        [DllImport("kernel32"), SuppressGCTransition] private static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32"), SuppressGCTransition] private static extern bool GetThreadContext(IntPtr thread, IntPtr context);
        [DllImport("ntdll"), SuppressGCTransition] private static extern IntPtr RtlLookupFunctionEntry(ulong pc, out ulong imageBase, IntPtr history);
        [DllImport("ntdll"), SuppressGCTransition]
        private static extern IntPtr RtlVirtualUnwind(uint type, ulong imageBase, ulong pc, IntPtr entry, IntPtr context, out IntPtr handlerData, out ulong frame, IntPtr pointers);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern bool GetModuleHandleExW(uint flags, IntPtr address, out IntPtr module);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileNameW(IntPtr module, StringBuilder name, uint size);
        [DllImport("winmm")] private static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm")] private static extern uint timeEndPeriod(uint ms);

        /// <summary>Marks the mod's callbacks: a sample is only taken outside them.</summary>
        private static void SamplerEnter() => _sampInMod = 1;
        private static void SamplerLeave() { Volatile.Write(ref _sampLastCallback, Stopwatch.GetTimestamp()); _sampInMod = 0; }

        private static void SamplerStart(StringBuilder sb)
        {
            if (_samplerOn) { sb.AppendLine("sampler already on"); return; }
            // Called on the main thread (a console command runs in the mod's Update).
            if (_mainThread == IntPtr.Zero)
            {
                DuplicateHandle(GetCurrentProcess(), GetCurrentThread(), GetCurrentProcess(), out _mainThread, 0, false, 2 /* same access */);
                GetCurrentThreadStackLimits(out _stackLow, out _stackHigh);
                _sampleContext = Marshal.AllocHGlobal(1232 + 16);
            }
            _samplerOn = true;
            timeBeginPeriod(1);
            _samplerThread = new Thread(SamplerLoop) { IsBackground = true, Name = "OpenWorld sampler", Priority = ThreadPriority.Highest };
            _samplerThread.Start();
            sb.AppendLine($"sampler on: stalls over {_samplerThresholdMs} ms outside the mod, {_samples} samples so far");
        }

        private static void SamplerStop(StringBuilder sb)
        {
            if (!_samplerOn) { sb.AppendLine("sampler off"); return; }
            _samplerOn = false;
            _samplerThread?.Join(200);
            timeEndPeriod(1);
            sb.AppendLine($"sampler off, {_samples} samples");
        }

        private static unsafe void SamplerLoop()
        {
            IntPtr ctx = (IntPtr)(((long)_sampleContext + 15) & ~15L);
            // The marshalling stubs are made before the first suspension, not while the main thread is held.
            RtlLookupFunctionEntry((ulong)(long)ctx, out _, IntPtr.Zero);
            long threshold = Stopwatch.Frequency * _samplerThresholdMs / 1000;
            while (_samplerOn)
            {
                Thread.Sleep(1);
                if (_samples >= MostSamples) continue;
                if (_samplerStepOnly) { if (_inMainStep == 0) continue; }
                else if (_samplerWindow)
                {
                    // "sampler window": every 1 ms outside the mod, in the frames from a recentre to ten after it.
                    if (_sampInMod != 0) continue;
                    int since = _frame - _recentredFrame;
                    if (_recentredFrame < 0 || since < 0 || since > 10) continue;
                }
                else
                {
                    if (_sampInMod != 0) continue;
                    long since = Stopwatch.GetTimestamp() - Volatile.Read(ref _sampLastCallback);
                    if (since < threshold) continue;
                }
                if (SuspendThread(_mainThread) == uint.MaxValue) continue;
                int n = 0;
                try
                {
                    *(uint*)((byte*)ctx + 0x30) = 0x10000B;     // CONTEXT_AMD64 | CONTROL | INTEGER | FLOATING_POINT
                    if (GetThreadContext(_mainThread, ctx))
                    {
                        int at = _samples * SampleDepth;
                        while (n < SampleDepth)
                        {
                            ulong pc = *(ulong*)((byte*)ctx + 0xF8), sp = *(ulong*)((byte*)ctx + 0x98);
                            if (pc == 0 || sp < _stackLow || sp >= _stackHigh - 8) break;
                            SampleStacks[at + n++] = pc;
                            IntPtr entry = RtlLookupFunctionEntry(pc, out ulong imageBase, IntPtr.Zero);
                            if (entry == IntPtr.Zero)
                            {
                                // A leaf function: its return address is on top of the stack.
                                *(ulong*)((byte*)ctx + 0xF8) = *(ulong*)sp;
                                *(ulong*)((byte*)ctx + 0x98) = sp + 8;
                            }
                            else RtlVirtualUnwind(0, imageBase, pc, entry, ctx, out _, out _, IntPtr.Zero);
                        }
                    }
                }
                finally { ResumeThread(_mainThread); }
                if (n > 0) { SampleLengths[_samples] = (byte)n; _samples++; }
            }
        }

        // ---- names ----
        private static ulong[] _methodStarts;
        private static string[] _methodNames;
        private static readonly Dictionary<ulong, (ulong Base, string Name)> ModuleOf = new Dictionary<ulong, (ulong, string)>();
        private static readonly Dictionary<ulong, string> SymbolCache = new Dictionary<ulong, string>();

        private static unsafe void LoadMethodTable()
        {
            var pairs = new Dictionary<ulong, string>();
            IntPtr domain = IL2CPP.il2cpp_domain_get();
            uint count = 0;
            IntPtr* assemblies = IL2CPP.il2cpp_domain_get_assemblies(domain, ref count);
            for (uint i = 0; i < count; i++)
            {
                IntPtr image = IL2CPP.il2cpp_assembly_get_image(assemblies[i]);
                uint classes = IL2CPP.il2cpp_image_get_class_count(image);
                for (uint c = 0; c < classes; c++)
                {
                    IntPtr klass = IL2CPP.il2cpp_image_get_class(image, c);
                    if (klass == IntPtr.Zero) continue;
                    string cls = null;
                    IntPtr iter = IntPtr.Zero, m;
                    while ((m = IL2CPP.il2cpp_class_get_methods(klass, ref iter)) != IntPtr.Zero)
                    {
                        ulong p = (ulong)(long)*(IntPtr*)m;     // MethodInfo.methodPointer is its first field
                        if (p == 0 || pairs.ContainsKey(p)) continue;
                        cls ??= (Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_namespace(klass)) is { Length: > 0 } ns ? ns + "." : "") +
                                Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(klass));
                        pairs[p] = cls + "::" + Marshal.PtrToStringAnsi(IL2CPP.il2cpp_method_get_name(m));
                    }
                }
            }
            var sorted = pairs.OrderBy(kv => kv.Key).ToArray();
            _methodStarts = sorted.Select(kv => kv.Key).ToArray();
            _methodNames = sorted.Select(kv => kv.Value).ToArray();
        }

        [DllImport("kernel32")] private static extern ushort RtlCaptureStackBackTrace(uint skip, uint count, IntPtr[] frames, IntPtr hash);

        /// <summary>The native stack of the calling thread, IL2CPP methods by name: who called into the mod's patch.</summary>
        internal static string NativeStack(int most = 24)
        {
            var frames = new IntPtr[most];
            int n = RtlCaptureStackBackTrace(1, (uint)most, frames, IntPtr.Zero);
            var names = new List<string>();
            for (int i = 0; i < n; i++)
            {
                string s = Symbol((ulong)(long)frames[i]);
                if (names.Count == 0 || names[names.Count - 1] != s) names.Add(s);
            }
            return string.Join(" < ", names);
        }

        private static string Symbol(ulong pc)
        {
            if (SymbolCache.TryGetValue(pc, out var s)) return s;
            string module = "?"; ulong moduleBase = 0;
            if (GetModuleHandleExW(6, (IntPtr)(long)pc, out IntPtr h))
            {
                moduleBase = (ulong)(long)h;
                if (!ModuleOf.TryGetValue(moduleBase, out var mod))
                {
                    var name = new StringBuilder(512);
                    GetModuleFileNameW(h, name, 512);
                    ModuleOf[moduleBase] = mod = (moduleBase, System.IO.Path.GetFileNameWithoutExtension(name.ToString()));
                }
                module = mod.Name;
            }
            if (module == "GameAssembly")
            {
                if (_methodStarts == null) LoadMethodTable();
                int i = Array.BinarySearch(_methodStarts, pc);
                if (i < 0) i = ~i - 1;
                s = i >= 0 && pc - _methodStarts[i] < 0x40000 ? _methodNames[i] : $"GameAssembly+0x{pc - moduleBase:x}";
            }
            else s = moduleBase != 0 ? $"{module}+0x{pc - moduleBase:x}" : $"0x{pc:x}";
            SymbolCache[pc] = s;
            return s;
        }

        private static void SamplerReport(int top, StringBuilder sb)
        {
            int total = _samples;
            sb.AppendLine($"samples {total} (each a {_samplerThresholdMs}+ ms stall outside the mod, about 1 ms apart)");
            if (total == 0) return;
            var self = new Dictionary<string, int>();
            var inclusive = new Dictionary<string, int>();
            var stacks = new Dictionary<string, int>();
            for (int s = 0; s < total; s++)
            {
                int n = SampleLengths[s], at = s * SampleDepth;
                var names = new string[n];
                for (int k = 0; k < n; k++) names[k] = Symbol(SampleStacks[at + k]);
                self[names[0]] = self.GetValueOrDefault(names[0]) + 1;
                foreach (var name in names.Distinct()) inclusive[name] = inclusive.GetValueOrDefault(name) + 1;
                // The stack by its game frames: the nearest IL2CPP methods tell what the game was doing.
                var game = names.Where(x => !x.Contains('+')).Take(8).ToArray();
                string key = names[0] + " | " + string.Join(" < ", game);
                stacks[key] = stacks.GetValueOrDefault(key) + 1;
            }
            sb.AppendLine("self:");
            foreach (var (k, v) in self.OrderByDescending(kv => kv.Value).Take(top)) sb.AppendLine($"  {v,5} {k}");
            sb.AppendLine("inclusive:");
            foreach (var (k, v) in inclusive.OrderByDescending(kv => kv.Value).Take(top * 2)) sb.AppendLine($"  {v,5} {k}");
            sb.AppendLine("stacks:");
            foreach (var (k, v) in stacks.OrderByDescending(kv => kv.Value).Take(top)) sb.AppendLine($"  {v,5} {k}");
        }

        /// <summary>Console "sampler grep NAME [n]": the samples whose stack passes through a function named like NAME,
        /// by their named frames from that function outwards (who called it), the commonest first.</summary>
        private static void SamplerGrep(string what, int top, StringBuilder sb, bool below = false)
        {
            int total = _samples, hits = 0;
            var chains = new Dictionary<string, int>();
            for (int s = 0; s < total; s++)
            {
                int n = SampleLengths[s], at = s * SampleDepth;
                var names = new string[n];
                for (int k = 0; k < n; k++) names[k] = Symbol(SampleStacks[at + k]);
                int from = Array.FindIndex(names, x => x.Contains(what));
                if (from < 0) continue;
                hits++;
                // "below": the named frames between the sampled point and that function (what it was doing).
                string key = below ? string.Join(" < ", names.Take(from + 1).Where(x => !x.Contains('+')).Reverse().Take(12).Reverse())
                                   : string.Join(" < ", names.Skip(from).Where(x => !x.Contains('+')).Take(16));
                chains[key] = chains.GetValueOrDefault(key) + 1;
            }
            sb.AppendLine($"{hits} of {total} samples pass through {what}");
            foreach (var (k, v) in chains.OrderByDescending(kv => kv.Value).Take(top)) sb.AppendLine($"  {v,5} {k}");
        }

        internal static void SamplerCommand(string[] a, StringBuilder sb)
        {
            string what = a.Length > 1 ? a[1] : "report";
            switch (what)
            {
                case "step": _samplerStepOnly = true; _samplerWindow = false; SamplerStart(sb); break;
                case "window": _samplerWindow = true; _samplerStepOnly = false; SamplerStart(sb); break;
                case "1":
                    _samplerStepOnly = false; _samplerWindow = false;
                    if (a.Length > 2) _samplerThresholdMs = int.Parse(a[2]);
                    SamplerStart(sb);
                    break;
                case "0": SamplerStop(sb); break;
                case "clear": _samples = 0; sb.AppendLine("samples cleared"); break;
                case "grep": if (a.Length > 2) SamplerGrep(a[2], a.Length > 3 ? int.Parse(a[3]) : 12, sb); break;
                case "below": if (a.Length > 2) SamplerGrep(a[2], a.Length > 3 ? int.Parse(a[3]) : 12, sb, true); break;
                default: SamplerReport(a.Length > 2 ? int.Parse(a[2]) : 25, sb); break;
            }
        }
    }
}
