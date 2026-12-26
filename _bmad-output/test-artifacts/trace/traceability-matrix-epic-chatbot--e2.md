---
runScope: epic
runKey: epic-chatbot--e2
targetType: epic
targetId: chatbot--e2
targetLabel: 'Epic 2: Email Intake, Association & Production Correction'
workflowStatus: completed
stepsCompleted:
- step-01-load-context
- step-02-discover-tests
- step-03-map-criteria
- step-04-analyze-gaps
- step-05-gate-decision
lastStep: step-05-gate-decision
lastSaved: '2026-12-26'
workflowType: testarch-trace
coverageBasis: acceptance_criteria
oracleConfidence: high
oracleResolutionMode: formal_requirements
externalPointerStatus: not_used
collectionStatus: COLLECTED
sourceSha: 1058a09e921a854a465e5bf8ce4fc28d3ae800bf
tempCoverageMatrixPath: /tmp/tea-trace-coverage-matrix-epic-chatbot--e2-2026-12-26T20-30-00-000Z.json
oracleGranularity: requirements
oracleSources:
- _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md
- _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml
- _bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md
- _bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md
- _bmad-output/test-artifacts/nfr/nfr-assessment-epic-2.md
- _bmad-output/test-artifacts/test-review/test-review-epic-2.md
inputDocuments:
- .agents/skills/bmod-tea/knowledge/test-priorities-matrix.md
- .agents/skills/bmod-tea/knowledge/risk-governance.md
- .agents/skills/bmod-tea/knowledge/probability-impact.md
- .agents/skills/bmod-tea/knowledge/test-quality.md
- .agents/skills/bmod-tea/knowledge/selective-testing.md
- _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md
- _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml
- _bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md
- _bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md
- _bmad-output/test-artifacts/nfr/nfr-assessment-epic-2.md
- _bmad-output/test-artifacts/test-review/test-review-epic-2.md
criterionLedger:
- id: chatbot--e2-s1--AC-1
  localId: AC-1
  story: chatbot--e2-s1
  name: 'R18/NFR35: WHEN `GrantChatBotAdminRole`, `ConfigureMailboxSource`, `UpdateTenantPolicy`, or `GrantServiceClientPermission` runs in production while A6 or A13 is open, existing `TenantPolicyPersistenceGate` and `ChatBotAdmissionEvidenceValidator` fail-closed refusals shall remain active and unweakened.'
  text: 'R18/NFR35: WHEN `GrantChatBotAdminRole`, `ConfigureMailboxSource`, `UpdateTenantPolicy`, or `GrantServiceClientPermission` runs in production while A6 or A13 is open, existing `TenantPolicyPersistenceGate` and `ChatBotAdmissionEvidenceValidator` fail-closed refusals shall remain active and unweakened.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-provision-a-governed-mailbox-source-and-ingestion-client-plan.md:87
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R18
  validLinks:
  - R18
  invalidLinks: []
  exception: none
- id: chatbot--e2-s1--AC-2
  localId: AC-2
  story: chatbot--e2-s1
  name: 'R18/R19/NFR4: WHEN any Story 2.1 command, grant, degradation decision, or audit envelope is serialized or returned, the system shall emit metadata-only tokens with zero raw secrets, bearer tokens, email bodies, or `@`-bearing PII.'
  text: 'R18/R19/NFR4: WHEN any Story 2.1 command, grant, degradation decision, or audit envelope is serialized or returned, the system shall emit metadata-only tokens with zero raw secrets, bearer tokens, email bodies, or `@`-bearing PII.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-provision-a-governed-mailbox-source-and-ingestion-client-plan.md:88
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R18
  - R19
  validLinks:
  - R18
  - R19
  invalidLinks: []
  exception: none
- id: chatbot--e2-s1--AC-3
  localId: AC-3
  story: chatbot--e2-s1
  name: 'R18/R19/ARCH-11: WHEN the solution builds in Release package mode and runs the Architecture, Contracts, Client, Server, Workers, and Conformance lanes plus `RecoveryMailboxOwnerProvisionerTests`, all tests shall pass with 0 warnings and 0 skipped tests.'
  text: 'R18/R19/ARCH-11: WHEN the solution builds in Release package mode and runs the Architecture, Contracts, Client, Server, Workers, and Conformance lanes plus `RecoveryMailboxOwnerProvisionerTests`, all tests shall pass with 0 warnings and 0 skipped tests.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-provision-a-governed-mailbox-source-and-ingestion-client-plan.md:89
  priority: P1
  priorityBasis: inferred
  declaredLinks:
  - R18
  - R19
  validLinks:
  - R18
  - R19
  invalidLinks: []
  exception: none
- id: chatbot--e2-s2--AC-1
  localId: AC-1
  story: chatbot--e2-s2
  name: 'R1, R2: WHEN `CaptureMailboxMessageIntake` is admitted, the system shall store a write-once source record with server-UTC `CapturedAtUtc`, provider/thread/participant/timestamp/attachment/provenance metadata, and zero inferred Project association.'
  text: 'R1, R2: WHEN `CaptureMailboxMessageIntake` is admitted, the system shall store a write-once source record with server-UTC `CapturedAtUtc`, provider/thread/participant/timestamp/attachment/provenance metadata, and zero inferred Project association.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:86
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R1
  - R2
  validLinks:
  - R1
  - R2
  invalidLinks: []
  exception: none
- id: chatbot--e2-s2--AC-2
  localId: AC-2
  story: chatbot--e2-s2
  name: 'R1, R2: WHEN provider authenticity and sender headers are parsed, the system shall retain passthrough DMARC/DKIM/SPF verdicts (`provider-supplied-unverified`), finite header discrepancy/review codes, and delegate/`principal_for` + external-sender evidence without claiming independent re-verification.'
  text: 'R1, R2: WHEN provider authenticity and sender headers are parsed, the system shall retain passthrough DMARC/DKIM/SPF verdicts (`provider-supplied-unverified`), finite header discrepancy/review codes, and delegate/`principal_for` + external-sender evidence without claiming independent re-verification.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:87
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R1
  - R2
  validLinks:
  - R1
  - R2
  invalidLinks: []
  exception: none
- id: chatbot--e2-s2--AC-3
  localId: AC-3
  story: chatbot--e2-s2
  name: 'R20: WHEN consent or lawful basis is required by tenant policy, the system shall record basis, purpose, policy version, retention class, and evidence reference before protected persistence, and block missing basis fail-closed while preserving safe diagnostics.'
  text: 'R20: WHEN consent or lawful basis is required by tenant policy, the system shall record basis, purpose, policy version, retention class, and evidence reference before protected persistence, and block missing basis fail-closed while preserving safe diagnostics.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:88
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R20
  validLinks:
  - R20
  invalidLinks: []
  exception: none
- id: chatbot--e2-s2--AC-4
  localId: AC-4
  story: chatbot--e2-s2
  name: 'R2, R10: WHEN source fields are stored under A6 governance, the system shall bind approved `DataClassInventoryCatalog.Published` controls (retention, legal hold, redaction, export/delete, surviving metadata), fail closed if unapproved, and emit zero plaintext or `@` across logs, errors, and audit artifacts.'
  text: 'R2, R10: WHEN source fields are stored under A6 governance, the system shall bind approved `DataClassInventoryCatalog.Published` controls (retention, legal hold, redaction, export/delete, surviving metadata), fail closed if unapproved, and emit zero plaintext or `@` across logs, errors, and audit artifacts.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:89
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R2
  - R10
  validLinks:
  - R2
  - R10
  invalidLinks: []
  exception: none
- id: chatbot--e2-s2--AC-5
  localId: AC-5
  story: chatbot--e2-s2
  name: 'R24: WHEN duplicate `tenant + mailbox + provider message/event identity` arrives, equivalent content shall return the single stored outcome with zero duplicate artifacts or capture audit decisions, and differing content shall fail closed with `idempotency_conflict_message_intake`.'
  text: 'R24: WHEN duplicate `tenant + mailbox + provider message/event identity` arrives, equivalent content shall return the single stored outcome with zero duplicate artifacts or capture audit decisions, and differing content shall fail closed with `idempotency_conflict_message_intake`.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:90
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R24
  validLinks:
  - R24
  invalidLinks: []
  exception: none
- id: chatbot--e2-s2--AC-6
  localId: AC-6
  story: chatbot--e2-s2
  name: 'R1, R10: WHEN capture prerequisites fail or captured items enter rejected/deferred/failed/skipped/quarantined/review states, the system shall classify failures into `Retryable`/`Review`/`Quarantined`/`Terminal` with safe recovery metadata and preserve the intact immutable source record for authorized same-tenant inspection only.'
  text: 'R1, R10: WHEN capture prerequisites fail or captured items enter rejected/deferred/failed/skipped/quarantined/review states, the system shall classify failures into `Retryable`/`Review`/`Quarantined`/`Terminal` with safe recovery metadata and preserve the intact immutable source record for authorized same-tenant inspection only.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:91
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R1
  - R10
  validLinks:
  - R1
  - R10
  invalidLinks: []
  exception: none
- id: chatbot--e2-s3--AC-1
  localId: AC-1
  story: chatbot--e2-s3
  name: R10. When rebuilding or projecting, canonical capture history and retained source fields shall remain unchanged.
  text: R10. When rebuilding or projecting, canonical capture history and retained source fields shall remain unchanged.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-separate-immutable-mail-sources-from-rebuildable-projections-plan.md:74
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R10
  validLinks:
  - R10
  invalidLinks: []
  exception: none
- id: chatbot--e2-s3--AC-2
  localId: AC-2
  story: chatbot--e2-s3
  name: R27. When exact-candidate proof is absent, live qualification shall remain blocked even if disposable qualification tests pass.
  text: R27. When exact-candidate proof is absent, live qualification shall remain blocked even if disposable qualification tests pass.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-separate-immutable-mail-sources-from-rebuildable-projections-plan.md:75
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R27
  validLinks:
  - R27
  invalidLinks: []
  exception: none
- id: chatbot--e2-s4--AC-1
  localId: AC-1
  story: chatbot--e2-s4
  name: R13–R17. When the same logical IDs are presented from two tenants, native and API tests shall expose only the owner tenant's authorized records and shall retain safe correlation on denials.
  text: R13–R17. When the same logical IDs are presented from two tenants, native and API tests shall expose only the owner tenant's authorized records and shall retain safe correlation on denials.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-participants-and-contain-unresolved-actors-plan.md:68
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R13
  - R14
  - R15
  - R16
  - R17
  validLinks:
  - R13
  - R14
  - R15
  - R16
  - R17
  invalidLinks: []
  exception: none
- id: chatbot--e2-s4--AC-2
  localId: AC-2
  story: chatbot--e2-s4
  name: R13, R16. When exact owner proof or gate approval is absent, disposable positive fixtures shall not enable product persistence, resolution or new reader scope.
  text: R13, R16. When exact owner proof or gate approval is absent, disposable positive fixtures shall not enable product persistence, resolution or new reader scope.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-participants-and-contain-unresolved-actors-plan.md:69
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R13
  - R16
  validLinks:
  - R13
  - R16
  invalidLinks: []
  exception: none
- id: chatbot--e2-s5--AC-1
  localId: AC-1
  story: chatbot--e2-s5
  name: R3, R11. When live AI is disabled or unavailable, deterministic scoring and the admitted review path shall work without an AI call.
  text: R3, R11. When live AI is disabled or unavailable, deterministic scoring and the admitted review path shall work without an AI call.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md:66
  priority: P1
  priorityBasis: inferred
  declaredLinks:
  - R3
  - R11
  validLinks:
  - R3
  - R11
  invalidLinks: []
  exception: none
- id: chatbot--e2-s5--AC-2
  localId: AC-2
  story: chatbot--e2-s5
  name: R3, R11. When the classifier fixtures run, association, task intent and action risk shall use separate implementations, versions, score spaces and fixture data.
  text: R3, R11. When the classifier fixtures run, association, task intent and action risk shall use separate implementations, versions, score spaces and fixture data.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md:67
  priority: P1
  priorityBasis: inferred
  declaredLinks:
  - R3
  - R11
  validLinks:
  - R3
  - R11
  invalidLinks: []
  exception: none
- id: chatbot--e2-s5--AC-3
  localId: AC-3
  story: chatbot--e2-s5
  name: R3, R11, R16. When candidate generation is measured, record p95 against the ten-second target and identify the workload. Verify the review fallback with a stable identity and next action under simulated delay. Live MVP workload and A9a calibration evidence remain gated on owner qualification.
  text: R3, R11, R16. When candidate generation is measured, record p95 against the ten-second target and identify the workload. Verify the review fallback with a stable identity and next action under simulated delay. Live MVP workload and A9a calibration evidence remain gated on owner qualification.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md:68
  priority: P1
  priorityBasis: inferred
  declaredLinks:
  - R3
  - R11
  - R16
  validLinks:
  - R3
  - R11
  - R16
  invalidLinks: []
  exception: none
- id: chatbot--e2-s6--verify
  localId: verify
  story: chatbot--e2-s6
  name: '`association.t-high` defaults to `0.90` and `association.t-low` defaults to `0.60`. Verify all remaining scenarios below.'
  text: '`association.t-high` defaults to `0.90` and `association.t-low` defaults to `0.60`. Verify all remaining scenarios below.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:336
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R9
  validLinks:
  - R9
  invalidLinks: []
  exception: none
- id: chatbot--e2-s7--verify
  localId: verify
  story: chatbot--e2-s7
  name: The message may transition from `Received` or `Proposed` to `Associated` for that candidate. Verify all remaining scenarios below.
  text: The message may transition from `Received` or `Proposed` to `Associated` for that candidate. Verify all remaining scenarios below.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:393
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R3
  - R4
  - R8
  - R10
  - R11
  - R16
  validLinks:
  - R3
  - R4
  - R8
  - R10
  - R11
  - R16
  invalidLinks: []
  exception: none
- id: chatbot--e2-s8--verify
  localId: verify
  story: chatbot--e2-s8
  name: The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
  text: The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:465
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R5
  - R6
  - R8
  - R10
  - R11
  - R21
  - R22
  validLinks:
  - R5
  - R6
  - R8
  - R10
  - R11
  - R21
  - R22
  invalidLinks: []
  exception: none
- id: chatbot--e2-s9--AC-1
  localId: AC-1
  story: chatbot--e2-s9
  name: 'R4, R5, R11, R12, R16: WHEN live `/association-review/{id}` runs in Chromium + Kestrel across loading, empty, all decisions (`Confirm`, `Reject all`, `Defer`, `Resume`, `Skip`), unauthorized/redacted, degraded, conflict, retryable/quarantined, terminal, freshness transition, keyboard, 200%/400% zoom, phone/tablet/desktop, light/dark/forced-colors, reduced-motion, and EN/FR, the system shall pass WCAG 2.2 AA (axe-core), `.fluent-layout` grid, and Fluent/FrontComposer checks with zero skips.'
  text: 'R4, R5, R11, R12, R16: WHEN live `/association-review/{id}` runs in Chromium + Kestrel across loading, empty, all decisions (`Confirm`, `Reject all`, `Defer`, `Resume`, `Skip`), unauthorized/redacted, degraded, conflict, retryable/quarantined, terminal, freshness transition, keyboard, 200%/400% zoom, phone/tablet/desktop, light/dark/forced-colors, reduced-motion, and EN/FR, the system shall pass WCAG 2.2 AA (axe-core), `.fluent-layout` grid, and Fluent/FrontComposer checks with zero skips.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-ambiguous-association-in-the-live-review-surface-plan.md:76
  priority: P1
  priorityBasis: inferred
  declaredLinks:
  - R4
  - R5
  - R11
  - R12
  - R16
  validLinks:
  - R4
  - R5
  - R11
  - R12
  - R16
  invalidLinks: []
  exception: none
- id: chatbot--e2-s9--AC-2
  localId: AC-2
  story: chatbot--e2-s9
  name: 'R6, R10, R16: WHEN an authorized human reads a revision-zero `Received` intake via `IChatBotClient` before an association stream exists and submits `SkipEmailAssociation`, the Server shall expose immutable capture proof only when `MailboxAssociationContext` is authorized and `Current`, and validate command authority/capture proof independently of the view.'
  text: 'R6, R10, R16: WHEN an authorized human reads a revision-zero `Received` intake via `IChatBotClient` before an association stream exists and submits `SkipEmailAssociation`, the Server shall expose immutable capture proof only when `MailboxAssociationContext` is authorized and `Current`, and validate command authority/capture proof independently of the view.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-ambiguous-association-in-the-live-review-surface-plan.md:77
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R6
  - R10
  - R16
  validLinks:
  - R6
  - R10
  - R16
  invalidLinks: []
  exception: none
- id: chatbot--e2-s9--AC-3
  localId: AC-3
  story: chatbot--e2-s9
  name: 'R5, R6, R16, R26: WHEN F1 (authority denial), F2 (leave & re-enter), F4 (timeout/degraded submit), F7 (double confirm), or F10 (multiline rationale replay) occur, the system shall clear private state, reauthorize, reconcile, deduplicate, and preserve `\n` byte-identically under automated unit and Chromium tests.'
  text: 'R5, R6, R16, R26: WHEN F1 (authority denial), F2 (leave & re-enter), F4 (timeout/degraded submit), F7 (double confirm), or F10 (multiline rationale replay) occur, the system shall clear private state, reauthorize, reconcile, deduplicate, and preserve `\n` byte-identically under automated unit and Chromium tests.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-ambiguous-association-in-the-live-review-surface-plan.md:78
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R5
  - R6
  - R16
  - R26
  validLinks:
  - R5
  - R6
  - R16
  - R26
  invalidLinks: []
  exception: none
- id: chatbot--e2-s10--AC-1
  localId: AC-1
  story: chatbot--e2-s10
  name: 'R7, R8, R23 (FR7, FR8, FR63, FR90): WHEN an authorized Project owner submits `CorrectEmailProjectAssociation` with target, rationale, evidence, `operation_id`, `decisionSlotId`, and `expectedRevision`, the system shall validate current tenant, workflow, intake, source/target Project authority, policy, source, evidence, and reversibility through `CommandGateway`, deny invalid/stale/unauthorized/unsupported/irreversible attempts before state change with a safe reason, and commit an immutable superseding correction entering `Correcting` with distinct predecessor/successor identity while leaving original source and prior decisions unchanged.'
  text: 'R7, R8, R23 (FR7, FR8, FR63, FR90): WHEN an authorized Project owner submits `CorrectEmailProjectAssociation` with target, rationale, evidence, `operation_id`, `decisionSlotId`, and `expectedRevision`, the system shall validate current tenant, workflow, intake, source/target Project authority, policy, source, evidence, and reversibility through `CommandGateway`, deny invalid/stale/unauthorized/unsupported/irreversible attempts before state change with a safe reason, and commit an immutable superseding correction entering `Correcting` with distinct predecessor/successor identity while leaving original source and prior decisions unchanged.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:90
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R7
  - R8
  - R23
  validLinks:
  - R7
  - R8
  - R23
  invalidLinks: []
  exception: none
- id: chatbot--e2-s10--AC-2
  localId: AC-2
  story: chatbot--e2-s10
  name: 'R8, R23 (FR90, NFR15): WHEN concurrent corrections or competing workflow decisions target the same `expectedRevision` or `decisionSlotId`, the system shall commit the first winner, return the stored outcome for equivalent duplicates, reject competing attempts with a typed 409 conflict, and never produce two current associations or mutate history.'
  text: 'R8, R23 (FR90, NFR15): WHEN concurrent corrections or competing workflow decisions target the same `expectedRevision` or `decisionSlotId`, the system shall commit the first winner, return the stored outcome for equivalent duplicates, reject competing attempts with a typed 409 conflict, and never produce two current associations or mutate history.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:91
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R8
  - R23
  validLinks:
  - R8
  - R23
  invalidLinks: []
  exception: none
- id: chatbot--e2-s10--AC-3
  localId: AC-3
  story: chatbot--e2-s10
  name: 'R7, R21 (ARCH-25, NFR16, NFR17): WHILE an association is in `Correcting`, the system shall block authoritative use, AI context packaging/proposals/execution, task conversions, outbound communication, and governed boundary effects and mark permitted Project-context and file views stale until all required stores acknowledge the corrected source version.'
  text: 'R7, R21 (ARCH-25, NFR16, NFR17): WHILE an association is in `Correcting`, the system shall block authoritative use, AI context packaging/proposals/execution, task conversions, outbound communication, and governed boundary effects and mark permitted Project-context and file views stale until all required stores acknowledge the corrected source version.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:92
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R7
  - R21
  validLinks:
  - R7
  - R21
  invalidLinks: []
  exception: none
- id: chatbot--e2-s10--AC-4
  localId: AC-4
  story: chatbot--e2-s10
  name: 'R29 (FR96, ARCH-18, ARCH-30): WHEN tenant policy enables M1 correction-derived evidence and a calibrated, authorized, redacted correction signal is recorded, the system shall store it separately versioned from M0 signals with full provenance and expose its exact score contribution; WHEN disabled, stale, unauthorized, unexplained, uncalibrated, or conflicting with deterministic evidence, the system shall apply zero influence, block silent auto-association, and emit a typed explainable reason.'
  text: 'R29 (FR96, ARCH-18, ARCH-30): WHEN tenant policy enables M1 correction-derived evidence and a calibrated, authorized, redacted correction signal is recorded, the system shall store it separately versioned from M0 signals with full provenance and expose its exact score contribution; WHEN disabled, stale, unauthorized, unexplained, uncalibrated, or conflicting with deterministic evidence, the system shall apply zero influence, block silent auto-association, and emit a typed explainable reason.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:93
  priority: P1
  priorityBasis: inferred
  declaredLinks:
  - R29
  validLinks:
  - R29
  invalidLinks: []
  exception: none
- id: chatbot--e2-s10--AC-5
  localId: AC-5
  story: chatbot--e2-s10
  name: 'R7, R21, R23 (NFR47, NFR48, NFR60, NFR70, UX-DR34, UX-DR47, UX-DR59): WHEN the live S2 correction entry surface handles eligibility, validation, stale revision, permission denial, uncertain timeout, or accepted `Correcting`, the system shall preserve source evidence and valid drafts, focus linked error summaries, display predecessor/successor identity and safe next action without implying propagation completion, and pass EN/FR keyboard and axe-core checks on live Kestrel + Chromium.'
  text: 'R7, R21, R23 (NFR47, NFR48, NFR60, NFR70, UX-DR34, UX-DR47, UX-DR59): WHEN the live S2 correction entry surface handles eligibility, validation, stale revision, permission denial, uncertain timeout, or accepted `Correcting`, the system shall preserve source evidence and valid drafts, focus linked error summaries, display predecessor/successor identity and safe next action without implying propagation completion, and pass EN/FR keyboard and axe-core checks on live Kestrel + Chromium.'
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:94
  priority: P1
  priorityBasis: inferred
  declaredLinks:
  - R7
  - R21
  - R23
  validLinks:
  - R7
  - R21
  - R23
  invalidLinks: []
  exception: none
