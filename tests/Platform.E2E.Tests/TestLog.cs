using System.Globalization;
using Serilog;
using Serilog.Events;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Shared Serilog logger for the E2E suite. Every scenario step and HTTP call is
/// logged so failures are traceable without a debugger.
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

    /// <summary>Logs the start of a scenario.</summary>
    public static void Scenario(string name) =>
        Logger.Information("══════════ SCENARIO: {Name} ══════════", name);

    /// <summary>Logs a numbered step within a scenario.</summary>
    public static void Step(int number, int total, string description) =>
        Logger.Information("  [{Number}/{Total}] {Description}", number, total, description);

    public static void Pass(string detail) =>
        Logger.Information("  ✔ PASS: {Detail}", detail);

    public static void Fail(string detail) =>
        Logger.Error("  ✘ FAIL: {Detail}", detail);
}
