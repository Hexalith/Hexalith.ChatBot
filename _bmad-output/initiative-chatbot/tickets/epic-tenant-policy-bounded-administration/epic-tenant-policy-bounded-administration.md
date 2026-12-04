---
type: "epic"
title: "Tenant Policy & Bounded Administration"
parent: "initiative-chatbot"
covers: ["R61", "R62", "R63", "R87", "R88", "R89", "R90", "R91", "R92", "R93"]
sources: ["_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md", "_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md"]
companions: ["_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md"]
after: []
refined: true
risk: "medium"
---

# Tenant Policy & Bounded Administration

## Description

Tenant, policy, mailbox, and compliance administrators can configure only their authorized scopes through immutable, independently approved, auditable governance versions without becoming Project superusers.

## Outcome

Tenant, policy, mailbox, and compliance administrators can configure only their authorized scopes through immutable, independently approved, auditable governance versions without becoming Project superusers.

## Requirements

- R1 (parent R61): Tenant administrators can configure mailbox integration settings and monitored mailbox patterns.
- R2 (parent R62): Tenant administrators can enable product-declared low-risk read-only subtypes and configure approval routing; they cannot downgrade the mandatory-approval effects in FR41 or extend the AI allowlist.
- R3 (parent R63): Tenant administrators can review mailbox permission status and degraded mailbox processing states.
- R4 (parent R87): A `tenant-admin` role holds the union of every admin scope in FR75b–FR75g; finer-grained admin roles (`mailbox-admin`, `policy-admin`, `compliance-admin`, `operations-admin`) hold proper subsets. `GrantChatBotAdminRole`, `ChangeChatBotAdminRole`, and `RevokeChatBotAdminRole` are the only ChatBot admin-grant mutators; each requires a current Tenants `TenantOwner`, an independent authorized TenantOwner, a closed role/scope, expected revision, and atomic audit. Service clients and AI actors cannot initiate or approve them.
- R5 (parent R88): **See-only scopes:** admins can read operational queue summaries (depth, age, owner), health/status enums, and aggregate metrics (per FR67) across all tenant projects without holding per-project membership. Reading per-item detail (project name, evidence content, file metadata, audit reasons) requires per-project authority; admin role does not grant it.
- R6 (parent R89): **Operate scopes:** admins without Project authority may pause or resume a mailbox, client, or opaque queue partition. They may request an investigation using content-free identifiers. They cannot retry, requeue, quarantine, dismiss, or otherwise mutate an individual Project workflow item. Per-item operations require current Project authority and revalidate the original requester's authority, expected revision, policy snapshot, and audit envelope. An emergency per-item operation, if later introduced, requires independent approval, reason, bounded scope, expiry, and its own versioned contract; none exists in MVP.
- R7 (parent R90): **Policy scope (`policy-admin`):** can initiate only the Tenant Policy Schema knobs whose row names `policy-admin`; each schema row is authoritative for initiating role and co-approver. Every security-sensitive knob requires an independent second authorized admin, separation of duty, and a documented justification in the canonical audit envelope.
- R8 (parent R91): **Mailbox scope (`mailbox-admin`):** can configure mailbox patterns, routing rules, and provider-credential connections. Authenticity-policy mutation follows its schema row and requires the named independent `policy-admin` co-approval. A mailbox admin cannot read mailbox content or decide associations.
- R9 (parent R92): **Compliance scope (`compliance-admin`):** can read audit records across the tenant (subject to per-project redaction per NFR2), trigger investigations, initiate retention-window changes within A6/NFR49a bounds, and operate only the enumerated export, erasure, legal-hold, and retention workflow family in FR58 under its independent current TenantOwner approval and source-owner authority guards. It cannot operate association, conversation, Project, attachment, task-intent, AI-action, approval, outbound, or other collaboration workflow items. An independent second authorized admin must approve each security-sensitive change.
- R10 (parent R93): **Audit obligation on every admin action:** every admin operation, including read-only access to operational dashboards above an aggregation threshold, produces an audit event with admin identity, scope used, items affected, and timestamp. No admin operation has a "skip audit" path. The `tenant-admin` role does not bypass NFR15a or NFR50a.

## Constraints

Implement the closed Tenant Policy Schema, command-created governance/bootstrap, bounded aggregate versus per-item visibility, distinct-admin approval, mailbox scope, service-client grants, compliance operations bounded by A6 and NFR49a–b with source-owner guards, and no admin/debug bypass.

## Done when

- Live tenant administration proves separately scoped view, operate, policy, mailbox and compliance authorities.
- Unauthorized and out-of-scope requests fail closed and independently governed policy changes retain immutable versions and audit.
- Apply the approved [PRD success and increment gates](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md) with the current evidence the story criteria require.

## Boundaries

Other product outcomes remain with their sibling epics. Technical enablers and historical completion records retain their original ownership.

## References

- parent — [Initiative requirements](../../initiative-chatbot.md)
- product — [PRD](../../prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md)
- addendum — [PRD addendum](../../prd-Hexalith.ChatBot-2026-05-28/addendum.md)
- architecture — [Architecture spine](../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md)
- trace — [Original v6 breakdown and traceability](../../archive-v6/epics.md)
