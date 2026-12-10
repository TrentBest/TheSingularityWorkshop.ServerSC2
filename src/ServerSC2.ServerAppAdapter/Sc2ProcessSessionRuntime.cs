using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using ServerApp.Core;

namespace ServerSC2.ServerAppAdapter;

/// <summary>Trusted machine-local paths and bounded lifecycle timeouts for one SC2 host.</summary>
public sealed record Sc2ProcessRuntimeOptions(
    string StarCraftExecutablePath,
    string StarCraftWorkingDirectory,
    string MapId,
    string MapPath,
    TimeSpan RunnerJoinTimeout,
    TimeSpan ProcessStopTimeout)
{
    /// <summary>Trusted ReplayInfo map name expected from the configured map.</summary>
    public string ExpectedMapName { get; init; } = string.Empty;

    /// <summary>Bounded wait for the observer client and worker to join the active match.</summary>
    public TimeSpan ObserverJoinTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Maximum lifetime of one observer capture worker, capped at one hour.</summary>
    public TimeSpan ObserverCaptureTimeout { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Trusted host-owned root for retained per-session SC2 evidence.</summary>
    public string EvidenceStoreRoot { get; init; } = string.Empty;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(StarCraftExecutablePath)) errors.Add("runtime.sc2-executable.required");
        if (string.IsNullOrWhiteSpace(StarCraftWorkingDirectory)) errors.Add("runtime.sc2-working-directory.required");
        if (string.IsNullOrWhiteSpace(MapId)) errors.Add("runtime.map-id.required");
        if (string.IsNullOrWhiteSpace(MapPath)) errors.Add("runtime.map-path.required");
        if (string.IsNullOrWhiteSpace(ExpectedMapName)) errors.Add("runtime.map-name.required");
        if (RunnerJoinTimeout <= TimeSpan.Zero) errors.Add("runtime.join-timeout.invalid");
        if (ObserverJoinTimeout <= TimeSpan.Zero) errors.Add("runtime.observer-join-timeout.invalid");
        if (ObserverCaptureTimeout <= TimeSpan.Zero || ObserverCaptureTimeout > TimeSpan.FromHours(1))
            errors.Add("runtime.observer-capture-timeout.invalid");
        if (ProcessStopTimeout <= TimeSpan.Zero) errors.Add("runtime.stop-timeout.invalid");
        if (string.IsNullOrWhiteSpace(EvidenceStoreRoot)) errors.Add("runtime.evidence-store-root.required");
        return Array.AsReadOnly(errors.ToArray());
    }
}

/// <summary>
/// Owns two participant SC2 processes, one observer SC2 client, two immutable-build runner
/// processes, and one host-pinned observer worker for each 1v1 match.
/// Every participant package and the observer executable are resolved and hash-verified
/// before any process starts. Participant WebSocket traffic is relayed through host-owned
/// loopback proxies that capture the SC2 server's JoinGame response before forwarding it.
/// Runner stdout remains diagnostic only. Completion remains fail-closed unless assignment-bound
/// observer terminal results and independently verified replay bytes also validate.
/// </summary>
public sealed class Sc2ProcessSessionRuntime : ISc2SessionRuntime, IAsyncDisposable
{
    private sealed record RunnerJoin(uint PlayerId, DateTimeOffset JoinedAtUtc);
    private sealed record RunnerResult(uint PlayerId, string Result);
    private sealed record ObserverJoin(uint ObserverPlayerId, uint ObservedPlayerId);

    private sealed class ObserverWorker
    {
        public required Process Process { get; init; }
        public required uint ExpectedObservedPlayerId { get; init; }
        public TaskCompletionSource<ObserverJoin> Joined { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? LastError { get; set; }
    }

    private sealed record ObserverCapturePlayerResult(uint PlayerId, string Result);
    private sealed record ObserverCaptureManifest(
        string Schema,
        uint ObserverPlayerId,
        uint ObservedPlayerId,
        string TerminalStatus,
        IReadOnlyList<ObserverCapturePlayerResult> PlayerResults,
        IReadOnlyList<ObserverCapturePlayerResult> ReplayPlayerResults,
        string ReplayPath,
        long ReplayBytes,
        string ReplaySha256,
        string MapName,
        string GameVersion,
        string DataVersion,
        uint DataBuild,
        uint BaseBuild,
        DateTimeOffset CapturedAtUtc,
        DateTimeOffset TerminalObservedAtUtc);

    private static readonly JsonSerializerOptions ObserverManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 16
    };

    private sealed class Runner
    {
        private const int MaximumDiagnosticLinesPerStream = 1024;
        private const int MaximumDiagnosticLineLength = 4096;
        private readonly object _diagnosticGate = new();
        private readonly List<string> _standardOutput = [];
        private readonly List<string> _standardError = [];

