namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>What the Identity Service's development sender writes: one file per address, holding the confirmation link.</summary>
public static class DevEmails
{
    private static readonly string Folder = Environment.GetEnvironmentVariable("E2E_DEV_EMAIL_DIR")
        ?? @"d:\_Projects\turn-based-game-platform\dev-emails";

    /// <summary>Waits for the link: the email goes through the outbox, the broker and a consumer first.</summary>
    public static async Task<string> ReadConfirmationLinkAsync(string email)
    {
        var path = Path.Combine(Folder, $"{email}.txt");
        for (var attempt = 0; attempt < 120; attempt++)
        {
            try
            {
                var link = File.Exists(path) ? (await File.ReadAllTextAsync(path)).Trim() : string.Empty;
                if (link.Length > 0)
                {
                    return link;
                }
            }
            catch (IOException)
            {
                // The sender is still writing it.
            }

            await Task.Delay(250);
        }

        throw new InvalidOperationException($"No confirmation link for {email} in {path}.");
    }
}
