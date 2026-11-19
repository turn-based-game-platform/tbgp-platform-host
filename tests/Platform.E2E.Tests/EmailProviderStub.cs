using System.Net.Http.Json;
using System.Text.Json;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The confirmation emails the Identity Service sent to the email provider's stub, read from the stub's request journal
/// (WireMock's admin API): the link is the template variable of the email to the address — what Resend would put into
/// the email.
/// </summary>
public static class EmailProviderStub
{
    private static readonly HttpClient Client = new(TestHttp.Handler()) { BaseAddress = new Uri(TestConfig.ResendStubBaseUrl) };

    /// <summary>Waits for the link: the email goes through the outbox, the broker and a consumer first.</summary>
    public static async Task<string> ReadConfirmationLinkAsync(string email)
    {
        for (var attempt = 0; attempt < 120; attempt++)
        {
            var link = FindLink(await Client.GetFromJsonAsync<JsonElement>("/__admin/requests"), email);
            if (link is not null)
            {
                return link;
            }

            await Task.Delay(250);
        }

        throw new InvalidOperationException($"The email provider's stub got no confirmation email for {email}.");
    }

    private static string? FindLink(JsonElement journal, string email) =>
        journal.EnumerateArray()
            .Select(entry => entry.GetProperty("Request"))
            .Where(request => request.GetProperty("Path").GetString() == "/emails")
            .Select(Body)
            .Where(body => body.GetProperty("to").EnumerateArray().Any(to => to.GetString() == email))
            .Select(body => body.GetProperty("template").GetProperty("variables").GetProperty("confirmationUrl").GetString())
            .LastOrDefault();

    // The journal keeps a JSON body as JSON and as its text; either one carries the email.
    private static JsonElement Body(JsonElement request) =>
        request.TryGetProperty("BodyAsJson", out var json) && json.ValueKind == JsonValueKind.Object
            ? json
            : JsonDocument.Parse(request.GetProperty("Body").GetString()!).RootElement;
}
