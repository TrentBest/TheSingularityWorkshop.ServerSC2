# ServerSC2 Architecture

## Purpose

ServerSC2 is the StarCraft II-specific SimulationServer. It hosts matches for independently developed, protocol-compatible SC2 bots. It owns SC2-specific match provisioning, process supervision, readiness, authoritative evidence collection, and cleanup.

The target topology is one dedicated simulation-host/observer process plus one independent player SC2 process and bot runner per admitted entrant. Match formats are data-driven: 1v1, 2v2, 3v3, FFA, multi-team formats such as 2v2v2, and other SC2-supported layouts. The host must not encode a fixed two-participant or single-opponent assumption.

```text
ServerApp (game-neutral competition host)
  -> immutable MatchAssignment (entrants, builds, teams, format)
  -> ServerSC2.ServerAppAdapter
  -> SimulationServer / ISc2SessionRuntime
       + dedicated SC2 simulation host / observer
       + N player SC2 instances + N independent bot runners
       + readiness, lifecycle, replay, result evidence
  -> approved FSM_COS RuntimeAssembly / MicroBundles where useful
  -> Experiences (reusable versioned artifacts)
```

The current production candidate implements the initial two-participant observer-hosted process topology: two participant SC2 clients and runners, a third observer SC2 client, and a separately pinned observer worker. Participant A's SC2 connection is mediated by a host-owned relay that sends CreateGame and captures the server's JoinGame acknowledgement; Participant B starts only after Participant A's server-issued player ID is known. The observer worker is launched with the host-observed Participant A ID as its current target. This path is synthetic-process tested, not live-SC2-proven: the three-client handshake, PortSet layout, observer perspective, terminal results, replay capture, and cleanup still require a pinned Windows SC2 run. The runtime/factory enforce exactly two participants; larger formats remain target architecture, not implemented capability. See [OBSERVER_HOST_DESIGN.md](OBSERVER_HOST_DESIGN.md) and the [first live-match runbook](FIRST_LIVE_MATCH_RUNBOOK.md).

FSM_COS composes approved MicroBundles. ServerSC2 configures and supervises the SC2 session. FSM_Execution remains the workflow executor. Do not conflate bundle composition, process provisioning, and workflow execution.

## Ownership

| Concern | Owner |
|---|---|
| Reusable competitor/team/competition domain vocabulary and implemented single-elimination progression | Economy |
| Authoritative competition coordination, immutable match assignments, entrant/build admission, team/format policy | ServerApp (reusing Economy contracts) |
| Generic IGameSessionAdapter contract and lifecycle validation | ServerApp.Core |
| SC2 maps, game version, player slots, team mapping, port topology, launch policy | ServerSC2 |
| Observer and player SC2 process lifecycles, readiness, replay/result capture | ServerSC2 SimulationServer |
| Independent bot runner processes and session attachment | ServerSC2 SimulationServer |
| Bot strategy, examples, and optional bot-side SC2 protocol adapter | Each bot implementation; SingularityBot is one toolkit/example |
| Reusable MicroBundle artifacts | Experiences |
| Composition of approved bundles | FSM_COS |
| Host-authored workflow execution | FSM_Execution |

ServerSC2 must not copy the generic bot-build registry or implement its own competing matchmaking/rating system. It must not require entrants to use SingularityBot assemblies or strategy. Tournament/ladder progression belongs above this game adapter: reuse Economy's `Competitor`, `Team`, `Competition`, and `SingleEliminationBracket` primitives through ServerApp. Do not treat `CompetitionFormat.Ladder` as proof that a ladder algorithm, standings projection, or rating system already exists; those are separate future capabilities.

