using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Numerics;

namespace Jondo.Fm;

/// <summary>MT19937 avec l'initialisation entière et les tirages de random.Random de CPython.</summary>
internal sealed class PythonRandom
{
    private readonly uint[] state = new uint[624];
    private int index = 624;
    private double? nextGaussian;

    internal PythonRandom(string seed)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        Span<uint> key = stackalloc uint[4];
        for (int i = 0; i < key.Length; i++)
            key[i] = BinaryPrimitives.ReadUInt32BigEndian(digest.AsSpan(12 - i * 4));
        int keyLength = key.Length;
        while (keyLength > 1 && key[keyLength - 1] == 0) keyLength--;

        state[0] = 19650218;
        for (int i = 1; i < state.Length; i++)
            state[i] = unchecked(1812433253u * (state[i - 1] ^ (state[i - 1] >> 30)) + (uint)i);
        int slot = 1;
        int word = 0;
        for (int count = 0; count < state.Length; count++)
        {
            state[slot] = unchecked((state[slot] ^ ((state[slot - 1] ^ (state[slot - 1] >> 30)) * 1664525u))
                + key[word] + (uint)word);
            Advance(ref slot);
            word = (word + 1) % keyLength;
        }
        for (int count = state.Length - 1; count > 0; count--)
        {
            state[slot] = unchecked((state[slot] ^ ((state[slot - 1] ^ (state[slot - 1] >> 30)) * 1566083941u)) - (uint)slot);
            Advance(ref slot);
        }
        state[0] = 0x80000000u;
    }

    private void Advance(ref int slot)
    {
        if (++slot != state.Length) return;
        state[0] = state[^1];
        slot = 1;
    }

    private uint NextWord()
    {
        if (index == state.Length)
        {
            for (int i = 0; i < state.Length; i++)
            {
                uint combined = (state[i] & 0x80000000u) | (state[(i + 1) % state.Length] & 0x7fffffffu);
                state[i] = state[(i + 397) % state.Length] ^ (combined >> 1) ^ ((combined & 1) == 0 ? 0u : 0x9908b0dfu);
            }
            index = 0;
        }
        uint word = state[index++];
        word ^= word >> 11;
        word ^= (word << 7) & 0x9d2c5680u;
        word ^= (word << 15) & 0xefc60000u;
        return word ^ (word >> 18);
    }

    internal double NextDouble() => ((NextWord() >> 5) * 67108864.0 + (NextWord() >> 6)) / 9007199254740992.0;

    internal double Uniform(double low, double high) => low + (high - low) * NextDouble();

    internal T Choice<T>(IReadOnlyList<T> choices)
    {
        int bits = BitOperations.Log2((uint)choices.Count) + 1;
        uint index;
        do { index = NextWord() >> (32 - bits); } while (index >= choices.Count);
        return choices[(int)index];
    }

    internal double Gaussian(double sigma)
    {
        if (nextGaussian is { } cached)
        {
            nextGaussian = null;
            return cached * sigma;
        }
        double angle = NextDouble() * (2 * Math.PI);
        double radius = Math.Sqrt(-2 * Math.Log(1 - NextDouble()));
        nextGaussian = Math.Sin(angle) * radius;
        return Math.Cos(angle) * radius * sigma;
    }
}
