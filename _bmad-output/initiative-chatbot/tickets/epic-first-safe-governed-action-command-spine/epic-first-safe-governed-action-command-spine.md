---
type: "epic"
title: "First Safe Governed Action & Command Spine"
parent: "initiative-chatbot"
covers: ["R65", "R66", "R68", "R70", "R72", "R79", "R95", "R98", "R99", "R100", "R109", "R112", "R113"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "high"
status: "in-progress"
---

# First Safe Governed Action & Command Spine

## Description

A user can complete one tenant-bound, policy-aware, fail-closed, idempotent, and atomically audited action through a runnable foundation that safely enables every later workflow.

## Outcome

A user can complete one tenant-bound, policy-aware, fail-closed, idempotent, and atomically audited action through a runnable foundation that safely enables every later workflow.

## Requirements

- R1 (parent R65): The system must atomically produce a canonical audit envelope for every durable mutation across association, participant, file, conversation, task-intent, approval, command, AI, retry, duplicate, policy, administration, notification, and outbound workflows. It must also record security-sensitive non-mutating attempts such as denials, restricted reads, and service-client failures in a separate auditable-attempt path.
- R2 (parent R66): **Cross-tenant isolation at store introduction (M0+).** Every derived store that holds tenant material must enforce tenant isolation by construction and pass a negative native-store/API test in the first increment that introduces it. No store may enter multi-tenant use or surface through CLI/MCP/service clients before that proof passes. M2 adds the vector/embedding/prompt-cache proofs and recurring production probes.
- R3 (parent R68): The system can hide unauthorized project names, candidate evidence, file metadata, audit details, CLI output, MCP payloads, and error details.
- R4 (parent R70): The system can propagate correlation context across mailbox intake, project association, file handling, approval, AI mediation, command execution, audit, UI, CLI, and MCP.
- R5 (parent R72): The system can maintain versioned policy snapshots used for association, authorization, approval, AI action classification, and command execution decisions.
- R6 (parent R79): The system can fail closed when project association, participant identity, tenant scope, authorization, audit writing, or required dependencies cannot be resolved.
- R7 (parent R95): The system can explain refusal, blocked action, degraded mailbox, failed attachment, failed command, and authorization-denied states in user-safe language without exposing restricted evidence.
- R8 (parent R98): UI, CLI, and MCP users can retrieve long-running operation status including operation identity, current state, retry count, partial outputs, safe next actions, terminal reason, and correlation context.
- R9 (parent R99): Authorized UI users can perform the core governed email-to-project workflow operations.
- R10 (parent R100): **Shared command pipeline (architectural invariant).** Every state mutation from UI, CLI, MCP, service client, AI actor, worker, or mailbox event passes through one command spine. Universal admission applies authentication, tenant binding, authorization, stable operation identity, expected revision or an A13-approved owner concurrency guard, and canonical audit-envelope construction. The central pipeline selects a closed operation/effect-class profile: AI risk and approval validation apply only to declared AI-mediated effects, while authenticity, separation-of-duty, data-rights/hold, projection, and notification guards apply to their declared classes. Adapters and handlers cannot select, replicate, or bypass stages. The domain event, idempotency state, applicable policy/approval references, and canonical audit envelope commit atomically in EventStore or a transactional outbox; otherwise nothing commits. Detailed profiles are in `addendum.md` §Shared Command Pipeline.
- R11 (parent R109): The system can expose stable `operation_id` values for durable mutations, one authoritative `decision_slot_id` per human-decision subject, expected revisions for concurrency, and stable resource IDs for mailbox events, messages, attachments, approvals, retries, outbound communication, and audit records.
- R12 (parent R112): Authorized product or QA users can maintain internal evaluation datasets derived from consented, redacted, or synthetic project examples with expected outcomes, redaction expectations, and regression result history.
- R13 (parent R113): The system can provide tenant-scoped test fixtures or sandbox data for validating mailbox intake, association, authorization, attachment handling, approval, AI mediation, command execution, and audit behavior.

## Constraints

Begin with the architecture-mandated canonical sibling-module scaffold and runnable local topology. Establish the OpenAPI contract spine, typed Client, one gateway-selected profile-specific CommandGateway spine, canonical audit/idempotency boundary, safe message catalog, tenant isolation, operation status, and initial qualification fixtures. Technical Enabler TE-1 remains outside the product-epic count.

## Done when

- Live topology admits one tenant-bound governed action through the canonical command and audit spine.
- Replay and concurrent retry prove stable identities, exact outcomes, one effect and fail-closed persistence.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
