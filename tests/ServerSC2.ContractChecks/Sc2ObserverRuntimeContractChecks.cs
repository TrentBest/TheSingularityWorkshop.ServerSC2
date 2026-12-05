using System.Security.Cryptography;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using ServerApp.Core;
using ServerSC2.ServerAppAdapter;

namespace ServerSC2.ContractChecks;

/// <summary>
/// Exercises the real process supervisor with synthetic SC2, participant-runner, and
/// observer-worker executables. This verifies orchestration and evidence validation only;
/// it is not a live StarCraft II match test.
/// </summary>
internal static class Sc2ObserverRuntimeContractChecks
{
    public static void Run() => RunAsync().GetAwaiter().GetResult();

    private static async Task RunAsync()
    {
        if (!OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException("The synthetic process contract currently requires the Linux CI runner.");

        var root = Path.Combine(Path.GetTempPath(), "ServerSC2.ObserverRuntimeChecks", Guid.NewGuid().ToString("N"));
        var evidenceRoot = Path.Combine(root, "evidence");
        var botPackageRoot = Path.Combine(root, "bot-package");
        var observerStoreRoot = Path.Combine(root, "observer-store");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(botPackageRoot);
        Directory.CreateDirectory(observerStoreRoot);

        Sc2ProcessSessionRuntime? runtime = null;
        try
        {
            var sc2ClientPath = Path.Combine(root, "fake-sc2-client.py");
            WriteExecutable(sc2ClientPath, """
                #!/usr/bin/env python3
                import base64
                import hashlib
                import socket
                import sys

                port = int(sys.argv[sys.argv.index("-port") + 1])
                player_id = 1 if port == 5001 else 2
                listener = socket.socket()
                listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
                listener.bind(("127.0.0.1", port))
                listener.listen()
                while True:
                    connection, _ = listener.accept()
                    with connection:
                        request = b""
                        while b"\r\n\r\n" not in request:
                            chunk = connection.recv(4096)
                            if not chunk:
                                break
                            request += chunk
                        if b"\r\n\r\n" not in request:
                            continue
                        key_line = next(line for line in request.split(b"\r\n") if line.lower().startswith(b"sec-websocket-key:"))
                        key = key_line.split(b":", 1)[1].strip()
                        accept = base64.b64encode(hashlib.sha1(key + b"258EAFA5-E914-47DA-95CA-C5AB0DC85B11").digest())
                        connection.sendall(
                            b"HTTP/1.1 101 Switching Protocols\r\n"
                            b"Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " +
                            accept + b"\r\n\r\n"
                        )
                        # The host relay sends CreateGame before forwarding runner traffic.
                        first_request = connection.recv(4096)
                        if not first_request:
                            continue
                        if port == 5001:
                            create_game = bytes([0x0A, 0x00])
                            connection.sendall(bytes([0x82, len(create_game)]) + create_game)
                            first_request = connection.recv(4096)
                            if not first_request:
                                continue
                        payload = bytes([0x12, 0x02, 0x08, player_id])
                        connection.sendall(bytes([0x82, len(payload)]) + payload)
                        while connection.recv(4096):
                            pass
                """);

            var runnerPath = Path.Combine(botPackageRoot, "runner.py");
            WriteExecutable(runnerPath, """
                #!/usr/bin/env python3
                import base64
                import os
                import socket
                import sys
                import time

                port = int(sys.argv[sys.argv.index("--GamePort") + 1])
                connection = socket.create_connection(("127.0.0.1", port))
                key = base64.b64encode(os.urandom(16))
                connection.sendall(
                    b"GET /sc2api HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\n"
                    b"Connection: Upgrade\r\nSec-WebSocket-Key: " + key +
                    b"\r\nSec-WebSocket-Version: 13\r\n\r\n"
                )
                response = b""
                while b"\r\n\r\n" not in response:
                    response += connection.recv(4096)
                if b"101 Switching Protocols" not in response:
                    raise RuntimeError("host relay did not upgrade the runner WebSocket")
                # Send one masked binary request so the fake SC2 endpoint can acknowledge JoinGame.
                mask = bytes([1, 2, 3, 4])
                payload = bytes([0x0A, 0x00])
                masked = bytes(value ^ mask[index % 4] for index, value in enumerate(payload))
                connection.sendall(bytes([0x82, 0x80 | len(payload)]) + mask + masked)
                # Deliberately spoof the stdout player ID. The host must ignore it.
                print("SC2_JOINED playerId=99", flush=True)
                while connection.recv(4096):
                    pass
                """);

            var definitionPath = Path.Combine(botPackageRoot, "bot-definition.json");
            File.WriteAllText(definitionPath, "{\"schemaVersion\":1}");
            var buildDigest = new string('a', 64);
            var runnerDigest = Hash(File.ReadAllBytes(runnerPath));
            var definitionDigest = Hash(File.ReadAllBytes(definitionPath));
            var botArtifact = new Sc2BotRunnerArtifact(
                botPackageRoot,
                runnerPath,
                definitionPath,
                buildDigest,
                runnerDigest,
                definitionDigest);

            var observerPackageBytes = Encoding.UTF8.GetBytes("""
                #!/usr/bin/env python3
                import datetime
                import hashlib
                import json
                import os
                import sys
                import time

                args = {}
                for argument in sys.argv[1:]:
                    key, value = argument.split("=", 1)
                    args[key] = value

                observed_player_id = int(args["--observed-player-id"])
                output_directory = args["--output-directory"]
                print(
                    f"SC2_OBSERVER_JOINED observerPlayerId=3 observedPlayerId={observed_player_id}",
                    flush=True,
                )
                time.sleep(0.25)

                os.makedirs(output_directory, exist_ok=True)
                replay = b"synthetic-observer-replay-evidence"
                replay_path = os.path.join(output_directory, "observer-capture.SC2Replay")
                with open(replay_path, "wb") as replay_file:
                    replay_file.write(replay)

                captured = datetime.datetime.now(datetime.timezone.utc)
                terminal = captured + datetime.timedelta(milliseconds=10)
                iso = lambda value: value.isoformat().replace("+00:00", "Z")
                result_rows = [
                    {"PlayerId": 1, "Result": "Victory"},
                    {"PlayerId": 2, "Result": "Defeat"},
                ]
                manifest = {
                    "Schema": "singularitybot.observer-capture.v1",
                    "ObserverPlayerId": 3,
                    "ObservedPlayerId": observed_player_id,
                    "TerminalStatus": "Ended",
                    "PlayerResults": result_rows,
                    "ReplayPlayerResults": result_rows,
                    "ReplayPath": "observer-capture.SC2Replay",
                    "ReplayBytes": len(replay),
                    "ReplaySha256": hashlib.sha256(replay).hexdigest(),
                    "MapName": "TestMap",
                    "GameVersion": "5.0.14",
                    "DataVersion": "test-data-v1",
                    "DataBuild": 123,
                    "BaseBuild": 123,
                    "CapturedAtUtc": iso(captured),
                    "TerminalObservedAtUtc": iso(terminal),
                }
                with open(os.path.join(output_directory, "observer-capture.json"), "w", encoding="utf-8") as manifest_file:
                    json.dump(manifest, manifest_file)
                """);
            var observerDigest = Hash(observerPackageBytes);
            var observerPackageRoot = Path.Combine(observerStoreRoot, observerDigest.ToLowerInvariant());
            Directory.CreateDirectory(observerPackageRoot);
            var observerExecutablePath = Path.Combine(observerPackageRoot, "SingularityBot.ObserverHost.exe");
            File.WriteAllBytes(observerExecutablePath, observerPackageBytes);
            SetExecutable(observerExecutablePath);
            var packageManifest = new
            {
                schema = "singularitybot.observer-host-package.v1",
                sourceCommit = new string('b', 40),
                runtime = "win-x64",
                executable = "SingularityBot.ObserverHost.exe",
                sizeBytes = observerPackageBytes.LongLength,
                sha256 = observerDigest
            };
            File.WriteAllText(
                Path.Combine(observerPackageRoot, "observer-host-package.json"),
                JsonSerializer.Serialize(packageManifest));

            var mapPath = Path.Combine(root, "TestMap.SC2Map");
            File.WriteAllText(mapPath, "synthetic map fixture");
            var options = new Sc2ProcessRuntimeOptions(
                sc2ClientPath,
                root,
                "test-map",
                mapPath,
                TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(2))
            {
                ExpectedMapName = "TestMap",
                ObserverJoinTimeout = TimeSpan.FromSeconds(5),
                ObserverCaptureTimeout = TimeSpan.FromSeconds(10),
                EvidenceStoreRoot = evidenceRoot
            };

            runtime = new Sc2ProcessSessionRuntime(
                options,
                new FixedBotRunnerResolver(botArtifact),
                new FileSystemSc2ObserverHostResolver(observerStoreRoot, observerDigest));

            var request = new Sc2SessionLaunchRequest(
                "match-observer-contract",
                "session-observer-contract",
                "0.1.0",
                "5.0.14",
                "test-map",
                5100,
                5003,
                Array.AsReadOnly(new[]
                {
                    new Sc2ParticipantLaunch("participant-a", "team-a",
                        new BotBuildReference("bot-a", "build-a", buildDigest), 5001, true),
                    new Sc2ParticipantLaunch("participant-b", "team-b",
                        new BotBuildReference("bot-b", "build-b", buildDigest), 5002, false)
                }));

            var ready = await runtime.StartAsync(request).ConfigureAwait(false);
            if (ready.State != GameSessionState.Ready)
                throw new InvalidOperationException("The synthetic observer runtime did not reach Ready.");

            Sc2RuntimeSessionSnapshot? terminal = null;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (DateTimeOffset.UtcNow < deadline)
            {
                terminal = await runtime.GetStatusAsync(request.SessionId).ConfigureAwait(false);
                if (terminal?.State is GameSessionState.Completed or GameSessionState.Failed)
                    break;
                await Task.Delay(50).ConfigureAwait(false);
            }

            if (terminal?.State != GameSessionState.Completed)
                throw new InvalidOperationException(
                    $"Host-observed SC2 JoinGame acknowledgements did not authorize the synthetic evidence flow: {terminal?.State} {terminal?.FailureCode} {terminal?.FailureMessage}");

            var workspace = Directory.GetDirectories(evidenceRoot).Single();
            if (!File.Exists(Path.Combine(workspace, "observer-capture.SC2Replay")) ||
                !File.Exists(Path.Combine(workspace, "observer-capture.json")))
                throw new InvalidOperationException("The completed synthetic session did not retain both observer evidence files.");

            await runtime.StopAsync(request.SessionId).ConfigureAwait(false);
            var runnerDiagnosticsPath = Path.Combine(workspace, "runner-diagnostics.json");
            if (!File.Exists(runnerDiagnosticsPath))
                throw new InvalidOperationException("The host did not retain participant runner diagnostics.");
            using var runnerDiagnostics = JsonDocument.Parse(File.ReadAllText(runnerDiagnosticsPath));
            var diagnosticRunners = runnerDiagnostics.RootElement.GetProperty("Runners");
            if (diagnosticRunners.GetArrayLength() != 2 ||
                !diagnosticRunners.EnumerateArray().Any(runner =>
                    runner.GetProperty("StandardOutput").EnumerateArray().Any(line =>
                        line.GetString()?.Contains("SC2_JOINED playerId=99", StringComparison.Ordinal) == true)))
                throw new InvalidOperationException("The host runner diagnostics did not preserve the spoofed stdout marker for audit.");

            Console.WriteLine("PASS host relay creates game, binds server JoinGame acknowledgements, and retains runner crash diagnostics");
        }
        finally
        {
            if (runtime is not null)
                await runtime.DisposeAsync().ConfigureAwait(false);
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    [SupportedOSPlatform("linux")]
    private static void WriteExecutable(string path, string content)
    {
        File.WriteAllText(path, content);
        SetExecutable(path);
    }

    [SupportedOSPlatform("linux")]
    private static void SetExecutable(string path) =>
        File.SetUnixFileMode(path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    private static string Hash(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class FixedBotRunnerResolver(Sc2BotRunnerArtifact artifact) : ISc2BotRunnerResolver
    {
        public Sc2BotRunnerArtifact ResolveBotArtifact(BotBuildReference build) => artifact;
    }
}
