using System;
using System.Runtime.CompilerServices;
using Jondo.Unity.Server.Dofus2;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Most tests have no client that says it has shown the last blow: their fights do not wait long for it.</summary>
internal static class Dofus2TestClock
{
    [ModuleInitializer]
    internal static void Hurry() => (Dofus2Fight.LongestBlowByDefault, Dofus2Fight.BreathByDefault) = (TimeSpan.FromSeconds(1), TimeSpan.Zero);
}
