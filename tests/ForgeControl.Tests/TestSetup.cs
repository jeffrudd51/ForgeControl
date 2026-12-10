using System.Runtime.CompilerServices;

namespace ForgeControl.Tests;

static class TestSetup
{
    /// <summary>Tests run as their own ForgeControl profile, so anything they log never lands in the real app's log.</summary>
    [ModuleInitializer]
    internal static void UseTestProfile() => Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", "tests");
}
