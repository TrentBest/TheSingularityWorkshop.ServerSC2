using System.Text.Json;
using ServerSC2.Core;
using ServerSC2.ServerAppAdapter;
using ServerApp.Core;
using ServerSC2.ContractChecks;

var checks = new (string Name, Action Run)[]
{
    ("authoring proposal pins exact build, contracts, catalogue, and payload integrity", Sc2BotAuthoringProposalContractChecks.Run),
    ("observer host resolver requires a trusted executable digest and rejects tampering", Sc2ObserverHostResolverContractChecks.Run),
    ("host relay ignores runner identity markers and binds SC2 JoinGame acknowledgements", Sc2ObserverRuntimeContractChecks.Run),
    ("host relay creates the private game, validates handshakes, and captures JoinGame identity", Sc2JoinGameWebSocketProxyContractChecks.Run),
    ("valid profile is accepted", ValidProfileIsAccepted),
    ("overlapping port ranges are rejected", OverlappingRangesAreRejected),
    ("profile port overlap uses the actual SC2 PortSet range", ProfileUsesActualPortSetRange),
    ("insufficient port capacity is rejected", InsufficientCapacityIsRejected),
    ("leases allocate participant listeners and an observer-capable multiplayer block", LeasesAreDistinct),
    ("leases size participant ports and multiplayer blocks by format", VariableParticipantLease),
    ("pool enforces maximum concurrency", PoolEnforcesCapacity),
    ("disposing a lease makes its slot reusable", DisposedLeaseIsReusable),
    ("lease disposal is idempotent", LeaseDisposalIsIdempotent),
    ("adapter maps immutable ServerApp assignments", AdapterMapsAssignment),
    ("adapter rejects mismatched observed match identity", AdapterRejectsMismatchedObservedMatch),
    ("adapter rejects wrong game before allocating ports", AdapterRejectsWrongGame),
    ("adapter releases a lease when runtime startup fails", AdapterReleasesOnStartupFailure),
    ("trusted host factory binds the immutable package store resolver", HostFactoryBindsPackageStore),
    ("trusted host factory rejects unsupported topology and map mismatch", HostFactoryRejectsUnsupportedConfiguration),
    ("observer process plan isolates CreateGame authority", ObserverPlanIsolatesCreateGame),
    ("observer process plan constructs bounded topologies without claiming SC2 capacity", ObserverPlanScales),
    ("observer process plan rejects invalid build and port boundaries", ObserverPlanRejectsInvalidBoundaries),
    ("observer process plan reserves the exact SC2 PortSet range", ObserverPlanReservesExactPortSetRange),
    ("production runtime enforces the same SC2 PortSet range", RuntimeEnforcesExactPortSetRange),
    ("observer process plan requires pinned runtime metadata", ObserverPlanRequiresRuntimeMetadata),
    ("observer process plan snapshots caller-owned participant collections", ObserverPlanSnapshotsParticipants),
    ("observer process plan enumerates caller-owned participant collection once", ObserverPlanEnumeratesParticipantsOnce),
    ("observer process plan rejects null participant entries", ObserverPlanRejectsNullParticipant),
    ("observer process plan preserves multi-team and FFA assignments", ObserverPlanPreservesTeamAssignments),
    ("observer process plan rejects duplicate participant identities and ports", ObserverPlanRejectsDuplicateIdentityAndPorts),
    ("SC2API JoinGame response parser extracts server-reported player identity", Sc2JoinGameResponseParserExtractsPlayerId),
    ("SC2API JoinGame response parser ignores unrelated responses", Sc2JoinGameResponseParserIgnoresOtherResponses),
    ("SC2API JoinGame response parser rejects malformed and failed responses", Sc2JoinGameResponseParserRejectsInvalidResponses),
    ("runner result markers cannot complete a match", RunnerMarkersCannotCompleteMatch),
    ("only complete assignment-bound observation and replay evidence completes a match", ValidEvidenceCompletesMatch),
    ("participant-runner JoinGame markers cannot authorize evidence attribution", EvidenceRejectsRunnerJoinProvenance),
    ("completion validator requires independently verified replay bytes", EvidenceRequiresReplayByteVerification),
    ("evidence rejects missing or mismatched participant results", EvidenceRejectsParticipantResultFailures),
    ("evidence rejects undecided and invalid replay results", EvidenceRejectsInvalidResults),
    ("evidence rejects replay digest, size, map, and build mismatches", EvidenceRejectsReplayFailures),
    ("evidence rejects incomplete provenance and assignment mismatch", EvidenceRejectsProvenanceFailures),
    ("replay artifact verifier hashes bytes from the trusted evidence root", ReplayArtifactVerifierAcceptsExactBytes),
    ("replay artifact verifier rejects tampered bytes", ReplayArtifactVerifierRejectsTampering),
    ("replay artifact verifier rejects path traversal and rooted paths", ReplayArtifactVerifierRejectsUnsafePaths),
    ("replay artifact verifier enforces actual byte-size bounds", ReplayArtifactVerifierRejectsOversizedBytes),
    ("runtime requires an explicit trusted evidence-store root", RuntimeRequiresEvidenceStoreRoot),
    ("host evidence workspaces are isolated and retained for explicit cleanup", EvidenceWorkspacesAreIsolatedAndRetained)
};

var failures = new List<string>();
var results = new List<object>(checks.Length);
foreach (var check in checks)
{
    try
    {
        check.Run();
        results.Add(new { name = check.Name, status = "passed", failure = (string?)null });
        Console.WriteLine($"PASS {check.Name}");
    }
    catch (Exception exception)
    {
        failures.Add($"{check.Name}: {exception.Message}");
        results.Add(new { name = check.Name, status = "failed", failure = exception.ToString() });
        Console.WriteLine($"FAIL {check.Name}: {exception.Message}");
    }
}

var report = new
{
    schemaVersion = 1,
    total = results.Count,
    passed = results.Count - failures.Count,
    failed = failures.Count,
    checks = results
};
var reportPath = Path.Combine(Environment.CurrentDirectory, "contract-check-results.json");
File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
{
    WriteIndented = true
}));
Console.WriteLine($"{report.passed}/{report.total} checks passed. Machine-readable report: {reportPath}");
return failures.Count == 0 ? 0 : 1;


static Sc2ServerProfile ValidProfile() => new(
    "sc2-local-1v1", "0.1.0", "5.0.14", "AbyssalReefLE",
    5000, 5011, 6000, 6024, 4);

static void ValidProfileIsAccepted() =>
    Assert(ValidProfile().Validate().Count == 0, "Expected valid profile.");

static void OverlappingRangesAreRejected()
{
    var profile = ValidProfile() with { GamePortFirst = 6000, GamePortLast = 6018 };
    Assert(profile.Validate().Contains("profile.port-ranges.overlap"), "Expected overlap rejection.");
}

static void ProfileUsesActualPortSetRange()
{
    var basePort = ValidProfile() with
    {
        GamePortFirst = 6000,
        GamePortLast = 6000,
        MaximumConcurrentMatches = 1
    };
    Assert(!basePort.Validate().Contains("profile.port-ranges.overlap"),
        "The unused StartPort base value was incorrectly treated as an occupied PortSet port.");

    var finalPort = ValidProfile() with
    {
        GamePortFirst = 6007,
        GamePortLast = 6007,
        MaximumConcurrentMatches = 1
    };
    Assert(finalPort.Validate().Contains("profile.port-ranges.overlap"),
        "The final occupied PortSet port was omitted from profile overlap validation.");
}