- id: chatbot--e2-s11--verify
  localId: verify
  story: chatbot--e2-s11
  name: The aggregate freezes a complete versioned impact manifest covering every affected ChatBot store, Conversations/Folders record, approved or executed action, appended message, converted intent, sent mail, external or tool effect, and file disclosure. Verify all remaining scenarios below.
  text: The aggregate freezes a complete versioned impact manifest covering every affected ChatBot store, Conversations/Folders record, approved or executed action, appended message, converted intent, sent mail, external or tool effect, and file disclosure. Verify all remaining scenarios below.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:647
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R7
  - R8
  - R21
  - R26
  - R28
  validLinks:
  - R7
  - R8
  - R21
  - R26
  - R28
  invalidLinks: []
  exception: none
- id: chatbot--e2-s12--verify
  localId: verify
  story: chatbot--e2-s12
  name: The Dapr Workflow runtime is explicitly registered, health-checked, and wired to the tenant-partitioned `chatbot-workflow-statestore`, required pub/sub, EventStore writer, and ChatBot-owned store adapters. Verify all remaining scenarios below.
  text: The Dapr Workflow runtime is explicitly registered, health-checked, and wired to the tenant-partitioned `chatbot-workflow-statestore`, required pub/sub, EventStore writer, and ChatBot-owned store adapters. Verify all remaining scenarios below.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:704
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R26
  - R28
  validLinks:
  - R26
  - R28
  invalidLinks: []
  exception: none
- id: chatbot--e2-s13--verify
  localId: verify
  story: chatbot--e2-s13
  name: It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
  text: It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:766
  priority: P0
  priorityBasis: inferred
  declaredLinks:
  - R8
  - R10
  - R14
  - R21
  - R24
  - R25
  - R26
  validLinks:
  - R8
  - R10
  - R14
  - R21
  - R24
  - R25
  - R26
  invalidLinks: []
  exception: none
oracleLedger:
- id: chatbot--e2--R1
  kind: requirement
  requirement: The system can capture authorized mailbox events as project collaboration inputs.
  parent: parent R1
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:25
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s2--AC-1
  - chatbot--e2-s2--AC-2
  - chatbot--e2-s2--AC-6
  missingBehaviors: []
- id: chatbot--e2--R2
  kind: requirement
  requirement: The system can preserve source email identity, thread identity, mailbox identity, sender, recipients, timestamps, and attachment references.
  parent: parent R2
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:26
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s2--AC-1
  - chatbot--e2-s2--AC-2
  - chatbot--e2-s2--AC-4
  missingBehaviors: []
- id: chatbot--e2--R3
  kind: requirement
  requirement: The system can associate incoming email with an existing project using deterministic evidence.
  parent: parent R3
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:27
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s5--AC-1
  - chatbot--e2-s5--AC-2
  - chatbot--e2-s5--AC-3
  - chatbot--e2-s7--verify
  missingBehaviors: []
- id: chatbot--e2--R4
  kind: requirement
  requirement: The system can detect ambiguous project association and route it to human review.
  parent: parent R4
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:28
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s7--verify
  - chatbot--e2-s9--AC-1
  missingBehaviors: []
- id: chatbot--e2--R5
  kind: requirement
  requirement: Authorized users can review candidate projects with visible evidence, confidence state, reason codes, and the consequences of each available decision.
  parent: parent R5
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:29
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s8--verify
  - chatbot--e2-s9--AC-1
  - chatbot--e2-s9--AC-3
  missingBehaviors: []
- id: chatbot--e2--R6
  kind: requirement
  requirement: From `NeedsReview`, authorized users can confirm one visible candidate with current evidence, reject all candidates with a required reason, or defer with a required owner and revisit condition. A deferred item must first be resumed through `ResumeEmailAssociationReview` after its revisit condition and evidence refresh; users cannot invoke the worker-only `MarkEmailAssociationNeedsReview` transition.
  parent: parent R6
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:30
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s8--verify
  - chatbot--e2-s9--AC-2
  - chatbot--e2-s9--AC-3
  missingBehaviors: []
- id: chatbot--e2--R7
  kind: requirement
  requirement: Authorized Project owners with current authority on both the source and destination Projects can start correction of a previously selected association. Completion follows the correction impact manifest and owner-acknowledgement contract in FR91a; ChatBot never directly mutates Conversations-, Folders-, or Projects-owned records.
  parent: parent R7
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:31
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s10--AC-1
  - chatbot--e2-s10--AC-3
  - chatbot--e2-s10--AC-5
  - chatbot--e2-s11--verify
  missingBehaviors: []
- id: chatbot--e2--R8
  kind: requirement
  requirement: The system can record association decisions, corrections, rejections, deferrals, retries, and skipped items.
  parent: parent R8
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:32
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s7--verify
  - chatbot--e2-s8--verify
  - chatbot--e2-s10--AC-1
  - chatbot--e2-s10--AC-2
  - chatbot--e2-s11--verify
  - chatbot--e2-s13--verify
  missingBehaviors: []
- id: chatbot--e2--R9
  kind: requirement
  requirement: 'Tenant administrators can configure project association rules, evidence requirements, and the confidence thresholds `T_high` and `T_low`. The score domain, signals fed, safe defaults, calibration protocol, and guardrails on threshold changes are defined in `addendum.md` §Confidence Thresholds. Both knobs are security-sensitive (per the Tenant Policy Schema): changes require tenant-admin authorization, produce an audit event, are bounded by the schema''s allowed range, and cannot be made by service clients or AI actors.'
  parent: parent R9
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:33
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s6--verify
  missingBehaviors: []
- id: chatbot--e2--R10
  kind: requirement
  requirement: The system can preserve original email context when association is rejected, deferred, failed, skipped, or awaiting review.
  parent: parent R10
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:34
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s2--AC-4
  - chatbot--e2-s2--AC-6
  - chatbot--e2-s3--AC-1
  - chatbot--e2-s7--verify
  - chatbot--e2-s8--verify
  - chatbot--e2-s9--AC-2
  - chatbot--e2-s13--verify
  missingBehaviors: []
- id: chatbot--e2--R11
  kind: requirement
  requirement: The system can expose deterministic association reasons and confidence inputs in machine-readable form for UI, CLI, MCP, audit, and test verification.
  parent: parent R11
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:35
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s5--AC-1
  - chatbot--e2-s5--AC-2
  - chatbot--e2-s5--AC-3
  - chatbot--e2-s7--verify
  - chatbot--e2-s8--verify
  - chatbot--e2-s9--AC-1
  missingBehaviors: []
- id: chatbot--e2--R12
  kind: requirement
  requirement: Authorized users can compare candidate project evidence side by side when resolving ambiguous association.
  parent: parent R12
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:36
  priority: P1
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s9--AC-1
  missingBehaviors: []
- id: chatbot--e2--R13
  kind: requirement
  requirement: The system can resolve internal and external email participants to tenant-scoped parties.
  parent: parent R13
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:37
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s4--AC-1
  - chatbot--e2-s4--AC-2
  missingBehaviors: []
- id: chatbot--e2--R14
  kind: requirement
  requirement: Authorized users can identify unresolved participants for review.
  parent: parent R14
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:38
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s4--AC-1
  - chatbot--e2-s13--verify
  missingBehaviors: []
- id: chatbot--e2--R15
  kind: requirement
  requirement: External participants can contribute project context through email without requiring MVP external portal access.
  parent: parent R15
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:39
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s4--AC-1
  missingBehaviors:
  - External participants contributing project context through email without requiring MVP external portal access (pinned owner contracts do not yet prove live email-only participation)
- id: chatbot--e2--R16
  kind: requirement
  requirement: The system can enforce tenant and project authorization before exposing project candidates, files, conversations, approvals, commands, or audit details.
  parent: parent R16
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:40
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s4--AC-1
  - chatbot--e2-s4--AC-2
  - chatbot--e2-s5--AC-3
  - chatbot--e2-s7--verify
  - chatbot--e2-s9--AC-1
  - chatbot--e2-s9--AC-2
  - chatbot--e2-s9--AC-3
  missingBehaviors: []
- id: chatbot--e2--R17
  kind: requirement
  requirement: The system can block unresolved or unauthorized actors from accessing project files, creating task requests, triggering commands, or sending outbound communication.
  parent: parent R17
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:41
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s4--AC-1
  missingBehaviors:
  - Blocking unresolved or unauthorized actors from accessing project files, creating task requests, triggering commands, or sending outbound communication (contributor s4--AC-1 states cross-tenant isolation only)
- id: chatbot--e2--R18
  kind: requirement
  requirement: Tenant administrators can configure governed mailbox participation rules.
  parent: parent R18
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:42
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s1--AC-1
  - chatbot--e2-s1--AC-2
  - chatbot--e2-s1--AC-3
  missingBehaviors: []
- id: chatbot--e2--R19
  kind: requirement
  requirement: Authorized administrators can configure service-client access for CLI, MCP, background workers, mailbox events, and AI actors.
  parent: parent R19
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:43
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s1--AC-2
  - chatbot--e2-s1--AC-3
  missingBehaviors:
  - Configuring service-client access for CLI, MCP, background workers, and AI actors beyond mailbox-ingestion-client
- id: chatbot--e2--R20
  kind: requirement
  requirement: The system can record consent or lawful-basis metadata where tenant policy requires it for external participants, retained email content, attachments, and AI processing.
  parent: parent R20
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:44
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s2--AC-3
  missingBehaviors:
  - Consent or lawful-basis metadata enforcement across attachment capture and AI processing workflows
- id: chatbot--e2--R21
  kind: requirement
  requirement: The system can preserve source evidence used for association, authorization, approval, rejection, refusal, correction, retry, and audit investigation with retention boundaries and redaction behavior.
  parent: parent R71
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:45
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s8--verify
  - chatbot--e2-s10--AC-3
  - chatbot--e2-s10--AC-5
  - chatbot--e2-s11--verify
  - chatbot--e2-s13--verify
  missingBehaviors: []
- id: chatbot--e2--R22
  kind: requirement
  requirement: Authorized users can append human notes or resolution rationale through `AddWorkflowResolutionAnnotation`, linked to an existing canonical association, participant, approval, retry, quarantine, or correction envelope. An annotation is non-authoritative, cannot alter the recorded decision, and cannot satisfy or repair missing canonical audit completeness.
  parent: parent R73
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:46
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s8--verify
  missingBehaviors: []
- id: chatbot--e2--R23
  kind: requirement
  requirement: Authorized users can supersede reversible human decisions where policy permits while preserving the original decision in audit history.
  parent: parent R74
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:47
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s10--AC-1
  - chatbot--e2-s10--AC-2
  - chatbot--e2-s10--AC-5
  missingBehaviors: []
- id: chatbot--e2--R24
  kind: requirement
  requirement: The system can detect duplicate mailbox delivery and avoid duplicate project artifacts.
  parent: parent R75
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:48
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s2--AC-5
  - chatbot--e2-s13--verify
  missingBehaviors: []
- id: chatbot--e2--R25
  kind: requirement
  requirement: The system exposes the family-specific retry/recovery commands in §Shared Workflow Contract for failed mailbox intake, attachment capture, association reprocessing, approved-action/command pre-commit failure, audit projection rebuild, notification delivery, and data-subject/retention work. Approval decisions are immutable and are revised or superseded through their named successor commands, never retried in place.
  parent: parent R76
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:49
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s13--verify
  missingBehaviors:
  - Family-specific retry/recovery commands across attachment capture, approved-action/command pre-commit failure, audit projection rebuild, notification delivery, and data-subject/retention work outside Epic 2 mailbox/association scope
- id: chatbot--e2--R26
  kind: requirement
  requirement: The system can surface terminal and non-terminal failure states to authorized users.
  parent: parent R77
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:50
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s9--AC-3
  - chatbot--e2-s11--verify
  - chatbot--e2-s12--verify
  - chatbot--e2-s13--verify
  missingBehaviors: []
- id: chatbot--e2--R27
  kind: requirement
  requirement: The system can separate immutable source records from derived project projections and rebuild derived projections from source records when needed.
  parent: parent R110
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:51
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s3--AC-2
  missingBehaviors: []
- id: chatbot--e2--R28
  kind: requirement
  requirement: '**Correction propagation contract (M0/M1).** `CorrectEmailProjectAssociation` freezes a versioned correction impact manifest covering every ChatBot-derived store, source-owned Conversations/Folders record, and effectful consequence of the prior association, including approved/executed AI actions, appended messages, converted intents, sent mail, external/tool effects, and file disclosures. ChatBot orchestrates only owner-supported commands: Conversations and Folders retain mutation authority, and their required reassignment/compensation commands and authenticated acknowledgements remain an open A13 M0 gate. Every item records repair/rebuild completion or an explicit irreversible-effect disposition of `contained`, `compensation-required`, or `cannot-repair`. The canonical path is `Associated -> Correcting -> CorrectionDelayed | Corrected`; `Corrected` is terminal only after the complete manifest is dispositioned. AI actions cannot use any affected source/destination context
    until completion, and audit preserves the predecessor, manifest, owner acknowledgements, and outcomes.'
  parent: parent R111
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:52
  priority: P0
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s11--verify
  - chatbot--e2-s12--verify
  missingBehaviors:
  - Owner-accepted Conversations and Folders reassignment/compensation commands and authenticated acknowledgements (open A13 M0 gate)
- id: chatbot--e2--R29
  kind: requirement
  requirement: The system can make recorded correction decisions available as future association evidence only when tenant policy permits, the evidence remains explainable, and users can inspect why it influenced a match.
  parent: parent R117
  source: _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:53
  priority: P1
  priorityBasis: contributors
  contributors:
  - chatbot--e2-s10--AC-4
  missingBehaviors: []
---

# Traceability Matrix & Quality Gate — Epic 2: Email Intake, Association & Production Correction (`epic-chatbot--e2`)

**Evaluated:** 2026-12-26T20:30:00.000Z | **Source SHA:** `1058a09e921a854a465e5bf8ce4fc28d3ae800bf` (+ post-remediation local working tree) | **Oracle Granularity:** `requirements` | **Gate Status:** **FAIL ❌**

## Gate Decision Summary

- **Deterministic Verdict:** **FAIL**
- **Rationale:** P0 coverage is 11% (required: 100%). 24 critical requirement(s) below FULL coverage.
- **Gate Policy:** `p0_required: 100%` (skill defaults), `p1_target: 90%` (skill defaults), `p1_minimum: 80%` (skill defaults), `overall_minimum: 80%` (skill defaults)
- **P0 Coverage:** `3/27` FULL (`11%` — `NOT_MET`; `R1`, `R2`, `R18` FULL; 24 P0 PARTIAL)
- **P1 Coverage:** `2/2` FULL (`100%` — `MET`; `R12`, `R29` FULL; 0 unlinked Story 2.5 exception rows)
- **P2 / P3 Coverage:** `0/0` (`100%`)
- **Overall Coverage:** `5/29` FULL (`17%` — `NOT_MET`)
- **Accepted Static Test Inventory:** `112` unique active test cases across `50` verified files (`24` E2E, `19` API, `5` Component, `64` Unit, `0` Live, `0` skipped)
- **Rejected Evidence (Step 3 §1a):** `0` (all 8 prior `C5` inline-HTML stubs replaced with live Kestrel + Chromium + axe-core tests passing 15/15 with 0 skipped)
- **Live Verification Note:** `Hexalith.ChatBot.Live.IntegrationTests` (5/5) and `Hexalith.ChatBot.NativeReviewQueue.IntegrationTests` (2/2) passed locally with 0 skips; `Hexalith.ChatBot.Recovery.Tests` and out-of-process `Hexalith.ChatBot.RecoveryGate.Tests` executed locally and failed closed by design at `RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync` (`HTTP 503 canonical_execution_unavailable`) while A6/A13 remain open. No `_bmad-output/test-artifacts/live-verification-results.json` or `gate-waivers.md` exists.

---

## Requirement Aggregation

| ID | Kind | Priority | Coverage | Contributors | Missing Behaviors |
| --- | --- | --- | --- | --- | --- |
| `chatbot--e2--R1` | `requirement` | `P0` | **FULL** | `chatbot--e2-s2--AC-1` (FULL), `chatbot--e2-s2--AC-2` (FULL), `chatbot--e2-s2--AC-6` (FULL) | None |
| `chatbot--e2--R2` | `requirement` | `P0` | **FULL** | `chatbot--e2-s2--AC-1` (FULL), `chatbot--e2-s2--AC-2` (FULL), `chatbot--e2-s2--AC-4` (FULL) | None |
| `chatbot--e2--R3` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s5--AC-1` (FULL), `chatbot--e2-s5--AC-2` (FULL), `chatbot--e2-s5--AC-3` (PARTIAL), `chatbot--e2-s7--verify` (PARTIAL) | None |
| `chatbot--e2--R4` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s7--verify` (PARTIAL), `chatbot--e2-s9--AC-1` (FULL) | None |
| `chatbot--e2--R5` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s8--verify` (PARTIAL), `chatbot--e2-s9--AC-1` (FULL), `chatbot--e2-s9--AC-3` (FULL) | None |
| `chatbot--e2--R6` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s8--verify` (PARTIAL), `chatbot--e2-s9--AC-2` (FULL), `chatbot--e2-s9--AC-3` (FULL) | None |
| `chatbot--e2--R7` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s10--AC-1` (PARTIAL), `chatbot--e2-s10--AC-3` (FULL), `chatbot--e2-s10--AC-5` (PARTIAL), `chatbot--e2-s11--verify` (PARTIAL) | None |
| `chatbot--e2--R8` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s7--verify` (PARTIAL), `chatbot--e2-s8--verify` (PARTIAL), `chatbot--e2-s10--AC-1` (PARTIAL), `chatbot--e2-s10--AC-2` (FULL), `chatbot--e2-s11--verify` (PARTIAL), `chatbot--e2-s13--verify` (PARTIAL) | None |
| `chatbot--e2--R9` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s6--verify` (PARTIAL) | None |
| `chatbot--e2--R10` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s2--AC-4` (FULL), `chatbot--e2-s2--AC-6` (FULL), `chatbot--e2-s3--AC-1` (FULL), `chatbot--e2-s7--verify` (PARTIAL), `chatbot--e2-s8--verify` (PARTIAL), `chatbot--e2-s9--AC-2` (FULL), `chatbot--e2-s13--verify` (PARTIAL) | None |
| `chatbot--e2--R11` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s5--AC-1` (FULL), `chatbot--e2-s5--AC-2` (FULL), `chatbot--e2-s5--AC-3` (PARTIAL), `chatbot--e2-s7--verify` (PARTIAL), `chatbot--e2-s8--verify` (PARTIAL), `chatbot--e2-s9--AC-1` (FULL) | None |
| `chatbot--e2--R12` | `requirement` | `P1` | **FULL** | `chatbot--e2-s9--AC-1` (FULL) | None |
| `chatbot--e2--R13` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s4--AC-1` (FULL), `chatbot--e2-s4--AC-2` (PARTIAL) | None |
| `chatbot--e2--R14` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s4--AC-1` (FULL), `chatbot--e2-s13--verify` (PARTIAL) | None |
| `chatbot--e2--R15` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s4--AC-1` (FULL) | External participants contributing project context through email without requiring MVP external portal access (pinned owner contracts do not yet prove live email-only participation) |
| `chatbot--e2--R16` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s4--AC-1` (FULL), `chatbot--e2-s4--AC-2` (PARTIAL), `chatbot--e2-s5--AC-3` (PARTIAL), `chatbot--e2-s7--verify` (PARTIAL), `chatbot--e2-s9--AC-1` (FULL), `chatbot--e2-s9--AC-2` (FULL), `chatbot--e2-s9--AC-3` (FULL) | None |
| `chatbot--e2--R17` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s4--AC-1` (FULL) | Blocking unresolved or unauthorized actors from accessing project files, creating task requests, triggering commands, or sending outbound communication (contributor s4--AC-1 states cross-tenant isolation only) |
| `chatbot--e2--R18` | `requirement` | `P0` | **FULL** | `chatbot--e2-s1--AC-1` (FULL), `chatbot--e2-s1--AC-2` (FULL), `chatbot--e2-s1--AC-3` (FULL) | None |
| `chatbot--e2--R19` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s1--AC-2` (FULL), `chatbot--e2-s1--AC-3` (FULL) | Configuring service-client access for CLI, MCP, background workers, and AI actors beyond mailbox-ingestion-client |
| `chatbot--e2--R20` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s2--AC-3` (FULL) | Consent or lawful-basis metadata enforcement across attachment capture and AI processing workflows |
| `chatbot--e2--R21` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s8--verify` (PARTIAL), `chatbot--e2-s10--AC-3` (FULL), `chatbot--e2-s10--AC-5` (PARTIAL), `chatbot--e2-s11--verify` (PARTIAL), `chatbot--e2-s13--verify` (PARTIAL) | None |
| `chatbot--e2--R22` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s8--verify` (PARTIAL) | None |
| `chatbot--e2--R23` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s10--AC-1` (PARTIAL), `chatbot--e2-s10--AC-2` (FULL), `chatbot--e2-s10--AC-5` (PARTIAL) | None |
| `chatbot--e2--R24` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s2--AC-5` (FULL), `chatbot--e2-s13--verify` (PARTIAL) | None |
| `chatbot--e2--R25` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s13--verify` (PARTIAL) | Family-specific retry/recovery commands across attachment capture, approved-action/command pre-commit failure, audit projection rebuild, notification delivery, and data-subject/retention work outside Epic 2 mailbox/association scope |
| `chatbot--e2--R26` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s9--AC-3` (FULL), `chatbot--e2-s11--verify` (PARTIAL), `chatbot--e2-s12--verify` (PARTIAL), `chatbot--e2-s13--verify` (PARTIAL) | None |
| `chatbot--e2--R27` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s3--AC-2` (PARTIAL) | None |
| `chatbot--e2--R28` | `requirement` | `P0` | **PARTIAL** | `chatbot--e2-s11--verify` (PARTIAL), `chatbot--e2-s12--verify` (PARTIAL) | Owner-accepted Conversations and Folders reassignment/compensation commands and authenticated acknowledgements (open A13 M0 gate) |
| `chatbot--e2--R29` | `requirement` | `P1` | **FULL** | `chatbot--e2-s10--AC-4` (FULL) | None |

---

## Requirement-Level Traceability Details

### chatbot--e2--R1 (P0): The system can capture authorized mailbox events as project collaboration inputs.

- **Coverage:** `FULL` | **Priority Basis:** `contributors` | **Parent:** `parent R1` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:25`
- **Contributing Criteria:**
  - `chatbot--e2-s2--AC-1` (`chatbot--e2-s2`, `P0`, **FULL**): R1, R2: WHEN `CaptureMailboxMessageIntake` is admitted, the system shall store a write-once source record with server-UTC `CapturedAtUtc`, provider/thread/participant/timestamp/attachment/provenance metadata, and zero inferred Project association.
  - `chatbot--e2-s2--AC-2` (`chatbot--e2-s2`, `P0`, **FULL**): R1, R2: WHEN provider authenticity and sender headers are parsed, the system shall retain passthrough DMARC/DKIM/SPF verdicts (`provider-supplied-unverified`), finite header discrepancy/review codes, and delegate/`principal_for` + external-sender evidence without claiming independent re-verification.
  - `chatbot--e2-s2--AC-6` (`chatbot--e2-s2`, `P0`, **FULL**): R1, R10: WHEN capture prerequisites fail or captured items enter rejected/deferred/failed/skipped/quarantined/review states, the system shall classify failures into `Retryable`/`Review`/`Quarantined`/`Terminal` with safe recovery metadata and preserve the intact immutable source record for authorized same-tenant inspection only.
