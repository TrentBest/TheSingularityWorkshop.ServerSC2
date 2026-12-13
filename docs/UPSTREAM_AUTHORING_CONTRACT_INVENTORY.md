# Upstream SingularityBot authoring contract inventory

**Inspected branch:** `development`  
**Inspected head:** [`08beff9f88752774239321d5a660f06511678c29`](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/commit/08beff9f88752774239321d5a660f06511678c29)  
**Inspection date:** 2026-12-13  
**Purpose:** record the exact upstream contract surface ServerSC2 can consume without duplicating bot-domain semantics.

This is a source inventory, not a claim that the complete authoring GUI or hosted match workflow is ready. The inspection was performed against the current upstream `development` head, not a remembered snapshot.

## Refresh against the current upstream development head

The current upstream head is 144 commits beyond the previous inspected revision `003b4b7f6454e4b0988c3eb47da4f5ae10ff4efb`. A commit/tree comparison confirms that the authoring-core files used by this inventory (`BotDefinition.cs`, `BotDefinitionCatalog.cs`, `CommandLayerComposition.cs`, `CommandLayerSettingSchema.cs`, and `singularitybot-definition-v1.schema.json`) have not changed in that interval. The current tree still has no dedicated `MatchDefinition` type/schema or unified remote authoring-catalogue contract, so the blockers below remain applicable.

The upstream repository has added `docs/experience/` and a StoryBuilder experience brief for the **SingularityBot Operations Cockpit**. Its destination record classifies the battlefield projection and handoff as illustrative, labels the destination `candidate-not-deployed`, and explicitly says no live match endpoint is configured. This is a separate visitor/inspection experience, not evidence that the missing MatchDefinition, catalogue-discovery, proposal-validation, persistence, or ServerSC2 launch API contracts have been delivered. The newer production-action coordinator and local-match launcher work also do not change the authoring-envelope ownership boundary.

## Confirmed upstream foundations

| Contract | Current source | What ServerSC2 can rely on |
|---|---|---|
| Bot definition | `src/SingularityBot/Behavior/BotDefinition.cs` | Typed v1 definition with strict JSON parsing (unknown members rejected) and deterministic semantic validation. Current fields include identity, race selection, mode, strategy profile, runtime manifest, opening, workers, goals, transitions, and AI policy. |
| Compiled definition catalogue | `src/SingularityBot/Behavior/BotDefinitionCatalog.cs` | Trusted compiled definition templates and race-mode rebinding; no client-selected executable loading. |
| Mode catalogue | `src/SingularityBot/Behavior/BotModeCatalog.cs` | Explicit race-bound mode descriptors, with separate action-capability and status metadata. Marine is the established Terran mode; Zealot and Zergling are bounded experimental openers; Marauder, Stalker, and Queen are registered but not action-capable. |
| Race-module catalogue | `src/SingularityBot/Behavior/RaceModuleCatalog.cs` | Trusted Terran, Protoss, and Zerg module descriptors. Protoss and Zerg are experimental opener modules and are not marked eligible for Random/Custom race selection. |
| Command composition | `src/SingularityBot/Behavior/CommandLayerComposition.cs` | Standalone v1 ordered declarative layers, stable slots, maximum five enabled layers, and adjacent emits/accepts checks. It is not currently a round-trippable property of `BotDefinition`. |
| Command implementation registry | `src/SingularityBot/Behavior/CommandLayerRegistry.cs` | Trusted compiled implementation descriptors, race/capability resolution, and immutable descriptor/settings snapshots at registration. This is an in-process registry, not a published remote catalogue snapshot. |
| Setting metadata | `src/SingularityBot/Behavior/CommandLayerSettingSchema.cs` | Typed Boolean, Integer, Number, String, Enumeration, StringList, and Object descriptors; bounded nested schemas; JSON-literal defaults/conditions; lifecycle mutability; validation; and immutable snapshots. |
| Definition JSON schema | `schemas/singularitybot-definition-v1.schema.json` | Strict JSON Schema draft 2020-12 document, but materially out of sync with the current typed v1 model (details below). |
| Existing editor | `src/SingularityBot.Studio` | Native WPF authoring client with guided production-plan and strategic-goal workflows. It is not the browser Experience and does not yet render the complete command-layer catalogue dynamically. |
| Local Studio bridge | `src/SingularityBot.StudioBridge/BotStudioBridge.cs` | Opt-in, loopback-only, read-only snapshot/event surface for local Studio clients. It is not a remote ServerSC2 proposal API or launch authority. |

The inspected upstream project targets .NET 10. Key source references: [BotDefinition](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/development/src/SingularityBot/Behavior/BotDefinition.cs), [CommandLayerComposition](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/development/src/SingularityBot/Behavior/CommandLayerComposition.cs), [CommandLayerSettingSchema](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/development/src/SingularityBot/Behavior/CommandLayerSettingSchema.cs), and [setting-schema status](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/blob/development/docs/command-layer-setting-schemas.md).