static void InsufficientCapacityIsRejected()
{
    var errors = (ValidProfile() with { MaximumConcurrentMatches = 5 }).Validate();
    Assert(errors.Contains("profile.game-port-capacity.insufficient"), "Expected game-port capacity rejection.");
    Assert(errors.Contains("profile.start-port-capacity.insufficient"), "Expected start-port capacity rejection.");
}

static void LeasesAreDistinct()
{
    var pool = new Sc2PortLeasePool(ValidProfile());
    Assert(pool.TryAcquire(out var first) && first is not null, "First lease failed.");
    Assert(pool.TryAcquire(out var second) && second is not null, "Second lease failed.");
    using (first)
    using (second)
    {
        Assert(first!.HostGamePort != first.JoinerGamePort, "The two listeners must differ.");
        Assert(second!.HostGamePort != second.JoinerGamePort, "The two listeners must differ.");
        Assert(new[] { first.HostGamePort, first.JoinerGamePort, first.ObserverGamePort }
            .Intersect(new[] { second.HostGamePort, second.JoinerGamePort, second.ObserverGamePort }).Count() == 0,
            "Concurrent participant/observer listener ports collided.");
        Assert(first.ObserverGamePort != first.HostGamePort && first.ObserverGamePort != first.JoinerGamePort,
            "Observer listener must be distinct from both participant listeners.");
        Assert(first.StartPort != second.StartPort, "Multiplayer block bases collided.");
        Assert(first.StartPort + 7 < second.StartPort || second.StartPort + 7 < first.StartPort,
            "Concurrent multiplayer port blocks overlapped.");
        Assert(first.HostGamePort != first.StartPort && first.JoinerGamePort != first.StartPort + 1,
            "Listener and multiplayer ports collided.");
    }
}

static void VariableParticipantLease()
{
    var profile = ValidProfile() with
    {
        GamePortLast = 5015,
        StartPortLast = 6031,
        MaximumParticipantsPerMatch = 3
    };
    Assert(profile.Validate().Count == 0, "Expected the three-participant profile to be valid.");

    var pool = new Sc2PortLeasePool(profile);
    Assert(pool.TryAcquire(2, out var twoPlayer) && twoPlayer is not null, "Two-participant lease failed.");
    Assert(pool.TryAcquire(3, out var threePlayer) && threePlayer is not null, "Three-participant lease failed.");
    using (twoPlayer)
    using (threePlayer)
    {
        Assert(twoPlayer!.ParticipantGamePorts.Count == 2, "Two-participant lease has the wrong participant listener count.");
        Assert(threePlayer!.ParticipantGamePorts.Count == 3, "Three-participant lease has the wrong participant listener count.");
        Assert(!twoPlayer.ParticipantGamePorts.Contains(twoPlayer.ObserverGamePort) &&
            !threePlayer.ParticipantGamePorts.Contains(threePlayer.ObserverGamePort),
            "Observer listener must not be assigned to a participant.");
        Assert(twoPlayer.MultiplayerPortCount == 9 && threePlayer.MultiplayerPortCount == 9,
            "The lease did not reserve the profile's observer-plus-participant multiplayer footprint.");
        Assert(new[] { twoPlayer.ParticipantGamePorts[0], twoPlayer.ParticipantGamePorts[1], twoPlayer.ObserverGamePort }
            .Intersect(new[] { threePlayer.ParticipantGamePorts[0], threePlayer.ParticipantGamePorts[1],
                threePlayer.ParticipantGamePorts[2], threePlayer.ObserverGamePort }).Count() == 0,
            "Participant/observer listener ranges collided.");
        var firstBlock = Enumerable.Range(twoPlayer.StartPort, twoPlayer.MultiplayerPortCount + 1);
        var secondBlock = Enumerable.Range(threePlayer.StartPort, threePlayer.MultiplayerPortCount + 1);
        Assert(!firstBlock.Intersect(secondBlock).Any(), "Multiplayer port blocks collided.");
    }

    Assert(!pool.TryAcquire(4, out _), "The pool accepted more participants than the profile allows.");
}

static void PoolEnforcesCapacity()
{
    var pool = new Sc2PortLeasePool(ValidProfile());
    var leases = new List<Sc2PortLease>();
    try
    {
        for (var i = 0; i < 4; i++)
        {
            Assert(pool.TryAcquire(out var lease) && lease is not null, $"Lease {i} failed.");
            leases.Add(lease!);
        }
        Assert(!pool.TryAcquire(out _), "Pool exceeded configured capacity.");
        Assert(pool.ActiveLeaseCount == 4, "Unexpected active lease count.");
    }
    finally
    {
        foreach (var lease in leases) lease.Dispose();
    }
}

static void DisposedLeaseIsReusable()
{
    var pool = new Sc2PortLeasePool(ValidProfile());
    Assert(pool.TryAcquire(out var first) && first is not null, "First lease failed.");
    var firstGamePort = first!.HostGamePort;
    first.Dispose();
    Assert(pool.TryAcquire(out var second) && second is not null, "Lease after release failed.");
    using (second)
        Assert(second!.HostGamePort == firstGamePort, "Released slot was not reused.");
}

static void LeaseDisposalIsIdempotent()
{
    var pool = new Sc2PortLeasePool(ValidProfile());
    Assert(pool.TryAcquire(out var lease) && lease is not null, "Lease failed.");
    lease!.Dispose();
    lease.Dispose();
    Assert(pool.ActiveLeaseCount == 0, "Lease was not released exactly once.");
}


static Sc2SessionLaunchRequest ObserverLaunchRequest(int participantCount)
{
    var participants = Enumerable.Range(0, participantCount)
        .Select(index => new Sc2ParticipantLaunch(
            $"p{index + 1}",
            $"team-{index / 2 + 1}",
            new BotBuildReference($"bot-{index + 1}", $"build-{index + 1}", new string("abcdef0123456789"[index % 16], 64)),
            5000 + index,
            index == 0))
        .ToArray();
    return new Sc2SessionLaunchRequest(
        "match-observer", "session-observer", "0.1.0", "5.0.14", "AbyssalReefLE",
        6000, 5900, Array.AsReadOnly(participants));
}

