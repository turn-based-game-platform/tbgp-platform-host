using System.Net;
using System.Net.Sockets;

namespace TurnBasedGame.Platform.E2E.Tests;

/// <summary>
/// The suite's HTTP handler. A name under <c>.localhost</c> — the platform's hosts in its compose release,
/// <c>auth.localhost</c> and <c>admin.localhost</c> — is this machine's loopback, as a browser takes it (RFC 6761); the
/// system resolver of Windows does not know such a name, so the handler connects to the loopback itself. Any other name
/// is resolved as usual. No proxy: the suite talks to this machine only.
/// </summary>
public static class TestHttp
{
    public static SocketsHttpHandler Handler(CookieContainer? cookies = null) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = true,
        CookieContainer = cookies ?? new CookieContainer(),
        UseProxy = false,
        ConnectCallback = ConnectAsync
    };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            if (context.DnsEndPoint.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            {
                await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, context.DnsEndPoint.Port), ct);
            }
            else
            {
                await socket.ConnectAsync(context.DnsEndPoint, ct);
            }

            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
