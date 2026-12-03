# ServerSC2 Pause Point

## Current state

- Active work is on `development`; the repository currently has exactly `master` and `development`.
- The current production `Sc2ProcessSessionRuntime` is still the legacy two-player competitor-host implementation: two SC2 processes, two runners, and CreateGame authority assigned to one participant. It is not the observer-host target.
- Runner `SC2_JOINED` markers are used for readiness/player-ID correlation. Runner `SC2_RESULT` markers are diagnostic only. The runtime's completion gate is deliberately fail-closed: it remains Running until independently validated host-authoritative terminal results AND validated replay evidence are supplied. Neither evidence source is wired into production runtime yet.
- The production runtime still requires exactly two participants. Team IDs and the observer-oriented process plan do not make the supervisor format-general.
- A first host-side evidence contract now exists in `Sc2MatchEvidence.cs`: schema-v1 evidence binds the immutable participant/build assignment, observer session/process identity, host-owned JoinGame player-ID bindings, explicit SC2 terminal status, per-player results, replay artifact identity/size/digests, map identity, and replay build metadata. Its validator rejects missing/duplicate/unknown participant identities, Undecided results, replay-result disagreement, digest/size failures, and provenance mismatches.
- The completion gate now accepts only a `Sc2MatchEvidenceValidation` object produced by the validator; caller-supplied booleans are no longer sufficient. The production runtime currently passes no evidence (`null`) and therefore remains Running. The evidence contract is not yet populated by a live observer controller or durable artifact store.
- `Sc2MatchProcessPlan` is a validated intermediate contract for one neutral observer plus N player SC2 clients and N runners. It is not consumed by the production supervisor.
- `FileSystemSc2BotRunnerResolver` now resolves immutable build IDs from the host-owned content-addressed package store and verifies the complete package digest plus every payload hash before launch. `Sc2GameSessionHostFactory` is the concrete composition root: it binds the configured store to the process runtime and exposes the `Sc2GameSessionAdapter` for ServerApp registration. It rejects missing stores, map/profile mismatch, and unsupported non-1v1 capacity. This is source/contract implementation, not a production host deployment.
- The port lease model scales observer-plus-participant reservations, but reservations are process-local; they are not OS socket reservations or proof that SC2 accepts the candidate PortSet layout.
- No live SC2 observer-host match, controlled-visibility proof, terminal-result capture, replay validation, or full process-cleanup proof has been established.

## Standalone SC2 protocol probe

The opt-in developer harness is implemented under `tools/sc2-probe/`. It uses pinned developer-only dependencies (`s2clientprotocol==5.0.17.98310.0` and `websocket-client==1.9.2`); these are not ServerSC2 production dependencies.

The probe has distinct evidence levels:

1. **Default bootstrap:** only with explicit `--execute`, preflights trusted paths/ports/version inputs, launches three isolated SC2 processes, sends RequestPing to each API endpoint, records build metadata/logs, and performs bounded cleanup.
2. **Opt-in setup sequence:** additionally requires `--setup-sequence` and explicit player races, server PortSet, and repeated client PortSets; an optional expected Participant A player-ID assertion may be supplied with `--observed-player-id`. The observer target itself is derived from Participant A's JoinGame acknowledgement. The separate `--race-match` mode retains its own required explicit observed-player ID. It follows the runner-contract candidate sequence: Participant A CreateGame and JoinGame, Participant B JoinGame, then independent observer JoinGame; after acknowledgements it captures GameInfo and fog-respecting raw Observation snapshots from all three connections.
3. **Opt-in race match setup:** `--race-match` attempts one Participant plus a native Computer opponent and captures setup observations. The probe itself joins the player endpoint; it does not launch SingularityBot.

These are protocol/bootstrap/setup milestones, not a played SingularityBot match. Successful setup acknowledgements do not prove observer perspective semantics, player information isolation, supported three-client PortSet behavior, terminal results, replay validity, or production readiness. The controlled visibility scenario, authoritative terminal observation, replay capture/metadata cross-check, and complete lifecycle proof remain open. CI uses fake protocol transports and never launches SC2.

See [SC2 runtime protocol notes](SC2_RUNTIME_PROTOCOL.md) for exact invocation inputs, request/evidence semantics, and unresolved live questions.

## SingularityBot integration boundary

SingularityBot remains independently owned and must not be modified as a ServerSC2 workaround. The current runner's existing ladder CLI contract is recorded in [the first race ladder plan](FIRST_RACE_LADDER.md): `--GamePort`, `--StartPort`, and `--OpponentId`. This is an observed compatibility detail, not the generic ServerSC2 runner contract. The first planned smoke ladder is one Terran bot against native Computer opponents of Terran, Protoss, and Zerg; it is not a claim that the bot plays all three races or is ladder-ready.

ServerSC2 must eventually prove the existing runner against a real supported SC2 installation using immutable build resolution and a compatible trusted port allocation. Do not infer live compatibility from source inspection, fake sockets, or successful protocol setup performed by the probe itself.

## Cross-repository runner contract status