static void ObserverPlanIsolatesCreateGame()
{
    var plan = Sc2MatchProcessPlan.Create(ObserverLaunchRequest(2));
    Assert(plan.Sc2Clients.Count == 3, "Expected one observer and two participant SC2 clients.");
    Assert(plan.BotRunners.Count == 2, "Expected one bot runner per participant.");
    Assert(plan.Sc2Clients.Count(client => client.Role == Sc2ProcessRole.Observer) == 1,
        "Expected exactly one observer process.");
    Assert(plan.Sc2Clients.Count(client => client.HasCreateGameAuthority) == 1,
        "Expected exactly one CreateGame authority.");
    var observer = plan.Sc2Clients.Single(client => client.Role == Sc2ProcessRole.Observer);
    Assert(observer.ParticipantId is null && observer.GamePort == 5900 && !observer.HasCreateGameAuthority,
        "Observer must have its own listener, remain a distinct non-participant, and not own CreateGame authority.");
    var participants = plan.Sc2Clients.Where(client => client.Role == Sc2ProcessRole.Participant).ToArray();
    Assert(participants[0].HasCreateGameAuthority &&
        participants.Skip(1).All(client => !client.HasCreateGameAuthority),
        "Only Participant A may own CreateGame authority.");
    Assert(participants.All(client => client.ParticipantId is not null && client.GamePort is not null),
        "Every participant SC2 client must have its own identity and listener port.");
}

static void ObserverPlanScales()
{
    for (var count = 2; count <= 8; count++)
    {
        var plan = Sc2MatchProcessPlan.Create(ObserverLaunchRequest(count));
        Assert(plan.Sc2Clients.Count == count + 1, $"Expected {count + 1} SC2 clients for {count} participants.");
        Assert(plan.BotRunners.Count == count, $"Expected {count} runners for {count} participants.");
        Assert(plan.Sc2Clients.Select(client => client.ClientOrdinal).Distinct().Count() == count + 1,
            "SC2 client ordinals must be unique.");
    }

    var maximumPlan = Sc2MatchProcessPlan.Create(ObserverLaunchRequest(64));
    Assert(maximumPlan.Sc2Clients.Count == 65 && maximumPlan.BotRunners.Count == 64,
        "The defensive topology-planning ceiling did not produce one observer plus 64 player clients.");
    AssertThrows(() => Sc2MatchProcessPlan.Create(ObserverLaunchRequest(65)), "between 2 and 64");

    var invalid = ObserverLaunchRequest(2);
    var secondParticipantWithAuthority = invalid with
    {
        Participants = Array.AsReadOnly(invalid.Participants.Select((participant, index) =>
            index == 1 ? participant with { IsGameHost = true } : participant).ToArray())
    };
    try
    {
        Sc2MatchProcessPlan.Create(secondParticipantWithAuthority);
        throw new InvalidOperationException("Expected non-host participant CreateGame authority to be rejected.");
    }
    catch (InvalidOperationException exception) when (exception.Message.Contains("Only Participant A", StringComparison.Ordinal)) { }

    var observerOnlyHost = invalid with
    {
        Participants = Array.AsReadOnly(invalid.Participants.Select(participant =>
            participant with { IsGameHost = false }).ToArray())
    };
    try
    {
        Sc2MatchProcessPlan.Create(observerOnlyHost);
        throw new InvalidOperationException("Expected missing Participant A CreateGame authority to be rejected.");
    }
    catch (InvalidOperationException exception) when (exception.Message.Contains("Only Participant A", StringComparison.Ordinal)) { }
}

static void ObserverPlanRejectsInvalidBoundaries()
{
    var valid = ObserverLaunchRequest(2);
    var invalidHash = valid with
    {
        Participants = Array.AsReadOnly(valid.Participants.Select((participant, index) =>
            index == 0 ? participant with
            {
                BotBuild = participant.BotBuild with { ContentSha256 = "not-a-sha256" }
            } : participant).ToArray())
    };
    AssertThrows(() => Sc2MatchProcessPlan.Create(invalidHash), "SHA-256");

    var overlappingListener = valid with
    {
        Participants = Array.AsReadOnly(valid.Participants.Select((participant, index) =>
            index == 0 ? participant with { GamePort = 6001 } : participant).ToArray())
    };
    AssertThrows(() => Sc2MatchProcessPlan.Create(overlappingListener), "cannot overlap");

    var overflowingBlock = valid with { StartPort = 65530 };
    AssertThrows(() => Sc2MatchProcessPlan.Create(overflowingBlock), "cannot reserve");
}

static void ObserverPlanReservesExactPortSetRange()
{
    var valid = ObserverLaunchRequest(2);
    var basePort = valid.StartPort;

    var listenerAtBase = valid with
    {
        Participants = Array.AsReadOnly(valid.Participants.Select((participant, index) =>
            index == 0 ? participant with { GamePort = basePort } : participant).ToArray())
    };
    _ = Sc2MatchProcessPlan.Create(listenerAtBase);

    var participantAtFinalPort = valid with
    {
        Participants = Array.AsReadOnly(valid.Participants.Select((participant, index) =>
            index == 0 ? participant with { GamePort = basePort + 7 } : participant).ToArray())
    };
    AssertThrows(() => Sc2MatchProcessPlan.Create(participantAtFinalPort), "cannot overlap");

    var observerAtFinalPort = valid with { ObserverGamePort = basePort + 7 };
    AssertThrows(() => Sc2MatchProcessPlan.Create(observerAtFinalPort), "outside the multiplayer port block");

    // Seven occupied ports are StartPort+1 through StartPort+7. The final legal
    // base therefore leaves the seventh port exactly at 65535.
    _ = Sc2MatchProcessPlan.Create(valid with { StartPort = 65528 });
    AssertThrows(() => Sc2MatchProcessPlan.Create(valid with { StartPort = 65529 }), "cannot reserve");
}

