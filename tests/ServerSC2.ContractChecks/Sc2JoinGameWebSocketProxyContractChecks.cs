using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using ServerSC2.ServerAppAdapter;

namespace ServerSC2.ContractChecks;

internal static class Sc2JoinGameWebSocketProxyContractChecks
{
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    public static void Run()
    {
        RejectsMalformedHandshake();
        CancelsPendingAccept();
        UpstreamDisconnectBeforeJoinGameFaultsIdentity();
        CreateGameProtocolSerializesTwoParticipants();
        CreateGameProtocolRejectsUnacknowledgedAndFailedResponses();
        HostCreatesGameBeforeForwardingRunnerJoin();
    }

    private static void CreateGameProtocolSerializesTwoParticipants()
    {
        var request = Sc2CreateGameProtocol.CreateRequest("/maps/test.SC2Map");
        var expected = Convert.FromHexString(
            "0A1D0A130A112F6D6170732F746573742E5343324D61701A0208011A020801");
        if (!request.AsSpan().SequenceEqual(expected))
            throw new InvalidOperationException("CreateGame protobuf did not encode the trusted map and exactly two participants.");
    }

    private static void CreateGameProtocolRejectsUnacknowledgedAndFailedResponses()
    {
        Sc2CreateGameProtocol.ValidateCreateGameResponse(new byte[] { 0x0A, 0x00 });

        try
        {
            Sc2CreateGameProtocol.ValidateCreateGameResponse(new byte[] { 0x12, 0x00 });
            throw new InvalidOperationException("A JoinGame response was accepted as a CreateGame acknowledgement.");
        }
        catch (InvalidDataException exception) when (exception.Message.Contains("did not acknowledge", StringComparison.Ordinal))
        {
        }

        try
        {
            Sc2CreateGameProtocol.ValidateCreateGameResponse(
                new byte[] { 0x0A, 0x06, 0x08, 0x08, 0x12, 0x02, (byte)'n', (byte)'o' });
            throw new InvalidOperationException("A failed CreateGame response was accepted.");
        }
        catch (InvalidDataException exception) when (exception.Message.Contains("protocol error 8", StringComparison.Ordinal))
        {
        }
    }

    private static void HostCreatesGameBeforeForwardingRunnerJoin() =>
        HostCreatesGameBeforeForwardingRunnerJoinAsync().GetAwaiter().GetResult();

