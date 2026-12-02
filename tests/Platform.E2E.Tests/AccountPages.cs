using System.Net;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The Identity Service's own account pages as a person uses them, in a browser of their own — signed in there with the
/// password where a page asks for it — each emailed link read from the email provider's stub.
/// </summary>
public static class AccountPages
{
    private const string SignInPagePath = "/login";
    private const string ChangePasswordPath = "/account/password";
    private const string ChangeEmailPath = "/account/email";
    private const string ConfirmEmailChangePath = "/account/email/confirm";
    private const string ForgotPasswordPath = "/forgot-password";
    private const string ResetPasswordPath = "/reset-password";
    private const string EmailRevertPath = "/restore-email";
    private const string SecurityPagePath = "/account/security";
    private const string AskToAddPasskeyPath = "/account/security/passkeys/ask-to-add";
    private const string PasskeyCreationOptionsPath = "/account/security/passkeys/creation-options";
    private const string AddPasskeyPath = "/account/security/passkeys/add";
    private const string AskToRemovePasskeyPath = "/account/security/passkeys/ask-to-remove";
    private const string RemovePasskeyPath = "/account/security/passkeys/remove";

    /// <summary>
    /// How long a request of a passkey's link is asked again while the Identity Service refuses it: it sends one such email
    /// a minute per account.
    /// </summary>
    private static readonly TimeSpan PasskeyLinkWait = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan PasskeyLinkRetry = TimeSpan.FromSeconds(5);

    /// <summary>A browser of one's own at the Identity Service, signed in there with the password on its sign-in page.</summary>
    public static async Task<HttpClient> SignInHereAsync(ApiClient identity, string email, string password)
    {
        var browser = new HttpClient(TestHttp.Handler()) { BaseAddress = new Uri(identity.BaseUrl + "/") };
        try
        {
            await PageForms.EnsureRedirectAsync(
                await PageForms.SubmitAsync(browser, new Uri(browser.BaseAddress, SignInPagePath), SignInPagePath,
                    ("email", email), ("password", password)),
                "The sign-in at the Identity Service");
            return browser;
        }
        catch
        {
            browser.Dispose();
            throw;
        }
    }

    /// <summary>Whether the account's security page — which names its keys — names <paramref name="device"/>'s.</summary>
    public static async Task<bool> HoldsPasskeyAsync(HttpClient signedInHere, SoftwareAuthenticator device) =>
        (await signedInHere.GetStringAsync(SecurityPagePath)).Contains($"value=\"{device.Id}\"", StringComparison.Ordinal);

    /// <summary>
    /// Makes sure the account holds <paramref name="device"/>'s key: unless its security page names it, the page asks for a
    /// link, the emailed link's page fetches the options, the device makes the key and the page posts it. An account with
    /// admin rights that holds a key changes its keys only signed in with one of them — the page says so — so the local
    /// owner's first key must be this suite's.
    /// </summary>
    public static async Task EnsurePasskeyAsync(HttpClient signedInHere, string email, SoftwareAuthenticator device)
    {
        if (await HoldsPasskeyAsync(signedInHere, device))
        {
            return;
        }

        var link = await AskForLinkAsync(signedInHere, email, AskToAddPasskeyPath, AddPasskeyPath);
        var token = PageForms.QueryOf(link).Single(field => field.Name == "token").Value;
        var antiforgery = await PageForms.AntiforgeryOfAsync(signedInHere, link);
        var options = await PageForms.PostAsync(signedInHere, new Uri(link, PasskeyCreationOptionsPath), antiforgery, ("token", token));
        if (options.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"The new passkey's options failed: {(int)options.StatusCode}");
        }

