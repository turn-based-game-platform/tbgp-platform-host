using System.Net;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>A signed-in client of a BFF: it holds the session cookie and sends the header every <c>/api</c> request needs.</summary>
public sealed class BffClient(SocketsHttpHandler handler) : HttpClient(handler)
{
    public CookieContainer Cookies => handler.CookieContainer;
}

/// <summary>A sign-in the BFF did not complete: it sent the browser to the app naming why (<see cref="Landing"/>).</summary>
public sealed class SignInNotCompletedException(string landing)
    : InvalidOperationException($"The sign-in did not complete: the BFF sent the browser to {landing}")
{
    public string Landing { get; } = landing;
}

/// <summary>
/// Auth helpers for the E2E suite, each driving the redirects as a browser follows them:
///   - RegisterAndConfirmAsync: register on the Identity Service's page + open the link of the email it sent.
///   - LoginThroughBffAsync: full BFF login with the password (Authorization Code + PKCE via the BFF), returning a client
///     that carries the BFF session cookie. This is the only way to call proxied endpoints, since the BFF propagates the
///     token from its Redis session (not from a client-supplied Bearer header).
///   - LoginThroughBffWithPasskeyAsync: the same with a passkey — the only sign-in the admin app takes.
///   - EnsurePasskeyAsync: a passkey added to an account by the emailed link, as a person adds one.
///   - SignInAsync, SignInWithPasskeyAsync, AuthorizeAsync, SignOutAsync: the steps of a sign-in and a sign-out on a client
///     of one's own, for what happens at each step and where it leads.
/// </summary>
public static class Auth
{
    // Where the BFF sends the browser once a sign-in or a sign-out is through; a refused one names why in the query.
    public const string AppRoot = "/";

    private const string SignInPagePath = "/login";
    private const string PasskeyRequestOptionsPath = "/login/passkey/request-options";
    private const string PasskeySignInPath = "/login/passkey";
    private const string ConfirmEmailPath = "/confirm-email";
    private const string SecurityPagePath = "/account/security";
    private const string AskToAddPasskeyPath = "/account/security/passkeys/ask-to-add";
    private const string PasskeyCreationOptionsPath = "/account/security/passkeys/creation-options";
    private const string AddPasskeyPath = "/account/security/passkeys/add";
    private const string SignInCallbackPath = "/signin-oidc";
    private const string EndSessionPath = "/connect/endsession";
    private const string SignOutCallbackPath = "/signout-callback-oidc";

    /// <summary>
    /// Registers a user on the Identity Service's registration page and confirms their email by opening the link of the
    /// email it sent to the email provider's stub, as a browser would. This exercises the full path: register page → outbox
    /// → RabbitMQ → consumer → the stub's journal → the link (GET) → sign-in page.
    /// Returns the account's id (the link carries it) — the player's too, the one id every route takes.
    /// </summary>
    public static async Task<Guid> RegisterAndConfirmAsync(ApiClient identity, string email, string password, string nickname)
    {
        // The page first: it sets the anti-forgery cookie and carries the token its form must post back.
        var page = await identity.GetAsync("/register");
        var antiforgery = Pkce.ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());

        var register = await identity.PostFormAsync("/register",
        [
            new("email", email),
            new("password", password),
            new("nickname", nickname),
            new("__RequestVerificationToken", antiforgery)
        ]);
        if (register.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Register failed: {(int)register.StatusCode}");
        }

        // The link points at the Identity Service's own confirmation page; it confirms and leads on to sign-in.
        var confirmationUrl = await EmailProviderStub.ReadLinkAsync(email, ConfirmEmailPath);
        var confirm = await identity.GetAsync(confirmationUrl);
        if (confirm.StatusCode != HttpStatusCode.Redirect
            || !confirm.Headers.Location!.OriginalString.StartsWith(SignInPagePath, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The confirmation link failed: {(int)confirm.StatusCode} → {confirm.Headers.Location}");
        }

        var userId = System.Web.HttpUtility.ParseQueryString(new Uri(confirmationUrl).Query)["userId"]!;
        return Guid.Parse(userId);
    }

    /// <summary>
    /// Performs the full BFF login flow with the password and returns a client carrying the BFF session cookie. The flow:
    /// BFF /login → Identity /connect/authorize → Identity /login (cookie + anti-forgery) → authorize redirect (code) → BFF
    /// /signin-oidc (exchanges code, stores tokens in Redis, sets session cookie).
    /// </summary>
    public static Task<BffClient> LoginThroughBffAsync(ApiClient bff, string email, string password) =>
        SignedInAsync(bff, client => SignInAsync(client, email, password));

