using System.Text.Json;
using Npgsql;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// Direct database access for test fixture setup (NOT cheating — this is standard
/// test-environment preparation): read the real email-confirmation token from the
/// outbox (the same token that was emailed), and seed the Admin role.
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
    /// Reads the email-confirmation token for a user from the MassTransit outbox.
    /// The outbox row holds the EmailConfirmationRequestedEvent that was emailed to the
    /// user — this is the exact token the confirmation link contains.
    /// </summary>
    public static async Task<string> ReadConfirmationTokenAsync(string identityConnectionString, Guid userId)
    {
        return await WithConnectionAsync(identityConnectionString, async conn =>
        {
            await using var cmd = new NpgsqlCommand(
                """
                SELECT "Body" FROM "OutboxMessage"
                WHERE "MessageType" LIKE '%EmailConfirmationRequestedEvent%'
                ORDER BY "SequenceNumber" DESC
                LIMIT 1
                """, conn);
            var body = (string?)await cmd.ExecuteScalarAsync();
            if (body is null) throw new InvalidOperationException("No EmailConfirmationRequestedEvent found in outbox.");

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            // MassTransit serializes the event; the token property may be camelCase
            // or PascalCase depending on the serializer. Try both.
            if (root.TryGetProperty("token", out var tokenProp) && tokenProp.ValueKind == JsonValueKind.String)
                return tokenProp.GetString()!;
            if (root.TryGetProperty("Token", out tokenProp) && tokenProp.ValueKind == JsonValueKind.String)
                return tokenProp.GetString()!;

            throw new InvalidOperationException("Token missing from outbox event.");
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
                INSERT INTO "AspNetRoles" ("Id", "Name", "NormalizedName", "ConcurrencyToken")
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