# ServerSC2 — StoryBuilder / Pages Narrative Handoff

**Purpose:** Give StoryBuilder and the Pages implementation one accurate, reusable account of ServerSC2's domain, its demonstrated behavior, and its next proof milestone.

This is a build-record handoff, not fictional canon. StoryBuilder's distinction between verified implementation facts and narrative composition applies here: visual drama may frame the experience, but must not upgrade an unverified capability into a factual claim.

## Experience identity

**ServerSC2 is the StarCraft II simulation host.** It provisions and supervises isolated game sessions for independently developed bots. It owns SC2-specific process topology, trusted map/game configuration, port allocation, bot attachment, readiness, lifecycle, replay capture, and authoritative result evidence.

It is not:
- a bot strategy or build-order repository;
- a second tournament, matchmaking, ladder-rating, or bracket engine;
- a generic replacement for ServerApp;
- a SingularityBot-only competition platform.

ServerApp owns game-neutral competition/session coordination and immutable match assignments. Economy owns reusable competitor/team/competition vocabulary and its implemented single-elimination progression. ServerSC2 translates an admitted assignment into an SC2 session and returns validated game evidence.

## Current implementation truth

The initial production candidate supports exactly two participants. Its supervisor composes:
- two participant SC2 clients and two independently launched participant runners;
- a third SC2 client for the observer;
- a host-owned WebSocket relay on Participant A's connection, which sends CreateGame and captures server-issued JoinGame player IDs;
- a separately pinned observer worker that captures terminal results and replay evidence.

The relay, identity binding, observer evidence validation, and process orchestration have synthetic-process contract coverage. This does **not** establish that the topology works against a live SC2 installation.

Still unproven on the pinned Windows host:
- the real three-client SC2 handshake;
- exact server/client PortSet semantics;
- observer target/perspective and information isolation;
- terminal result capture and replay/ReplayInfo agreement;
- complete process-tree cleanup under live failure conditions.

The current observer candidate targets Participant A's host-observed player ID. The protocol comment for observed_player_id = 0 says “Everyone”; neither interpretation should be presented as proven neutral/full-match observation until the pinned-build test establishes it.

The observer worker artifact is verified but not registered. Registration and trusted host-hash configuration remain explicit operator actions. No live match has yet passed the runbook's acceptance gates.

## Repository-owned Pages implementation

The first repository-owned scene is now implemented in `site/index.html` as the **Simulation Control Deck**. It is a focused instrument with five stations—Topology, Lifecycle, Evidence, Workshop, and Archive—rather than a conventional long-form documentation page. The silent arrival sequence is skippable and replayable, respects reduced-motion preferences, and gives visitors immediate access to the instrument. Navigation returns to the StoryBuilder Workshop/Archive.

The scene presents the participant-hosted CreateGame/JoinGame relay and the separate observer client/worker; it does not claim that the live protocol has passed. It now depicts the two participant clients/runners, the host-owned CreateGame/JoinGame relay, and the distinct observer SC2 client plus pinned worker. It explicitly says the observer target is Participant A's server-observed player ID and does not claim neutral/full-vision observation. It also explains that port leases are process-local coordination, not OS socket reservations.

The Evidence station separates:
- source implementation and synthetic contract/build validation;
- the pinned live-SC2 handshake and PortSet acceptance gate;
- observer perspective, terminal/replay behavior, and live cleanup;
- observer package registration approval;
- Pages publication authorization.

