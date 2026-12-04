---
type: "epic"
title: "Command Allowlist & Lifecycle Governance"
parent: "initiative-chatbot"
covers: ["R106", "R107", "R108"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "medium"
---

# Command Allowlist & Lifecycle Governance

## Description

Policy and security administrators can govern the immutable command allowlist and verify that each workflow family uses its own valid lifecycle, conflict, successor, and retry semantics.

## Outcome

Policy and security administrators can govern the immutable command allowlist and verify that each workflow family uses its own valid lifecycle, conflict, successor, and retry semantics.

## Requirements

- R1 (parent R106): The system can define canonical lifecycle states for email intake items, participant resolution, attachment handling, approvals, AI actions, command executions, and audit projection.
- R2 (parent R107): The system can validate inbound and outbound workflow state transitions against an explicit state model.
- R3 (parent R108): The system can reject invalid state transitions and record the rejected transition, actor, reason, and correlation context.

## Constraints

Keep product catalog, surface exposure, MCP tags, AI allowlist, and owner mappings distinct and deny by default. Earlier epics deliver complete lifecycle subsets; this epic completes administrative allowlist and cross-family governance rather than repairing them retroactively.

## Done when

- The published family lifecycle and immutable allowlist govern every allowed action and target.
- Candidate and execution checks fail closed on catalog drift, owner or contract changes, and invalid transitions.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
