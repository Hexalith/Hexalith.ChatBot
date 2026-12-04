---
type: "epic"
title: "Outbound Communication & Inbound Authenticity"
parent: "initiative-chatbot"
covers: ["R53", "R54", "R55", "R56", "R57", "R58", "R59", "R60"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "high"
---

# Outbound Communication & Inbound Authenticity

## Description

Authorized users can understand inbound authenticity and safely draft and send exact approved Project communication under current sender, mailbox, recipient, file, and Project authority.

## Outcome

Authorized users can understand inbound authenticity and safely draft and send exact approved Project communication under current sender, mailbox, recipient, file, and Project authority.

## Requirements

- R1 (parent R53): Authorized users can create outbound Project email drafts within approved Project and sender authority. A draft whose send result becomes unknown cannot be retried; an authorized mailbox reconciliation must reach audited `NotSent` before a new draft may be created.
- R2 (parent R54): The system can distinguish draft-only, authenticated-user send, shared-mailbox send, send-on-behalf, and approved service-send authority. The mapping rule from M365 / Exchange permission models to ChatBot sender-authority classes is defined in `addendum.md` §Authority class mapping; the conflict case (M365 grants send-on-behalf but ChatBot grants no such authority) resolves to fail-closed (the action cannot be taken from ChatBot, even if the underlying mailbox would accept it).
- R3 (parent R55): **Inbound provider authenticity passthrough (M0).** Every inbound event records the M365 / Exchange DMARC, DKIM, and SPF verdicts as supplied by the provider.
- R4 (parent R56): **Inbound header inspection (M0).** The mailbox adapter parses the required authenticity/sender headers and records discrepancies as intake metadata and review reason codes; discrepancies never silently broaden trust.
- R5 (parent R57): **On-behalf-of disambiguation (M0).** Delegated-send evidence records the delegate as sender authority and preserves the principal as `principal_for`; outbound applies the same identity rule.
- R6 (parent R58): **External-sender posture and authenticity states (M0).** Unresolved external senders carry `external_sender = true`. `mailbox.authenticity-strictness` supports `strict` or `paranoid` only: `strict` anomalies enter `AuthenticityReviewRequired`; `paranoid` anomalies enter terminal `AuthenticityBlocked`. Only `AuthenticityAccepted` starts association `Received`. Accept/reject and blocked/rejected successor creation require a current `mailbox-admin` initiator, an independent current `policy-admin` approval bound to the exact evidence digest, expected revision, and stable operation ID; reprocessing additionally requires changed policy/provider evidence and creates one audit-linked successor. Advanced tuning remains M1.
- R7 (parent R59): The system must require authorized human approval before outbound Project communication leaves the Project boundary.
- R8 (parent R60): The system can preserve proposed and approved content/resource digests, recipients, sender-authority evidence tuple, Project context, requester, human approver, principal-independence evidence, `approved_at`, `expires_at`, policy/classifier versions, decision outcome, and any expiry/material-drift reason in approval records.

## Constraints

M0 delivers the provider verdict/header/delegation/external-sender floor, including strict/paranoid handling with separate mailbox-admin initiation and independent policy-admin approval where review or successor processing is allowed. M1 adds all five outbound authority classes, frozen content and complete authority evidence, execution-time revalidation, mandatory approval, exact-once send, and typed fail-closed mismatch behavior.

## Done when

- Inbound provider and delegation verdicts drive their exact fail-closed authenticity transitions.
- All outbound authority classes honor frozen approval and execution-time revalidation, including unknown-send reconciliation without blind replay.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
