---
id: 2
type: story
title: "Decompose high-churn Epic 2 server and UI monoliths before Epic 3"
context:
  - _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction-retrospective.md
  - AGENTS.md
  - TESTING.md
after: []
refined: false
hitl: false
risk: medium
---

# Decompose high-churn Epic 2 server and UI monoliths before Epic 3

## Description

Epic 2 concentrated review churn and merge friction into seven oversized server and UI files ranging from 1,075 to 5,779 lines of code. Because Epic 3 will extend several of the same orchestration, audit, conversation-view, and UI seams, decomposing these files along existing cohesive domain responsibilities now will cut review context cost, isolate regressions, and keep one C# type per file without altering runtime behavior or public contracts.

## Requirements

- **REQ-01 — Cohesive server seam decomposition:** WHEN the high-churn server orchestration, audit construction, authorization, command dispatch, coarse idempotency, and conversation-view types are refactored, the server codebase shall split each monolith into cohesive, focused partial or collaborator files that respect the one-type-per-file rule and the locked 9-project `src/` layout.
- **REQ-02 — Cohesive UI component decomposition:** WHEN the oversized association review page is refactored, the UI codebase shall extract focused child components or code-behind collaborators while preserving FrontComposer layout composition, Fluent UI v5 conformance, and empty allowlists.
- **REQ-03 — Behavior and contract invariance:** WHEN existing contract, server, conformance, architecture, UI, and browser end-to-end tests execute after decomposition, every suite shall pass with zero warnings, zero skips, and zero unintended OpenAPI, event-schema, or behavioral changes.
- **REQ-04 — Fail-closed boundary preservation:** IF any extracted collaborator participates in command admission, authorization, redaction, or audit construction, THEN the server shall retain identical fail-closed refusal codes, metadata-only stripping, and single-CommandGateway architecture guards.

## Invariants & Boundaries

- Must not change: public OpenAPI wire contracts (`hexalith.chatbot.v1.yaml`), persisted event/read-model record schemas, A6/A13 fail-closed refusals, or the locked 9-project `src/` architecture.
- Scope boundary: prioritize the seams Epic 3 will touch first (operation aggregate, audit envelope factory, command dispatcher, and conversation item view) if splitting delivery into smaller PRs.

## Verification

| Case / ID | Input / Condition | Expected Observable Output | Check Method |
| --- | --- | --- | --- |
| REQ-01, REQ-04 | Release package-mode build and `Architecture.Tests` | 0 warnings, 0 errors; one-type-per-file, layer-boundary, and single-gateway guards pass | `dotnet build` Release + `Hexalith.ChatBot.Architecture.Tests` |
| REQ-02, REQ-03 | `UI.Tests` and `UI.E2E.Tests` (real Kestrel + Chromium) | All UI conformance, allowlist, and live S2 association-review browser tests pass with 0 skips | `Hexalith.ChatBot.UI.Tests` + `Hexalith.ChatBot.UI.E2E.Tests` |
| REQ-03, REQ-04 | Full ordinary Release test loop (`TESTING.md`) | All 11 ordinary test projects pass with 0 failed and 0 skipped | 11-project CI Release test loop |

Verify: Run a Release package-mode build and the 11-project ordinary test loop plus `AssociationReviewSurfaceAcceptanceE2ETests`, confirming 0 warnings, 0 failed, 0 skipped, and visibly reduced per-file LOC across the targeted seams.

## References

- retrospective — `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction-retrospective.md`, section Optional Code Follow-Ups
- architecture-rules — `AGENTS.md`, section Policy and Where things are
- testing — `TESTING.md`, Release package-mode test loop

## Notes

- User-requested target files from the Epic 2 retrospective (LOC at `1edeac8d`):
  - `src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs` (5,779 LOC — Epic 3 touchpoint)
  - `src/Hexalith.ChatBot.Server/Audit/AuditEnvelopeFactory.cs` (4,140 LOC — Epic 3 touchpoint)
  - `src/Hexalith.ChatBot.Server/Gateway/Stages/ParticipantAuthorizationStage.cs` (2,735 LOC)
  - `src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs` (2,127 LOC — Epic 3 touchpoint)
  - `src/Hexalith.ChatBot.Server/Gateway/Idempotency/DaprCoarseIdempotencyStore.cs` (1,673 LOC)
  - `src/Hexalith.ChatBot.Server/Projections/ProjectConversationItemView.cs` (1,644 LOC — Epic 3 touchpoint)
  - `src/Hexalith.ChatBot.UI/Components/Pages/AssociationReview.razor` (1,075 LOC)
- Assumption: Can be executed as one scoped pass focused on the four Epic 3 touchpoints first or split into Server vs. UI PRs during refinement.
