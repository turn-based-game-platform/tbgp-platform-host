using System.Net;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The forms of the Identity Service's pages, as a browser posts them: each with its page's anti-forgery token, naming the
/// page's origin — a passkey's ceremony is bound to it.
/// </summary>
public static class PageForms
{
    /// <summary>A page's anti-forgery token: opening the page sets the cookie its forms are checked against.</summary>
    public static async Task<string> AntiforgeryOfAsync(HttpClient browser, Uri page) =>
        Pkce.ExtractAntiforgeryToken(await browser.GetStringAsync(page));

    /// <summary>Opens <paramref name="page"/>, then posts its form to <paramref name="action"/> with the fields.</summary>
    public static async Task<HttpResponseMessage> SubmitAsync(
        HttpClient browser, Uri page, string action, params (string Name, string Value)[] fields) =>
        await PostAsync(browser, new Uri(page, action), await AntiforgeryOfAsync(browser, page), fields);

    /// <summary>
    /// Opens the page an emailed link leads to, then posts its form to <paramref name="action"/>: what the link carried (its
    /// query, which the page keeps in its form) and the fields.
    /// </summary>
    public static Task<HttpResponseMessage> SubmitLinkAsync(
        HttpClient browser, Uri link, string action, params (string Name, string Value)[] fields) =>
        SubmitAsync(browser, link, action, [.. QueryOf(link), .. fields]);

    /// <summary>Posts a form to <paramref name="action"/> with the anti-forgery token of its page.</summary>
    public static async Task<HttpResponseMessage> PostAsync(
        HttpClient browser, Uri action, string antiforgery, params (string Name, string Value)[] fields)
    {
        using var post = new HttpRequestMessage(HttpMethod.Post, action)
        {
            Content = new FormUrlEncodedContent(fields
                .Select(field => KeyValuePair.Create(field.Name, field.Value))
                .Append(KeyValuePair.Create("__RequestVerificationToken", antiforgery))),
            Headers = { { "Origin", OriginOf(action) } }
        };
        return await browser.SendAsync(post);
    }

    /// <summary>
    /// A form that went through: its answer is a redirect. A refused one answers its page again, naming why, which the
    /// failure quotes.
    /// </summary>
    public static async Task EnsureRedirectAsync(HttpResponseMessage answer, string what)
    {
        if (answer.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"{what} failed: {(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
        }
    }

    /// <summary>A page's origin as a browser names it: its scheme, host and port.</summary>
    public static string OriginOf(Uri page) => page.GetLeftPart(UriPartial.Authority);

    /// <summary>A link's query, name by name.</summary>
    public static (string Name, string Value)[] QueryOf(Uri link)
    {
        var query = System.Web.HttpUtility.ParseQueryString(link.Query);
        return [.. query.AllKeys.OfType<string>().Select(name => (name, query[name]!))];
    }
}
