using System.Net.Http.Json;
using FluentAssertions;
using NUnit.Framework;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>Two players talk through the User BFF; a deleted message disappears for both, and an admin still sees it.</summary>
[TestFixture]
public sealed class ChatDialogScenarioTests : ScenarioBase
{
    [Test]
    public async Task TwoPlayers_ExchangeAMessage_AndADeletedOneIsHiddenFromThem()
    {
        TestLog.Scenario("chat-dialog");

        TestLog.Step(1, 5, "register alice, bob and an admin, and sign them in");
        var aliceEmail = $"alice-{RunId}@test.com";
        var bobEmail = $"bob-{RunId}@test.com";
        await RegisterPlayerAsync(aliceEmail, "alice");
        var bobId = await RegisterPlayerAsync(bobEmail, "bob");
        var adminEmail = await RegisterAdminAsync("admin");
        using var alice = await LoginAsync(aliceEmail);
        using var bob = await LoginAsync(bobEmail);
        using var admin = await LoginAdminAsync(adminEmail);

        TestLog.Step(2, 5, "alice writes to bob");
        var conversationId = await StartConversationAsync(alice, bobId);
        var messages = $"/api/conversations/{conversationId}/messages";
        await EnsureOkAsync(await alice.PostAsJsonAsync(messages, new { body = "Hello Bob!" }));

        TestLog.Step(3, 5, "bob reads it back");
        var message = (await ReadOkAsync<Page<MessageView>>(await bob.GetAsync(messages))).Items.Should().ContainSingle().Subject;
        message.Body.Should().Be("Hello Bob!");

        TestLog.Step(4, 5, "alice deletes it, and neither of them sees it");
        await EnsureOkAsync(await alice.DeleteAsync($"{messages}/{message.Id}"));
        (await ReadOkAsync<Page<MessageView>>(await alice.GetAsync(messages))).Items.Should().BeEmpty();
        (await ReadOkAsync<Page<MessageView>>(await bob.GetAsync(messages))).Items.Should().BeEmpty();

        TestLog.Step(5, 5, "the admin still sees it, marked deleted");
        var monitored = await ReadOkAsync<Page<MessageView>>(await admin.GetAsync($"/api/admin/conversations/{conversationId}/messages"));
        monitored.Items.Should().ContainSingle().Which.IsDeleted.Should().BeTrue();
    }

    private sealed record MessageView(Guid Id, string Body, bool IsDeleted);
}