        public required Process Process { get; init; }
        public required string ParticipantId { get; init; }
        public int ProcessId { get; set; }
        public int? ExitCode { get; set; }
        public DateTimeOffset? ExitedAtUtc { get; set; }
        public TaskCompletionSource<RunnerJoin> Joined { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<RunnerResult> Result { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? LastError { get; set; }
        public int DroppedStandardOutputLines { get; private set; }
        public int DroppedStandardErrorLines { get; private set; }

        public void CaptureStandardOutput(string? line) => CaptureLine(_standardOutput, line, true);

        public void CaptureStandardError(string? line) => CaptureLine(_standardError, line, false);

        public RunnerDiagnosticSnapshot SnapshotDiagnostics()
        {
            lock (_diagnosticGate)
                return new RunnerDiagnosticSnapshot(
                    Array.AsReadOnly(_standardOutput.ToArray()),
                    Array.AsReadOnly(_standardError.ToArray()),
                    DroppedStandardOutputLines,
                    DroppedStandardErrorLines);
        }

        private void CaptureLine(List<string> destination, string? line, bool standardOutput)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;

            lock (_diagnosticGate)
            {
                if (destination.Count >= MaximumDiagnosticLinesPerStream)
                {
                    if (standardOutput) DroppedStandardOutputLines++;
                    else DroppedStandardErrorLines++;
                    return;
                }

                destination.Add(line.Length <= MaximumDiagnosticLineLength
                    ? line
                    : line[..MaximumDiagnosticLineLength]);
            }
        }
    }

    private sealed record RunnerDiagnosticSnapshot(
        IReadOnlyList<string> StandardOutput,
        IReadOnlyList<string> StandardError,
        int DroppedStandardOutputLines,
        int DroppedStandardErrorLines);

    private sealed record RunnerDiagnosticEntry(
        string ParticipantId,
        int ProcessId,
        int? ExitCode,
        DateTimeOffset? ExitedAtUtc,
        string? LastError,
        int DroppedStandardOutputLines,
        int DroppedStandardErrorLines,
        IReadOnlyList<string> StandardOutput,
        IReadOnlyList<string> StandardError);

    private sealed record RunnerDiagnosticsManifest(
        string Schema,
        string MatchId,
        string SessionId,
        DateTimeOffset CapturedAtUtc,
        IReadOnlyList<RunnerDiagnosticEntry> Runners);

    private sealed class Session(
        string matchId,
        string sessionId,
        string gameHostParticipantId,
        Sc2EvidenceWorkspace evidenceWorkspace,
        string observerHostSha256,
        Sc2SessionLaunchRequest request)
    {
        public string MatchId { get; } = matchId;
        public string SessionId { get; } = sessionId;
        public string GameHostParticipantId { get; } = gameHostParticipantId;
        public string AdapterVersion { get; } = request.AdapterVersion;
        public string GameVersion { get; } = request.GameVersion;
        public string MapId { get; } = request.MapId;
        public string ObserverHostSha256 { get; } = observerHostSha256;
        public DateTimeOffset StartedAtUtc { get; } = DateTimeOffset.UtcNow;
        public string ObserverSessionId { get; } = $"observer-{Guid.NewGuid():N}";
        public IReadOnlyList<Sc2ExpectedParticipant> ExpectedParticipants { get; } =
            Array.AsReadOnly(request.Participants.Select(p => new Sc2ExpectedParticipant(
                p.ParticipantId, p.TeamId, p.BotBuild.BuildId, p.BotBuild.ContentSha256)).ToArray());
        internal Sc2EvidenceWorkspace EvidenceWorkspace { get; } = evidenceWorkspace;
        internal Process? ObserverSc2Process { get; set; }
        internal ObserverWorker? ObserverWorker { get; set; }
        internal Dictionary<string, Sc2ParticipantJoinEvidence> JoinBindings { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, Sc2JoinGameWebSocketProxy> JoinProxies { get; } = new(StringComparer.Ordinal);
        internal uint? ObserverTargetPlayerId => JoinBindings.TryGetValue(GameHostParticipantId, out var binding)
            ? binding.Sc2PlayerId : null;
        public List<Process> Sc2Processes { get; } = [];
        public List<Runner> Runners { get; } = [];
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public bool Stopping { get; set; }
        public bool RunnerDiagnosticsPersisted { get; set; }
    }

    private readonly Sc2ProcessRuntimeOptions _options;
    private readonly ISc2BotRunnerResolver _runnerResolver;
    private readonly ISc2ObserverHostResolver? _observerHostResolver;
    private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private Task? _disposeTask;
    private bool _disposed;

    public Sc2ProcessSessionRuntime(
        Sc2ProcessRuntimeOptions options,
        ISc2BotRunnerResolver runnerResolver,
        ISc2ObserverHostResolver? observerHostResolver = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(runnerResolver);
        var errors = options.Validate();
        if (errors.Count != 0)
            throw new ArgumentException($"Invalid SC2 process runtime options: {string.Join(", ", errors)}", nameof(options));
        _options = options;
        _runnerResolver = runnerResolver;
        _observerHostResolver = observerHostResolver;
    }

    public async ValueTask<Sc2RuntimeSessionSnapshot> StartAsync(
        Sc2SessionLaunchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateLaunch(request);
        if (!string.Equals(request.MapId, _options.MapId, StringComparison.Ordinal))
            throw new InvalidOperationException("The match assignment map does not match the trusted runtime map profile.");
        ValidateMachinePaths();
        var observerHost = _observerHostResolver?.ResolveObserverHost()
            ?? throw new InvalidOperationException("A host-pinned observer executable resolver is required.");
        observerHost.ValidateFor(observerHost.Sha256);

        // Resolve and verify every immutable build before starting even the SC2 client
        // processes. A missing, substituted, or modified definition must fail admission.
        var artifacts = new Dictionary<string, Sc2BotRunnerArtifact>(StringComparer.Ordinal);
        foreach (var participant in request.Participants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var artifact = _runnerResolver.ResolveBotArtifact(participant.BotBuild)
                ?? throw new InvalidOperationException("The immutable bot build package was not resolved.");
            artifact.ValidateFor(participant.BotBuild);
            artifacts.Add(participant.ParticipantId, artifact);
        }

        Session session;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_sessions.ContainsKey(request.SessionId))
                throw new InvalidOperationException("The SC2 runtime session ID is already active.");

            // Allocate the evidence boundary only after immutable bot artifacts have
            // passed admission, and before any SC2 or runner process is started.
            var workspace = Sc2EvidenceWorkspace.Create(
                _options.EvidenceStoreRoot, request.MatchId, request.SessionId);
            session = new Session(request.MatchId, request.SessionId,
                request.Participants.Single(p => p.IsGameHost).ParticipantId, workspace, observerHost.Sha256, request);
            // Acquire before publishing the session so status/stop/dispose cannot
            // observe a half-started session or win the startup race.
            session.Gate.Wait();
            _sessions.Add(request.SessionId, session);
        }

