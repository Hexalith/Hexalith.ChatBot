---
runScope: 'epic'
runKey: 'epic-2'
workflowStatus: 'completed'
stepsCompleted:
  - 'step-01-load-context'
  - 'step-02-define-thresholds'
  - 'step-03-gather-evidence'
  - 'step-04-evaluate-and-score'
  - 'step-04e-aggregate-nfr'
  - 'step-05-generate-report'
lastStep: 'step-05-generate-report'
lastSaved: '2026-12-26'
workflowType: 'testarch-nfr-assess'
inputDocuments:
  - '.agents/skills/bmod-tea/knowledge/adr-quality-readiness-checklist.md'
  - '.agents/skills/bmod-tea/knowledge/ci-burn-in.md'
  - '.agents/skills/bmod-tea/knowledge/test-quality.md'
  - '.agents/skills/bmod-tea/knowledge/playwright-config.md'
  - '.agents/skills/bmod-tea/knowledge/error-handling.md'
  - '.agents/skills/bmod-tea/knowledge/playwright-cli.md'
  - '.agents/skills/bmod-tea/knowledge/nfr-criteria.md'
  - '_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md'
  - '_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml'
  - '.github/workflows/ci.yml'
  - '.github/workflows/release.yml'
  - '_bmad-output/implementation-artifacts/deferred-work.md'
  - '_bmad-output/initiative-chatbot/deferred-work.md'
  - '_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/correction-2-10-2-11-result.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-coordinate-complete-correction-propagation-result.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-govern-association-rules-and-confidence-thresholds-plan.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-provision-a-governed-mailbox-source-and-ingestion-client-plan.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-recover-mailbox-and-association-work-without-duplicate-effec-result.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-ambiguous-association-in-the-live-review-surface-plan.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-participants-and-contain-unresolved-actors-plan.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-run-correction-propagation-in-the-supported-production-topol-result.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-separate-immutable-mail-sources-from-rebuildable-projections-plan.md'
  - '_bmad-output/test-artifacts/nfr-assessment.md'
  - '_bmad-output/test-artifacts/test-review/test-review-epic-2.md'
---

# NFR Evidence Audit - Epic 2: Email Intake, Association & Production Correction (`epic-2`)

**Date:** 2026-12-26
**Epic:** Epic 2 (`epic-email-intake-association-production-correction`, `risk: high`, candidate commit `1058a09e921a854a465e5bf8ce4fc28d3ae800bf`)
**Overall Status:** FAIL ❌
**Overall Risk Level:** HIGH
**Execution Mode:** SUBAGENT (4 NFR domains)

---

Note: This audit summarizes existing implementation evidence; it does not run tests or CI workflows. No test-design NFR plan exists under `_bmad-output/test-artifacts/test-design/` or `_bmad-output/test-artifacts/`; thresholds are sourced verbatim from the approved PRD, Normative Addendum, and Epic 2 tickets.

## Executive Summary

**Assessment:** 0 PASS, 12 CONCERNS, 5 FAIL (across 17 declared automated NFR criteria; 6 additional criteria preserved as `RECORDED ONLY`)

**Blockers:** 5 FAIL findings across all four audited domains (`security: FAIL`, `performance: FAIL`, `reliability: FAIL`, `maintainability: FAIL`) — open pre-pilot gates A6 (KMS/encryption/residency/erasure) and A13 (owner execution/atomic audit/fencing), incomplete A11 operating baselines (all 15 SLO rows `unsupported`, Story 1.10 status p95 unmeasured), unverified/fail-closed live recovery suites with expired historical hosted bundle (`33066358280`), remaining 39 High test-review defects (`Request Changes`, `0/100`, down from `Block` after eliminating all 8 Critical `C5` stubs), and the 6 baseline catalog-pin failures recorded in Story 2.13's committed result (reconciled locally in the working tree and passing 7,518/7,518 ordinary CI tests + 5/5 `Live.IntegrationTests`, awaiting commit/CI retention).

**High Priority Issues:** 12 CONCERNS findings covering partial/controlled-only verification (EventStore 5.8 marker lock & NoOp deferrals, absent-stream 503 deferral, F9/F16/F29/F59 deferrals — with F22 and F30 now resolved — synthetic-only candidate latency, controlled-clock correction SLOs, and missing live Graph / AI-outage continuity proof).

**Compliance Summary (explicitly declared standards only):**
- **GDPR/EU Data Protection:** FAIL (A6 pre-pilot data-protection gate remains open; PRD forbids GDPR-satisfaction claims until A6 decision and runtime evidence are attached)
- **WCAG 2.2 AA:** PARTIAL (automated axe-core + keyboard E2E passed on delivered Epic 2 surfaces including the 3 newly rewritten live-browser E2E suites and a fixed `aria-allowed-attr` toggle role on `ChatBotGovernedComposer`/`GovernedOperations`, while manual screen-reader review remains unverified in Stories 2.10/2.11)

**Recommendation:** **FAIL / BLOCK Epic 2 Production & M0/M2 Release Claims.** All 8 Critical `C5` stubs, F22, F30, and local catalog-pin drift are remediated in the working tree (zero Critical test-review defects remain), and `Live.IntegrationTests` (5/5) passes locally, while `Recovery.Tests`/`RecoveryGate.Tests` fail closed by design (`503 canonical_execution_unavailable`) while A6 and A13 remain open. Do not close Epic 2 as production-ready or claim A6/A13/A10/A11 satisfaction until the remaining external gates and committed hosted CI evidence are satisfied.

---

## Security Assessment

**Domain Status:** FAIL ❌ (`0 PASS`, `3 CONCERNS`, `2 FAIL`; Risk: `HIGH`)

### NFR1 NFR2 NFR7 Command and Query Authorization Redaction and Fail-Closed Security

- **Criterion ID:** `security-nfr1-nfr2-nfr7-command-and-query-authorization-redaction-and-fail-closed-security`
- **Status:** CONCERNS ⚠️
- **Threshold:** 100% of commands/queries enforce tenant, actor, role, project, and resource authorization before data return or mutation; unauthorized responses redacted with zero restricted disclosure; fail closed when identity, tenant, authorization, policy, or audit readiness is unavailable
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/deferred-work.md`
  - **Supports:** Open Story 2.4 deferral records that pinned EventStore actor completes NoOp as accepted and appends rejection events on rejection path pending A13 no-write typed conflicts; Story 2.6 deferral records pinned owner workload route returns 503 for absent policy streams while non-native 404 conflates erasure
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/correction-2-10-2-11-result.md`
  - **Supports:** Stories 2.10 and 2.11 controlled verification confirmed dual source/destination Project authority, denied-read clearing, and prior-generation grant revocation checks, while explicitly marking live owner participation, measured p95, and A6/A13 approval as NOT VERIFIED
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-ambiguous-association-in-the-live-review-surface-plan.md`
  - **Supports:** Story 2.9 resolved UI authority deferrals F1, F2, F4, F7, and F10 (401/403 denial immediately clears private review state, route leave clears circuit state, timeout locks reconciliation, single-flight confirmation) and passed real Kestrel + Chromium + axe-core EN/FR verification with zero skips
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-participants-and-contain-unresolved-actors-plan.md`
  - **Supports:** Story 2.4 verified tenant-scoped participant resolution and unresolved/quarantined actor containment across 16 Contracts, 154 Client, 82 Server, 41 Conformance, 1 native Redis/Dapr, and 4 Chromium checks with zero skips, while noting pinned owner contracts do not yet prove live email binding
- **Findings:** NFR1 NFR2 NFR7 Command and Query Authorization Redaction and Fail-Closed Security: Open Story 2.4 deferral records that pinned EventStore actor completes NoOp as accepted and appends rejection events on rejection path pending A13 no-write typed conflicts; Story 2.6 deferral records pinned owner workload route returns 503 for absent policy streams while non-native 404 conflates erasure; Stories 2.10 and 2.11 controlled verification confirmed dual source/destination Project authority, denied-read clearing, and prior-generation grant revocation checks, while explicitly marking live owner participation, measured p95, and A6/A13 approval as NOT VERIFIED; Story 2.9 resolved UI authority deferrals F1, F2, F4, F7, and F10 (401/403 denial immediately clears private review state, route leave clears circuit state, timeout locks reconciliation, single-flight confirmation) and passed real Kestrel + Chromium + axe-core EN/FR verification with zero skips; Story 2.4 verified tenant-scoped participant resolution and unresolved/quarantined actor containment across 16 Contracts, 154 Client, 82 Server, 41 Conformance, 1 native Redis/Dapr, and 4 Chromium checks with zero skips, while noting pinned owner contracts do not yet prove live email binding.
- **Recommendations:**
  - Resolve the Story 2.4 EventStore deferral under Gate A13 so no-write typed conflicts do not complete NoOp as accepted or append rejection events on rejected authorization paths.
  - Resolve the Story 2.6 owner workload route deferral so absent policy streams are handled distinctly from erasure without returning 503 or conflating non-native 404.
  - Complete live owner email binding verification (Story 2.4) and live owner participation verification under approved A6/A13 gates (Stories 2.10 and 2.11).