- **Verified Tests (6):**
  - `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45`) — `CapturedMailboxSourcePersistsImmutableReadModelWithZeroProjectAssociationAndSurvivesDerivedOutcomes`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183`) — `GatewayPreIdempotencyValidationShouldFailClosedWithoutPoisoningAndAllowRemediation`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:76` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:76`) — `AuthenticityEvaluatorShouldClassifyStrictReviewParanoidTerminalAndRejectPermissive`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:301` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:301`) — `AuditEnvelopeFactoryShouldHashDelegateEmailsEmitMediaTypeSafelyHandleUnsafeHeadersAndMatchEvaluators`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366`) — `HttpMailboxSourceRecordEndpointShouldEnforceCanonicalUlidAuthAndRedactionPolicy`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`

### chatbot--e2--R2 (P0): The system can preserve source email identity, thread identity, mailbox identity, sender, recipients, timestamps, and attachment references.

- **Coverage:** `FULL` | **Priority Basis:** `contributors` | **Parent:** `parent R2` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:26`
- **Contributing Criteria:**
  - `chatbot--e2-s2--AC-1` (`chatbot--e2-s2`, `P0`, **FULL**): R1, R2: WHEN `CaptureMailboxMessageIntake` is admitted, the system shall store a write-once source record with server-UTC `CapturedAtUtc`, provider/thread/participant/timestamp/attachment/provenance metadata, and zero inferred Project association.
  - `chatbot--e2-s2--AC-2` (`chatbot--e2-s2`, `P0`, **FULL**): R1, R2: WHEN provider authenticity and sender headers are parsed, the system shall retain passthrough DMARC/DKIM/SPF verdicts (`provider-supplied-unverified`), finite header discrepancy/review codes, and delegate/`principal_for` + external-sender evidence without claiming independent re-verification.
  - `chatbot--e2-s2--AC-4` (`chatbot--e2-s2`, `P0`, **FULL**): R2, R10: WHEN source fields are stored under A6 governance, the system shall bind approved `DataClassInventoryCatalog.Published` controls (retention, legal hold, redaction, export/delete, surviving metadata), fail closed if unapproved, and emit zero plaintext or `@` across logs, errors, and audit artifacts.
- **Verified Tests (7):**
  - `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45`) — `CapturedMailboxSourcePersistsImmutableReadModelWithZeroProjectAssociationAndSurvivesDerivedOutcomes`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183`) — `GatewayPreIdempotencyValidationShouldFailClosedWithoutPoisoningAndAllowRemediation`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:76` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:76`) — `AuthenticityEvaluatorShouldClassifyStrictReviewParanoidTerminalAndRejectPermissive`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:301` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:301`) — `AuditEnvelopeFactoryShouldHashDelegateEmailsEmitMediaTypeSafelyHandleUnsafeHeadersAndMatchEvaluators`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:155` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:155`) — `DataClassContractEvaluatorShouldBindPublishedCatalogAndFailClosedWhenUnapproved`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366`) — `HttpMailboxSourceRecordEndpointShouldEnforceCanonicalUlidAuthAndRedactionPolicy`
  - `tests/Hexalith.ChatBot.Conformance.Tests/MailboxSourceRecordLeakageScanTests.cs:29` (`api`, assert `tests/Hexalith.ChatBot.Conformance.Tests/MailboxSourceRecordLeakageScanTests.cs:29`) — `RealMailboxSourceRecordQueryHandlerResponseShouldContainNoAtOrCrossTenantSentinels`

### chatbot--e2--R3 (P0): The system can associate incoming email with an existing project using deterministic evidence.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R3` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:27`
- **Contributing Criteria:**
  - `chatbot--e2-s5--AC-1` (`chatbot--e2-s5`, `P1`, **FULL**): R3, R11. When live AI is disabled or unavailable, deterministic scoring and the admitted review path shall work without an AI call.
  - `chatbot--e2-s5--AC-2` (`chatbot--e2-s5`, `P1`, **FULL**): R3, R11. When the classifier fixtures run, association, task intent and action risk shall use separate implementations, versions, score spaces and fixture data.
  - `chatbot--e2-s5--AC-3` (`chatbot--e2-s5`, `P1`, **PARTIAL**): R3, R11, R16. When candidate generation is measured, record p95 against the ten-second target and identify the workload. Verify the review fallback with a stable identity and next action under simulated delay. Live MVP workload and A9a calibration evidence remain gated on owner qualification.
  - `chatbot--e2-s7--verify` (`chatbot--e2-s7`, `P0`, **PARTIAL**): The message may transition from `Received` or `Proposed` to `Associated` for that candidate. Verify all remaining scenarios below.
- **Verified Tests (10):**
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16`) — `ScoreShouldAutoAssociateSingleHighConfidenceAuthorizedCandidate`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46`) — `ScoreShouldClassifyThresholdBandCandidatesForReviewRouting`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:298` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:298`) — `ScoreAsyncShouldFailClosedWhenAuthorizationEvidenceIsUnavailable`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/DeterministicTaskIntentKernelTests.cs:12` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/DeterministicTaskIntentKernelTests.cs:12`) — `DetectShouldCaptureAuthorizedActionIntentWithStableMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/AiActionRiskClassifierTests.cs:21` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/AiActionRiskClassifierTests.cs:21`) — `RiskyActionClassShouldRequireApproval`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:564` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:564`) — `ScoringLatencyP95MeetsTenSecondBudgetForWarmSyntheticAmbiguousWorkload`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81`) — `ScoreShouldFailClosedForConflictingRequiredEvidenceAndNonFiniteWeights`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97`) — `ScoreShouldNotLeakUnauthorizedCandidateNames`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249`) — `UnfinishedRoutesKeepLinksButCannotAttachEvenWithAProjectHint`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61`) — `RoutingStatusEndpointShouldReturnMetadataOnlyNeedsReviewStatusForAuthorizedTenant`
- **Remaining Gaps:**
  - Only synthetic warm in-memory candidate generation latency (0.205 ms p95 over 2 Projects) is measured; live MVP workload p95 and A11 SLO chatbot.candidate.generation.latency remain unsupported-pending-a11.
  - Owner-verified A9a calibration (>= 500 messages M0, 95% Wilson CI) remains open.
  - Open Story 2.5 High deferral: owner-backed explicit Project ID extraction and mailbox routing rule provenance against canonical capture remain unverified before live activation.
  - Canonical EventStore persistence for chatbot domain commands remains refused by open A13 gate.

### chatbot--e2--R4 (P0): The system can detect ambiguous project association and route it to human review.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R4` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:28`
- **Contributing Criteria:**
  - `chatbot--e2-s7--verify` (`chatbot--e2-s7`, `P0`, **PARTIAL**): The message may transition from `Received` or `Proposed` to `Associated` for that candidate. Verify all remaining scenarios below.
  - `chatbot--e2-s9--AC-1` (`chatbot--e2-s9`, `P1`, **FULL**): R4, R5, R11, R12, R16: WHEN live `/association-review/{id}` runs in Chromium + Kestrel across loading, empty, all decisions (`Confirm`, `Reject all`, `Defer`, `Resume`, `Skip`), unauthorized/redacted, degraded, conflict, retryable/quarantined, terminal, freshness transition, keyboard, 200%/400% zoom, phone/tablet/desktop, light/dark/forced-colors, reduced-motion, and EN/FR, the system shall pass WCAG 2.2 AA (axe-core), `.fluent-layout` grid, and Fluent/FrontComposer checks with zero skips.
- **Verified Tests (12):**
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16`) — `ScoreShouldAutoAssociateSingleHighConfidenceAuthorizedCandidate`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46`) — `ScoreShouldClassifyThresholdBandCandidatesForReviewRouting`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81`) — `ScoreShouldFailClosedForConflictingRequiredEvidenceAndNonFiniteWeights`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97`) — `ScoreShouldNotLeakUnauthorizedCandidateNames`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249`) — `UnfinishedRoutesKeepLinksButCannotAttachEvenWithAProjectHint`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61`) — `RoutingStatusEndpointShouldReturnMetadataOnlyNeedsReviewStatusForAuthorizedTenant`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47`) — `NeedsReviewRadiogroupComparisonInvalidConfirmMultilineNoteAndSubmissionPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176`) — `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279`) — `InSessionFreshnessTransitionsPreserveFocusAndDisableConfirmWithEvidenceExpired`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496`) — `ResponsiveVisualModesAndBilingualParityPassAxeAndReflow`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549`) — `EmptyDegradedQuarantinedAndTerminalStatesRenderSafeCopyAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626`) — `LoadingUnauthorizedConflictReconciliationRejectDeferAndEligibleResumePassAxe`
- **Remaining Gaps:**
  - Open Story 2.5 High deferral: owner-backed explicit Project ID extraction and mailbox routing rule provenance against canonical capture remain unverified before live activation.
  - Canonical EventStore persistence for chatbot domain commands remains refused by open A13 gate.

### chatbot--e2--R5 (P0): Authorized users can review candidate projects with visible evidence, confidence state, reason codes, and the consequences of each available decision.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R5` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:29`
- **Contributing Criteria:**
  - `chatbot--e2-s8--verify` (`chatbot--e2-s8`, `P0`, **PARTIAL**): The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
  - `chatbot--e2-s9--AC-1` (`chatbot--e2-s9`, `P1`, **FULL**): R4, R5, R11, R12, R16: WHEN live `/association-review/{id}` runs in Chromium + Kestrel across loading, empty, all decisions (`Confirm`, `Reject all`, `Defer`, `Resume`, `Skip`), unauthorized/redacted, degraded, conflict, retryable/quarantined, terminal, freshness transition, keyboard, 200%/400% zoom, phone/tablet/desktop, light/dark/forced-colors, reduced-motion, and EN/FR, the system shall pass WCAG 2.2 AA (axe-core), `.fluent-layout` grid, and Fluent/FrontComposer checks with zero skips.
  - `chatbot--e2-s9--AC-3` (`chatbot--e2-s9`, `P0`, **FULL**): R5, R6, R16, R26: WHEN F1 (authority denial), F2 (leave & re-enter), F4 (timeout/degraded submit), F7 (double confirm), or F10 (multiline rationale replay) occur, the system shall clear private state, reauthorize, reconcile, deduplicate, and preserve `\n` byte-identically under automated unit and Chromium tests.
- **Verified Tests (20):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133`) — `HandleAssociationDecisionShouldEmitActorAttributedMetadataOnlyEvent`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234`) — `HandleAssociationDecisionShouldRejectStaleEvidenceAndUnsafeNotes`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939`) — `DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977`) — `OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014`) — `AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:70`) — `AssociationDecision_ConfirmedCandidate_SubmitsMetadataOnlyCommandAndRequeriesStatus`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:125` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:145`) — `AssociationDecision_FailClosedStates_BlockDurableWriteAndSuppressRestrictedEvidence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:202` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:216`) — `AssociationDecision_RemainsUsableAcrossViewportsLocalesAndForcedColors`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47`) — `NeedsReviewRadiogroupComparisonInvalidConfirmMultilineNoteAndSubmissionPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176`) — `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279`) — `InSessionFreshnessTransitionsPreserveFocusAndDisableConfirmWithEvidenceExpired`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496`) — `ResponsiveVisualModesAndBilingualParityPassAxeAndReflow`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549`) — `EmptyDegradedQuarantinedAndTerminalStatesRenderSafeCopyAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626`) — `LoadingUnauthorizedConflictReconciliationRejectDeferAndEligibleResumePassAxe`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72`) — `F2_LeaveActionClearsAllPrivateCircuitStateAndForcesFreshLoadOnReEntry`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98`) — `F4_TimeoutOrDependencyDegradedLocksRoundUntilRefreshAndPreservesDraftWhenRoundRemainsOpen`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380`) — `F7_RapidDoubleConfirmEmitsStrictlyOneHttpRequestAndOneResult`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427`) — `F10_ServiceDelegatesDirectlyToAssociationNotePolicyForMultilineRationale`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403`) — `DeferralsF1AuthorityDenialF2LeaveReentryAndF7DoubleConfirmHoldInBrowser`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264`) — `HandleAssociateEmailToProjectShouldPreserveMultilineRationaleAcrossJsonAndReplay`
- **Remaining Gaps:**
  - Open Story 2.8 deferrals remain: F29 (auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation), F9/F59 (ChatBotAttemptRecorder drops 'system' and non-human verified slots to 'unavailable'), F16 (CallerFingerprint raw-JSON mismatch), and F60 (standalone annotation rationale policy).

### chatbot--e2--R6 (P0): From `NeedsReview`, authorized users can confirm one visible candidate with current evidence, reject all candidates with a required reason, or defer with a required owner and revisit condition. A deferred item must first be resumed through `ResumeEmailAssociationReview` after its revisit condition and evidence refresh; users cannot invoke the worker-only `MarkEmailAssociationNeedsReview` transition.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R6` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:30`
- **Contributing Criteria:**
  - `chatbot--e2-s8--verify` (`chatbot--e2-s8`, `P0`, **PARTIAL**): The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
  - `chatbot--e2-s9--AC-2` (`chatbot--e2-s9`, `P0`, **FULL**): R6, R10, R16: WHEN an authorized human reads a revision-zero `Received` intake via `IChatBotClient` before an association stream exists and submits `SkipEmailAssociation`, the Server shall expose immutable capture proof only when `MailboxAssociationContext` is authorized and `Current`, and validate command authority/capture proof independently of the view.
  - `chatbot--e2-s9--AC-3` (`chatbot--e2-s9`, `P0`, **FULL**): R5, R6, R16, R26: WHEN F1 (authority denial), F2 (leave & re-enter), F4 (timeout/degraded submit), F7 (double confirm), or F10 (multiline rationale replay) occur, the system shall clear private state, reauthorize, reconcile, deduplicate, and preserve `\n` byte-identically under automated unit and Chromium tests.
- **Verified Tests (18):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133`) — `HandleAssociationDecisionShouldEmitActorAttributedMetadataOnlyEvent`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234`) — `HandleAssociationDecisionShouldRejectStaleEvidenceAndUnsafeNotes`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939`) — `DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977`) — `OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014`) — `AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:70`) — `AssociationDecision_ConfirmedCandidate_SubmitsMetadataOnlyCommandAndRequeriesStatus`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:125` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:145`) — `AssociationDecision_FailClosedStates_BlockDurableWriteAndSuppressRestrictedEvidence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:202` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:216`) — `AssociationDecision_RemainsUsableAcrossViewportsLocalesAndForcedColors`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:54` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:54`) — `AuthorizedHumanReadsRevisionZeroReceivedIntakeProofBeforeAssociationStreamExists`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:179` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:179`) — `NonAuthoritativeErasedOrCorruptAssociationStreamFailsClosedWithSafeNotFound`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:195` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:195`) — `MachineCallerCannotUseRevisionZeroReceivedFallback`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176`) — `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72`) — `F2_LeaveActionClearsAllPrivateCircuitStateAndForcesFreshLoadOnReEntry`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98`) — `F4_TimeoutOrDependencyDegradedLocksRoundUntilRefreshAndPreservesDraftWhenRoundRemainsOpen`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380`) — `F7_RapidDoubleConfirmEmitsStrictlyOneHttpRequestAndOneResult`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427`) — `F10_ServiceDelegatesDirectlyToAssociationNotePolicyForMultilineRationale`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403`) — `DeferralsF1AuthorityDenialF2LeaveReentryAndF7DoubleConfirmHoldInBrowser`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264`) — `HandleAssociateEmailToProjectShouldPreserveMultilineRationaleAcrossJsonAndReplay`
- **Remaining Gaps:**
  - Open Story 2.8 deferrals remain: F29 (auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation), F9/F59 (ChatBotAttemptRecorder drops 'system' and non-human verified slots to 'unavailable'), F16 (CallerFingerprint raw-JSON mismatch), and F60 (standalone annotation rationale policy).

### chatbot--e2--R7 (P0): Authorized Project owners with current authority on both the source and destination Projects can start correction of a previously selected association. Completion follows the correction impact manifest and owner-acknowledgement contract in FR91a; ChatBot never directly mutates Conversations-, Folders-, or Projects-owned records.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R7` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:31`
- **Contributing Criteria:**
  - `chatbot--e2-s10--AC-1` (`chatbot--e2-s10`, `P0`, **PARTIAL**): R7, R8, R23 (FR7, FR8, FR63, FR90): WHEN an authorized Project owner submits `CorrectEmailProjectAssociation` with target, rationale, evidence, `operation_id`, `decisionSlotId`, and `expectedRevision`, the system shall validate current tenant, workflow, intake, source/target Project authority, policy, source, evidence, and reversibility through `CommandGateway`, deny invalid/stale/unauthorized/unsupported/irreversible attempts before state change with a safe reason, and commit an immutable superseding correction entering `Correcting` with distinct predecessor/successor identity while leaving original source and prior decisions unchanged.
  - `chatbot--e2-s10--AC-3` (`chatbot--e2-s10`, `P0`, **FULL**): R7, R21 (ARCH-25, NFR16, NFR17): WHILE an association is in `Correcting`, the system shall block authoritative use, AI context packaging/proposals/execution, task conversions, outbound communication, and governed boundary effects and mark permitted Project-context and file views stale until all required stores acknowledge the corrected source version.
  - `chatbot--e2-s10--AC-5` (`chatbot--e2-s10`, `P1`, **PARTIAL**): R7, R21, R23 (NFR47, NFR48, NFR60, NFR70, UX-DR34, UX-DR47, UX-DR59): WHEN the live S2 correction entry surface handles eligibility, validation, stale revision, permission denial, uncertain timeout, or accepted `Correcting`, the system shall preserve source evidence and valid drafts, focus linked error summaries, display predecessor/successor identity and safe next action without implying propagation completion, and pass EN/FR keyboard and axe-core checks on live Kestrel + Chromium.
  - `chatbot--e2-s11--verify` (`chatbot--e2-s11`, `P0`, **PARTIAL**): The aggregate freezes a complete versioned impact manifest covering every affected ChatBot store, Conversations/Folders record, approved or executed action, appended message, converted intent, sent mail, external or tool effect, and file disclosure. Verify all remaining scenarios below.
- **Verified Tests (18):**
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:42` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:42`) — `EligibleCorrectionCommitsImmediatelyToCorrectingWithDistinctIdAndPreservesDecisionHistory`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:147` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:147`) — `AuthorizerMustDenyCorrectionWhenAnyRequiredScopeOrHumanUiOriginIsMissing`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:55` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:55`) — `Seam1_ReadinessPolicyAndReadMapperBlockBothPriorAndTargetProjectsDuringActiveCorrection`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:263` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:263`) — `Seam3_AiContextPackageAssemblerExcludesCorrectingItemsWithCorrectedContextStaleWhileRemainingPure`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:294` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:294`) — `Seam4_AiApprovalGateAndAuthorizationStageBlockAiDuringActiveCorrection`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:339` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:339`) — `Seam5_TaskIntentAuthorizationBlocksWithStaleCorrectedContext`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:372` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:372`) — `Seam6_OutboundDraftIsBlockedAtAuthorizationDuringActiveCorrection`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:869` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:869`) — `Story210CorrectionEntryCommitValidationConflictTimeoutAndAuthDenialPassAxe`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29`) — `CorrectionCommitsCompleteScopeBeforeStartAndRefusesSubstitution`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64`) — `OnlyTheFrozenActorMaySubmitAVersionedAuditedReceipt`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23`) — `DelayedVectorOwnerCanVerifyTheRebuildAndComplete`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88`) — `MissingOwnerAuditPreventsAcknowledgement`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233`) — `RoutingExposesOnlyAuthorizedProgressAndBothProjectsRemainBlockedUntilCompletion`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063`) — `CorrectionProgressRetainsFailuresAndIncidentsAfterCompletionAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22`) — `KeyboardOpensCurrentAssociationProgressAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:46` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:78`) — `CorrectionPropagation_SubmissionBlocksStaleContextUntilRequiredStoresAcknowledge`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:134` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:154`) — `CorrectionPropagation_DelayedStateRaisesP2SignalAndCompletesSameWorkflowInstance`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:188` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:205`) — `CorrectionPropagation_FailClosedDependenciesBlockDurableWriteWithCatalogReasons`
- **Remaining Gaps:**
  - Live owner participation and canonical EventStore correction commits remain NOT VERIFIED under open A6/A13 gates (F30 is resolved and verified in AssociationProjectionTests and ChatBotProjectionFanOutEndpointsTests).
  - Manual screen-reader verification required by NFR60 for the M1 correction surface remains NOT VERIFIED.
  - AssociationReviewEffectsTests.cs:676 contains an H3 SUT-output-branched conditional assertion.
  - Conversations and Folders owner reassignment/compensation commands and authenticated acknowledgements remain unaccepted under open A13 (controlled simulated owners only).
  - Cross-process P2 alert delivery (DW-63 process-local sink), production p95 latency (NFR17a/A11), and manual screen-reader verification remain NOT VERIFIED.