        // The session gate was acquired atomically with publication above.
        try
        {
            if (session.Stopping)
                throw new OperationCanceledException("The SC2 session was stopped before startup could begin.");

            foreach (var participant in request.Participants)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var startInfo = new ProcessStartInfo
                {
                    FileName = Path.GetFullPath(_options.StarCraftExecutablePath),
                    WorkingDirectory = Path.GetFullPath(_options.StarCraftWorkingDirectory),
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                startInfo.ArgumentList.Add("-listen");
                startInfo.ArgumentList.Add("127.0.0.1");
                startInfo.ArgumentList.Add("-port");
                startInfo.ArgumentList.Add(participant.GamePort.ToString(CultureInfo.InvariantCulture));
                startInfo.ArgumentList.Add("-displayMode");
                startInfo.ArgumentList.Add("0");
                session.Sc2Processes.Add(StartProcess(startInfo));
            }

            var observerSc2StartInfo = new ProcessStartInfo
            {
                FileName = Path.GetFullPath(_options.StarCraftExecutablePath),
                WorkingDirectory = Path.GetFullPath(_options.StarCraftWorkingDirectory),
                UseShellExecute = false,
                CreateNoWindow = true
            };
            observerSc2StartInfo.ArgumentList.Add("-listen");
            observerSc2StartInfo.ArgumentList.Add("127.0.0.1");
            observerSc2StartInfo.ArgumentList.Add("-port");
            observerSc2StartInfo.ArgumentList.Add(request.ObserverGamePort.ToString(CultureInfo.InvariantCulture));
            observerSc2StartInfo.ArgumentList.Add("-displayMode");
            observerSc2StartInfo.ArgumentList.Add("0");
            session.ObserverSc2Process = StartProcess(observerSc2StartInfo);
            session.Sc2Processes.Add(session.ObserverSc2Process);

            // The participant runner must never connect directly to the SC2 listener.
            // Give it a host-owned loopback WebSocket proxy so the supervisor can observe
            // the server's actual JoinGame response before forwarding it to the runner.
            for (var index = 0; index < request.Participants.Count; index++)
            {
                var participant = request.Participants[index];
                await WaitForTcpListenerAsync(
                    participant.GamePort, _options.RunnerJoinTimeout,
                    session.Sc2Processes[index], cancellationToken).ConfigureAwait(false);
                session.JoinProxies.Add(
                    participant.ParticipantId,
                    Sc2JoinGameWebSocketProxy.Start(
                        participant.GamePort,
                        participant.IsGameHost ? Path.GetFullPath(_options.MapPath) : null));
            }

            void StartRunner(string participantId)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var participant = request.Participants.Single(p => p.ParticipantId == participantId);
                var artifact = artifacts[participant.ParticipantId];
                var runnerPath = Path.GetFullPath(artifact.RunnerExecutablePath);
                var definitionPath = Path.GetFullPath(artifact.BotDefinitionPath);

                var opponent = request.Participants.Single(p => p.ParticipantId != participant.ParticipantId);
                var startInfo = new ProcessStartInfo
                {
                    FileName = runnerPath,
                    WorkingDirectory = Path.GetDirectoryName(runnerPath)!,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                AddArgument(startInfo, "--GamePort", session.JoinProxies[participant.ParticipantId].Port);
                AddArgument(startInfo, "--StartPort", request.StartPort);
                AddArgument(startInfo, "--OpponentId", opponent.ParticipantId);
                // This legacy runner switch selects its multiplayer SC2API JoinGame path.
                // ServerSC2 owns the local game creation and never contacts matchmaking.
                startInfo.ArgumentList.Add("--ladder");
                startInfo.ArgumentList.Add($"--definition={definitionPath}");

                var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
                var runner = new Runner
                {
                    Process = process,
                    ParticipantId = participant.ParticipantId
                };
                process.OutputDataReceived += (_, eventArgs) =>
                {
                    runner.CaptureStandardOutput(eventArgs.Data);
                    ObserveRunnerOutput(runner, eventArgs.Data);
                };
                process.ErrorDataReceived += (_, eventArgs) =>
                {
                    runner.CaptureStandardError(eventArgs.Data);
                    if (!string.IsNullOrWhiteSpace(eventArgs.Data))
                        runner.LastError = eventArgs.Data.Length <= 4096 ? eventArgs.Data : eventArgs.Data[..4096];
                };
                process.Exited += (_, _) =>
                {
                    runner.ExitCode = SafeExitCode(process);
                    runner.ExitedAtUtc = DateTimeOffset.UtcNow;
                    if (!runner.Joined.Task.IsCompleted)
                        runner.Joined.TrySetException(new InvalidOperationException(
                            $"Bot runner exited before joining (exit code {SafeExitCode(process)})."));
                    if (!runner.Result.Task.IsCompleted)
                        runner.LastError ??= $"Bot runner exited before reporting a result (exit code {SafeExitCode(process)}).";
                };
                if (!process.Start())
                    throw new InvalidOperationException("A bot runner process could not be started.");
                runner.ProcessId = process.Id;
                session.Runners.Add(runner);
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }

            // Start the game-host runner first. Its relay issues CreateGame on the same
            // SC2 WebSocket connection that will carry the runner's subsequent JoinGame.
            var gameHostParticipant = request.Participants.Single(p => p.IsGameHost);
            StartRunner(gameHostParticipant.ParticipantId);
            await session.JoinProxies[gameHostParticipant.ParticipantId].GameCreated
                .WaitAsync(_options.RunnerJoinTimeout, cancellationToken).ConfigureAwait(false);

            // Preserve the proven setup order: CreateGame, host JoinGame, then opponent JoinGame.
            var joined = new List<(string ParticipantId, uint PlayerId, DateTimeOffset JoinedAtUtc)>();
            var hostPlayerId = await session.JoinProxies[gameHostParticipant.ParticipantId].PlayerId
                .WaitAsync(_options.RunnerJoinTimeout, cancellationToken).ConfigureAwait(false);
            joined.Add((gameHostParticipant.ParticipantId, hostPlayerId, DateTimeOffset.UtcNow));

            foreach (var participant in request.Participants.Where(p => !p.IsGameHost))
                StartRunner(participant.ParticipantId);

            var opponentAcknowledgements = await Task.WhenAll(request.Participants
                .Where(p => !p.IsGameHost)
                .Select(async participant =>
                    (ParticipantId: participant.ParticipantId,
                     PlayerId: await session.JoinProxies[participant.ParticipantId].PlayerId
                         .WaitAsync(_options.RunnerJoinTimeout, cancellationToken).ConfigureAwait(false),
                     JoinedAtUtc: DateTimeOffset.UtcNow))).ConfigureAwait(false);
            joined.AddRange(opponentAcknowledgements);

            // Join identity is derived exclusively from each relay's server-to-runner
            // Response.join_game payload. Runner stdout remains diagnostic and is not awaited.
            if (joined.Select(binding => binding.PlayerId).Distinct().Count() != request.Participants.Count)
                throw new InvalidOperationException("The SC2 server acknowledged duplicate participant player IDs.");

            foreach (var acknowledgement in joined)
            {
                session.JoinBindings.Add(acknowledgement.ParticipantId,
                    new Sc2ParticipantJoinEvidence(
                        acknowledgement.ParticipantId,
                        acknowledgement.PlayerId,
                        acknowledgement.JoinedAtUtc)
                    {
                        Source = Sc2ParticipantJoinEvidenceSource.HostObservedProtocol
                    });
            }
            if (session.ObserverTargetPlayerId is null)
                throw new InvalidOperationException("The game-host participant has no acknowledged SC2 player identity.");

            await WaitForTcpListenerAsync(
                request.ObserverGamePort, _options.ObserverJoinTimeout, session.ObserverSc2Process, cancellationToken)
                .ConfigureAwait(false);
            observerHost.ValidateFor(observerHost.Sha256);
            var observerWorker = StartObserverWorker(
                observerHost, request, session, session.ObserverTargetPlayerId.Value);
            session.ObserverWorker = observerWorker;
            await observerWorker.Joined.Task
                .WaitAsync(_options.ObserverJoinTimeout, cancellationToken)
                .ConfigureAwait(false);

            return new Sc2RuntimeSessionSnapshot(
                request.MatchId, request.SessionId, GameSessionState.Ready, DateTimeOffset.UtcNow);
        }
        catch
        {
            try
            {
                await StopSessionAsync(session).ConfigureAwait(false);
            }
            finally
            {
                // Even if a resource refuses to shut down cleanly, do not leave a
                // failed startup discoverable as an active runtime session.
                lock (_gate) _sessions.Remove(request.SessionId);
            }
            throw;
        }
        finally
        {
            session.Gate.Release();
        }
    }