    private static async Task HostCreatesGameBeforeForwardingRunnerJoinAsync()
    {
        const string mapPath = "/trusted/maps/ladder.SC2Map";
        var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var proxy = Sc2JoinGameWebSocketProxy.Start(upstreamPort, mapPath);
        using var runner = new TcpClient();

        try
        {
            await runner.ConnectAsync(IPAddress.Loopback, proxy.Port).WaitAsync(TimeSpan.FromSeconds(2));
            await using var runnerStream = runner.GetStream();
            await runnerStream.WriteAsync(Encoding.ASCII.GetBytes(
                "GET /sc2api HTTP/1.1\\r\\n" +
                "Host: 127.0.0.1\\r\\n" +
                "Upgrade: websocket\\r\\n" +
                "Connection: Upgrade\\r\\n" +
                "Sec-WebSocket-Version: 13\\r\\n" +
                "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\\r\\n\\r\\n"));
            var runnerHandshake = await ReadHttpHeadersAsync(runnerStream)
                .WaitAsync(TimeSpan.FromSeconds(2));
            if (!runnerHandshake.StartsWith("HTTP/1.1 101", StringComparison.Ordinal))
                throw new InvalidOperationException("The host relay did not complete the runner WebSocket handshake.");

            using var upstream = await upstreamListener.AcceptTcpClientAsync()
                .WaitAsync(TimeSpan.FromSeconds(2));
            await using var upstreamStream = upstream.GetStream();
            var upstreamRequest = await ReadHttpHeadersAsync(upstreamStream)
                .WaitAsync(TimeSpan.FromSeconds(2));
            var keyLine = upstreamRequest.Split("\\r\\n", StringSplitOptions.RemoveEmptyEntries)
                .Single(line => line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase));
            var key = keyLine[(keyLine.IndexOf(':') + 1)..].Trim();
            var accept = Convert.ToBase64String(SHA1.HashData(
                Encoding.ASCII.GetBytes(key + WebSocketGuid)));
            await upstreamStream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\\r\\n" +
                "Upgrade: websocket\\r\\n" +
                "Connection: Upgrade\\r\\n" +
                $"Sec-WebSocket-Accept: {accept}\\r\\n\\r\\n"));

            var frame = await ReadClientWebSocketFrameAsync(upstreamStream)
                .WaitAsync(TimeSpan.FromSeconds(2));
            if (frame.Opcode != 2 ||
                !frame.Payload.AsSpan().SequenceEqual(Sc2CreateGameProtocol.CreateRequest(mapPath)))
                throw new InvalidOperationException("The host did not send the expected binary CreateGame request before starting the relay.");

            await upstreamStream.WriteAsync(new byte[] { 0x82, 0x02, 0x0A, 0x00 });
            await proxy.GameCreated.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            upstreamListener.Stop();
            await proxy.DisposeAsync();
        }
    }

    private static async Task<(byte Opcode, byte[] Payload)> ReadClientWebSocketFrameAsync(NetworkStream stream)
    {
        var header = await ReadExactlyAsync(stream, 2);
        var opcode = (byte)(header[0] & 0x0f);
        var masked = (header[1] & 0x80) != 0;
        ulong length = (uint)(header[1] & 0x7f);
        if (length == 126)
        {
            var extendedLength = await ReadExactlyAsync(stream, 2);
            length = (uint)(extendedLength[0] << 8 | extendedLength[1]);
        }
        else if (length == 127)
            throw new InvalidDataException("Test CreateGame frame unexpectedly exceeded the short-frame boundary.");

        if (!masked || length > 1024 * 1024)
            throw new InvalidDataException("Upstream ClientWebSocket frame did not use a bounded client mask.");

        var mask = await ReadExactlyAsync(stream, 4);
        var payload = await ReadExactlyAsync(stream, checked((int)length));
        for (var index = 0; index < payload.Length; index++)
            payload[index] ^= mask[index % 4];
        return (opcode, payload);
    }

    private static async Task<byte[]> ReadExactlyAsync(NetworkStream stream, int count)
    {
        var bytes = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(offset, count - offset));
            if (read == 0)
                throw new EndOfStreamException("WebSocket frame ended unexpectedly.");
            offset += read;
        }
        return bytes;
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

    private static void UpstreamDisconnectBeforeJoinGameFaultsIdentity() =>
        UpstreamDisconnectBeforeJoinGameFaultsIdentityAsync().GetAwaiter().GetResult();

    private static async Task UpstreamDisconnectBeforeJoinGameFaultsIdentityAsync()
    {
        var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var proxy = Sc2JoinGameWebSocketProxy.Start(upstreamPort);
        using var runner = new TcpClient();

        try
        {
            await runner.ConnectAsync(IPAddress.Loopback, proxy.Port).WaitAsync(TimeSpan.FromSeconds(2));
            await using var runnerStream = runner.GetStream();
            await runnerStream.WriteAsync(Encoding.ASCII.GetBytes(
                "GET /sc2api HTTP/1.1\r\n" +
                "Host: 127.0.0.1\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Version: 13\r\n" +
                "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n\r\n"));

            using var upstream = await upstreamListener.AcceptTcpClientAsync()
                .WaitAsync(TimeSpan.FromSeconds(2));
            await using var upstreamStream = upstream.GetStream();
            var upstreamRequest = await ReadHttpHeadersAsync(upstreamStream)
                .WaitAsync(TimeSpan.FromSeconds(2));
            var keyLine = upstreamRequest.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
                .Single(line => line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase));
            var key = keyLine[(keyLine.IndexOf(':') + 1)..].Trim();
            var accept = Convert.ToBase64String(SHA1.HashData(
                Encoding.ASCII.GetBytes(key + WebSocketGuid)));
            await upstreamStream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                $"Sec-WebSocket-Accept: {accept}\r\n\r\n"));

            // Close the SC2 side immediately after a valid upgrade, before any JoinGame response.
            upstream.Close();

            try
            {
                await proxy.PlayerId.WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (Exception)
            {
                // The contract is that an upstream disconnect cannot yield a trusted player ID.
            }

            if (!proxy.PlayerId.IsFaulted)
                throw new InvalidOperationException(
                    "Upstream disconnect before JoinGame did not fault the host-observed player identity.");
        }
        finally
        {
            upstreamListener.Stop();
            await proxy.DisposeAsync();
        }
    }

    private static async Task<string> ReadHttpHeadersAsync(NetworkStream stream)
    {
        var bytes = new List<byte>();
        var oneByte = new byte[1];
        while (bytes.Count < 16 * 1024)
        {
            var read = await stream.ReadAsync(oneByte);
            if (read == 0)
                throw new EndOfStreamException("Upstream closed before completing its WebSocket handshake.");
            bytes.Add(oneByte[0]);
            var count = bytes.Count;
            if (count >= 4 &&
                bytes[count - 4] == 13 && bytes[count - 3] == 10 &&
                bytes[count - 2] == 13 && bytes[count - 1] == 10)
                return Encoding.ASCII.GetString(bytes.ToArray());
        }

        throw new InvalidDataException("Upstream WebSocket handshake exceeded the test limit.");
    }
}
