using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public static class RareRolls
{
	public const string Perfect = "perfect";

	public const string NearPerfect = "nearPerfect";

	public static string? Draw(int seed, int level, bool forgeable, ExternalFmSimulator.Settings cfg)
	{
		if (forgeable && !cfg.PerfectRolls)
		{
			ExternalFmSimulator.TuningSettings tuning = cfg.Tuning;
			if (tuning != null && level >= cfg.Pricing.QualityMinLevel)
			{
				double num = Unit(seed, 1uL);
				if (num < (double)tuning.PerfectChance)
				{
					return "perfect";
				}
				if (num < (double)(tuning.PerfectChance + tuning.NearPerfectChance))
				{
					return "nearPerfect";
				}
				return null;
			}
		}
		return null;
	}

	public static Dictionary<int, int> Values(SimulatorTemplate template, FmEffectClasses classes, string rare, int seed, int maxMissing, out int missing)
	{
		Dictionary<int, int> values = ExternalFmSimulator.PerfectValues(template, classes);
		missing = 0;
		if (rare != "nearPerfect")
		{
			return values;
		}
		Dictionary<int, int> ranges = (from l in template.Lines
			select l.Line into l
			where values.ContainsKey(l.EffectId)
			select l).ToDictionary((NativeTemplateLine l) => l.EffectId, (NativeTemplateLine l) => Math.Min(l.Min, l.Max));
		int num = 1 + (int)(Mix((ulong)(uint)seed ^ 0x200000000uL) % (ulong)Math.Max(1, maxMissing));
		for (int num2 = 0; num2 < num; num2++)
		{
			int[] array = (from v in values
				where v.Value > ranges[v.Key]
				select v.Key).Order().ToArray();
			if (array.Length == 0)
			{
				break;
			}
			int key = array[(uint)(Mix((ulong)((uint)seed ^ ((long)(3 + num2) << 32))) % (ulong)array.Length)];
			values[key]--;
			missing++;
		}
		return values;
	}

	private static double Unit(int seed, ulong salt)
	{
		return (double)(Mix((uint)seed ^ (salt << 32)) >> 11) * 1.1102230246251565E-16;
	}

	private static ulong Mix(ulong z)
	{
		z += 11400714819323198485uL;
		z = (z ^ (z >> 30)) * 13787848793156543929uL;
		z = (z ^ (z >> 27)) * 10723151780598845931uL;
		return z ^ (z >> 31);
	}
}