    public async ValueTask<Sc2RuntimeSessionSnapshot?> GetStatusAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        Session? session;
        lock (_gate) _sessions.TryGetValue(sessionId, out session);
        if (session is null) return null;

        await session.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (session.Stopping)
                return new(session.MatchId, session.SessionId, GameSessionState.Aborted, DateTimeOffset.UtcNow);

            var failedRunner = session.Runners.FirstOrDefault(r =>
                r.Process.HasExited && !r.Result.Task.IsCompletedSuccessfully);
            if (failedRunner is not null)
                return Failed(session, "runner.exited-without-result",
                    failedRunner.LastError ?? $"Bot runner exited with code {SafeExitCode(failedRunner.Process)}.");

            var mismatchedResult = session.Runners.FirstOrDefault(r =>
                r.Result.Task.IsCompletedSuccessfully && r.Joined.Task.IsCompletedSuccessfully &&
                r.Result.Task.Result.PlayerId != r.Joined.Task.Result.PlayerId);
            if (mismatchedResult is not null)
                return Failed(session, "runner.result-player-mismatch",
                    "A runner's terminal result marker did not match its acknowledged SC2 player ID.");

            if (session.ObserverWorker is not { } observerWorker)
                return Failed(session, "observer.worker.missing",
                    "The session has no supervised host-pinned observer worker.");
            if (session.ObserverSc2Process is { HasExited: true } && !observerWorker.Process.HasExited)
                return Failed(session, "observer.client.exited",
                    $"The observer SC2 client exited before capture completed (exit code {SafeExitCode(session.ObserverSc2Process)}).");
            if (observerWorker.Process.HasExited)
            {
                if (SafeExitCode(observerWorker.Process) != 0)
                    return Failed(session, "observer.worker.exited-with-error",
                        observerWorker.LastError ?? $"Observer worker exited with code {SafeExitCode(observerWorker.Process)}.");

                try
                {
                    var validation = ValidateObserverCapture(session, observerWorker);
                    return validation.IsValid
                        ? new(session.MatchId, session.SessionId, GameSessionState.Completed, DateTimeOffset.UtcNow)
                        : Failed(session, "observer.evidence.invalid", string.Join("; ", validation.Diagnostics));
                }
                catch (Exception exception) when (exception is IOException or InvalidOperationException or JsonException or UnauthorizedAccessException)
                {
                    return Failed(session, "observer.evidence.capture-invalid", exception.Message);
                }
            }

