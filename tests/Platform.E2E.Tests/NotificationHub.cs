using System.Net.WebSockets;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// A connection to the notification hub through a BFF, on a signed-in client's session cookie, as the app holds one.
/// Every request of it, the WebSocket's included, goes through the suite's HTTP handler: the release's <c>.localhost</c>
/// names are this machine's loopback. The platform may close it; it is never re-opened by itself.
/// </summary>
public sealed class NotificationHub : IAsyncDisposable
{
    private readonly HttpMessageInvoker _webSocketInvoker;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private NotificationHub(ApiClient bff, BffClient client)
    {
        _webSocketInvoker = new HttpMessageInvoker(TestHttp.Handler(client.Cookies));
        Connection = new HubConnectionBuilder()
            .WithUrl(new Uri($"{bff.BaseUrl}/hubs/notifications"), options =>
            {
                options.HttpMessageHandlerFactory = _ => TestHttp.Handler(client.Cookies);
                options.WebSocketFactory = ConnectWebSocketAsync;
            })
            .Build();
        Connection.Closed += _ =>
        {
            _closed.TrySetResult();
            return Task.CompletedTask;
        };
    }

    /// <summary>The connection: its pushes are subscribed to before it starts.</summary>
    public HubConnection Connection { get; }

    /// <summary>Completes once the connection is closed while the test holds it — by the platform.</summary>
    public Task Closed => _closed.Task;

    /// <summary>A connection of the client's session through the BFF, not started yet.</summary>
    public static NotificationHub Of(ApiClient bff, BffClient client) => new(bff, client);

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
        _webSocketInvoker.Dispose();
    }

    private async ValueTask<WebSocket> ConnectWebSocketAsync(WebSocketConnectionContext context, CancellationToken ct)
    {
        var socket = new ClientWebSocket();
        try
        {
            await socket.ConnectAsync(context.Uri, _webSocketInvoker, ct);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
