---
type: "epic"
title: "Operational Dashboards & Observability"
parent: "initiative-chatbot"
covers: ["R78", "R114"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "medium"
---

# Operational Dashboards & Observability

## Description

Operators can see tenant-safe health, queue, latency, saturation, SLO/error-budget support, degradation scope, ownership, alerts, and safe recovery guidance after the governed behavior itself already works.

## Outcome

Operators can see tenant-safe health, queue, latency, saturation, SLO/error-budget support, degradation scope, ownership, alerts, and safe recovery guidance after the governed behavior itself already works.

## Requirements

- R1 (parent R78): The system can expose mailbox health, unresolved-party queues, ambiguous-association queues, approval queues, retry failures, duplicate suppression, authorization failures, and audit projection status.
- R2 (parent R114): The system can expose measurable operational outcomes for ingestion latency, association latency, approval latency, command execution latency, retry exhaustion, duplicate suppression, and audit projection lag. Exposure surface and SLO targets are defined in NFR42a (OpenTelemetry metrics published to the tenant operational dashboard in M2; intermediate exposure via the FR67 operational queues in M0/M1).

## Constraints

Deliver OpenTelemetry-backed M2 operational views, freshness and `unsupported` states, distinct A11-M1 diagnostic evidence and A11-M2 story-completion evidence, non-invasive synthetics, alert routing/burn tests, and cross-tenant/noisy-neighbor validation without becoming the activation mechanism for earlier workflows.

## Done when

- The requested indicators and their objective-specific baselines are observable with bounded telemetry and tenant isolation.
- Exact-candidate M1/M2 dashboard, fault and burn evidence uses the supported catalog and does not infer a healthy missing signal.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
