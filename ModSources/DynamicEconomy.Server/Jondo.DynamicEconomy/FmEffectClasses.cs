using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace Jondo.DynamicEconomy;

public sealed class FmEffectClasses
{
	public sealed record EffectClass(int Id, string Key, string Category, string Family = "");

	private sealed class FileModel
	{
		public string Version { get; set; } = "";

		public string Kit { get; set; } = "";

		public int[] TechnicalEffects { get; set; } = Array.Empty<int>();

		public EffectClass[] Effects { get; set; } = Array.Empty<EffectClass>();
	}

	private static readonly HashSet<string> Categories = new HashSet<string> { "special", "tolerance", "protected", "sacrifice" };

	private static readonly HashSet<string> Sinks = new HashSet<string> { "pa", "pm", "po", "invoc" };

	private static readonly HashSet<string> Families = new HashSet<string>
	{
		"piege", "pods", "renvoi", "soins", "esquive", "res_pou", "do_pou", "tacle", "retrait", "res_fixe",
		"res_crit", "fuite", "initiative", "pp", "sag"
	};

	public string Version { get; }

	public string Kit { get; }

	public string Fingerprint { get; }

	public IReadOnlyDictionary<int, EffectClass> Effects { get; }

	public IReadOnlySet<int> TechnicalEffects { get; }

	private FmEffectClasses(string version, string kit, string fingerprint, Dictionary<int, EffectClass> effects, HashSet<int> technical)
	{
		Version = version;
		Kit = kit;
		Fingerprint = fingerprint;
		Effects = effects;
		TechnicalEffects = technical;
	}

	public static FmEffectClasses Load(string path)
	{
		return Load(File.ReadAllBytes(path));
	}

	internal static FmEffectClasses LoadEmbedded()
	{
		using Stream stream = typeof(FmEffectClasses).Assembly.GetManifestResourceStream("Jondo.DynamicEconomy.FmEffectClasses.json") ?? throw new InvalidDataException("Le classement des effets FM est absent.");
		using MemoryStream memoryStream = new MemoryStream();
		stream.CopyTo(memoryStream);
		return Load(memoryStream.ToArray());
	}

	private static FmEffectClasses Load(byte[] bytes)
	{
		FileModel fileModel = JsonSerializer.Deserialize<FileModel>(bytes, new JsonSerializerOptions
		{
			PropertyNameCaseInsensitive = true
		}) ?? throw new InvalidDataException("Invalid FM effect classes.");
		if (string.IsNullOrWhiteSpace(fileModel.Version) || string.IsNullOrWhiteSpace(fileModel.Kit) || fileModel.Effects == null || fileModel.Effects.Length == 0 || fileModel.TechnicalEffects == null)
		{
			throw new InvalidDataException("FM effect classes require version, kit, effects and technicalEffects.");
		}
		Dictionary<int, EffectClass> effects = new Dictionary<int, EffectClass>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		EffectClass[] effects2 = fileModel.Effects;
		foreach (EffectClass effectClass in effects2)
		{
			string text = effectClass.Family ?? "";
			if (effectClass.Id <= 0 || string.IsNullOrWhiteSpace(effectClass.Key) || !Categories.Contains(effectClass.Category) || effectClass.Category == "special" != Sinks.Contains(effectClass.Key) || ((effectClass.Category == "sacrifice") ? (!Families.Contains(text)) : ((byte)text.Length != 0)) || !effects.TryAdd(effectClass.Id, effectClass with
			{
				Family = text
			}) || !hashSet.Add(effectClass.Key))
			{
				throw new InvalidDataException($"Invalid FM effect class {effectClass.Id}/{effectClass.Key}.");
			}
		}
		HashSet<int> hashSet2 = fileModel.TechnicalEffects.ToHashSet();
		if (hashSet2.Any((int id) => id <= 0 || effects.ContainsKey(id)))
		{
			throw new InvalidDataException("Invalid technical FM effects.");
		}
		return new FmEffectClasses(fileModel.Version, fileModel.Kit, Convert.ToHexString(SHA256.HashData(bytes)).Substring(0, 16), effects, hashSet2);
	}
}
