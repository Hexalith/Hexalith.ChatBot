---
type: "epic"
title: "Project Conversation Context, Files & Attachments"
parent: "initiative-chatbot"
covers: ["R21", "R22", "R23", "R24", "R25", "R26", "R27", "R28", "R35", "R36", "R37", "R38", "R39", "R40"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "medium"
---

# Project Conversation Context, Files & Attachments

## Description

Contributors can see email-derived Project conversation context, participants, decisions, governed attachments, provenance, and current workflow status, and can prepare explicitly authorized context packages for later AI use.

## Outcome

Contributors can see email-derived Project conversation context, participants, decisions, governed attachments, provenance, and current workflow status, and can prepare explicitly authorized context packages for later AI use.

## Requirements

- R1 (parent R21): Authorized users can view email-derived messages as project conversation context.
- R2 (parent R22): The system can represent associated email, participants, attachments, decisions, approvals, failures, and AI outcomes in the project context.
- R3 (parent R23): Authorized users can inspect why an email belongs to a project, including source evidence, confidence signals, human decisions, and later corrections.
- R4 (parent R24): Authorized users can see association, attachment, task, approval, command, failure, retry, and next-action status for a project conversation.
- R5 (parent R25): The system can keep project conversation context separate across tenants and projects.
- R6 (parent R26): The system can distinguish informational project context from actionable requests.
- R7 (parent R27): The system can distinguish system-generated summaries from source evidence so users do not confuse AI interpretation with original email, attachment, or command facts. Every external or retrieved fragment carries an immutable origin/trust label and remains data, never system/tool policy, authority, or approval. Suspicious instruction-like content returns `untrusted-instruction-detected`, prevents model/tool invocation, and lets an authorized Project actor inspect, exclude/quarantine through the source-owner workflow, then submit a new request; MVP cannot promote it into a trusted instruction source.
- R8 (parent R28): The system can preserve visible human-review history for each email, attachment, approval, AI action, and command.
- R9 (parent R35): The system can capture attachments from associated project email.
- R10 (parent R36): The system can store captured attachments in governed project folders.
- R11 (parent R37): Authorized users can inspect attachment capture and storage status.
- R12 (parent R38): The system can prevent unauthorized actors from viewing attachment metadata or content.
- R13 (parent R39): The system can make authorized Project files available as scoped AI context only through explicit authorization, policy checks, auditable context packaging, and preserved origin/trust labels that keep retrieved content and tool results outside the instruction-authority channel.
- R14 (parent R40): The system can represent attachment workflow state as exactly `PendingScan`, `Stored`, `Unsafe`, or `Failed`, consistent with §Shared Workflow Contract. Capture and retry are audited commands/events that create or transition attempts; they are not attachment states.

## Constraints

Build the ChatBot-owned conversation projection and attachment/Folders adapter end to end. Decompose FR22 into seven independently testable rendering outcomes, use exactly `PendingScan|Stored|Unsafe|Failed` for attachment state, and preserve immutable origin/trust labels with pre-model/tool containment of untrusted instructions.

## Done when

- Authorized readers see source email, attribution, project history and next steps without crossing tenant boundaries.
- Attachment quarantine, authorized storage and scoped AI packages retain distinct source and provenance evidence.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