        var credential = device.Create(await options.Content.ReadAsStringAsync(), PageForms.OriginOf(link));
        await PageForms.EnsureRedirectAsync(
            await PageForms.PostAsync(signedInHere, new Uri(link, AddPasskeyPath), antiforgery, ("token", token), ("credentialJson", credential)),
            "Adding the passkey");
    }

    /// <summary>Removes <paramref name="device"/>'s key by the emailed link: the security page asks for it, its page removes the key.</summary>
    public static async Task RemovePasskeyAsync(HttpClient signedInHere, string email, SoftwareAuthenticator device)
    {
        var link = await AskForLinkAsync(signedInHere, email, AskToRemovePasskeyPath, RemovePasskeyPath, ("id", device.Id));
        await PageForms.EnsureRedirectAsync(await PageForms.SubmitLinkAsync(signedInHere, link, RemovePasskeyPath), "Removing the passkey");
    }

    /// <summary>Changes the password on its page: the current one asked, then the new one.</summary>
    public static async Task ChangePasswordAsync(HttpClient signedInHere, string currentPassword, string newPassword) =>
        await PageForms.EnsureRedirectAsync(
            await PageForms.SubmitAsync(signedInHere, new Uri(signedInHere.BaseAddress!, ChangePasswordPath), ChangePasswordPath,
                ("currentPassword", currentPassword), ("newPassword", newPassword)),
            "The password change");

    /// <summary>
    /// Changes the e-mail address on its page — the current password asked — then confirms it on the page of the link sent to
    /// the new address, signed in to the same account.
    /// </summary>
    public static async Task ChangeEmailAsync(HttpClient signedInHere, string currentPassword, string newEmail)
    {
        var earlier = await EmailProviderStub.LinksAsync(newEmail, ConfirmEmailChangePath);
        await PageForms.EnsureRedirectAsync(
            await PageForms.SubmitAsync(signedInHere, new Uri(signedInHere.BaseAddress!, ChangeEmailPath), ChangeEmailPath,
                ("newEmail", newEmail), ("currentPassword", currentPassword)),
            "Asking to change the e-mail address");

        var link = new Uri(await EmailProviderStub.ReadLinkAsync(newEmail, ConfirmEmailChangePath, earlier));
        await PageForms.EnsureRedirectAsync(
            await PageForms.SubmitLinkAsync(signedInHere, link, ConfirmEmailChangePath), "Confirming the e-mail change");
    }

    /// <summary>
    /// Resets a forgotten password, as one who cannot sign in: "Forgot your password?" asks for the address, the emailed
    /// link's page takes the new password.
    /// </summary>
    public static async Task ResetPasswordAsync(ApiClient identity, string email, string newPassword)
    {
        using var browser = new HttpClient(TestHttp.Handler()) { BaseAddress = new Uri(identity.BaseUrl + "/") };
        var earlier = await EmailProviderStub.LinksAsync(email, ResetPasswordPath);
        await PageForms.EnsureRedirectAsync(
            await PageForms.SubmitAsync(browser, new Uri(browser.BaseAddress, ForgotPasswordPath), ForgotPasswordPath, ("email", email)),
            "Asking for a password reset");

        var link = new Uri(await EmailProviderStub.ReadLinkAsync(email, ResetPasswordPath, earlier));
        await PageForms.EnsureRedirectAsync(
            await PageForms.SubmitLinkAsync(browser, link, ResetPasswordPath, ("newPassword", newPassword)), "The password reset");
    }

    /// <summary>
    /// Takes an e-mail address back by the link of the notice its change sent there, with a new password — no sign-in asked:
    /// whoever changed the address may have changed the password too.
    /// </summary>
    public static async Task TakeEmailBackAsync(string previousEmail, string newPassword)
    {
        using var browser = new HttpClient(TestHttp.Handler());
        var link = new Uri(await EmailProviderStub.ReadLinkAsync(previousEmail, EmailRevertPath));
        await PageForms.EnsureRedirectAsync(
            await PageForms.SubmitLinkAsync(browser, link, EmailRevertPath, ("newPassword", newPassword)), "Taking the address back");
    }

    /// <summary>
    /// Asks the security page for a passkey's link — again while the Identity Service refuses it within its email cooldown —
    /// and returns the new link it emailed.
    /// </summary>
    private static async Task<Uri> AskForLinkAsync(
        HttpClient signedInHere, string email, string askPath, string linkPath, params (string Name, string Value)[] fields)
    {
        var earlier = await EmailProviderStub.LinksAsync(email, linkPath);
        var securityPage = new Uri(signedInHere.BaseAddress!, SecurityPagePath);
        var deadline = DateTime.UtcNow + PasskeyLinkWait;
        HttpResponseMessage asked;
        while ((asked = await PageForms.SubmitAsync(signedInHere, securityPage, askPath, fields)).StatusCode != HttpStatusCode.Redirect
            && DateTime.UtcNow < deadline)
        {
            await Task.Delay(PasskeyLinkRetry);
        }

        await PageForms.EnsureRedirectAsync(asked, $"Asking for a passkey's link for {email}");
        return new Uri(await EmailProviderStub.ReadLinkAsync(email, linkPath, earlier));
    }
}
