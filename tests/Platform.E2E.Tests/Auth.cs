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
///   - LoginThroughBffAsync: full BFF login (Authorization Code + PKCE via the BFF),
///     returning a client that carries the BFF session cookie. This is the only
///     way to call proxied endpoints, since the BFF propagates the token from its
///     Redis session (not from a client-supplied Bearer header).
///   - SignInAsync, AuthorizeAsync, SignOutAsync: the steps of a sign-in and a sign-out on a client of one's own, for
///     what happens at each step and where it leads.
/// </summary>
public static class Auth
{
    // Where the BFF sends the browser once a sign-in or a sign-out is through; a refused one names why in the query.
    public const string AppRoot = "/";

    private const string SignInPagePath = "/login";
    private const string SignInCallbackPath = "/signin-oidc";
    private const string EndSessionPath = "/connect/endsession";
    private const string SignOutCallbackPath = "/signout-callback-oidc";

    /// <summary>
    /// Registers a user on the Identity Service's registration page and confirms their email by opening the
    /// link that the dev file-based email sender wrote, as a browser would. This exercises the full path:
    /// register page → outbox → RabbitMQ → consumer → dev sender → file → the link (GET) → sign-in page.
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
        var confirmationUrl = await EmailProviderStub.ReadConfirmationLinkAsync(email);
        var confirm = await identity.GetAsync(confirmationUrl);
        if (confirm.StatusCode != HttpStatusCode.Redirect
            || !confirm.Headers.Location!.OriginalString.StartsWith("/login", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The confirmation link failed: {(int)confirm.StatusCode} → {confirm.Headers.Location}");
        }

        var userId = System.Web.HttpUtility.ParseQueryString(new Uri(confirmationUrl).Query)["userId"]!;
        return Guid.Parse(userId);
    }

    /// <summary>
    /// Performs the full BFF login flow and returns a client carrying the BFF
    /// session cookie. The flow: BFF /login → Identity /connect/authorize → Identity
    /// /login (cookie + anti-forgery) → authorize redirect (code) → BFF /signin-oidc
    /// (exchanges code, stores tokens in Redis, sets session cookie).
    /// </summary>
    public static async Task<BffClient> LoginThroughBffAsync(ApiClient bff, string email, string password)
    {
        var client = NewClient(bff);
        var landing = await SignInAsync(client, email, password);
        if (landing != AppRoot)
        {
            client.Dispose();
            throw new SignInNotCompletedException(landing);
        }

        return client;
    }

    /// <summary>A client of a BFF, as a browser of one's own: cookies kept, no redirect followed by itself (the steps drive them).</summary>
    public static BffClient NewClient(ApiClient bff)
    {
        var client = new BffClient(TestHttp.Handler()) { BaseAddress = new Uri(bff.BaseUrl + "/") };
        client.DefaultRequestHeaders.Add("X-CSRF", "1");
        return client;
    }

    /// <summary>
    /// The start of a sign-in: the BFF's <c>/login</c>, then the Identity Service's authorize. Returns where the Identity
    /// Service sends the browser: its sign-in page, which asks for the password, while the browser holds no sign-in of
    /// its own there — or straight back to the BFF's <c>/signin-oidc</c> with a code while it does.
    /// </summary>
    public static async Task<Uri> AuthorizeAsync(BffClient client)
    {
        // 1. BFF /login → 302 to Identity /connect/authorize.
        var authorizeUrl = await RedirectOfAsync(client, client.GetAsync("/login"), "the BFF's /login");

        // 2. Follow the authorize redirect (against Identity) → 302 to Identity /login, or to the BFF with a code.
        return await RedirectOfAsync(client, client.GetAsync(authorizeUrl), "the authorize request");
    }

    /// <summary>Whether a redirect of the Identity Service leads to its sign-in page, which asks for the password.</summary>
    public static bool AsksForThePassword(Uri next) => next.AbsolutePath == SignInPagePath;

    /// <summary>Whether a redirect of the Identity Service leads straight back to the BFF with a code, asking nothing.</summary>
    public static bool SignsInWithoutAsking(Uri next) => next.AbsolutePath == SignInCallbackPath;

    /// <summary>
    /// A sign-in with the password, on the client's own cookies — the start (<see cref="AuthorizeAsync"/>), the Identity
    /// Service's sign-in page, the authorize again (the code) and the BFF's <c>/signin-oidc</c>. Returns where the BFF
    /// sends the browser at the end: <see cref="AppRoot"/>, or the root naming why the sign-in did not complete.
    /// </summary>
    public static async Task<string> SignInAsync(BffClient client, string email, string password)
    {
        var signInPage = await AuthorizeAsync(client);
        if (!AsksForThePassword(signInPage))
        {
            throw new InvalidOperationException($"The Identity Service did not ask for the password: it sent the browser to {signInPage}");
        }

        var identityLoginUrl = signInPage.ToString();

        // 3. GET Identity /login → obtain anti-forgery token + cookie.
        var loginPage = await client.GetAsync(identityLoginUrl);
        var antiforgery = Pkce.ExtractAntiforgeryToken(await loginPage.Content.ReadAsStringAsync());

        // 4. POST Identity /login (credentials + anti-forgery) → 302 back to authorize.
        // The returnUrl must be echoed back (it is the original authorize request, a local path),
        // otherwise the login endpoint redirects to the app instead of the authorize URL.
        var returnUrl = System.Web.HttpUtility.ParseQueryString(new Uri(identityLoginUrl).Query)["returnUrl"]!;
        var loginPost = await client.PostAsync(
            identityLoginUrl,
            new FormUrlEncodedContent(
            [
                new("email", email),
                new("password", password),
                new("returnUrl", returnUrl),
                new("__RequestVerificationToken", antiforgery)
            ]));

        // A refused sign-in (bad credentials, unconfirmed email, banned) answers the page again with a 400.
        if (loginPost.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Identity login failed: {(int)loginPost.StatusCode}");
        }

        // On success, Identity redirects to the authorize path echoed back via returnUrl — relative to the Identity
        // host. Resolved against the BFF's BaseAddress (as a naive GetAsync would) it would hit the BFF instead.
        var postLoginLocation = loginPost.Headers.Location!;
        var resolvedLocation = postLoginLocation.IsAbsoluteUri
            ? postLoginLocation
            : new Uri(new Uri(identityLoginUrl), postLoginLocation);

        // 5. Follow the redirect back to authorize → 302 to BFF /signin-oidc?code=...
        var authorize2 = await client.GetAsync(resolvedLocation);
        if (authorize2.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Authorize (post-login) did not redirect: {(int)authorize2.StatusCode}");
        }

        var signinUrl = authorize2.Headers.Location!.ToString();

        // 6. BFF /signin-oidc → exchanges code, stores tokens, sets session cookie → 302 to the app, or to the app naming
        //    why a refused sign-in did not complete.
        var signin = await client.GetAsync(signinUrl);
        if (signin.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException(
                $"BFF /signin-oidc failed: {(int)signin.StatusCode} {await signin.Content.ReadAsStringAsync()}");
        }

        return signin.Headers.Location!.OriginalString;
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
