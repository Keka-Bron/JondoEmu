namespace Jondo.ModApi;

public interface IPlugin
{
	string Id { get; }

	void Start(IPluginContext context);
}
