# SC2 Runtime Protocol Notes

This document separates verified Blizzard protocol behavior, source-inspected bot behavior, implemented ServerSC2 behavior, and unresolved live integration questions. A source-level inference is not a live protocol proof.

## Verified Blizzard SC2API facts

- SC2API is a protobuf protocol over WebSockets. Each SC2 process exposes its API at `/sc2api`; its listener address and port are configured with `-listen` and `-port`.
- Blizzard documents multiplayer setup using separate SC2 instances with separate listener ports.
- A host instance receives `Request.create_game`; participating clients receive `Request.join_game`.
- A join request can carry a `server_ports` PortSet and one or more `client_ports` PortSets. A PortSet contains `game_port` and `base_port`. The deprecated `shared_port` field also exists.
- `RequestJoinGame` supports player participation through `race` and observer participation through `observed_player_id`. Observer actions are a separate request type from player actions.
- SC2 reports lifecycle states including `launched`, `init_game`, `in_game`, `ended`, and `quit`.
- `RequestJoinGame` has distinct player (`race`) and observer (`observed_player_id`) participation modes. `ResponseObservation` can include terminal `player_result` records when the game ends during that observation step.
- `RequestSaveReplay` returns replay bytes, and `RequestReplayInfo` can inspect replay metadata including map, game version/build, and player results. These are candidate observer evidence sources; their behavior and availability in the target lifecycle still require live validation.

These facts establish protocol capabilities, not that the exact observer-host sequence or port layout works on a particular pinned game build.

Primary references:
- https://github.com/Blizzard/s2client-proto/blob/master/docs/protocol.md
- https://github.com/Blizzard/s2client-proto/blob/master/s2clientprotocol/sc2api.proto
- https://github.com/Blizzard/s2client-api/blob/master/src/sc2api/sc2_coordinator.cc

## Source-inspected SingularityBot behavior

Repository: https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot, branch development.

- `src/SingularityBot/Program.cs` treats a run as local only when no connection arguments remain. Otherwise it calls `GameConnection.RunLadder`.
- `src/SingularityBot.Runner/Program.cs` forwards ladder arguments to the bot program. The runner is the host-facing executable entry point.
- `GameConnection.RunLadder` connects to the supplied `gamePort`, calls `JoinGameLadder(race, startPort)`, then enters the observation/action loop.
- Each runner's `GamePort` is the WebSocket listener of the SC2 process to which that runner connects. Two player runners therefore need distinct SC2 listener endpoints/processes.
- `JoinGameLadder` currently builds a join request with `shared_port = startPort + 1`, server PortSet `(startPort + 2, startPort + 3)`, and one client PortSet `(startPort + 4, startPort + 5)`.
- Both runner processes use the same `JoinGameLadder` implementation. Blizzard's C++ coordinator builds one shared `GameSettings.ports` structure in `SetupPorts` and passes that structure to each agent's `RequestJoinGame`. However, the generated protocol comment adjacent to `client_ports` says only one client is currently supported, and Blizzard's `ControlImp::RequestJoinGame` implementation explicitly says “Right now only 1v1 is supported.” `SetupPorts` can construct multiple client PortSets, but that alone does not establish supported multi-client operation. The coordinator's ordinary `agents_` path also does not establish that a separate observer can join this match. Treat 1v1 as the only source-backed reference behavior; every additional participant and the observer-host topology remain unproven live gates.
- The current Runner entry point filters `--CreateGame` and `--Map` from its connection arguments, and the current `GameConnection.RunLadder` path does not issue `RequestCreateGame`. An earlier bot-side host-creation experiment was rolled back to preserve the ladder-compatible core projects. ServerSC2 therefore owns `RequestCreateGame` and sends it through the host relay before forwarding the runner's `Request.join_game` on the same SC2 WebSocket connection. This flow has synthetic contract coverage but has not been verified against a running SC2 installation.
- Runners emit `SC2_JOINED playerId=<id>` and `SC2_RESULT playerId=<id> result=<result>` stdout markers. These are untrusted runner diagnostics, not host-authoritative evidence.
- The CLI parser accepts `--GamePort` / `-g`, `--StartPort` / `-o`, and `--OpponentId`. These are SingularityBot implementation details, not a ServerSC2 admission contract.

