using System.Net.Sockets;
using System.Text;
using ServerSC2.ServerAppAdapter;

namespace ServerSC2.ContractChecks;

internal static class Sc2JoinGameWebSocketProxyContractChecks
{
    public static void Run()
    {
        RejectsMalformedHandshake();
        CancelsPendingAccept();
    }

    private static void RejectsMalformedHandshake()
    {
        var proxy = Sc2JoinGameWebSocketProxy.Start(1);
        using var client = new TcpClient();
        client.Connect("127.0.0.1", proxy.Port);
        using var stream = client.GetStream();
        var request = Encoding.ASCII.GetBytes(
            "GET /wrong-path HTTP/1.1\r\n" +
            "Host: 127.0.0.1\r\n" +
            "Upgrade: websocket\r\n" +
            "Connection: Upgrade\r\n" +
            "Sec-WebSocket-Version: 13\r\n" +
            "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n\r\n");
        stream.Write(request);

        try
        {
            proxy.PlayerId.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
            throw new InvalidOperationException("Malformed handshake unexpectedly produced a player identity.");
        }
        catch (InvalidDataException exception) when (exception.Message.Contains("unsupported SC2API path", StringComparison.Ordinal))
        {
        }
        finally
        {
            proxy.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void CancelsPendingAccept()
    {
        var proxy = Sc2JoinGameWebSocketProxy.Start(1);
        var playerId = proxy.PlayerId;
        proxy.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();

        try
        {
            playerId.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
            throw new InvalidOperationException("Disposal unexpectedly produced a player identity.");
        }
        catch (OperationCanceledException)
        {
        }
    }
}
