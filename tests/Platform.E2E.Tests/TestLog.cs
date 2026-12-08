using System.Globalization;
using Serilog;
using Serilog.Events;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The E2E suite's log on the console: each scenario's start, its numbered steps and every call made through an
/// <see cref="ApiClient"/> — a signed-in <see cref="BffClient"/>'s calls are not logged.
/// </summary>
public static class TestLog
{
    public static ILogger Logger { get; } = new LoggerConfiguration()
        .MinimumLevel.Information()
        .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
        .MinimumLevel.Override("System.Net.Http", LogEventLevel.Warning)
        .WriteTo.Console(
            outputTemplate: "[{Timestamp:HH:mm:ss.fff} {Level:u3}] {Message:lj}{NewLine}{Exception}",
            formatProvider: CultureInfo.InvariantCulture)
        .CreateLogger();

    public static void Scenario(string name) =>
        Logger.Information("══════════ SCENARIO: {Name} ══════════", name);

    public static void Step(int number, int total, string description) =>
        Logger.Information("  [{Number}/{Total}] {Description}", number, total, description);

    public static void Pass(string detail) =>
        Logger.Information("  ✔ PASS: {Detail}", detail);

    public static void Fail(string detail) =>
        Logger.Error("  ✘ FAIL: {Detail}", detail);
}