### NFR3 NFR12 Encryption Key Management and Data Residency Governance

- **Criterion ID:** `security-nfr3-nfr12-encryption-key-management-and-data-residency-governance`
- **Status:** FAIL ❌
- **Threshold:** TLS for external transport, tenant-appropriate KMS encrypted storage per persisted data class, zero plaintext export, and approved A6 data-class residency/retention/erasure contract with runtime evidence before pilot onboarding
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md`
  - **Supports:** Gate A6 is open: no approved data-class decision plus production KMS, Parties adapter, EventStore payload-protection/erasure, backup/restore, export/delete, or surviving-metadata runtime evidence is attached; pilot data/PII onboarding remains blocked
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md`
  - **Supports:** Story 2.2 bound DataClassInventoryCatalog.Published A6 governance controls on write-once MailboxSourceRecord with zero 'body' property leakage, while explicitly keeping A6 and A13 production persistence gates open and fail-closed
- **Findings:** NFR3 NFR12 Encryption Key Management and Data Residency Governance: Gate A6 is open: no approved data-class decision plus production KMS, Parties adapter, EventStore payload-protection/erasure, backup/restore, export/delete, or surviving-metadata runtime evidence is attached; pilot data/PII onboarding remains blocked; Story 2.2 bound DataClassInventoryCatalog.Published A6 governance controls on write-once MailboxSourceRecord with zero 'body' property leakage, while explicitly keeping A6 and A13 production persistence gates open and fail-closed.
- **Recommendations:**
  - Approve the A6 data-class residency, retention, and erasure governance contract before any pilot data or PII onboarding.
  - Produce and attach runtime verification evidence for production KMS encrypted storage per persisted data class, Parties adapter, EventStore payload-protection and erasure, backup/restore, export/delete with zero plaintext export, surviving-metadata handling, and TLS for external transport.

### NFR4 NFR5 NFR6 Secret Protection Least-Privilege Credentials and Bounded Revocation Staleness

- **Criterion ID:** `security-nfr4-nfr5-nfr6-secret-protection-least-privilege-credentials-and-bounded-revocation-staleness`
- **Status:** CONCERNS ⚠️
- **Threshold:** Zero secret/credential leakage across logs, traces, outputs, and audit; least-privilege scoped credentials (<= 90d mailbox/audit, <= 30d retry); <= 5m policy staleness and <= 60s explicit revocation invalidation verified by automated tests
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-provision-a-governed-mailbox-source-and-ingestion-client-plan.md`
  - **Supports:** Story 2.1 closed strict|paranoid schema boundary, scoped <= 90-day TTL strictly to ServiceClientClass.MailboxIngestion with ActorClass=service, enforced no-'@' metadata sanitization in activation evaluator and audit refs, and verified across Architecture, Contracts, Client, Server, Workers, Conformance, and RecoveryMailboxOwnerProjection tests
- **Findings:** NFR4 NFR5 NFR6 Secret Protection Least-Privilege Credentials and Bounded Revocation Staleness: Story 2.1 closed strict|paranoid schema boundary, scoped <= 90-day TTL strictly to ServiceClientClass.MailboxIngestion with ActorClass=service, enforced no-'@' metadata sanitization in activation evaluator and audit refs, and verified across Architecture, Contracts, Client, Server, Workers, Conformance, and RecoveryMailboxOwnerProjection tests.
- **Recommendations:**
  - Add automated verification proving least-privilege credential TTL bounds for audit credentials (<= 90d) and retry credentials (<= 30d) in addition to MailboxIngestion (<= 90d).
  - Add end-to-end verification proving zero secret or credential leakage across logs, traces, outputs, and audit records.
  - Add automated and live-runtime timing tests verifying <= 5-minute policy staleness and <= 60-second explicit revocation invalidation.

### NFR9a NFR11 Cross-Tenant Isolation and Native Derived-Store Partition Proof

- **Criterion ID:** `security-nfr9a-nfr11-cross-tenant-isolation-and-native-derived-store-partition-proof`
- **Status:** CONCERNS ⚠️
- **Threshold:** Zero tolerance for cross-tenant exposure across candidates, evidence, files, projections, logs, and audit; every derived store tenant-partitioned below application with passing native-store/API negative isolation test before multi-tenant use
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/deferred-work.md`
  - **Supports:** Story 2.10 review deferral F30 is now resolved (2026-12-26): AssociationProjectionTranslator and AssociationProjectionHandler strip free-text CorrectionRationale to null in the metadata-only AssociationCandidateView read-model store while retaining CorrectionRationaleRedactionState, verified in AssociationProjectionTests and ChatBotProjectionFanOutEndpointsTests
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-run-correction-propagation-in-the-supported-production-topol-result.md`
  - **Supports:** Story 2.12 verified live Aspire AppHost /health/chatbot/workflows (200 OK), sidecar component isolation (chatbot-workflow-statestore, chatbot-statestore, chatbot-pubsub, no statestore), and tenant-partitioned dead-letter isolation across run-scoped tenants with cross-tenant read returning null
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-separate-immutable-mail-sources-from-rebuildable-projections-plan.md`
  - **Supports:** Story 2.3 executed NativeMailboxAssociationProjectionTests on disposable two-tenant Redis/Dapr proving isolated named projection rebuild and protected 4-field HTTP owner read (zero skips across 155 Server, 17 Conformance, 154 Client, 136 Architecture, 2 Chromium, and native integration checks), while keeping production product binding disabled pending EventStore 5.8 admin replay and marker-store deferrals
- **Findings:** NFR9a NFR11 Cross-Tenant Isolation and Native Derived-Store Partition Proof: Story 2.10 review deferral F30 is now resolved (2026-12-26): AssociationProjectionTranslator and AssociationProjectionHandler strip free-text CorrectionRationale to null in the metadata-only AssociationCandidateView read-model store while retaining CorrectionRationaleRedactionState, verified in AssociationProjectionTests and ChatBotProjectionFanOutEndpointsTests; Story 2.12 verified live Aspire AppHost /health/chatbot/workflows (200 OK), sidecar component isolation (chatbot-workflow-statestore, chatbot-statestore, chatbot-pubsub, no statestore), and tenant-partitioned dead-letter isolation across run-scoped tenants with cross-tenant read returning null; Story 2.3 executed NativeMailboxAssociationProjectionTests on disposable two-tenant Redis/Dapr proving isolated named projection rebuild and protected 4-field HTTP owner read (zero skips across 155 Server, 17 Conformance, 154 Client, 136 Architecture, 2 Chromium, and native integration checks), while keeping production product binding disabled pending EventStore 5.8 admin replay and marker-store deferrals.
- **Recommendations:**
  - Resolve the EventStore 5.8 admin replay and marker-store deferrals so production derived-store product bindings can be enabled and verified.
  - Execute and attach passing native-store/API negative cross-tenant isolation proof across all derived stores (candidates, evidence, files, projections, logs, and audit) on production-equivalent bindings before multi-tenant use.

### NFR49a NFR50 NFR55 Tamper-Evident Canonical Audit Completeness and Consent Metadata