static void RuntimeEnforcesExactPortSetRange()
{
    var storeRoot = Path.Combine(Path.GetTempPath(), "server-sc2-port-store-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(storeRoot);
    var runtime = new Sc2ProcessSessionRuntime(
        ValidRuntimeOptions(),
        new FileSystemSc2BotRunnerResolver(storeRoot));
    try
    {
        var valid = ObserverLaunchRequest(2);
        var participantAtFinalPort = valid with
        {
            Participants = Array.AsReadOnly(valid.Participants.Select((participant, index) =>
                index == 0 ? participant with { GamePort = valid.StartPort + 7 } : participant).ToArray())
        };
        AssertThrows(() => runtime.StartAsync(participantAtFinalPort).AsTask().GetAwaiter().GetResult(),
            "cannot overlap");

        var observerAtFinalPort = valid with { ObserverGamePort = valid.StartPort + 7 };
        AssertThrows(() => runtime.StartAsync(observerAtFinalPort).AsTask().GetAwaiter().GetResult(),
            "cannot overlap");

        AssertThrows(() => runtime.StartAsync(valid with { StartPort = 65529 }).AsTask().GetAwaiter().GetResult(),
            "cannot reserve");

        // The base is not occupied. A listener may use it; the subsequent local
        // executable preflight should be the first failure, not the PortSet guard.
        var listenerAtBase = valid with
        {
            Participants = Array.AsReadOnly(valid.Participants.Select((participant, index) =>
                index == 0 ? participant with { GamePort = valid.StartPort } : participant).ToArray())
        };
        try
        {
            runtime.StartAsync(listenerAtBase).AsTask().GetAwaiter().GetResult();
            throw new InvalidOperationException("Expected the missing local SC2 executable to stop this preflight.");
        }
        catch (FileNotFoundException exception) when (
            exception.Message.Contains("configured StarCraft II executable was not found", StringComparison.Ordinal))
        {
        }
    }
    finally
    {
        runtime.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Directory.Delete(storeRoot, recursive: true);
    }
}

static void ObserverPlanRequiresRuntimeMetadata()
{
    var valid = ObserverLaunchRequest(2);
    var invalidRequests = new[]
    {
        valid with { AdapterVersion = "" },
        valid with { GameVersion = "" },
        valid with { MapId = "" }
    };

    foreach (var request in invalidRequests)
    {
        try
        {
            Sc2MatchProcessPlan.Create(request);
            throw new InvalidOperationException("Expected missing runtime metadata to be rejected.");
        }
        catch (ArgumentException) { }
    }
}

static void ObserverPlanSnapshotsParticipants()
{
    var valid = ObserverLaunchRequest(2);
    var callerOwned = valid.Participants.ToList();
    var request = valid with { Participants = callerOwned };
    var plan = Sc2MatchProcessPlan.Create(request);

    callerOwned[0] = callerOwned[0] with { ParticipantId = "mutated-after-plan" };
    callerOwned.Clear();

    Assert(plan.BotRunners.Count == 2, "The plan changed after its source collection was mutated.");
    Assert(plan.BotRunners[0].ParticipantId == "p1",
        "The plan retained a mutable participant collection instead of its validated snapshot.");
}

static void ObserverPlanEnumeratesParticipantsOnce()
{
    var valid = ObserverLaunchRequest(2);
    var oneShot = new OneShotParticipantList(valid.Participants);
    var request = valid with { Participants = oneShot };

    var plan = Sc2MatchProcessPlan.Create(request);
    Assert(oneShot.EnumerationCount == 1, "The caller-owned participant collection was enumerated more than once.");
    Assert(plan.BotRunners.Count == 2, "The plan did not retain the complete participant snapshot.");
}

static void ObserverPlanRejectsNullParticipant()
{
    var valid = ObserverLaunchRequest(2);
    var participants = valid.Participants.ToList();
    participants[0] = null!;
    var request = valid with { Participants = participants };
    AssertThrows(() => Sc2MatchProcessPlan.Create(request), "null participant");
}

static void ObserverPlanPreservesTeamAssignments()
{
    var teamMatch = ObserverLaunchRequest(6) with
    {
        Participants = Array.AsReadOnly(Enumerable.Range(0, 6)
            .Select(index => new Sc2ParticipantLaunch(
                $"team-player-{index + 1}",
                $"team-{index / 2 + 1}",
                new BotBuildReference($"bot-{index + 1}", $"build-{index + 1}",
                    new string("abcdef0123456789"[index % 16], 64)),
                5100 + index,
                index == 0))
            .ToArray())
    };
    var teamPlan = Sc2MatchProcessPlan.Create(teamMatch);
    Assert(teamPlan.BotRunners.Select(p => p.TeamId)
        .SequenceEqual(new[] { "team-1", "team-1", "team-2", "team-2", "team-3", "team-3" }),
        "The process plan changed the 2v2v2 team assignment.");

    var ffaMatch = ObserverLaunchRequest(8) with
    {
        Participants = Array.AsReadOnly(Enumerable.Range(0, 8)
            .Select(index => new Sc2ParticipantLaunch(
                $"ffa-player-{index + 1}",
                $"ffa-team-{index + 1}",
                new BotBuildReference($"ffa-bot-{index + 1}", $"ffa-build-{index + 1}",
                    new string("abcdef0123456789"[index % 16], 64)),
                5200 + index,
                index == 0))
            .ToArray())
    };
    var ffaPlan = Sc2MatchProcessPlan.Create(ffaMatch);
    Assert(ffaPlan.BotRunners.Select(p => p.TeamId).Distinct(StringComparer.Ordinal).Count() == 8,
        "The process plan collapsed independent FFA entrants into shared teams.");
    Assert(ffaPlan.BotRunners.Count == 8 && ffaPlan.Sc2Clients.Count == 9,
        "The FFA process plan did not retain one runner and player client per entrant plus the observer.");
}

static void ObserverPlanRejectsDuplicateIdentityAndPorts()
{
    var valid = ObserverLaunchRequest(2);
    var duplicateIdentity = valid with
    {
        Participants = Array.AsReadOnly(valid.Participants.Select((p, index) =>
            index == 1 ? p with { ParticipantId = valid.Participants[0].ParticipantId } : p).ToArray())
    };
    AssertThrows(() => Sc2MatchProcessPlan.Create(duplicateIdentity), "participant IDs must be unique");

    var duplicatePort = valid with
    {
        Participants = Array.AsReadOnly(valid.Participants.Select((p, index) =>
            index == 1 ? p with { GamePort = valid.Participants[0].GamePort } : p).ToArray())
    };
    AssertThrows(() => Sc2MatchProcessPlan.Create(duplicatePort), "distinct listener port");
}

static Sc2MatchEvidence ValidMatchEvidence()
{
    var expected = new[]
    {
        new Sc2ExpectedParticipant("p1", "team-a", "build-a", new string('a', 64)),
        new Sc2ExpectedParticipant("p2", "team-b", "build-b", new string('b', 64))
    };
    var terminal = new[]
    {
        new Sc2ParticipantResultEvidence("p1", 1, "Victory"),
        new Sc2ParticipantResultEvidence("p2", 2, "Defeat")
    };
    var replayBytes = System.Text.Encoding.UTF8.GetBytes("server-sc2-fixture-replay");
    var replayDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(replayBytes));
    var replay = new Sc2ReplayEvidence(
        "replay-001", "artifacts/replay.SC2Replay", replayBytes.Length,
        replayDigest, replayDigest,
        "AbyssalReefLE", "5.0.14", "data-version", 12345, 12345,
        [
            new Sc2ReplayPlayerResult(2, "Defeat"),
            new Sc2ReplayPlayerResult(1, "Victory")
        ]);
    var now = DateTimeOffset.UtcNow;
    return new Sc2MatchEvidence(
        1, "match-001", "session-001", "observer-session-001", 1234, "Ended",
        "0.1.0", "5.0.14", "data-version", 12345, 12345,
        "AbyssalReefLE", "AbyssalReefLE", "completed", now, now.AddSeconds(1),
        Array.AsReadOnly(expected),
        [
            new Sc2ParticipantJoinEvidence("p1", 1, now)
            {
                Source = Sc2ParticipantJoinEvidenceSource.HostObservedProtocol
            },
            new Sc2ParticipantJoinEvidence("p2", 2, now)
            {
                Source = Sc2ParticipantJoinEvidenceSource.HostObservedProtocol
            }
        ],
        Array.AsReadOnly(terminal), replay)
    {
        ObserverClientProcessId = 1235,
        ObserverExecutableSha256 = new string('c', 64)
    };
}

