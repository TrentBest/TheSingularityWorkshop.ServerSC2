# First Pinned SC2 Live-Match Runbook

**Status:** operator procedure prepared; no live SC2 run has been performed. This document is a checklist, not evidence of a passing match.

## Purpose

Get the first reproducible, pinned-install integration evidence without confusing three different things:

1. SC2 process bootstrap / protocol diagnostics.
2. A live SC2 protocol probe against a Computer opponent.
3. A production ServerSC2 match that launches the actual SingularityBot participant runners and the independent observer worker.

Only item 3 proves a SingularityBot match. A passing item 1 or 2 must never be reported as a bot match.

## Authorization and safety gates

- Work from the repository's `development` branch. The intended branch set remains exactly `development` and `master`.
- Do not merge, release, publish, deploy, delete branches, or change credentials as part of this run.
- The verified observer worker package is **not registered** in a production package store. Registration and trusted host SHA-256 configuration require explicit operator approval.
- Do not bypass package verification, use an unpinned executable, or place the observer executable inside a participant package.
- Do not change the observer perspective, port payload, or process order merely to make a run proceed. Capture the failure and raw evidence first.

## Host prerequisites

Prepare a dedicated Windows host with:

- The exact pinned StarCraft II installation used by the test, with its executable path and reported build/version recorded.
- The exact trusted local map file, with path, file size, and SHA-256 recorded.
- The ServerSC2 checkout at the tested commit and a clean working tree.
- The .NET runtime/SDK required by the checked-out ServerSC2 build.
- A private local test directory with enough free space for process logs, raw protocol evidence, and replay files.
- Permission to launch and terminate child process trees.
- A quiet test window: no other SC2 sessions using the selected listener or game-port ranges.

Do not send credentials, account tokens, or private installation details to GitHub issues.

## Phase A — establish the pinned environment

Record the following in a local run record before launch:

| Field | Required evidence |
|---|---|
| ServerSC2 commit | Full Git SHA |
| SingularityBot participant package | Artifact ID, source commit, executable SHA-256 |
| Observer worker package | Artifact ID, source commit, executable SHA-256; registration approval/status |
| SC2 executable | Full path, file version, SHA-256 |
| SC2 runtime build | Exact build/data version reported by the running process |
| Map | Trusted map identity, path, SHA-256 |
| Host | Windows version and architecture |
| Port allocation | Every listener port and every JoinGame PortSet value, with the owning process/session |
| Start time | UTC timestamp |

The currently verified observer-worker candidate is:

