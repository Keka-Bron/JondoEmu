using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Jondo.Fm;

internal sealed class PythonRandom
{
	private readonly uint[] state = new uint[624];

	private int index = 624;

	private double? nextGaussian;

	internal PythonRandom(string seed)
	{
		byte[] array = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
		Span<uint> span = stackalloc uint[4];
		for (int i = 0; i < span.Length; i++)
		{
			span[i] = BinaryPrimitives.ReadUInt32BigEndian(array.AsSpan(12 - i * 4));
		}
		int num = span.Length;
		while (num > 1 && span[num - 1] == 0)
		{
			num--;
		}
		state[0] = 19650218u;
		for (int j = 1; j < state.Length; j++)
		{
			state[j] = 1812433253 * (state[j - 1] ^ (state[j - 1] >> 30)) + (uint)j;
		}
		int slot = 1;
		int num2 = 0;
		for (int k = 0; k < state.Length; k++)
		{
			state[slot] = (state[slot] ^ ((state[slot - 1] ^ (state[slot - 1] >> 30)) * 1664525)) + span[num2] + (uint)num2;
			Advance(ref slot);
			num2 = (num2 + 1) % num;
		}
		for (int num3 = state.Length - 1; num3 > 0; num3--)
		{
			state[slot] = (state[slot] ^ ((state[slot - 1] ^ (state[slot - 1] >> 30)) * 1566083941)) - (uint)slot;
			Advance(ref slot);
		}
		state[0] = 2147483648u;
	}

	private void Advance(ref int slot)
	{
		if (++slot == state.Length)
		{
			state[0] = state[^1];
			slot = 1;
		}
	}

	private uint NextWord()
	{
		if (index == state.Length)
		{
			for (int i = 0; i < state.Length; i++)
			{
				uint num = (state[i] & 0x80000000u) | (state[(i + 1) % state.Length] & 0x7FFFFFFF);
				state[i] = state[(i + 397) % state.Length] ^ (num >> 1) ^ (uint)(((num & 1) != 0) ? (-1727483681) : 0);
			}
			index = 0;
		}
		uint num2 = state[index++];
		uint num3 = num2 ^ (num2 >> 11);
		uint num4 = num3 ^ ((num3 << 7) & 0x9D2C5680u);
		uint num5 = num4 ^ ((num4 << 15) & 0xEFC60000u);
		return num5 ^ (num5 >> 18);
	}

	internal double NextDouble()
	{
		return ((double)(NextWord() >> 5) * 67108864.0 + (double)(NextWord() >> 6)) / 9007199254740992.0;
	}

	internal double Uniform(double low, double high)
	{
		return low + (high - low) * NextDouble();
	}

	internal T Choice<T>(IReadOnlyList<T> choices)
	{
		int num = BitOperations.Log2((uint)choices.Count) + 1;
		uint num2;
		do
		{
			num2 = NextWord() >> 32 - num;
		}
		while (num2 >= choices.Count);
		return choices[(int)num2];
	}

	internal double Gaussian(double sigma)
	{
		double? num = nextGaussian;
		if (num.HasValue)
		{
			double valueOrDefault = num.GetValueOrDefault();
			nextGaussian = null;
			return valueOrDefault * sigma;
		}
		double num2 = NextDouble() * (Math.PI * 2.0);
		double num3 = Math.Sqrt(-2.0 * Math.Log(1.0 - NextDouble()));
		nextGaussian = Math.Sin(num2) * num3;
		return Math.Cos(num2) * num3 * sigma;
	}
}