The Evidence station retains [CI #571](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47693758876) as historical exact-source evidence for revision `cf1d9de06d551dd10b53baf2cf05bc597adeaca4`. [CI #576](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47705146683) passed the provenance-aware evidence checks; [CI #583](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/47705607963) validated the earlier topology/evidence refresh on `5a8adeb13a92c77970b9ed9d1e9c969f47960ae4`. The latest completed owner-side implementation/evidence checkpoint is [CI #671](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/49079678672), passed on development head `dab5e1543dc57488de26df62196dd42f4e82a1e4`. It includes the C# contract suite, SC2 probe preflight, TRX adapter, static site contract, observer-registration script tests, and both .NET builds. The the same exact head passed [Chromium browser preview #14](https://github.com/TrentBest/TheSingularityWorkshop.ServerSC2/actions/runs/49079678707), exercising all five stations, arrival/replay, keyboard navigation, reduced-motion entry, mobile layout, and JavaScript error checks while uploading review screenshots. The PortSet regression checks align the profile, process-plan, and production-runtime reservation boundaries: `StartPort` is the base/anchor and the current 1v1-plus-observer candidate allocates `StartPort + 1` through `StartPort + 7`, inclusive. This does not prove the pinned SC2 build accepts the complete PortSet payload. This is source, synthetic-contract, and bounded Chromium-preview validation—not live SC2 or public Pages acceptance. The evidence-pointer refresh itself is documentation-only and receives its own exact-head CI run. The Pages workflow remains manual-dispatch-only. **The scene is source-implemented, not publicly deployed or live-route verified.** Do not treat the GitHub Pages URL as published evidence until the authorized deployment and route check occur.

A dedicated `tools/ci/test_site_contract.py` check now guards the five stations, arrival accessibility controls, source/evidence wording, and manual-only Pages workflow. This is a static content/guardrail test, not a browser/device acceptance test.

## Shared Workshop arrival contract

Follow StoryBuilder issue [#21 — unified Workshop universe and Pages destinations](https://github.com/TrentBest/StoryBuilder/issues/21): this repository owns its scene and technical truth; StoryBuilder owns narrative continuity and the shared destination register. Target a purposeful 20–45 second opening (or a shorter domain-appropriate equivalent) with Skip, Replay, reduced-motion/instant-entry, keyboard/touch access, no autoplay audio, and immediate access to status and the real interaction. Use the shared Workshop/Archive return affordance and contextual onward passage; the 👐 JAZZ HANDS signature may serve as a visual return marker but never replace accessible text or obscure controls. This is a narrative/presentation relationship, not a new runtime dependency.

## Suggested opening sequence

1. **The arena is provisioned.** Reveal a clean, dark simulation-control environment; introduce ServerSC2 as the host, not the competitor.
2. **Authority is assigned.** Show ServerApp's immutable match assignment flowing into the SC2 adapter. Make the ownership boundary visible.
3. **Isolation is established.** Animate two separate participant channels and a distinct observer channel. Label the relay as host-owned; show server-acknowledged player identities rather than trusting runner text.
4. **Evidence is earned.** Show the observer waiting for terminal state, preserving replay bytes, checking ReplayInfo, and passing evidence through independent validation.
5. **The truth gate appears.** Distinguish synthetic contract verification from a pinned live SC2 run. The unresolved gates should be visible, not hidden behind a generic green “operational” badge.
6. **The next milestone is actionable.** Point to the [First Live Match Runbook](FIRST_LIVE_MATCH_RUNBOOK.md) and explain that the first production proof requires the intended Windows SC2 host and explicit observer-package registration approval.

## Visual language and interaction ideas

- A simulation cockpit / match-control room rather than a scrolling README.
- A topology diagram that can expand from the 1v1 candidate: Participant A, Participant B, and Observer as distinct process lanes.
- Animated protocol traces for CreateGame, JoinGame acknowledgements, observer readiness, terminal observation, replay capture, and evidence validation.
- A trust-boundary treatment that visually separates untrusted runner diagnostics from host-observed protocol identity and independently validated replay evidence.
- Status cards for **Synthetic contracts**, **Live SC2 handshake**, **PortSet**, **Observer isolation**, **Terminal/replay**, and **Cleanup**. Each card should expose what evidence would change its status.
- A restrained “proof ledger” showing commit, CI run, test scope, and the difference between automated contract evidence and a live host run.
- Responsive, no-scroll-first composition; reveal detail through panels, map-like topology, and deliberate transitions rather than a conventional documentation page.

## Copy rules

Use:
- “observer-hosted candidate” or “synthetically verified process topology” until live proof passes;
- “protocol probe” for diagnostic SC2 sessions that do not launch the actual SingularityBot runners;
- “production match passed” only after every acceptance gate in the runbook passes;
- “infrastructure/protocol failure” rather than recording a host failure as a bot loss.

Do not use:
- “live match proven”, “neutral observer proven”, “ladder operational”, or “format-general” before their respective gates close;
- generic green success indicators that merge CI contracts and live-host evidence;
- fabricated match footage, player results, replay artifacts, or performance numbers.

## Source of truth

- [ServerSC2 README](../README.md)
- [Architecture](ARCHITECTURE.md)
- [Observer-host design](OBSERVER_HOST_DESIGN.md)
- [SC2 runtime protocol notes](SC2_RUNTIME_PROTOCOL.md)
- [First pinned live-match runbook](FIRST_LIVE_MATCH_RUNBOOK.md)
- [Pause point](PAUSE_POINT.md)
- [StoryBuilder](https://github.com/TrentBest/StoryBuilder)

StoryBuilder was notified through the [December 12 issue #21 coordination comment](https://github.com/TrentBest/StoryBuilder/issues/21#issuecomment-7667760549) of the current ServerSC2 evidence checkpoint is linked from StoryBuilder issue #21 comment [7667760549](https://github.com/TrentBest/StoryBuilder/issues/21#issuecomment-7667760549). StoryBuilder owns its destination roster update; readiness must remain Partial because live SC2 protocol/perspective/replay/cleanup, broader browser/device and public-route acceptance, observer package registration approval, and Pages publication remain open. The bounded Chromium browser preview has passed; it is not a substitute for live SC2 or public-route evidence.

Update this handoff whenever implementation or proof status changes. The README and architecture document remain the implementation-facing sources; this brief translates their verified facts into a presentation plan.