static Sc2MatchEvidenceValidation ValidateEvidence(
    Sc2MatchEvidence evidence,
    byte[]? actualReplayBytes = null)
{
    var root = Path.Combine(Path.GetTempPath(), "server-sc2-evidence-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        if (evidence.Replay is not null)
        {
            var replayBytes = actualReplayBytes ??
                System.Text.Encoding.UTF8.GetBytes("server-sc2-fixture-replay");
            File.WriteAllBytes(Path.Combine(root, "replay.SC2Replay"), replayBytes);
            evidence = evidence with { Replay = evidence.Replay with { Location = "replay.SC2Replay" } };
        }

        return Sc2MatchEvidenceValidator.Validate(
            evidence, "match-001", "session-001", "observer-session-001", "0.1.0", "5.0.14",
            "AbyssalReefLE", "AbyssalReefLE",
            [
                new Sc2ExpectedParticipant("p1", "team-a", "build-a", new string('a', 64)),
                new Sc2ExpectedParticipant("p2", "team-b", "build-b", new string('b', 64))
            ],
            root,
            expectedObserverExecutableSha256: new string('c', 64));
    }
    finally { Directory.Delete(root, recursive: true); }
}

static void RunnerMarkersCannotCompleteMatch()
{
    // Runner stdout is not accepted by the completion gate. No evidence object means no completion.
    Assert(Sc2MatchCompletionGate.Evaluate(null) == GameSessionState.Running,
        "Runner result markers alone must never complete a match.");
}

static void Sc2JoinGameResponseParserExtractsPlayerId()
{
    // Response.join_game is field 2; ResponseJoinGame.player_id is nested field 1.
    var payload = new byte[] { 0x12, 0x02, 0x08, 0x2A };
    Assert(Sc2ApiJoinGameResponseParser.ReadPlayerId(payload) == 42,
        "The parser did not extract the SC2 server's JoinGame player ID.");

    // Unrelated response.oneof data and the top-level response ID may surround the join response.
    var withOtherFields = new byte[] { 0x0A, 0x00, 0x12, 0x03, 0x08, 0xAC, 0x02, 0x88, 0x06, 0x01 };
    Assert(Sc2ApiJoinGameResponseParser.ReadPlayerId(withOtherFields) == 300,
        "The parser did not skip unrelated SC2API response fields.");
}

static void Sc2JoinGameResponseParserIgnoresOtherResponses()
{
    Assert(Sc2ApiJoinGameResponseParser.ReadPlayerId(new byte[] { 0x0A, 0x00 }) is null,
        "A non-JoinGame SC2API response was misidentified as a JoinGame acknowledgement.");
    Assert(Sc2ApiJoinGameResponseParser.ReadPlayerId(Array.Empty<byte>()) is null,
        "An empty response unexpectedly produced a player identity.");
}

static void Sc2JoinGameResponseParserRejectsInvalidResponses()
{
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(new byte[] { 0x12, 0x02, 0x10, 0x01 }),
        "SC2 rejected");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(new byte[] { 0x12, 0x02, 0x08, 0x00 }),
        "invalid player_id");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(new byte[] { 0x12, 0x80 }),
        "varint");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(
            new byte[] { 0x12, 0x02, 0x08, 0x01, 0x12, 0x02, 0x08, 0x02 }),
        "duplicate Response.join_game");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(new byte[] { 0x12, 0x04, 0x08, 0x01, 0x08, 0x02 }),
        "duplicate player_id");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(new byte[] { 0x00 }),
        "invalid protobuf field number");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x10 }),
        "invalid protobuf field number");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(
            new byte[] { 0x12, 0x05, 0x80, 0x80, 0x80, 0x80, 0x10 }),
        "invalid protobuf field number");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(new byte[] { 0x0B }),
        "unsupported wire type");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(new byte[] { 0x12, 0x02, 0x08, 0x80 }),
        "ended inside a varint");
    AssertInvalidDataThrows(
        () => Sc2ApiJoinGameResponseParser.ReadPlayerId(
            new byte[] { 0x12, 0x0C, 0x08, 0x01, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x02 }),
        "exceeds 64 bits");
}

static void ValidEvidenceCompletesMatch()
{
    var validation = ValidateEvidence(ValidMatchEvidence());
    Assert(validation.IsValid, $"Expected valid evidence, got: {string.Join(", ", validation.Diagnostics)}");
    Assert(Sc2MatchCompletionGate.Evaluate(validation) == GameSessionState.Completed,
        "A passing assignment-bound observation and replay validation should complete the match.");
}

static void EvidenceRejectsRunnerJoinProvenance()
{
    var validEvidence = ValidMatchEvidence();
    var evidence = validEvidence with
    {
        JoinBindings = Array.AsReadOnly(validEvidence.JoinBindings.Select(binding => binding with
        {
            Source = Sc2ParticipantJoinEvidenceSource.ParticipantRunnerStdout
        }).ToArray())
    };
    var validation = ValidateEvidence(evidence);
    Assert(validation.Diagnostics.Contains("evidence.join-bindings.source-untrusted"),
        "Participant-controlled stdout was accepted as authoritative player identity.");
    Assert(Sc2MatchCompletionGate.Evaluate(validation) == GameSessionState.Running,
        "Runner-sourced player identity must never authorize completion.");
}


static void EvidenceRequiresReplayByteVerification()
{
    var evidence = ValidMatchEvidence();
    var metadataOnly = Sc2MatchEvidenceValidator.Validate(
        evidence, "match-001", "session-001", "observer-session-001", "0.1.0", "5.0.14",
        "AbyssalReefLE", "AbyssalReefLE",
        [
            new Sc2ExpectedParticipant("p1", "team-a", "build-a", new string('a', 64)),
            new Sc2ExpectedParticipant("p2", "team-b", "build-b", new string('b', 64))
        ]);
    Assert(metadataOnly.Diagnostics.Contains("evidence.replay.bytes-not-verified"),
        "Metadata-only validation unexpectedly produced a passing evidence result.");
    Assert(Sc2MatchCompletionGate.Evaluate(metadataOnly) == GameSessionState.Running,
        "Metadata-only replay claims must not complete a match.");

    var tamperedBytes = System.Text.Encoding.UTF8.GetBytes("tampered--replay--fixture");
    var tampered = ValidateEvidence(evidence, tamperedBytes);
    Assert(tampered.Diagnostics.Contains("evidence.replay-artifact.digest-mismatch"),
        "The evidence validator did not independently reject tampered replay bytes.");
    Assert(Sc2MatchCompletionGate.Evaluate(tampered) == GameSessionState.Running,
        "Tampered replay bytes must not complete a match.");
}

static void EvidenceRejectsParticipantResultFailures()
{
    var evidence = ValidMatchEvidence();
    var missing = evidence with
    {
        TerminalResults = Array.AsReadOnly(evidence.TerminalResults.Take(1).ToArray())
    };
    Assert(ValidateEvidence(missing).Diagnostics.Contains("evidence.terminal-results.identity-invalid"),
        "Missing participant result was not rejected.");

    var duplicate = evidence with
    {
        TerminalResults = Array.AsReadOnly(new[]
        {
            evidence.TerminalResults[0],
            evidence.TerminalResults[1] with { Sc2PlayerId = 1 }
        })
    };
    Assert(ValidateEvidence(duplicate).Diagnostics.Contains("evidence.terminal-results.identity-invalid"),
        "Duplicate SC2 player ID was not rejected.");

    var wrongAssignment = evidence with
    {
        TerminalResults = Array.AsReadOnly(new[]
        {
            evidence.TerminalResults[0] with { ParticipantId = "unknown" },
            evidence.TerminalResults[1]
        })
    };
    Assert(ValidateEvidence(wrongAssignment).Diagnostics.Contains("evidence.terminal-results.assignment-mismatch"),
        "Unknown participant assignment was not rejected.");

    var wrongJoinBinding = evidence with
    {
        JoinBindings = Array.AsReadOnly(new[]
        {
            evidence.JoinBindings[0] with { Sc2PlayerId = 7 },
            evidence.JoinBindings[1]
        })
    };
    Assert(ValidateEvidence(wrongJoinBinding).Diagnostics.Contains("evidence.terminal-results.join-binding-mismatch"),
        "Terminal player ID was not correlated to the host-owned JoinGame binding.");
    Assert(Sc2MatchCompletionGate.Evaluate(ValidateEvidence(missing)) == GameSessionState.Running,
        "Invalid terminal evidence must remain non-completed.");
}

