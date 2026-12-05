using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace ServerSC2.ServerAppAdapter;

/// <summary>
/// A host-owned, single-connection WebSocket relay for one participant SC2 listener.
/// The relay can create the private match on the host connection before forwarding runner
/// traffic, then extracts the server's JoinGame response before forwarding it unchanged.
/// </summary>
internal sealed class Sc2JoinGameWebSocketProxy : IAsyncDisposable
{
    private const int MaximumHandshakeBytes = 16 * 1024;
    private const int MaximumMessageBytes = 8 * 1024 * 1024;
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    private readonly TcpListener _listener;
    private readonly int _upstreamPort;
    private readonly byte[]? _initialRequest;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource<uint> _playerId =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _gameCreated =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _acceptTask;
    private int _disposed;

    private Sc2JoinGameWebSocketProxy(TcpListener listener, int upstreamPort, byte[]? initialRequest)
    {
        _listener = listener;
        _upstreamPort = upstreamPort;
        _initialRequest = initialRequest;
        if (initialRequest is null)
            _gameCreated.TrySetResult(true);
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _acceptTask = AcceptAndRelayAsync();
    }

    public int Port { get; }

    public Task<uint> PlayerId => _playerId.Task;

    /// <summary>Completes after the optional host-owned CreateGame request is acknowledged.</summary>
    public Task GameCreated => _gameCreated.Task;

    public static Sc2JoinGameWebSocketProxy Start(int upstreamPort, string? createGameMapPath = null)
    {
        if (upstreamPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(upstreamPort));

        var initialRequest = createGameMapPath is null
            ? null
            : Sc2CreateGameProtocol.CreateRequest(createGameMapPath);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        return new Sc2JoinGameWebSocketProxy(listener, upstreamPort, initialRequest);
    }

    private async Task AcceptAndRelayAsync()
    {
        try
        {
            using var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            await using var clientStream = client.GetStream();
            await CompleteServerHandshakeAsync(clientStream, _stop.Token).ConfigureAwait(false);

            using var upstream = new ClientWebSocket();
            upstream.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            await upstream.ConnectAsync(
                new Uri($"ws://127.0.0.1:{_upstreamPort}/sc2api"), _stop.Token).ConfigureAwait(false);

            // Participant A's runner no longer owns CreateGame. The host sends the
            // setup request on this same upstream WebSocket before any runner JoinGame
            // bytes are forwarded, preserving the SC2 connection for the participant.
            if (_initialRequest is not null)
                await SendInitialRequestAsync(upstream, _initialRequest, _stop.Token).ConfigureAwait(false);

            using var downstream = WebSocket.CreateFromStream(
                clientStream, isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.FromSeconds(20));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            var clientToServer = PumpAsync(downstream, upstream, observeJoinGame: false, linked.Token);
            var serverToClient = PumpAsync(upstream, downstream, observeJoinGame: true, linked.Token);
            _gameCreated.TrySetResult(true);
            var completed = await Task.WhenAny(clientToServer, serverToClient).ConfigureAwait(false);
            linked.Cancel();
            await ObservePumpCompletionAsync(clientToServer).ConfigureAwait(false);
            await ObservePumpCompletionAsync(serverToClient).ConfigureAwait(false);
            await completed.ConfigureAwait(false);

            if (!_playerId.Task.IsCompleted)
                _playerId.TrySetException(new InvalidDataException(
                    "The participant WebSocket closed before a host-observed JoinGame response arrived."));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            _gameCreated.TrySetCanceled(_stop.Token);
            _playerId.TrySetCanceled(_stop.Token);
        }
        catch (Exception exception)
        {
            _gameCreated.TrySetException(exception);
            _playerId.TrySetException(exception);
        }
    }