### chatbot--e2--R8 (P0): The system can record association decisions, corrections, rejections, deferrals, retries, and skipped items.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R8` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:32`
- **Contributing Criteria:**
  - `chatbot--e2-s7--verify` (`chatbot--e2-s7`, `P0`, **PARTIAL**): The message may transition from `Received` or `Proposed` to `Associated` for that candidate. Verify all remaining scenarios below.
  - `chatbot--e2-s8--verify` (`chatbot--e2-s8`, `P0`, **PARTIAL**): The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
  - `chatbot--e2-s10--AC-1` (`chatbot--e2-s10`, `P0`, **PARTIAL**): R7, R8, R23 (FR7, FR8, FR63, FR90): WHEN an authorized Project owner submits `CorrectEmailProjectAssociation` with target, rationale, evidence, `operation_id`, `decisionSlotId`, and `expectedRevision`, the system shall validate current tenant, workflow, intake, source/target Project authority, policy, source, evidence, and reversibility through `CommandGateway`, deny invalid/stale/unauthorized/unsupported/irreversible attempts before state change with a safe reason, and commit an immutable superseding correction entering `Correcting` with distinct predecessor/successor identity while leaving original source and prior decisions unchanged.
  - `chatbot--e2-s10--AC-2` (`chatbot--e2-s10`, `P0`, **FULL**): R8, R23 (FR90, NFR15): WHEN concurrent corrections or competing workflow decisions target the same `expectedRevision` or `decisionSlotId`, the system shall commit the first winner, return the stored outcome for equivalent duplicates, reject competing attempts with a typed 409 conflict, and never produce two current associations or mutate history.
  - `chatbot--e2-s11--verify` (`chatbot--e2-s11`, `P0`, **PARTIAL**): The aggregate freezes a complete versioned impact manifest covering every affected ChatBot store, Conversations/Folders record, approved or executed action, appended message, converted intent, sent mail, external or tool effect, and file disclosure. Verify all remaining scenarios below.
  - `chatbot--e2-s13--verify` (`chatbot--e2-s13`, `P0`, **PARTIAL**): It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
- **Verified Tests (43):**
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16`) — `ScoreShouldAutoAssociateSingleHighConfidenceAuthorizedCandidate`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46`) — `ScoreShouldClassifyThresholdBandCandidatesForReviewRouting`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81`) — `ScoreShouldFailClosedForConflictingRequiredEvidenceAndNonFiniteWeights`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97`) — `ScoreShouldNotLeakUnauthorizedCandidateNames`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249`) — `UnfinishedRoutesKeepLinksButCannotAttachEvenWithAProjectHint`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61`) — `RoutingStatusEndpointShouldReturnMetadataOnlyNeedsReviewStatusForAuthorizedTenant`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133`) — `HandleAssociationDecisionShouldEmitActorAttributedMetadataOnlyEvent`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234`) — `HandleAssociationDecisionShouldRejectStaleEvidenceAndUnsafeNotes`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939`) — `DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977`) — `OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014`) — `AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:70`) — `AssociationDecision_ConfirmedCandidate_SubmitsMetadataOnlyCommandAndRequeriesStatus`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:125` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:145`) — `AssociationDecision_FailClosedStates_BlockDurableWriteAndSuppressRestrictedEvidence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:202` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:216`) — `AssociationDecision_RemainsUsableAcrossViewportsLocalesAndForcedColors`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:42` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:42`) — `EligibleCorrectionCommitsImmediatelyToCorrectingWithDistinctIdAndPreservesDecisionHistory`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:147` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:147`) — `AuthorizerMustDenyCorrectionWhenAnyRequiredScopeOrHumanUiOriginIsMissing`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:24` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:24`) — `CrossActorCompetingCorrectionsOnSameRevisionShouldElectOneWinnerReplayWinnerAndConflictCompetitor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:131` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:131`) — `CompetingAnnotationAndCorrectionOnSameRevisionSlotShouldElectOneWinnerAndConflictCompetitor`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29`) — `CorrectionCommitsCompleteScopeBeforeStartAndRefusesSubstitution`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64`) — `OnlyTheFrozenActorMaySubmitAVersionedAuditedReceipt`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23`) — `DelayedVectorOwnerCanVerifyTheRebuildAndComplete`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88`) — `MissingOwnerAuditPreventsAcknowledgement`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233`) — `RoutingExposesOnlyAuthorizedProgressAndBothProjectsRemainBlockedUntilCompletion`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063`) — `CorrectionProgressRetainsFailuresAndIncidentsAfterCompletionAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22`) — `KeyboardOpensCurrentAssociationProgressAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:46` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:78`) — `CorrectionPropagation_SubmissionBlocksStaleContextUntilRequiredStoresAcknowledge`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:134` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:154`) — `CorrectionPropagation_DelayedStateRaisesP2SignalAndCompletesSameWorkflowInstance`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:188` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:205`) — `CorrectionPropagation_FailClosedDependenciesBlockDurableWriteWithCatalogReasons`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51`) — `FailureClassificationAcrossAllFiveFamiliesAndSevenStatesShouldCarryCompleteMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160`) — `RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`) — `DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41`) — `TerminalSkippedReprocessShouldVerifyBothWorkflowIdentitiesAndRejectMismatchedOrForgedInputs`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212`) — `TerminalFailedAssociationShouldCreateLinkedReprocessSuccessorWithoutReopeningPredecessor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295`) — `ResumeAfterCandidateRenameAndArchivalShouldRescoreImmutableSourceAndPreservePriorDeferral`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449`) — `RetryMailboxIntakeThroughGatewayShouldConvergeOnSourceIntakeAndRejectTerminalReasons`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135`) — `RetryableFailureShouldEnforceEightRetryCeilingAndDeadLetterOnExhaustion`
  - `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46`) — `EveryRegisteredFamilyMustDeclareAllSixRequiredContractsAndPointToARealEndStateTestMethod`
  - `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29`) — `ReprocessFromAnnotatedSkippedWorkflowShouldBindReservedSuccessorAndOriginalSkipSlot`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38`) — `TerminalSkippedSurfaceShouldRenderRecoveryMetadataAndSubmitLinkedReprocess`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:126`) — `DuplicateMailboxDelivery_SuppressesDuplicateAndKeepsOriginalArtifacts`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:161` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:294`) — `RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:339` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:455`) — `RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord`
- **Remaining Gaps:**
  - Open Story 2.5 High deferral: owner-backed explicit Project ID extraction and mailbox routing rule provenance against canonical capture remain unverified before live activation.
  - Canonical EventStore persistence for chatbot domain commands remains refused by open A13 gate.
  - Open Story 2.8 deferrals remain: F29 (auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation), F9/F59 (ChatBotAttemptRecorder drops 'system' and non-human verified slots to 'unavailable'), F16 (CallerFingerprint raw-JSON mismatch), and F60 (standalone annotation rationale policy).
  - Live owner participation and canonical EventStore correction commits remain NOT VERIFIED under open A6/A13 gates (F30 is resolved and verified in AssociationProjectionTests and ChatBotProjectionFanOutEndpointsTests).
  - Conversations and Folders owner reassignment/compensation commands and authenticated acknowledgements remain unaccepted under open A13 (controlled simulated owners only).
  - Cross-process P2 alert delivery (DW-63 process-local sink), production p95 latency (NFR17a/A11), and manual screen-reader verification remain NOT VERIFIED.
  - Live.IntegrationTests (5/5) and all 11 ordinary CI test projects (7,518/7,518, including reconciled catalog pins) passed locally with 0 skips, but Recovery.Tests and out-of-process RecoveryGate.Tests fail closed by design at RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync (HTTP 503 canonical_execution_unavailable) while A6/A13 remain open; no fresh hosted four-job recovery bundle exists.
  - ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185 retains an H10 shape-only assertion.

### chatbot--e2--R9 (P0): Tenant administrators can configure project association rules, evidence requirements, and the confidence thresholds `T_high` and `T_low`. The score domain, signals fed, safe defaults, calibration protocol, and guardrails on threshold changes are defined in `addendum.md` §Confidence Thresholds. Both knobs are security-sensitive (per the Tenant Policy Schema): changes require tenant-admin authorization, produce an audit event, are bounded by the schema's allowed range, and cannot be made by service clients or AI actors.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R9` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:33`
- **Contributing Criteria:**
  - `chatbot--e2-s6--verify` (`chatbot--e2-s6`, `P0`, **PARTIAL**): `association.t-high` defaults to `0.90` and `association.t-low` defaults to `0.60`. Verify all remaining scenarios below.
- **Verified Tests (6):**
  - `tests/Hexalith.ChatBot.Contracts.Tests/AssociationPolicyContractTests.cs:20` (`unit`, assert `tests/Hexalith.ChatBot.Contracts.Tests/AssociationPolicyContractTests.cs:20`) — `EffectiveThresholdsHaveFiniteHardBounds`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyResolverTests.cs:25` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyResolverTests.cs:25`) — `DefaultPolicyRequiresCurrentNativeProofOfAbsence`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyChangeWorkflowTests.cs:25` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyChangeWorkflowTests.cs:25`) — `ActivatesAndRollsBackProspectivelyWithoutRewritingDecisionVersions`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyChangeWorkflowTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyChangeWorkflowTests.cs:81`) — `RollbackCanRestoreRevisionZeroAndLinksBothPolicyAndAuditPredecessors`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationCalibrationValidatorTests.cs:19` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationCalibrationValidatorTests.cs:19`) — `AcceptsCurrentExactQualificationWithPassingRawMetrics`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationThresholdAuthorizationTests.cs:33` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationThresholdAuthorizationTests.cs:33`) — `ThresholdMutationShouldRequireTenantAdminHumanActor`
- **Remaining Gaps:**
  - Open Story 2.6 High deferral: pinned EventStore workload route returns 503 when native proof for a never-created policy stream is absent while non-native 404 conflates erasure.
  - Open Story 2.6 High deferral: full owner-verified A9a calibration study, A6 data-protection evidence, and A13 canonical activation remain open.

### chatbot--e2--R10 (P0): The system can preserve original email context when association is rejected, deferred, failed, skipped, or awaiting review.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R10` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:34`
- **Contributing Criteria:**
  - `chatbot--e2-s2--AC-4` (`chatbot--e2-s2`, `P0`, **FULL**): R2, R10: WHEN source fields are stored under A6 governance, the system shall bind approved `DataClassInventoryCatalog.Published` controls (retention, legal hold, redaction, export/delete, surviving metadata), fail closed if unapproved, and emit zero plaintext or `@` across logs, errors, and audit artifacts.
  - `chatbot--e2-s2--AC-6` (`chatbot--e2-s2`, `P0`, **FULL**): R1, R10: WHEN capture prerequisites fail or captured items enter rejected/deferred/failed/skipped/quarantined/review states, the system shall classify failures into `Retryable`/`Review`/`Quarantined`/`Terminal` with safe recovery metadata and preserve the intact immutable source record for authorized same-tenant inspection only.
  - `chatbot--e2-s3--AC-1` (`chatbot--e2-s3`, `P0`, **FULL**): R10. When rebuilding or projecting, canonical capture history and retained source fields shall remain unchanged.
  - `chatbot--e2-s7--verify` (`chatbot--e2-s7`, `P0`, **PARTIAL**): The message may transition from `Received` or `Proposed` to `Associated` for that candidate. Verify all remaining scenarios below.
  - `chatbot--e2-s8--verify` (`chatbot--e2-s8`, `P0`, **PARTIAL**): The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
  - `chatbot--e2-s9--AC-2` (`chatbot--e2-s9`, `P0`, **FULL**): R6, R10, R16: WHEN an authorized human reads a revision-zero `Received` intake via `IChatBotClient` before an association stream exists and submits `SkipEmailAssociation`, the Server shall expose immutable capture proof only when `MailboxAssociationContext` is authorized and `Current`, and validate command authority/capture proof independently of the view.
  - `chatbot--e2-s13--verify` (`chatbot--e2-s13`, `P0`, **PARTIAL**): It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
- **Verified Tests (40):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:155` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:155`) — `DataClassContractEvaluatorShouldBindPublishedCatalogAndFailClosedWhenUnapproved`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366`) — `HttpMailboxSourceRecordEndpointShouldEnforceCanonicalUlidAuthAndRedactionPolicy`
  - `tests/Hexalith.ChatBot.Conformance.Tests/MailboxSourceRecordLeakageScanTests.cs:29` (`api`, assert `tests/Hexalith.ChatBot.Conformance.Tests/MailboxSourceRecordLeakageScanTests.cs:29`) — `RealMailboxSourceRecordQueryHandlerResponseShouldContainNoAtOrCrossTenantSentinels`
  - `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45`) — `CapturedMailboxSourcePersistsImmutableReadModelWithZeroProjectAssociationAndSurvivesDerivedOutcomes`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationProjectionTests.cs:27` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationProjectionTests.cs:27`) — `MixedCaptureBatchVerifiesEveryCaptureInOneReadBeforeWriting`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationProjectionTests.cs:107` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationProjectionTests.cs:107`) — `MissingBindingAndSourceDoNotTouchStoreAndRebuildFencesTheWholeCanonicalPrefix`
  - `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs:50` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs:50`) — `RebuildsFromPersistedCapturesWithoutChangingEitherSourceOrTheOtherTenant`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16`) — `ScoreShouldAutoAssociateSingleHighConfidenceAuthorizedCandidate`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46`) — `ScoreShouldClassifyThresholdBandCandidatesForReviewRouting`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81`) — `ScoreShouldFailClosedForConflictingRequiredEvidenceAndNonFiniteWeights`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97`) — `ScoreShouldNotLeakUnauthorizedCandidateNames`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249`) — `UnfinishedRoutesKeepLinksButCannotAttachEvenWithAProjectHint`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61`) — `RoutingStatusEndpointShouldReturnMetadataOnlyNeedsReviewStatusForAuthorizedTenant`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133`) — `HandleAssociationDecisionShouldEmitActorAttributedMetadataOnlyEvent`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234`) — `HandleAssociationDecisionShouldRejectStaleEvidenceAndUnsafeNotes`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939`) — `DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977`) — `OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014`) — `AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:70`) — `AssociationDecision_ConfirmedCandidate_SubmitsMetadataOnlyCommandAndRequeriesStatus`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:125` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:145`) — `AssociationDecision_FailClosedStates_BlockDurableWriteAndSuppressRestrictedEvidence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:202` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:216`) — `AssociationDecision_RemainsUsableAcrossViewportsLocalesAndForcedColors`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:54` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:54`) — `AuthorizedHumanReadsRevisionZeroReceivedIntakeProofBeforeAssociationStreamExists`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:179` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:179`) — `NonAuthoritativeErasedOrCorruptAssociationStreamFailsClosedWithSafeNotFound`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:195` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:195`) — `MachineCallerCannotUseRevisionZeroReceivedFallback`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176`) — `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51`) — `FailureClassificationAcrossAllFiveFamiliesAndSevenStatesShouldCarryCompleteMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160`) — `RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`) — `DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41`) — `TerminalSkippedReprocessShouldVerifyBothWorkflowIdentitiesAndRejectMismatchedOrForgedInputs`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212`) — `TerminalFailedAssociationShouldCreateLinkedReprocessSuccessorWithoutReopeningPredecessor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295`) — `ResumeAfterCandidateRenameAndArchivalShouldRescoreImmutableSourceAndPreservePriorDeferral`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449`) — `RetryMailboxIntakeThroughGatewayShouldConvergeOnSourceIntakeAndRejectTerminalReasons`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135`) — `RetryableFailureShouldEnforceEightRetryCeilingAndDeadLetterOnExhaustion`
  - `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46`) — `EveryRegisteredFamilyMustDeclareAllSixRequiredContractsAndPointToARealEndStateTestMethod`
  - `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29`) — `ReprocessFromAnnotatedSkippedWorkflowShouldBindReservedSuccessorAndOriginalSkipSlot`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38`) — `TerminalSkippedSurfaceShouldRenderRecoveryMetadataAndSubmitLinkedReprocess`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:126`) — `DuplicateMailboxDelivery_SuppressesDuplicateAndKeepsOriginalArtifacts`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:161` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:294`) — `RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:339` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:455`) — `RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord`
- **Remaining Gaps:**
  - Open Story 2.5 High deferral: owner-backed explicit Project ID extraction and mailbox routing rule provenance against canonical capture remain unverified before live activation.
  - Canonical EventStore persistence for chatbot domain commands remains refused by open A13 gate.
  - Open Story 2.8 deferrals remain: F29 (auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation), F9/F59 (ChatBotAttemptRecorder drops 'system' and non-human verified slots to 'unavailable'), F16 (CallerFingerprint raw-JSON mismatch), and F60 (standalone annotation rationale policy).
  - Live.IntegrationTests (5/5) and all 11 ordinary CI test projects (7,518/7,518, including reconciled catalog pins) passed locally with 0 skips, but Recovery.Tests and out-of-process RecoveryGate.Tests fail closed by design at RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync (HTTP 503 canonical_execution_unavailable) while A6/A13 remain open; no fresh hosted four-job recovery bundle exists.
  - ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185 retains an H10 shape-only assertion.

### chatbot--e2--R11 (P0): The system can expose deterministic association reasons and confidence inputs in machine-readable form for UI, CLI, MCP, audit, and test verification.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R11` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:35`
- **Contributing Criteria:**
  - `chatbot--e2-s5--AC-1` (`chatbot--e2-s5`, `P1`, **FULL**): R3, R11. When live AI is disabled or unavailable, deterministic scoring and the admitted review path shall work without an AI call.
  - `chatbot--e2-s5--AC-2` (`chatbot--e2-s5`, `P1`, **FULL**): R3, R11. When the classifier fixtures run, association, task intent and action risk shall use separate implementations, versions, score spaces and fixture data.
  - `chatbot--e2-s5--AC-3` (`chatbot--e2-s5`, `P1`, **PARTIAL**): R3, R11, R16. When candidate generation is measured, record p95 against the ten-second target and identify the workload. Verify the review fallback with a stable identity and next action under simulated delay. Live MVP workload and A9a calibration evidence remain gated on owner qualification.
  - `chatbot--e2-s7--verify` (`chatbot--e2-s7`, `P0`, **PARTIAL**): The message may transition from `Received` or `Proposed` to `Associated` for that candidate. Verify all remaining scenarios below.
  - `chatbot--e2-s8--verify` (`chatbot--e2-s8`, `P0`, **PARTIAL**): The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
  - `chatbot--e2-s9--AC-1` (`chatbot--e2-s9`, `P1`, **FULL**): R4, R5, R11, R12, R16: WHEN live `/association-review/{id}` runs in Chromium + Kestrel across loading, empty, all decisions (`Confirm`, `Reject all`, `Defer`, `Resume`, `Skip`), unauthorized/redacted, degraded, conflict, retryable/quarantined, terminal, freshness transition, keyboard, 200%/400% zoom, phone/tablet/desktop, light/dark/forced-colors, reduced-motion, and EN/FR, the system shall pass WCAG 2.2 AA (axe-core), `.fluent-layout` grid, and Fluent/FrontComposer checks with zero skips.
- **Verified Tests (24):**
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16`) — `ScoreShouldAutoAssociateSingleHighConfidenceAuthorizedCandidate`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46`) — `ScoreShouldClassifyThresholdBandCandidatesForReviewRouting`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:298` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:298`) — `ScoreAsyncShouldFailClosedWhenAuthorizationEvidenceIsUnavailable`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/DeterministicTaskIntentKernelTests.cs:12` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/DeterministicTaskIntentKernelTests.cs:12`) — `DetectShouldCaptureAuthorizedActionIntentWithStableMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/AiActionRiskClassifierTests.cs:21` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/AiActionRiskClassifierTests.cs:21`) — `RiskyActionClassShouldRequireApproval`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:564` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:564`) — `ScoringLatencyP95MeetsTenSecondBudgetForWarmSyntheticAmbiguousWorkload`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81`) — `ScoreShouldFailClosedForConflictingRequiredEvidenceAndNonFiniteWeights`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97`) — `ScoreShouldNotLeakUnauthorizedCandidateNames`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249`) — `UnfinishedRoutesKeepLinksButCannotAttachEvenWithAProjectHint`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61`) — `RoutingStatusEndpointShouldReturnMetadataOnlyNeedsReviewStatusForAuthorizedTenant`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133`) — `HandleAssociationDecisionShouldEmitActorAttributedMetadataOnlyEvent`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234`) — `HandleAssociationDecisionShouldRejectStaleEvidenceAndUnsafeNotes`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939`) — `DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977`) — `OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014`) — `AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:70`) — `AssociationDecision_ConfirmedCandidate_SubmitsMetadataOnlyCommandAndRequeriesStatus`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:125` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:145`) — `AssociationDecision_FailClosedStates_BlockDurableWriteAndSuppressRestrictedEvidence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:202` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:216`) — `AssociationDecision_RemainsUsableAcrossViewportsLocalesAndForcedColors`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47`) — `NeedsReviewRadiogroupComparisonInvalidConfirmMultilineNoteAndSubmissionPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176`) — `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279`) — `InSessionFreshnessTransitionsPreserveFocusAndDisableConfirmWithEvidenceExpired`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496`) — `ResponsiveVisualModesAndBilingualParityPassAxeAndReflow`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549`) — `EmptyDegradedQuarantinedAndTerminalStatesRenderSafeCopyAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626`) — `LoadingUnauthorizedConflictReconciliationRejectDeferAndEligibleResumePassAxe`
- **Remaining Gaps:**
  - Only synthetic warm in-memory candidate generation latency (0.205 ms p95 over 2 Projects) is measured; live MVP workload p95 and A11 SLO chatbot.candidate.generation.latency remain unsupported-pending-a11.
  - Owner-verified A9a calibration (>= 500 messages M0, 95% Wilson CI) remains open.
  - Open Story 2.5 High deferral: owner-backed explicit Project ID extraction and mailbox routing rule provenance against canonical capture remain unverified before live activation.
  - Canonical EventStore persistence for chatbot domain commands remains refused by open A13 gate.
  - Open Story 2.8 deferrals remain: F29 (auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation), F9/F59 (ChatBotAttemptRecorder drops 'system' and non-human verified slots to 'unavailable'), F16 (CallerFingerprint raw-JSON mismatch), and F60 (standalone annotation rationale policy).

### chatbot--e2--R12 (P1): Authorized users can compare candidate project evidence side by side when resolving ambiguous association.

- **Coverage:** `FULL` | **Priority Basis:** `contributors` | **Parent:** `parent R12` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:36`
- **Contributing Criteria:**
  - `chatbot--e2-s9--AC-1` (`chatbot--e2-s9`, `P1`, **FULL**): R4, R5, R11, R12, R16: WHEN live `/association-review/{id}` runs in Chromium + Kestrel across loading, empty, all decisions (`Confirm`, `Reject all`, `Defer`, `Resume`, `Skip`), unauthorized/redacted, degraded, conflict, retryable/quarantined, terminal, freshness transition, keyboard, 200%/400% zoom, phone/tablet/desktop, light/dark/forced-colors, reduced-motion, and EN/FR, the system shall pass WCAG 2.2 AA (axe-core), `.fluent-layout` grid, and Fluent/FrontComposer checks with zero skips.