- **Criterion ID:** `security-nfr49a-nfr50-nfr55-tamper-evident-canonical-audit-completeness-and-consent-metadata`
- **Status:** FAIL ❌
- **Threshold:** 100% required audit fields on durable mutations and security-sensitive non-mutating attempts; atomic hash-linked canonical audit with A6/A13 owner proof and deployment ACL/ETag fencing; consent/lawful-basis metadata recorded per policy
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/implementation-artifacts/deferred-work.md`
  - **Supports:** Open residuals DW-55 and DW-63 record that projection rebuild, audit-store fault validation, outbound trace, derived store, WORM audit, and operator alerts still bind process-local in-memory defaults rather than durable WORM/KMS production stores
- **Evidence:** `_bmad-output/initiative-chatbot/deferred-work.md`
  - **Supports:** Open Story 2.8 review deferrals F9/F59 record ChatBotAttemptRecorder drops 'system' actor class and non-human verified decision slots to 'unavailable', and F29 records auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation
- **Evidence:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md`
  - **Supports:** Gate A13 is open: Conversations append target lacks production handler/accepted mapping, Tenants/EventStore/Projects role mapping and EventStore supported-write-path/fencing evidence remain unaccepted, blocking M0 atomic canonical audit claims
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md`
  - **Supports:** Story 2.2 sanitized delegate/principalFor email addresses in AuditEnvelopeFactory, closed pre-idempotency refusal audit bypasses, and validated consent/lawful-basis metadata via MailboxIntakeConsentEvaluator with strict subject-kind validation
- **Findings:** NFR49a NFR50 NFR55 Tamper-Evident Canonical Audit Completeness and Consent Metadata: Open residuals DW-55 and DW-63 record that projection rebuild, audit-store fault validation, outbound trace, derived store, WORM audit, and operator alerts still bind process-local in-memory defaults rather than durable WORM/KMS production stores; Open Story 2.8 review deferrals F9/F59 record ChatBotAttemptRecorder drops 'system' actor class and non-human verified decision slots to 'unavailable', and F29 records auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation; Gate A13 is open: Conversations append target lacks production handler/accepted mapping, Tenants/EventStore/Projects role mapping and EventStore supported-write-path/fencing evidence remain unaccepted, blocking M0 atomic canonical audit claims; Story 2.2 sanitized delegate/principalFor email addresses in AuditEnvelopeFactory, closed pre-idempotency refusal audit bypasses, and validated consent/lawful-basis metadata via MailboxIntakeConsentEvaluator with strict subject-kind validation.
- **Recommendations:**
  - Close Gate A13 by delivering and accepting the production Conversations append handler/mapping, Tenants/EventStore/Projects role mapping, and EventStore supported-write-path with deployment ACL/ETag fencing proof.
  - Resolve DW-55 and DW-63 by replacing process-local in-memory defaults for WORM audit, audit-store fault validation, outbound trace, derived store, projection rebuild, and operator alerts with durable WORM/KMS production stores.
  - Fix Story 2.8 review deferrals F9/F59 so ChatBotAttemptRecorder preserves 'system' actor class and non-human verified decision slots rather than dropping them to 'unavailable', and fix F29 so auto-associated envelopes can be targeted by AddWorkflowResolutionAnnotation.

---

## Performance Assessment

**Domain Status:** FAIL ❌ (`0 PASS`, `3 CONCERNS`, `1 FAIL`; Risk: `HIGH`)

### NFR17a Correction Propagation Latency SLO

- **Criterion ID:** `performance-nfr17a-correction-propagation-latency-slo`
- **Status:** CONCERNS ⚠️
- **Threshold:** p95 <= 10 minutes for M0/M1 and p95 <= 60 minutes for M2 (including vector reindex); overdue items enter CorrectionDelayed with P2 incident and A11 candidate-bound burn-test proof
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md`
  - **Supports:** A11 SLO rows chatbot.correction.propagation.latency{increment=m0|m1} and {increment=m2} are unsupported (unsupported-pending-a11) with no live signal, alert route, or candidate-bound burn test
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-coordinate-complete-correction-propagation-result.md`
  - **Supports:** Story 2.11 verified 10-minute M0/M1 and 60-minute M2 CorrectionDelayed deadline transitions and P2 incident retention using controlled clocks only; production p95 correction propagation latency is explicitly recorded as NOT VERIFIED
- **Findings:** NFR17a Correction Propagation Latency SLO: A11 SLO rows chatbot.correction.propagation.latency{increment=m0|m1} and {increment=m2} are unsupported (unsupported-pending-a11) with no live signal, alert route, or candidate-bound burn test; Story 2.11 verified 10-minute M0/M1 and 60-minute M2 CorrectionDelayed deadline transitions and P2 incident retention using controlled clocks only; production p95 correction propagation latency is explicitly recorded as NOT VERIFIED.
- **Recommendations:**
  - Instrument live telemetry signals and alert routes for chatbot.correction.propagation.latency{increment=m0|m1} and {increment=m2} and complete A11 candidate-bound burn-test proof.
  - Measure production-topology p95 correction propagation latency against the <= 10 minutes (M0/M1) and <= 60 minutes (M2 including vector reindex) thresholds under live clocks.

### NFR23 NFR24 User-Facing Query Latency and Operating Baselines

- **Criterion ID:** `performance-nfr23-nfr24-user-facing-query-latency-and-operating-baselines`
- **Status:** FAIL ❌
- **Threshold:** Documented, versioned, quarterly-reviewed operating baselines; default p95 <= 2 seconds for user-facing conversation, queue, status, and audit lookups measured by synthetic checks and production APM
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/deferred-work.md`
  - **Supports:** Open Story 1.10 deferral records that source-mapped local AppHost did not reach chatbot-ui readiness and healthy-dependency status p95 through protected Server remains unmeasured
