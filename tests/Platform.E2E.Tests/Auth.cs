using System.Net;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Auth helpers for the E2E suite. Two flows:
///   - RegisterAndConfirmAsync: register on the Identity Service's page + open the link of the email it sent.
///   - LoginThroughBffAsync: full BFF login (Authorization Code + PKCE via the BFF),
///     returning an HttpClient that carries the BFF session cookie. This is the only
///     way to call proxied endpoints, since the BFF propagates the token from its
///     Redis session (not from a client-supplied Bearer header).
/// </summary>
public static class Auth
{
    public const string ClientId = "user-bff";
    public const string ClientSecret = "dev-secret-change-me";
    public const string RedirectUri = "http://localhost:5200/signin-oidc";

    /// <summary>
    /// Registers a user on the Identity Service's registration page and confirms their email by opening the
    /// link that the dev file-based email sender wrote, as a browser would. This exercises the full path:
    /// register page → outbox → RabbitMQ → consumer → dev sender → file → the link (GET) → sign-in page.
    /// Returns the userId (the link carries it).
    /// </summary>
    public static async Task<Guid> RegisterAndConfirmAsync(
        ApiClient identity, string identityDb, string email, string password, string displayName)
    {
        // The page first: it sets the anti-forgery cookie and carries the token its form must post back.
        var page = await identity.GetAsync("/register");
        var antiforgery = Pkce.ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());

        var register = await identity.PostFormAsync("/register",
        [
            new("email", email),
            new("password", password),
            new("displayName", displayName),
            new("__RequestVerificationToken", antiforgery)
        ]);
        if (register.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Register failed: {(int)register.StatusCode}");
        }

        // The link points at the Identity Service's own confirmation page; it confirms and leads on to sign-in.
        var confirmationUrl = await Db.ReadLatestConfirmationUrlAsync(identityDb, email);
        var confirm = await identity.GetAsync(confirmationUrl);
        if (confirm.StatusCode != HttpStatusCode.Redirect
            || !confirm.Headers.Location!.OriginalString.StartsWith("/login?confirmed=true", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The confirmation link failed: {(int)confirm.StatusCode} → {confirm.Headers.Location}");
        }

        var userId = System.Web.HttpUtility.ParseQueryString(new Uri(confirmationUrl).Query)["userId"]!;
        return Guid.Parse(userId);
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";

    /// <summary>
    /// Performs the full BFF login flow and returns an HttpClient carrying the BFF
    /// session cookie. The flow: BFF /login → Identity /connect/authorize → Identity
    /// /login (cookie + anti-forgery) → authorize redirect (code) → BFF /signin-oidc
    /// (exchanges code, stores tokens in Redis, sets session cookie).
    /// </summary>
    public static async Task<HttpClient> LoginThroughBffAsync(
        ApiClient identity, ApiClient bff, string email, string password)
    {
        // A cookie-aware client that does NOT auto-follow redirects (we drive the flow).
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true };
        var client = new HttpClient(handler) { BaseAddress = new Uri(bff.BaseUrl + "/") };

        // 1. BFF /login → 302 to Identity /connect/authorize.
        var login = await client.GetAsync("/login");
        if (login.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"BFF /login did not redirect: {(int)login.StatusCode}");
        }

        var authorizeUrl = login.Headers.Location!.ToString();

        // 2. Follow the authorize redirect (against Identity) → 302 to Identity /login.
        var authorize = await client.GetAsync(authorizeUrl);
        if (authorize.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Authorize did not redirect to login: {(int)authorize.StatusCode}");
        }

        var identityLoginUrl = authorize.Headers.Location!.ToString();

        // 3. GET Identity /login → obtain anti-forgery token + cookie.
        var loginPage = await client.GetAsync(identityLoginUrl);
        var html = await loginPage.Content.ReadAsStringAsync();
        TestLog.Logger.Information(
            "    [login step 3] status={Status} url={Url} html={Html}",
            (int)loginPage.StatusCode, identityLoginUrl, Truncate(html, 500));
        var antiforgery = Pkce.ExtractAntiforgeryToken(html);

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

        // 6. BFF /signin-oidc → exchanges code, stores tokens, sets session cookie → 302 /.
        var signin = await client.GetAsync(signinUrl);
        if (signin.StatusCode != HttpStatusCode.Redirect)
        {
            var signinBody = await signin.Content.ReadAsStringAsync();
            TestLog.Logger.Information(
                "    [signin step 6] status={Status} url={Url} body={Body}",
                (int)signin.StatusCode, signinUrl, Truncate(signinBody, 500));
            throw new InvalidOperationException($"BFF /signin-oidc failed: {(int)signin.StatusCode}");
        }

        return client;
    }
}
