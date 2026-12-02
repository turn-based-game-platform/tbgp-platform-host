using System.Net.Http.Json;
using System.Text.Json;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The emails the Identity Service sent to the email provider's stub, read from the stub's request journal (WireMock's
/// admin API): a link is a template variable of the email to the address — what Resend would put into the email.
/// </summary>
public static class EmailProviderStub
{
    private static readonly HttpClient Client = new(TestHttp.Handler()) { BaseAddress = new Uri(TestConfig.ResendStubBaseUrl) };

    /// <summary>The links emailed to an address that lead to <paramref name="path"/> of the Identity Service, oldest first.</summary>
    public static async Task<IReadOnlyList<string>> LinksAsync(string email, string path) =>
        [.. Links(await Client.GetFromJsonAsync<JsonElement>("/__admin/requests"), email, path)];

    /// <summary>
    /// Waits for a link to <paramref name="path"/> emailed to the address, one not among <paramref name="earlier"/>: the email
    /// goes through the outbox, the broker and a consumer first.
    /// </summary>
    public static async Task<string> ReadLinkAsync(string email, string path, IReadOnlyCollection<string>? earlier = null)
    {
        for (var attempt = 0; attempt < 120; attempt++)
        {
            var link = (await LinksAsync(email, path)).LastOrDefault(link => earlier?.Contains(link) != true);
            if (link is not null)
            {
                return link;
            }

            await Task.Delay(250);
        }

        throw new InvalidOperationException($"The email provider's stub got no email for {email} with a link to {path}.");
    }

    private static IEnumerable<string> Links(JsonElement journal, string email, string path) =>
        journal.EnumerateArray()
            .Select(entry => entry.GetProperty("Request"))
            .Where(request => request.GetProperty("Path").GetString() == "/emails")
            .Select(Body)
            .Where(body => body.GetProperty("to").EnumerateArray().Any(to => to.GetString() == email))
            .SelectMany(body => body.GetProperty("template").GetProperty("variables").EnumerateObject())
            .Select(variable => variable.Value.ValueKind == JsonValueKind.String ? variable.Value.GetString() : null)
            .OfType<string>()
            .Where(value => Uri.TryCreate(value, UriKind.Absolute, out var link) && link.AbsolutePath == path);

    // The journal keeps a JSON body as JSON and as its text; either one carries the email.
    private static JsonElement Body(JsonElement request) =>
        request.TryGetProperty("BodyAsJson", out var json) && json.ValueKind == JsonValueKind.Object
            ? json
            : JsonDocument.Parse(request.GetProperty("Body").GetString()!).RootElement;
}