Source links:
- https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/development/src/SC2API.CSharp/GameConnection.cs
- https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/development/src/SC2API.CSharp/CLArgs.cs
- https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/development/src/SingularityBot/Program.cs
- https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/development/src/SingularityBot.Runner/Program.cs

### Private ServerSC2 hosting is not Blizzard ladder matchmaking

The SingularityBot runner currently uses the legacy `--ladder` switch to select its multiplayer SC2API connection path. Source inspection shows that this switch is consumed by `SingularityBot.Program.Run`; the runner then calls `GameConnection.RunLadder`, which connects to the explicitly supplied `GamePort` and submits `Request.join_game` using the supplied `StartPort` layout.

For ServerSC2, this is a compatibility switch for the bot's existing multiplayer transport—not a request to discover, join, or depend on a Blizzard ladder host or matchmaking queue. ServerSC2 owns the match lifecycle: it starts the local SC2 processes, supplies the private loopback endpoints, and has the designated participant create the configured local multiplayer game. No ladder host is selected or contacted by this hosting path.

Do not remove or rename the bot-side `--ladder` contract as part of ServerSC2 work: that would cross the protected SingularityBot project boundary. If a clearer bot CLI is ever desired, it must be designed as a separate, explicitly approved bot change and preserve the existing ladder-compatible launch path.

## Current ServerSC2 implementation (observer-hosted candidate; not live-proven)

The current `Sc2ProcessSessionRuntime` supervises the two-participant plus neutral-observer candidate topology:

1. It resolves and hash-verifies both immutable participant runner packages and the separate host-pinned observer executable before starting any SC2 or runner process.
2. It launches two participant SC2 clients and a third observer SC2 client, each with a distinct listener port.
3. It starts one host-owned loopback WebSocket relay for each participant SC2 listener. The designated host runner starts first; its relay connects to the host SC2 listener, sends a host-built `Request.create_game` containing the trusted local map and exactly two Participant entries, consumes and validates the structured `Response.create_game`, and only then begins forwarding the runner's messages on that same WebSocket connection. The host runner then joins as an ordinary player. ServerSC2 waits for the host's server-acknowledged JoinGame player ID before launching Participant B, which then joins independently. The bot receives no `--CreateGame` or `--Map` arguments.
4. Each relay accepts the runner's `/sc2api` WebSocket upgrade, opens its own connection to the corresponding private SC2 listener, and forwards complete messages in both directions. On server-to-runner binary messages it parses the SC2 `Response.join_game` acknowledgement. The supervisor binds the returned player ID to the immutable participant assignment with `HostObservedProtocol` provenance. Runner `SC2_JOINED` and `SC2_RESULT` stdout markers remain diagnostics only.

### Host-owned CreateGame and JoinGame response bridge — implemented, synthetic CI verified

The official `Response` protobuf envelope defines `join_game` as oneof field 2; nested `ResponseJoinGame.player_id` is field 1, and the response may instead carry an error field. `Sc2ApiJoinGameResponseParser` implements strict, dependency-free parsing of that response envelope, including malformed lengths, duplicate fields, missing/zero player IDs, and explicit JoinGame errors. The production runtime wires the parser through the bounded per-participant WebSocket relays. For the designated game host, the relay first sends a bounded host-generated protobuf CreateGame request on the same SC2 WebSocket connection, validates the CreateGame response, and only then forwards runner traffic. The synthetic process contract exercises the CreateGame preamble, real WebSocket upgrade/relay behavior with fake SC2 listeners and runners, and deliberate runner stdout identity spoofing.

5. After both participant joins are host-observed, the supervisor launches `SingularityBot.ObserverHost` against the observer listener and passes the verified game-host participant player ID as `--observed-player-id`. The worker's readiness marker must echo that exact target and a distinct nonzero observer player ID.
6. The worker waits for SC2 `Status.Ended`, requires resolved terminal results, saves replay bytes, queries ReplayInfo, and rejects disagreement between terminal-observation and ReplayInfo results.
7. On successful worker exit, ServerSC2 reads only the fixed `observer-capture.json` and `observer-capture.SC2Replay` files inside its host-owned evidence workspace. It attaches a host-generated observer session ID, both host-observed process IDs (worker and SC2 client), and the pinned observer executable SHA-256; validates the immutable assignment, host-observed JoinGame bindings, expected map name, game/build metadata, result set, replay size, and replay digest.
8. `Sc2ReplayArtifactVerifier` independently reopens and hashes the replay bytes beneath the trusted evidence root. Only a passing `Sc2MatchEvidenceValidator` result allows `GetStatusAsync` to return Completed. Missing, mismatched, tampered, or unverified evidence fails closed.
9. Shutdown supervises both participant runners, all three SC2 clients, both participant relays, and the observer worker with bounded cleanup. It persists `runner-diagnostics.json` inside the retained evidence workspace, including each runner's exit code/time, last stderr diagnostic, and bounded stdout/stderr lines (with dropped-line counts if the cap is reached). Evidence workspaces remain retained for explicit host retention policy.

