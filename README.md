<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# ServerSC2

**StarCraft II-specific competitive game-session host.** ServerSC2 executes admitted matches for competition formats coordinated by ServerApp. It is not a second tournament/ladder system and is not a home for bot strategy.

## Responsibility boundary

- **Economy** owns reusable, game-neutral competition vocabulary and progression primitives (competitors, teams, competition registration/lifecycle, and the implemented single-elimination bracket). Its `Ladder` format is currently a format identifier, not a completed ladder/rating engine.
- **ServerApp** owns authoritative competition/session coordination, immutable match assignments, bot-build admission, trusted role selection, and the generic game-session lifecycle contract. It should reuse Economy's domain primitives rather than recreate them.
- **ServerSC2** owns StarCraft II session configuration, game-specific slot and port allocation, SC2 process supervision, bot attachment, readiness, termination, replay capture, and authoritative game-result evidence.
- **SimulationServer** is the target runtime model: Participant A's assigned runner creates the match through its own player SC2 process, each remaining entrant joins through an isolated player process and runner, and an independent observer joins last to collect authoritative evidence. The observer never creates the game or receives a competitor identity. The C# supervisor now launches two player clients/runners plus a third observer client and host-pinned observer worker for the initial 1v1 slice. This topology is synthetic-process tested but not yet live-proven against SC2.
- **Experiences** remains the source of reusable, versioned MicroBundles. ServerSC2 may compose approved bundles through FSM_COS; it does not duplicate their domain implementations.
- **SingularityBot** remains an independently launched player runtime and a bot-authoring foundation. Its strategy and bot-side SC2 protocol adapter do not move into this repository, and it is not a required host dependency.
- **FSM_COS** composes approved MicroBundles. **FSM_Execution** executes host-authored workflows. **FSM_API** supplies runtime state/context primitives.

The first target is a controlled local 1v1 vertical slice. Economy's single-elimination bracket is reusable tournament progression; ladder standings, rating calculations, matchmaking policy, and durable competition orchestration are not implemented by ServerSC2.

## Trust model

Only trusted host configuration may choose the SC2 installation, maps, runtime roots, process limits, and adapter versions. A client or bot must never supply executable paths, arbitrary arguments, bundle IDs, or workflow handlers. Every match pins immutable participant build identities and a versioned game profile before launch.

## Development

Work on development. Keep master aligned with the last released state; do not publish, merge, release, or deploy without explicit authorization.

The current foundation includes validated server profiles, a scaled observer-plus-participants port reservation model, a ServerApp IGameSessionAdapter bridge, an observer-oriented process-plan contract, and an observer-hosted process supervisor for the initial two-participant slice. The supervisor starts three SC2 clients, two participant runners, and a separate host-pinned observer worker. Participant A owns CreateGame authority and remains an ordinary competitor. **Identity gate remains open:** participant player IDs currently come from participant-controlled `SC2_JOINED` stdout markers, not a host-owned protocol acknowledgement. The runtime records this as untrusted provenance and the evidence validator rejects it; synthetic capture therefore fails closed rather than producing Completed. A host-owned protocol observation/bridge is required before completion can be enabled. Replay bytes, map/build metadata, observer identity, and result agreement are independently validated. This is not a live SC2 match: the actual SC2 handshake, PortSet layout, observer perspective, host-owned player identity, and real replay capture still require a pinned-install integration run. The runtime and host factory currently enforce exactly two participants. Port reservations are process-local and are not OS-level socket reservations.

See [batch simulation and bot experiments](docs/BATCH_EXPERIMENTS.md) for the planned reproducible opener-search and build-regression harness. See the [SingularityBot immutable build handoff](docs/SINGULARITYBOT_BUILD_HANDOFF.md) for package layout, digest verification, and launch sequencing. The adapter composition entry point is `Sc2GameSessionHostFactory.Create`, which requires a host-owned package-store root and rejects unsupported participant topology or map mismatch. See [the architecture](docs/ARCHITECTURE.md), [SimulationServer orchestration](docs/SIMULATION_SERVER.md), [SC2 runtime protocol notes](docs/SC2_RUNTIME_PROTOCOL.md), [the first three-race ladder plan](docs/FIRST_RACE_LADDER.md), [observer-host design](docs/OBSERVER_HOST_DESIGN.md), and [the pause point](docs/PAUSE_POINT.md).

## Status

Next: stage the already-pinned observer worker on the intended test host, then run a pinned live SC2 integration proof of the production participant relay and three-client topology. Follow with PortSet validation, controlled observer-perspective tests, and a complete terminal-result/replay capture. The standalone, explicitly opt-in SC2 protocol probe described in [SC2_RUNTIME_PROTOCOL.md](docs/SC2_RUNTIME_PROTOCOL.md) remains a complementary diagnostic harness. The default bootstrap mode preflights trusted inputs, launches three isolated SC2 processes, pings each protobuf API endpoint, records build metadata, and performs bounded cleanup. The additional `--setup-sequence` mode attempts Participant A CreateGame and JoinGame, Participant B JoinGame, and independent observer JoinGame using explicit inputs and durable protobuf evidence. After setup it captures GameInfo and fog-respecting raw Observation snapshots from all three channels. The schema-backed CreateGame builder and opt-in `--race-match` protocol path now support one Participant plus a native Computer opponent with explicit race/difficulty. The probe client stands in for the player; it does not launch SingularityBot, so this is not yet a played bot match. See the [first three-race ladder plan](docs/FIRST_RACE_LADDER.md). The production supervisor now routes each participant through a host-owned WebSocket relay and attributes player identity from the SC2 server's JoinGame response; a synthetic fixture deliberately spoofs runner stdout to verify that it is ignored. This is contract-level evidence only: the live SC2 handshake, controlled visibility, authoritative terminal results, replay validation, and the three-match runner remain open gates. A submission queue and cup progression remain later ServerApp competition-policy work; they are not prerequisites for proving the local match protocol.

---

<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop" width="360" /></p>
