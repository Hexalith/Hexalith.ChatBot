---
type: "epic"
title: "Cross-Surface Parity — CLI & MCP"
parent: "initiative-chatbot"
covers: ["R101", "R102", "R103", "R104", "R105"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "medium"
---

# Cross-Surface Parity — CLI & MCP

## Description

Developers and AI/automation clients can perform the singular governed workflow parity set through CLI and MCP with the same authorization, transitions, redaction, idempotency, status, and audit outcomes as UI/API.

## Outcome

Developers and AI/automation clients can perform the singular governed workflow parity set through CLI and MCP with the same authorization, transitions, redaction, idempotency, status, and audit outcomes as UI/API.

## Requirements

- R1 (parent R101): Authorized users can perform the approved agent-eligible M1 machine-access set through `Hexalith.McpCli` CLI and MCP heads after ChatBot Contracts and gateway enrollment. Intake/status reads, task-intent proposals, retry, and audit lookup retain their governing authorization; confirmation, AI-action approval, and other human-decision mutations remain on confidential ChatBot UI under Platform AD-14. Each legacy CLI operation has an approved replace, withdraw, or defer inventory row before adapter retirement.
- R2 (parent R102): `Hexalith.McpCli` is one public agent-capable calling surface for both its CLI and MCP heads. It exposes only the approved actor-visible query, proposal, and eligible-low-risk set and is structurally denied association decisions, `ApproveAIAction`, `RejectAIAction`, `RequestAIActionRevision`, approved execution, outbound, policy, permission, and admin mutations. Human-decision operations require a confidential interactive UI client; a caller claim of user presence or `actorType=human` cannot elevate McpCli. MCP exposure never extends the AI-invocable allowlist.
- R3 (parent R103): For operations approved on more than one surface, the system returns equivalent authorization outcomes and state transitions across UI and both `Hexalith.McpCli` heads. UI-only and confirmation-required operations have the expected McpCli refusal, not a parity-success claim. This verifies FR81a; the shared command pipeline remains the enforcement mechanism.
- R4 (parent R104): The system can identify whether an action originated from UI/API, CLI, MCP, background worker, mailbox event, or AI actor. Origin is attached at the adapter boundary and travels with the Command record into the audit envelope; downstream pipeline stages cannot mutate origin.
- R5 (parent R105): Contract tests verify FR81a for the confidential UI and both `Hexalith.McpCli` heads on approved shared operations: equivalent input produces the same canonical Command record, while UI-only and confirmation-required operations are refused by McpCli. Test failure is an invariant violation, not a tolerance threshold. Responses retain stable error codes; enforcement of parity is structural, not test-derived.

## Constraints

Production CLI and MCP adapters wrap only the generated typed Client. Model current human-delegated MCP and AI/tool MCP as distinct identities and authority sets. Differential conformance compares normalized commands, event sequences, and state-store end state; it replaces M0 shims and treats any adapter-stage bypass as an invariant violation.

## Done when

- Authorized channels prove the same bounded parity contract through the typed Client and the designated Hexalith.McpCli heads.
- Differential evidence distinguishes availability, authorization, normalized behavior and immutable attribution without claiming withdrawn machine paths.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