static void EvidenceRejectsInvalidResults()
{
    var evidence = ValidMatchEvidence();
    var undecided = evidence with
    {
        TerminalResults = Array.AsReadOnly(new[]
        {
            evidence.TerminalResults[0],
            evidence.TerminalResults[1] with { Result = "Undecided" }
        })
    };
    Assert(ValidateEvidence(undecided).Diagnostics.Contains("evidence.terminal-results.value-invalid"),
        "Undecided terminal result was not rejected.");

    var replayUndecided = evidence with
    {
        Replay = evidence.Replay! with
        {
            PlayerResults = Array.AsReadOnly(new[]
            {
                new Sc2ReplayPlayerResult(1, "Victory"),
                new Sc2ReplayPlayerResult(2, "Undecided")
            })
        }
    };
    Assert(ValidateEvidence(replayUndecided).Diagnostics.Contains("evidence.replay.player-results.invalid"),
        "Undecided replay result was not rejected.");
}

static void EvidenceRejectsReplayFailures()
{
    var evidence = ValidMatchEvidence();
    var badDigest = evidence with { Replay = evidence.Replay! with { VerifiedSha256 = new string('d', 64) } };
    Assert(ValidateEvidence(badDigest).Diagnostics.Contains("evidence.replay.digest-invalid"),
        "Replay digest mismatch was not rejected.");

    var oversized = evidence with { Replay = evidence.Replay! with { SizeBytes = Sc2MatchEvidenceValidator.DefaultMaximumReplayBytes + 1 } };
    Assert(ValidateEvidence(oversized).Diagnostics.Contains("evidence.replay.size-invalid"),
        "Oversized replay was not rejected.");

    var wrongMap = evidence with { Replay = evidence.Replay! with { MapName = "different-map" } };
    Assert(ValidateEvidence(wrongMap).Diagnostics.Contains("evidence.replay.map-mismatch"),
        "Replay map mismatch was not rejected.");

    var wrongBuild = evidence with { Replay = evidence.Replay! with { GameVersion = "different-build" } };
    Assert(ValidateEvidence(wrongBuild).Diagnostics.Contains("evidence.replay.game-version-mismatch"),
        "Replay game version mismatch was not rejected.");

    var wrongDataBuild = evidence with
    {
        Replay = evidence.Replay! with { DataBuild = evidence.Replay.DataBuild + 1 }
    };
    Assert(ValidateEvidence(wrongDataBuild).Diagnostics.Contains("evidence.replay.sc2-build-metadata-mismatch"),
        "Replay data-build mismatch was not rejected.");

    var wrongResult = evidence with
    {
        Replay = evidence.Replay! with
        {
            PlayerResults = Array.AsReadOnly(new[]
            {
                new Sc2ReplayPlayerResult(1, "Defeat"),
                new Sc2ReplayPlayerResult(2, "Victory")
            })
        }
    };
    Assert(ValidateEvidence(wrongResult).Diagnostics.Contains("evidence.replay.player-results.mismatch"),
        "Replay result disagreement was not rejected.");
}

static void EvidenceRejectsProvenanceFailures()
{
    var evidence = ValidMatchEvidence();
    var wrongSession = evidence with { SessionId = "other-session" };
    Assert(ValidateEvidence(wrongSession).Diagnostics.Contains("evidence.session-id.mismatch"),
        "Session provenance mismatch was not rejected.");

    var wrongObserver = evidence with { ObserverSessionId = "unrelated-observer" };
    Assert(ValidateEvidence(wrongObserver).Diagnostics.Contains("evidence.observer-identity.invalid"),
        "Observer session identity mismatch was not rejected.");

    var missingObserverClient = evidence with { ObserverClientProcessId = 0 };
    Assert(ValidateEvidence(missingObserverClient).Diagnostics.Contains("evidence.observer-identity.invalid"),
        "Missing observer SC2 client process identity was not rejected.");

    var wrongObserverExecutable = evidence with { ObserverExecutableSha256 = new string('d', 64) };
    Assert(ValidateEvidence(wrongObserverExecutable).Diagnostics.Contains("evidence.observer-executable-digest.mismatch"),
        "Observer executable digest mismatch was not rejected.");

    var nonTerminal = evidence with { TerminalStatus = "InGame" };
    Assert(ValidateEvidence(nonTerminal).Diagnostics.Contains("evidence.terminal-status.invalid"),
        "A non-terminal SC2 status was accepted as match completion.");

    var wrongBuild = evidence with
    {
        ExpectedParticipants = Array.AsReadOnly(new[]
        {
            evidence.ExpectedParticipants[0] with { BuildId = "different-build" },
            evidence.ExpectedParticipants[1]
        })
    };
    Assert(ValidateEvidence(wrongBuild).Diagnostics.Contains("evidence.assignment.participant-mismatch"),
        "Immutable build assignment mismatch was not rejected.");

    var noReplay = evidence with { Replay = null! };
    Assert(ValidateEvidence(noReplay).Diagnostics.Contains("evidence.replay.missing"),
        "Missing replay evidence was not rejected.");

    var badTime = evidence with { TerminalObservedAtUtc = evidence.CapturedAtUtc.AddSeconds(-1) };
    Assert(ValidateEvidence(badTime).Diagnostics.Contains("evidence.timestamp.invalid"),
        "Invalid evidence timestamp ordering was not rejected.");
}


static void ReplayArtifactVerifierAcceptsExactBytes()
{
    var root = Path.Combine(Path.GetTempPath(), "server-sc2-replay-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("fixture replay bytes");
        File.WriteAllBytes(Path.Combine(root, "match.SC2Replay"), bytes);
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var replay = ValidMatchEvidence().Replay! with
        {
            Location = "match.SC2Replay",
            SizeBytes = bytes.Length,
            Sha256 = digest,
            VerifiedSha256 = new string('0', 64)
        };

        var result = Sc2ReplayArtifactVerifier.Verify(replay, root);
        Assert(result.IsValid, $"Exact replay bytes were rejected: {string.Join(", ", result.Diagnostics)}");
        Assert(result.ActualSha256 == digest && result.ActualSizeBytes == bytes.Length,
            "Verifier did not return the digest and size it independently read.");
    }
    finally { Directory.Delete(root, recursive: true); }
}

