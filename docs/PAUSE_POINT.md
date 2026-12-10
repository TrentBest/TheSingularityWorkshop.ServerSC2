# ServerSC2 Pause Point

## Current state — 2026-12-09

- Active implementation branch: `development`; the only repository branches are `development` and `master`.
- Latest completed development baseline: `c89a7fabb46056606df134c4d12b34b56e82ac22`.
- Exact-head CI [#642](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/48203666014) passed on `c89a7fabb46056606df134c4d12b34b56e82ac22`, validating the current source/evidence baseline. This documentation refresh is a new change and must receive its own exact-head CI result before it is considered validated. The prior CI #640 run also passed the SC2 probe preflight, TRX report adapter, static site contract, observer package-registration script tests, both .NET builds, and C# contract checks. These are source/synthetic-contract checks—not a live SC2 run, browser/device acceptance, or deployment. This is build, synthetic contract, and static-site source validation—not a live SC2 run, browser/device acceptance, or deployment.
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

The latest completed exact-head baseline before this refresh is [CI #642](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/48203666014), passed on `c89a7fabb46056606df134c4d12b34b56e82ac22`. This documentation refresh must be validated at its own exact head. CI #640 covered SC2 probe preflight, TRX report adaptation, the Simulation Control Deck static contract, observer package-registration script tests, both .NET builds, and C# contract checks. CI #641 independently validated the evidence-pointer refresh. This is synthetic/source validation, not live SC2 or browser/device acceptance. Earlier validations remain historical: [CI #619](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47756478392) passed on `9d6dfc448bd41c98ff13ac11e7f0691a14a001e8`; [CI #624](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47933726587) passed on `a8090867322080c440ef8847d2ac2bb98b892b55`. The provenance-aware site contract also passed in [CI #576](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47705146683); [CI #611](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47753504705), [CI #592](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47751885251), [CI #583](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47705607963), and [CI #571](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47693758876) are retained as historical exact-head validations.

### Not yet live-proven

- Pinned SC2 installation accepts the production three-client startup and exact WebSocket relay handshake.
- CreateGame/JoinGame sequencing and the actual server-issued player IDs work on the pinned build.
- Seven-port allocation and the complete PortSet payload are accepted and correctly isolate the clients.
- Observer target semantics and information visibility are understood. In particular, Participant A's player ID is not assumed to mean neutral/full vision; the documented `observed_player_id = 0` meaning must be tested separately on the pinned build.
- A complete real match reaches Ended and yields terminal results for both assigned participants.
- SaveReplay, ReplayInfo metadata, result agreement, independent digest validation, and retained real replay bytes all succeed.
- Process-tree cleanup is complete under real startup, timeout, cancellation, observer failure, and partial-start scenarios.
- Browser/device acceptance and public Pages route are verified.

## Observer package — approval remains required

The verified candidate is the SingularityBot observer artifact from build workflow [#47459339567](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47459339567), artifact [15906012966](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47459339567/artifacts/15906012966), source commit `6166ec578aff44f96cc66d8f88b2427cbc3bcd3f`, package `singularitybot-observer-host-win-x64`.

- Executable SHA-256: `c1adce417a59196f336e5d3aec6a4978f751a6e8ff2e9bd0de45cc24e4574232`.
- Archive SHA-256: `5d67d06a47db85d95f3e85cca4e2bb1260b6ce3e9309a9524eaa40153324dd38`.
- Artifact expiration: 2027-01-04.

The archive and executable were previously downloaded and verified. **The package has not been registered on a host.** Do not register it, alter host configuration, or treat the candidate as live-operational without explicit owner approval. The repository script `tools/Register-ObserverHostPackage.ps1` validates and stages a digest-named package directory; it does not configure or deploy a host.

## Pages and StoryBuilder

- The repository-owned [Simulation Control Deck](../site/index.html) is implemented with five stations: Topology, Lifecycle, Evidence, Workshop, and Archive. Its opening is silent, skippable/replayable, and reduced-motion aware.
- The Pages workflow remains manual `workflow_dispatch`; CI validates the source contract but does not deploy it.
- StoryBuilder's roster and Archive already identify ServerSC2 as the Match Operations Deck / Simulation Control Deck. The roster's readiness cell is stale: it still says exact-head validation is queued and links historical CI #571. The current source head and exact-head CI #640 are the latest owner-side evidence checkpoint; StoryBuilder has been asked to keep the destination Partial while refreshing its evidence pointer.
- StoryBuilder owns shared narrative continuity and destination wayfinding. ServerSC2 owns the scene's technical truth, source, and evidence. Keep the destination marked Partial until live SC2, browser/device acceptance, and publication are independently verified.

## Next implementation gates

1. **Pinned live host proof.** With the owner's Windows SC2 installation, trusted map, and explicit observer-package registration approval, run the production runtime and retain exact SC2 build, process, WebSocket, and protocol evidence.
2. **PortSet and perspective proof.** Capture the exact server/client PortSet requests and responses. Test the current Participant A target and the documented `observed_player_id = 0` value separately; inspect controlled hidden units and prove no observer-only information reaches either runner.
3. **Terminal and replay proof.** Complete a real match; correlate both terminal results to the host-observed player IDs and immutable assignment; retain replay bytes; validate ReplayInfo map/game/build/results and digest.
4. **Failure and cleanup proof.** Exercise partial startup, observer join failure, runner exit, timeout, cancellation, and shutdown on the pinned installation.
5. **Broader domain capability.** Only after the 1v1 path is live-proven, define format-aware assignment/results, generic runner compatibility, and team/FFA/multi-team support with explicit tests. Do not infer these from the current 1v1 implementation.
6. **Pages acceptance.** Perform browser/device checks and owner review; public deployment remains a separate manual approval.

## Ownership and authorization

- ServerSC2 owns SC2-specific process topology, SC2 protocol, lifecycle, observation, replay, and domain evidence.
- ServerApp owns game-neutral competition/session coordination and immutable assignments.
- SingularityBot owns its strategy and participant runner implementation.
- CiAi owns CI evidence normalization, policy, and governed publication.
- StoryBuilder owns narrative canon and cross-repository visitor continuity.
- No merge, release, package publication, host registration, credential change, Pages deployment, master update, or branch deletion is authorized by this status note.