    private static async Task SendInitialRequestAsync(
        ClientWebSocket upstream,
        byte[] request,
        CancellationToken cancellationToken)
    {
        await upstream.SendAsync(
            request.AsMemory(), WebSocketMessageType.Binary, endOfMessage: true, cancellationToken)
            .ConfigureAwait(false);

        using var message = new MemoryStream();
        var buffer = new byte[16 * 1024];
        WebSocketMessageType? messageType = null;
        while (true)
        {
            var received = await upstream.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (received.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException(
                    $"SC2 closed the host setup channel before acknowledging CreateGame; status={received.CloseStatus}.");

            messageType ??= received.MessageType;
            if (messageType != received.MessageType)
                throw new InvalidDataException("SC2 changed WebSocket message type during the CreateGame response.");
            if (message.Length + received.Count > MaximumMessageBytes)
                throw new InvalidDataException("SC2 CreateGame response exceeded the host relay limit.");

            message.Write(buffer, 0, received.Count);
            if (received.EndOfMessage)
                break;
        }

        if (messageType != WebSocketMessageType.Binary)
            throw new InvalidDataException("SC2 returned a non-binary CreateGame response.");
        Sc2CreateGameProtocol.ValidateCreateGameResponse(message.ToArray());
    }

    private async Task PumpAsync(
        WebSocket source,
        WebSocket destination,
        bool observeJoinGame,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        while (!cancellationToken.IsCancellationRequested)
        {
            using var message = new MemoryStream();
            WebSocketMessageType? messageType = null;
            while (true)
            {
                var received = await source.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (received.MessageType == WebSocketMessageType.Close)
                {
                    try
                    {
                        await destination.CloseOutputAsync(
                            source.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                            source.CloseStatusDescription,
                            CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (WebSocketException) { }
                    return;
                }

                messageType ??= received.MessageType;
                if (messageType != received.MessageType)
                    throw new InvalidDataException("SC2API WebSocket message changed type during fragmentation.");
                if (message.Length + received.Count > MaximumMessageBytes)
                    throw new InvalidDataException("SC2API WebSocket message exceeded the host relay limit.");
                message.Write(buffer, 0, received.Count);
                if (received.EndOfMessage)
                    break;
            }

            var payload = message.ToArray();
            if (observeJoinGame && messageType == WebSocketMessageType.Binary)
            {
                var playerId = Sc2ApiJoinGameResponseParser.ReadPlayerId(payload);
                if (playerId is { } acknowledgedPlayerId)
                    _playerId.TrySetResult(acknowledgedPlayerId);
            }

            await destination.SendAsync(
                payload, messageType!.Value, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ObservePumpCompletionAsync(Task pump)
    {
        try { await pump.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        catch (ObjectDisposedException) { }
    }

    private static async Task CompleteServerHandshakeAsync(
        NetworkStream stream,
        CancellationToken cancellationToken)
    {
        var header = new List<byte>(1024);
        var oneByte = new byte[1];
        while (header.Count < MaximumHandshakeBytes)
        {
            var read = await stream.ReadAsync(oneByte.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException("Participant closed before completing the WebSocket handshake.");
            header.Add(oneByte[0]);
            var count = header.Count;
            if (count >= 4 &&
                header[count - 4] == 13 && header[count - 3] == 10 &&
                header[count - 2] == 13 && header[count - 1] == 10)
                break;
        }

        if (header.Count >= MaximumHandshakeBytes)
            throw new InvalidDataException("Participant WebSocket handshake exceeded the host limit.");

        var request = Encoding.ASCII.GetString(header.ToArray());
        var lines = request.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0 || !string.Equals(lines[0], "GET /sc2api HTTP/1.1", StringComparison.Ordinal))
            throw new InvalidDataException("Participant WebSocket requested an unsupported SC2API path.");

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':');
            if (separator <= 0) continue;
            headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        if (!headers.TryGetValue("Upgrade", out var upgrade) ||
            !string.Equals(upgrade, "websocket", StringComparison.OrdinalIgnoreCase) ||
            !headers.TryGetValue("Connection", out var connection) ||
            !connection.Split(',').Any(token => string.Equals(token.Trim(), "Upgrade", StringComparison.OrdinalIgnoreCase)) ||
            !headers.TryGetValue("Sec-WebSocket-Version", out var version) ||
            !string.Equals(version, "13", StringComparison.Ordinal) ||
            !headers.TryGetValue("Sec-WebSocket-Key", out var key))
            throw new InvalidDataException("Participant did not send a valid WebSocket upgrade request.");

        byte[] decodedKey;
        try { decodedKey = Convert.FromBase64String(key); }
        catch (FormatException exception)
        {
            throw new InvalidDataException("Participant WebSocket key was not valid Base64.", exception);
        }
        if (decodedKey.Length != 16)
            throw new InvalidDataException("Participant WebSocket key had an invalid length.");

        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + WebSocketGuid)));
        var response = Encoding.ASCII.GetBytes(
            "HTTP/1.1 101 Switching Protocols\r\n" +
            "Upgrade: websocket\r\n" +
            "Connection: Upgrade\r\n" +
            $"Sec-WebSocket-Accept: {accept}\r\n\r\n");
        await stream.WriteAsync(response, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _stop.Cancel();
        _listener.Stop();
        try { await _acceptTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (TimeoutException) { }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        _stop.Dispose();
    }
}
