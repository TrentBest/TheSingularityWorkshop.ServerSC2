# ServerSC2 Pause Point

## Current state

- Active work is on `development`; the intended branch set remains exactly `master` and `development`. No merge, release, deployment, or branch deletion was performed.
- The production C# supervisor now implements the observer-hosted candidate topology for exactly two participants: two participant SC2 clients, one observer SC2 client, two participant runners, and one separate host-pinned observer worker.
- ServerSC2's host-owned relay sends `Request.create_game` on Participant A's SC2 WebSocket connection, validates `Response.create_game`, and then forwards that same runner's `JoinGame` traffic on the same connection. The runtime waits for the host's server-acknowledged player ID before launching Participant B. Both runners remain ordinary competitors; neither runner nor bot core owns private-host game creation. Each participant runner connects through its own host-owned loopback WebSocket proxy, and the proxy captures the server's actual `Response.join_game` player ID before forwarding the response. The runtime binds that host-observed ID to the immutable participant assignment and uses the verified game-host ID for the observer target.
- Runner `SC2_JOINED` and `SC2_RESULT` markers remain untrusted diagnostics. Neither marker participates in identity attribution or match completion. The synthetic runner deliberately reports player ID `99`; the relay instead binds the IDs returned by the fake SC2 servers.
- The observer worker waits for SC2 `Status.Ended`, requires resolved terminal results, saves replay bytes, queries ReplayInfo, and rejects disagreement between terminal observation and ReplayInfo player results.
- ServerSC2 reads only the fixed capture files in its host-owned evidence workspace. It attaches a host-generated observer session ID, both host-observed process IDs (worker and SC2 client), and the pinned observer executable SHA-256; checks the trusted expected map name/game version/build metadata; and independently reopens and hashes replay bytes. Participant identity bindings now carry `HostObservedProtocol` provenance from the supervised WebSocket relay. This closes the synthetic identity-attribution gap; it does not prove the live SC2 handshake or three-client topology.
- `Sc2GameSessionHostFactory` now requires both the immutable participant bot-package store and the protected observer package store plus a trusted observer executable SHA-256. The observer worker is not loaded from a participant package or match request.
- The factory composes the ServerSC2 adapter but does not register a ServerApp role or publish an Experiences MicroBundle. That cross-repository composition step remains separate and is not claimed as complete.
- The runtime currently supports exactly two participants. `Sc2MatchProcessPlan` and the port/profile model describe larger topologies, but the production runtime and factory do not enable them.
- `Sc2ProcessRuntimeOptions.ExpectedMapName` is trusted host configuration. The observer join timeout and capture timeout are bounded. Shutdown supervises both runners, all three SC2 clients, and the observer worker; evidence workspaces remain retained after shutdown.
- Port reservations are process-local and are not OS socket reservations. The seven-port multiplayer block and the exact SC2 PortSet layout remain candidate assumptions, not live protocol proof.

## Verification

