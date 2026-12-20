using System.Runtime.CompilerServices;

namespace Jondo.Unity.Server.Tests;

internal static class TestTraffic
{
    // Loopback tests write synthetic packets, including deliberately unknown headless injections.
    // Keep them out of the operator's capture, just as Jondo.Unity.Tests/TestDatabases.cs does.
    [ModuleInitializer]
    internal static void DisableDiskCapture()
        => Environment.SetEnvironmentVariable("JONDO_SIN_REGISTRO_DE_TRAFICO", "1");
}