The current upstream authoring audit is recorded in [UPSTREAM_AUTHORING_CONTRACT_INVENTORY.md](UPSTREAM_AUTHORING_CONTRACT_INVENTORY.md), inspected against SingularityBot `development` head `003b4b7f6454e4b0988c3eb47da4f5ae10ff4efb`. The gate is concrete: no authorable MatchDefinition was found; command composition remains outside BotDefinition; the strict v1 JSON Schema omits the typed model's `raceSelection` while rejecting additional properties and still fixes `race` to Terran; mode and race-module availability are separate gates; and complete registered setting schemas plus dynamic Studio rendering remain unfinished. ServerSC2's opaque proposal envelope is transport only. Do not implement a local shadow model to paper over these upstream gaps.

## Target generic bot contract — not yet implemented

The intended generic admission contract is an immutable admitted build artifact plus a documented host-facing runner contract. That contract must define how the host launches the bot, supplies its assigned SC2 listener and bounded configuration, observes protocol-level join identity, and collects terminal diagnostics/results. A compatible bot speaks the supported SC2API protocol through its own implementation or a bundled adapter.

SingularityBot and ExampleBot are first-class development foundations. The long-term host must accept any independently implemented bot that satisfies the generic contract; it must not require SingularityBot strategy or assemblies. **Current implementation limitation:** the production 1v1 process adapter still uses the SingularityBot runner CLI/attachment contract as a compatibility shim. The generic arbitrary-bot runner contract and independent non-SingularityBot compatibility proof are future work. SingularityBot-specific flags, strategy assumptions, or opponent identity parameters must not leak into the eventual generic orchestration boundary.

Executable paths, environment allowlists, process limits, and working directories must come from trusted host configuration and artifact resolution—not participant metadata.

## Trust and configuration

The SC2 server profile is trusted deployment configuration. It pins the adapter/game version, map identity, bounded port ranges, and maximum concurrency. It is not a client-supplied match payload.

Every session is built from an immutable admitted match assignment. The assignment supplies the entrant identities, immutable build references, format, and team grouping. ServerApp should map those from Economy's competition domain into its immutable game-neutral assignment. ServerSC2 validates the admitted values against the selected SC2 profile and supported format before starting processes; it does not own bracket progression, ratings, or standings.

Each competitor receives a dedicated player SC2 listener and its own runner process. The simulation host is a separate SC2 process and must join as an observer; it is not assigned to any entrant. A match must not become Ready until the observer and every player participant have independently passed protocol-level readiness checks.

## SC2 authoring integration (in progress)

