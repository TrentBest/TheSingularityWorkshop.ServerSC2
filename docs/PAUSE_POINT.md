# ServerSC2 Pause Point

## Current state — 2026-12-13

- Active implementation branch: `development`; the only repository branches are `development` and `master`.
- Latest implementation/evidence baseline: `1bd113bf4a8a346ee43653773e0b5f46feb2ca69`.
- Exact-head CI [#669](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/49079112398) passed on `1bd113bf4a8a346ee43653773e0b5f46feb2ca69`, including the C# contract suite, SC2 probe preflight, TRX adapter, Simulation Control Deck site contract, observer-registration script tests, and both .NET builds. [Chromium browser preview #12](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/49078967257) passed on the immediately preceding site-source revision `7b27fffa289b676800af55575627ca3b1713f76f`, including all five stations, arrival/replay, keyboard navigation, reduced motion, mobile layout, and no page errors. No public Pages deployment or live SC2 run was performed.
- The upstream authoring inventory was refreshed against SingularityBot `development` head `003b4b7f6454e4b0988c3eb47da4f5ae10ff4efb`; the full schema-driven hosted authoring gate remains blocked by missing upstream contracts, not by a missing ServerSC2 shadow model.
- Batch-experiment and first-race-ladder documentation were reconciled with the current synthetic observer-assisted runtime; dated pre-integration notes are explicitly marked historical.
- The production C# supervisor implements a synthetic-process-tested 1v1 candidate: two participant SC2 clients, two participant runners, a third observer SC2 client, and a separate host-pinned observer worker.
- A host-owned loopback WebSocket relay sends CreateGame on Participant A's SC2 connection, validates the response, then forwards that participant runner's JoinGame traffic on the same connection. The relay captures the SC2 server's JoinGame player ID. Participant B is not launched until Participant A's server-acknowledged identity is bound.
- Both participant runners connect through separate host-owned loopback WebSocket proxies. The supervisor binds server-returned player IDs to immutable participant assignments with `HostObservedProtocol` provenance. Runner `SC2_JOINED` and `SC2_RESULT` stdout markers are diagnostics only; synthetic runners deliberately spoof identity to prove they are not trusted.
- After both participant identities are bound, the supervisor launches the independently pinned observer worker against the third SC2 client. The current observer target is Participant A's server-observed player ID. This is **not** a proven neutral/full-vision observer perspective.
- The worker waits for SC2 `Status.Ended`, requires terminal results, saves replay bytes, and requests ReplayInfo. The host validates the capture against immutable assignment, participant join bindings, expected map/game/build metadata, and replay digest before allowing Completed.
- The host factory requires trusted participant and observer package stores and a configured observer executable digest. It does not register a ServerApp role or publish an Experiences MicroBundle; those composition steps remain separate.
- Production runtime and factory currently support exactly two participants. The generic arbitrary-bot runner contract and larger formats are targets, not current capabilities.
- Port reservations are process-local coordination, not OS socket reservations. The candidate seven-port footprint and exact PortSet semantics remain unproven against a pinned live SC2 installation.
- Shutdown supervises the two runners, all three SC2 clients, and the observer worker; deterministic tests cover synthetic process behavior. Live cleanup remains unproven.

## Evidence classification

### Implemented and synthetically verified

- Host-owned CreateGame preamble and response validation on Participant A's connection.
- Host-owned WebSocket relays and server-acknowledged JoinGame identity binding.
- Participant B launch gating on Participant A's server-observed identity.
- Separate observer process/worker startup after both participant identities are bound.
- Terminal-result/replay capture contract, ReplayInfo agreement, assignment/map/build validation, and replay hashing.
- Fail-closed behavior and synthetic process supervision/cleanup contracts.
- Simulation Control Deck source and static contract checks.

The latest completed exact-head implementation/evidence checkpoint is [CI #669](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/49079112398), passed on `1bd113bf4a8a346ee43653773e0b5f46feb2ca69`. The PortSet boundary regressions validate profile, process-plan, and production-runtime agreement: `StartPort` is the base/anchor and the current 1v1-plus-observer candidate allocates `StartPort + 1` through `StartPort + 7`, inclusive. This is an allocation invariant, not proof that SC2 accepts the complete PortSet payload. The current site-source revision `d47469a8d140973147d4047f52b0b341a3ed7e3e` passed [Chromium browser preview #12](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/49078967257), which uploaded review screenshots and a machine-readable report. CI and browser-preview evidence are source/synthetic and bounded browser validation, not live SC2 or public Pages acceptance. Earlier validations remain historical: [CI #619](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47756478392) passed on `9d6dfc448bd41c98ff13ac11e7f0691a14a001e8`; [CI #624](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47933726587) passed on `a8090867322080c440ef8847d2ac2bb98b892b55`. The provenance-aware site contract also passed in [CI #576](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47705146683); [CI #611](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47753504705), [CI #592](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47751885251), [CI #583](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47705607963), and [CI #571](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47693758876) are retained as historical exact-head validations.

### Not yet live-proven

- Pinned SC2 installation accepts the production three-client startup and exact WebSocket relay handshake.
- CreateGame/JoinGame sequencing and the actual server-issued player IDs work on the pinned build.
- Seven-port allocation and the complete PortSet payload are accepted and correctly isolate the clients.
- Observer target semantics and information visibility are understood. In particular, Participant A's player ID is not assumed to mean neutral/full vision; the documented `observed_player_id = 0` meaning must be tested separately on the pinned build.
- A complete real match reaches Ended and yields terminal results for both assigned participants.
- SaveReplay, ReplayInfo metadata, result agreement, independent digest validation, and retained real replay bytes all succeed.
- Process-tree cleanup is complete under real startup, timeout, cancellation, observer failure, and partial-start scenarios.
- Broader browser/device acceptance and the public Pages route are verified. The bounded Chromium browser preview passed on the current exact source head.

## Observer package — approval remains required

The verified candidate is the SingularityBot observer artifact from build workflow [#47459339567](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47459339567), artifact [15906012966](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47459339567/artifacts/15906012966), source commit `6166ec578aff44f96cc66d8f88b2427cbc3bcd3f`, package `singularitybot-observer-host-win-x64`.

- Executable SHA-256: `c1adce417a59196f336e5d3aec6a4978f751a6e8ff2e9bd0de45cc24e4574232`.
- Archive SHA-256: `5d67d06a47db85d95f3e85cca4e2bb1260b6ce3e9309a9524eaa40153324dd38`.
- Artifact expiration: 2027-01-04.

The archive and executable were previously downloaded and verified. **The package has not been registered on a host.** Do not register it, alter host configuration, or treat the candidate as live-operational without explicit owner approval. The repository script `tools/Register-ObserverHostPackage.ps1` validates and stages a digest-named package directory; it does not configure or deploy a host.

## Pages and StoryBuilder

- The repository-owned [Simulation Control Deck](../site/index.html) is implemented with five stations: Topology, Lifecycle, Evidence, Workshop, and Archive. Its opening is silent, skippable/replayable, and reduced-motion aware.
- The Pages workflow remains manual `workflow_dispatch`; CI validates the source contract but does not deploy it.
- StoryBuilder's roster and Archive already identify ServerSC2 as the Match Operations Deck / Simulation Control Deck. The roster's prior evidence pointer is stale. StoryBuilder was notified through [issue #21 coordination comment](https://github.com/TrentBest/StoryBuilder/issues/21#issuecomment-7661122386) of exact-head CI #660 and Chromium browser preview #9 while retaining Partial readiness.
- StoryBuilder owns shared narrative continuity and destination wayfinding. ServerSC2 owns the scene's technical truth, source, and evidence. Keep the destination marked Partial until live SC2 protocol/evidence gates, broader browser/device and public-route acceptance, observer package registration approval, and publication are independently verified.

## Next implementation gates

1. **Pinned live host proof.** With the owner's Windows SC2 installation, trusted map, and explicit observer-package registration approval, run the production runtime and retain exact SC2 build, process, WebSocket, and protocol evidence.
2. **PortSet and perspective proof.** Capture the exact server/client PortSet requests and responses. Test the current Participant A target and the documented `observed_player_id = 0` value separately; inspect controlled hidden units and prove no observer-only information reaches either runner.
3. **Terminal and replay proof.** Complete a real match; correlate both terminal results to the host-observed player IDs and immutable assignment; retain replay bytes; validate ReplayInfo map/game/build/results and digest.
4. **Failure and cleanup proof.** Exercise partial startup, observer join failure, runner exit, timeout, cancellation, and shutdown on the pinned installation.
5. **Broader domain capability.** Only after the 1v1 path is live-proven, define format-aware assignment/results, generic runner compatibility, and team/FFA/multi-team support with explicit tests. Do not infer these from the current 1v1 implementation.
6. **Pages acceptance.** The bounded Chromium preview has passed; perform broader browser/device checks and owner review. Public deployment remains a separate manual approval.

## Ownership and authorization

- ServerSC2 owns SC2-specific process topology, SC2 protocol, lifecycle, observation, replay, and domain evidence.
- ServerApp owns game-neutral competition/session coordination and immutable assignments.
- SingularityBot owns its strategy and participant runner implementation.
- CiAi owns CI evidence normalization, policy, and governed publication.
- StoryBuilder owns narrative canon and cross-repository visitor continuity.
- No merge, release, package publication, host registration, credential change, Pages deployment, master update, or branch deletion is authorized by this status note.