- **Evidence:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md`
  - **Supports:** A11 calibration is incomplete and all 15 SLO rows (including command execution, shared pipeline overhead, operation identity, and audit projection lag) remain unsupported with candidate not-selected
- **Findings:** NFR23 NFR24 User-Facing Query Latency and Operating Baselines: Open Story 1.10 deferral records that source-mapped local AppHost did not reach chatbot-ui readiness and healthy-dependency status p95 through protected Server remains unmeasured; A11 calibration is incomplete and all 15 SLO rows (including command execution, shared pipeline overhead, operation identity, and audit projection lag) remain unsupported with candidate not-selected.
- **Recommendations:**
  - Resolve the open Story 1.10 AppHost chatbot-ui readiness blocker and measure healthy-dependency status p95 through the protected Server.
  - Complete A11 operating baseline calibration with a selected candidate across all 15 SLO rows and implement synthetic checks plus production APM verifying p95 <= 2 seconds for user-facing conversation, queue, status, and audit lookups.

### NFR25 Ambiguous Association Candidate Generation Latency

- **Criterion ID:** `performance-nfr25-ambiguous-association-candidate-generation-latency`
- **Status:** CONCERNS ⚠️
- **Threshold:** p95 <= 10 seconds under the MVP operating baseline, or deterministic pending/manual-review status with retrievable operation identity and safe next actions
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md`
  - **Supports:** A11 SLO row chatbot.candidate.generation.latency is unsupported (unsupported-pending-a11) with no live signal provenance or candidate-bound burn-test evidence
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md`
  - **Supports:** Story 2.5 measured synthetic candidate generation at 0.205 ms p95 over 100 warm sequential runs with 2 authorized Projects and in-memory dependencies, and verified delayed pending/review fallback via authorized routing endpoint; live MVP workload p95 and A9a calibration remain unverified
- **Findings:** NFR25 Ambiguous Association Candidate Generation Latency: A11 SLO row chatbot.candidate.generation.latency is unsupported (unsupported-pending-a11) with no live signal provenance or candidate-bound burn-test evidence; Story 2.5 measured synthetic candidate generation at 0.205 ms p95 over 100 warm sequential runs with 2 authorized Projects and in-memory dependencies, and verified delayed pending/review fallback via authorized routing endpoint; live MVP workload p95 and A9a calibration remain unverified.
- **Recommendations:**
  - Measure candidate generation p95 under the calibrated MVP operating baseline and complete A9a calibration.
  - Establish live signal provenance and candidate-bound burn-test evidence for A11 SLO row chatbot.candidate.generation.latency.

### NFR30 NFR66 Backlog Isolation and Throttled Graph Performance Validation

- **Criterion ID:** `performance-nfr30-nfr66-backlog-isolation-and-throttled-graph-performance-validation`
- **Status:** CONCERNS ⚠️
- **Threshold:** Backlogs in one tenant/mailbox/project do not degrade unrelated tenants; performance validation proves mailbox backlog processing, queue usability, retry behavior, audit projection lag, and throttled Microsoft Graph behavior against documented baselines
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md`
  - **Supports:** A11 SLO rows chatbot.ingestion.latency, chatbot.mailbox.failure.rate, chatbot.retry.exhausted.rate, and chatbot.audit.projection.lag are unsupported (unsupported-pending-a11)
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-run-correction-propagation-in-the-supported-production-topol-result.md`
  - **Supports:** Story 2.12 live Scenario 6 verified poison-message dead-lettering in tenant-alpha did not block concurrent healthy tenant-beta correction workflow completion; however live canonical EventStore writes remain refused by A13 and no production-shaped backlog/throttled Graph load baseline was run
- **Findings:** NFR30 NFR66 Backlog Isolation and Throttled Graph Performance Validation: A11 SLO rows chatbot.ingestion.latency, chatbot.mailbox.failure.rate, chatbot.retry.exhausted.rate, and chatbot.audit.projection.lag are unsupported (unsupported-pending-a11); Story 2.12 live Scenario 6 verified poison-message dead-lettering in tenant-alpha did not block concurrent healthy tenant-beta correction workflow completion; however live canonical EventStore writes remain refused by A13 and no production-shaped backlog/throttled Graph load baseline was run.
- **Recommendations:**
  - Execute production-shaped mailbox backlog and throttled Microsoft Graph performance validation against documented operating baselines once A13 canonical write refusal is resolved, covering queue usability, retry behavior, and audit projection lag.
  - Attach live signal and qualification evidence for A11 SLO rows chatbot.ingestion.latency, chatbot.mailbox.failure.rate, chatbot.retry.exhausted.rate, and chatbot.audit.projection.lag.

---

## Reliability Assessment

**Domain Status:** FAIL ❌ (`0 PASS`, `4 CONCERNS`, `1 FAIL`; Risk: `HIGH`)

### NFR13 NFR13a NFR14 Idempotency Convergence and Duplicate Mailbox Suppression

- **Criterion ID:** `reliability-nfr13-nfr13a-nfr14-idempotency-convergence-and-duplicate-mailbox-suppression`
- **Status:** CONCERNS ⚠️
- **Threshold:** Lifetime-stable operation_id and decision_slot_id convergence; zero duplicate downstream messages, attachments, task intents, approvals, commands, notifications, outbound emails, or audit decisions on duplicate delivery
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/deferred-work.md`
  - **Supports:** Open Story 2.3 deferral records EventStore 5.8 DaprEventStoreDomainEventMarkerStore locks raw fingerprint before handler verification without releasing conflicting fingerprints; open F16 records CallerFingerprint raw-JSON hashing mismatches typed CanonicalEquivalenceHash on equivalent same-ID retries
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-recover-mailbox-and-association-work-without-duplicate-effec-result.md`
  - **Supports:** Story 2.13 verified RetryMailboxIntake convergence on SourceIntakeId, duplicate delivery suppression producing zero duplicate downstream artifacts across all 9 registered artifact families (ArtifactFamilyDuplicateRegistryArchitectureTests 11/11), Story 2.5 equivalent scoring idempotency with legacy receipt continuity, and immutable terminal Rejected/Failed/Skipped successor reprocessing (Server.Tests 5,132/5,132; Workers.Tests 89/89; 0 skipped)
- **Findings:** NFR13 NFR13a NFR14 Idempotency Convergence and Duplicate Mailbox Suppression: Open Story 2.3 deferral records EventStore 5.8 DaprEventStoreDomainEventMarkerStore locks raw fingerprint before handler verification without releasing conflicting fingerprints; open F16 records CallerFingerprint raw-JSON hashing mismatches typed CanonicalEquivalenceHash on equivalent same-ID retries; Story 2.13 verified RetryMailboxIntake convergence on SourceIntakeId, duplicate delivery suppression producing zero duplicate downstream artifacts across all 9 registered artifact families (ArtifactFamilyDuplicateRegistryArchitectureTests 11/11), Story 2.5 equivalent scoring idempotency with legacy receipt continuity, and immutable terminal Rejected/Failed/Skipped successor reprocessing (Server.Tests 5,132/5,132; Workers.Tests 89/89; 0 skipped).
- **Recommendations:**
  - Resolve open F16 so CallerFingerprint aligns with typed CanonicalEquivalenceHash on equivalent same-ID retries.
  - Resolve the open Story 2.3 EventStore 5.8 DaprEventStoreDomainEventMarkerStore deferral so raw fingerprints are not locked without release before handler verification on conflicting retries.

### NFR15 NFR15a NFR16 Invalid Transition Rejection Fail-Closed Atomic Audit and Freshness Guard

- **Criterion ID:** `reliability-nfr15-nfr15a-nfr16-invalid-transition-rejection-fail-closed-atomic-audit-and-freshness-guard`
- **Status:** CONCERNS ⚠️
- **Threshold:** Invalid transitions rejected deterministically with audit; every state mutation fails closed on audit/dependency/authority/contract unavailability with zero partial writes; expired or drifted evidence/authority blocks execution
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/deferred-work.md`
  - **Supports:** Story 2.10 review deferral F22 is now resolved (Story 2.11 commit 60edfbdf): GovernedOperationAggregate.Handle(StartMailboxAssociationCorrectionPropagation) validates RequiredStoreKeys against frozen.StoreKeys from the frozen CorrectionImpactManifest (supporting M2 vector-reindex and all manifest items), verified by CorrectionPropagationAggregateTests
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-coordinate-complete-correction-propagation-result.md`
  - **Supports:** Story 2.11 verified frozen complete correction-impact manifest admission, expected-revision owner receipts, source/destination AI context containment, and fail-closed missing-audit rejection across 7,415 ordinary tests and 52 browser checks (zero skips) using controlled owners while keeping A6 and A13 production gates closed
- **Findings:** NFR15 NFR15a NFR16 Invalid Transition Rejection Fail-Closed Atomic Audit and Freshness Guard: Story 2.10 review deferral F22 is now resolved (Story 2.11 commit 60edfbdf): GovernedOperationAggregate.Handle(StartMailboxAssociationCorrectionPropagation) validates RequiredStoreKeys against frozen.StoreKeys from the frozen CorrectionImpactManifest (supporting M2 vector-reindex and all manifest items), verified by CorrectionPropagationAggregateTests; Story 2.11 verified frozen complete correction-impact manifest admission, expected-revision owner receipts, source/destination AI context containment, and fail-closed missing-audit rejection across 7,415 ordinary tests and 52 browser checks (zero skips) using controlled owners while keeping A6 and A13 production gates closed.
- **Recommendations:**
  - Complete A6 and A13 production gate evidence to verify fail-closed atomic audit and invalid-transition enforcement against live production owners beyond controlled test owners.

### NFR17 NFR18 NFR19 NFR20 NFR31 Retry Profiles At-Least-Once Recovery Fairness and Graph Fault Tolerance

- **Criterion ID:** `reliability-nfr17-nfr18-nfr19-nfr20-nfr31-retry-profiles-at-least-once-recovery-fairness-and-graph-fault-tolerance`
- **Status:** CONCERNS ⚠️
- **Threshold:** Visible recoverable states; versioned Retry Profile v1 (or stricter) with typed retryability, max attempts, exponential jitter, lease expiry, and poison dead-letter; no cross-tenant starvation; tolerates Graph revocations, throttling, subscription expiry, and replays without broadening access
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-recover-mailbox-and-association-work-without-duplicate-effec-result.md`
  - **Supports:** Story 2.13 verified all 10 Graph/worker fault classes, Retry-After capping to Retry Profile v1 ceiling, 8-retry ceiling dead-lettering, mid-fetch lease expiry/contention without burning retry budget, tenant/mailbox poison quarantine isolation, and 4xx terminal classification across Workers.Tests (89/89) and Server.Tests (5,132/5,132)
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-run-correction-propagation-in-the-supported-production-topol-result.md`
  - **Supports:** Story 2.12 verified Retry Profile v1 enforcement (deterministic full-jitter backoff, fail-closed typed retryability with 0 blind retries on permanent/unknown codes, stricter-only overrides, activity lease expiry, tenant-partitioned dead-letter in Redis) and 6-scenario live Dapr 1.19.3 + Redis + Aspire restart/fairness/SLO matrix (0 skipped) over a test-scoped controlled command writer
- **Findings:** NFR17 NFR18 NFR19 NFR20 NFR31 Retry Profiles At-Least-Once Recovery Fairness and Graph Fault Tolerance: Story 2.13 verified all 10 Graph/worker fault classes, Retry-After capping to Retry Profile v1 ceiling, 8-retry ceiling dead-lettering, mid-fetch lease expiry/contention without burning retry budget, tenant/mailbox poison quarantine isolation, and 4xx terminal classification across Workers.Tests (89/89) and Server.Tests (5,132/5,132); Story 2.12 verified Retry Profile v1 enforcement (deterministic full-jitter backoff, fail-closed typed retryability with 0 blind retries on permanent/unknown codes, stricter-only overrides, activity lease expiry, tenant-partitioned dead-letter in Redis) and 6-scenario live Dapr 1.19.3 + Redis + Aspire restart/fairness/SLO matrix (0 skipped) over a test-scoped controlled command writer.
- **Recommendations:**
  - Re-run the live Dapr 1.19.3 + Redis + Aspire restart, fairness, and dead-letter matrix against the live canonical EventStore command writer once A13 opens.
  - Validate Graph revocation, throttling, subscription expiry, and replay fault classes in live hosted topology beyond in-process Workers.Tests and Server.Tests.

### NFR22 Non-AI Continuity During AI Provider Outage

- **Criterion ID:** `reliability-nfr22-non-ai-continuity-during-ai-provider-outage`
- **Status:** CONCERNS ⚠️
- **Threshold:** Deterministic association, review, approval, retry, and audit workflows remain usable during AI provider outage without live AI calls
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md`
  - **Supports:** Story 2.5 passed 273 focused scorer, orchestrator, gateway, aggregate, projection, and classifier checks (zero skips) verifying deterministic association and review routing operate without live AI calls and keep scorer/detector/risk-classifier kernels independent