## Integration blockers confirmed by the current source

1. **No authorable MatchDefinition contract found.** The current tree contains a match-snapshot schema, but no canonical authorable `MatchDefinition` type or schema. ServerSC2's MatchDefinition document slot remains a forward-compatible transport envelope only. Do not invent a local shape and label it upstream-compatible.
2. **Command composition is not embedded in BotDefinition.** `CommandLayerComposition` exists and validates independently, but `BotDefinition` has no composition property. A serialized BotDefinition therefore cannot yet carry the complete composed command-layer artifact.
3. **The v1 JSON Schema rejects the current typed model.** The typed `BotDefinition` includes `raceSelection`, while the JSON Schema omits that property and sets `additionalProperties: false`; a current serialized definition containing the property is rejected by that schema. The schema also constrains `race` to the constant `Terran`, while typed validation accepts Terran, Protoss, and Zerg. The schema must be reconciled with the typed parser/validator before ServerSC2 treats it as a remote contract.
4. **Race/mode availability has multiple gates.** `BotModeCatalog` marks the bounded Protoss Zealot and Zerg Zergling openers as able to issue gameplay actions, but `RaceModuleCatalog` classifies those modules as experimental and leaves them ineligible for Random/Custom race selection. The current `BotDefinitionValidator` resolves a mode through `BotModeCatalog`; it does not itself consult the race-module eligibility list. Do not infer full race support, random/custom eligibility, or sustained strategy capability from a single mode's action-capability flag.
5. **Catalogue publication is incomplete.** Definition, mode, race-module, and command-layer registries exist as trusted in-process structures. The inspected source does not expose one immutable, versioned, digest-bound remote authoring catalogue combining implementation descriptors, presentation profiles, race/mode availability, and runtime compatibility.
6. **Setting schema population/rendering is incomplete.** The descriptor and validation contract is substantial, but upstream documentation explicitly says existing command-layer registrations do not yet publish complete per-implementation settings. Studio also does not yet render the full catalogue from these descriptors. Do not infer complete control coverage from the descriptor type alone.
7. **Presentation profile discovery is not established.** A `PresentationProfileId` exists on command-layer selection, but a complete trusted presentation-profile catalogue and compatibility-resolution contract were not established by this inspection.
8. **Match authoring remains separate from bot authoring.** No canonical MatchDefinition contract was found to describe map, mode, slots, teams, race assignments, and rules independently of BotDefinition. Do not fold match data into a ServerSC2-owned shadow bot schema.

## Safe ServerSC2 implementation boundary

ServerSC2 may implement its own authenticated proposal/session API, immutable persistence, host-owned build resolution, request-size limits, audit records, and launch orchestration. These are host responsibilities.

For bot-domain interpretation, ServerSC2 must consume upstream versioned contracts and authoritative validators. It may preserve opaque document bytes and pin contract/catalogue/runtime identities, but must not:
- create a competing BotDefinition, MatchDefinition, composition, or settings model;
- publish a local shadow catalogue or setting list;
- treat browser validation as authoritative;
- accept arbitrary implementation IDs as executable code;
- treat a registered experimental opener as proof of complete race support;
- treat a caller-supplied catalogue or runtime pin as trusted without resolving it against host-owned state; or
- launch from a stale or caller-supplied validation result.

The current `Sc2BotAuthoringProposal` is correctly limited to an opaque transport envelope. Its MatchDefinition pin is a forward-compatible transport slot, not evidence that an upstream MatchDefinition contract exists. The envelope does not provide an API, authentication, persistence, upstream validation, catalogue discovery, or launch authorization; see [the ServerSC2 proposal contract](AUTHORING_PROPOSAL_CONTRACT.md).

## Required upstream handoff before the hosted GUI can claim complete authoring

The owning SingularityBot workstream should publish one coherent, versioned remote authoring contract containing:
- canonical BotDefinition and MatchDefinition schemas/types that agree with strict typed parsing and semantic validation;
- command composition embedded in or explicitly linked from BotDefinition, with stable round-trip semantics;
- one immutable catalogue snapshot with digest/version, runtime compatibility, and explicit playable/experimental/diagnostic availability;
- registered implementation descriptors, presentation descriptors, and complete per-setting schemas;
- authoritative parse/semantic validation APIs and structured, path-qualified diagnostics;
- exact build identity and compatibility metadata suitable for immutable proposal admission.

Until that handoff exists, ServerSC2 should continue with independently testable host infrastructure and keep the full authoring-GUI integration gate closed. The opaque proposal transport is a safe foundation, not a substitute for the missing upstream domain contracts.