static void ReplayArtifactVerifierRejectsTampering()
{
    var root = Path.Combine(Path.GetTempPath(), "server-sc2-replay-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var expected = System.Text.Encoding.UTF8.GetBytes("original replay");
        File.WriteAllBytes(Path.Combine(root, "match.SC2Replay"), System.Text.Encoding.UTF8.GetBytes("tampered replay"));
        var replay = ValidMatchEvidence().Replay! with
        {
            Location = "match.SC2Replay",
            SizeBytes = expected.Length,
            Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(expected))
        };
        var result = Sc2ReplayArtifactVerifier.Verify(replay, root);
        Assert(!result.IsValid && result.Diagnostics.Contains("replay-artifact.digest-mismatch") &&
            result.ActualSha256 is not null && !string.Equals(result.ActualSha256, replay.Sha256, StringComparison.OrdinalIgnoreCase),
            "Tampered replay bytes were not rejected by the independently computed digest.");
    }
    finally { Directory.Delete(root, recursive: true); }
}

static void ReplayArtifactVerifierRejectsUnsafePaths()
{
    var root = Path.Combine(Path.GetTempPath(), "server-sc2-replay-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var replay = ValidMatchEvidence().Replay!;
        var traversal = replay with { Location = "../outside.SC2Replay" };
        Assert(Sc2ReplayArtifactVerifier.Verify(traversal, root).Diagnostics.Contains(
            "replay-artifact.location.outside-root"), "Path traversal was not rejected.");

        var rooted = replay with { Location = Path.GetFullPath(Path.Combine(root, "absolute.SC2Replay")) };
        Assert(Sc2ReplayArtifactVerifier.Verify(rooted, root).Diagnostics.Contains(
            "replay-artifact.location.invalid"), "Rooted replay path was not rejected.");
    }
    finally { Directory.Delete(root, recursive: true); }
}

static void ReplayArtifactVerifierRejectsOversizedBytes()
{
    var root = Path.Combine(Path.GetTempPath(), "server-sc2-replay-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        File.WriteAllBytes(Path.Combine(root, "match.SC2Replay"), bytes);
        var replay = ValidMatchEvidence().Replay! with
        {
            Location = "match.SC2Replay",
            SizeBytes = bytes.Length,
            Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))
        };
        var result = Sc2ReplayArtifactVerifier.Verify(replay, root, maximumReplayBytes: 4);
        Assert(!result.IsValid && result.Diagnostics.Contains("replay-artifact.declared-size.invalid"),
            "Declared replay larger than the configured bound was not rejected.");
    }
    finally { Directory.Delete(root, recursive: true); }
}

static void AssertThrows(Action action, string expectedMessage)
{
    try
    {
        action();
        throw new InvalidOperationException($"Expected rejection containing '{expectedMessage}'.");
    }
    catch (InvalidOperationException exception) when (exception.Message.Contains(expectedMessage, StringComparison.Ordinal)) { }
}

static void AssertInvalidDataThrows(Action action, string expectedMessage)
{
    try
    {
        action();
        throw new InvalidOperationException($"Expected invalid-data rejection containing '{expectedMessage}'.");
    }
    catch (InvalidDataException exception) when (exception.Message.Contains(expectedMessage, StringComparison.Ordinal)) { }
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}



static Sc2ProcessRuntimeOptions ValidRuntimeOptions() => new(
    "C:/SC2/Versions/Base/SC2_x64.exe",
    "C:/SC2/Versions/Base",
    "AbyssalReefLE",
    "C:/SC2/Maps/AbyssalReefLE.SC2Map",
    TimeSpan.FromSeconds(30),
    TimeSpan.FromSeconds(10))
{
    ExpectedMapName = "Abyssal Reef LE",
    EvidenceStoreRoot = Path.Combine(Path.GetTempPath(), "server-sc2-runtime-evidence")
};

