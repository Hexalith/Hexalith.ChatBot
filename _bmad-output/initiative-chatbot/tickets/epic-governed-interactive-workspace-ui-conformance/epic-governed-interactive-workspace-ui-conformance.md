---
type: "epic"
title: "Governed Interactive Workspace & UI Conformance"
parent: "initiative-chatbot"
covers: ["R29", "R30", "R31", "R32", "R33", "R34"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "medium"
status: "in-progress"
---

# Governed Interactive Workspace & UI Conformance

## Description

Users can converse and interrupt AI work through live, accessible, responsive, localized, Fluent/FrontComposer-composed routes while all governed Project surfaces preserve authority, state, evidence, and safe actions.

## Outcome

Users can converse and interrupt AI work through live, accessible, responsive, localized, Fluent/FrontComposer-composed routes while all governed Project surfaces preserve authority, state, evidence, and safe actions.

## Requirements

- R1 (parent R29): **Governed chat submission (M1):** Authorized users can submit a Project-scoped message through the FrontComposer `S1a` composer; every submission enters CommandGateway with actor, tenant, Project, conversation, stable `operation_id`, expected revision, and source attribution.
- R2 (parent R30): **Admission outcome (M1):** The composer shows `accepted`, `needs-review`, `approval-required`, `denied`, `unsupported`, or typed failure before implying that AI work has started.
- R3 (parent R31): **Safe response streaming (M1):** Eligible read-only/no-external-effect responses may stream with model/version, evidence provenance, and completion state; partial output is visually marked and never treated as a committed Project message.
- R4 (parent R32): **Stop and cancel (M1):** Users can stop a `Streaming` generation through `StopGovernedChatResponse`, cancel an `Admitted` pre-stream request through `CancelGovernedChatRequest`, or cancel an `AwaitingApproval` proposal through `CancelAIAction`. Each command uses expected revision; the UI distinguishes all three outcomes and records the winning transition.
- R5 (parent R33): **Risky-request conversion (M1):** Every request that modifies state, exposes files, sends externally, creates/assigns tasks, invokes tools, or acts on behalf becomes a mandatory-approval proposal and cannot stream or execute the boundary-crossing result first.
- R6 (parent R34): **Retry, failure, and audit (M1):** Each logical submission has a stable `chat_request_id`; each immutable generation attempt has its own `attempt_operation_id`, expected conversation revision, and predecessor link. Reusing an attempt ID returns that attempt's prior outcome or a typed conflict. Retrying a `stopped` or `failed` attempt creates exactly one new linked attempt; it never commits or resumes partial output from its predecessor. In a stop/completion race, the first expected-revision commit wins: completion commits one result, while a winning stop discards uncommitted partial output. Failures expose safe next actions and every attempt is attributed in the canonical audit chain.

## Constraints

Consolidate the former overlapping UI remediation chain into surface-owned outcomes: shell/foundation, Project conversation/composer/streaming, association review, AI/outbound review, tenant/review administration, dashboards, compliance investigation, and live cross-surface confirmation. Earlier epics retain their functional surfaces; this epic adds governed chat and closes the unified visual/accessibility contract without becoming their deferred implementation dependency.

## Done when

- The real Project workspace proves scoped admission, streaming, stop and cancellation, and safe provenance-bearing outcomes.
- Live governed routes retain their authority and accessibility contracts, and both Fluent and composition guard inventories are empty.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
