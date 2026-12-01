using Jondo.Unity.ServerMods;

public sealed class FixtureMod : IServerMod
{
    public void Initialize(IServerModHost host) =>
        host.Log($"inline default={host.Settings.GetProperty("greeting").GetString()}");
}
