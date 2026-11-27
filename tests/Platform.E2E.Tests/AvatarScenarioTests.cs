using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// A player uploads an avatar through the User BFF, and another player's page shows it as an <c>&lt;img&gt;</c> reads
/// it: with the session cookie and nothing else, no CSRF header. The answer is an image a browser keeps for good at its
/// version; without a session there is none.
/// </summary>
[TestFixture]
public sealed class AvatarScenarioTests : ScenarioBase
{
    // A 1×1 PNG: the smallest picture the Identity Service accepts; it is encoded anew in each size.
    private static readonly byte[] Picture = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    // An upload takes the largest picture and room for its form — the Identity Service's limit, which the User BFF
    // lets through; the rest of the API takes a far smaller body.
    private const int LargestPicture = 512 * 1024;
    private const int UploadLimit = LargestPicture + (16 * 1024);

    [Test]
    public async Task APlayersAvatar_ShouldReachAnotherPlayersImg_AndStayInTheBrowser()
    {
        TestLog.Scenario("avatar");

        TestLog.Step(1, 4, "register alice and bob, and sign them in");
        var aliceEmail = $"alice-{RunId}@test.com";
        var bobEmail = $"bob-{RunId}@test.com";
        await RegisterPlayerAsync(aliceEmail, "alice");
        await RegisterPlayerAsync(bobEmail, "bob");
        using var alice = await LoginAsync(aliceEmail);
        using var bob = await LoginAsync(bobEmail);

        TestLog.Step(2, 4, "alice uploads a picture");
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Picture);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", "me.png");
        var version = (await ReadOkAsync<AvatarUploaded>(await alice.PutAsync("/api/players/me/avatar", form))).AvatarVersion;

        TestLog.Step(3, 4, "bob finds the version in alice's profile, and his page reads the avatar with its cookie alone");
        var aliceId = (await ReadOkAsync<ProfileView>(await alice.GetAsync("/api/players/me"))).Id;
        (await ReadOkAsync<ProfileView>(await bob.GetAsync($"/api/players/{aliceId}"))).AvatarVersion.Should().Be(version);
        var avatar = $"/avatars/{aliceId}?size=128&v={version}";
        using var img = ImgOf(bob);
        var response = await img.GetAsync(avatar);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, Encoding.UTF8.GetString(bytes));
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
        Encoding.ASCII.GetString(bytes, 8, 4).Should().Be("WEBP");
        response.Headers.CacheControl!.Private.Should().BeTrue();
        response.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromDays(365));
        response.Headers.CacheControl.Extensions.Should().Contain(directive => directive.Name == "immutable");

        TestLog.Step(4, 4, "without a session there is no avatar");
        using var stranger = new HttpClient(TestHttp.Handler()) { BaseAddress = new Uri(TestConfig.UserBffBaseUrl) };
        (await stranger.GetAsync(avatar)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task AnUpload_ShouldPassTheBff_UpToTheIdentityServicesLimit_AndNoFurther()
    {
        TestLog.Scenario("avatar size");

        TestLog.Step(1, 3, "register carol and sign her in");
        var email = $"carol-{RunId}@test.com";
        await RegisterPlayerAsync(email, "carol");
        using var carol = await LoginAsync(email);

        TestLog.Step(2, 3, "the largest picture's bytes pass the BFF and reach the Identity Service, which finds no picture");
        using var atLimit = Upload(LargestPicture);
        var reached = await carol.PutAsync("/api/players/me/avatar", atLimit);
        var refusal = await reached.Content.ReadAsStringAsync();
        reached.StatusCode.Should().Be(HttpStatusCode.BadRequest, refusal);
        refusal.Should().Contain("Avatar.NotAnImage");

        TestLog.Step(3, 3, "a body past the limit is refused as too large");
        using var pastLimit = Upload(UploadLimit);
        var refused = await carol.PutAsync("/api/players/me/avatar", pastLimit);
        var problem = await refused.Content.ReadAsStringAsync();
        refused.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge, problem);
        problem.Should().Contain("General.PayloadTooLarge");
    }

    // The app's form with a file of the given size, whose bytes are no picture.
    private static MultipartFormDataContent Upload(int bytes)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(new byte[bytes]);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", "me.png");
        return form;
    }

    // What an <img> sends: the session cookie, and no header of its own.
    private static HttpClient ImgOf(BffClient player) =>
        new(TestHttp.Handler(player.Cookies))
        {
            BaseAddress = player.BaseAddress
        };

    private sealed record AvatarUploaded(string AvatarVersion);

    private sealed record ProfileView(Guid Id, string? AvatarVersion);
}
