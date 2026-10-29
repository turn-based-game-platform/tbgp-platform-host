using System.Text.Json;
using Npgsql;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Direct database access for test fixture setup (NOT cheating — this is standard
/// test-environment preparation): confirm a user's email directly (the email
/// confirmation flow itself is covered by identity's own integration tests), and
/// seed the Admin role.
/// </summary>
public static class Db
{
    public static async Task<T> WithConnectionAsync<T>(string connectionString, Func<NpgsqlConnection, Task<T>> action)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        return await action(conn);
    }

    /// <summary>
    /// Reads the confirmation URL written by the dev file-based email sender for the
    /// given email. The sender writes one file per email ({email}.txt) into the
    /// DevEmail:OutputPath directory.
    /// </summary>
    public static async Task<string> ReadLatestConfirmationUrlAsync(string identityConnectionString, string email)
    {
        var directory = Environment.GetEnvironmentVariable("E2E_DEV_EMAIL_DIR")
            ?? @"d:\_Projects\turn-based-game-platform\dev-emails";
        var path = Path.Combine(directory, $"{email}.txt");

        // Poll briefly: the email is written asynchronously via outbox → RabbitMQ →
        // consumer, so it may not be on disk immediately after register returns.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (File.Exists(path))
            {
                return (await File.ReadAllTextAsync(path)).Trim();
            }
            await Task.Delay(250);
        }

        throw new InvalidOperationException($"No confirmation URL found for {email} in {path}.");
    }

    /// <summary>
    /// Resolves the PlayerProfile.Id (the identifier used by player-facing and admin
    /// routes, e.g. <c>/players/{id}/ban</c>) for a given Identity UserId (the
    /// identifier the confirmation link carries). These are distinct GUIDs.
    /// </summary>
    public static Task<Guid> GetPlayerProfileIdAsync(string identityConnectionString, Guid userId)
    {
        return WithConnectionAsync(identityConnectionString, async conn =>
        {
            await using var cmd = new NpgsqlCommand(
                """SELECT "Id" FROM "player_profiles" WHERE "UserId" = @userId""", conn);
            cmd.Parameters.AddWithValue("userId", userId);
            var result = await cmd.ExecuteScalarAsync();
            if (result is null)
            {
                throw new InvalidOperationException($"No PlayerProfile found for UserId {userId}.");
            }
            return (Guid)result;
        });
    }

    /// <summary>Assigns the Admin role to a user (role created if missing).</summary>
    public static async Task SeedAdminRoleAsync(string identityConnectionString, Guid userId)
    {
        await WithConnectionAsync(identityConnectionString, async conn =>
        {
            // Ensure the Admin role exists.
            await using (var roleCmd = new NpgsqlCommand(
                """
                INSERT INTO "AspNetRoles" ("Id", "Name", "NormalizedName", "ConcurrencyStamp")
                SELECT @roleId, 'Admin', 'ADMIN', @token
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetRoles" WHERE "NormalizedName" = 'ADMIN')
                """, conn))
            {
                roleCmd.Parameters.AddWithValue("roleId", Guid.CreateVersion7());
                roleCmd.Parameters.AddWithValue("token", Guid.NewGuid().ToString());
                await roleCmd.ExecuteNonQueryAsync();
            }

            // Link the user to the Admin role.
            await using var linkCmd = new NpgsqlCommand(
                """
                INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
                SELECT @userId, "Id" FROM "AspNetRoles" WHERE "NormalizedName" = 'ADMIN'
                ON CONFLICT DO NOTHING
                """, conn);
            linkCmd.Parameters.AddWithValue("userId", userId);
            await linkCmd.ExecuteNonQueryAsync();
            return true;
        });
    }
}