    /// <summary>
    /// The same flow with a passkey: <paramref name="device"/> signs in with its key, which is
    /// <paramref name="accountId"/>'s.
    /// </summary>
    public static Task<BffClient> LoginThroughBffWithPasskeyAsync(ApiClient bff, SoftwareAuthenticator device, Guid accountId) =>
        SignedInAsync(bff, client => SignInWithPasskeyAsync(client, device, accountId));

    /// <summary>A client of a BFF, as a browser of one's own: cookies kept, no redirect followed by itself (the steps drive them).</summary>
    public static BffClient NewClient(ApiClient bff)
    {
        var client = new BffClient(TestHttp.Handler()) { BaseAddress = new Uri(bff.BaseUrl + "/") };
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        return client;
    }

    /// <summary>
    /// The start of a sign-in: the BFF's <c>/login</c>, then the Identity Service's authorize. Returns where the Identity
    /// Service sends the browser: its sign-in page while the browser holds no sign-in of its own there, or an app asks for
    /// one made anew — or straight back to the BFF's <c>/signin-oidc</c> with a code.
    /// </summary>
    public static async Task<Uri> AuthorizeAsync(BffClient client)
    {
        // 1. BFF /login → 302 to Identity /connect/authorize.
        var authorizeUrl = await RedirectOfAsync(client, client.GetAsync("/login"), "the BFF's /login");

        // 2. Follow the authorize redirect (against Identity) → 302 to Identity /login, or to the BFF with a code.
        return await RedirectOfAsync(client, client.GetAsync(authorizeUrl), "the authorize request");
    }

    /// <summary>
    /// Whether a redirect of the Identity Service leads to its sign-in page — which asks for the password, or, the admin
    /// app's, for a passkey.
    /// </summary>
    public static bool AsksToSignIn(Uri next) => next.AbsolutePath == SignInPagePath;

    /// <summary>Whether a redirect of the Identity Service leads straight back to the BFF with a code, asking nothing.</summary>
    public static bool SignsInWithoutAsking(Uri next) => next.AbsolutePath == SignInCallbackPath;

    /// <summary>
    /// Whether the browser holds a sign-in of its own at the Identity Service: its account's page opens, rather than leading
    /// to the sign-in page.
    /// </summary>
    public static async Task<bool> SignedInAtTheIdentityServiceAsync(HttpClient browser, ApiClient identity) =>
        (await browser.GetAsync(new Uri(new Uri(identity.BaseUrl), SecurityPagePath))).StatusCode == HttpStatusCode.OK;

    /// <summary>
    /// A sign-in with the password, on the client's own cookies — the start (<see cref="AuthorizeAsync"/>), the Identity
    /// Service's sign-in page, the authorize again (the code) and the BFF's <c>/signin-oidc</c>. Returns where the BFF
    /// sends the browser at the end: <see cref="AppRoot"/>, or the root naming why the sign-in did not complete.
    /// </summary>
    public static async Task<string> SignInAsync(BffClient client, string email, string password)
    {
        var signInPage = await SignInPageAsync(client);
        var antiforgery = await AntiforgeryOfAsync(client, signInPage);

        // POST Identity /login (credentials + anti-forgery) → 302 back to authorize. The returnUrl must be echoed back (it is
        // the original authorize request, a local path), otherwise the login endpoint redirects to the app instead.
        var signedIn = await PostFormAsync(client, new Uri(signInPage, SignInPagePath), antiforgery,
            ("email", email), ("password", password), ("returnUrl", ReturnUrlOf(signInPage)));

        // A refused sign-in (bad credentials, unconfirmed email, banned) answers the page again with a 400.
        if (signedIn.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Identity login failed: {(int)signedIn.StatusCode}");
        }

        return await FinishSignInAsync(client, signInPage, signedIn);
    }