- **Findings:** NFR22 Non-AI Continuity During AI Provider Outage: Story 2.5 passed 273 focused scorer, orchestrator, gateway, aggregate, projection, and classifier checks (zero skips) verifying deterministic association and review routing operate without live AI calls and keep scorer/detector/risk-classifier kernels independent.
- **Recommendations:**
  - Add end-to-end runtime outage-injection evidence proving approval, retry, and audit workflows alongside deterministic association and review routing remain usable during an active AI provider outage.

### NFR58 NFR59 Live Scoped Dependency Outage Containment and Hosted Resilience Validation

- **Criterion ID:** `reliability-nfr58-nfr59-live-scoped-dependency-outage-containment-and-hosted-resilience-validation`
- **Status:** FAIL ❌
- **Threshold:** Outage tests prove zero unrelated-tenant blocking across Graph, identity, AI provider, command execution, audit store, and attachment processing, with zero cross-tenant leakage, unauthorized/unaudited mutation, or silent loss backed by fresh exact-commit live topology evidence
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/implementation-artifacts/deferred-work.md`
  - **Supports:** Open residuals DW-8, DW-43, DW-44, DW-45, DW-47, DW-54, DW-56, DW-57, DW-58, and DW-59 document that Graph uses a simulator (not real M365), four scoped dependencies remain sandbox-contract Contained with unreachable NFR58/NFR59 failure flags, NFR41 uses sandbox self-timing, restoration ceiling is 180s, and retained bundles omit live logs/traces/metrics/state dumps
- **Evidence:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md`
  - **Supports:** No fresh hosted bundle passes the currently shipped four-job recovery gate; historical release run 33066358280 (commit 17aa94d, 2026-08-27) lacks the controlled-loss-path job, expired 2026-09-04 under the 8-day freshness rule, and has a 180s measurable ceiling
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-recover-mailbox-and-association-work-without-duplicate-effec-result.md`
  - **Supports:** Story 2.13 explicitly recorded live external Aspire/DAPR/EventStore/Graph recovery suites (Live.IntegrationTests, Recovery.Tests, RecoveryGate.Tests) as NOT VERIFIED (not executed in workspace session)
- **Evidence:** `_bmad-output/test-artifacts/nfr-assessment.md`
  - **Supports:** Historical Story 12.15 NFR audit and 2026-08-27/2026-08-28 addenda confirm run 33066358280 (commit 17aa94d) had 9 passing manifests/reports with zero deviations, but predates DW-52 controlled-loss-path, leaves 4 of 6 scoped dependencies as sandbox-contract evidence, and retains A10/NFR56/NFR57/NFR41 as provisional
- **Evidence:** `.github/workflows/release.yml`
  - **Supports:** Release workflow runs required positive-state release gate on push/dispatch using DAPR 1.19.3 and live prerequisites (run-release.py), while legacy semantic-release and StoryEvidenceGate scripts were removed pending Hexalith.CiCd adoption
- **Findings:** NFR58 NFR59 Live Scoped Dependency Outage Containment and Hosted Resilience Validation: Open residuals DW-8, DW-43, DW-44, DW-45, DW-47, DW-54, DW-56, DW-57, DW-58, and DW-59 document that Graph uses a simulator (not real M365), four scoped dependencies remain sandbox-contract Contained with unreachable NFR58/NFR59 failure flags, NFR41 uses sandbox self-timing, restoration ceiling is 180s, and retained bundles omit live logs/traces/metrics/state dumps; No fresh hosted bundle passes the currently shipped four-job recovery gate; historical release run 33066358280 (commit 17aa94d, 2026-08-27) lacks the controlled-loss-path job, expired 2026-09-04 under the 8-day freshness rule, and has a 180s measurable ceiling; Story 2.13 explicitly recorded live external Aspire/DAPR/EventStore/Graph recovery suites (Live.IntegrationTests, Recovery.Tests, RecoveryGate.Tests) as NOT VERIFIED (not executed in workspace session); Historical Story 12.15 NFR audit and 2026-08-27/2026-08-28 addenda confirm run 33066358280 (commit 17aa94d) had 9 passing manifests/reports with zero deviations, but predates DW-52 controlled-loss-path, leaves 4 of 6 scoped dependencies as sandbox-contract evidence, and retains A10/NFR56/NFR57/NFR41 as provisional; Release workflow runs required positive-state release gate on push/dispatch using DAPR 1.19.3 and live prerequisites (run-release.py), while legacy semantic-release and StoryEvidenceGate scripts were removed pending Hexalith.CiCd adoption.
- **Recommendations:**
  - Execute Live.IntegrationTests, Recovery.Tests, and RecoveryGate.Tests plus the full four-job hosted recovery gate (including the DW-52 controlled-loss-path job) on the exact Epic 2 candidate commit within the 8-day freshness window.
  - Replace sandbox-contract Contained stubs and unreachable NFR58/NFR59 failure flags across the four remaining scoped dependencies with real live fault-injection containment tests, and validate against real M365 Graph beyond the simulator (DW-8, DW-54, DW-57).
  - Attach live logs, traces, metrics, and state dumps to retained recovery bundles and resolve the 180s restoration ceiling and sandbox self-timing residuals (DW-43, DW-44, DW-45, DW-47, DW-56, DW-58, DW-59).

---

## Maintainability Assessment

**Domain Status:** FAIL ❌ (`0 PASS`, `2 CONCERNS`, `1 FAIL`; Risk: `HIGH`)

### NFR32 NFR35 NFR36 NFR70 Contract Verifiability Policy Versioning UTC Determinism and Operation Matrix

- **Criterion ID:** `maintainability-nfr32-nfr35-nfr36-nfr70-contract-verifiability-policy-versioning-utc-determinism-and-operation-matrix`
- **Status:** CONCERNS ⚠️
- **Threshold:** Contract-verifiable responses and events with stable IDs/codes across surfaces; auditable versioned policy with safe non-destructive rollback; server-side UTC time handling; explicit transition, audit, redaction, and idempotency definitions per external operation
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-govern-association-rules-and-confidence-thresholds-plan.md`
  - **Supports:** Story 2.6 passed 170 Contracts, 404 Server policy/scoring/authorization, 46 admission/gateway, and 1 EventStore ingress composition checks (zero skips) verifying closed TenantPolicySchema bounds, two-person approval, safe rollback to revision-zero defaults, and historical v1 schema readability
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-recover-mailbox-and-association-work-without-duplicate-effec-result.md`
  - **Supports:** Story 2.13 verified OpenAPI schema + NSwag generated client SHA-256 parity, RetryProfileCatalog conformance to Addendum v1 across all 5 recovery families, and fail-closed enum/catalog validation across Contracts.Tests (663/663), Client.Tests (161/161), and Conformance.Tests (263/263)
- **Findings:** NFR32 NFR35 NFR36 NFR70 Contract Verifiability Policy Versioning UTC Determinism and Operation Matrix: Story 2.6 passed 170 Contracts, 404 Server policy/scoring/authorization, 46 admission/gateway, and 1 EventStore ingress composition checks (zero skips) verifying closed TenantPolicySchema bounds, two-person approval, safe rollback to revision-zero defaults, and historical v1 schema readability; Story 2.13 verified OpenAPI schema + NSwag generated client SHA-256 parity, RetryProfileCatalog conformance to Addendum v1 across all 5 recovery families, and fail-closed enum/catalog validation across Contracts.Tests (663/663), Client.Tests (161/161), and Conformance.Tests (263/263).
- **Recommendations:**
  - Attach explicit test evidence verifying server-side UTC time handling determinism (NFR36) across Epic 2 commands, events, projections, and policy/recovery operations.
  - Attach explicit verification evidence for a complete per-external-operation matrix defining transition, audit, redaction, and idempotency rules across all Epic 2 external operations (NFR70) beyond the verified OpenAPI/NSwag parity, TenantPolicySchema, and 5 recovery families.

### NFR34 NFR37 NFR38 NFR39 NFR51 Correlation Propagation Structured Diagnostics and Audit Reconstructability

- **Criterion ID:** `maintainability-nfr34-nfr37-nfr38-nfr39-nfr51-correlation-propagation-structured-diagnostics-and-audit-reconstructability`
- **Status:** CONCERNS ⚠️
- **Threshold:** End-to-end correlation propagation across intake, association, correction, UI/API, and audit; separation of user-safe status from privileged diagnostics; actionable terminal/non-terminal state reporting and full lineage reconstructability
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-recover-mailbox-and-association-work-without-duplicate-effec-result.md`
  - **Supports:** Story 2.13 verified AuditOperationReconstructor lineage integrity, authorized OperationStatusHttpResults mapping (terminality, retry counts, predecessor/successor links, owner role, safe next actions without raw diagnostics), and real Kestrel + Chromium EN/FR WCAG 2.2 AA recovery views (Story213RecoveryStatusBrowserE2ETests + RealRenderOperationDetailE2ETests 17/17, 0 skipped)
