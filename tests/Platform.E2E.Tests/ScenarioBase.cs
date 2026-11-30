using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Base class for scenario fixtures: the clients, a unique run id so tests are idempotent across repeated runs
/// against a persistent stack, and the steps several scenarios share.
/// </summary>
public abstract class ScenarioBase
{
    /// <summary>The password of every account a scenario makes, and of the local owner (the stack's own, throwaway).</summary>
    private const string Password = "local-dev-passphrase";
    private const string OwnerEmail = "owner@test.com";
    private static readonly TimeSpan AsyncOutcomeTimeout = TimeSpan.FromSeconds(30);

    protected ApiClient Identity { get; private set; } = null!;
    protected ApiClient UserBff { get; private set; } = null!;
    protected ApiClient AdminBff { get; private set; } = null!;

    /// <summary>Unique per-test suffix for emails/names (idempotency).</summary>
    protected string RunId { get; private set; } = null!;

    [SetUp]
    public void SetUp()
    {
        Identity = new ApiClient(TestConfig.IdentityBaseUrl);
        UserBff = new ApiClient(TestConfig.UserBffBaseUrl);
        AdminBff = new ApiClient(TestConfig.AdminBffBaseUrl);
        RunId = Guid.NewGuid().ToString("N")[..12];
    }

    [TearDown]
    public void TearDown()
    {
        Identity.Dispose();
        UserBff.Dispose();
        AdminBff.Dispose();
    }

    /// <summary>
    /// Registers + confirms a player and returns their id — their account's; a nickname is one account's, so the run's id
    /// joins it.
    /// </summary>
    protected Task<Guid> RegisterPlayerAsync(string email, string nickname) =>
        Auth.RegisterAndConfirmAsync(Identity, email, Password, $"{nickname}-{RunId}");

    protected Task<BffClient> LoginAsync(string email) => Auth.LoginThroughBffAsync(UserBff, email, Password);

    protected Task<BffClient> LoginAdminAsync(string email) => Auth.LoginThroughBffAsync(AdminBff, email, Password);

    protected Task<BffClient> LoginOwnerAsync() => LoginAdminAsync(OwnerEmail);

    /// <summary>Whether a sign-in through this BFF ends in a session that answers <paramref name="probePath"/>.</summary>
    protected static async Task<bool> CanSignInAsync(ApiClient bff, string email, string probePath)
    {
        try
        {
            using var client = await Auth.LoginThroughBffAsync(bff, email, Password);
            return (await client.GetAsync(probePath)).IsSuccessStatusCode;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// A player's id as their own profile names it — their account's, the one id the admins' and the owner's routes take
    /// too.
    /// </summary>
    protected async Task<Guid> PlayerIdAsync(string email)
    {
        using var player = await LoginAsync(email);
        return (await ReadOkAsync<Profile>(await player.GetAsync("/api/players/me"))).Id;
    }

    /// <summary>Registers a player and has the owner make them an admin; returns their address.</summary>
    protected async Task<string> RegisterAdminAsync(string name)
    {
        var email = $"{name}-{RunId}@test.com";
        await RegisterPlayerAsync(email, name);
        var playerId = await PlayerIdAsync(email);

        using var owner = await LoginOwnerAsync();
        await EnsureOkAsync(await owner.PostAsync($"/api/admin/accounts/{playerId}/grant-admin", null));
        return email;
    }

    protected static async Task<Guid> StartConversationAsync(HttpClient initiator, Guid otherPlayerId)
    {
        var response = await initiator.PostAsJsonAsync("/api/conversations", new { otherPlayerId });
        return (await ReadOkAsync<ConversationCreated>(response)).ConversationId;
    }

    protected static async Task<Guid> InviteAsync(HttpClient inviter, Guid conversationId, Guid inviteeId)
    {
        var response = await inviter.PostAsJsonAsync($"/api/conversations/{conversationId}/invites", new { inviteeId });
        return (await ReadOkAsync<InviteCreated>(response)).InviteId;
    }

    /// <summary>Invite, accept, and wait for the session the accepted invite creates through the broker.</summary>
    protected static async Task<Guid> StartGameAsync(HttpClient inviter, HttpClient invitee, Guid inviteeId)
    {
        var conversationId = await StartConversationAsync(inviter, inviteeId);
        var inviteId = await InviteAsync(inviter, conversationId, inviteeId);
        await EnsureOkAsync(await invitee.PostAsync($"/api/invites/{inviteId}/accept", null));

        var session = await EventuallyAsync(
            async () => (await ReadOkAsync<Page<SessionView>>(await invitee.GetAsync("/api/sessions/mine"))).Items.FirstOrDefault(),
            "the session the accepted invite creates");
        return session.Id;
    }

    protected static async Task<SessionView> ReadSessionAsync(HttpClient player, Guid sessionId) =>
        await ReadOkAsync<SessionView>(await player.GetAsync($"/api/sessions/{sessionId}"));

    protected static async Task MakeTurnAsync(HttpClient player, Guid sessionId, string action) =>
        await EnsureOkAsync(await player.PostAsJsonAsync($"/api/sessions/{sessionId}/turns", new { action }));

    protected static async Task EnsureOkAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue($"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {body}");
    }

    protected static async Task<T> ReadOkAsync<T>(HttpResponseMessage response)
    {
        await EnsureOkAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>
    /// Waits for a session's end at its BFF — an event through the broker ends it, so a call there answers 401 once the
    /// BFF took the event.
    /// </summary>
    protected static Task SessionEndedAsync(HttpClient client, string probePath) =>
        EventuallyAsync(
            async () => await client.GetAsync(probePath) is { StatusCode: HttpStatusCode.Unauthorized } refused ? refused : null,
            $"the session's end: {probePath} answering 401");

    protected static async Task<T> EventuallyAsync<T>(Func<Task<T?>> read, string what)
        where T : class
    {
        var deadline = DateTime.UtcNow + AsyncOutcomeTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await read() is { } value)
            {
                return value;
            }

            await Task.Delay(250);
        }

        throw new TimeoutException($"Timed out waiting for {what}.");
    }

    protected sealed record Page<T>(List<T> Items);

    protected sealed record SessionView(Guid Id, string Status, Guid? CurrentTurnParticipantId, int CurrentStepNumber, string? EndKind);

    private sealed record Profile(Guid Id);

    private sealed record ConversationCreated(Guid ConversationId);

    private sealed record InviteCreated(Guid InviteId);
}
