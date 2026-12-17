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
