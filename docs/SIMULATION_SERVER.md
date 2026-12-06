# SimulationServer: target architecture and current observer-assisted 1v1 candidate

## Intent

ServerSC2 owns SC2-specific match provisioning, process supervision, lifecycle, and evidence for matches admitted by ServerApp. The long-term target is one dedicated SC2 simulation-host/observer process plus one player SC2 process and one independently launched bot runner per entrant. That is not yet the current production candidate: the concrete runtime is limited to exactly two participants and retains Participant A as the CreateGame connection.

The match assignment—not hard-coded host logic—defines participant count, entrant/build identities, team grouping, and format. The target includes 1v1, 2v2, 3v3, FFA, and multi-team formats such as 2v2v2, subject to proven SC2 limits and game setup semantics.

See [OBSERVER_HOST_DESIGN.md](OBSERVER_HOST_DESIGN.md) for process roles, generic bot compatibility, candidate startup sequence, fairness constraints, port allocation, and proof gates.

```text
ServerApp: immutable MatchAssignment (N entrants + teams + format)
  -> ServerSC2.ServerAppAdapter
  -> SimulationServer / ISc2SessionRuntime
       1. validate assignment, format, and trusted SC2 profile
       2. resolve and hash-verify every immutable runner artifact
       3. allocate observer + N player listener ports and complete multiplayer PortSet footprint
       4. launch Participant A SC2 process and its assigned runner
       5. Participant A creates the trusted game and joins as a player
       6. launch remaining player SC2 processes and assigned runners; each joins independently
       7. launch the independent observer SC2 process and join as observer
       8. verify observer readiness and all unique player join identities
       9. observe authoritative lifecycle, format-aware results, and replay
      10. stop all child processes and release the match lease
```

This is the target flow, not a description of the current implementation. The current C# runtime implements a synthetic-process-tested 1v1 observer-assisted candidate: two participant SC2 clients and two runners, a third observer SC2 client, and a separately pinned observer worker. A host-owned loopback WebSocket relay sends CreateGame on Participant A's SC2 connection, captures the server-issued JoinGame player ID, and gates Participant B's launch on that identity. The observer worker starts after both participant identities are bound and currently targets Participant A's server-observed player ID. This is not a dedicated neutral simulation host, does not prove neutral/full-vision observer perspective, and is not format-general. The live three-client handshake, PortSet semantics, observer perspective, terminal/replay behavior, and cleanup still require a pinned Windows SC2 run.

## Authority and isolation

- ServerApp is authoritative for admitted entrant/build identities, match assignment, team grouping, and competition format.
- SimulationServer is authoritative for process ownership, match startup, lifecycle observation, and host-collected artifacts.
- SC2 is authoritative for game state and terminal player results.
- The observer process has no competitor identity and must not submit player actions.
- Each runner connects only to its own player SC2 listener. Observer observations, global vision, replay state, and observer-derived hidden information must never be forwarded to any bot.
- A runner exit code is diagnostic evidence, never a winner declaration.
- A match is Ready only after the observer and every player runner are connected and protocol-ready.
- A match is Completed only after terminal SC2 result evidence is captured and correlated to every acknowledged player ID and immutable entrant/team assignment.
- Result semantics are format-aware: team wins, FFA placements, draws, ties, disconnects, and forfeits must be preserved rather than reduced to a two-player winner/loser pair.
- Replay evidence is associated with immutable match/session identity, game version, map ID, format, and all entrant build hashes.

No inferred winner, missing result, incomplete participant set, or ambiguous lifecycle is converted into a successful match. Fail closed and retain diagnostics. Do not fall back to competitor-hosted mode if observer startup fails.

## Fairness policy

All player clients use the same pinned game version, map, game settings, and equivalent resource budgets. Player slot and starting-location assignment must be randomized or rotated under trusted match policy while preserving team groupings. Record entrant-to-player mapping, team IDs, assigned slots, start locations, process limits, build hashes, and evidence hashes.

The long-term dedicated-host role is intended to remove the designated-competitor-host asymmetry; it does not by itself eliminate hardware, scheduling, latency, map-side, or resource asymmetries. The current candidate still uses Participant A's SC2 connection for CreateGame, so it has not yet removed that asymmetry.

## Generic bot compatibility

The host accepts any admitted bot build that implements the documented runner/SC2API compatibility contract. It does not require SingularityBot assemblies, strategy, or CLI conventions. SingularityBot (including its ExampleBot foundation) is a toolkit developers can choose to use; it is not the ladder's execution dependency. A separate compatibility shim may adapt a particular runner package, but that shim must remain outside generic match orchestration.

## Trusted launch policy

Executable paths, runtime installation, fixed runner arguments, environment variables, working directories, map selection, output roots, process limits, and port allocation are trusted host configuration. Entrant metadata supplies identity, immutable build references, and approved team/format assignment only. Resolve build references through the admitted artifact registry; never accept arbitrary client paths or raw command lines.

## Process supervision

The current concrete runtime owns three SC2 process handles (two participant clients and one observer client), two participant runner processes, host-owned JoinGame relay proxies, and a separate host-pinned observer worker. It resolves and verifies immutable participant artifacts and the observer executable before process startup; captures participant identity from server JoinGame responses rather than runner stdout; validates observer terminal/replay evidence before Completed; persists bounded runner diagnostics; and requests process-tree termination across the supervised process set. Runner stdout markers remain diagnostics only. The next implementation gates are:
- resolve each admitted immutable build through a trusted artifact resolver and verify its SHA-256 before launch;
- replace the current Participant A-hosted game-creation candidate with a separately hosted simulation/observer process only after live protocol and fairness evidence justify that topology; the current relay sends host-generated CreateGame and then forwards Participant A's JoinGame on the same connection;
- prove live observer readiness and correlate each terminal result to the server-observed participant join identity and immutable assignment;
- persist bounded per-process stdout/stderr logs;
- enforce match-duration, memory, and CPU budgets per entrant;
- prove live SC2 terminal observation, replay save/ReplayInfo agreement, and independently hashed replay evidence;
- prove cleanup idempotence under cancellation, timeout, protocol failure, and partial startup;
- preserve crash diagnostics and partial replay artifacts without marking the match completed.

## Implementation sequence

1. Prove the current Participant A CreateGame-and-join relay, Participant B join, and independent observer join on the pinned SC2 build, including the candidate's observed-player target and `observed_player_id = 0` semantics.
2. Derive and test the complete PortSet allocation for observer plus N player clients.
3. Prove player/team setup and terminal result semantics for each enabled match format.
4. Decide from live evidence whether to retain the Participant A-hosted relay or advance to a dedicated simulation-host process; do not silently change the CreateGame/JoinGame contract.
5. Define the generic runner contract and prove both a SingularityBot runner and an independent bot can attach.
6. Complete trusted artifact resolution and SHA-256 verification for every immutable entrant build.
7. Add contract tests for variable participant counts, team identity, observer readiness, result mapping, isolation, and partial-start cleanup.
8. Run real SC2 integration matches at 1v1 and at least one team/FFA format.
9. Validate terminal result mapping, observer replay capture, fairness metadata, and bounded cleanup in local integration.
10. Add append-oriented durable session journal and idempotent result handoff to ServerApp.