**Boundary:** these tests prove the host-side relay and synthetic observer evidence path only. The real SC2 client handshake, three-client topology, PortSet semantics, observer perspective, and terminal/replay behavior still require a pinned live installation run.

The runtime is currently limited to exactly two participants. `Sc2MatchProcessPlan` and port-profile contracts can describe larger topologies, but the production runtime and host factory do not enable them. The host runtime requires a trusted `ExpectedMapName`, observer package-store root, and observer executable SHA-256 pin.

### Observer executable package

The current verified observer worker is the self-contained Windows x64 artifact from the successful [build workflow #47459339567](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47459339567):

- Source commit: `6166ec578aff44f96cc66d8f88b2427cbc3bcd3f`
- Artifact: [15906012966](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47459339567/artifacts/15906012966), `singularitybot-observer-host-win-x64`
- Executable SHA-256 (host trust anchor): `c1adce417a59196f336e5d3aec6a4978f751a6e8ff2e9bd0de45cc24e4574232`
- Archive SHA-256: `5d67d06a47db85d95f3e85cca4e2bb1260b6ce3e9309a9524eaa40153324dd38`
- Artifact expiration: 2027-01-04

The artifact's executable and manifest were downloaded and independently verified. The older Build #2508 / `cdf8e87` / `014c9c...` artifact is stale. The host resolver expects the executable and `observer-host-package.json` beneath `{ObserverHostPackageStoreRoot}/{sha256}/`. The trusted configuration digest is the trust anchor; the manifest is checked package metadata. No production host package has been registered.

### Verification status

ServerSC2 CI [#47459732497](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47459732497) passed the core build, adapter build, preflight checks, TRX adapter checks, package-registration validation, and 44/44 contract checks. The synthetic process tests now exercise host-owned CreateGame, host JoinGame before opponent launch, host-observed participant IDs, spoofed stdout rejection, bounded runner diagnostics, and observer/replay evidence validation. This is supervisor/trust-boundary simulation only. **No live SC2 match or real observer handshake has been demonstrated.**

The production runner still uses SingularityBot-specific CLI arguments as a current compatibility bridge; a generic arbitrary-bot runner contract remains separate future work.

## Port-layout derivation (candidate only)

Inspection of Blizzard's `Coordinator::SetupPorts(num_agents, port_start)` establishes the reference coordinator's allocation pattern for N participating clients:

- `shared_port` = base + 1
- `server_ports.game_port/base_port` = base + 2 / base + 3
- each additional client's PortSet (game/base) follows, beginning at base + 4 / base + 5

The reference coordinator's arithmetic allocates a five-port block for two agents and would calculate seven ports for three agents. However, Blizzard's `ControlImp::RequestJoinGame` explicitly labels its serialized multiplayer support as 1v1-only. The seven-port/three-agent extension is therefore arithmetic extrapolation, not evidence of supported three-client operation. ServerSC2 must not treat it as a validated allocation contract.

The current SingularityBot adapter populates only one `client_ports` entry. A three-client observer topology may require a different payload. Do not implement it by merely adding a third SC2 listener while retaining the current one-entry request.

Reference: https://github.com/Blizzard/s2client-api/blob/master/src/sc2api/sc2_coordinator.cc (`Coordinator::SetupPorts`, `CoordinatorImp::JoinGame`).

## Observer-host target topology (wired, not yet live-proven)

The current candidate topology is one neutral observer SC2 process and one participant SC2 process plus one bot runner per entrant. ServerSC2's host relay sends CreateGame on Participant A's SC2 connection; Participant A's runner then joins as an ordinary competitor. Participant B's runner starts only after the supervisor receives Participant A's host-observed JoinGame player ID, then joins independently. The observer worker joins separately after both host-observed JoinGame acknowledgements. Its observed_player_id target is derived from the verified game-host participant ID and bound to the immutable assignment. Competitors must not receive observer/global vision. The process supervisor and evidence-validation path are synthetic-process tested, but the real three-client topology and identity/information boundaries remain unproven on a live SC2 build.

The following remain explicit live proof questions:

- Does the pinned SC2 build accept CreateGame followed by RequestJoinGame(observer) on the same dedicated host connection?
- Does `observed_player_id = 0` provide the intended all-player observer perspective in this multiplayer flow?
- What exact server PortSet and repeated client PortSet collection must be supplied by the observer and every player?
- What is the correct process/join ordering for the pinned build?
- Can player clients be shown not to receive observer-only information?
- Can the observer independently read terminal player results and save a replay, and can those artifacts be correlated to immutable entrant/build/team identities?
- What shutdown sequence reliably cleans up all SC2 and runner process trees after success, timeout, partial startup, and cancellation?

The target design is described in [OBSERVER_HOST_DESIGN.md](OBSERVER_HOST_DESIGN.md). Do not change the production runtime topology until these questions have executable answers on the pinned build.

## Standalone probe implementation (bootstrap milestone)

The isolated developer tool now lives in `tools/sc2-probe/`. It uses Blizzard's generated `s2clientprotocol` package (pinned to 5.0.17.98310.0) and `websocket-client` (pinned to 1.9.2); neither is a ServerSC2 production dependency and neither imports or copies the SingularityBot adapter.

The current bootstrap implementation is deliberately narrower than the full acceptance contract below:

- no SC2 process starts unless `--execute` is supplied;
- executable, installation directory, trusted map file, expected game version, output directory, listener-port availability, and positive timeouts are preflighted;
- it launches three isolated local SC2 processes (observer candidate plus two player candidates), sends a protobuf RequestPing to each `/sc2api` endpoint, and records returned version/build metadata; the version gate requires all three to match the expected game-version string and report the same complete `(game_version, data_version, data_build, base_build)` fingerprint;
- it writes a versioned `evidence.json`, per-role ping metadata, and stdout/stderr logs;
- cleanup is bounded and attempts to terminate process groups/process trees.

With the default invocation, this is only a three-process/API-bootstrap proof. When the additional `--setup-sequence` flag and all explicit setup inputs are supplied, the live probe follows the runner-contract candidate: Participant A CreateGame and JoinGame, Participant B JoinGame, then independent observer JoinGame. After all four setup acknowledgements, the opt-in live path requests GameInfo and a raw Observation from the observer and both player connections. Observation requests explicitly keep disable_fog=false; exact protobuf exchanges and compact roster/unit visibility summaries are persisted. This verifies that all three channels answer these requests, but it does not validate information isolation: a controlled map/scenario with known hidden units and expected visibility is still required. The separate Python `sc2_observer_capture.py` helper remains a standalone fake-transport-tested probe utility: given an already-joined observer connection, it polls for Status.Ended, validates decisive participant results, requests SaveReplay, persists bounded replay bytes with SHA-256, and cross-checks ReplayInfo. It is not invoked by `run_probe`. Production candidate capture is now performed by the separate C# `SingularityBot.ObserverHost` executable described above; that worker is wired into the ServerSC2 process supervisor, but its live observer join, terminal observation, and replay capture are still unproven against a real pinned SC2 installation. CI runs preflight and synthetic/fake-protocol tests only; it never launches SC2.

Install the pinned developer dependencies with `python -m pip install -r tools/sc2-probe/requirements.txt`. The invocation contract is intentionally explicit; do not run it until a trusted local SC2 build/map are selected:

```powershell
python tools/sc2-probe/sc2_probe.py --execute --executable <SC2.exe> --install-dir <SC2-install-dir> --map <TrustedMap.SC2Map> --expected-version <pinned-version> --output-dir <probe-output> --base-port 5000
```

## Descriptor-backed setup request builders

The isolated probe now has pure builders for the two setup request shapes, using the pinned generated `s2clientprotocol.sc2api_pb2` module:

- CreateGame selects `local_map.map_path`, creates exactly the explicitly requested number of `Participant` setup entries, and optionally sets the random seed and realtime flag.
- JoinGame selects exactly one participation oneof: `race` for a player or `observed_player_id` for an observer. It enables the raw interface and accepts optional `server_ports` / repeated `client_ports` only as explicit caller-supplied pairs.
- Port pairs are checked for valid TCP port ranges and overlap. The builder does not allocate ports, extrapolate Blizzard's coordinator layout, or populate deprecated `shared_port`.

Descriptor-backed tests assert the actual protobuf oneof names, field values, and repeated PortSet serialization for the pinned package. These are request-construction tests only: they do not establish that the SC2 server accepts the observer join, that the candidate port layout works, or that the topology is live. The builders are used by the opt-in live setup sequence. CI verifies request construction against the pinned descriptors and exercises orchestration with fake sockets; neither is evidence that a live SC2 build accepts these requests.

## Protocol transport and exchange evidence

The probe now routes its bootstrap ping through a small transport boundary that can be exercised with fake sockets in CI. For each completed exchange it records the request and response oneof names, expected response type, send/receive UTC timestamps, bounded socket timeout, and Base64-encoded request/response payloads in the evidence manifest. Outbound requests are serialized protobuf bytes. Received WebSocket messages are tagged as binary or text: binary payloads are retained byte-for-byte, while text payloads are encoded as UTF-8 and labeled accordingly. These are WebSocket message payloads, not the underlying framed network bytes. A text frame that is not a valid protobuf message is retained with its parse diagnostic and rejected; a mismatched response oneof is likewise retained and marked as a failed exchange before the probe aborts. Failed exchanges are not silently discarded.

The protobuf `Request` and `Response` envelopes each define an optional `id` field (field 97). The probe captures these values when present, but does not yet assume the server echoes or assigns them. Blizzard's protocol documentation specifies that responses match requests in their incoming order; the probe therefore keeps exactly one request outstanding per connection and records that FIFO correlation assumption explicitly. This is intentionally conservative: it avoids relying on unverified identifier-echo behavior or introducing pipelining before the probe has tests for ordered multi-request handling.

Transport records are protocol evidence, not proof of game readiness. The default run remains RequestPing-only. The opt-in `--setup-sequence` path sends CreateGame and Participant A's JoinGame on the participant-a process, then Participant B's JoinGame, followed by observer JoinGame. After setup, it requests GameInfo and a fog-respecting raw Observation from all three channels, persisting each exact exchange before enforcing its response gate. These snapshots expose roster and unit visibility metadata for later analysis; they do not themselves establish that players are isolated from observer-only information. A controlled visibility scenario, authoritative terminal result capture, and replay validation remain live-proof gates.

Reference: https://github.com/Blizzard/s2client-proto/blob/master/docs/protocol.md

## Native Computer opponent setup builder

The descriptor-backed `build_create_game_request` helper can now construct a CreateGame request with one or more explicit Participant entries followed by native SC2 Computer entries. Each Computer entry requires an explicit race and difficulty; an optional AI build can also be supplied. The first race-ladder profile uses one Terran bot Participant and one Computer opponent whose race is selected per match. Tests serialize the request against the pinned generated protobuf descriptors and assert the exact PlayerSetup types/race/difficulty/build fields.

The opt-in `--race-match` mode remains a separate observer-hosted one-Participant-plus-Computer protocol experiment; it is not evidence for the participant-hosted two-player runner contract. It launches two SC2 processes and captures GameInfo and fog-respecting observations from observer and player endpoints. Important: the player JoinGame is sent by the probe harness itself. This mode does **not** launch the SingularityBot runner and is protocol-setup evidence only, not a played bot match. A real run still needs the pinned SC2 build and trusted map; the probe does not yet prove visibility isolation, terminal results, or replay validity.

## Post-join GameInfo and Observation capture

After the candidate setup sequence receives all four acknowledgements, the probe issues one `RequestGameInfo` and one `RequestObservation` on each of the observer, player-1, and player-2 connections. It keeps one request outstanding per connection and persists the raw protobuf request/response exchange before evaluating each response.

The observation request explicitly sets `disable_fog=false`. The compact evidence summary records the map name, player roster metadata, game loop, and each raw unit's available tag, type, owner, display type, and alliance fields. Missing response payloads or missing raw observation data fail closed. Failed exchanges are retained in `evidence.json`.

This is a **channel/snapshot capture milestone**, not an information-isolation proof. GameInfo roster equality is not visibility equality, and one snapshot on an arbitrary map cannot establish that a competitor cannot see observer-only information. A later live test must use a controlled map/scenario with known units or other deliberately hidden information, compare expected visibility from each participant's perspective over relevant game loops, and explicitly demonstrate that the observer can see the required state while players cannot see information outside their authorized view. The manifest therefore keeps `information_isolation_validated=false` even when all six requests succeed.

## Live proof harness acceptance contract

The first implementation milestone is a standalone, opt-in protocol probe—not a production runtime replacement. It must be inert unless explicitly invoked with all required trusted inputs.

Required inputs:
- exact SC2 executable and installation/working-directory paths;
- pinned game build/version and adapter/protocol revision;
- trusted multiplayer map identifier and local map path;
- explicit output directory for logs, replay, and machine-readable evidence;
- bounded startup, join, match, and shutdown timeouts;
- an explicit opt-in flag so ordinary builds and CI contract checks never launch SC2.

The probe must:
1. Preflight the executable, installation, map, output directory, version metadata, and required local port range before starting processes.
2. Allocate a collision-free local listener and candidate multiplayer PortSet block; report every selected port and fail on overlap.
3. Launch a dedicated host process and two isolated player processes, each with its own SC2 API listener.
4. Exercise the runner-contract candidate sequence: Participant A CreateGame and JoinGame, Participant B JoinGame, then independent observer JoinGame; record every request, response, SC2 status transition, process exit, and timeout.
5. Assert that the observer is acknowledged as observer (including the observed player ID) and both players are acknowledged with distinct player IDs.
6. Collect observations from observer and player channels sufficient to test that players cannot see observer-only information.
7. Wait for a real terminal SC2 state, obtain result data from the observer channel, request/save a replay, and validate the replay file exists and is readable.
8. Terminate every process tree in bounded cleanup, including failure paths.
9. Emit a versioned JSON evidence manifest containing build/map/protocol metadata, process roles, port assignments, join acknowledgements, lifecycle timestamps, result records, replay hash/size, logs, cleanup outcomes, and an explicit pass/fail for each gate. Missing evidence is a failure, never an inferred pass.

The harness must not trust runner stdout as authoritative evidence. Its evidence manifest must distinguish protocol observations from diagnostics and retain raw logs for audit. A successful probe proves only the exact pinned build/map/topology exercised; it does not automatically enable other player counts, teams, maps, or game versions.

## Host-side evidence contract and production integration

The ServerApp adapter defines schema-v1 `Sc2MatchEvidence` and `Sc2MatchEvidenceValidator`. The contract binds:

- match/session and observer session/process identity;
- explicit SC2 terminal status (`Ended` only), adapter/game version, SC2 data-version/build fingerprint, and map identity;
- immutable participant/team/build IDs and admitted SHA-256 values;
- host-owned JoinGame bindings that correlate each assignment ID to one unique SC2 player ID;
- terminal observer results keyed by SC2 player ID and checked against those JoinGame bindings;
- replay artifact identity/location, positive bounded byte length, persisted/verified SHA-256, and ReplayInfo map/build/player-result metadata;
- capture and terminal-observation timestamps plus a normalized completed outcome.

The validator emits stable diagnostic codes and rejects assignment mismatch, duplicate/missing/unknown player identity, invalid or Undecided results, replay metadata/result disagreement, invalid digest or size, incomplete provenance, and non-terminal status. The completion gate accepts only a passing `Sc2MatchEvidenceValidation` created by the validator.

The production `Sc2ProcessSessionRuntime` now starts a host-owned loopback WebSocket relay for each participant. The relay extracts the SC2 server's `Response.join_game` player ID and the supervisor binds it to the participant assignment with `HostObservedProtocol` provenance. Runner stdout markers remain diagnostic only. The separate host-pinned observer worker produces terminal/replay capture files; ServerSC2 validates their fixed host-owned paths, process/package provenance, map/build metadata, result agreement, and replay digest before completion. The synthetic process contract exercises this integrated path using fake SC2 listeners, fake runners, and a fake observer worker. It proves the host-side orchestration and evidence-validation boundary only.

**Live-proof boundary:** no pinned live SC2 run has yet demonstrated that the real SC2 client handshake works through the relay, that the three-client observer topology and PortSet layout are accepted, that observer perspective is correct, or that a real match produces valid terminal/replay evidence. CI does not launch StarCraft II; it must not be presented as live-match proof.

## Readiness and completion rules

- An open TCP port or live process is not protocol readiness.
- Source inspection and contract tests are not live SC2 verification.
- Runner exit codes and stdout markers are diagnostic only, never win/loss declarations.
- A match is Completed only when independently validated observer-authoritative terminal results AND validated replay evidence are both bound to the immutable match/session, game/map version, and all participant build hashes.
- Ambiguous topology, missing result, mismatched identity, invalid replay, or partial startup fails closed.

## Open bot ladder and variable participant formats

ServerSC2 is a host for compatible SC2 bots, not a SingularityBot-only host. The generic host contract must define only the boundary ServerSC2 needs:

- immutable admitted build identity and content hash;
- trusted runner artifact resolution and SHA-256 verification;
- one assigned player SC2 listener per entrant;
- match-scoped networking configuration for the proven SC2 topology;
- structured protocol join acknowledgement bound to the entrant;
- bounded lifecycle and diagnostic reporting, with observer evidence remaining authoritative.

Do not make `--OpponentId` or any strategy-specific argument mandatory. Opponents and teams are match-level concepts, not a runner's assumption that exactly one opponent exists.

Target formats include 1v1, 2v2, 3v3, FFA, and multi-team formats such as 2v2v2, subject to live verification of player limits, team setup, observer behavior, PortSet semantics, and format-aware results. A compatibility proof must eventually run at least one SingularityBot-based runner and one independent bot through the same generic host contract. Bot strategy and bot-side protocol implementations remain owned by their respective bot projects; ServerSC2 owns orchestration, isolation, fairness, and evidence.


## Descriptor-backed setup response validation

The probe now has a pure response evaluator for the pinned SC2API protobuf descriptors. It rejects an unexpected response oneof, any envelope-level `Response.error` entries, and a populated setup payload error enum. It records the payload error's numeric value and descriptor name, plus the optional SC2 status value without assigning lifecycle meaning to that value.

For a JoinGame response, the evaluator also requires the optional `player_id` acknowledgement to be present and records it. It does not infer observer identity, visibility isolation, team membership, or successful multiplayer topology from that field; those remain separate live assertions. The response evaluator is wired into the opt-in live setup sequence through the durable setup-exchange wrapper; the default `run_probe` path remains ping-only.

The pinned-schema tests cover CreateGame's `MultiplayerUnsupported` error, missing/present JoinGame player IDs, envelope errors, and wrong response oneofs. These are local response-validation contract tests, not evidence that a live SC2 process accepts either setup request.


## Durable setup-exchange gate

The probe now has a setup-exchange wrapper that sends one request, evaluates the structured setup response, appends the role-tagged raw protobuf exchange and gate result to the evidence manifest, and writes the manifest before raising on a failed gate. A failed CreateGame or JoinGame acknowledgement therefore remains auditable rather than disappearing behind an exception.

The CI test injects a CreateGame MultiplayerUnsupported response and verifies that the failed gate, payload error name, and exact response bytes are present in the written evidence file before the wrapper raises. This is a local persistence/validation test only. The wrapper is now wired into the opt-in live setup sequence, but CI's fake sockets do not establish setup acceptance or observer topology on a real SC2 build.

## Participant-hosted setup sequence (runner-contract candidate)

The probe now has a separately gated live setup mode. The default invocation remains
ping-only. Live setup requires the additional explicit `--setup-sequence` flag and,
in addition to the normal trusted executable/install/map/version/output inputs, requires
both player race enum values, one shared server PortSet pair, and the repeated shared
client PortSet pairs. `--observed-player-id` is optional in this participant-hosted
sequence: when supplied, it is an expected Participant A player-ID assertion. The
observer target is derived from Participant A's actual JoinGame acknowledgement, then
that derived ID is sent as `RequestJoinGame.observed_player_id`. This prevents a
caller-supplied ID from selecting an unrelated player. The separate observer-perspective
action's documented 0/"Everyone" value does not establish that
`RequestJoinGame.observed_player_id = 0` has the same semantics. The probe records
the derived target and leaves the meaning/visibility of that target as a live proof
gate; it does not infer that the observer sees all players. The same complete PortSet
layout is serialized into both player JoinGame requests, matching the Blizzard
coordinator's shared port-layout behavior. No port arithmetic, race, observed-player
identity, or PortSet is inferred. All explicit ports are range-checked, mutually
disjoint, and checked against the three local SC2 API listener ports.

The live sequence is reached only after all three launched processes answer RequestPing
and pass the complete identical-build fingerprint gate. It then opens persistent API
connections and follows the SingularityBot runner contract: Participant A sends CreateGame
and joins as a participant, Participant B joins from its own process, and the independent
observer joins from its own process last. Every request/response byte sequence and
structured acknowledgement is persisted before proceeding; the first failed gate stops
the sequence. The two participant JoinGame acknowledgements must also contain distinct
player IDs. The identity gate records both the optional expected ID assertion and the derived
Participant A target. Its `observer_join_acknowledged` field means only that SC2
accepted the JoinGame exchange; `observed_player_id_semantics_validated` and
`observer_perspective_validated` remain false. The acknowledgement does not prove
which players or information the observer can see. This is a
candidate contract-alignment sequence, not live proof of three-client support, PortSet
semantics, or observer perspective. The setup mode is still opt-in only, and CI never
launches SC2.

Example PowerShell shape (the port values below are placeholders, not a recommended or
validated layout):

```powershell
python tools/sc2-probe/sc2_probe.py --execute --setup-sequence `
  --executable <SC2.exe> --install-dir <SC2-install-dir> `
  --map <TrustedMap.SC2Map> --expected-version <pinned-version> `
  --output-dir <probe-output> --base-port 5000 `
  # Optionally add --observed-player-id <expected-participant-a-id> as an assertion
  --player-1-race <race-enum> --player-2-race <race-enum> `
  --server-ports <game-port,base-port> `
  --client-ports <game-port,base-port>
```

The result status `live-setup-sequence-passed` means only that the exact pinned
processes accepted the recorded CreateGame and JoinGame exchange sequence with the
supplied explicit inputs. It does not prove the observer sees the intended perspective,
that player clients are isolated from observer-only information, that the candidate
PortSet topology is generally supported, or that terminal results/replays are valid.
It is not a match-readiness or production-compatibility declaration. CI's fake sockets
continue to prove orchestration and fail-closed behavior only. The production runtime now routes participant WebSocket traffic through host-owned relays that capture server JoinGame acknowledgements. The bot-side adapters remain unchanged. This is synthetic contract coverage only; a pinned live SC2 run is still required before claiming the real handshake, PortSet topology, or observer perspective is verified.


## Production participant JoinGame identity relay

The production C# supervisor now starts one host-owned loopback WebSocket proxy for each participant SC2 listener. Each admitted runner receives the proxy's ephemeral loopback port as its `--GamePort`; it does not receive the private SC2 listener port. The proxy accepts the runner's `/sc2api` WebSocket upgrade, opens its own WebSocket connection to the corresponding private SC2 listener, and relays complete WebSocket messages in both directions.

On server-to-runner binary messages, the relay passes the protobuf payload to `Sc2ApiJoinGameResponseParser`. A valid `Response.join_game` acknowledgement supplies the participant's SC2 player ID. The supervisor binds that ID to the immutable participant assignment with `HostObservedProtocol` provenance, then uses the game-host participant's verified ID when starting the separate observer worker. Malformed protocol payloads, rejected JoinGame responses, missing acknowledgements, duplicate player IDs, connection failures, and timeouts fail startup; the relay never falls back to runner stdout or guessed join order.

The relay reassembles WebSocket messages before parsing and forwards their payload and message type without rewriting the protobuf. It has bounded handshake and message sizes, loopback-only listeners, a single participant connection per proxy, and supervised cancellation/disposal. The participant's `SC2_JOINED` and `SC2_RESULT` stdout lines remain diagnostic only.

The synthetic process contract now exercises the actual relay boundary: fake SC2 listeners perform WebSocket upgrades and return distinct protobuf `Response.join_game` payloads, while both fake participant runners deliberately print the same spoofed `SC2_JOINED playerId=99` marker. The expected evidence path must use the server-returned IDs, not the stdout value. This test does not launch StarCraft II and cannot establish that a pinned live SC2 build accepts the production relay's handshake or topology. CI [#47459732497](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47459732497) passed the adapter build and 44/44 synthetic contract checks, including the CreateGame preamble and retained runner diagnostics; see [the pause point](PAUSE_POINT.md) for current live-proof boundaries.
