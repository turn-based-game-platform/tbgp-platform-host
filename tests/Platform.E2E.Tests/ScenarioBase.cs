using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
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
    protected const string Password = "local-dev-passphrase";

    /// <summary>The password a scenario changes an account's to.</summary>
    protected const string NewPassword = "renewed-dev-passphrase";

    private const string OwnerEmail = "owner@test.com";

    /// <summary>Where the admin app sends a browser whose sign-in the Identity Service refused the admin scope.</summary>
    private const string SignInDenied = "/?signInError=Bff.SignInDenied";

    private static readonly TimeSpan AsyncOutcomeTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The local owner's passkey: the stack's own, as throwaway as its password, and the same in every run — an account with
    /// admin rights changes its keys only signed in with one of them, so a key made anew each run could not follow the
    /// first. It counts no signature (the count is kept nowhere between runs).
    /// </summary>
    private static readonly SoftwareAuthenticator OwnerDevice = LocalOwnerDevice();

    /// <summary>The local owner's account id, read once a run — its passkey added then, if the owner held none.</summary>
    private static Guid? _ownerId;

    /// <summary>The passkeys of this test's accounts, by address: the admin app takes a sign-in with a key alone.</summary>
    private readonly Dictionary<string, Passkey> _passkeys = [];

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
        foreach (var passkey in _passkeys.Values)
        {
            passkey.Device.Dispose();
        }

        _passkeys.Clear();
    }

    /// <summary>
    /// Registers + confirms a player and returns their id — their account's; a nickname is one account's, so the run's id
    /// joins it.
    /// </summary>
    protected Task<Guid> RegisterPlayerAsync(string email, string nickname) =>
        Auth.RegisterAndConfirmAsync(Identity, email, Password, $"{nickname}-{RunId}");

    /// <summary>Gives an account of this test a passkey, by the emailed link; the device is kept for its sign-ins.</summary>
    protected async Task<SoftwareAuthenticator> AddPasskeyAsync(string email, Guid accountId)
    {
        var device = new SoftwareAuthenticator();
        _passkeys.Add(email, new Passkey(device, accountId));
        using var browser = await SignInHereAsync(email);
        await AccountPages.EnsurePasskeyAsync(browser, email, device);
        return device;
    }

    /// <summary>A browser of one's own signed in at the Identity Service, on its own sign-in page.</summary>
    protected Task<HttpClient> SignInHereAsync(string email, string password = Password) =>
        AccountPages.SignInHereAsync(Identity, email, password);

    protected Task<BffClient> LoginAsync(string email, string password = Password) =>
        Auth.LoginThroughBffAsync(UserBff, email, password);

    /// <summary>A sign-in to the admin app with the account's passkey — the only sign-in the admin app takes.</summary>
    protected Task<BffClient> LoginAdminAsync(string email) =>
        _passkeys.TryGetValue(email, out var passkey)
            ? Auth.LoginThroughBffWithPasskeyAsync(AdminBff, passkey.Device, passkey.AccountId)
            : throw new InvalidOperationException($"{email} holds no passkey of this test: the admin app takes a sign-in with one alone.");

    /// <summary>A sign-in to the admin app with the password, which its sign-in page does not offer: the page bypassed.</summary>
    protected Task<BffClient> LoginAdminWithThePasswordAsync(string email) => Auth.LoginThroughBffAsync(AdminBff, email, Password);

    /// <summary>A sign-in of the local owner to the admin app with its key — added first, once a run, if the owner holds none.</summary>
    protected async Task<BffClient> LoginOwnerAsync()
    {
        if (_ownerId is not { } ownerId)
        {
            using (var browser = await SignInHereAsync(OwnerEmail))
            {
                await AccountPages.EnsurePasskeyAsync(browser, OwnerEmail, OwnerDevice);
            }

            _ownerId = ownerId = await PlayerIdAsync(OwnerEmail);
        }

        return await Auth.LoginThroughBffWithPasskeyAsync(AdminBff, OwnerDevice, ownerId);
    }

    /// <summary>Whether a sign-in to the player app ends in a session that answers <paramref name="probePath"/>.</summary>
    protected async Task<bool> CanSignInAsync(string email, string probePath, string password = Password)
    {
        try
        {
            using var client = await LoginAsync(email, password);
            return (await client.GetAsync(probePath)).IsSuccessStatusCode;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// A sign-in the admin app refuses: the Identity Service denied the admin scope, and the BFF names it, so the app can say
    /// so in its own words — not a bare error page, and not /login again, which would go straight back.
    /// </summary>
    protected static async Task ShouldBeDeniedAsync(Func<Task<BffClient>> signIn) =>
        (await FluentActions.Awaiting(signIn).Should().ThrowAsync<SignInNotCompletedException>()).Which.Landing.Should().Be(SignInDenied);

    /// <summary>
    /// A player's id as their own profile names it — their account's, the one id the admins' and the owner's routes take
    /// too.
    /// </summary>
    protected async Task<Guid> PlayerIdAsync(string email)
    {
        using var player = await LoginAsync(email);
        return (await ReadOkAsync<Profile>(await player.GetAsync("/api/players/me"))).Id;
    }

    /// <summary>Registers a player with a passkey and has the owner make them an admin; returns their address.</summary>
    protected async Task<string> RegisterAdminAsync(string name)
    {
        var email = $"{name}-{RunId}@test.com";
        var accountId = await RegisterPlayerAsync(email, name);
        await AddPasskeyAsync(email, accountId);

        using var owner = await LoginOwnerAsync();
        await EnsureOkAsync(await owner.PostAsync($"/api/admin/accounts/{accountId}/grant-admin", null));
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

    /// <summary>The local owner's device: its P-256 key derived from a fixed phrase — the runtime computes the public point.</summary>
    private static SoftwareAuthenticator LocalOwnerDevice()
    {
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = SHA256.HashData("the local owner's passkey"u8)
        });
        return new SoftwareAuthenticator(key.ExportPkcs8PrivateKey(), SHA256.HashData("the local owner's passkey id"u8)[..16]);
    }

    protected sealed record Page<T>(List<T> Items);

    protected sealed record SessionView(Guid Id, string Status, Guid? CurrentTurnParticipantId, int CurrentStepNumber, string? EndKind);

    private sealed record Profile(Guid Id);

    private sealed record ConversationCreated(Guid ConversationId);

    private sealed record InviteCreated(Guid InviteId);

    /// <summary>An account's passkey: the device that keeps it, and the account it was made for.</summary>
    private sealed record Passkey(SoftwareAuthenticator Device, Guid AccountId);
}
