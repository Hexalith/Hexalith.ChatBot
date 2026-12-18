- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-first-safe-governed-action-command-spine/tickets/story-establish-stable-operation-identity-and-concurrency-contracts-plan.md`
  summary: Reject out-of-catalog persisted audit statuses at the operation audit-history boundary.
  evidence: The Story 1.9 mapper passes the persisted string through to an OpenAPI closed enum and the generated client rejects unknown values. The Story 1.9 audit-history owner should exercise authorized SDK and HTTP reads with a decodable row containing an unknown audit status and prove the result is typed, redacted, and does not change the stored row.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-first-safe-governed-action-command-spine/tickets/story-complete-the-first-governed-ui-action-plan.md`
  summary: Verify Story 1.10's authorized operation route through the protected Server and measure healthy-dependency status p95.
  evidence: The source-mapped local AppHost never reached chatbot-ui readiness in the attempted baseline. The Kestrel/Chromium lane exercises the routed UI with a controlled typed client and cannot close this gap. Story 1.10 owns the browser/read evidence and remains open. Use the supported healthy Aspire/Dapr topology and authorized persisted operation evidence once Story 1.12 establishes the accepted owner path, and record the real typed read, correlation, and latency separately from the UI fallback.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-first-safe-governed-action-command-spine/tickets/story-complete-the-first-governed-ui-action-plan.md`
  summary: Forward the governed operation lookup's help and validation semantics to the native Fluent textbox when the component supports it.
  evidence: The pinned Fluent v5 text input leaves aria-invalid and aria-describedby on the host. Story 1.10 supplies a named accessible group and moves focus to the localized validation error. Follow up with FrontComposer/Fluent maintainers and verify the actual focusable textbox reports invalid state and both relevant descriptions, then clears the invalid/error association on correction.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-separate-immutable-mail-sources-from-rebuildable-projections-plan.md`
  summary: Require EventStore-owned canonical delivery recovery before enrolling the mailbox association subscriber in product.
  evidence: The pinned SDK selects a durable message fingerprint before the ChatBot handler can verify the canonical capture, and release does not admit a different fingerprint. The EventStore owner must provide a supported pre-admission source check or recovery path and prove valid redelivery after a rejected conflict. The product binding stays disabled.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-separate-immutable-mail-sources-from-rebuildable-projections-plan.md`
  summary: Qualify authorized named mailbox association replay and post-promotion invalidation in the EventStore operator path.
  evidence: The pinned admin replay couples domain and projection name and requires GlobalAdministrator. The named SDK rebuild succeeds in a disposable fixture but there is no product tenant-authorized trigger or committed replay notification hook. EventStore and ChatBot owners must demonstrate the scoped operator call, immutable source end-state, measured recovery, and a tenant-only post-commit refresh with accepted A6 and native/API evidence before activation.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-resolve-participants-and-contain-unresolved-actors-plan.md`
  summary: Require EventStore-owned, no-write typed participant transition conflicts before enabling canonical execution.
  evidence: The pinned EventStore actor completes a NoOp as accepted and appends rejection events on its rejection path. The EventStore and ChatBot owners must provide an A13-accepted typed conflict with a separately correlated attempt, zero domain events, and no new terminal business outcome for stale or competing transitions. Demonstrate unchanged aggregate state and exact receipt semantics in owner tests. The production refusal remains active.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md`
  summary: Qualify source-bound explicit Project identifiers and mailbox routing rules before live association activation.
  evidence: The inherited request carries these evidence claims and the capture projection verifies intake provenance and locators. The Projects owner proves exact Project access and current response identity. ChatBot mailbox and tenant policy owners must prove direct claim extraction or rule matching against canonical capture and current policy, including forged and stale claims, as part of story 2.6 policy work and A13 activation.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-generate-deterministic-authorized-association-candidates-plan.md`
  summary: Reconcile duplicate-equivalent candidate requests with historical association idempotency receipts.
  evidence: The inherited coarse key includes every submitted fingerprint and the supplied scorer version. The v2 scorer deduplicates candidate evidence while prior receipt identities stay readable. The ChatBot workflow owner should prove canonical equivalent-request keys and old receipt continuity for concurrent retries with new command and association IDs in story 2.7 or 2.13 before live activation.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-govern-association-rules-and-confidence-thresholds-plan.md`
  summary: Qualify native EventStore proof of an absent association policy for a newly scoped tenant.
  evidence: The pinned owner workload route returns 503 when a never-created stream lacks native proof. The non-native route reports missing on erased streams as well. EventStore and ChatBot policy owners must prove fresh absence independently of erasure and outages under A6 and A13, then rerun the supported scoring path and demonstrate M0 default resolution. Until then an unverifiable production read routes to review.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-govern-association-rules-and-confidence-thresholds-plan.md`
  summary: Qualify release association calibration and canonical activation against the exact deployed candidate.
  evidence: Story 2.6 exercises owner evidence, source scope, and audited versioning with controlled fixtures. The Test Architect and relevant owners must supply independently verified A9a calibration with prevalence, adjudication, abstention and confusion-matrix reports, plus accepted A6 protection and A13 owner execution and atomic audit evidence. The owner-backed explicit Project extraction and policy activation dependencies remain open.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-record-association-decisions-evidence-and-human-rationale-plan.md`
  summary: Load authorized Received items on the review surface before the first association event.
  evidence: Story 2.9 owns live review discovery. The current status handler requires a projected association. Verify a real received-item read and skip through the typed client without deriving authority from the view.

- source_plan: `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-record-association-decisions-evidence-and-human-rationale-plan.md`
  summary: Qualify successor creation from the terminal skip audit envelope.
  evidence: Story 2.13 owns ReprocessEmailAssociation. The existing mapping has no executor. Verify a new linked identity and unchanged original stream when recovery is implemented.

## Deferred from: code review of story-record-association-decisions-evidence-and-human-rationale-plan (2026-12-18)

- [F59][low] ChatBotAttemptRecorder records DecisionSlotReference as 'unavailable' for non-human actors (`src/Hexalith.ChatBot.Server/Audit/ChatBotAttemptRecorder.cs:75`): Line 75 returns 'unavailable' whenever ActorClass != 'human', omitting hashed DecisionSlotReference on worker Mark/Skip refusal/conflict attempts (pre-existing shared behavior; AC10 cites human decisions). — Pre-existing shared behavior at `ChatBotAttemptRecorder.cs:75` (untouched by this diff) affecting all non-human attempt records; AC10 cites human decisions. Changing it requires verifying repository-wide `ChatBotAttemptRecorder` privacy tests in a separate change.
- [F60][maybe-false] Standalone AddWorkflowResolutionAnnotation accepts only NoteReference, not free-text rationale (`src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:93`): Standalone AddWorkflowResolutionAnnotation supplies Note=null (emitting MailboxAssociationAnnotated with Rationale=null), accepting only a NoteReference token, while inline notes are supported on Associate/Reject/Defer. Maintainer confirmation is needed on whether standalone callers should accept free-text rationale (which also affects Contracts/OpenAPI in Group 2). — All members are `maybe-false`; if true, severity would be `medium` (unverified). Settled by maintainer confirmation on whether standalone `AddWorkflowResolutionAnnotation` should accept inline free-text rationale in addition to `NoteReference` (which also requires Contracts/OpenAPI changes in Group 2).
- [F29][medium] Auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation (`src/Hexalith.ChatBot.Server/Operations/GovernedOperationState.cs:950`): GovernedOperationState.Apply(MailboxEmailAssociatedToProject) does not record an entry in _decisionHistory (it carries RoutingAudit rather than DecisionAudit), so AddWorkflowResolutionAnnotation cannot annotate an auto-associated workflow. — Option 1 — deferred: keep Story 2.8 annotations scoped to DecisionAudit-bearing decision events; avoid conflating RoutingAudit with DecisionAudit or widening DecisionEnvelopeId projection semantics.
