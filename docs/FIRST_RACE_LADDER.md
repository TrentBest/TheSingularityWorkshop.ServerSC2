# First Race Ladder — Local 1v1

## Goal

Prove the smallest useful end-to-end competition: one pinned SingularityBot build plays three independent 1v1 matches, facing one built-in StarCraft II Computer opponent as each race:

1. Terran
2. Protoss
3. Zerg

This is a local development ladder, not public matchmaking, a rated ladder, or a tournament service.

## Match profile

- Entrant: one immutable SingularityBot build reference (version plus SHA-256).
- Opponent: one native SC2 Computer player, with race fixed per match.
- Format: 1v1; one bot-controlled participant and one SC2 Computer participant.
- Schedule: three matches, one per opponent race, run sequentially.
- Bot race: Terran for the first pass, matching SingularityBot's current product objective; do not assume Random or multi-race support.
- Map and Computer difficulty: trusted host configuration, identical across all three matches.
- Game version, data build, map identity/hash, bot build hash, opponent race, and difficulty: recorded in each match manifest.
- No client-supplied executable paths, map paths, process arguments, or port assignments.

Each match is a fresh game. The ladder advances only after the previous match has a host-validated terminal result and replay evidence. A failed launch, timeout, missing result, or invalid replay is recorded as infrastructure failure—not a bot loss.

## SingularityBot runner contract

The current SingularityBot development runner is a Terran player. Its headless runner accepts the existing ladder connection arguments:

- `--GamePort <player-sc2-listener-port>`
- `--StartPort <explicit-shared-port-base>`
- `--OpponentId <computer-player-id>`

ServerSC2 must create the match on the observer process, discover the native Computer's player ID from SC2 GameInfo, then launch the pinned runner build with those arguments. The runner's existing adapter computes its multiplayer port fields from StartPort; ServerSC2 must supply a compatible, non-overlapping trusted port allocation rather than rewriting that adapter. Runner stdout markers may help diagnose launch/join, but they are not authoritative match results.

The first local integration should use the current Terran bot build against native Computer opponents of Terran, Protoss, and Zerg. This is a three-game race-coverage smoke ladder, not a claim that the bot supports playing as all three races.

## Required topology

The intended host topology remains one neutral SC2 observer/simulation-host process plus one isolated player SC2 process and one SingularityBot runner. The observer creates the game with exactly one Participant and one Computer PlayerSetup; the observer joins with an explicitly configured observed-player perspective; the SingularityBot runner joins the player process. The Computer race changes between the three matches.

The observer must not be replaced by the bot process, and the bot must not receive observer/global vision. The current C# candidate now supervises two participant clients/runners plus a third observer client and separate host-pinned observer worker, but it is synthetic-process tested only. Its observer target is currently Participant A's server-observed player ID; neutral/full-vision perspective and information isolation remain live proof gates.

## Acceptance gates

### A. Bot readiness

- SingularityBot has a reproducible build and a runnable headless runner.
- Its selected race, command-line contract, and SC2 API compatibility are explicit.
- It can complete a controlled local 1v1 against a Computer opponent without host-side strategy or adapter changes.

### B. SC2 protocol

- A pinned local SC2 build accepts observer-hosted CreateGame with one Participant and one Computer.
- The observer and player connections join successfully.
- The bot's assigned player ID and the Computer's player ID are unambiguous.
- GameInfo and fog-respecting observations are captured for observer and player.
- A controlled visibility scenario proves the player does not receive observer-only information.

### C. Match lifecycle and evidence

- The host observes authoritative SC2 terminal results; runner stdout markers are diagnostic only.
- The observer saves the replay.
- ReplayInfo independently validates map, game build, and player results against the match assignment.
- The host persists a terminal match record with the immutable bot build, opponent race, result, replay hash, and evidence references.
- Process and port cleanup is bounded and verified.

### D. Three-match ladder

- The same bot build, map, bot race, Computer difficulty, and game build are used for all three matches.
- Only the Computer opponent race changes: Terran, Protoss, Zerg.
- All three match records are independently valid before the ladder is marked complete.
- Summaries report wins/losses/draws and infrastructure failures separately; no rating is calculated from this three-game smoke ladder.

## Current readiness

**Not live-runnable yet.** The production supervisor now contains a synthetic-process-tested observer-assisted 1v1 candidate: two participant SC2 clients and runners, a third observer SC2 client, a separate host-pinned observer worker, and host-owned JoinGame relays that bind server-issued player IDs to immutable assignments. Participant B starts only after Participant A's acknowledged identity is known. The worker waits for terminal state, captures results, saves replay bytes, requests ReplayInfo, and submits assignment-bound evidence for independent validation before Completed.

The live Windows SC2 handshake, exact PortSet semantics, observer target/perspective and information isolation, real terminal result/replay capture, and process-tree cleanup remain unproven. The opt-in probe's schema-backed `--race-match` path exercises one Participant plus an explicitly raced/difficulty-configured Computer opponent using two SC2 processes; its bounded `--progression-steps` diagnostic records progression samples, but it does not launch SingularityBot or issue bot strategy actions. The three-match scheduler and complete race-ladder competition policy remain outstanding.

The SingularityBot development branch is actively implementing a Terran economy/production player and has regression coverage plus a headless runner entry point. Its roadmap still distinguishes automated tests from match-verified behavior: the full opening, movement, tactical safety, and intended outcome need a real SC2 match/replay. That is a separate readiness gate; this ServerSC2 repository must not change its strategy or bot-side protocol adapter.

## Implementation order

1. Prove a single local SC2 game with one Participant and one Computer for each opponent race using a dedicated opt-in harness.
2. Prove the selected SingularityBot build can join and play that game.
3. Capture controlled observer/player visibility evidence.
4. Add observer-authoritative terminal result and replay validation.
5. Implement the sequential three-match runner and durable ladder summary.
6. Only then call the local race ladder runnable.

No production topology replacement, merge, release, publication, deployment, or branch deletion is authorized by this plan.