- **Findings:** NFR34 NFR37 NFR38 NFR39 NFR51 Correlation Propagation Structured Diagnostics and Audit Reconstructability: Story 2.13 verified AuditOperationReconstructor lineage integrity, authorized OperationStatusHttpResults mapping (terminality, retry counts, predecessor/successor links, owner role, safe next actions without raw diagnostics), and real Kestrel + Chromium EN/FR WCAG 2.2 AA recovery views (Story213RecoveryStatusBrowserE2ETests + RealRenderOperationDetailE2ETests 17/17, 0 skipped).
- **Recommendations:**
  - Attach end-to-end test and runtime evidence verifying correlation propagation across intake, association, correction, UI/API, and audit boundaries (NFR34).
  - Attach verification evidence confirming privileged structured diagnostics are emitted with correlation identifiers and strictly separated from user-safe status surfaces (NFR37/NFR38) alongside the verified AuditOperationReconstructor and OperationStatusHttpResults mapping.

### NFR65 Release Build Architecture Conformance and Test Suite Quality Gate

- **Criterion ID:** `maintainability-nfr65-release-build-architecture-conformance-and-test-suite-quality-gate`
- **Status:** FAIL ❌
- **Threshold:** Zero warnings/errors on Release package build; all 11 ordinary CI test projects pass with 0 failures and 0 skips; architecture and conformance guards pass; Epic 2 test suite free of Critical rubric defects
- **Threshold Source:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-recover-mailbox-and-association-work-without-duplicate-effec-result.md`
  - **Supports:** Story 2.13 Release build succeeded with 0 warnings and 0 errors, 9 of 11 ordinary test projects passed 100%, but 6 pre-existing catalog-pin failures remain red on baseline HEAD (Architecture.Tests 145/147 on ModelContextProtocol 2.5.0 vs 2.4.0 and Hexalith.Folders Aspire.Hosting 17.0.1 vs 17.0.2; UI.Tests 835/839 on Microsoft.Playwright 1.66.1 vs 1.65.1)
- **Evidence:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-run-correction-propagation-in-the-supported-production-topol-result.md`
  - **Supports:** Story 2.12 recorded source-mapped Debug full-solution build as NOT VERIFIED due to pre-existing dirty submodule checkouts (HXW004 on references/Hexalith.Parties and references/Hexalith.Builds)
- **Evidence:** `_bmad-output/test-artifacts/test-review/test-review-epic-2.md`
  - **Supports:** Post-remediation Epic 2 test quality review (60 test files, 31,701 lines) reports 0 Critical defects (all 8 prior C5 inline-HTML stubs replaced with live Kestrel + Chromium + axe-core suites; Isolation improved to 90/100 A), 39 High (down from 48 after removing all 9 silent browser fallbacks), 24 Medium, and 14 Low findings (77 total), yielding Request Changes (improved from Block) at 0/100 (Grade F) due to remaining High findings in untouched suites
- **Evidence:** `.github/workflows/ci.yml`
  - **Supports:** CI workflow runs Release build, Python action/script unit tests, all 11 ordinary test projects, required Aspire + DAPR 1.19.3 Story 13.2 topology acceptance (zero skips), and weekly scheduled recovery validation, with no CI burn-in loop, no automated code-coverage gate, and no SAST/dependency-audit job defined
- **Findings:** NFR65 Release Build Architecture Conformance and Test Suite Quality Gate: Story 2.13 Release build succeeded with 0 warnings and 0 errors, 9 of 11 ordinary test projects passed 100%, but 6 pre-existing catalog-pin failures remain red on baseline HEAD (Architecture.Tests 145/147 on ModelContextProtocol 2.5.0 vs 2.4.0 and Hexalith.Folders Aspire.Hosting 17.0.1 vs 17.0.2; UI.Tests 835/839 on Microsoft.Playwright 1.66.1 vs 1.65.1); Story 2.12 recorded source-mapped Debug full-solution build as NOT VERIFIED due to pre-existing dirty submodule checkouts (HXW004 on references/Hexalith.Parties and references/Hexalith.Builds); Post-remediation Epic 2 test quality review (60 test files, 31,701 lines) reports 0 Critical defects (all 8 prior C5 inline-HTML stubs replaced with live Kestrel + Chromium + axe-core suites; Isolation improved to 90/100 A), 39 High (down from 48 after removing all 9 silent browser fallbacks), 24 Medium, and 14 Low findings (77 total), yielding Request Changes (improved from Block) at 0/100 (Grade F) due to remaining High findings in untouched suites; CI workflow runs Release build, Python action/script unit tests, all 11 ordinary test projects, required Aspire + DAPR 1.19.3 Story 13.2 topology acceptance (zero skips), and weekly scheduled recovery validation, with no CI burn-in loop, no automated code-coverage gate, and no SAST/dependency-audit job defined.
- **Recommendations:**
  - Commit and publish refreshed verification for the reconciled 6 baseline catalog-pin failures across Architecture.Tests (`ModelContextProtocol` 2.5.0, `Hexalith.Folders` `Aspire.Hosting` 17.0.2) and UI.Tests (`Microsoft.Playwright` 1.66.1, `xunit.v3` 4.0.4) — already verified green locally across all 11 ordinary CI test projects (7,518/7,518, 0 skipped) — so the committed baseline clears NFR65.
  - Remediate the 39 remaining High (plus 24 Medium and 14 Low) rubric defects in untouched suites identified in `test-review-epic-2.md` so the suite clears `Request Changes` (the Critical rubric defect sub-gate is now cleared with 0 Critical defects).
  - Restore clean submodule state on `references/Hexalith.Parties` and `references/Hexalith.Builds` to clear HXW004 and verify the source-mapped Debug full-solution build alongside the 0-warning/0-error Release package build.

---

## Recorded-Only NFR Criteria

These explicitly declared Epic 2 criteria fall outside the four automated Step 4 audit domains and were preserved without automated assessment.