- **Verified Tests (6):**
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47`) — `NeedsReviewRadiogroupComparisonInvalidConfirmMultilineNoteAndSubmissionPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176`) — `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279`) — `InSessionFreshnessTransitionsPreserveFocusAndDisableConfirmWithEvidenceExpired`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496`) — `ResponsiveVisualModesAndBilingualParityPassAxeAndReflow`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549`) — `EmptyDegradedQuarantinedAndTerminalStatesRenderSafeCopyAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626`) — `LoadingUnauthorizedConflictReconciliationRejectDeferAndEligibleResumePassAxe`

### chatbot--e2--R13 (P0): The system can resolve internal and external email participants to tenant-scoped parties.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R13` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:37`
- **Contributing Criteria:**
  - `chatbot--e2-s4--AC-1` (`chatbot--e2-s4`, `P0`, **FULL**): R13–R17. When the same logical IDs are presented from two tenants, native and API tests shall expose only the owner tenant's authorized records and shall retain safe correlation on denials.
  - `chatbot--e2-s4--AC-2` (`chatbot--e2-s4`, `P0`, **PARTIAL**): R13, R16. When exact owner proof or gate approval is absent, disposable positive fixtures shall not enable product persistence, resolution or new reader scope.
- **Verified Tests (6):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26`) — `ExactSlotsProduceMetadataOnlyEventsAndKeepOwnerVersionSeparate`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71`) — `QuarantineAndResumeReplayPreservePredecessorAndRejectCompetingAndStaleAttempts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38`) — `ResolvesOnlyCurrentExactBindingFromImmutableSource`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168`) — `ForgedSlotsAndMailboxMismatchNeverReachTheDirectory`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22`) — `HandlerShouldProjectTenantPartitionedMetadataOnlyState`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15`) — `ContainmentShowsOnlySafeReviewActionsAndNeverDisplaysAnUnverifiedParty`
- **Remaining Gaps:**
  - Open Story 2.4 deferral: pinned EventStore actor completes NoOp as accepted and appends rejection events on rejection path; A13 no-write typed conflict contract is not yet delivered.
  - Pinned Parties/Tenants owner contracts do not yet prove live email binding or live email-only participation.

### chatbot--e2--R14 (P0): Authorized users can identify unresolved participants for review.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R14` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:38`
- **Contributing Criteria:**
  - `chatbot--e2-s4--AC-1` (`chatbot--e2-s4`, `P0`, **FULL**): R13–R17. When the same logical IDs are presented from two tenants, native and API tests shall expose only the owner tenant's authorized records and shall retain safe correlation on denials.
  - `chatbot--e2-s13--verify` (`chatbot--e2-s13`, `P0`, **PARTIAL**): It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
- **Verified Tests (21):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26`) — `ExactSlotsProduceMetadataOnlyEventsAndKeepOwnerVersionSeparate`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71`) — `QuarantineAndResumeReplayPreservePredecessorAndRejectCompetingAndStaleAttempts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38`) — `ResolvesOnlyCurrentExactBindingFromImmutableSource`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168`) — `ForgedSlotsAndMailboxMismatchNeverReachTheDirectory`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22`) — `HandlerShouldProjectTenantPartitionedMetadataOnlyState`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15`) — `ContainmentShowsOnlySafeReviewActionsAndNeverDisplaysAnUnverifiedParty`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51`) — `FailureClassificationAcrossAllFiveFamiliesAndSevenStatesShouldCarryCompleteMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160`) — `RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`) — `DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41`) — `TerminalSkippedReprocessShouldVerifyBothWorkflowIdentitiesAndRejectMismatchedOrForgedInputs`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212`) — `TerminalFailedAssociationShouldCreateLinkedReprocessSuccessorWithoutReopeningPredecessor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295`) — `ResumeAfterCandidateRenameAndArchivalShouldRescoreImmutableSourceAndPreservePriorDeferral`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449`) — `RetryMailboxIntakeThroughGatewayShouldConvergeOnSourceIntakeAndRejectTerminalReasons`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135`) — `RetryableFailureShouldEnforceEightRetryCeilingAndDeadLetterOnExhaustion`
  - `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46`) — `EveryRegisteredFamilyMustDeclareAllSixRequiredContractsAndPointToARealEndStateTestMethod`
  - `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29`) — `ReprocessFromAnnotatedSkippedWorkflowShouldBindReservedSuccessorAndOriginalSkipSlot`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38`) — `TerminalSkippedSurfaceShouldRenderRecoveryMetadataAndSubmitLinkedReprocess`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:126`) — `DuplicateMailboxDelivery_SuppressesDuplicateAndKeepsOriginalArtifacts`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:161` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:294`) — `RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:339` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:455`) — `RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord`
- **Remaining Gaps:**
  - Live.IntegrationTests (5/5) and all 11 ordinary CI test projects (7,518/7,518, including reconciled catalog pins) passed locally with 0 skips, but Recovery.Tests and out-of-process RecoveryGate.Tests fail closed by design at RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync (HTTP 503 canonical_execution_unavailable) while A6/A13 remain open; no fresh hosted four-job recovery bundle exists.
  - ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185 retains an H10 shape-only assertion.

### chatbot--e2--R15 (P0): External participants can contribute project context through email without requiring MVP external portal access.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R15` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:39`
- **Contributing Criteria:**
  - `chatbot--e2-s4--AC-1` (`chatbot--e2-s4`, `P0`, **FULL**): R13–R17. When the same logical IDs are presented from two tenants, native and API tests shall expose only the owner tenant's authorized records and shall retain safe correlation on denials.
- **Verified Tests (6):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26`) — `ExactSlotsProduceMetadataOnlyEventsAndKeepOwnerVersionSeparate`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71`) — `QuarantineAndResumeReplayPreservePredecessorAndRejectCompetingAndStaleAttempts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38`) — `ResolvesOnlyCurrentExactBindingFromImmutableSource`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168`) — `ForgedSlotsAndMailboxMismatchNeverReachTheDirectory`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22`) — `HandlerShouldProjectTenantPartitionedMetadataOnlyState`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15`) — `ContainmentShowsOnlySafeReviewActionsAndNeverDisplaysAnUnverifiedParty`

### chatbot--e2--R16 (P0): The system can enforce tenant and project authorization before exposing project candidates, files, conversations, approvals, commands, or audit details.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R16` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:40`
- **Contributing Criteria:**
  - `chatbot--e2-s4--AC-1` (`chatbot--e2-s4`, `P0`, **FULL**): R13–R17. When the same logical IDs are presented from two tenants, native and API tests shall expose only the owner tenant's authorized records and shall retain safe correlation on denials.
  - `chatbot--e2-s4--AC-2` (`chatbot--e2-s4`, `P0`, **PARTIAL**): R13, R16. When exact owner proof or gate approval is absent, disposable positive fixtures shall not enable product persistence, resolution or new reader scope.
  - `chatbot--e2-s5--AC-3` (`chatbot--e2-s5`, `P1`, **PARTIAL**): R3, R11, R16. When candidate generation is measured, record p95 against the ten-second target and identify the workload. Verify the review fallback with a stable identity and next action under simulated delay. Live MVP workload and A9a calibration evidence remain gated on owner qualification.
  - `chatbot--e2-s7--verify` (`chatbot--e2-s7`, `P0`, **PARTIAL**): The message may transition from `Received` or `Proposed` to `Associated` for that candidate. Verify all remaining scenarios below.
  - `chatbot--e2-s9--AC-1` (`chatbot--e2-s9`, `P1`, **FULL**): R4, R5, R11, R12, R16: WHEN live `/association-review/{id}` runs in Chromium + Kestrel across loading, empty, all decisions (`Confirm`, `Reject all`, `Defer`, `Resume`, `Skip`), unauthorized/redacted, degraded, conflict, retryable/quarantined, terminal, freshness transition, keyboard, 200%/400% zoom, phone/tablet/desktop, light/dark/forced-colors, reduced-motion, and EN/FR, the system shall pass WCAG 2.2 AA (axe-core), `.fluent-layout` grid, and Fluent/FrontComposer checks with zero skips.
  - `chatbot--e2-s9--AC-2` (`chatbot--e2-s9`, `P0`, **FULL**): R6, R10, R16: WHEN an authorized human reads a revision-zero `Received` intake via `IChatBotClient` before an association stream exists and submits `SkipEmailAssociation`, the Server shall expose immutable capture proof only when `MailboxAssociationContext` is authorized and `Current`, and validate command authority/capture proof independently of the view.
  - `chatbot--e2-s9--AC-3` (`chatbot--e2-s9`, `P0`, **FULL**): R5, R6, R16, R26: WHEN F1 (authority denial), F2 (leave & re-enter), F4 (timeout/degraded submit), F7 (double confirm), or F10 (multiline rationale replay) occur, the system shall clear private state, reauthorize, reconcile, deduplicate, and preserve `\n` byte-identically under automated unit and Chromium tests.
- **Verified Tests (28):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26`) — `ExactSlotsProduceMetadataOnlyEventsAndKeepOwnerVersionSeparate`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71`) — `QuarantineAndResumeReplayPreservePredecessorAndRejectCompetingAndStaleAttempts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38`) — `ResolvesOnlyCurrentExactBindingFromImmutableSource`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168`) — `ForgedSlotsAndMailboxMismatchNeverReachTheDirectory`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22`) — `HandlerShouldProjectTenantPartitionedMetadataOnlyState`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15`) — `ContainmentShowsOnlySafeReviewActionsAndNeverDisplaysAnUnverifiedParty`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:564` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:564`) — `ScoringLatencyP95MeetsTenSecondBudgetForWarmSyntheticAmbiguousWorkload`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46`) — `ScoreShouldClassifyThresholdBandCandidatesForReviewRouting`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16`) — `ScoreShouldAutoAssociateSingleHighConfidenceAuthorizedCandidate`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81`) — `ScoreShouldFailClosedForConflictingRequiredEvidenceAndNonFiniteWeights`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97`) — `ScoreShouldNotLeakUnauthorizedCandidateNames`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249`) — `UnfinishedRoutesKeepLinksButCannotAttachEvenWithAProjectHint`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61`) — `RoutingStatusEndpointShouldReturnMetadataOnlyNeedsReviewStatusForAuthorizedTenant`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47`) — `NeedsReviewRadiogroupComparisonInvalidConfirmMultilineNoteAndSubmissionPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176`) — `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279`) — `InSessionFreshnessTransitionsPreserveFocusAndDisableConfirmWithEvidenceExpired`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496`) — `ResponsiveVisualModesAndBilingualParityPassAxeAndReflow`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549`) — `EmptyDegradedQuarantinedAndTerminalStatesRenderSafeCopyAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626`) — `LoadingUnauthorizedConflictReconciliationRejectDeferAndEligibleResumePassAxe`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:54` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:54`) — `AuthorizedHumanReadsRevisionZeroReceivedIntakeProofBeforeAssociationStreamExists`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:179` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:179`) — `NonAuthoritativeErasedOrCorruptAssociationStreamFailsClosedWithSafeNotFound`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:195` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:195`) — `MachineCallerCannotUseRevisionZeroReceivedFallback`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72`) — `F2_LeaveActionClearsAllPrivateCircuitStateAndForcesFreshLoadOnReEntry`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98`) — `F4_TimeoutOrDependencyDegradedLocksRoundUntilRefreshAndPreservesDraftWhenRoundRemainsOpen`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380`) — `F7_RapidDoubleConfirmEmitsStrictlyOneHttpRequestAndOneResult`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427`) — `F10_ServiceDelegatesDirectlyToAssociationNotePolicyForMultilineRationale`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403`) — `DeferralsF1AuthorityDenialF2LeaveReentryAndF7DoubleConfirmHoldInBrowser`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264`) — `HandleAssociateEmailToProjectShouldPreserveMultilineRationaleAcrossJsonAndReplay`
- **Remaining Gaps:**
  - Open Story 2.4 deferral: pinned EventStore actor completes NoOp as accepted and appends rejection events on rejection path; A13 no-write typed conflict contract is not yet delivered.
  - Pinned Parties/Tenants owner contracts do not yet prove live email binding or live email-only participation.
  - Only synthetic warm in-memory candidate generation latency (0.205 ms p95 over 2 Projects) is measured; live MVP workload p95 and A11 SLO chatbot.candidate.generation.latency remain unsupported-pending-a11.
  - Owner-verified A9a calibration (>= 500 messages M0, 95% Wilson CI) remains open.
  - Open Story 2.5 High deferral: owner-backed explicit Project ID extraction and mailbox routing rule provenance against canonical capture remain unverified before live activation.
  - Canonical EventStore persistence for chatbot domain commands remains refused by open A13 gate.

### chatbot--e2--R17 (P0): The system can block unresolved or unauthorized actors from accessing project files, creating task requests, triggering commands, or sending outbound communication.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R17` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:41`
- **Contributing Criteria:**
  - `chatbot--e2-s4--AC-1` (`chatbot--e2-s4`, `P0`, **FULL**): R13–R17. When the same logical IDs are presented from two tenants, native and API tests shall expose only the owner tenant's authorized records and shall retain safe correlation on denials.
- **Verified Tests (6):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26`) — `ExactSlotsProduceMetadataOnlyEventsAndKeepOwnerVersionSeparate`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71`) — `QuarantineAndResumeReplayPreservePredecessorAndRejectCompetingAndStaleAttempts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38`) — `ResolvesOnlyCurrentExactBindingFromImmutableSource`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168`) — `ForgedSlotsAndMailboxMismatchNeverReachTheDirectory`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22`) — `HandlerShouldProjectTenantPartitionedMetadataOnlyState`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15`) — `ContainmentShowsOnlySafeReviewActionsAndNeverDisplaysAnUnverifiedParty`

### chatbot--e2--R18 (P0): Tenant administrators can configure governed mailbox participation rules.

- **Coverage:** `FULL` | **Priority Basis:** `contributors` | **Parent:** `parent R18` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:42`
- **Contributing Criteria:**
  - `chatbot--e2-s1--AC-1` (`chatbot--e2-s1`, `P0`, **FULL**): R18/NFR35: WHEN `GrantChatBotAdminRole`, `ConfigureMailboxSource`, `UpdateTenantPolicy`, or `GrantServiceClientPermission` runs in production while A6 or A13 is open, existing `TenantPolicyPersistenceGate` and `ChatBotAdmissionEvidenceValidator` fail-closed refusals shall remain active and unweakened.
  - `chatbot--e2-s1--AC-2` (`chatbot--e2-s1`, `P0`, **FULL**): R18/R19/NFR4: WHEN any Story 2.1 command, grant, degradation decision, or audit envelope is serialized or returned, the system shall emit metadata-only tokens with zero raw secrets, bearer tokens, email bodies, or `@`-bearing PII.
  - `chatbot--e2-s1--AC-3` (`chatbot--e2-s1`, `P1`, **FULL**): R18/R19/ARCH-11: WHEN the solution builds in Release package mode and runs the Architecture, Contracts, Client, Server, Workers, and Conformance lanes plus `RecoveryMailboxOwnerProvisionerTests`, all tests shall pass with 0 warnings and 0 skipped tests.
- **Verified Tests (9):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:52` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:52`) — `TwoOwnerBootstrapGrantVerifiesBothTenantOwnersAndReplaysReceiptScope`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:113` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:113`) — `TwoOwnerBootstrapGrantRejectsViolations`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:202` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:202`) — `MailboxAdminCannotEscalateToTenantAdminPolicyOrProjectOperations`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:21` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:21`) — `WorkerBlocksGraphFetchAndPersistsZeroEmailRecordsWhenSourceIsNotActive`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:252` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:252`) — `MailboxIngestionClientValidatorEnforcesSingleMailboxExactPermissionsServiceActorAndRejectsDuplicateJsonKeys`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:341` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:341`) — `AggregateEnforces90DayTtlAtomicRotationMonotonicGenerationAfterRevocationAndNoFallback`
  - `tests/Hexalith.ChatBot.Contracts.Tests/MailboxProvisioningContractsTests.cs:30` (`unit`, assert `tests/Hexalith.ChatBot.Contracts.Tests/MailboxProvisioningContractsTests.cs:30`) — `MailboxParticipationModeShouldRejectPermissiveAndNonWireValues`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:47` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:47`) — `DegradedOrBlockedSourceRemainsIsolatedFromActiveSiblingMailboxAndSiblingTenant`
  - `tests/Hexalith.ChatBot.IntegrationTests/Recovery/RecoveryMailboxOwnerProvisionerTests.cs:18` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/Recovery/RecoveryMailboxOwnerProvisionerTests.cs:18`) — `RecoveryMailboxGrantCommandsShouldPassOwnerValidationAndKeepProbeScope`

### chatbot--e2--R19 (P0): Authorized administrators can configure service-client access for CLI, MCP, background workers, mailbox events, and AI actors.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R19` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:43`
- **Contributing Criteria:**
  - `chatbot--e2-s1--AC-2` (`chatbot--e2-s1`, `P0`, **FULL**): R18/R19/NFR4: WHEN any Story 2.1 command, grant, degradation decision, or audit envelope is serialized or returned, the system shall emit metadata-only tokens with zero raw secrets, bearer tokens, email bodies, or `@`-bearing PII.
  - `chatbot--e2-s1--AC-3` (`chatbot--e2-s1`, `P1`, **FULL**): R18/R19/ARCH-11: WHEN the solution builds in Release package mode and runs the Architecture, Contracts, Client, Server, Workers, and Conformance lanes plus `RecoveryMailboxOwnerProvisionerTests`, all tests shall pass with 0 warnings and 0 skipped tests.
- **Verified Tests (6):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:252` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:252`) — `MailboxIngestionClientValidatorEnforcesSingleMailboxExactPermissionsServiceActorAndRejectsDuplicateJsonKeys`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:341` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:341`) — `AggregateEnforces90DayTtlAtomicRotationMonotonicGenerationAfterRevocationAndNoFallback`
  - `tests/Hexalith.ChatBot.Contracts.Tests/MailboxProvisioningContractsTests.cs:30` (`unit`, assert `tests/Hexalith.ChatBot.Contracts.Tests/MailboxProvisioningContractsTests.cs:30`) — `MailboxParticipationModeShouldRejectPermissiveAndNonWireValues`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:47` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:47`) — `DegradedOrBlockedSourceRemainsIsolatedFromActiveSiblingMailboxAndSiblingTenant`
  - `tests/Hexalith.ChatBot.IntegrationTests/Recovery/RecoveryMailboxOwnerProvisionerTests.cs:18` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/Recovery/RecoveryMailboxOwnerProvisionerTests.cs:18`) — `RecoveryMailboxGrantCommandsShouldPassOwnerValidationAndKeepProbeScope`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:52` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:52`) — `TwoOwnerBootstrapGrantVerifiesBothTenantOwnersAndReplaysReceiptScope`

### chatbot--e2--R20 (P0): The system can record consent or lawful-basis metadata where tenant policy requires it for external participants, retained email content, attachments, and AI processing.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R20` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:44`
- **Contributing Criteria:**
  - `chatbot--e2-s2--AC-3` (`chatbot--e2-s2`, `P0`, **FULL**): R20: WHEN consent or lawful basis is required by tenant policy, the system shall record basis, purpose, policy version, retention class, and evidence reference before protected persistence, and block missing basis fail-closed while preserving safe diagnostics.
- **Verified Tests (3):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:115` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:115`) — `ConsentEvaluatorShouldReuseConsentGateAndBlockMissingOrInactiveBasis`
  - `tests/Hexalith.ChatBot.Conformance.Tests/ConsentLawfulBasisLeakageScanTests.cs:22` (`api`, assert `tests/Hexalith.ChatBot.Conformance.Tests/ConsentLawfulBasisLeakageScanTests.cs:22`) — `ConsentContractSerializationCarriesNoCrossTenantSentinel`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183`) — `GatewayPreIdempotencyValidationShouldFailClosedWithoutPoisoningAndAllowRemediation`

### chatbot--e2--R21 (P0): The system can preserve source evidence used for association, authorization, approval, rejection, refusal, correction, retry, and audit investigation with retention boundaries and redaction behavior.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R71` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:45`
- **Contributing Criteria:**
  - `chatbot--e2-s8--verify` (`chatbot--e2-s8`, `P0`, **PARTIAL**): The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
  - `chatbot--e2-s10--AC-3` (`chatbot--e2-s10`, `P0`, **FULL**): R7, R21 (ARCH-25, NFR16, NFR17): WHILE an association is in `Correcting`, the system shall block authoritative use, AI context packaging/proposals/execution, task conversions, outbound communication, and governed boundary effects and mark permitted Project-context and file views stale until all required stores acknowledge the corrected source version.
  - `chatbot--e2-s10--AC-5` (`chatbot--e2-s10`, `P1`, **PARTIAL**): R7, R21, R23 (NFR47, NFR48, NFR60, NFR70, UX-DR34, UX-DR47, UX-DR59): WHEN the live S2 correction entry surface handles eligibility, validation, stale revision, permission denial, uncertain timeout, or accepted `Correcting`, the system shall preserve source evidence and valid drafts, focus linked error summaries, display predecessor/successor identity and safe next action without implying propagation completion, and pass EN/FR keyboard and axe-core checks on live Kestrel + Chromium.
  - `chatbot--e2-s11--verify` (`chatbot--e2-s11`, `P0`, **PARTIAL**): The aggregate freezes a complete versioned impact manifest covering every affected ChatBot store, Conversations/Folders record, approved or executed action, appended message, converted intent, sent mail, external or tool effect, and file disclosure. Verify all remaining scenarios below.
  - `chatbot--e2-s13--verify` (`chatbot--e2-s13`, `P0`, **PARTIAL**): It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