    /// <summary>
    /// A sign-in with a passkey, on the client's own cookies — the start (<see cref="AuthorizeAsync"/>), the Identity
    /// Service's sign-in page, whose script asks for the request options and posts what the device signed (here
    /// <paramref name="device"/>, its key <paramref name="accountId"/>'s), the authorize again (the code) and the BFF's
    /// <c>/signin-oidc</c>. Returns where the BFF sends the browser at the end, as <see cref="SignInAsync"/> does.
    /// </summary>
    public static async Task<string> SignInWithPasskeyAsync(BffClient client, SoftwareAuthenticator device, Guid accountId)
    {
        var signInPage = await SignInPageAsync(client);
        var antiforgery = await AntiforgeryOfAsync(client, signInPage);

        var options = await PostFormAsync(client, new Uri(signInPage, PasskeyRequestOptionsPath), antiforgery);
        if (options.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"The passkey's request options failed: {(int)options.StatusCode}");
        }

        var credential = device.Get(await options.Content.ReadAsStringAsync(), OriginOf(signInPage), accountId);
        var signedIn = await PostFormAsync(client, new Uri(signInPage, PasskeySignInPath), antiforgery,
            ("credentialJson", credential), ("returnUrl", ReturnUrlOf(signInPage)));

        // A refused key (unknown, banned or closed account) answers the page again with a 400.
        if (signedIn.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"The sign-in with a passkey failed: {(int)signedIn.StatusCode}");
        }

        return await FinishSignInAsync(client, signInPage, signedIn);
    }

    /// <summary>
    /// Makes sure the account holds <paramref name="device"/>'s key, as a person adds one in a browser of their own: signed in
    /// at the Identity Service with the password, its security page — which names the account's keys — asks for a link, the
    /// emailed link's page fetches the options, the device makes the key and the page posts it; nothing more when the page
    /// names the key already.
    /// </summary>
    public static async Task EnsurePasskeyAsync(ApiClient identity, string email, string password, SoftwareAuthenticator device)
    {
        using var browser = new HttpClient(TestHttp.Handler()) { BaseAddress = new Uri(identity.BaseUrl + "/") };
        var signInPage = new Uri(browser.BaseAddress, SignInPagePath);
        var signedIn = await PostFormAsync(browser, signInPage, await AntiforgeryOfAsync(browser, signInPage),
            ("email", email), ("password", password));
        if (signedIn.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Identity login failed: {(int)signedIn.StatusCode}");
        }

        var securityPage = await browser.GetStringAsync(SecurityPagePath);
        if (securityPage.Contains($"value=\"{device.Id}\"", StringComparison.Ordinal))
        {
            return;
        }

        var earlier = await EmailProviderStub.LinksAsync(email, AddPasskeyPath);
        var asked = await PostFormAsync(browser, new Uri(browser.BaseAddress, AskToAddPasskeyPath),
            Pkce.ExtractAntiforgeryToken(securityPage));
        if (asked.StatusCode != HttpStatusCode.Redirect)
        {
            // An account with admin rights that holds a key changes its keys only signed in with one of them: the page says
            // so, and the local owner's first key must be this suite's.
            throw new InvalidOperationException(
                $"The Identity Service sent {email} no link to add a passkey: {(int)asked.StatusCode} {await asked.Content.ReadAsStringAsync()}");
        }

        var link = new Uri(await EmailProviderStub.ReadLinkAsync(email, AddPasskeyPath, earlier));
        var token = System.Web.HttpUtility.ParseQueryString(link.Query)["token"]!;
        var antiforgery = await AntiforgeryOfAsync(browser, link);
        var options = await PostFormAsync(browser, new Uri(link, PasskeyCreationOptionsPath), antiforgery, ("token", token));
        if (options.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"The new passkey's options failed: {(int)options.StatusCode}");
        }

        var credential = device.Create(await options.Content.ReadAsStringAsync(), OriginOf(link));
        var added = await PostFormAsync(browser, new Uri(link, AddPasskeyPath), antiforgery,
            ("token", token), ("credentialJson", credential));
        if (added.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"The passkey was not added: {(int)added.StatusCode} {await added.Content.ReadAsStringAsync()}");
        }
    }

    /// <summary>
    /// A sign-out as a browser takes it: the BFF's <c>/logout</c> (a form's POST), the Identity Service's end of its own
    /// sign-in, the BFF's <c>/signout-callback-oidc</c>. Returns where the BFF sends the browser at the end:
    /// <see cref="AppRoot"/>, or the root naming why the sign-out did not end everything.
    /// </summary>
    public static async Task<string> SignOutAsync(BffClient client)
    {
        using var form = new FormUrlEncodedContent([]);
        var endSession = await RedirectOfAsync(client, client.PostAsync("/logout", form), "the BFF's /logout");
        if (endSession.AbsolutePath != EndSessionPath)
        {
            // The BFF could not send the browser to the Identity Service: it lands on the app naming why.
            return endSession.OriginalString;
        }

        var callback = await RedirectOfAsync(client, client.GetAsync(endSession), "the Identity Service's end session request");
        if (callback.AbsolutePath != SignOutCallbackPath)
        {
            throw new InvalidOperationException($"The Identity Service did not send the browser back to the BFF: it sent it to {callback}");
        }

        var signedOut = await client.GetAsync(callback);
        if (signedOut.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"The BFF's {SignOutCallbackPath} did not redirect: {(int)signedOut.StatusCode}");
        }

        return signedOut.Headers.Location!.OriginalString;
    }

    /// <summary>A new client of the BFF through <paramref name="signIn"/>, which must land on the app's root.</summary>
    private static async Task<BffClient> SignedInAsync(ApiClient bff, Func<BffClient, Task<string>> signIn)
    {
        var client = NewClient(bff);
        try
        {
            var landing = await signIn(client);
            return landing == AppRoot ? client : throw new SignInNotCompletedException(landing);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>The start of a sign-in that must reach the Identity Service's sign-in page.</summary>
    private static async Task<Uri> SignInPageAsync(BffClient client)
    {
        var next = await AuthorizeAsync(client);
        return AsksToSignIn(next)
            ? next
            : throw new InvalidOperationException($"The Identity Service did not ask to sign in: it sent the browser to {next}");
    }

    /// <summary>
    /// The end of a sign-in at the Identity Service: back to the authorize request it returns to (the code), then the
    /// BFF's <c>/signin-oidc</c>, which exchanges the code, stores the tokens and sets the session cookie. Returns where the
    /// BFF sends the browser.
    /// </summary>
    private static async Task<string> FinishSignInAsync(BffClient client, Uri signInPage, HttpResponseMessage signedIn)
    {
        // The Identity Service redirects to the authorize path echoed back via returnUrl — relative to its own host. Resolved
        // against the BFF's BaseAddress (as a naive GetAsync would) it would hit the BFF instead.
        var authorize = new Uri(signInPage, signedIn.Headers.Location!);
        var callback = await RedirectOfAsync(client, client.GetAsync(authorize), "Authorize (post-login)");

        var signin = await client.GetAsync(callback);
        if (signin.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException(
                $"BFF /signin-oidc failed: {(int)signin.StatusCode} {await signin.Content.ReadAsStringAsync()}");
        }

        return signin.Headers.Location!.OriginalString;
    }

    /// <summary>A page's anti-forgery token: opening the page sets the cookie its forms are checked against.</summary>
    private static async Task<string> AntiforgeryOfAsync(HttpClient client, Uri page) =>
        Pkce.ExtractAntiforgeryToken(await client.GetStringAsync(page));

    /// <summary>
    /// Posts a form of the Identity Service's pages as a browser does: with the page's anti-forgery token, naming the page's
    /// origin — a passkey's ceremony is bound to it.
    /// </summary>
    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, Uri action, string antiforgery, params (string Name, string Value)[] fields)
    {
        using var post = new HttpRequestMessage(HttpMethod.Post, action)
        {
            Content = new FormUrlEncodedContent(fields
                .Select(field => KeyValuePair.Create(field.Name, field.Value))
                .Append(KeyValuePair.Create("__RequestVerificationToken", antiforgery))),
            Headers = { { "Origin", OriginOf(action) } }
        };
        return await client.SendAsync(post);
    }

    /// <summary>A page's origin as a browser names it: its scheme, host and port.</summary>
    private static string OriginOf(Uri page) => page.GetLeftPart(UriPartial.Authority);

    /// <summary>Where the sign-in page returns once the sign-in is made: the authorize request, a local path.</summary>
    private static string ReturnUrlOf(Uri signInPage) => System.Web.HttpUtility.ParseQueryString(signInPage.Query)["returnUrl"]!;

    /// <summary>Where a request's redirect leads, made absolute against the request's own address.</summary>
    private static async Task<Uri> RedirectOfAsync(BffClient client, Task<HttpResponseMessage> request, string what)
    {
        var response = await request;
        if (response.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"{what} did not redirect: {(int)response.StatusCode}");
        }

        var location = response.Headers.Location!;
        return location.IsAbsoluteUri
            ? location
            : new Uri(response.RequestMessage?.RequestUri ?? client.BaseAddress!, location);
    }
}
