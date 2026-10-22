using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Thin HTTP client wrapper that logs every request/response so failures are
/// traceable. Follows redirects manually where needed (login flow).
/// </summary>
public sealed class ApiClient
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public ApiClient(string baseUrl)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = true
        })
        {
            BaseAddress = new Uri(_baseUrl + "/"),
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public string BaseUrl => _baseUrl;

    public async Task<HttpResponseMessage> GetAsync(string path)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        return await SendAsync(req);
    }

    public async Task<HttpResponseMessage> PostJsonAsync(string path, object body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body)
        };
        return await SendAsync(req);
    }

    public async Task<HttpResponseMessage> PostFormAsync(string path, IEnumerable<KeyValuePair<string, string>> form)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new FormUrlEncodedContent(form)
        };
        return await SendAsync(req);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req)
    {
        var response = await _http.SendAsync(req);
        var body = await response.Content.ReadAsStringAsync();
        TestLog.Logger.Information(
            "    HTTP {Method} {Path} → {Status}{Body}",
            req.Method, req.RequestUri!.PathAndQuery, (int)response.StatusCode,
            string.IsNullOrWhiteSpace(body) ? "" : $" | {Truncate(body, 300)}");
        return response;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}

/// <summary>Helpers for the Authorization Code + PKCE flow against the Identity Service.</summary>
public static class Pkce
{
    public static (string Verifier, string Challenge) Generate()
    {
        var verifier = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var challengeBytes = System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        var challenge = Convert.ToBase64String(challengeBytes)
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (verifier, challenge);
    }

    public static string ExtractCode(string redirectLocation)
    {
        var uri = new Uri(redirectLocation);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        return query["code"]!;
    }

    public static string ExtractAntiforgeryToken(string html)
    {
        const string marker = "name=\"__RequestVerificationToken\" value=\"";
        var start = html.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new InvalidOperationException("Anti-forgery token not found in login form.");
        }

        start += marker.Length;
        var end = html.IndexOf('"', start);
        return html[start..end];
    }
}

public sealed record TokenResponse(string access_token, string? refresh_token);
public sealed record RegisterResponse(Guid userId);