- **Verified Tests (39):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133`) — `HandleAssociationDecisionShouldEmitActorAttributedMetadataOnlyEvent`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234`) — `HandleAssociationDecisionShouldRejectStaleEvidenceAndUnsafeNotes`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939`) — `DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977`) — `OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014`) — `AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:70`) — `AssociationDecision_ConfirmedCandidate_SubmitsMetadataOnlyCommandAndRequeriesStatus`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:125` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:145`) — `AssociationDecision_FailClosedStates_BlockDurableWriteAndSuppressRestrictedEvidence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:202` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:216`) — `AssociationDecision_RemainsUsableAcrossViewportsLocalesAndForcedColors`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:55` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:55`) — `Seam1_ReadinessPolicyAndReadMapperBlockBothPriorAndTargetProjectsDuringActiveCorrection`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:263` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:263`) — `Seam3_AiContextPackageAssemblerExcludesCorrectingItemsWithCorrectedContextStaleWhileRemainingPure`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:294` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:294`) — `Seam4_AiApprovalGateAndAuthorizationStageBlockAiDuringActiveCorrection`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:339` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:339`) — `Seam5_TaskIntentAuthorizationBlocksWithStaleCorrectedContext`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:372` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:372`) — `Seam6_OutboundDraftIsBlockedAtAuthorizationDuringActiveCorrection`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:869` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:869`) — `Story210CorrectionEntryCommitValidationConflictTimeoutAndAuthDenialPassAxe`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29`) — `CorrectionCommitsCompleteScopeBeforeStartAndRefusesSubstitution`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64`) — `OnlyTheFrozenActorMaySubmitAVersionedAuditedReceipt`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23`) — `DelayedVectorOwnerCanVerifyTheRebuildAndComplete`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88`) — `MissingOwnerAuditPreventsAcknowledgement`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233`) — `RoutingExposesOnlyAuthorizedProgressAndBothProjectsRemainBlockedUntilCompletion`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063`) — `CorrectionProgressRetainsFailuresAndIncidentsAfterCompletionAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22`) — `KeyboardOpensCurrentAssociationProgressAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:46` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:78`) — `CorrectionPropagation_SubmissionBlocksStaleContextUntilRequiredStoresAcknowledge`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:134` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:154`) — `CorrectionPropagation_DelayedStateRaisesP2SignalAndCompletesSameWorkflowInstance`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:188` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:205`) — `CorrectionPropagation_FailClosedDependenciesBlockDurableWriteWithCatalogReasons`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51`) — `FailureClassificationAcrossAllFiveFamiliesAndSevenStatesShouldCarryCompleteMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160`) — `RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`) — `DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41`) — `TerminalSkippedReprocessShouldVerifyBothWorkflowIdentitiesAndRejectMismatchedOrForgedInputs`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212`) — `TerminalFailedAssociationShouldCreateLinkedReprocessSuccessorWithoutReopeningPredecessor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295`) — `ResumeAfterCandidateRenameAndArchivalShouldRescoreImmutableSourceAndPreservePriorDeferral`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449`) — `RetryMailboxIntakeThroughGatewayShouldConvergeOnSourceIntakeAndRejectTerminalReasons`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135`) — `RetryableFailureShouldEnforceEightRetryCeilingAndDeadLetterOnExhaustion`
  - `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46`) — `EveryRegisteredFamilyMustDeclareAllSixRequiredContractsAndPointToARealEndStateTestMethod`
  - `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29`) — `ReprocessFromAnnotatedSkippedWorkflowShouldBindReservedSuccessorAndOriginalSkipSlot`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38`) — `TerminalSkippedSurfaceShouldRenderRecoveryMetadataAndSubmitLinkedReprocess`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:126`) — `DuplicateMailboxDelivery_SuppressesDuplicateAndKeepsOriginalArtifacts`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:161` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:294`) — `RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:339` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:455`) — `RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord`
- **Remaining Gaps:**
  - Open Story 2.8 deferrals remain: F29 (auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation), F9/F59 (ChatBotAttemptRecorder drops 'system' and non-human verified slots to 'unavailable'), F16 (CallerFingerprint raw-JSON mismatch), and F60 (standalone annotation rationale policy).
  - Manual screen-reader verification required by NFR60 for the M1 correction surface remains NOT VERIFIED.
  - AssociationReviewEffectsTests.cs:676 contains an H3 SUT-output-branched conditional assertion.
  - Conversations and Folders owner reassignment/compensation commands and authenticated acknowledgements remain unaccepted under open A13 (controlled simulated owners only).
  - Cross-process P2 alert delivery (DW-63 process-local sink), production p95 latency (NFR17a/A11), and manual screen-reader verification remain NOT VERIFIED.
  - Live.IntegrationTests (5/5) and all 11 ordinary CI test projects (7,518/7,518, including reconciled catalog pins) passed locally with 0 skips, but Recovery.Tests and out-of-process RecoveryGate.Tests fail closed by design at RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync (HTTP 503 canonical_execution_unavailable) while A6/A13 remain open; no fresh hosted four-job recovery bundle exists.
  - ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185 retains an H10 shape-only assertion.

### chatbot--e2--R22 (P0): Authorized users can append human notes or resolution rationale through `AddWorkflowResolutionAnnotation`, linked to an existing canonical association, participant, approval, retry, quarantine, or correction envelope. An annotation is non-authoritative, cannot alter the recorded decision, and cannot satisfy or repair missing canonical audit completeness.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R73` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:46`
- **Contributing Criteria:**
  - `chatbot--e2-s8--verify` (`chatbot--e2-s8`, `P0`, **PARTIAL**): The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
- **Verified Tests (8):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133`) — `HandleAssociationDecisionShouldEmitActorAttributedMetadataOnlyEvent`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234`) — `HandleAssociationDecisionShouldRejectStaleEvidenceAndUnsafeNotes`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939`) — `DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977`) — `OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014`) — `AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:70`) — `AssociationDecision_ConfirmedCandidate_SubmitsMetadataOnlyCommandAndRequeriesStatus`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:125` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:145`) — `AssociationDecision_FailClosedStates_BlockDurableWriteAndSuppressRestrictedEvidence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:202` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:216`) — `AssociationDecision_RemainsUsableAcrossViewportsLocalesAndForcedColors`
- **Remaining Gaps:**
  - Open Story 2.8 deferrals remain: F29 (auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation), F9/F59 (ChatBotAttemptRecorder drops 'system' and non-human verified slots to 'unavailable'), F16 (CallerFingerprint raw-JSON mismatch), and F60 (standalone annotation rationale policy).

### chatbot--e2--R23 (P0): Authorized users can supersede reversible human decisions where policy permits while preserving the original decision in audit history.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R74` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:47`
- **Contributing Criteria:**
  - `chatbot--e2-s10--AC-1` (`chatbot--e2-s10`, `P0`, **PARTIAL**): R7, R8, R23 (FR7, FR8, FR63, FR90): WHEN an authorized Project owner submits `CorrectEmailProjectAssociation` with target, rationale, evidence, `operation_id`, `decisionSlotId`, and `expectedRevision`, the system shall validate current tenant, workflow, intake, source/target Project authority, policy, source, evidence, and reversibility through `CommandGateway`, deny invalid/stale/unauthorized/unsupported/irreversible attempts before state change with a safe reason, and commit an immutable superseding correction entering `Correcting` with distinct predecessor/successor identity while leaving original source and prior decisions unchanged.
  - `chatbot--e2-s10--AC-2` (`chatbot--e2-s10`, `P0`, **FULL**): R8, R23 (FR90, NFR15): WHEN concurrent corrections or competing workflow decisions target the same `expectedRevision` or `decisionSlotId`, the system shall commit the first winner, return the stored outcome for equivalent duplicates, reject competing attempts with a typed 409 conflict, and never produce two current associations or mutate history.
  - `chatbot--e2-s10--AC-5` (`chatbot--e2-s10`, `P1`, **PARTIAL**): R7, R21, R23 (NFR47, NFR48, NFR60, NFR70, UX-DR34, UX-DR47, UX-DR59): WHEN the live S2 correction entry surface handles eligibility, validation, stale revision, permission denial, uncertain timeout, or accepted `Correcting`, the system shall preserve source evidence and valid drafts, focus linked error summaries, display predecessor/successor identity and safe next action without implying propagation completion, and pass EN/FR keyboard and axe-core checks on live Kestrel + Chromium.
- **Verified Tests (5):**
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:42` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:42`) — `EligibleCorrectionCommitsImmediatelyToCorrectingWithDistinctIdAndPreservesDecisionHistory`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:147` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:147`) — `AuthorizerMustDenyCorrectionWhenAnyRequiredScopeOrHumanUiOriginIsMissing`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:24` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:24`) — `CrossActorCompetingCorrectionsOnSameRevisionShouldElectOneWinnerReplayWinnerAndConflictCompetitor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:131` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:131`) — `CompetingAnnotationAndCorrectionOnSameRevisionSlotShouldElectOneWinnerAndConflictCompetitor`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:869` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:869`) — `Story210CorrectionEntryCommitValidationConflictTimeoutAndAuthDenialPassAxe`
- **Remaining Gaps:**
  - Live owner participation and canonical EventStore correction commits remain NOT VERIFIED under open A6/A13 gates (F30 is resolved and verified in AssociationProjectionTests and ChatBotProjectionFanOutEndpointsTests).
  - Manual screen-reader verification required by NFR60 for the M1 correction surface remains NOT VERIFIED.
  - AssociationReviewEffectsTests.cs:676 contains an H3 SUT-output-branched conditional assertion.

### chatbot--e2--R24 (P0): The system can detect duplicate mailbox delivery and avoid duplicate project artifacts.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R75` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:48`
- **Contributing Criteria:**
  - `chatbot--e2-s2--AC-5` (`chatbot--e2-s2`, `P0`, **FULL**): R24: WHEN duplicate `tenant + mailbox + provider message/event identity` arrives, equivalent content shall return the single stored outcome with zero duplicate artifacts or capture audit decisions, and differing content shall fail closed with `idempotency_conflict_message_intake`.
  - `chatbot--e2-s13--verify` (`chatbot--e2-s13`, `P0`, **PARTIAL**): It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
- **Verified Tests (16):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183`) — `GatewayPreIdempotencyValidationShouldFailClosedWithoutPoisoningAndAllowRemediation`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160`) — `RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`) — `DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51`) — `FailureClassificationAcrossAllFiveFamiliesAndSevenStatesShouldCarryCompleteMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41`) — `TerminalSkippedReprocessShouldVerifyBothWorkflowIdentitiesAndRejectMismatchedOrForgedInputs`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212`) — `TerminalFailedAssociationShouldCreateLinkedReprocessSuccessorWithoutReopeningPredecessor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295`) — `ResumeAfterCandidateRenameAndArchivalShouldRescoreImmutableSourceAndPreservePriorDeferral`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449`) — `RetryMailboxIntakeThroughGatewayShouldConvergeOnSourceIntakeAndRejectTerminalReasons`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135`) — `RetryableFailureShouldEnforceEightRetryCeilingAndDeadLetterOnExhaustion`
  - `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46`) — `EveryRegisteredFamilyMustDeclareAllSixRequiredContractsAndPointToARealEndStateTestMethod`
  - `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29`) — `ReprocessFromAnnotatedSkippedWorkflowShouldBindReservedSuccessorAndOriginalSkipSlot`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38`) — `TerminalSkippedSurfaceShouldRenderRecoveryMetadataAndSubmitLinkedReprocess`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:126`) — `DuplicateMailboxDelivery_SuppressesDuplicateAndKeepsOriginalArtifacts`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:161` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:294`) — `RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:339` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:455`) — `RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord`
- **Remaining Gaps:**
  - Live.IntegrationTests (5/5) and all 11 ordinary CI test projects (7,518/7,518, including reconciled catalog pins) passed locally with 0 skips, but Recovery.Tests and out-of-process RecoveryGate.Tests fail closed by design at RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync (HTTP 503 canonical_execution_unavailable) while A6/A13 remain open; no fresh hosted four-job recovery bundle exists.
  - ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185 retains an H10 shape-only assertion.

### chatbot--e2--R25 (P0): The system exposes the family-specific retry/recovery commands in §Shared Workflow Contract for failed mailbox intake, attachment capture, association reprocessing, approved-action/command pre-commit failure, audit projection rebuild, notification delivery, and data-subject/retention work. Approval decisions are immutable and are revised or superseded through their named successor commands, never retried in place.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R76` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:49`
- **Contributing Criteria:**
  - `chatbot--e2-s13--verify` (`chatbot--e2-s13`, `P0`, **PARTIAL**): It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
- **Verified Tests (15):**
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51`) — `FailureClassificationAcrossAllFiveFamiliesAndSevenStatesShouldCarryCompleteMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160`) — `RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`) — `DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41`) — `TerminalSkippedReprocessShouldVerifyBothWorkflowIdentitiesAndRejectMismatchedOrForgedInputs`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212`) — `TerminalFailedAssociationShouldCreateLinkedReprocessSuccessorWithoutReopeningPredecessor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295`) — `ResumeAfterCandidateRenameAndArchivalShouldRescoreImmutableSourceAndPreservePriorDeferral`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449`) — `RetryMailboxIntakeThroughGatewayShouldConvergeOnSourceIntakeAndRejectTerminalReasons`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135`) — `RetryableFailureShouldEnforceEightRetryCeilingAndDeadLetterOnExhaustion`
  - `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46`) — `EveryRegisteredFamilyMustDeclareAllSixRequiredContractsAndPointToARealEndStateTestMethod`
  - `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29`) — `ReprocessFromAnnotatedSkippedWorkflowShouldBindReservedSuccessorAndOriginalSkipSlot`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38`) — `TerminalSkippedSurfaceShouldRenderRecoveryMetadataAndSubmitLinkedReprocess`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:126`) — `DuplicateMailboxDelivery_SuppressesDuplicateAndKeepsOriginalArtifacts`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:161` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:294`) — `RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:339` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:455`) — `RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord`
- **Remaining Gaps:**
  - Live.IntegrationTests (5/5) and all 11 ordinary CI test projects (7,518/7,518, including reconciled catalog pins) passed locally with 0 skips, but Recovery.Tests and out-of-process RecoveryGate.Tests fail closed by design at RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync (HTTP 503 canonical_execution_unavailable) while A6/A13 remain open; no fresh hosted four-job recovery bundle exists.
  - ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185 retains an H10 shape-only assertion.

### chatbot--e2--R26 (P0): The system can surface terminal and non-terminal failure states to authorized users.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R77` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:50`
- **Contributing Criteria:**
  - `chatbot--e2-s9--AC-3` (`chatbot--e2-s9`, `P0`, **FULL**): R5, R6, R16, R26: WHEN F1 (authority denial), F2 (leave & re-enter), F4 (timeout/degraded submit), F7 (double confirm), or F10 (multiline rationale replay) occur, the system shall clear private state, reauthorize, reconcile, deduplicate, and preserve `\n` byte-identically under automated unit and Chromium tests.
  - `chatbot--e2-s11--verify` (`chatbot--e2-s11`, `P0`, **PARTIAL**): The aggregate freezes a complete versioned impact manifest covering every affected ChatBot store, Conversations/Folders record, approved or executed action, appended message, converted intent, sent mail, external or tool effect, and file disclosure. Verify all remaining scenarios below.
  - `chatbot--e2-s12--verify` (`chatbot--e2-s12`, `P0`, **PARTIAL**): The Dapr Workflow runtime is explicitly registered, health-checked, and wired to the tenant-partitioned `chatbot-workflow-statestore`, required pub/sub, EventStore writer, and ChatBot-owned store adapters. Verify all remaining scenarios below.
  - `chatbot--e2-s13--verify` (`chatbot--e2-s13`, `P0`, **PARTIAL**): It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
- **Verified Tests (37):**
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72`) — `F2_LeaveActionClearsAllPrivateCircuitStateAndForcesFreshLoadOnReEntry`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98`) — `F4_TimeoutOrDependencyDegradedLocksRoundUntilRefreshAndPreservesDraftWhenRoundRemainsOpen`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380`) — `F7_RapidDoubleConfirmEmitsStrictlyOneHttpRequestAndOneResult`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427`) — `F10_ServiceDelegatesDirectlyToAssociationNotePolicyForMultilineRationale`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403`) — `DeferralsF1AuthorityDenialF2LeaveReentryAndF7DoubleConfirmHoldInBrowser`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264`) — `HandleAssociateEmailToProjectShouldPreserveMultilineRationaleAcrossJsonAndReplay`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29`) — `CorrectionCommitsCompleteScopeBeforeStartAndRefusesSubstitution`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64`) — `OnlyTheFrozenActorMaySubmitAVersionedAuditedReceipt`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23`) — `DelayedVectorOwnerCanVerifyTheRebuildAndComplete`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88`) — `MissingOwnerAuditPreventsAcknowledgement`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233`) — `RoutingExposesOnlyAuthorizedProgressAndBothProjectsRemainBlockedUntilCompletion`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063`) — `CorrectionProgressRetainsFailuresAndIncidentsAfterCompletionAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22`) — `KeyboardOpensCurrentAssociationProgressAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:46` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:78`) — `CorrectionPropagation_SubmissionBlocksStaleContextUntilRequiredStoresAcknowledge`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:134` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:154`) — `CorrectionPropagation_DelayedStateRaisesP2SignalAndCompletesSameWorkflowInstance`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:188` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:205`) — `CorrectionPropagation_FailClosedDependenciesBlockDurableWriteWithCatalogReasons`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:64` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:64`) — `WorkflowOptionsMustRejectRelaxedRetryCeilingsCapsAndUnapprovedVersions`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:81`) — `UnknownOwnerFailureCodeFailsClosedWithoutBlindRetriesAndKeepsZeroRetryCount`
  - `tests/Hexalith.ChatBot.Architecture.Tests/CorrectionPropagationWorkflowArchitectureTests.cs:8` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/CorrectionPropagationWorkflowArchitectureTests.cs:8`) — `DaprWorkflowTypesStayInsideServerWorkflowRuntimeLayer`
  - `tests/Hexalith.ChatBot.Conformance.Tests/CorrectionPropagationWorkflowConformanceTests.cs:8` (`unit`, assert `tests/Hexalith.ChatBot.Conformance.Tests/CorrectionPropagationWorkflowConformanceTests.cs:8`) — `ProductionStoryMustRegisterHostedDaprWorkflowRuntime`
  - `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:30` (`e2e`, assert `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:30`) — `CorrectionPropagationWorkflowRuntimeShouldBeHealthyInRealDaprTopology`
  - `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:36` (`e2e`, assert `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:36`) — `CorrectionPropagationHostedWorkflowShouldPassSixScenarioMatrixInRealDaprTopology`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51`) — `FailureClassificationAcrossAllFiveFamiliesAndSevenStatesShouldCarryCompleteMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160`) — `RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`) — `DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41`) — `TerminalSkippedReprocessShouldVerifyBothWorkflowIdentitiesAndRejectMismatchedOrForgedInputs`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212`) — `TerminalFailedAssociationShouldCreateLinkedReprocessSuccessorWithoutReopeningPredecessor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295`) — `ResumeAfterCandidateRenameAndArchivalShouldRescoreImmutableSourceAndPreservePriorDeferral`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449`) — `RetryMailboxIntakeThroughGatewayShouldConvergeOnSourceIntakeAndRejectTerminalReasons`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135`) — `RetryableFailureShouldEnforceEightRetryCeilingAndDeadLetterOnExhaustion`
  - `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46`) — `EveryRegisteredFamilyMustDeclareAllSixRequiredContractsAndPointToARealEndStateTestMethod`
  - `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29`) — `ReprocessFromAnnotatedSkippedWorkflowShouldBindReservedSuccessorAndOriginalSkipSlot`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38`) — `TerminalSkippedSurfaceShouldRenderRecoveryMetadataAndSubmitLinkedReprocess`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:126`) — `DuplicateMailboxDelivery_SuppressesDuplicateAndKeepsOriginalArtifacts`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:161` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:294`) — `RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:339` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:455`) — `RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord`