- ServerSC2 CI #418 passed: [run](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47063823457). Core build, adapter build, Python preflight tests, TRX adapter tests, and **39/39 contract checks** passed.
- ServerSC2 CI #484 passed: [run](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47253763139). Core and adapter builds, Python probe tests, TRX adapter tests, observer-package registration checks, and **43/43 contract checks** passed.
- The new synthetic-process contract starts fake SC2 listeners, participant runners, and the host-pinned observer worker through the production relay. The fake SC2 listeners return distinct protobuf JoinGame acknowledgements while both runners deliberately print the spoofed player ID `99`. The runtime reaches Completed only using the host-observed IDs and retained synthetic terminal/replay evidence. This proves the implemented relay and assignment-binding path at the synthetic protocol boundary; it does not launch StarCraft II.
- SingularityBot Build #2508 passed: [run](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47067162889). It publishes a self-contained Windows x64 observer worker package.
- Observer executable SHA-256: `014c9c5f183fd22d0ed5ad9e84ea29026053667d1dc4aba0a53713e1ef510873`.
- Verified temporary artifact: [workflow #47459339567 / artifact 15906012966](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47459339567/artifacts/15906012966), source commit `6166ec578aff44f96cc66d8f88b2427cbc3bcd3f`, executable SHA-256 `c1adce417a59196f336e5d3aec6a4978f751a6e8ff2e9bd0de45cc24e4574232`, archive SHA-256 `5d67d06a47db85d95f3e85cca4e2bb1260b6ce3e9309a9524eaa40153324dd38`, expires 2027-01-04. The archive was downloaded and its two entries, size, and executable digest were verified. The prior `cdf8e87` artifact is stale. No package registration or host configuration change has been performed.
- **No live SC2 observer join, terminal result capture, replay save/read, controlled visibility proof, or end-to-end match has been demonstrated.** The direct-protocol observer worker package now builds and its actual artifact/manifest/hash have been verified, but it is not registered on a host. Explicit host installation and trusted-hash configuration remain separate steps. Do not make a live-operational support claim yet.

## Host package registration

The trusted package store layout is:

```text
<ObserverHostPackageStoreRoot>/
  014c9c5f183fd22d0ed5ad9e84ea29026053667d1dc4aba0a53713e1ef510873/
    SingularityBot.ObserverHost.exe
    observer-host-package.json
```

Configure `Sc2GameSessionHostOptions.ObserverHostPackageStoreRoot` and `ObserverHostSha256` from trusted host settings. The configured digest is the trust anchor; the manifest is checked package metadata. The runtime re-hashes the executable before launch. Do not copy the observer executable into participant bot packages. The repository script `tools/Register-ObserverHostPackage.ps1` verifies the downloaded archive/manifest/executable and atomically stages the digest-named directory without overwriting an existing package; it does not deploy or alter host configuration. ServerSC2 CI #440 validates successful/idempotent registration and rejects wrong pins and same-size executable tampering.

See [observer-host design](OBSERVER_HOST_DESIGN.md) for the complete package and evidence contract.

## Standalone SC2 protocol probe

The opt-in developer harness remains under `tools/sc2-probe/`. It uses pinned developer-only dependencies (`s2clientprotocol==5.0.17.98310.0` and `websocket-client==1.9.2`); these are not ServerSC2 production dependencies.

The probe has distinct evidence levels:

1. **Default bootstrap:** only with explicit `--execute`, preflights trusted paths/ports/version inputs, launches three isolated SC2 processes, sends RequestPing to each API endpoint, records build metadata/logs, and performs bounded cleanup.
2. **Opt-in setup sequence:** additionally requires `--setup-sequence` and explicit player races, server PortSet, and repeated client PortSets. It follows Participant A CreateGame and JoinGame, Participant B JoinGame, then independent observer JoinGame. The observer target is derived from Participant A's JoinGame acknowledgement. After setup it captures GameInfo and fog-respecting raw Observation snapshots.
3. **Opt-in race-match setup:** `--race-match` attempts one Participant plus a native Computer opponent and captures setup observations. The probe client stands in for the player; it does not launch SingularityBot.

The separate Python `sc2_observer_capture.py` helper remains a fake-transport-tested probe utility and is not invoked by `run_probe`. Production candidate capture is performed by the separate C# `SingularityBot.ObserverHost` executable described above. Neither has live SC2 proof yet. CI never launches SC2.

See [SC2 runtime protocol notes](SC2_RUNTIME_PROTOCOL.md) for invocation inputs, request/evidence semantics, and unresolved live questions.

## Cross-repository runner contract status

- SingularityBot remains independently owned. Its existing participant Runner contract uses `--GamePort`, `--StartPort`, and `--OpponentId`; this is a compatibility detail, not the generic ServerSC2 runner contract.
- SingularityBot's `GameConnection` exposes player join, observer join, observation, replay save, and ReplayInfo primitives. The separate host-only observer executable consumes those APIs directly; it is not a participant Runner mode.
- The participant runner's stdout result markers remain untrusted diagnostics. ServerSC2 owns process-tree supervision, cancellation/timeouts, assignment authority, raw evidence provenance, bounded replay persistence/hash, immutable evidence, and fail-closed completion.
- The current C# runtime still uses SingularityBot-shaped participant arguments. A generic arbitrary-bot runner contract and independent runner compatibility proof remain future work.

## Next implementation gates

1. **Host-owned CreateGame and participant JoinGame identity — implemented and CI-verified synthetically.** The host relay sends and validates CreateGame on Participant A's SC2 connection, then parses the server's JoinGame acknowledgement. The runtime waits for Participant A's server player ID before launching Participant B. CI [#47459732497](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47459732497) passes the fake-listener contract in which runner stdout deliberately spoofs ID `99`; the host uses the distinct server-returned IDs. The live SC2 handshake, endpoint path, and acknowledgement behavior remain unproven until a pinned-install integration run.
2. **Register the observer package on the intended host.** Copy the CI artifact into the protected immutable store layout above and pin its SHA-256 in trusted configuration. Do not create a release or deploy as part of this step.
3. **Run a pinned live SC2 startup proof.** Use a trusted local SC2 installation/map. Prove the three SC2 listeners, host-relay CreateGame, Participant A JoinGame, Participant B JoinGame, and the independent observer JoinObserver sequence on that exact build.
4. **Prove PortSet semantics.** Verify the seven-port block and the complete server/client PortSet payloads for the observer plus both participants. Current arithmetic is not enough; derive and validate from the pinned protocol/coordinator behavior.
5. **Prove observer perspective and information isolation.** Confirm the current host-participant `observed_player_id` target semantics and test controlled hidden units so no participant receives observer-only/global information.
6. **Prove real terminal/replay evidence.** Run a complete match; confirm Status.Ended, terminal results, SaveReplay, ReplayInfo map/game/data/build metadata, and agreement between terminal and replay results. Preserve the replay and validate it through the host evidence root.
7. **Prove failure cleanup.** Exercise partial startup, observer join failure, runner exit, timeout, cancellation, and shutdown. Confirm all process trees stop and evidence remains retained.
8. **Only then broaden formats or participant counts.** Team, FFA, multi-team, and arbitrary-bot runner support require explicit protocol/result semantics and dedicated tests; the current production runtime is still exactly 1v1.
9. Keep deterministic CI evidence and contract reports flowing through CiAi. The current CI tests synthetic/fake boundaries only and must not be described as live SC2 proof.

## Verification and authorization boundaries

Issue [#1](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/issues/1) tracks observer-backed terminal results and replay evidence. CiAi owns CI-provider evidence normalization and verdict/handoff; ServerSC2 owns SC2 process lifecycle, trusted evidence provenance, and match completion.

No merge, package release, production registration, deployment, or branch deletion is authorized by this work. No live SC2 support claim should be made until the corresponding live evidence exists.
