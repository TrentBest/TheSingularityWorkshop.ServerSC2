# SC2 Match Topology and Observer Integration

## Decision and current integration candidate

ServerSC2 hosts arbitrary SC2 bot competitions, not just 1v1. A match is defined by an immutable set of admitted bot entrants and a trusted competition format. Supported formats should include 1v1, 2v2, 3v3, FFA, and multi-team formats such as 2v2v2, subject to the pinned SC2 build's actual player, team, and networking limits.

**The current cross-repository integration candidate is participant-hosted game creation:** Participant A's SC2 connection issues `CreateGame` and then joins as Participant A; Participant B and every additional entrant join from their own SC2 processes; an independent observer joins from its own SC2 process. Participant A remains an ordinary competitor and must not receive observer data or authority over another entrant. The observer is infrastructure, never a competitor, and owns read-only observation, terminal-result collection, and replay capture.

This candidate is grounded in the SingularityBot runner contract and source inspection, and is the sequence selected in ServerSC2 issue #1. It is **not live-proven**. Do not substitute the earlier observer-created-game sequence as the integration contract, and do not describe this topology as operational until the pinned-build proof gates below pass. If later protocol evidence requires a different sequence, update both repositories' versioned contracts and tests together before production wiring.

The number of competitors and their team grouping come from the immutable match assignment. ServerSC2 must not hard-code two participants, a single opponent, or a binary win/loss model. The exact SC2 player/team setup mapping must be verified against the pinned game build before each format is enabled.

## Process roles

| Process | Responsibility | Authority |
|---|---|---|
| Participant A SC2 instance | Create the multiplayer game and join as Participant A; expose only Participant A's player listener | Ordinary entrant; no observer privileges or cross-entrant access |
| Independent observer SC2 instance | Join the created game as observer, monitor lifecycle, collect replay/result evidence | Match observation only; no player actions |
| Player SC2 instance per remaining entrant | Expose that entrant's SC2API listener and provide its observation/action channel | That entrant's game session only |
| Bot runner per entrant | Connect only to its assigned player listener and submit actions for that entrant | That entrant only |

These are independently supervised processes, not necessarily separate physical machines. A single trusted host can supervise them locally at first. Process and endpoint boundaries should permit later placement on separate workers.

## Host-only observer worker package