            // Runner stdout is untrusted input. Even two matching SC2_RESULT markers
            // cannot certify a match outcome. Until an observer-backed evidence source
            // supplies validated terminal results AND validated replay evidence, remain
            // non-terminal rather than manufacturing a Completed state.
            var state = Sc2MatchCompletionGate.Evaluate(evidence: null);
            return new(session.MatchId, session.SessionId, state, DateTimeOffset.UtcNow);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    public async ValueTask StopAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        Session? session;
        lock (_gate) _sessions.TryGetValue(sessionId, out session);
        if (session is null) return;

        await session.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopSessionAsync(session).ConfigureAwait(false);
            lock (_gate) _sessions.Remove(sessionId);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        Task disposal;
        lock (_gate)
        {
            // Every caller observes the same completion (or failure). Returning early
            // merely because disposal started would let callers race host teardown.
            _disposeTask ??= DisposeSessionsAsync(_sessions.Values.ToArray());
            _disposed = true;
            disposal = _disposeTask;
        }

        return new ValueTask(disposal);
    }

    private async Task DisposeSessionsAsync(IReadOnlyList<Session> sessions)
    {
        var failures = new List<Exception>();
        try
        {
            foreach (var session in sessions)
            {
                var acquired = false;
                try
                {
                    await session.Gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    acquired = true;
                    await StopSessionAsync(session).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    failures.Add(exception);
                }
                finally
                {
                    if (acquired) session.Gate.Release();
                }
            }
        }
        finally
        {
            lock (_gate) _sessions.Clear();
        }

        if (failures.Count != 0)
            throw new AggregateException("One or more SC2 sessions failed during runtime disposal.", failures);
    }

    private Sc2MatchEvidenceValidation ValidateObserverCapture(Session session, ObserverWorker worker)
    {
        var manifestPath = Path.Combine(session.EvidenceWorkspace.RootPath, "observer-capture.json");
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("The observer capture manifest was not written.", manifestPath);

        var manifest = JsonSerializer.Deserialize<ObserverCaptureManifest>(
            File.ReadAllText(manifestPath), ObserverManifestJsonOptions)
            ?? throw new InvalidDataException("The observer capture manifest is empty.");

        var joined = worker.Joined.Task.IsCompletedSuccessfully
            ? worker.Joined.Task.Result
            : throw new InvalidDataException("The observer worker did not produce a successful join acknowledgement.");
        if (!string.Equals(manifest.Schema, "singularitybot.observer-capture.v1", StringComparison.Ordinal) ||
            manifest.ObserverPlayerId != joined.ObserverPlayerId ||
            manifest.ObservedPlayerId != session.ObserverTargetPlayerId ||
            manifest.ObservedPlayerId != joined.ObservedPlayerId ||
            manifest.ObserverPlayerId == 0 ||
            session.JoinBindings.Values.Any(binding => binding.Sc2PlayerId == manifest.ObserverPlayerId))
            throw new InvalidDataException("The observer manifest identity does not match the host-supervised observer and participant join bindings.");

        if (!string.Equals(manifest.TerminalStatus, "Ended", StringComparison.Ordinal) ||
            !string.Equals(manifest.ReplayPath, "observer-capture.SC2Replay", StringComparison.Ordinal))
            throw new InvalidDataException("The observer manifest does not describe the required terminal capture artifact.");

        if (manifest.CapturedAtUtc.Offset != TimeSpan.Zero ||
            manifest.TerminalObservedAtUtc.Offset != TimeSpan.Zero ||
            manifest.CapturedAtUtc < session.StartedAtUtc ||
            manifest.TerminalObservedAtUtc < manifest.CapturedAtUtc)
            throw new InvalidDataException("The observer capture timestamps are invalid or outside the active session.");

        if (manifest.PlayerResults is null || manifest.PlayerResults.Count != session.ExpectedParticipants.Count ||
            manifest.PlayerResults.Any(result => result is null))
            throw new InvalidDataException("The observer manifest has an invalid terminal result collection.");
        if (manifest.ReplayPlayerResults is null || manifest.ReplayPlayerResults.Count != session.ExpectedParticipants.Count ||
            manifest.ReplayPlayerResults.Any(result => result is null))
            throw new InvalidDataException("The observer manifest has an invalid ReplayInfo result collection.");

        var joins = session.JoinBindings.Values.ToArray();
        var terminalResults = manifest.PlayerResults.Select(result =>
        {
            var binding = joins.SingleOrDefault(join => join.Sc2PlayerId == result.PlayerId)
                ?? throw new InvalidDataException("A terminal result references a player outside the admitted participant joins.");
            return new Sc2ParticipantResultEvidence(binding.ParticipantId, result.PlayerId, result.Result);
        }).ToArray();

        var replayResults = manifest.ReplayPlayerResults.Select(result =>
            new Sc2ReplayPlayerResult(result.PlayerId, result.Result)).ToArray();

        var replay = new Sc2ReplayEvidence(
            "observer-capture",
            "observer-capture.SC2Replay",
            manifest.ReplayBytes,
            manifest.ReplaySha256,
            manifest.ReplaySha256,
            manifest.MapName,
            manifest.GameVersion,
            manifest.DataVersion,
            manifest.DataBuild,
            manifest.BaseBuild,
            Array.AsReadOnly(replayResults));

        var evidence = new Sc2MatchEvidence(
            1,
            session.MatchId,
            session.SessionId,
            session.ObserverSessionId,
            worker.Process.Id,
            manifest.TerminalStatus,
            session.AdapterVersion,
            manifest.GameVersion,
            manifest.DataVersion,
            manifest.DataBuild,
            manifest.BaseBuild,
            session.MapId,
            manifest.MapName,
            "completed",
            session.StartedAtUtc,
            manifest.TerminalObservedAtUtc,
            session.ExpectedParticipants,
            Array.AsReadOnly(joins),
            Array.AsReadOnly(terminalResults),
            replay)
        {
            ObserverClientProcessId = session.ObserverSc2Process?.Id ?? 0,
            ObserverExecutableSha256 = session.ObserverHostSha256
        };

        return Sc2MatchEvidenceValidator.Validate(
            evidence,
            session.MatchId,
            session.SessionId,
            session.ObserverSessionId,
            session.AdapterVersion,
            session.GameVersion,
            session.MapId,
            _options.ExpectedMapName,
            session.ExpectedParticipants,
            session.EvidenceWorkspace.RootPath,
            expectedObserverExecutableSha256: session.ObserverHostSha256);
    }

    private void ValidateMachinePaths()
    {
        if (!File.Exists(_options.StarCraftExecutablePath))
            throw new FileNotFoundException("The configured StarCraft II executable was not found.", _options.StarCraftExecutablePath);
        if (!Directory.Exists(_options.StarCraftWorkingDirectory))
            throw new DirectoryNotFoundException("The configured StarCraft II working directory was not found.");
        if (!File.Exists(_options.MapPath))
            throw new FileNotFoundException("The configured multiplayer map was not found.", _options.MapPath);
    }

    private static void ValidateLaunch(Sc2SessionLaunchRequest request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.MatchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SessionId);
        if (request.Participants is null || request.Participants.Count != 2)
            throw new InvalidOperationException("An SC2 process session requires exactly two participants.");
        if (request.Participants.Count(p => p.IsGameHost) != 1)
            throw new InvalidOperationException("Exactly one participant must own multiplayer game creation.");
        if (request.Participants.Select(p => p.ParticipantId).Distinct(StringComparer.Ordinal).Count() != 2)
            throw new InvalidOperationException("SC2 participant IDs must be unique.");
        if (request.Participants.Select(p => p.GamePort).Distinct().Count() != 2)
            throw new InvalidOperationException("Each participant SC2 process must have a distinct listener port.");
        if (request.ObserverGamePort is < 1 or > 65535 ||
            request.Participants.Any(p => p.GamePort == request.ObserverGamePort))
            throw new InvalidOperationException("The observer SC2 process requires a distinct valid listener port.");
        if (request.Participants.Any(p => p.BotBuild is null || p.GamePort is < 1 or > 65535 ||
            string.IsNullOrWhiteSpace(p.BotBuild.BuildId) ||
            p.BotBuild.ContentSha256 is not { Length: 64 } ||
            p.BotBuild.ContentSha256.Any(character => !Uri.IsHexDigit(character))))
            throw new InvalidOperationException("SC2 participant launch data is incomplete or invalid.");
        // The observer-hosted topology reserves one shared port plus two ports
        // for each of the two participant clients and the independent observer.
        // Keep this legacy two-participant runtime aligned with Sc2MatchProcessPlan
        // and Sc2ServerProfile so a future observer cannot collide with a lease.
        const int observerHostedMultiplayerPortCount = 7;
        if (request.StartPort < 1 ||
            request.StartPort > 65535 - observerHostedMultiplayerPortCount)
            throw new InvalidOperationException("The match-level StartPort cannot reserve the observer and participant multiplayer port block.");
        var multiplayerPortFirst = request.StartPort + 1;
        var multiplayerPortLast = request.StartPort + observerHostedMultiplayerPortCount;
        if (request.Participants.Any(p => p.GamePort >= multiplayerPortFirst && p.GamePort <= multiplayerPortLast) ||
            (request.ObserverGamePort >= multiplayerPortFirst && request.ObserverGamePort <= multiplayerPortLast))
            throw new InvalidOperationException("SC2 listener ports cannot overlap the observer and participant multiplayer port block.");
    }

    private ObserverWorker StartObserverWorker(
        Sc2ObserverHostArtifact artifact,
        Sc2SessionLaunchRequest request,
        Session session,
        uint observedPlayerId)
    {
        artifact.ValidateFor(artifact.Sha256);
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.GetFullPath(artifact.ExecutablePath),
            WorkingDirectory = Path.GetFullPath(artifact.PackageRootPath),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add($"--game-port={request.ObserverGamePort.ToString(CultureInfo.InvariantCulture)}");
        startInfo.ArgumentList.Add($"--start-port={request.StartPort.ToString(CultureInfo.InvariantCulture)}");
        startInfo.ArgumentList.Add($"--observed-player-id={observedPlayerId.ToString(CultureInfo.InvariantCulture)}");
        startInfo.ArgumentList.Add($"--output-directory={session.EvidenceWorkspace.RootPath}");
        startInfo.ArgumentList.Add($"--timeout-seconds={Math.Clamp((int)Math.Ceiling(_options.ObserverCaptureTimeout.TotalSeconds), 1, 3600)}");
        startInfo.ArgumentList.Add($"--max-replay-bytes={Sc2MatchEvidenceValidator.DefaultMaximumReplayBytes.ToString(CultureInfo.InvariantCulture)}");

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        var worker = new ObserverWorker
        {
            Process = process,
            ExpectedObservedPlayerId = observedPlayerId
        };
        process.OutputDataReceived += (_, eventArgs) => ObserveObserverOutput(worker, eventArgs.Data);
        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (!string.IsNullOrWhiteSpace(eventArgs.Data))
                worker.LastError = eventArgs.Data;
        };
        process.Exited += (_, _) =>
        {
            if (!worker.Joined.Task.IsCompleted)
                worker.Joined.TrySetException(new InvalidOperationException(
                    $"Observer worker exited before joining (exit code {SafeExitCode(process)}). {worker.LastError}".Trim()));
        };
        if (!process.Start())
            throw new InvalidOperationException("The host-pinned observer worker process could not be started.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return worker;
    }

    private static void ObserveObserverOutput(ObserverWorker worker, string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;

        const string prefix = "SC2_OBSERVER_JOINED observerPlayerId=";
        const string observedToken = " observedPlayerId=";
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
            return;

        var payload = line[prefix.Length..];
        var separator = payload.IndexOf(observedToken, StringComparison.Ordinal);
        if (separator <= 0 ||
            !uint.TryParse(payload.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out var observerId) ||
            !uint.TryParse(payload.AsSpan(separator + observedToken.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var observedId) ||
            observerId == 0 ||
            observedId != worker.ExpectedObservedPlayerId)
        {
            worker.Joined.TrySetException(new InvalidDataException(
                "Observer worker join acknowledgement did not match the host-bound participant player ID."));
            return;
        }

        worker.Joined.TrySetResult(new ObserverJoin(observerId, observedId));
    }

    private static async Task WaitForTcpListenerAsync(
        int port,
        TimeSpan timeout,
        Process process,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        Exception? lastError = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited)
                throw new InvalidOperationException(
                    $"The observer SC2 client exited before opening its listener (exit code {SafeExitCode(process)}).");

            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SocketException exception)
            {
                lastError = exception;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"The SC2 API listener on port {port} did not become ready.", lastError);
    }

    private static Process StartProcess(ProcessStartInfo startInfo)
    {
        var process = Process.Start(startInfo);
        return process ?? throw new InvalidOperationException($"Failed to start process '{startInfo.FileName}'.");
    }

    private static void AddArgument(ProcessStartInfo startInfo, string name, int value)
    {
        startInfo.ArgumentList.Add(name);
        startInfo.ArgumentList.Add(value.ToString(CultureInfo.InvariantCulture));
    }

    private static void AddArgument(ProcessStartInfo startInfo, string name, string value)
    {
        startInfo.ArgumentList.Add(name);
        startInfo.ArgumentList.Add(value);
    }

    private static void ObserveRunnerOutput(Runner runner, string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        const string joinedPrefix = "SC2_JOINED playerId=";
        const string resultPrefix = "SC2_RESULT playerId=";
        if (line.StartsWith(joinedPrefix, StringComparison.Ordinal) &&
            uint.TryParse(line.AsSpan(joinedPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var playerId))
            runner.Joined.TrySetResult(new RunnerJoin(playerId, DateTimeOffset.UtcNow));
        else if (line.StartsWith(resultPrefix, StringComparison.Ordinal))
        {
            var payload = line[resultPrefix.Length..];
            var separator = payload.IndexOf(" result=", StringComparison.Ordinal);
            if (separator > 0 &&
                uint.TryParse(payload.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out var resultPlayerId))
            {
                var result = payload[(separator + " result=".Length)..];
                if (!string.IsNullOrWhiteSpace(result))
                    runner.Result.TrySetResult(new RunnerResult(resultPlayerId, result));
            }
        }
    }

    private async ValueTask StopSessionAsync(Session session)
    {
        session.Stopping = true;
        var failures = new List<Exception>();

        // A failed proxy close must not prevent runner/SC2 process termination.
        foreach (var proxy in session.JoinProxies.Values)
        {
            try
            {
                await proxy.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        var processes = session.Runners.Select(r => r.Process).Concat(session.Sc2Processes).ToList();
        if (session.ObserverWorker is { } worker)
            processes.Add(worker.Process);

        // Request termination for every process before waiting on any one of them.
        // This prevents a slow first process from leaving the rest of the match alive.
        var killFailures = new Dictionary<Process, Exception>();
        foreach (var process in processes)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // A process that was never started or has already been disposed is not
                // a live child that this session can still terminate.
            }
            catch (System.ComponentModel.Win32Exception exception)
            {
                killFailures[process] = exception;
            }
            catch (Exception exception)
            {
                // Preserve the failure but continue issuing termination requests to
                // every other process owned by this session.
                killFailures[process] = exception;
            }
        }

        foreach (var process in processes)
        {
            try
            {
                if (!process.HasExited)
                    await process.WaitForExitAsync()
                        .WaitAsync(_options.ProcessStopTimeout).ConfigureAwait(false);
                if (process.HasExited)
                    process.WaitForExit(); // Drain redirected stdout/stderr callbacks before persisting diagnostics.
            }
            catch (TimeoutException exception)
            {
                var killFailure = killFailures.GetValueOrDefault(process);
                failures.Add(new TimeoutException(
                    $"SC2 session process {SafeProcessId(process)} did not exit within {_options.ProcessStopTimeout} after termination was requested.",
                    killFailure is null ? exception : new AggregateException(exception, killFailure)));
            }
            catch (InvalidOperationException)
            {
                // The process was not started or its handle was already disposed.
            }
            catch (Exception exception)
            {
                failures.Add(new InvalidOperationException(
                    $"Failed while confirming termination of SC2 session process {SafeProcessId(process)}.", exception));
            }
            finally
            {
                process.Dispose();
            }
        }

        try
        {
            await PersistRunnerDiagnosticsAsync(session).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failures.Add(new IOException("Failed to persist bounded participant runner diagnostics.", exception));
        }

        if (failures.Count != 0)
            throw new AggregateException("One or more SC2 session resources failed to shut down cleanly.", failures);
    }

    private static async Task PersistRunnerDiagnosticsAsync(Session session)
    {
        if (session.RunnerDiagnosticsPersisted)
            return;

        var entries = session.Runners.Select(runner =>
        {
            var output = runner.SnapshotDiagnostics();
            return new RunnerDiagnosticEntry(
                runner.ParticipantId,
                runner.ProcessId,
                runner.ExitCode,
                runner.ExitedAtUtc,
                runner.LastError,
                output.DroppedStandardOutputLines,
                output.DroppedStandardErrorLines,
                output.StandardOutput,
                output.StandardError);
        }).ToArray();

        var manifest = new RunnerDiagnosticsManifest(
            "server-sc2.runner-diagnostics.v1",
            session.MatchId,
            session.SessionId,
            DateTimeOffset.UtcNow,
            Array.AsReadOnly(entries));
        var path = Path.Combine(session.EvidenceWorkspace.RootPath, "runner-diagnostics.json");
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(
            stream, manifest, new JsonSerializerOptions { WriteIndented = true }).ConfigureAwait(false);
        session.RunnerDiagnosticsPersisted = true;
    }

    private static int SafeProcessId(Process process)
    {
        try { return process.Id; }
        catch (InvalidOperationException) { return -1; }
    }

    private static int SafeExitCode(Process process)
    {
        try { return process.HasExited ? process.ExitCode : -1; }
        catch (InvalidOperationException) { return -1; }
    }

    private static Sc2RuntimeSessionSnapshot Failed(Session session, string code, string message) =>
        new(session.MatchId, session.SessionId, GameSessionState.Failed, DateTimeOffset.UtcNow, code, message);
}


/// <summary>
/// Fail-closed lifecycle gate. Runner stdout and caller-supplied booleans are deliberately
/// not inputs: only a passing result created by Sc2MatchEvidenceValidator can complete a match.
/// </summary>
public static class Sc2MatchCompletionGate
{
    public static GameSessionState Evaluate(Sc2MatchEvidenceValidation? evidence) =>
        evidence is { IsValid: true }
            ? GameSessionState.Completed
            : GameSessionState.Running;
}
