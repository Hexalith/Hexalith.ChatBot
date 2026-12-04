---
type: "epic"
title: "Governed AI Action Mediation"
parent: "initiative-chatbot"
covers: ["R41", "R42", "R43", "R44", "R45", "R46", "R47", "R48", "R49", "R50", "R51", "R52"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "high"
---

# Governed AI Action Mediation

## Description

Users can detect and review actionable intent, request AI help, safely receive allowed read-only assistance, and approve or refuse every boundary-crossing action before exact-once governed execution.

## Outcome

Users can detect and review actionable intent, request AI help, safely receive allowed read-only assistance, and approve or refuse every boundary-crossing action before exact-once governed execution.

## Requirements

- R1 (parent R41): The system can detect candidate task or action intent from authorized project conversation actors and preserve the source message evidence.
- R2 (parent R42): Authorized users can review captured task intent before governed action. The review surface displays the data contract from FR35 plus the source message in full and the available state transitions per FR37/FR38.
- R3 (parent R43): Authorized users can convert captured task intent into a governed task or action request. Conversion creates the proposal record per FR41 / `addendum.md` §Risk Classifier and links it to the source task-intent record. Conversion is itself an audited operation.
- R4 (parent R44): Authorized users can mark captured task intent as not actionable, duplicate, already handled, or out of scope. Each of these is a terminal state for the task-intent record (the record is preserved for evaluation per A9a); duplicate additionally links the predecessor task-intent ID.
- R5 (parent R45): The system can classify AI action requests through the independently versioned categorical `ActionRiskClassifier` defined in `addendum.md`; it does not share scores or runtime artifacts with association or task-intent detection. Missing/invalid artifacts or an indeterminate result return typed `classifier-indeterminate`, create no proposal or durable idempotency state, and cannot be overridden by human approval.
- R6 (parent R46): The system can allow only product-declared read-only/no-external-effect subtypes when tenant policy `ai-action.low-risk-subtypes` and Project authorization permit them.
- R7 (parent R47): The system must require approval by a currently authenticated, authorized human with recorded user presence and `actorType=human` before AI actions that modify Project state, expose files, send external communication, create or assign tasks, invoke tools, or act on behalf of a participant. The approver must be distinct from every originating AI/tool/service principal; those identities are structurally denied approval mutations. Policy may classify, route, or deny an action but cannot approve or co-sign the human gate. These six effect classes are structurally non-downgradable by tenant policy.
- R8 (parent R48): Authorized human users can approve or reject proposed AI actions after reviewing the action summary, affected Project resources, external recipients, sender authority, risk classification, expected outcome, and approval expiry.
- R9 (parent R49): The system can execute approved AI actions only through allowlisted governed commands.
- R10 (parent R50): Authorized users can inspect AI action proposals, approvals, denials, executions, failures, and outcomes.
- R11 (parent R51): Authorized users can preview outbound communication, file access, command execution, and AI-generated changes before approval or execution.
- R12 (parent R52): The system can refuse or block unsafe AI, automation, command, or mailbox requests that exceed tenant policy, project authorization, sender authority, or approved command scope.

## Constraints

Keep task-intent, association, and risk kernels independently versioned; treat any missing, invalid, unqualified, failed, or indeterminate risk result as terminal `classifier-indeterminate` for that attempt with no proposal or durable idempotency state; enforce the six non-downgradable approval effects; package scoped context; qualify the exact allowlist target; and cover proposal invalidation after corrected association.

## Done when

- Task intent, risk classification and declared read-only assistance keep their independent acceptance and refusal paths.
- Only the reviewed frozen proposal can produce an approved owner effect, and changed association or authority invalidates stale work.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
