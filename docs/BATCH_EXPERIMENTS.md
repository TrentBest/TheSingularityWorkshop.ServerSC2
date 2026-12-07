# Batch Simulation and Bot Experiments

## Purpose

ServerSC2 should support two related execution workloads:

- **Opening laboratory:** compare small, declared changes to a bot's opening decisions under a controlled StarCraft II scenario.
- **Build regression laboratory:** evaluate immutable bot builds against a repeatable scenario suite as the bot grows.

This is an extension of the SC2 match-execution host, not a strategy engine. SingularityBot remains the owner of bot behavior, canonical configuration contracts, and build production. ServerSC2 owns isolated match execution, bounded scheduling, SC2-side observation/evidence, and measurement collection.

Tracked by [issue #5](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/issues/5).

## The three layers

1. **Experiment manifest** — immutable declaration of the baseline, candidate variants, scenario, exact bot build/configuration identities, map and game build, seed/randomization policy, budgets, and metric schema.
2. **Match workers** — isolated SC2 process groups and bot runners. Every match has its own ports, output directory, lifecycle, resource limits, and evidence record.
3. **Analysis** — deterministic derivation from retained raw samples. Results include paired deltas, uncertainty, and infrastructure failures separately from bot outcomes.

A candidate should be a data-only delta against a named baseline, expressed through SingularityBot's existing trusted configuration contracts. Do not introduce a second profile catalogue or allow experiment data to carry executable code, arbitrary runner arguments, or launch paths.

## Rendering and simulation speed are separate questions

The current opt-in probe launches SC2 with `-displayMode 0`. That is a launch-mode setting, not verified proof that rendering is disabled. The first benchmark must establish what the pinned SC2 build actually renders, whether an offscreen/headless mode is supported, and what performance changes when presentation is suppressed.

Even if rendering is eliminated, SC2 still has to advance its own simulation. Measure at least:

- SC2 game frames/game time per wall-clock second;
- match wall-clock duration and simulated duration;
- CPU time/utilization, memory, and process health;
- startup, join, terminal-observation, replay-save, and cleanup costs.

Do not assume the game simulation can run unboundedly faster than real time. Distinguish presentation frame rate, simulation/game-loop progression, and host scheduling overhead.

## First experiment: opener micro-decisions

Start with one pinned map, game build, bot race, opponent profile, game speed, and a small parameter surface. For example, a candidate might change one trusted opener setting—such as a production threshold or a decision timing—while all other configuration remains identical.

For every candidate, record:

- candidate ID and exact declared delta from baseline;
- immutable bot build ID and build digest;
- exact configuration payload digest and schema/catalogue/runtime pins;
- map identity and hash, SC2 game/data build, matchup, game speed;
- participant slot/team/start-location assignment;
- seed if controllable and verifiably applied; otherwise record the engine's known randomization limits;
- worker machine profile, concurrency level, process budgets, and launch settings;
- match ID, raw observation sample references, terminal evidence, replay hash, and failure classification.

Run a baseline and candidate under matched conditions where the engine permits. Rotate player slots/start locations across repetitions to detect side bias. Separate **exploration** (finding promising changes) from **confirmation** (repeating finalists across a predeclared scenario/seed set).

## Measurement model: preserve raw data

Raw samples are the source of truth. Derived metrics must be versioned and reproducible from them. A sample should carry a match ID, SC2 game-loop/frame index, game time when available, wall-clock timestamp, observer role, schema version, and the observed values.

Useful opener measurements include:

- supply, worker count, minerals, gas, and resource collection where available;
- structures/units and their completion/production milestones;
- first production start/completion times;
- idle production time and observed queue state where available;
- command/decision counts and action timing where the bot exposes trusted telemetry;
- terminal result and replay-derived outcome.

Keep two clocks:

- **Simulation clock:** SC2 game loop and game time. Use this for in-game timing and frame-aligned comparisons.
- **Wall clock:** elapsed real time. Use this for throughput, latency, and machine-capacity analysis.

Normalization is not a magic noise eraser. Every normalized value must name its denominator and cohort. Examples:

- production events per simulated minute;
- resources or production per worker-minute;
- milestone time in game loops or simulated seconds;
- candidate-minus-baseline delta for a matched scenario;
- wall-clock seconds per simulated game minute.

Retain raw values alongside normalized values. Never normalize away a meaningful effect (for example, an opener that deliberately has fewer workers). Preserve missing samples and censored matches; do not silently interpolate them. Report distributions (median and quantiles), paired deltas, and uncertainty intervals rather than relying on a single average. A normalized metric may reduce scale effects, but it does not remove randomness, confounding, or measurement error.

## Parallelism and capacity

Use a bounded worker pool, not an unbounded process fan-out. Each worker must own:

- a unique SC2 listener and multiplayer PortSet allocation;
- isolated process groups and bounded stdout/stderr logs;
- a unique match evidence directory;
- CPU/memory/process limits and a match timeout;
- cancellation and verified cleanup.

Benchmark sequentially first, then increase concurrency in controlled steps. Plot throughput and per-match wall-clock time against concurrency and record resource saturation. The safe concurrency limit is measured for a named machine profile and SC2 build; it is not a universal constant.

Thousands of matches may be possible across a sufficiently large fleet and over time, but cannot be assumed for one workstation. Distinguish total experiment size from simultaneous worker count.

## Failure and evidence policy

- A crash, timeout, incomplete observer evidence, invalid replay, or cleanup failure is an infrastructure outcome, not a bot loss.
- Keep failed-run diagnostics and classify them; exclude them from bot win/loss scoring while including them in reliability/throughput reporting.
- Do not mark a match complete without the existing host-authoritative terminal-result and replay-evidence gates.
- Never expose observer/global-vision data to player runners.
- Keep replay evidence distinct from periodic observation telemetry.
- Do not automatically promote a winning candidate. Return a reviewed candidate through SingularityBot's normal configuration/build pipeline.

## Delivery sequence

1. Prove display/offscreen behavior and measure one-match simulation-vs-wall-clock throughput.
2. Define a versioned experiment manifest and minimal raw opener-sample schema.
3. Run a tiny sequential matrix: baseline plus at least two one-variable candidates.
4. Produce reproducible paired analysis with raw data, normalized metrics, uncertainty, and replay/evidence references.
5. Add bounded parallel workers only after sequential evidence and cleanup are sound.
6. Measure concurrency/throughput curves and set machine-profile-specific caps.
7. Reuse the same harness for immutable build-vs-build regression suites.

## Current readiness

**Batch bot matches are not yet live-runnable end to end.** The production C# runtime now contains a synthetic-process-tested observer-assisted 1v1 candidate: two participant SC2 clients and two runners, a third observer SC2 client, and a separately pinned observer worker. Host-owned WebSocket relays capture server-issued JoinGame player IDs; Participant B is not launched until Participant A's identity is bound. The observer worker starts after both identities are known, currently targets Participant A's server-observed player ID, waits for Ended, captures terminal results, saves replay bytes, and requests ReplayInfo. ServerSC2 validates the capture against the immutable assignment and independently verifies the persisted replay bytes before allowing Completed.

This is synthetic process/contract evidence, not a live SC2 match. The pinned Windows three-client handshake, exact PortSet behavior, observer perspective and information isolation, terminal/replay behavior on a real match, and process-tree cleanup remain unproven. The probe's `-displayMode 0` argument is not proof of true render suppression. Its bounded `--progression-steps` diagnostic advances a participant-versus-Computer probe and records observer samples, but it does not launch SingularityBot or issue bot strategy actions. Therefore, the full batch experiment matrix, bot opener telemetry, paired analysis, and bounded batch worker pool are not yet implemented or validated.


### Probe audit: current measurement boundary

A source audit of `tools/sc2-probe/sc2_probe.py` on `development` confirms the current opt-in capture is a **post-join snapshot probe**, not a running match recorder:

- `capture_post_join_observations` sends one `GameInfo` request and one `Observation` request per connected role.
- The observation summary records the SC2 `game_loop`, whether raw data is present, a unit count/list (tag, type, owner, display type, alliance), and the player-result count.
- The setup path does not issue SC2 `Start` or `Step` requests, does not poll observations over time, and does not request `SaveReplay` or `ReplayInfo`.
- The probe then closes the WebSocket connections and cleans up its SC2 processes. The captured game-loop value is therefore not evidence of a time series or a completed match.
- The process launch includes `-displayMode 0`; this remains unverified as render suppression.

This changes the correct first implementation step: **do not add an apparent time-series schema on top of this snapshot and call it match telemetry.** First establish a supported, evidence-backed match-driving lifecycle (Start/Step or a verified real-time mode), identify the authoritative observer connection and safe polling cadence, and capture a genuine progression from initial state through terminal state. Only then should periodic samples be added.

The current snapshot is still useful as a protocol/bootstrap diagnostic and a source for validating field extraction. It must be labelled as a setup snapshot, not an opener performance sample. The next proof should show at least two observations with strictly increasing game-loop values from the same observer session, with the corresponding request/response evidence retained. A later proof must separately establish terminal status, player results, replay save/metadata, and cleanup; none is implied by the snapshot.

## Protocol progression diagnostic

The opt-in `tools/sc2-probe` race-match mode now has a separately bounded progression check:

- `--progression-steps N` is explicit and accepts 2 through 1,000 steps; the default remains disabled.
- This mode is limited to the existing single-participant-versus-SC2-Computer diagnostic. It is not a two-bot stepping implementation.
- The participant probe sends one `RequestStep(count=1)` per iteration. The independent observer requests a fog-respecting observation after each step.
- The evidence manifest retains the ordered protobuf request/response exchanges, per-step simulation-loop acknowledgements, observer game-loop samples, and a fail-closed strictly-increasing progression gate.
- The record explicitly says that SingularityBot was not launched and no bot actions were issued. It proves protocol progression only, not strategy execution or opener performance.

The SC2 protocol's single-step mode advances only when players issue Step requests. Realtime mode advances automatically at the documented faster game speed; it is not used by this diagnostic. There is no separate Start request in this flow: CreateGame/JoinGame establish the game, then Step advances single-step simulation.

This is still a fake-transport-tested diagnostic until run against the pinned local SC2 installation and map. A passing CI test proves request construction, exchange ordering, boundedness, evidence persistence, and the monotonicity gate—not that a real SC2 binary accepts the topology or progresses successfully. The next live proof must retain the exact SC2 build, map digest, command lines, and progression manifest.

## Historical production runtime integration audit (2026-11-28; superseded)

> This section preserves the earlier implementation checkpoint. Its statements that the production runtime did not launch an observer, did not produce C# match evidence, and could not complete a match describe the pre-integration state. The current synthetic-process-tested candidate is summarized in [Current readiness](#current-readiness) and [SimulationServer architecture](SIMULATION_SERVER.md).

A follow-up source audit compared the existing process-plan/evidence contracts with the concrete ServerApp host factory and process runtime. The contracts are further along than the production wiring:

- `Sc2MatchProcessPlan.Create` builds an observer-first plan with one observer client plus participant clients, and keeps CreateGame authority on Participant A. It is a validated data plan only; the concrete `Sc2GameSessionHostFactory` does not consume it.
- `Sc2GameSessionHostFactory` explicitly rejects profiles whose maximum participant count is not exactly two.
- `Sc2ProcessSessionRuntime.ValidateLaunch` also requires exactly two participants. Its current launch path starts two SC2 processes and two SingularityBot runners. The observer process is not started or attached.
- Runner `SC2_JOINED` output is used as a readiness/player-ID acknowledgement. Runner `SC2_RESULT` output is retained as diagnostics and is not authoritative.
- `Sc2MatchEvidence` and `Sc2MatchEvidenceValidator` already define and validate assignment-bound observer terminal results plus replay metadata/digest evidence. However, the production process runtime has no evidence producer/source wired into its session lifecycle.
- `Sc2ProcessSessionRuntime.GetStatusAsync` currently evaluates `Sc2MatchCompletionGate` with `evidence: null`. Therefore the production runtime cannot transition a healthy match to `Completed`; it remains `Running` until an explicit stop, while runner/process failures can still fail the session. This is intentionally fail-closed, but it is not a functioning completed-match path.

This corrects the implementation boundary for the next milestone. Do not add a second evidence schema or weaken the gate. The next work belongs to the authoritative-result/replay workstream (issue #1): implement and test the observer process/session lifecycle and a host-owned evidence producer, then inject only a validator-created passing evidence result into the completion gate. Keep the candidate three-client topology explicitly unproven until a live run on the pinned SC2 installation establishes observer join, participant correlation, terminal observation, replay save, ReplayInfo cross-check, and cleanup.

The current two-player runner path remains useful for bootstrap and launch-contract work, but it must not be described as a completed match host or a batch-experiment worker. A batch scheduler should be layered on the completed, evidence-producing match host rather than schedule sessions that can never produce a terminal completion result.


### Isolated evidence adapters: verified scope

The repository also contains two focused Python modules and fake-protobuf tests that sit between the protocol probe and a future evidence producer:

- `tools/sc2-probe/sc2_observer_evidence.py` normalizes SC2 Observation terminal results and ReplayInfo player metadata into the evidence validators.
- `tools/sc2-probe/sc2_evidence_capture.py` validates exact decisive player-result sets, atomically persists bounded replay bytes with SHA-256, and cross-checks replay map, game version, and player results.
- `test_sc2_observer_evidence.py` and `test_sc2_evidence_capture.py` exercise those adapters and failure cases with fake protobuf-shaped messages and local byte fixtures.

The standalone `sc2_observer_capture.py` helper now connects an already-joined observer WebSocket transport to these adapters: it polls Observation until `Status.Ended`, validates exact participant results, requests `SaveReplay`, persists bounded replay bytes with SHA-256, then requests and validates `ReplayInfo`. It records each request/response exchange and can call an incremental recorder before semantic validation. Replay persistence is create-only: an existing destination is rejected rather than overwritten, preserving the artifact identity/digest relationship. The helper is fake-transport tested, but it is not called by `sc2_probe.py`'s normal execution path, does not orchestrate the observer join/process lifecycle, does not create the C# `Sc2MatchEvidence` envelope, and is not wired into `Sc2ProcessSessionRuntime`. The production-runtime audit therefore remains correct: there is no integrated host evidence producer.

The next implementation slice is a pinned-build live run of the complete participant/observer topology and capture helper, followed—only after topology proof—by assignment-bound C# evidence production and completion-gate integration. Large replay payloads remain outside JSON protocol manifests; record bounded metadata and digests instead. Fake transport tests remain distinct from live SC2 topology proof.


### Observer transport capture helper: opt-in probe scope

The probe now has a separate `tools/sc2-probe/sc2_observer_capture.py` helper that exercises the real WebSocket request/response boundary around the isolated evidence adapters. Given an already-joined independent observer connection and exact expected assignment metadata, it:

- polls fog-respecting Observation responses until the observer reports `Status.Ended`, with bounded timeout and cancellation;
- rejects response-type mismatches, SC2API errors, missing lifecycle status, and incomplete/undecided/unassigned terminal results;
- requests `SaveReplay`, enforces the configured byte limit before persistence, and atomically writes the replay with a SHA-256 digest;
- requests `ReplayInfo` using the captured replay bytes and cross-checks map, game version, and player results against the terminal Observation;
- retains each terminal Observation, `SaveReplay`, and `ReplayInfo` request/response payload as Base64, with request/response oneof names, UTC timestamps, optional envelope IDs, and the one-outstanding-request FIFO correlation assumption;
- records whether each received WebSocket frame was binary or text. Binary payloads are retained byte-for-byte; text payloads are encoded as UTF-8 before preservation and carry an explicit encoding label. This is the WebSocket message payload, not the underlying framed network bytes;
- preserves the received payload and a parse-error diagnostic when a WebSocket frame cannot be decoded as a protobuf message; malformed or text-encoded non-protobuf frames are still rejected and never treated as protocol success;
- offers an incremental `exchange_recorder` callback immediately after each exchange, before semantic validation, so a caller can durably preserve the raw response even when that response causes a fail-closed rejection;
- returns replay metadata/digest and the protocol-exchange evidence on success; raw replay bytes are not placed in a JSON manifest.

Fake-transport tests cover progression to Ended, timeout, oversized replay rejection, preservation/order of all raw observer exchanges, and callback delivery before a malformed terminal result is rejected. This closes the Python probe's transport-to-adapter gap as a reusable helper, but it is **not yet called by `run_probe`**, does not construct the C# `Sc2MatchEvidence` envelope, and is not wired into the production C# host/completion gate. It is not live-SC2 proof. The issue #1 workstream still owns integration into the real match-host lifecycle and assignment-bound C# validation.


### Participant-hosted observer bootstrap topology

The existing opt-in three-process setup path is the closest protocol-level match to the production target. It launches independent SC2 clients for `observer`, `player-1` (Participant A), and `player-2` (Participant B), each with its own loopback listener. It then performs the following ordered exchanges:

1. Participant A sends `CreateGame` for exactly two participant slots.
2. Participant A sends `JoinGame` as a participant using the shared explicit multiplayer `PortSet`.
3. Participant B sends `JoinGame` as a participant using the same `PortSet`.
4. The observer joins last using `observed_player_id`.

The observer target is now derived from Participant A's actual `JoinGame` acknowledgement. An optional `--observed-player-id` is only an assertion against that acknowledged ID; it is not used to guess or select a player. Missing/duplicate participant IDs or a mismatched assertion fail before the observer join. This removes a dangerous ambiguity in the earlier probe, which accepted a caller-supplied observer target without proving that it referred to Participant A.

The shared PortSet is still an explicit test input. Listener ports and multiplayer server/client port pairs are separately validated for overlap. A successful fake-transport test establishes request ordering and identity binding only; it does not prove that a specific installed SC2 build accepts the PortSet or that `AcolyteLE.SC2Map` supports this topology.

SingularityBot's Windows setup contract supplies the environment discovery starting point: read the executable path from `%USERPROFILE%\\Documents\\StarCraft II\\ExecuteInfo.txt`, use that executable's installation directory as the working directory, and resolve `AcolyteLE.SC2Map` beneath the installation's `Maps` directory (including subdirectories). That documentation currently describes a local bot-versus-Computer smoke test, not this two-participant-plus-observer match. The map and observer topology therefore remain subject to a live, version-pinned test.

This bootstrap path is not yet the production C# host, does not launch the SingularityBot runner processes, and does not yet drive the match to terminal state or invoke the replay capture helper. It must not be counted as a completed match or batch worker.


### Historical host-side replay artifact verification primitive (2026-11-30; superseded)

> The verifier and fail-closed contract checks described below remain part of the current implementation. The dated statement that the production runtime did not consume the evidence-root overload is historical; the current runtime now validates persisted replay bytes as part of its observer-assisted candidate path.

The C# adapter now has a standalone `Sc2ReplayArtifactVerifier` that independently reopens replay bytes from a configured evidence root rather than treating the producer's `VerifiedSha256` field as proof. It requires a relative artifact location, rejects rooted paths and traversal outside the root, rejects reparse points in the resolved path, enforces the configured maximum byte count, compares actual and declared sizes, and computes SHA-256 over the opened file bytes. Its result returns the actual digest and size with stable diagnostics.

Contract checks cover exact-byte success (including a deliberately untrusted `VerifiedSha256` field), same-size byte tampering, rooted/traversal paths, and the size limit. CI run [#314](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/46330357605) passed on exact commit `3ea55639bc90d11ec8da223bd3a6ddbf53d1288b`.

The evidence-root overload of `Sc2MatchEvidenceValidator.Validate` now invokes this verifier and folds its diagnostics into the validator-created result. The legacy metadata-only overload is retained for diagnostics but adds `evidence.replay.bytes-not-verified` whenever replay evidence is present, so it cannot create a passing completion result. Contract coverage also proves that same-size byte tampering is rejected by the evidence validator and cannot transition the completion gate to `Completed`.

At the time of this 2026-11-30 checkpoint, this was **gate-integrated validation logic but not yet a production evidence-store lifecycle**: the runtime did not call the evidence-root overload and the observer worker did not construct the C# evidence envelope. Those gaps have since been addressed in the current synthetic-process-tested candidate described above. Exact historical integration head `68fa82cbbf03ca35821f2c8cda00f6a0394c2358` passed [CI run #318](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/46330697162), including 35/35 contract checks. CI remains deterministic contract evidence, not a live SC2 replay test.

## Historical host-owned evidence workspace primitive (pre-observer integration)

The ServerApp adapter now has a host-side `Sc2EvidenceWorkspace` primitive. It creates a fresh, opaque per-session directory beneath a trusted evidence-store root, rejects a reparse-point store/workspace directory, and writes an ownership marker using create-new semantics. Match and session identifiers are retained as in-memory identity fields and are never used as path segments.

The workspace intentionally does not delete evidence during session shutdown. Retention and deletion must be an explicit host policy so replay artifacts remain available for validation, review, and audit. Contract checks cover distinct session roots, containment beneath the configured store root, and the ownership marker.

The production `Sc2ProcessSessionRuntime` now requires an explicit trusted `EvidenceStoreRoot` in its runtime options. After immutable runner artifacts pass admission—and before any SC2 or runner process is started—the runtime creates a fresh workspace and stores it on the internal session record. Duplicate active session IDs are rejected before workspace allocation. Startup failure and normal stop do not recursively delete the workspace. The filesystem root is host configuration, not match-request data; the generic ServerApp session contract is unchanged. After both runners report `SC2_JOINED`, the runtime now retains each acknowledged SC2 player ID against the exact participant assignment, including its UTC acknowledgement timestamp. The future observer target is derived exclusively from the participant designated as game creator; readiness fails if that participant has no acknowledged player identity. This correlation is kept on the private session record and is never sourced from runner result markers or caller-supplied observer IDs. It is the assignment-binding prerequisite for observer supervision, not observer integration itself.

At the time of this historical snapshot, this was **production workspace-lifecycle integration, not yet production match-evidence integration**. The runtime had not yet launched an observer or constructed assignment-bound `Sc2MatchEvidence`. The current runtime has since added the observer process/worker and assignment-bound evidence validation; the standalone Python capture helper remains a separate diagnostic path and is not the production C# worker.



### Historical observer-hosted port reservation boundary (pre-observer integration)

At the time of this historical note, the production launch path still started only the two participant clients while reserving the proposed seven-port footprint. The runtime has since added the third observer client and worker. The seven-port allocation remains a candidate reservation only: exact live PortSet semantics are still unproven, and process-local leases are not OS socket reservations.


## Historical runner launch-mode admission (pre-observer integration)

The production host must pass SingularityBot Runner's explicit `--ladder` switch alongside `--GamePort`, `--StartPort`, and `--OpponentId`. Runner intentionally defaults to local mode and does not infer ladder mode from connection arguments; omitting the switch makes a hosted process reject those arguments rather than join the assigned match. The host now supplies the explicit opt-in. This corrects runner launch admission only: it does not add an observer process, prove the three-client PortSet topology, or enable match completion.


### Historical independent observer listener-port lease (pre-observer integration)

The SC2 port lease now allocates a distinct listener port for the neutral observer in addition to one listener per participant. Listener slots are sized for the profile's maximum participant count plus one observer, so smaller matches do not cause the next concurrent match to reuse a reserved listener. The SC2-specific `Sc2SessionLaunchRequest` carries the observer listener explicitly, and the observer process plan requires it to be valid, distinct from participant listeners, and outside the shared multiplayer PortSet block. The generic ServerApp match assignment remains unchanged.

At the time of this historical note, the observer listener was only reserved, not launched. The current candidate launches the independent observer client and worker and validates assignment-bound terminal/replay evidence synthetically. Process-local leases still do not reserve operating-system sockets; live port availability and exact SC2 PortSet semantics still require a pinned SC2 test.