| ID | Category | Label | Declared Threshold | Threshold Source | Assessment Mode |
| --- | --- | --- | --- | --- | --- |
| `disaster-recovery-nfr56-nfr57-disaster-recovery-rpo-rto-and-projection-rebuild` | `disaster-recovery` | NFR56 NFR57 Disaster Recovery RPO RTO and Projection Rebuild | RPO <= 15 minutes; RTO <= 4 hours; derived projection rebuild <= 4 hours without mailbox re-ingestion (provisional under A10) | `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md` | RECORDED ONLY |
| `monitorability-nfr41-nfr47-nfr48-incident-scope-detection-freshness-indicators-and-reversibility-classification` | `monitorability` | NFR41 NFR47 NFR48 Incident Scope Detection Freshness Indicators and Reversibility Classification | Incident scope/dependency recorded <= 5 minutes when monitoring is available; visible fresh/stale/expired indicators disabling approve on expired evidence; reversible/supersedable/compensating/irreversible distinction | `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md` | RECORDED ONLY |
| `accessibility-qoe-nfr60-nfr61-nfr62-nfr63-wcag-2-2-aa-keyboard-screen-reader-and-user-safe-next-actions` | `accessibility-qoe` | NFR60 NFR61 NFR62 NFR63 WCAG 2.2 AA Keyboard Screen-Reader and User-Safe Next Actions | WCAG 2.2 AA on delivered M0/M1 surfaces with automated + keyboard-only + manual screen-reader review; non-color status indicators; understandable user-safe messages and next actions without raw audit logs | `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md` | RECORDED ONLY |
| `test-data-strategy-nfr68-a9a-evaluation-dataset-governance-and-calibration-protocol` | `test-data-strategy` | NFR68 A9a Evaluation Dataset Governance and Calibration Protocol | Consented/redacted/synthetic versioned dataset >= 500 messages M0 / >= 2,000 M1, >= 30/100 per partition, <= 40% partition share, >= 20 adversarial/cycle; precision >= 95%, recall >= 90%, 95% Wilson CI, zero critical false-positives | `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md` | RECORDED ONLY |
| `data-governance-nfr52-nfr53-nfr54-data-minimization-data-class-separation-and-retention-boundaries` | `data-governance` | NFR52 NFR53 NFR54 Data Minimization Data-Class Separation and Retention Boundaries | Minimize retained email/attachment/diagnostic content; distinguish source email, metadata, attachments, derived projections, AI context, approvals, policy snapshots, logs, backups, evaluation datasets, and audit records under A6 retention boundaries | `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md` | RECORDED ONLY |
| `deployability-nfr65a-recovery-completion-evidence-integrity-and-release-pipeline` | `deployability` | NFR65a Recovery Completion Evidence Integrity and Release Pipeline | Exact candidate revision, approved evidence policy, single current-run producer, disjoint diagnostic/completion/retained channels, and independent verification of Epic 12 activation preconditions | `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md` | RECORDED ONLY |

---

## Evidence Gaps

0 unbacked-criterion evidence gaps: every one of the 17 declared automated criteria has explicit supplied implementation or qualification evidence in the canonical ledger (including explicit `NOT VERIFIED`, `unsupported-pending-a11`, and open-gate records driving the 5 FAIL and 12 CONCERNS verdicts above).

---

## Quick Wins

3 quick wins completed in local remediation (ready to commit) or immediately actionable:

1. **[DONE locally] Reconcile the 6 Pre-Existing Catalog-Pin Failures (`Hexalith.Builds` v6.24.2)** (Maintainability) - HIGH
   - Aligned `ModelContextProtocol` (`2.5.0`), `Microsoft.Playwright` (`1.66.1`), `xunit.v3` (`4.0.4`), and root-declared `references/Hexalith.Folders` (`e0d67ad9`, `Aspire.Hosting` `17.0.2`); all 11 ordinary CI test projects now pass 7,518/7,518 (0 skipped) locally. Commit and record refreshed baseline evidence to clear the committed NFR65 catalog-pin failure.
2. **[DONE locally] Fix Story 2.10 Review Deferrals F22 and F30** (Reliability / Security) - HIGH
   - Verified F22 already resolved in Story 2.11 (`60edfbdf`) and stripped raw free-text `CorrectionRationale` in `AssociationProjectionTranslator` and `AssociationProjectionHandler` (F30), with both marked resolved in `_bmad-output/initiative-chatbot/deferred-work.md`.
3. **[DONE locally] Replace the 8 Critical C5 Inline-HTML E2E Stubs with Real `LiveChatBotUiHost` Tests** (Maintainability) - CRITICAL
   - Migrated `AssociationDecisionRecordingE2ETests`, `CorrectionPropagationContractE2ETests`, and `DuplicateRetryFailureStatesE2ETests` onto `RealRenderFixture` + `LiveChatBotUiHost` + Chromium + axe-core (15/15 passing, 0 skipped), reducing `test-review-epic-2.md` Critical defects from 8 to 0 (`Request Changes`, Isolation `90/100 A`). Next quick win: clear the 39 remaining High rubric findings in untouched suites.

---

## Recommended Actions

### Immediate (Before Release / Epic 2 Closure) - CRITICAL/HIGH Priority

1. **Close Pre-Pilot Security & Data-Protection Gate A6** - CRITICAL - Multi-team - Compliance / Architecture / Parties & EventStore Owners
   - Attach the approved data-class matrix, production KMS custody, EventStore payload protection and erasure proof, backup/restore propagation, and surviving-metadata runtime evidence.
   - Validation: A6 gate record computed status transitions to `approved-current`; `TenantPolicyPersistenceGate` remains fail-closed until verified.
2. **Close Pre-Pilot Cross-Owner Contract Gate A13 and Durable WORM/Alert Bindings (DW-55, DW-63)** - CRITICAL - Multi-team - System Architect / Conversations, Folders, Projects, Tenants & EventStore Owners
   - Deliver owner-accepted append/assignment/correction/role mappings, EventStore no-write typed conflicts, supported-write-path ACL/ETag fencing, and durable WORM/alert bindings replacing process-local defaults.
   - Validation: Remove `canonical_execution_unavailable` refusal only after exact-revision live integration proof passes with zero skips.
3. **Execute Fresh Exact-Commit Live Recovery & Topology Acceptance Suites After A6/A13** - CRITICAL - 1-2 days - DevOps / Test Architect
   - `Live.IntegrationTests` (5/5) and `NativeReviewQueue.IntegrationTests` (2/2) passed locally with 0 skips; `Recovery.Tests` + `RecoveryGate.Tests` executed locally and failed closed by design at `RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync` (`503 canonical_execution_unavailable`) while A6/A13 remain open. Once A6/A13 open, run the full four-job hosted recovery gate on exact candidate HEAD (including DW-52 `controlled-loss-path`) and retain a fresh bundle.
   - Validation: Non-expired (< 8 days) hosted exact-commit bundle with 0 skipped tests and explicit residual disclosure for DW-54/DW-56/DW-57/DW-58/DW-59.
4. **Commit Catalog-Pin/E2E Remediation and Clear Remaining 39 High Test-Review Findings** - HIGH - 1-2 days - ChatBot Dev / QA
   - Commit the verified catalog-pin, F30, and live-browser E2E remediation (already 0 Critical defects and 7,518/7,518 ordinary CI tests passing locally), remediate the 39 remaining High rubric findings in untouched suites, and clear `HXW004` dirty submodules so mapped Debug and committed CI lanes pass 100%.
   - Validation: Re-run CI and `bmad-tea-test-review` with 0 Critical / 0 High findings and all 11 ordinary CI projects passing with 0 failures/skips.
5. **Establish Live Operating Baselines & A11 SLO Qualification (`NFR23`/`NFR24`/`NFR25`/`NFR17a`/`NFR66`)** - CRITICAL - 2-4 days - Operations / Performance / Test Architect
   - Measure healthy-dependency status p95 (`<= 2s`), live MVP candidate generation p95 (`<= 10s`), live correction propagation p95 (`<= 10m` M0/M1), and throttled Graph backlog behavior; bind live signals, alert routes, and burn-test results for all 15 A11 SLO rows.

### Short-term (Next Milestone) - MEDIUM Priority

1. **Resolve EventStore 5.8 Marker-Store, Admin Replay, and Absent-Stream Deferrals (Stories 2.3 & 2.6)** - HIGH - 1-2 sprints - EventStore & ChatBot Owners
   - Qualify pre-admission source checks, tenant-authorized named projection replay, and native absence vs erasure proof (`503` vs `404`).
2. **Close Open Code-Review Deferrals F9, F16, F29, F59, F60** - MEDIUM - 1 sprint - Server / Gateway Owners
   - Align `CallerFingerprint` with `CanonicalEquivalenceHash` (F16), decide standalone annotation free-text policy (F60), and address non-human attempt slot recording (F9/F59) and auto-associated annotation targeting (F29).
3. **Add CI Burn-In Loop, Automated Coverage Thresholds, and Dependency Vulnerability Scanning** - MEDIUM - 1 sprint - DevOps / Platform
   - Extend `.github/workflows/ci.yml` with changed-test burn-in iterations, coverage reporting, and NuGet/GitHub dependency vulnerability checks.

### Long-term (Backlog) - LOW Priority

1. **Qualify Production-Shaped Pre-Production Drills (DW-54, DW-56, DW-57, DW-58, DW-59)** - MEDIUM - Release Engineering / Operations
   - Replace Graph simulator with real M365 test-tenant drill, run multi-replica AKS fault control, execute full-window 4-hour RTO/rebuild drill, and retain OTLP traces/metrics/state dumps alongside TRX artifacts.