Issue [#2](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/issues/2) adds an SC2-specific authoring and management surface without creating a second bot domain or runtime.

- **ServerSC2 owns** the SC2 authoring/session API, authenticated user and session boundaries, proposal persistence/version history, host-side preflight, exact build and runner compatibility checks, and the final revalidation/handoff boundary.
- **SingularityBot owns** the canonical BotDefinition, MatchDefinition, composition contracts, trusted implementation/race/capability/presentation catalogues, setting schemas, semantic validation, and domain diagnostics. ServerSC2 must consume these contracts rather than duplicate them.
- **WebPage/WebApp** remains the established browser host for the Experience. The browser editor is an Experience rendered there; it is not a new ServerSC2 web application or a second bot editor/runtime.
- Browser submissions are declarative proposals only. They cannot supply executable paths, arbitrary types/methods/scripts, trusted validation receipts, runner arguments, or launch permission.
- Before a proposal can be accepted or launched, the server must resolve its exact build/catalogue/runtime pins from host-owned trusted sources, invoke the authoritative SingularityBot validators, persist a server-owned validation result, and revalidate the immutable snapshot immediately before Runner handoff.

The first transport slice is documented in [AUTHORING_PROPOSAL_CONTRACT.md](AUTHORING_PROPOSAL_CONTRACT.md). It preserves exact UTF-8 BotDefinition and MatchDefinition payloads and binds them to build, catalogue, and runtime compatibility pins with an integrity digest. It is **not** an HTTP API, authentication layer, persistence implementation, trusted catalogue resolver, semantic validator, or launch authorization system. Those pieces must not be claimed as implemented until their server-owned boundaries and contract checks exist.

The integration remains blocked from full schema-driven rendering until SingularityBot publishes the complete versioned authoring catalogue and coherent BotDefinition/MatchDefinition/composition contracts. Do not hard-code a parallel settings catalogue in ServerSC2 to hide that dependency. The browser may display only trusted registered capabilities and must clearly distinguish unavailable/logging-only race modules from playable ones.

## ServerApp adapter bridge

ServerSC2.ServerAppAdapter implements the game-neutral IGameSessionAdapter contract from ServerApp.Core. It accepts only an admitted immutable assignment, verifies the game and pinned adapter version, maps every entrant build reference and team assignment into typed launch records, and holds a bounded match-scoped port lease for the session lifetime.

The adapter depends on ServerApp.Core through a source project reference, not a published package. CI checks out ServerApp's development branch alongside this repository. The dependency is intentionally isolated in this adapter project; ServerSC2.Core remains independent of ServerApp.

ISc2SessionRuntime is an injected trusted boundary. The current concrete process runtime implements the initial two-participant candidate: three SC2 clients (one per participant plus one observer), two participant runners, a host-owned Participant A WebSocket relay, and a separate host-pinned observer worker. The relay—not the runner—sends CreateGame on Participant A's connection, validates the response, and captures the server's JoinGame player ID. Participant B is launched only after Participant A's identity is observed. The observer joins after both participant identities are known and is read-only for match evidence. This is synthetic-process tested only; it is not yet live-proven against a pinned SC2 build.

## Port allocation

The current initial 1v1 candidate allocates three distinct SC2 listener ports (two participants plus observer) and reserves a seven-port multiplayer block. Both the seven-port footprint and the complete PortSet payload remain candidate assumptions, not validated SC2 protocol behavior. Port leases are process-local, not OS socket reservations. Do not extrapolate this allocation to larger participant counts or treat it as live-proven.

The full listener and multiplayer footprint must be represented as one typed match lease, checked for overlap/capacity/overflow, and released on every terminal path. A lease is process-local; it is not an OS socket reservation. The process supervisor must handle bind failures, verify actual protocol readiness, and clean up all child processes and leases.

## First vertical slice

1. Validate a trusted SC2 profile and an immutable assignment with at least two entrants, explicit format, and team assignments.
2. Resolve every admitted runner artifact and verify SHA-256 before launch.
3. Validate that the selected map/game version supports the requested player/team format.
4. Allocate the current candidate three-listener/seven-port lease, while treating the exact multiplayer PortSet semantics as an unresolved live-protocol gate.
5. Start the two participant SC2 processes and the observer SC2 process with distinct listeners; start Participant A's runner through the host-owned relay.
6. The relay sends trusted CreateGame on Participant A's SC2 connection, validates its response, then forwards Participant A's JoinGame. Capture the server-issued player ID from the JoinGame acknowledgement; runner stdout is diagnostic only.
7. Start Participant B's runner only after Participant A's server-issued ID is captured, then capture Participant B's server-issued ID from its own acknowledgement.
8. Start the separately pinned observer worker after both participant joins; verify observer readiness and record the exact observed-player target. Then observe terminal state and preserve observer-authored result and replay evidence.
9. Return a validated format-aware terminal snapshot to ServerApp.
10. Persist match/session history and accept the result idempotently before rating projection.

Failure at any stage must prevent false readiness or a fabricated result. Cleanup must be bounded, observable, and safe to retry. No fallback may silently make a competitor the host when the observer role fails.

## Explicit non-goals

- Bot strategy or build-order policy.
- A second generic competition platform.
- Client-selected executable paths, command lines, MicroBundle identities, or workflow handlers.
- A database/ORM. Durable state should use the ServerApp binary journal/checkpoint approach or a compatible append-oriented host-owned format.
- Public matchmaking, ranking, or tournament features before the local observer/result evidence chain works.
