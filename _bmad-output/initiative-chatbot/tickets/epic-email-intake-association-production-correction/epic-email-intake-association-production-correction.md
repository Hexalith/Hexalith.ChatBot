---
type: "epic"
title: "Email Intake, Association & Production Correction"
parent: "initiative-chatbot"
covers: ["R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8", "R9", "R10", "R11", "R12", "R13", "R14", "R15", "R16", "R17", "R18", "R19", "R20", "R71", "R73", "R74", "R75", "R76", "R77", "R110", "R111", "R117"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "high"
status: "in-progress"
---

# Email Intake, Association & Production Correction

## Description

Contributors can ingest authorized project email, resolve participants and Project association from safe evidence, handle ambiguity and duplicates, correct mistakes, and recover correction propagation in production.

## Outcome

Contributors can ingest authorized project email, resolve participants and Project association from safe evidence, handle ambiguity and duplicates, correct mistakes, and recover correction propagation in production.

## Requirements

- R1 (parent R1): The system can capture authorized mailbox events as project collaboration inputs.
- R2 (parent R2): The system can preserve source email identity, thread identity, mailbox identity, sender, recipients, timestamps, and attachment references.
- R3 (parent R3): The system can associate incoming email with an existing project using deterministic evidence.
- R4 (parent R4): The system can detect ambiguous project association and route it to human review.
- R5 (parent R5): Authorized users can review candidate projects with visible evidence, confidence state, reason codes, and the consequences of each available decision.
- R6 (parent R6): From `NeedsReview`, authorized users can confirm one visible candidate with current evidence, reject all candidates with a required reason, or defer with a required owner and revisit condition. A deferred item must first be resumed through `ResumeEmailAssociationReview` after its revisit condition and evidence refresh; users cannot invoke the worker-only `MarkEmailAssociationNeedsReview` transition.
- R7 (parent R7): Authorized Project owners with current authority on both the source and destination Projects can start correction of a previously selected association. Completion follows the correction impact manifest and owner-acknowledgement contract in FR91a; ChatBot never directly mutates Conversations-, Folders-, or Projects-owned records.
- R8 (parent R8): The system can record association decisions, corrections, rejections, deferrals, retries, and skipped items.
- R9 (parent R9): Tenant administrators can configure project association rules, evidence requirements, and the confidence thresholds `T_high` and `T_low`. The score domain, signals fed, safe defaults, calibration protocol, and guardrails on threshold changes are defined in `addendum.md` §Confidence Thresholds. Both knobs are security-sensitive (per the Tenant Policy Schema): changes require tenant-admin authorization, produce an audit event, are bounded by the schema's allowed range, and cannot be made by service clients or AI actors.
- R10 (parent R10): The system can preserve original email context when association is rejected, deferred, failed, skipped, or awaiting review.
- R11 (parent R11): The system can expose deterministic association reasons and confidence inputs in machine-readable form for UI, CLI, MCP, audit, and test verification.
- R12 (parent R12): Authorized users can compare candidate project evidence side by side when resolving ambiguous association.
- R13 (parent R13): The system can resolve internal and external email participants to tenant-scoped parties.
- R14 (parent R14): Authorized users can identify unresolved participants for review.
- R15 (parent R15): External participants can contribute project context through email without requiring MVP external portal access.
- R16 (parent R16): The system can enforce tenant and project authorization before exposing project candidates, files, conversations, approvals, commands, or audit details.
- R17 (parent R17): The system can block unresolved or unauthorized actors from accessing project files, creating task requests, triggering commands, or sending outbound communication.
- R18 (parent R18): Tenant administrators can configure governed mailbox participation rules.
- R19 (parent R19): Authorized administrators can configure service-client access for CLI, MCP, background workers, mailbox events, and AI actors.
- R20 (parent R20): The system can record consent or lawful-basis metadata where tenant policy requires it for external participants, retained email content, attachments, and AI processing.
- R21 (parent R71): The system can preserve source evidence used for association, authorization, approval, rejection, refusal, correction, retry, and audit investigation with retention boundaries and redaction behavior.
- R22 (parent R73): Authorized users can append human notes or resolution rationale through `AddWorkflowResolutionAnnotation`, linked to an existing canonical association, participant, approval, retry, quarantine, or correction envelope. An annotation is non-authoritative, cannot alter the recorded decision, and cannot satisfy or repair missing canonical audit completeness.
- R23 (parent R74): Authorized users can supersede reversible human decisions where policy permits while preserving the original decision in audit history.
- R24 (parent R75): The system can detect duplicate mailbox delivery and avoid duplicate project artifacts.
- R25 (parent R76): The system exposes the family-specific retry/recovery commands in §Shared Workflow Contract for failed mailbox intake, attachment capture, association reprocessing, approved-action/command pre-commit failure, audit projection rebuild, notification delivery, and data-subject/retention work. Approval decisions are immutable and are revised or superseded through their named successor commands, never retried in place.
- R26 (parent R77): The system can surface terminal and non-terminal failure states to authorized users.
- R27 (parent R110): The system can separate immutable source records from derived project projections and rebuild derived projections from source records when needed.
- R28 (parent R111): **Correction propagation contract (M0/M1).** `CorrectEmailProjectAssociation` freezes a versioned correction impact manifest covering every ChatBot-derived store, source-owned Conversations/Folders record, and effectful consequence of the prior association, including approved/executed AI actions, appended messages, converted intents, sent mail, external/tool effects, and file disclosures. ChatBot orchestrates only owner-supported commands: Conversations and Folders retain mutation authority, and their required reassignment/compensation commands and authenticated acknowledgements remain an open A13 M0 gate. Every item records repair/rebuild completion or an explicit irreversible-effect disposition of `contained`, `compensation-required`, or `cannot-repair`. The canonical path is `Associated -> Correcting -> CorrectionDelayed | Corrected`; `Corrected` is terminal only after the complete manifest is dispositioned. AI actions cannot use any affected source/destination context until completion, and audit preserves the predecessor, manifest, owner acknowledgements, and outcomes.
- R29 (parent R117): The system can make recorded correction decisions available as future association evidence only when tenant policy permits, the evidence remains explainable, and users can inspect why it influenced a match.

## Constraints

Deliver one controlled M365/Exchange mailbox path, deterministic scoring, complete family lifecycle/retry semantics, safe candidate review, source evidence, participant resolution, projection rebuild, and hosted Dapr Workflow correction coordination. Freeze the full cross-owner impact manifest, use exact `CorrectionDelayed` semantics, block affected AI context, and require every owner acknowledgement or explicit irreversible-effect disposition before completion.

## Done when

- A controlled mailbox produces authoritative intake, association and review history without exposing disallowed associations.
- Correction reaches its authoritative terminal state only after the frozen owner manifest has every required outcome, including recovery and retry.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
- retrospective — [Epic 2 retrospective (rejected verdict, 2026-12-26)](epic-email-intake-association-production-correction-retrospective.md)

## Notes

- Decision (2026-12-26): Hold Epic 2 open (`in-progress`) without re-slicing its 13 stories after the rejected retrospective verdict (`1edeac8d`). External platform gates (`A6`, `A13`, `A9a`, `A11`, EventStore 5.8, Parties) and remaining story review records hold epic closure; eligible controlled-scope stories close in a separate records-only commit, and local follow-up work is tracked as standalone tickets under `_bmad-output/backlog/`.
- Decision (2026-12-26): Confirmed Story 2.11 local correction-propagation runtime contracts (`60edfbdf` / `7a1d008d`) unblock Story 3.10 and Story 4.12 while Story 2.11 remains in `review` awaiting live A13 owner receipts and cross-process P2 evidence.
- Open question: Story 2.8 `F60` — confirm whether standalone `AddWorkflowResolutionAnnotation` stays `NoteReference`-only or accepts optional inline free-text rationale (requires Contracts/OpenAPI update if inline).