- Build workflow: [SingularityBot workflow #47459339567](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47459339567)
- Artifact: [15906012966](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47459339567/artifacts/15906012966)
- Source commit: `6166ec578aff44f96cc66d8f88b2427cbc3bcd3f`
- Executable SHA-256: `c1adce417a59196f336e5d3aec6a4978f751a6e8ff2e9bd0de45cc24e4574232`
- Archive SHA-256: `5d67d06a47db85d95f3e85cca4e2bb1260b6ce3e9309a9524eaa40153324dd38`

This artifact has been verified, but it is not registered on the host. Do not treat this runbook as authorization to register it.

## Phase B — optional diagnostic-only probe

The standalone probe under `tools/sc2-probe/` can establish whether the pinned SC2 processes start and whether selected protocol requests are accepted.

- Bootstrap-only proves process startup, API ping, build metadata capture, and bounded cleanup.
- Setup-sequence attempts the configured CreateGame / participant JoinGame / observer JoinGame sequence and captures protocol evidence.
- Race-match mode drives a protocol probe client against a native Computer opponent.

**The race-match probe does not launch SingularityBot.** Its successful completion is not a bot-vs-computer match and does not prove the production ServerSC2 supervisor.

Retain the complete probe manifest, stdout/stderr, raw protocol captures, SC2 logs, and process exit/cleanup records. Record the explicit `execution_scope` from the manifest in any report. Do not relabel probe status as a completed bot match.

## Phase C — production 1v1 bot match

This phase is blocked until the observer worker package has been explicitly approved for registration and its trusted executable hash has been configured on the intended host.

The first production run must use the actual ServerSC2 production supervisor and:

1. Resolve and hash-verify both immutable participant runner packages and the separately pinned observer executable before starting child processes.
2. Launch the two participant SC2 processes and the independent observer SC2 process with distinct, host-allocated listener ports.
3. Launch Participant A's runner through its host-owned relay. The relay sends the host-generated CreateGame request and validates the response before forwarding the runner's JoinGame request on that same connection.
4. Bind Participant A's player ID only from the server's JoinGame acknowledgement observed by the host relay.
5. Start Participant B only after Participant A's server-acknowledged identity is captured. Bind Participant B's identity from its own server acknowledgement.
6. Start the observer worker only after both participant joins are acknowledged.
7. Record the observer JoinGame request and complete response, including the exact `observed_player_id` value. The current candidate uses Participant A's ID; the protocol contract also documents ID 0 as “Everyone”. Test the explicitly selected values against the pinned build in a controlled run. Do not claim neutral/full-match visibility from the comment alone.
8. Verify the observer reaches `Status.InGame` and captures the expected participant roster. Separately verify that neither participant receives observer-only/global information.
9. Run a deterministic, bounded match to terminal state. Require `Status.Ended`, exactly one non-Undecided result for each acknowledged participant ID, and no contradictory or missing result.
10. Save replay bytes from the observer session. Require non-empty bytes, persist them under the host evidence root, calculate SHA-256, reopen and re-hash, then request ReplayInfo from those bytes.
11. Compare replay map identity, game/build metadata, duration, player IDs, and results with the immutable assignment and terminal observation.
12. Shut down every runner, SC2 client, relay, and observer worker. Record each exit code, process-tree cleanup outcome, timeout, and retained evidence path.

The existing SingularityBot `RunLadder` attachment contract uses `GamePort` and `StartPort`; its current JoinGame layout is `shared_port = startPort + 1`, server PortSet `(startPort + 2, startPort + 3)`, and one client PortSet `(startPort + 4, startPort + 5)`. This is source-inspected runner behavior, **not proof** that the observer-plus-two-player topology or its PortSet payload is accepted by SC2. Record and validate the actual payloads; do not extrapolate extra PortSets from arithmetic alone.

For reservation arithmetic, `StartPort` is a base/anchor, not an occupied port. The current 1v1-plus-observer candidate reserves the seven-port span `StartPort + 1` through `StartPort + 7`, inclusive; its final legal base is therefore 65528. This is a host allocation invariant, **not** proof that SC2 accepts a particular observer/player PortSet payload. Process-plan and runtime validation must use the same inclusive occupied range, and every actual JoinGame payload must still be recorded from the live run.

## Acceptance gates

A production run is **PASS** only when all are true:

- Pinned executable, map, participant packages, and observer package identities are recorded and verified.
- All three SC2 processes connect to their intended listeners.
- Both actual SingularityBot runners attach and receive distinct server-acknowledged player IDs.
- The independent observer joins successfully with a recorded perspective.
- Observer roster and controlled visibility checks establish the intended information boundary.
- A real match reaches `Status.Ended`.
- Terminal results map exactly to the immutable participant assignments.
- Replay bytes are non-empty, persisted, re-hashed, and ReplayInfo agrees with terminal evidence.
- Every process tree is confirmed stopped and all required evidence is retained.

Any missing, ambiguous, contradictory, timed-out, or unverified gate is **NOT PASS**. Infrastructure failures are not bot losses. A failed run remains useful evidence if its inputs, raw protocol messages, logs, and cleanup outcomes are retained.

## First-run failure matrix

At minimum, preserve evidence for:

- Participant A CreateGame rejection.
- Participant A JoinGame rejection or missing player ID.
- Participant B JoinGame rejection or duplicate player ID.
- Observer JoinGame rejection for each tested perspective.
- Observer never reaching InGame.
- Participant visibility showing observer-only information.
- Observer disconnect before terminal state.
- Status Quit, missing observation, or timeout.
- Missing, duplicate, unknown, or Undecided terminal result.
- SaveReplay failure, empty replay, ReplayInfo failure, or metadata disagreement.
- Runner crash, SC2 process crash, cancellation, and process-tree cleanup failure.

Do not relax the completion gate to turn any of these into success.

## Evidence bundle

Retain one immutable bundle per run containing:

- This runbook revision and ServerSC2 commit.
- The complete host configuration with secrets redacted.
- Package manifests and executable digests.
- SC2 version/build and map identity/digest.
- Process plan, listener ports, and exact JoinGame PortSet payloads.
- JoinGame requests and responses, including observer perspective.
- Observer roster and controlled visibility evidence.
- Terminal observation and raw response-frame digest/bytes where available.
- Replay bytes, SHA-256, and ReplayInfo.
- Bounded stdout/stderr logs, process exit codes, and cleanup outcomes.
- A machine-readable verdict with each acceptance gate marked PASS/FAIL/NOT-RUN and a stable diagnostic.

## Reporting language

Use one of these exact distinctions:

- **Protocol probe passed:** SC2 accepted the tested protocol sequence; no SingularityBot match is implied.
- **Production match passed:** actual SingularityBot runners played a pinned SC2 match and all terminal, observer, replay, and cleanup gates passed.
- **Infrastructure / protocol failure:** one or more required gates failed or were not established; this is not a bot loss.