---

## Monitoring Hooks

5 monitoring hooks recommended to detect issues before failures:

### Performance Monitoring

- [ ] OpenTelemetry latency histograms for `chatbot.command.execution.latency`, `chatbot.candidate.generation.latency`, and `chatbot.correction.propagation.latency` bound to A11 error budgets
  - **Owner:** Operations / Performance
  - **Deadline:** Before A11-M1/M2 qualification
- [ ] Synthetic p95 probe for user-facing association review and operation status routes (`<= 2s` p95)
  - **Owner:** DevOps / QA
  - **Deadline:** Before pilot onboarding

### Security Monitoring

- [ ] Continuous cross-tenant isolation probe and canonical audit-chain fork/checkpoint verification alert (`<= 5 min` P1 alert)
  - **Owner:** Security / Audit Owner
  - **Deadline:** Before A6/A13 activation

### Reliability Monitoring

- [ ] Live `CorrectionPropagationSloMonitor` P2 alert delivery sink bound to durable operator alerting (replacing process-local DW-63 default)
  - **Owner:** Platform Reliability
  - **Deadline:** Before M1/M2 live correction activation

### Alerting Thresholds

- [ ] Notify DevOps/Test Architect when hosted recovery evidence exceeds 7 days age (prior to 8-day expiry) or when any ordinary CI lane fails/skips
  - **Owner:** DevOps / Test Architect
  - **Deadline:** Before Epic 2 closure

---

## Fail-Fast Mechanisms

4 fail-fast mechanisms verified or recommended:

### Circuit Breakers (Reliability)

- [ ] Keep `EventStore__OwnerCommandRefusals__Domains__chatbot=canonical_execution_unavailable` enforced until A13 owner acceptance and durable WORM bindings pass live proof
  - **Owner:** System Architect
  - **Estimated Effort:** Active guardrail (retain)

### Rate Limiting (Performance)

- [ ] Enforce per-tenant mailbox/Graph throttling backpressure with Retry Profile v1 ceilings and circuit breakers validated under load (`NFR29`/`NFR66`)
  - **Owner:** Workers / Performance Owner
  - **Estimated Effort:** 2-3 days

### Validation Gates (Security)

- [ ] Retain fail-closed `TenantPolicyPersistenceGate` and pre-admission A6/A13 guards blocking production writes without `approved-current` gate records
  - **Owner:** Security / Compliance
  - **Estimated Effort:** Active guardrail (retain)

### Coverage/Duplication Gates (Maintainability)

- [ ] Enforce `bmad-tea-test-review` zero-Critical CI gate (`C5` stub ban) and zero catalog-pin drift across all 11 ordinary test projects before merge
  - **Owner:** DevOps / QA
  - **Estimated Effort:** 1 day

---

## Findings Summary

**Based on ADR Quality Readiness Checklist (8 categories, 29 criteria).**

| Category | Criteria Met | PASS | CONCERNS | FAIL | Overall Status |
| --- | --- | --- | --- | --- | --- |
| 1. Testability & Automation | 2/4 | 2 | 1 | 1 | FAIL ❌ |
| 2. Test Data Strategy | 2/3 | 2 | 1 | 0 | CONCERNS ⚠️ |
| 3. Scalability & Availability | 1/4 | 1 | 2 | 1 | FAIL ❌ |
| 4. Disaster Recovery | 0/3 | 0 | 1 | 2 | FAIL ❌ |
| 5. Security | 1/4 | 1 | 1 | 2 | FAIL ❌ |
| 6. Monitorability, Debuggability & Manageability | 2/4 | 2 | 2 | 0 | CONCERNS ⚠️ |
| 7. QoS & QoE | 1/4 | 1 | 2 | 1 | FAIL ❌ |
| 8. Deployability | 1/3 | 1 | 2 | 0 | CONCERNS ⚠️ |
| **Total** | **10/29** | **10** | **12** | **7** | **FAIL ❌** |

**Criteria Met Scoring:** 10/29 (34%) — Significant gaps (< 20/29).

---

## Gate YAML Snippet

```yaml
nfr_assessment:
  date: '2026-12-26'
  story_id: 'epic-2'
  feature_name: 'Epic 2: Email Intake, Association & Production Correction'
  adr_checklist_score: '10/29'
  categories:
    testability_automation: 'FAIL'
    test_data_strategy: 'CONCERNS'
    scalability_availability: 'FAIL'
    disaster_recovery: 'FAIL'
    security: 'FAIL'
    monitorability: 'CONCERNS'
    qos_qoe: 'FAIL'
    deployability: 'CONCERNS'
  audited_domains:
    security: 'FAIL'
    performance: 'FAIL'
    reliability: 'FAIL'
    maintainability: 'FAIL'
  overall_status: 'FAIL'
  critical_issues: 5
  high_priority_issues: 12
  medium_priority_issues: 0
  concerns: 12
  blockers: true
  quick_wins: 3
  evidence_gaps: 0
  recommendations:
    - 'Close open pre-pilot security/data-protection gate A6 and cross-owner execution/atomic-audit gate A13 (plus DW-55/DW-63 durable bindings) before claiming Epic 2 production readiness.'
    - 'Once A6/A13 permit canonical writes, execute fresh exact-commit hosted Recovery.Tests and RecoveryGate.Tests (5/5 Live.IntegrationTests already passed locally) and qualify A11 operating baselines/SLOs.'
    - 'Commit the verified catalog-pin/F30/live-E2E remediation (0 Critical test-review defects, 7,518/7,518 ordinary CI tests passing locally) and clear the 39 remaining High test-review findings in untouched suites.'
```

---

## Related Artifacts

- **Epic Spec:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md`
- **Tickets Manifest:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml`
- **PRD & Addendum:** `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md`, `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md`
- **Test Design:** None present under `_bmad-output/test-artifacts/test-design/` or `_bmad-output/test-artifacts/`
- **Evidence Sources:**
  - Test Quality Review: `_bmad-output/test-artifacts/test-review/test-review-epic-2.md`
  - Qualification Evidence: `_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md`
  - Historical Live Recovery Audit: `_bmad-output/test-artifacts/nfr-assessment.md`
  - Deferred Work Ledgers: `_bmad-output/initiative-chatbot/deferred-work.md`, `_bmad-output/implementation-artifacts/deferred-work.md`
  - Story Verification Records: Stories 2.1–2.13 plans/results under `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/`
  - CI / Release Workflows: `.github/workflows/ci.yml`, `.github/workflows/release.yml`

---

## Recommendations Summary

**Release Blocker:** All 4 automated NFR domains (`security`, `performance`, `reliability`, `maintainability`) remain **FAIL** (`5 FAIL`, `12 CONCERNS`, `0 PASS`). Open pre-pilot gates A6/A13, uncalibrated A11 SLOs, fail-closed `Recovery.Tests`/`RecoveryGate.Tests` (`503 canonical_execution_unavailable` while A6/A13 remain open), and the committed baseline catalog-pin record (already fixed and verified 7,518/7,518 locally alongside 0 Critical test-review defects) block Epic 2 production sign-off.

**High Priority:** Commit the verified local remediation (0 Critical `C5` stubs, F22/F30 resolved, 6 catalog-pin fixes), remediate the 39 remaining High rubric defects in untouched suites, resolve open Story 2.3/2.4/2.6/2.8 deferrals (EventStore 5.8 marker lock & admin replay, absent-stream 503, F9/F16/F29/F59), and execute live MVP workload p95 and AI-outage continuity verification.

**Medium Priority:** Add CI burn-in, automated coverage reporting, and dependency vulnerability scanning to `.github/workflows/ci.yml`, and progress DW-54/DW-56/DW-57/DW-58/DW-59 pre-production drills.

**Next Steps:** Run `bmad-tea-trace` (Phase 1 + Phase 2) to update the Epic 2 requirement-level traceability matrix and deterministic quality gate decision (`epic-chatbot--e2`).

---

## Sign-Off

**NFR Evidence Audit:**

- Overall Status: FAIL ❌
- Critical Issues: 5
- High Priority Issues: 12
- Concerns: 12
- Evidence Gaps: 0

**Gate Status:** FAIL ❌

**Next Actions:**

- Close open external gates A6, A13, A9a, and A11, commit the verified local catalog-pin/F30/live-E2E remediation, and execute fresh hosted four-job recovery validation before closing Epic 2 for production/M0/M2 claims.

**Generated:** 2026-12-26
**Workflow:** testarch-nfr v5.0
