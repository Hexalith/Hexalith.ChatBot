---
type: "epic"
title: "Review Operations, Notifications & Escalation"
parent: "initiative-chatbot"
covers: ["R80", "R81", "R82", "R83", "R84", "R94", "R96", "R97"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "medium"
status: "in-progress"
---

# Review Operations, Notifications & Escalation

## Description

Reviewers can find, prioritize, claim, and resolve work queues and receive bounded, actionable notifications and escalation guidance without leaking Project detail or creating approval fatigue.

## Outcome

Reviewers can find, prioritize, claim, and resolve work queues and receive bounded, actionable notifications and escalation guidance without leaking Project detail or creating approval fatigue.

## Requirements

- R1 (parent R80): Authorized users can view and manage queues for ambiguous associations, unresolved participants, pending approvals, failed ingestion, failed attachment handling, and retryable operations.
- R2 (parent R81): Authorized users can assign or claim review items that require human resolution.
- R3 (parent R82): Authorized users can see the next required human action for an email, task intent, attachment, approval, or failed operation.
- R4 (parent R83): The system can notify authorized users when review, approval, failure, degraded mailbox, quarantine, or retry states require attention.
- R5 (parent R84): Tenant administrators can configure notification routing and escalation rules for unresolved review, approval, degraded, quarantine, and failure states.
- R6 (parent R94): The system can present review items with clear available actions, disabled-action reasons, and next-step guidance based on the item state and user authorization.
- R7 (parent R96): Authorized users can filter, sort, and prioritize operational queues by age, risk, confidence, project, mailbox, failure state, assigned reviewer, and next action.
- R8 (parent R97): The system can show stale, waiting, blocked, and escalation-needed states for review queues and long-running operations.

## Constraints

Deliver persistent queue state, safe actions and disabled reasons, stable filters/pagination, assignment conflicts, owner/next-action guidance, notification routing/ceilings/digests, and safe grouping while leaving actual runtime subject control to Epic 9.

## Done when

- Replay and recovery retain exactly the tenant-scoped queue state and event history owned here.
- Filtering, assignment, notification and escalation expose authorized, stable outcomes and prove their live operational surface.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