- **Remaining Gaps:**
  - Conversations and Folders owner reassignment/compensation commands and authenticated acknowledgements remain unaccepted under open A13 (controlled simulated owners only).
  - Cross-process P2 alert delivery (DW-63 process-local sink), production p95 latency (NFR17a/A11), and manual screen-reader verification remain NOT VERIFIED.
  - Live 6-scenario Dapr/Redis workflow matrix ran over a test-scoped controlled ICorrectionPropagationCommandWriter while canonical EventStore chatbot writes remain refused by A13 (Live.IntegrationTests passed 5/5 locally with 0 skips).
  - RequiredTopologyTests.cs:8 has H4 unreset static deadline state and CorrectionPropagationHostedTopologyLiveTests.cs:572 has H1 750ms hard wait + H2 live clock.
  - Source-mapped Debug full-solution build remains NOT VERIFIED (blocked by dirty references/* submodule HXW004).
  - Live.IntegrationTests (5/5) and all 11 ordinary CI test projects (7,518/7,518, including reconciled catalog pins) passed locally with 0 skips, but Recovery.Tests and out-of-process RecoveryGate.Tests fail closed by design at RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync (HTTP 503 canonical_execution_unavailable) while A6/A13 remain open; no fresh hosted four-job recovery bundle exists.
  - ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185 retains an H10 shape-only assertion.

### chatbot--e2--R27 (P0): The system can separate immutable source records from derived project projections and rebuild derived projections from source records when needed.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R110` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:51`
- **Contributing Criteria:**
  - `chatbot--e2-s3--AC-2` (`chatbot--e2-s3`, `P0`, **PARTIAL**): R27. When exact-candidate proof is absent, live qualification shall remain blocked even if disposable qualification tests pass.
- **Verified Tests (2):**
  - `tests/Hexalith.ChatBot.Conformance.Tests/MailboxAssociationContextIsolationTests.cs:27` (`api`, assert `tests/Hexalith.ChatBot.Conformance.Tests/MailboxAssociationContextIsolationTests.cs:27`) — `HttpEnforcesTenantScopeAndCannotClaimCurrentOnAnUnqualifiedStore`
  - `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs:50` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs:50`) — `RebuildsFromPersistedCapturesWithoutChangingEitherSourceOrTheOtherTenant`
- **Remaining Gaps:**
  - Story 2.3 plan retains unchecked task docs/adrs/projection-rebuild-validation.md and two High platform deferrals (EventStore 5.8 raw-fingerprint marker lock before handler check; GlobalAdministrator-only admin replay coupling domain and projection names).
  - NativeMailboxAssociationProjectionTests conditionally skips when live Redis/Dapr endpoints are not mounted, and production product binding remains disabled pending A6/A13.

### chatbot--e2--R28 (P0): **Correction propagation contract (M0/M1).** `CorrectEmailProjectAssociation` freezes a versioned correction impact manifest covering every ChatBot-derived store, source-owned Conversations/Folders record, and effectful consequence of the prior association, including approved/executed AI actions, appended messages, converted intents, sent mail, external/tool effects, and file disclosures. ChatBot orchestrates only owner-supported commands: Conversations and Folders retain mutation authority, and their required reassignment/compensation commands and authenticated acknowledgements remain an open A13 M0 gate. Every item records repair/rebuild completion or an explicit irreversible-effect disposition of `contained`, `compensation-required`, or `cannot-repair`. The canonical path is `Associated -> Correcting -> CorrectionDelayed | Corrected`; `Corrected` is terminal only after the complete manifest is dispositioned. AI actions cannot use any affected source/destination context until completion, and audit preserves the predecessor, manifest, owner acknowledgements, and outcomes.

- **Coverage:** `PARTIAL` | **Priority Basis:** `contributors` | **Parent:** `parent R111` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:52`
- **Contributing Criteria:**
  - `chatbot--e2-s11--verify` (`chatbot--e2-s11`, `P0`, **PARTIAL**): The aggregate freezes a complete versioned impact manifest covering every affected ChatBot store, Conversations/Folders record, approved or executed action, appended message, converted intent, sent mail, external or tool effect, and file disclosure. Verify all remaining scenarios below.
  - `chatbot--e2-s12--verify` (`chatbot--e2-s12`, `P0`, **PARTIAL**): The Dapr Workflow runtime is explicitly registered, health-checked, and wired to the tenant-partitioned `chatbot-workflow-statestore`, required pub/sub, EventStore writer, and ChatBot-owned store adapters. Verify all remaining scenarios below.
- **Verified Tests (16):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29`) — `CorrectionCommitsCompleteScopeBeforeStartAndRefusesSubstitution`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64`) — `OnlyTheFrozenActorMaySubmitAVersionedAuditedReceipt`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23`) — `DelayedVectorOwnerCanVerifyTheRebuildAndComplete`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88`) — `MissingOwnerAuditPreventsAcknowledgement`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233`) — `RoutingExposesOnlyAuthorizedProgressAndBothProjectsRemainBlockedUntilCompletion`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063`) — `CorrectionProgressRetainsFailuresAndIncidentsAfterCompletionAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22`) — `KeyboardOpensCurrentAssociationProgressAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:46` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:78`) — `CorrectionPropagation_SubmissionBlocksStaleContextUntilRequiredStoresAcknowledge`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:134` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:154`) — `CorrectionPropagation_DelayedStateRaisesP2SignalAndCompletesSameWorkflowInstance`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:188` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:205`) — `CorrectionPropagation_FailClosedDependenciesBlockDurableWriteWithCatalogReasons`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:64` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:64`) — `WorkflowOptionsMustRejectRelaxedRetryCeilingsCapsAndUnapprovedVersions`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:81`) — `UnknownOwnerFailureCodeFailsClosedWithoutBlindRetriesAndKeepsZeroRetryCount`
  - `tests/Hexalith.ChatBot.Architecture.Tests/CorrectionPropagationWorkflowArchitectureTests.cs:8` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/CorrectionPropagationWorkflowArchitectureTests.cs:8`) — `DaprWorkflowTypesStayInsideServerWorkflowRuntimeLayer`
  - `tests/Hexalith.ChatBot.Conformance.Tests/CorrectionPropagationWorkflowConformanceTests.cs:8` (`unit`, assert `tests/Hexalith.ChatBot.Conformance.Tests/CorrectionPropagationWorkflowConformanceTests.cs:8`) — `ProductionStoryMustRegisterHostedDaprWorkflowRuntime`
  - `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:30` (`e2e`, assert `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:30`) — `CorrectionPropagationWorkflowRuntimeShouldBeHealthyInRealDaprTopology`
  - `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:36` (`e2e`, assert `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:36`) — `CorrectionPropagationHostedWorkflowShouldPassSixScenarioMatrixInRealDaprTopology`
- **Remaining Gaps:**
  - Conversations and Folders owner reassignment/compensation commands and authenticated acknowledgements remain unaccepted under open A13 (controlled simulated owners only).
  - Cross-process P2 alert delivery (DW-63 process-local sink), production p95 latency (NFR17a/A11), and manual screen-reader verification remain NOT VERIFIED.
  - Live 6-scenario Dapr/Redis workflow matrix ran over a test-scoped controlled ICorrectionPropagationCommandWriter while canonical EventStore chatbot writes remain refused by A13 (Live.IntegrationTests passed 5/5 locally with 0 skips).
  - RequiredTopologyTests.cs:8 has H4 unreset static deadline state and CorrectionPropagationHostedTopologyLiveTests.cs:572 has H1 750ms hard wait + H2 live clock.
  - Source-mapped Debug full-solution build remains NOT VERIFIED (blocked by dirty references/* submodule HXW004).

### chatbot--e2--R29 (P1): The system can make recorded correction decisions available as future association evidence only when tenant policy permits, the evidence remains explainable, and users can inspect why it influenced a match.

- **Coverage:** `FULL` | **Priority Basis:** `contributors` | **Parent:** `parent R117` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md:53`
- **Contributing Criteria:**
  - `chatbot--e2-s10--AC-4` (`chatbot--e2-s10`, `P1`, **FULL**): R29 (FR96, ARCH-18, ARCH-30): WHEN tenant policy enables M1 correction-derived evidence and a calibrated, authorized, redacted correction signal is recorded, the system shall store it separately versioned from M0 signals with full provenance and expose its exact score contribution; WHEN disabled, stale, unauthorized, unexplained, uncalibrated, or conflicting with deterministic evidence, the system shall apply zero influence, block silent auto-association, and emit a typed explainable reason.
- **Verified Tests (4):**
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:45` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:45`) — `PolicyDisabledDefaultKeepsM0VerbatimAndRecordsDisabledLearnedEvaluationsWithZeroInfluence`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:72` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:72`) — `PolicyEnabledCalibratedAuthorizedSignalAppliesBoundedContributionWithoutAutoAssociatingAlone`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:153` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:153`) — `LearnedSignalConflictingWithDeterministicAutoAssociationMustFailClosedToNeedsReview`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:795` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:795`) — `AutomaticAssociationShowsSourceEvidenceAndSmallLearnedContributionsAsync`

---

## Criterion-Level Mapping (30 Story Criteria across Stories 2.1–2.13)

### chatbot--e2-s1--AC-1 (P0 — FULL)

- **Story:** `chatbot--e2-s1` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-provision-a-governed-mailbox-source-and-ingestion-client-plan.md:87` | **Linked Requirements:** `R18` | **Exception:** `none`
- **Criterion:** R18/NFR35: WHEN `GrantChatBotAdminRole`, `ConfigureMailboxSource`, `UpdateTenantPolicy`, or `GrantServiceClientPermission` runs in production while A6 or A13 is open, existing `TenantPolicyPersistenceGate` and `ChatBotAdmissionEvidenceValidator` fail-closed refusals shall remain active and unweakened.
- **Mapped Tests (4):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:52` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:52`) — `TwoOwnerBootstrapGrantVerifiesBothTenantOwnersAndReplaysReceiptScope`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:113` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:113`) — `TwoOwnerBootstrapGrantRejectsViolations`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:202` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:202`) — `MailboxAdminCannotEscalateToTenantAdminPolicyOrProjectOperations`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:21` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:21`) — `WorkerBlocksGraphFetchAndPersistsZeroEmailRecordsWhenSourceIsNotActive`

### chatbot--e2-s1--AC-2 (P0 — FULL)

- **Story:** `chatbot--e2-s1` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-provision-a-governed-mailbox-source-and-ingestion-client-plan.md:88` | **Linked Requirements:** `R18`, `R19` | **Exception:** `none`
- **Criterion:** R18/R19/NFR4: WHEN any Story 2.1 command, grant, degradation decision, or audit envelope is serialized or returned, the system shall emit metadata-only tokens with zero raw secrets, bearer tokens, email bodies, or `@`-bearing PII.
- **Mapped Tests (4):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:252` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:252`) — `MailboxIngestionClientValidatorEnforcesSingleMailboxExactPermissionsServiceActorAndRejectsDuplicateJsonKeys`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:341` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:341`) — `AggregateEnforces90DayTtlAtomicRotationMonotonicGenerationAfterRevocationAndNoFallback`
  - `tests/Hexalith.ChatBot.Contracts.Tests/MailboxProvisioningContractsTests.cs:30` (`unit`, assert `tests/Hexalith.ChatBot.Contracts.Tests/MailboxProvisioningContractsTests.cs:30`) — `MailboxParticipationModeShouldRejectPermissiveAndNonWireValues`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:47` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs:47`) — `DegradedOrBlockedSourceRemainsIsolatedFromActiveSiblingMailboxAndSiblingTenant`

### chatbot--e2-s1--AC-3 (P1 — FULL)

- **Story:** `chatbot--e2-s1` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-provision-a-governed-mailbox-source-and-ingestion-client-plan.md:89` | **Linked Requirements:** `R18`, `R19` | **Exception:** `none`
- **Criterion:** R18/R19/ARCH-11: WHEN the solution builds in Release package mode and runs the Architecture, Contracts, Client, Server, Workers, and Conformance lanes plus `RecoveryMailboxOwnerProvisionerTests`, all tests shall pass with 0 warnings and 0 skipped tests.
- **Mapped Tests (2):**
  - `tests/Hexalith.ChatBot.IntegrationTests/Recovery/RecoveryMailboxOwnerProvisionerTests.cs:18` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/Recovery/RecoveryMailboxOwnerProvisionerTests.cs:18`) — `RecoveryMailboxGrantCommandsShouldPassOwnerValidationAndKeepProbeScope`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:52` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:52`) — `TwoOwnerBootstrapGrantVerifiesBothTenantOwnersAndReplaysReceiptScope`

### chatbot--e2-s2--AC-1 (P0 — FULL)

- **Story:** `chatbot--e2-s2` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:86` | **Linked Requirements:** `R1`, `R2` | **Exception:** `none`
- **Criterion:** R1, R2: WHEN `CaptureMailboxMessageIntake` is admitted, the system shall store a write-once source record with server-UTC `CapturedAtUtc`, provider/thread/participant/timestamp/attachment/provenance metadata, and zero inferred Project association.
- **Mapped Tests (2):**
  - `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45`) — `CapturedMailboxSourcePersistsImmutableReadModelWithZeroProjectAssociationAndSurvivesDerivedOutcomes`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183`) — `GatewayPreIdempotencyValidationShouldFailClosedWithoutPoisoningAndAllowRemediation`

### chatbot--e2-s2--AC-2 (P0 — FULL)

- **Story:** `chatbot--e2-s2` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:87` | **Linked Requirements:** `R1`, `R2` | **Exception:** `none`
- **Criterion:** R1, R2: WHEN provider authenticity and sender headers are parsed, the system shall retain passthrough DMARC/DKIM/SPF verdicts (`provider-supplied-unverified`), finite header discrepancy/review codes, and delegate/`principal_for` + external-sender evidence without claiming independent re-verification.
- **Mapped Tests (2):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:76` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:76`) — `AuthenticityEvaluatorShouldClassifyStrictReviewParanoidTerminalAndRejectPermissive`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:301` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:301`) — `AuditEnvelopeFactoryShouldHashDelegateEmailsEmitMediaTypeSafelyHandleUnsafeHeadersAndMatchEvaluators`

### chatbot--e2-s2--AC-3 (P0 — FULL)

- **Story:** `chatbot--e2-s2` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:88` | **Linked Requirements:** `R20` | **Exception:** `none`
- **Criterion:** R20: WHEN consent or lawful basis is required by tenant policy, the system shall record basis, purpose, policy version, retention class, and evidence reference before protected persistence, and block missing basis fail-closed while preserving safe diagnostics.
- **Mapped Tests (3):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:115` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:115`) — `ConsentEvaluatorShouldReuseConsentGateAndBlockMissingOrInactiveBasis`
  - `tests/Hexalith.ChatBot.Conformance.Tests/ConsentLawfulBasisLeakageScanTests.cs:22` (`api`, assert `tests/Hexalith.ChatBot.Conformance.Tests/ConsentLawfulBasisLeakageScanTests.cs:22`) — `ConsentContractSerializationCarriesNoCrossTenantSentinel`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183`) — `GatewayPreIdempotencyValidationShouldFailClosedWithoutPoisoningAndAllowRemediation`

### chatbot--e2-s2--AC-4 (P0 — FULL)

- **Story:** `chatbot--e2-s2` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:89` | **Linked Requirements:** `R2`, `R10` | **Exception:** `none`
- **Criterion:** R2, R10: WHEN source fields are stored under A6 governance, the system shall bind approved `DataClassInventoryCatalog.Published` controls (retention, legal hold, redaction, export/delete, surviving metadata), fail closed if unapproved, and emit zero plaintext or `@` across logs, errors, and audit artifacts.
- **Mapped Tests (3):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:155` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:155`) — `DataClassContractEvaluatorShouldBindPublishedCatalogAndFailClosedWhenUnapproved`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366`) — `HttpMailboxSourceRecordEndpointShouldEnforceCanonicalUlidAuthAndRedactionPolicy`
  - `tests/Hexalith.ChatBot.Conformance.Tests/MailboxSourceRecordLeakageScanTests.cs:29` (`api`, assert `tests/Hexalith.ChatBot.Conformance.Tests/MailboxSourceRecordLeakageScanTests.cs:29`) — `RealMailboxSourceRecordQueryHandlerResponseShouldContainNoAtOrCrossTenantSentinels`

### chatbot--e2-s2--AC-5 (P0 — FULL)

- **Story:** `chatbot--e2-s2` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:90` | **Linked Requirements:** `R24` | **Exception:** `none`
- **Criterion:** R24: WHEN duplicate `tenant + mailbox + provider message/event identity` arrives, equivalent content shall return the single stored outcome with zero duplicate artifacts or capture audit decisions, and differing content shall fail closed with `idempotency_conflict_message_intake`.
- **Mapped Tests (3):**
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:183`) — `GatewayPreIdempotencyValidationShouldFailClosedWithoutPoisoningAndAllowRemediation`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160`) — `RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`) — `DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts`

### chatbot--e2-s2--AC-6 (P0 — FULL)

- **Story:** `chatbot--e2-s2` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-capture-an-immutable-mailbox-source-record-plan.md:91` | **Linked Requirements:** `R1`, `R10` | **Exception:** `none`
- **Criterion:** R1, R10: WHEN capture prerequisites fail or captured items enter rejected/deferred/failed/skipped/quarantined/review states, the system shall classify failures into `Retryable`/`Review`/`Quarantined`/`Terminal` with safe recovery metadata and preserve the intact immutable source record for authorized same-tenant inspection only.
- **Mapped Tests (3):**
  - `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs:45`) — `CapturedMailboxSourcePersistsImmutableReadModelWithZeroProjectAssociationAndSurvivesDerivedOutcomes`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs:366`) — `HttpMailboxSourceRecordEndpointShouldEnforceCanonicalUlidAuthAndRedactionPolicy`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`

### chatbot--e2-s3--AC-1 (P0 — FULL)

- **Story:** `chatbot--e2-s3` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-separate-immutable-mail-sources-from-rebuildable-projections-plan.md:74` | **Linked Requirements:** `R10` | **Exception:** `none`
- **Criterion:** R10. When rebuilding or projecting, canonical capture history and retained source fields shall remain unchanged.
- **Mapped Tests (3):**
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationProjectionTests.cs:27` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationProjectionTests.cs:27`) — `MixedCaptureBatchVerifiesEveryCaptureInOneReadBeforeWriting`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationProjectionTests.cs:107` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationProjectionTests.cs:107`) — `MissingBindingAndSourceDoNotTouchStoreAndRebuildFencesTheWholeCanonicalPrefix`
  - `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs:50` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs:50`) — `RebuildsFromPersistedCapturesWithoutChangingEitherSourceOrTheOtherTenant`

### chatbot--e2-s3--AC-2 (P0 — PARTIAL)

- **Story:** `chatbot--e2-s3` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-separate-immutable-mail-sources-from-rebuildable-projections-plan.md:75` | **Linked Requirements:** `R27` | **Exception:** `none`
- **Criterion:** R27. When exact-candidate proof is absent, live qualification shall remain blocked even if disposable qualification tests pass.
- **Mapped Tests (2):**
  - `tests/Hexalith.ChatBot.Conformance.Tests/MailboxAssociationContextIsolationTests.cs:27` (`api`, assert `tests/Hexalith.ChatBot.Conformance.Tests/MailboxAssociationContextIsolationTests.cs:27`) — `HttpEnforcesTenantScopeAndCannotClaimCurrentOnAnUnqualifiedStore`
  - `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs:50` (`api`, assert `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs:50`) — `RebuildsFromPersistedCapturesWithoutChangingEitherSourceOrTheOtherTenant`
- **Gaps:**
  - Story 2.3 plan retains unchecked task docs/adrs/projection-rebuild-validation.md and two High platform deferrals (EventStore 5.8 raw-fingerprint marker lock before handler check; GlobalAdministrator-only admin replay coupling domain and projection names).
  - NativeMailboxAssociationProjectionTests conditionally skips when live Redis/Dapr endpoints are not mounted, and production product binding remains disabled pending A6/A13.

### chatbot--e2-s4--AC-1 (P0 — FULL)

- **Story:** `chatbot--e2-s4` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-participants-and-contain-unresolved-actors-plan.md:68` | **Linked Requirements:** `R13`, `R14`, `R15`, `R16`, `R17` | **Exception:** `none`
- **Criterion:** R13–R17. When the same logical IDs are presented from two tenants, native and API tests shall expose only the owner tenant's authorized records and shall retain safe correlation on denials.
- **Mapped Tests (6):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:26`) — `ExactSlotsProduceMetadataOnlyEventsAndKeepOwnerVersionSeparate`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs:71`) — `QuarantineAndResumeReplayPreservePredecessorAndRejectCompetingAndStaleAttempts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38`) — `ResolvesOnlyCurrentExactBindingFromImmutableSource`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168`) — `ForgedSlotsAndMailboxMismatchNeverReachTheDirectory`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs:22`) — `HandlerShouldProjectTenantPartitionedMetadataOnlyState`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:15`) — `ContainmentShowsOnlySafeReviewActionsAndNeverDisplaysAnUnverifiedParty`

### chatbot--e2-s4--AC-2 (P0 — PARTIAL)

- **Story:** `chatbot--e2-s4` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-participants-and-contain-unresolved-actors-plan.md:69` | **Linked Requirements:** `R13`, `R16` | **Exception:** `none`
- **Criterion:** R13, R16. When exact owner proof or gate approval is absent, disposable positive fixtures shall not enable product persistence, resolution or new reader scope.
- **Mapped Tests (2):**
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:38`) — `ResolvesOnlyCurrentExactBindingFromImmutableSource`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs:168`) — `ForgedSlotsAndMailboxMismatchNeverReachTheDirectory`
- **Gaps:**
  - Open Story 2.4 deferral: pinned EventStore actor completes NoOp as accepted and appends rejection events on rejection path; A13 no-write typed conflict contract is not yet delivered.
  - Pinned Parties/Tenants owner contracts do not yet prove live email binding or live email-only participation.

### chatbot--e2-s5--AC-1 (P1 — FULL)

- **Story:** `chatbot--e2-s5` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md:66` | **Linked Requirements:** `R3`, `R11` | **Exception:** `none`
- **Criterion:** R3, R11. When live AI is disabled or unavailable, deterministic scoring and the admitted review path shall work without an AI call.
- **Mapped Tests (3):**
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16`) — `ScoreShouldAutoAssociateSingleHighConfidenceAuthorizedCandidate`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46`) — `ScoreShouldClassifyThresholdBandCandidatesForReviewRouting`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:298` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:298`) — `ScoreAsyncShouldFailClosedWhenAuthorizationEvidenceIsUnavailable`

### chatbot--e2-s5--AC-2 (P1 — FULL)

- **Story:** `chatbot--e2-s5` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md:67` | **Linked Requirements:** `R3`, `R11` | **Exception:** `none`
- **Criterion:** R3, R11. When the classifier fixtures run, association, task intent and action risk shall use separate implementations, versions, score spaces and fixture data.
- **Mapped Tests (3):**
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16`) — `ScoreShouldAutoAssociateSingleHighConfidenceAuthorizedCandidate`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/DeterministicTaskIntentKernelTests.cs:12` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/DeterministicTaskIntentKernelTests.cs:12`) — `DetectShouldCaptureAuthorizedActionIntentWithStableMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/AiActionRiskClassifierTests.cs:21` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/AiMediation/AiActionRiskClassifierTests.cs:21`) — `RiskyActionClassShouldRequireApproval`

### chatbot--e2-s5--AC-3 (P1 — PARTIAL)

- **Story:** `chatbot--e2-s5` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md:68` | **Linked Requirements:** `R3`, `R11`, `R16` | **Exception:** `none`
- **Criterion:** R3, R11, R16. When candidate generation is measured, record p95 against the ten-second target and identify the workload. Verify the review fallback with a stable identity and next action under simulated delay. Live MVP workload and A9a calibration evidence remain gated on owner qualification.
- **Mapped Tests (2):**
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:564` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:564`) — `ScoringLatencyP95MeetsTenSecondBudgetForWarmSyntheticAmbiguousWorkload`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46`) — `ScoreShouldClassifyThresholdBandCandidatesForReviewRouting`
- **Gaps:**
  - Only synthetic warm in-memory candidate generation latency (0.205 ms p95 over 2 Projects) is measured; live MVP workload p95 and A11 SLO chatbot.candidate.generation.latency remain unsupported-pending-a11.
  - Owner-verified A9a calibration (>= 500 messages M0, 95% Wilson CI) remains open.

### chatbot--e2-s6--verify (P0 — PARTIAL)

- **Story:** `chatbot--e2-s6` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:336` | **Linked Requirements:** `R9` | **Exception:** `none`
- **Criterion:** `association.t-high` defaults to `0.90` and `association.t-low` defaults to `0.60`. Verify all remaining scenarios below.
- **Mapped Tests (6):**
  - `tests/Hexalith.ChatBot.Contracts.Tests/AssociationPolicyContractTests.cs:20` (`unit`, assert `tests/Hexalith.ChatBot.Contracts.Tests/AssociationPolicyContractTests.cs:20`) — `EffectiveThresholdsHaveFiniteHardBounds`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyResolverTests.cs:25` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyResolverTests.cs:25`) — `DefaultPolicyRequiresCurrentNativeProofOfAbsence`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyChangeWorkflowTests.cs:25` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyChangeWorkflowTests.cs:25`) — `ActivatesAndRollsBackProspectivelyWithoutRewritingDecisionVersions`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyChangeWorkflowTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyChangeWorkflowTests.cs:81`) — `RollbackCanRestoreRevisionZeroAndLinksBothPolicyAndAuditPredecessors`
  - `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationCalibrationValidatorTests.cs:19` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationCalibrationValidatorTests.cs:19`) — `AcceptsCurrentExactQualificationWithPassingRawMetrics`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationThresholdAuthorizationTests.cs:33` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationThresholdAuthorizationTests.cs:33`) — `ThresholdMutationShouldRequireTenantAdminHumanActor`
- **Gaps:**
  - Open Story 2.6 High deferral: pinned EventStore workload route returns 503 when native proof for a never-created policy stream is absent while non-native 404 conflates erasure.
  - Open Story 2.6 High deferral: full owner-verified A9a calibration study, A6 data-protection evidence, and A13 canonical activation remain open.

### chatbot--e2-s7--verify (P0 — PARTIAL)

- **Story:** `chatbot--e2-s7` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:393` | **Linked Requirements:** `R3`, `R4`, `R8`, `R10`, `R11`, `R16` | **Exception:** `none`
- **Criterion:** The message may transition from `Received` or `Proposed` to `Associated` for that candidate. Verify all remaining scenarios below.
- **Mapped Tests (6):**
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:16`) — `ScoreShouldAutoAssociateSingleHighConfidenceAuthorizedCandidate`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:46`) — `ScoreShouldClassifyThresholdBandCandidatesForReviewRouting`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:81`) — `ScoreShouldFailClosedForConflictingRequiredEvidenceAndNonFiniteWeights`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:97`) — `ScoreShouldNotLeakUnauthorizedCandidateNames`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:249`) — `UnfinishedRoutesKeepLinksButCannotAttachEvenWithAProjectHint`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:61`) — `RoutingStatusEndpointShouldReturnMetadataOnlyNeedsReviewStatusForAuthorizedTenant`
- **Gaps:**
  - Open Story 2.5 High deferral: owner-backed explicit Project ID extraction and mailbox routing rule provenance against canonical capture remain unverified before live activation.
  - Canonical EventStore persistence for chatbot domain commands remains refused by open A13 gate.

### chatbot--e2-s8--verify (P0 — PARTIAL)

- **Story:** `chatbot--e2-s8` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:465` | **Linked Requirements:** `R5`, `R6`, `R8`, `R10`, `R11`, `R21`, `R22` | **Exception:** `none`
- **Criterion:** The command uses the item's stable decision slot, expected revision, current tenant/Project authority, immutable source, evidence, scorer, and policy versions. Verify all remaining scenarios below.
- **Mapped Tests (8):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:133`) — `HandleAssociationDecisionShouldEmitActorAttributedMetadataOnlyEvent`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:234`) — `HandleAssociationDecisionShouldRejectStaleEvidenceAndUnsafeNotes`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:939`) — `DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:977`) — `OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1014`) — `AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:70`) — `AssociationDecision_ConfirmedCandidate_SubmitsMetadataOnlyCommandAndRequeriesStatus`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:125` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:145`) — `AssociationDecision_FailClosedStates_BlockDurableWriteAndSuppressRestrictedEvidence`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:202` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:216`) — `AssociationDecision_RemainsUsableAcrossViewportsLocalesAndForcedColors`
- **Gaps:**
  - Open Story 2.8 deferrals remain: F29 (auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation), F9/F59 (ChatBotAttemptRecorder drops 'system' and non-human verified slots to 'unavailable'), F16 (CallerFingerprint raw-JSON mismatch), and F60 (standalone annotation rationale policy).

### chatbot--e2-s9--AC-1 (P1 — FULL)

- **Story:** `chatbot--e2-s9` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-ambiguous-association-in-the-live-review-surface-plan.md:76` | **Linked Requirements:** `R4`, `R5`, `R11`, `R12`, `R16` | **Exception:** `none`
- **Criterion:** R4, R5, R11, R12, R16: WHEN live `/association-review/{id}` runs in Chromium + Kestrel across loading, empty, all decisions (`Confirm`, `Reject all`, `Defer`, `Resume`, `Skip`), unauthorized/redacted, degraded, conflict, retryable/quarantined, terminal, freshness transition, keyboard, 200%/400% zoom, phone/tablet/desktop, light/dark/forced-colors, reduced-motion, and EN/FR, the system shall pass WCAG 2.2 AA (axe-core), `.fluent-layout` grid, and Fluent/FrontComposer checks with zero skips.
- **Mapped Tests (6):**
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:47`) — `NeedsReviewRadiogroupComparisonInvalidConfirmMultilineNoteAndSubmissionPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176`) — `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:279`) — `InSessionFreshnessTransitionsPreserveFocusAndDisableConfirmWithEvidenceExpired`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:496`) — `ResponsiveVisualModesAndBilingualParityPassAxeAndReflow`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:549`) — `EmptyDegradedQuarantinedAndTerminalStatesRenderSafeCopyAndPassAxe`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626`) — `LoadingUnauthorizedConflictReconciliationRejectDeferAndEligibleResumePassAxe`

### chatbot--e2-s9--AC-2 (P0 — FULL)

- **Story:** `chatbot--e2-s9` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-ambiguous-association-in-the-live-review-surface-plan.md:77` | **Linked Requirements:** `R6`, `R10`, `R16` | **Exception:** `none`
- **Criterion:** R6, R10, R16: WHEN an authorized human reads a revision-zero `Received` intake via `IChatBotClient` before an association stream exists and submits `SkipEmailAssociation`, the Server shall expose immutable capture proof only when `MailboxAssociationContext` is authorized and `Current`, and validate command authority/capture proof independently of the view.
- **Mapped Tests (4):**
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:54` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:54`) — `AuthorizedHumanReadsRevisionZeroReceivedIntakeProofBeforeAssociationStreamExists`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:179` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:179`) — `NonAuthoritativeErasedOrCorruptAssociationStreamFailsClosedWithSafeNotFound`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:195` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs:195`) — `MachineCallerCannotUseRevisionZeroReceivedFallback`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:176`) — `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`

### chatbot--e2-s9--AC-3 (P0 — FULL)

- **Story:** `chatbot--e2-s9` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-ambiguous-association-in-the-live-review-surface-plan.md:78` | **Linked Requirements:** `R5`, `R6`, `R16`, `R26` | **Exception:** `none`
- **Criterion:** R5, R6, R16, R26: WHEN F1 (authority denial), F2 (leave & re-enter), F4 (timeout/degraded submit), F7 (double confirm), or F10 (multiline rationale replay) occur, the system shall clear private state, reauthorize, reconcile, deduplicate, and preserve `\n` byte-identically under automated unit and Chromium tests.
- **Mapped Tests (6):**
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:72`) — `F2_LeaveActionClearsAllPrivateCircuitStateAndForcesFreshLoadOnReEntry`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:98`) — `F4_TimeoutOrDependencyDegradedLocksRoundUntilRefreshAndPreservesDraftWhenRoundRemainsOpen`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:380`) — `F7_RapidDoubleConfirmEmitsStrictlyOneHttpRequestAndOneResult`
  - `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:427`) — `F10_ServiceDelegatesDirectlyToAssociationNotePolicyForMultilineRationale`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403`) — `DeferralsF1AuthorityDenialF2LeaveReentryAndF7DoubleConfirmHoldInBrowser`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:264`) — `HandleAssociateEmailToProjectShouldPreserveMultilineRationaleAcrossJsonAndReplay`

### chatbot--e2-s10--AC-1 (P0 — PARTIAL)

- **Story:** `chatbot--e2-s10` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:90` | **Linked Requirements:** `R7`, `R8`, `R23` | **Exception:** `none`
- **Criterion:** R7, R8, R23 (FR7, FR8, FR63, FR90): WHEN an authorized Project owner submits `CorrectEmailProjectAssociation` with target, rationale, evidence, `operation_id`, `decisionSlotId`, and `expectedRevision`, the system shall validate current tenant, workflow, intake, source/target Project authority, policy, source, evidence, and reversibility through `CommandGateway`, deny invalid/stale/unauthorized/unsupported/irreversible attempts before state change with a safe reason, and commit an immutable superseding correction entering `Correcting` with distinct predecessor/successor identity while leaving original source and prior decisions unchanged.
- **Mapped Tests (2):**
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:42` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:42`) — `EligibleCorrectionCommitsImmediatelyToCorrectingWithDistinctIdAndPreservesDecisionHistory`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:147` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs:147`) — `AuthorizerMustDenyCorrectionWhenAnyRequiredScopeOrHumanUiOriginIsMissing`
- **Gaps:**
  - Live owner participation and canonical EventStore correction commits remain NOT VERIFIED under open A6/A13 gates (F30 is resolved and verified in AssociationProjectionTests and ChatBotProjectionFanOutEndpointsTests).

### chatbot--e2-s10--AC-2 (P0 — FULL)

- **Story:** `chatbot--e2-s10` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:91` | **Linked Requirements:** `R8`, `R23` | **Exception:** `none`
- **Criterion:** R8, R23 (FR90, NFR15): WHEN concurrent corrections or competing workflow decisions target the same `expectedRevision` or `decisionSlotId`, the system shall commit the first winner, return the stored outcome for equivalent duplicates, reject competing attempts with a typed 409 conflict, and never produce two current associations or mutate history.
- **Mapped Tests (2):**
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:24` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:24`) — `CrossActorCompetingCorrectionsOnSameRevisionShouldElectOneWinnerReplayWinnerAndConflictCompetitor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:131` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs:131`) — `CompetingAnnotationAndCorrectionOnSameRevisionSlotShouldElectOneWinnerAndConflictCompetitor`

### chatbot--e2-s10--AC-3 (P0 — FULL)

- **Story:** `chatbot--e2-s10` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:92` | **Linked Requirements:** `R7`, `R21` | **Exception:** `none`
- **Criterion:** R7, R21 (ARCH-25, NFR16, NFR17): WHILE an association is in `Correcting`, the system shall block authoritative use, AI context packaging/proposals/execution, task conversions, outbound communication, and governed boundary effects and mark permitted Project-context and file views stale until all required stores acknowledge the corrected source version.
- **Mapped Tests (5):**
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:55` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:55`) — `Seam1_ReadinessPolicyAndReadMapperBlockBothPriorAndTargetProjectsDuringActiveCorrection`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:263` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:263`) — `Seam3_AiContextPackageAssemblerExcludesCorrectingItemsWithCorrectedContextStaleWhileRemainingPure`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:294` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:294`) — `Seam4_AiApprovalGateAndAuthorizationStageBlockAiDuringActiveCorrection`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:339` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:339`) — `Seam5_TaskIntentAuthorizationBlocksWithStaleCorrectedContext`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:372` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:372`) — `Seam6_OutboundDraftIsBlockedAtAuthorizationDuringActiveCorrection`

### chatbot--e2-s10--AC-4 (P1 — FULL)

- **Story:** `chatbot--e2-s10` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:93` | **Linked Requirements:** `R29` | **Exception:** `none`
- **Criterion:** R29 (FR96, ARCH-18, ARCH-30): WHEN tenant policy enables M1 correction-derived evidence and a calibrated, authorized, redacted correction signal is recorded, the system shall store it separately versioned from M0 signals with full provenance and expose its exact score contribution; WHEN disabled, stale, unauthorized, unexplained, uncalibrated, or conflicting with deterministic evidence, the system shall apply zero influence, block silent auto-association, and emit a typed explainable reason.
- **Mapped Tests (4):**
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:45` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:45`) — `PolicyDisabledDefaultKeepsM0VerbatimAndRecordsDisabledLearnedEvaluationsWithZeroInfluence`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:72` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:72`) — `PolicyEnabledCalibratedAuthorizedSignalAppliesBoundedContributionWithoutAutoAssociatingAlone`
  - `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:153` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:153`) — `LearnedSignalConflictingWithDeterministicAutoAssociationMustFailClosedToNeedsReview`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:795` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:795`) — `AutomaticAssociationShowsSourceEvidenceAndSmallLearnedContributionsAsync`

### chatbot--e2-s10--AC-5 (P1 — PARTIAL)

- **Story:** `chatbot--e2-s10` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-correct-and-supersede-a-project-association-plan.md:94` | **Linked Requirements:** `R7`, `R21`, `R23` | **Exception:** `none`
- **Criterion:** R7, R21, R23 (NFR47, NFR48, NFR60, NFR70, UX-DR34, UX-DR47, UX-DR59): WHEN the live S2 correction entry surface handles eligibility, validation, stale revision, permission denial, uncertain timeout, or accepted `Correcting`, the system shall preserve source evidence and valid drafts, focus linked error summaries, display predecessor/successor identity and safe next action without implying propagation completion, and pass EN/FR keyboard and axe-core checks on live Kestrel + Chromium.
- **Mapped Tests (1):**
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:869` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:869`) — `Story210CorrectionEntryCommitValidationConflictTimeoutAndAuthDenialPassAxe`
- **Gaps:**
  - Manual screen-reader verification required by NFR60 for the M1 correction surface remains NOT VERIFIED.
  - AssociationReviewEffectsTests.cs:676 contains an H3 SUT-output-branched conditional assertion.

### chatbot--e2-s11--verify (P0 — PARTIAL)

- **Story:** `chatbot--e2-s11` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:647` | **Linked Requirements:** `R7`, `R8`, `R21`, `R26`, `R28` | **Exception:** `none`
- **Criterion:** The aggregate freezes a complete versioned impact manifest covering every affected ChatBot store, Conversations/Folders record, approved or executed action, appended message, converted intent, sent mail, external or tool effect, and file disclosure. Verify all remaining scenarios below.
- **Mapped Tests (10):**
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:29`) — `CorrectionCommitsCompleteScopeBeforeStartAndRefusesSubstitution`
  - `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs:64`) — `OnlyTheFrozenActorMaySubmitAVersionedAuditedReceipt`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:23`) — `DelayedVectorOwnerCanVerifyTheRebuildAndComplete`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:88`) — `MissingOwnerAuditPreventsAcknowledgement`
  - `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:233`) — `RoutingExposesOnlyAuthorizedProgressAndBothProjectsRemainBlockedUntilCompletion`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1063`) — `CorrectionProgressRetainsFailuresAndIncidentsAfterCompletionAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:22`) — `KeyboardOpensCurrentAssociationProgressAsync`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:46` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:78`) — `CorrectionPropagation_SubmissionBlocksStaleContextUntilRequiredStoresAcknowledge`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:134` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:154`) — `CorrectionPropagation_DelayedStateRaisesP2SignalAndCompletesSameWorkflowInstance`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:188` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:205`) — `CorrectionPropagation_FailClosedDependenciesBlockDurableWriteWithCatalogReasons`
- **Gaps:**
  - Conversations and Folders owner reassignment/compensation commands and authenticated acknowledgements remain unaccepted under open A13 (controlled simulated owners only).
  - Cross-process P2 alert delivery (DW-63 process-local sink), production p95 latency (NFR17a/A11), and manual screen-reader verification remain NOT VERIFIED.

### chatbot--e2-s12--verify (P0 — PARTIAL)

- **Story:** `chatbot--e2-s12` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:704` | **Linked Requirements:** `R26`, `R28` | **Exception:** `none`
- **Criterion:** The Dapr Workflow runtime is explicitly registered, health-checked, and wired to the tenant-partitioned `chatbot-workflow-statestore`, required pub/sub, EventStore writer, and ChatBot-owned store adapters. Verify all remaining scenarios below.
- **Mapped Tests (6):**
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:64` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:64`) — `WorkflowOptionsMustRejectRelaxedRetryCeilingsCapsAndUnapprovedVersions`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:81` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs:81`) — `UnknownOwnerFailureCodeFailsClosedWithoutBlindRetriesAndKeepsZeroRetryCount`
  - `tests/Hexalith.ChatBot.Architecture.Tests/CorrectionPropagationWorkflowArchitectureTests.cs:8` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/CorrectionPropagationWorkflowArchitectureTests.cs:8`) — `DaprWorkflowTypesStayInsideServerWorkflowRuntimeLayer`
  - `tests/Hexalith.ChatBot.Conformance.Tests/CorrectionPropagationWorkflowConformanceTests.cs:8` (`unit`, assert `tests/Hexalith.ChatBot.Conformance.Tests/CorrectionPropagationWorkflowConformanceTests.cs:8`) — `ProductionStoryMustRegisterHostedDaprWorkflowRuntime`
  - `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:30` (`e2e`, assert `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:30`) — `CorrectionPropagationWorkflowRuntimeShouldBeHealthyInRealDaprTopology`
  - `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:36` (`e2e`, assert `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:36`) — `CorrectionPropagationHostedWorkflowShouldPassSixScenarioMatrixInRealDaprTopology`
- **Gaps:**
  - Live 6-scenario Dapr/Redis workflow matrix ran over a test-scoped controlled ICorrectionPropagationCommandWriter while canonical EventStore chatbot writes remain refused by A13 (Live.IntegrationTests passed 5/5 locally with 0 skips).
  - RequiredTopologyTests.cs:8 has H4 unreset static deadline state and CorrectionPropagationHostedTopologyLiveTests.cs:572 has H1 750ms hard wait + H2 live clock.
  - Source-mapped Debug full-solution build remains NOT VERIFIED (blocked by dirty references/* submodule HXW004).

### chatbot--e2-s13--verify (P0 — PARTIAL)

- **Story:** `chatbot--e2-s13` | **Source:** `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml:766` | **Linked Requirements:** `R8`, `R10`, `R14`, `R21`, `R24`, `R25`, `R26` | **Exception:** `none`
- **Criterion:** It is classified as pending, review, retryable, failed, quarantined, skipped, or terminal with stable reason, retry count/ceiling, owner, next action, operation identity, and correlation. Verify all remaining scenarios below.
- **Mapped Tests (15):**
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:51`) — `FailureClassificationAcrossAllFiveFamiliesAndSevenStatesShouldCarryCompleteMetadata`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:160`) — `RetryMailboxIntakeShouldConvergeOnSourceIdentityWithoutDuplicateArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459` (`unit`, assert `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`) — `DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:41`) — `TerminalSkippedReprocessShouldVerifyBothWorkflowIdentitiesAndRejectMismatchedOrForgedInputs`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:212`) — `TerminalFailedAssociationShouldCreateLinkedReprocessSuccessorWithoutReopeningPredecessor`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:295`) — `ResumeAfterCandidateRenameAndArchivalShouldRescoreImmutableSourceAndPreservePriorDeferral`
  - `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449` (`api`, assert `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:449`) — `RetryMailboxIntakeThroughGatewayShouldConvergeOnSourceIntakeAndRejectTerminalReasons`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:46`) — `ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerConditionsWithoutDuplicateSubmissions`
  - `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135` (`unit`, assert `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:135`) — `RetryableFailureShouldEnforceEightRetryCeilingAndDeadLetterOnExhaustion`
  - `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46` (`unit`, assert `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:46`) — `EveryRegisteredFamilyMustDeclareAllSixRequiredContractsAndPointToARealEndStateTestMethod`
  - `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29` (`component`, assert `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:29`) — `ReprocessFromAnnotatedSkippedWorkflowShouldBindReservedSuccessorAndOriginalSkipSlot`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:38`) — `TerminalSkippedSurfaceShouldRenderRecoveryMetadataAndSubmitLinkedReprocess`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:47` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:126`) — `DuplicateMailboxDelivery_SuppressesDuplicateAndKeepsOriginalArtifacts`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:161` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:294`) — `RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate`
  - `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:339` (`e2e`, assert `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:455`) — `RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord`
- **Gaps:**
  - Live.IntegrationTests (5/5) and all 11 ordinary CI test projects (7,518/7,518, including reconciled catalog pins) passed locally with 0 skips, but Recovery.Tests and out-of-process RecoveryGate.Tests fail closed by design at RecoveryMailboxOwnerProvisioner.SubmitChatBotGrantAsync (HTTP 503 canonical_execution_unavailable) while A6/A13 remain open; no fresh hosted four-job recovery bundle exists.
  - ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185 retains an H10 shape-only assertion.

---

## Rejected Evidence (Step 3 §1a)

None (`0` rejected entries). All eight `C5` inline-HTML stub tests previously rejected in Run 1 (`AssociationDecisionRecordingE2ETests.cs`, `CorrectionPropagationContractE2ETests.cs`, `DuplicateRetryFailureStatesE2ETests.cs`) were replaced with real `LiveChatBotUiHost` + Chromium + axe-core suites verified passing 15/15 with 0 skipped tests and 0 Critical rubric findings in `test-review-epic-2.md`.

---

## Gap Analysis & Prioritized Recommendations

- **[URGENT]** Close open A6/A13/A9a/A10/A11 gates and remaining deferrals across 24 P0 requirements below FULL coverage (24 requirement(s))
- **[URGENT]** Once A6/A13 permit canonical writes, execute hosted Recovery.Tests + RecoveryGate.Tests on exact committed candidate SHA (Live.IntegrationTests 5/5 passed locally; Recovery.Tests currently fails closed on 503 canonical_execution_unavailable by design) (8 requirement(s))
- **[HIGH]** Commit verified local remediation (0 Critical C5 stubs, F22/F30 resolved, 6 catalog-pin fixes passing 7,518/7,518 ordinary CI tests, Story 2.5 R3/R11/R16 AC links) and resolve remaining Story 2.3/2.4/2.6/2.8 deferrals (7 requirement(s))
