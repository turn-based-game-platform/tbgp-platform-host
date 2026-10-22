using Aspire.Hosting;
using Aspire.Hosting.Testing;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Shared fixture for the E2E suite. In managed mode it starts the whole AppHost
/// (containers + all services) once per run; in external mode it assumes the stack is
/// already running (dotnet run) and just wires up the clients.
/// </summary>
[SetUpFixture]
public sealed class E2EFixture
{
    private DistributedApplication? _app;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        TestLog.Logger.Information("E2E mode: {Mode}", TestConfig.Managed ? "managed" : "external");

        if (TestConfig.Managed)
        {
            var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TurnBasedGame_AppHost>();
            _app = await builder.BuildAsync();
            await _app.StartAsync();
            TestLog.Logger.Information("AppHost started (managed mode).");
        }
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            TestLog.Logger.Information("AppHost stopped.");
        }
    }
}