The observer implementation is a separate executable in \`TrentBest/TheSingularityWorkshop.SingularityBot\`, not an additional mode inside the participant Runner. Its CI Build workflow produces a self-contained Windows x64 executable and a descriptive package manifest.

- CI run: [SingularityBot Build #2508](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47067162889) (all build and test steps passed)
- Sith policy run: [#2817](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47067164428) (passed)
- Artifact name: \`singularitybot-observer-host-win-x64\`
- Artifact ID: \`15699928024\` (temporary GitHub Actions artifact; expires 2027-01-02)
- Source commit: \`cdf8e87a6de70389348caf8d31a50923dddfd534\`
- Archive SHA-256: \`eac2aa4a4313222c715e4d166686ebddd8dd04900a3fcd06941cc6ef33f7bee5\`
- Executable: \`SingularityBot.ObserverHost.exe\` (74,568,411 bytes)
- Executable SHA-256: \`014c9c5f183fd22d0ed5ad9e84ea29026053667d1dc4aba0a53713e1ef510873\` (independently recomputed from the downloaded artifact and matched against the embedded manifest)

The trusted host must register the executable under a protected package store using the digest as its package directory:

\`\`\`text
<ObserverHostPackageStoreRoot>/
  <executable-sha256>/
    SingularityBot.ObserverHost.exe
    observer-host-package.json
\`\`\`

Register the downloaded CI zip on the host with the repository script:

\`\`\`powershell
.\tools\Register-ObserverHostPackage.ps1 \`
  -ArtifactZipPath .\singularitybot-observer-host-win-x64.zip \`
  -PackageStoreRoot C:\ServerSC2\observer-packages \`
  -ExpectedSha256 014c9c5f183fd22d0ed5ad9e84ea29026053667d1dc4aba0a53713e1ef510873
\`\`\`

The script accepts exactly the two expected root entries, validates the embedded manifest and executable bytes, creates the digest-named directory using a same-volume staging move, and refuses to overwrite an existing package. It does not modify host configuration, set ACLs, launch SC2, or deploy anything. The package store must still be protected by the host administrator. ServerSC2 CI #440 runs the script against synthetic archives and passes valid registration, idempotency, wrong-pin rejection, and same-size executable-tamper rejection checks.

The production composition root requires \`Sc2GameSessionHostOptions.ObserverHostPackageStoreRoot\` and \`ObserverHostSha256\`. The digest in trusted host configuration is the trust anchor; the manifest's schema, source commit, runtime, file name, size, and digest are checked as package metadata. The runtime re-hashes the executable immediately before launch. Never place this worker in a participant bot package or accept its path/digest from a match request.

This artifact is a temporary CI build artifact, not a GitHub Release, production registration, or deployment. The host package has not yet been registered on a live SC2 machine.

## ServerApp composition boundary

`Sc2GameSessionHostFactory` composes the ServerSC2 adapter and process runtime from trusted host options; it does not itself register a ServerApp role or publish an Experience MicroBundle. ServerApp keeps `IGameSessionAdapter` game-neutral and expects the SC2-specific integration to be supplied through an approved composition boundary. No ServerApp role registration, Experiences MicroBundle publication, or live host configuration is claimed by this work. Those are separate integration steps after the local SC2 process/evidence path is proven.

## Evidence and trust boundary

The worker writes `observer-capture.SC2Replay` and `observer-capture.json`. Its versioned manifest contains the observer/observed player IDs, terminal observation results, ReplayInfo results, replay byte count/SHA-256, map name, game version, data version/build/base build, capture-start timestamp, and terminal-observed timestamp.

The worker manifest and stdout are candidate capture inputs, not authority. ServerSC2 attaches a host-generated observer session ID, the observer-worker PID, the observer SC2-client PID, and the host-pinned observer executable SHA-256. **Current identity limitation:** participant player IDs are presently parsed from each participant runner's `SC2_JOINED` stdout marker. That is participant-controlled input, not a host-owned JoinGame acknowledgement. The runtime labels these bindings `ParticipantRunnerStdout`, and `Sc2MatchEvidenceValidator` rejects them with `evidence.join-bindings.source-untrusted`; they may coordinate candidate observer startup but cannot authorize result attribution or Completed. A host-owned SC2 protocol observation/bridge must replace this source before production completion is enabled. The validator continues to check observer identity, immutable assignment, terminal/replay result agreement, trusted map/game metadata, and independently hashed replay bytes. Evidence workspaces are retained after process shutdown.

## Bot compatibility and open ladder

ServerSC2 is a host for compatible SC2 bots, not a SingularityBot-only host.

- Admission identifies an immutable bot build and its content hash. The artifact may be built with SingularityBot, ExampleBot, or an independent implementation.
- The host-facing contract is a documented runner launch/attachment contract: trusted executable artifact, fixed host-supplied arguments or environment, assigned SC2 listener, bounded working directory/resources, and structured join/result evidence.
- A bot must implement or be packaged behind that contract and speak the supported SC2API protocol. It does not need to reference SingularityBot assemblies or inherit its strategy.
- SingularityBot is a first-class example and development toolkit: bot developers can reuse its protocol adapter, ExampleBot foundations, and strategy infrastructure to create their own behaviors. Those are developer conveniences, not ladder admission requirements.
- ServerSC2 must not copy SingularityBot strategy or require its private CLI flags such as `--OpponentId`. Any SingularityBot-specific adapter belongs in the bot package or an explicit compatibility shim, outside the generic host contract.
- Artifact resolution and SHA-256 verification remain host-owned. Never accept arbitrary executable paths or command lines from entrant metadata.

## Current implementation sequence (candidate topology; not live-proven)

The ServerSC2 C# supervisor now wires the following exact two-participant path. It is executable code and synthetic-process tested, but its SC2 handshake and port layout have not yet been proven against a live pinned SC2 installation.

1. Validate the immutable ServerApp assignment, exactly two admitted participant builds, trusted map/game profile, and listener-port boundaries.
2. Resolve and hash-verify both immutable participant runner artifacts and the separately host-pinned observer executable before starting any process.
3. Create an opaque host-owned evidence workspace and lease two participant listeners, one observer listener, and the current seven-port multiplayer block.
4. Start both participant SC2 clients and the independent observer SC2 client, each with its own listener.
5. Start Participant A's runner with the trusted CreateGame/map arguments and Participant B's runner with only its own player listener. Participant A creates the game and joins as an ordinary player; Participant B joins independently.
6. Wait for both participant runners to emit `SC2_JOINED`. These are runner-controlled stdout markers only; they are not host-owned JoinGame acknowledgements. The runtime records their IDs with `ParticipantRunnerStdout` provenance and cannot use them to authorize Completed.
7. Wait for the observer SC2 listener, then launch the host-pinned observer worker. The runtime currently supplies Participant A's runner-reported ID as `--observed-player-id`; this is a candidate startup input, not a host-verified assignment identity.
8. Require the worker's observer-join readiness marker to report the same observed player ID and a distinct nonzero observer player ID.
9. The worker waits for SC2 `Status.Ended`, requires resolved terminal results, saves replay bytes, queries ReplayInfo, and rejects result disagreement between terminal observation and ReplayInfo.
10. When the worker exits successfully, ServerSC2 reads only the fixed manifest/replay filenames in its own evidence workspace. It attaches the observer process/session identity and immutable assignment, compares trusted map/game/build metadata, and independently reopens and hashes replay bytes. The current player-ID bindings still originate from runner stdout and are explicitly rejected by the evidence validator.
11. Only a passing `Sc2MatchEvidenceValidator` result can produce `Completed`. Missing, mismatched, tampered, or unverified evidence fails closed; there is no competitor-hosted fallback.
12. Stop all runners, observer worker, and SC2 process trees with bounded cleanup. Retain the evidence workspace for explicit host retention/cleanup policy.

The seven-port reservation and `observed_player_id` choice remain candidate protocol assumptions. Synthetic process tests prove supervisor ordering, replay hashing, and that runner-sourced participant IDs fail closed—not that Blizzard's pinned SC2 build accepts this topology. The current synthetic runtime path intentionally reaches Failed after capture because it has no host-owned participant JoinGame source.

## Port allocation

The process-local allocator leases one distinct SC2 API listener per participant plus one additional observer listener. Its profile capacity and slot stride reserve `MaximumParticipantsPerMatch + 1` listener ports per concurrent match. The production C# runtime now starts the observer SC2 client and the host-pinned worker, and the process-plan/runtime validators reject listener collisions and overlap with the separately reserved multiplayer block. This proves local process orchestration in synthetic tests only; it does not prove the observer PortSet or join handshake works on live SC2.

The current two-participant profile reserves a seven-port multiplayer block using the reference coordinator's arithmetic (one shared port plus server/client PortSet pairs for two participants and the proposed observer). That count is still a candidate reservation, not a validated observer PortSet contract. The source-inspected SingularityBot runner currently supplies one client PortSet, and Blizzard's `ControlImp::RequestJoinGame` source describes its current serialized multiplayer support as 1v1-only. A third observer connection therefore cannot safely be added by simply allocating a listener or extrapolating another client pair. Before changing the production launch topology, derive and live-verify the complete layout from Blizzard's `RequestJoinGame`, `PortSet`, and reference coordinator `SetupPorts` behavior. Determine:
- the observer's listener port;
- one listener per competitor;
- the server PortSet and every client PortSet required by the observer plus all players;
- whether the same complete PortSet collection must be supplied to every joining client;
- whether observer participation consumes the same networking footprint as a player;
- how the required footprint scales with N participants;
- collision-free allocation across concurrent matches.

Represent the result as a typed match-level lease, not scattered integer offsets. Validate range overlap, capacity, overflow, and release/reuse in contract tests. A process-local lease prevents collisions within one host process; it is not an OS socket reservation.

The reference coordinator's current arithmetic is documented in [SC2_RUNTIME_PROTOCOL.md](SC2_RUNTIME_PROTOCOL.md). It is not proof that an observer counts as an ordinary multiplayer client in the target flow.

## Fairness and information boundaries

- All player clients use the same pinned game version, map, game settings, and equivalent launch policy.
- Entrant-to-player-slot and starting-location assignment must be randomized or rotated under trusted match policy. Team assignments must be preserved, and no entrant should be permanently favored by assignment order.
- Give every runner equivalent resource limits, working-directory isolation, environment allowlists, and logging.
- Each runner connects only to its own player SC2 listener. Never forward observer observations, global vision, replay state, or observer-derived hidden information to any bot.
- The observer process has no player identity and must not issue player actions. Its observer API surface is read-only for adjudication; camera/perspective controls are presentation-only.
- Record build hashes, game/map version, entrant IDs, SC2 player IDs, team IDs, assigned slots, start locations, resource budgets, and evidence hashes.
- Define format-specific result semantics. FFA ranking, team wins, draws, ties, disconnects, and forfeits must not be collapsed into a two-player result model.

A neutral observer removes the designated-competitor-host asymmetry. It does not by itself eliminate map-side, scheduling, hardware, latency, or resource asymmetries; those require explicit match policy and measurement.

## Scaling beyond 1v1

The architecture scales by adding one player SC2 client and one runner per admitted entrant while retaining one observer host, within verified SC2 limits. The allocator and supervisor must be parameterized by participant count and format; they must not special-case exactly two players or infer a single opponent.

ServerApp remains responsible for generic competition policy and immutable admission. ServerSC2 owns SC2-specific topology, map/game setup, team mapping, process lifecycle, and authoritative evidence. Other game adapters can use the same game-neutral ServerApp competition model without depending on SC2.

## Required proof gates

1. **Protocol proof:** Participant A's CreateGame-then-player-join sequence, independent player joins, and independent observer join succeed on the pinned SC2 version; verify the current host-participant `observed_player_id` target semantics and whether all-player observation requires a different value.
2. **Format proof:** prove player/team setup and result semantics for each enabled format (1v1, teams, FFA, multi-team); do not advertise unsupported formats.
3. **Port proof:** all SC2 clients join one match with the derived PortSet layout; no port collision across concurrent matches.
4. **Isolation proof:** each bot receives only its own player observation and cannot connect to the observer endpoint or another entrant's listener.
5. **Fairness proof:** all entrants receive symmetric settings and resource budgets; slot/team assignment follows trusted policy.
6. **Lifecycle proof:** startup, readiness, early exit, timeout, cancellation, match completion, replay save, and cleanup work for variable participant counts.
7. **Evidence proof:** observer-captured results map to every acknowledged player ID, immutable entrant/build identity, and team assignment; replay and result artifacts are retained and verifiable.
8. **Compatibility proof:** at least one SingularityBot-based runner and one independent SC2 bot runner can enter the same generic host contract without host-side strategy dependencies.
9. **CI proof:** the synthetic-process contract starts fake SC2 listeners, participant runners, and a host-pinned observer worker, then validates Ready → Failed when runner stdout is the only participant player-ID source. It proves the trust boundary fails closed; it is not a live SC2 proof.

The current C# supervisor is now observer-hosted in its implemented process topology, but it must not be described as operational on live SC2 until the protocol, PortSet, visibility, and replay gates close. Do not silently fall back to competitor-hosted matches if observer startup or capture fails; fail closed and report the missing capability.