static void HostFactoryBindsPackageStore()
{
    var store = Path.Combine(Path.GetTempPath(), "server-sc2-host-" + Guid.NewGuid().ToString("N"));
    var observerStore = Path.Combine(store, "observer");
    Directory.CreateDirectory(observerStore);
    try
    {
        var host = Sc2GameSessionHostFactory.Create(new Sc2GameSessionHostOptions(
            ValidProfile(), ValidRuntimeOptions(), store)
        {
            ObserverHostPackageStoreRoot = observerStore,
            ObserverHostSha256 = new string('a', 64)
        });
        Assert(host.Adapter.AdapterVersion == ValidProfile().AdapterVersion,
            "The host factory did not bind the configured ServerApp adapter profile.");
        host.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
    finally
    {
        Directory.Delete(store, recursive: true);
    }
}

static void HostFactoryRejectsUnsupportedConfiguration()
{
    var store = Path.Combine(Path.GetTempPath(), "server-sc2-host-" + Guid.NewGuid().ToString("N"));
    var observerStore = Path.Combine(store, "observer");
    Directory.CreateDirectory(observerStore);
    try
    {
        var unsupported = ValidProfile() with
        {
            MaximumParticipantsPerMatch = 3,
            GamePortLast = 5015,
            StartPortLast = 6031
        };
        AssertThrows(() => Sc2GameSessionHostFactory.Create(new Sc2GameSessionHostOptions(
            unsupported, ValidRuntimeOptions(), store)
        {
            ObserverHostPackageStoreRoot = observerStore,
            ObserverHostSha256 = new string('a', 64)
        }), "exactly two participants");

        var mismatchedRuntime = ValidRuntimeOptions() with { MapId = "DifferentMap" };
        AssertThrows(() => Sc2GameSessionHostFactory.Create(new Sc2GameSessionHostOptions(
            ValidProfile(), mismatchedRuntime, store)
        {
            ObserverHostPackageStoreRoot = observerStore,
            ObserverHostSha256 = new string('a', 64)
        }), "same map");
    }
    finally
    {
        Directory.Delete(store, recursive: true);
    }
}

static MatchAssignment TestAssignment(string gameId = Sc2GameSessionAdapter.StarCraftIIGameId) => new(
    "match-001", "sc2-ladder", gameId, "ladder-rules", "1", "1v1", "0.1.0",
    DateTimeOffset.UtcNow,
    [
        new MatchParticipantAssignment("p1", "team-a", new BotBuildReference("bot-a", "build-a", new string('a', 64))),
        new MatchParticipantAssignment("p2", "team-b", new BotBuildReference("bot-b", "build-b", new string('b', 64)))
    ]);

static Sc2GameSessionAdapter CreateAdapter(Sc2PortLeasePool pool, FakeSc2Runtime runtime) =>
    new(ValidProfile(), pool, runtime);

static void AdapterMapsAssignment()
{
    var pool = new Sc2PortLeasePool(ValidProfile());
    var runtime = new FakeSc2Runtime();
    var adapter = CreateAdapter(pool, runtime);
    var result = adapter.StartAsync(new GameSessionStartRequest(TestAssignment(), "session-001"))
        .AsTask().GetAwaiter().GetResult();
    Assert(result.State == GameSessionState.Ready, "Adapter did not return Ready.");
    var launchRequest = runtime.LastRequest ?? throw new InvalidOperationException("Runtime did not receive a launch request.");
    Assert(launchRequest.Participants.Count == 2, "Expected two participant launch records.");
    Assert(launchRequest.Participants[0].BotBuild.BuildId == "build-a", "First immutable build was not preserved.");
    Assert(launchRequest.Participants[0].IsGameHost, "First participant was not designated host.");
    Assert(!launchRequest.Participants[1].IsGameHost, "Second participant was incorrectly designated host.");
    Assert(launchRequest.Participants[0].GamePort != launchRequest.Participants[1].GamePort,
        "Participants must receive distinct SC2 listener ports.");
    Assert(launchRequest.StartPort == 6000, "Expected one shared match-level StartPort base.");
    Assert(launchRequest.ObserverGamePort == 5002 &&
        !launchRequest.Participants.Any(p => p.GamePort == launchRequest.ObserverGamePort),
        "The adapter must pass the independently leased observer listener port.");
    Assert(pool.ActiveLeaseCount == 1, "Port lease was not retained for the active session.");
    adapter.StopAsync("session-001").AsTask().GetAwaiter().GetResult();
    Assert(pool.ActiveLeaseCount == 0, "Port lease was not released after stop.");
    adapter.DisposeAsync().AsTask().GetAwaiter().GetResult();
}


static void AdapterRejectsMismatchedObservedMatch()
{
    var pool = new Sc2PortLeasePool(ValidProfile());
    var runtime = new FakeSc2Runtime();
    var adapter = CreateAdapter(pool, runtime);
    adapter.StartAsync(new GameSessionStartRequest(TestAssignment(), "session-004"))
        .AsTask().GetAwaiter().GetResult();
    runtime.StatusToReturn = new Sc2RuntimeSessionSnapshot(
        "different-match", "session-004", GameSessionState.Ready, DateTimeOffset.UtcNow);
    try
    {
        adapter.GetStatusAsync("session-004").AsTask().GetAwaiter().GetResult();
        throw new InvalidOperationException("Expected mismatched match identity rejection.");
    }
    catch (InvalidOperationException exception) when (exception.Message.Contains("invalid or mismatched", StringComparison.Ordinal)) { }
    adapter.StopAsync("session-004").AsTask().GetAwaiter().GetResult();
    Assert(pool.ActiveLeaseCount == 0, "Mismatched status cleanup did not release the port lease.");
    adapter.DisposeAsync().AsTask().GetAwaiter().GetResult();
}

static void AdapterRejectsWrongGame()
{
    var pool = new Sc2PortLeasePool(ValidProfile());
    var runtime = new FakeSc2Runtime();
    var adapter = CreateAdapter(pool, runtime);
    try
    {
        adapter.StartAsync(new GameSessionStartRequest(TestAssignment("another-game"), "session-002"))
            .AsTask().GetAwaiter().GetResult();
        throw new InvalidOperationException("Expected wrong-game rejection.");
    }
    catch (InvalidOperationException exception) when (exception.Message.Contains("different game", StringComparison.Ordinal)) { }
    Assert(pool.ActiveLeaseCount == 0, "Wrong-game assignment consumed a port lease.");
    adapter.DisposeAsync().AsTask().GetAwaiter().GetResult();
}

static void AdapterReleasesOnStartupFailure()
{
    var pool = new Sc2PortLeasePool(ValidProfile());
    var runtime = new FakeSc2Runtime { ThrowOnStart = true };
    var adapter = CreateAdapter(pool, runtime);
    try
    {
        adapter.StartAsync(new GameSessionStartRequest(TestAssignment(), "session-003"))
            .AsTask().GetAwaiter().GetResult();
        throw new InvalidOperationException("Expected runtime startup failure.");
    }
    catch (InvalidOperationException exception) when (exception.Message == "synthetic startup failure") { }
    Assert(pool.ActiveLeaseCount == 0, "Startup failure leaked the port lease.");
    adapter.DisposeAsync().AsTask().GetAwaiter().GetResult();
}

static void RuntimeRequiresEvidenceStoreRoot()
{
    var options = ValidRuntimeOptions() with { EvidenceStoreRoot = " " };
    Assert(options.Validate().Contains("runtime.evidence-store-root.required"),
        "The production runtime accepted a missing trusted evidence-store root.");
}

static void EvidenceWorkspacesAreIsolatedAndRetained()
{
    var storeRoot = Path.Combine(Path.GetTempPath(), $"sc2-evidence-store-{Guid.NewGuid():N}");
    try
    {
        var first = Sc2EvidenceWorkspace.Create(storeRoot, "match/one", "session:one");
        var second = Sc2EvidenceWorkspace.Create(storeRoot, "match/one", "session:two");

        Assert(first.MatchId == "match/one" && first.SessionId == "session:one",
            "The workspace did not preserve its admitted identity.");
        Assert(Directory.Exists(first.RootPath) && Directory.Exists(second.RootPath),
            "A created evidence workspace directory is missing.");
        Assert(!string.Equals(first.RootPath, second.RootPath, StringComparison.Ordinal),
            "Concurrent sessions received the same evidence directory.");
        Assert(Path.GetDirectoryName(first.RootPath) == Path.GetFullPath(storeRoot),
            "The workspace escaped the trusted evidence store root.");
        Assert(File.Exists(Path.Combine(first.RootPath, ".sc2-evidence-workspace")),
            "The workspace ownership marker is missing.");

        // Session stop does not own retention. A later, explicit retention policy may
        // delete this directory after evidence review or expiry.
        Assert(Directory.Exists(first.RootPath),
            "Evidence was unexpectedly removed during workspace lifetime.");
    }
    finally
    {
        if (Directory.Exists(storeRoot))
            Directory.Delete(storeRoot, recursive: true);
    }
}


sealed class FakeSc2Runtime : ISc2SessionRuntime
{
    public Sc2SessionLaunchRequest? LastRequest { get; private set; }
    public Sc2RuntimeSessionSnapshot? StatusToReturn { get; set; }
    public bool ThrowOnStart { get; init; }

    public ValueTask<Sc2RuntimeSessionSnapshot> StartAsync(
        Sc2SessionLaunchRequest request, CancellationToken cancellationToken = default)
    {
        LastRequest = request;
        if (ThrowOnStart) throw new InvalidOperationException("synthetic startup failure");
        return ValueTask.FromResult(new Sc2RuntimeSessionSnapshot(
            request.MatchId, request.SessionId, ServerApp.Core.GameSessionState.Ready, DateTimeOffset.UtcNow));
    }

    public ValueTask<Sc2RuntimeSessionSnapshot?> GetStatusAsync(
        string sessionId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(StatusToReturn);

    public ValueTask StopAsync(string sessionId, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}


sealed class OneShotParticipantList : IReadOnlyList<Sc2ParticipantLaunch>
{
    private readonly IReadOnlyList<Sc2ParticipantLaunch> _items;

    public OneShotParticipantList(IReadOnlyList<Sc2ParticipantLaunch> items) => _items = items;

    public int EnumerationCount { get; private set; }

    public int Count => _items.Count;

    public Sc2ParticipantLaunch this[int index] => _items[index];

    public IEnumerator<Sc2ParticipantLaunch> GetEnumerator()
    {
        EnumerationCount++;
        if (EnumerationCount > 1)
            throw new InvalidOperationException("The participant collection may only be enumerated once.");

        return _items.GetEnumerator();
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
