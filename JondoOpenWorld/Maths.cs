using System;

namespace JondoOpenWorld
{
    /// <summary>
    /// UnityEngine.Mathf in plain managed code. Through the IL2CPP bridge every Mathf call (and every Vector2 or
    /// Vector3 operator) is an il2cpp_runtime_invoke whose result comes back boxed: 32 bytes of the game's heap
    /// per call, thousands a frame, and the game's collector stops the frame when that heap fills. Inside this
    /// namespace "Mathf" is this class; the vector helpers below stand for the operators on the paths that run
    /// every frame.
    /// </summary>
    internal static class Mathf
    {
        public static int RoundToInt(float f) => (int)Math.Round(f);
        public static int FloorToInt(float f) => (int)Math.Floor(f);
        public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        public static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
        public static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float Exp(float p) => (float)Math.Exp(p);
        public static float MoveTowards(float current, float target, float maxDelta) =>
            Math.Abs(target - current) <= maxDelta ? target : current + Math.Sign(target - current) * maxDelta;
    }
}

namespace JondoOpenWorld
{
    /// <summary>Vector arithmetic field by field, for the same reason as Mathf above.</summary>
    internal static class Vec
    {
        public static float Sq(UnityEngine.Vector2 a) => a.x * a.x + a.y * a.y;
        public static float Sq(UnityEngine.Vector3 a) => a.x * a.x + a.y * a.y + a.z * a.z;
        public static float Sq(UnityEngine.Vector2 a, UnityEngine.Vector2 b) { float x = a.x - b.x, y = a.y - b.y; return x * x + y * y; }
        public static float Sq(UnityEngine.Vector3 a, UnityEngine.Vector3 b) { float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z; return x * x + y * y + z * z; }
        public static float Len(UnityEngine.Vector2 a) => (float)Math.Sqrt(Sq(a));
        public static UnityEngine.Vector2 Sub(UnityEngine.Vector2 a, UnityEngine.Vector2 b) => new UnityEngine.Vector2(a.x - b.x, a.y - b.y);
        public static UnityEngine.Vector2 Mul(UnityEngine.Vector2 a, float k) => new UnityEngine.Vector2(a.x * k, a.y * k);
        public static UnityEngine.Vector2 Add(UnityEngine.Vector2 a, UnityEngine.Vector2 b) => new UnityEngine.Vector2(a.x + b.x, a.y + b.y);
        public static UnityEngine.Vector2 Xy(UnityEngine.Vector3 a) => new UnityEngine.Vector2(a.x, a.y);
        public static UnityEngine.Vector2 Lerp(UnityEngine.Vector2 a, UnityEngine.Vector2 b, float t)
        { t = Mathf.Clamp01(t); return new UnityEngine.Vector2(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t); }
        public static UnityEngine.Vector3 Lerp(UnityEngine.Vector3 a, UnityEngine.Vector3 b, float t)
        { t = Mathf.Clamp01(t); return new UnityEngine.Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t); }
    }
}
