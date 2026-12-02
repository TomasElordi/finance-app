using System.Runtime.CompilerServices;

namespace api.Tests.Integration.Infrastructure;

internal static class TestcontainersSetup
{
    // Ryuk (the container reaper) would be pulled from Docker Hub on every machine; the
    // fixture already removes its container on dispose, so it isn't needed.
    [ModuleInitializer]
    internal static void Init()
    {
        if (Environment.GetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED") is null)
            Environment.SetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED", "true");
    }
}