- SingularityBot responded to [Issue #13](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/13) on 2026-11-14 with source-backed findings, runner-side primitives, a v1 contract document, and deterministic player-result resolver tests. Reported revision: `997a7c4af2c769bc978e0183b4a93659c15f0f05` on `development`.
- The response identifies `RunLadder` / `Connect(gamePort)` as the existing attach-to-host-launched-process path. It reports new `GameConnection.JoinObserver`, one-shot typed `Observe`, `SaveReplay`, and `GetReplayInfo` primitives, plus player-result resolution by explicit `PlayerResult.PlayerId`. See [runner contract v1](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/development/docs/server-sc2-runner-contract-v1.md).
- The runner response explicitly does not claim live proof of the three-client topology or observer perspective. Its proxy also discards the original WebSocket response frame; byte-exact raw evidence must therefore be captured by a host-owned observer transport or addressed by a separately reviewed runner API change.
- **Contract ownership reconciled; live protocol remains unproven:** the runner contract explicitly assigns CreateGame to Participant A, who then joins as Participant A; Participant B joins from its own process; the independent observer joins from its own process. The isolated ServerSC2 probe is aligned to this sequence. This resolves ownership ambiguity only. It does not prove three-client topology, PortSet layout, observer perspective, visibility isolation, terminal results, replay, or cleanup on a live pinned build.
- ServerSC2 remains responsible for process-tree supervision, cancellation/timeouts, assignment authority, raw evidence provenance, bounded replay persistence/hash, immutable evidence, and fail-closed completion. Do not modify SingularityBot as a workaround; coordinate any further runner changes through its issue.
- The production runtime remains the legacy two-participant/two-runner topology. The newly documented runner primitives do not automatically integrate into ServerSC2 or establish live compatibility.

## Next implementation gates

1. **Deterministic candidate sequence verified:** the isolated probe models Participant A creating and joining, Participant B joining independently, and the observer joining last. The sequence and failure-path tests passed in [CI run #230](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/43561074837) on commit `b9dc85dd478dacddd58a7ae8ce5fb9a02847cf8e`. This verifies the harness contract only; it does not prove live three-client support, PortSet semantics, or `observed_player_id` perspective.
2. **Next: pinned live SC2 proof.** On a supported local SC2 installation and trusted map, run the opt-in participant-hosted sequence. Record exact build/configuration and prove the third-client observer join, observer perspective, PortSet layout, and controlled player/observer information separation. Then extend the same live run to terminal observation, replay save/read/metadata cross-check, and bounded cleanup on success and failure. Do not infer any of these from schema comments or fake transports.
3. Wire a host-owned observer controller into production only after the selected protocol sequence is proven. It must own process supervision, observer readiness, lifecycle polling, terminal results, and replay capture. Never fall back to runner stdout or an unproven competitor-host topology.
4. Add immutable, versioned evidence bound to match/session IDs, map and SC2 build, participant/player IDs, admitted build IDs and SHA-256s, terminal results, replay identity/hash/size, timestamps, and validation diagnostics. Bound artifact storage and clean up partial writes/cancellation.
5. Replace fixed-two-participant runtime assumptions only alongside verified SC2 player/team/port semantics and format-aware result validation. Keep the generic runner contract independent of SingularityBot-specific flags.
6. [x] Implement trusted artifact resolution with SHA-256 verification before runner launch and provide a host composition factory that binds the configured package store. [ ] Provision the actual host store from the trusted package pipeline and prove a real runner launch.
7. Publish machine-readable deterministic test results and bounded artifacts for CiAi. The current `.github/workflows/ci.yml` `build-and-check` job runs the SC2 probe unit tests, contract-report adapter tests, .NET core and adapter builds, and the contract-check executable. After the contract-check step (including a failed step that emitted its JSON report), `tools/ci/contract_report_to_trx.py` converts named check outcomes into bounded TRX XML; the workflow uploads both `contract-check-results.json` and `contract-check-results.trx` as `server-sc2-contract-check-results` with 14-day retention. This is a tested report adapter, not a VSTest runner: contract checks remain a `net8.0` console executable invoked with `dotnet run`. The adapter preserves Passed/Failed outcomes, maps unknown statuses to NotExecuted (which fails the run summary), bounds result count and diagnostic text, and rejects duplicate names/invalid timestamps. Its tests verify those mappings and failure cases. CiAi owns artifact provenance normalization and the CI verdict/handoff.
8. Run a real SingularityBot runner integration and at least one independent runner through the generic contract. A setup probe that does not launch the runner is not this proof.

## Verification and authorization boundaries

The current development CI verifies Python probe tests, .NET builds, and contract checks. It does not launch SC2 and does not prove live protocol behavior. A green workflow is code/contract evidence only.

Issue [#1](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/issues/1) tracks host-authoritative terminal results and replay evidence. CiAi owns CI-provider evidence normalization and verdict/handoff; HeadlessAi consumes the bounded report; the host retains lifecycle, budgets, and authorization.

No merge, package publication, release, deployment, or branch deletion is authorized by this work. No live SC2 support claim should be made until the corresponding live evidence exists.
