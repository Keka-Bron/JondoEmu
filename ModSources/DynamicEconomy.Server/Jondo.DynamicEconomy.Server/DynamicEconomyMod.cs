using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.ServerMods;

namespace Jondo.DynamicEconomy.Server;

public sealed class DynamicEconomyMod : IServerMod
{
	private IServerModHost host;

	private NativeContext context;

	private DynamicEconomyPlugin? plugin;

	private Task? ready;

	public void Initialize(IServerModHost host)
	{
		this.host = host;
		if (string.IsNullOrEmpty(host.PackageDirectory))
		{
			throw new InvalidOperationException("The host gives no package folder: this server is older than the marketplace extension.");
		}
		IItemWorld items = null;
		try
		{
			items = host.GetService<IItemWorld>();
		}
		catch (InvalidOperationException)
		{
			host.Log("No item service on this server: forged equipment stays off.");
		}
		NativeMarket market = new NativeMarket(host.GetService<IMarketplaceWorld>(), host.GetService<IWorldStorage>(), host.GetService<IAlignmentWorld>(), items, host.PackageDirectory, (Action<string>)host.Log);
		DynamicEconomyPlugin economy = new DynamicEconomyPlugin();
		string text = host.DataDirectory;
		if (string.IsNullOrEmpty(text))
		{
			text = host.PackageDirectory;
		}
		else
		{
			MoveLegacyData(Path.GetFileName(host.PackageDirectory).Equals("mods", StringComparison.OrdinalIgnoreCase) ? Path.Combine(host.PackageDirectory, "dynamic-economy") : host.PackageDirectory, text, (Action<string>)host.Log);
		}
		context = new NativeContext(host, market, economy, text);
		host.RegisterHook<IMarketplaceEvents>((IMarketplaceEvents)(object)context);
		host.RegisterHook<IMarketplaceReferencePrices>((IMarketplaceReferencePrices)(object)context);
		plugin = economy;
		host.RegisterCleanup((Action)delegate
		{
			plugin?.Dispose();
		});
		plugin.Start(context);
		host.RegisterHook<IMarketplacePurchaseEffects>((IMarketplacePurchaseEffects)(object)context);
		host.RegisterHook<IItemCraftEffects>((IItemCraftEffects)(object)context);
		host.RegisterHook<IItemEffectPresentation>((IItemEffectPresentation)(object)context);
	}

	private static void MoveLegacyData(string package, string data, Action<string> log)
	{
		Directory.CreateDirectory(data);
		string[] array = new string[9] { "state.json", "buyback-pending.json", "catalog-bootstrap-state.json", "equipment-family-state.json", "equipment-family-journal.jsonl", "craft-cost-cache.json", "price-cache.json", "parametres.html", "prices" };
		foreach (string text in array)
		{
			string text2 = Path.Combine(package, text);
			bool flag = Directory.Exists(text2);
			if (flag || File.Exists(text2))
			{
				string text3 = Path.Combine(data, text);
				if (File.Exists(text3) || Directory.Exists(text3))
				{
					throw new IOException($"DynamicEconomy data exists at both '{text2}' and '{text3}'. Resolve the conflict before starting the mod.");
				}
				if (flag)
				{
					Directory.Move(text2, text3);
				}
				else
				{
					File.Move(text2, text3);
				}
				log($"Moved {text} to {data}.");
			}
		}
	}

	public void StartGameplay()
	{
		ready = Task.Run(delegate
		{
			try
			{
				context.Ready();
			}
			catch (Exception ex)
			{
				host.Log("Economy startup failed: " + ex);
			}
		});
	}

	public void Shutdown()
	{
		plugin?.Dispose();
		Task task = ready;
		if (task != null && !task.IsCompleted && !task.Wait(TimeSpan.FromSeconds(60L)))
		{
			host.Log("Stop: the startup preparation was still running after 60 s.");
		}
		plugin = null;
	}

	public bool ApplySettings(JsonElement settings)
	{
		return plugin?.ApplySettings(settings.GetRawText()) ?? false;
	}

	public string? ValidateSettings(JsonElement settings, string language)
	{
		return DynamicEconomyPlugin.Check(settings.GetRawText());
	}

	public IReadOnlyList<ServerModStatusLine> Status(string group, string language)
	{
		return (from line in plugin?.StatusLines(@group, language)
			select new ServerModStatusLine(line.Label, line.Value)).ToArray() ?? Array.Empty<ServerModStatusLine>();
	}

	public string? RunAction(string action, string language)
	{
		return plugin?.RunAction(action);
	}

	public string? Label(string kind, string value, string language)
	{
		return plugin?.Label(kind, value);
	}
}
