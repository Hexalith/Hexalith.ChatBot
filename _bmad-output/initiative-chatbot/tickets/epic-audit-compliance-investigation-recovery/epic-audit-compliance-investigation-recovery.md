---
type: "epic"
title: "Audit, Compliance Investigation & Recovery"
parent: "initiative-chatbot"
covers: ["R64", "R67", "R69", "R115", "R116"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md", "_bmad-output/initiative-chatbot/spec-epic-12-recovery-provenance/spec-epic-12-recovery-provenance.md"]
after: []
refined: true
risk: "high"
---

# Audit, Compliance Investigation & Recovery

## Description

Compliance and operations users can reconstruct governed activity, safely query/export/erase retained data, distinguish evidence authorities, rebuild projections, simulate without production effects, and qualify recovery.

## Outcome

Compliance and operations users can reconstruct governed activity, safely query/export/erase retained data, distinguish evidence authorities, rebuild projections, simulate without production effects, and qualify recovery.

## Requirements

- R1 (parent R64): Compliance or support reviewers can investigate association decisions, approval decisions, command outcomes, and risky AI actions.
- R2 (parent R67): Authorized users can query audit records by tenant, actor, command, resource, decision, reason, correlation, and time context.
- R3 (parent R69): Through the pre-pilot governed O1 operations surface, a `compliance-admin` acting on a validated data-subject or tenant request and an independent current TenantOwner with `compliance-admin` grant can initiate, review, and track export, erasure, legal-hold, and retention workflows. Status/result queries expose owner-by-owner completion, redaction, hold precedence, rejection/appeal guidance, retry eligibility, and recipient-bound results that expire after 24 hours. ChatBot orchestrates owner commands and acknowledgements but never directly mutates source-owned data; A6 evidence must prove the complete path before first persisted pilot data.
- R4 (parent R115): The system can simulate or replay representative mailbox events for authorized QA or support investigation without sending external communication or mutating production project state.
- R5 (parent R116): **Replay isolation contract (M2).** Replay uses a replay-only composition root with no production credentials or locators, replay-safe mail/model/tool/command/file/state/queue/outbound adapters, and default-deny egress. Every replay carries `replay_run_id`, remains excluded from production audit-completeness measurement, and proves before/after invariance for all production stores and external-resource ledgers. Credential composition, egress, or invariance failure blocks M2. Detailed mechanism is in `addendum.md` §Replay Isolation.

## Constraints

Extend the already-atomic canonical audit into authorized investigation; restricted pre-pilot O1 export, erasure, legal-hold, and retention workflows with independent TenantOwner approval, source-owner guards, owner-by-owner completion, hold precedence, redaction, and recipient-bound results; WORM/checkpoint verification; replay-only composition/invariance; and A10 recovery qualification. Diagnostic, story-completion, and retained operational evidence remain disjoint.

## Done when

- Investigators reconstruct authoritative records and verify integrity while bounded retention, legal holds and export retain separate owner evidence.
- Replay remains isolated and exact-candidate recovery qualification preserves disjoint proof channels and fails closed on missing evidence.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
- companion — [Recovery provenance design](../../spec-epic-12-recovery-provenance/spec-epic-12-recovery-provenance.md)

## Notes

- Source conflict (2026-12-26): TE-2 retirement (2026-11-21; `6bb08df6` / `ffd863eb`, `docs/story-evidence-integrity.md`) removed `StoryEvidenceGate`, `story-evidence-policy.json`, and the `recovery-primary` PR completion lane. This supersedes AD-1, AD-2, and AD-4–AD-9 in `architecture-chatbot-epic-12-recovery-provenance-2026-08-24.md`, CAP-2–CAP-6 in `spec-epic-12-recovery-provenance.md`, binding spine AD-11, and Story 12.15 acceptance criteria (CAP-1 live-driver scenarios and AD-3/A10 disjoint-evidence boundaries survive). Replan Story 12.15 with Winston and Murat before Epic 12 starts, and relocate the Epic 12 companion folders under this epic folder during that replan.
