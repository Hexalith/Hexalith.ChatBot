# Epic 1 Context: First Safe Governed Action & Command Spine

<!-- Compiled from planning artifacts. Edit freely. Regenerate with compile-epic-context if planning docs change. -->

## Goal

Build the runnable foundation for a user to complete one governed action. Bind the operation to trusted tenant and actor authority, evaluate immutable policy, admit it through one fail-closed gateway, and expose its authoritative outcome safely. Live success requires evidence that the owner committed the effect and its audit and idempotency records atomically. Later workflows and surfaces reuse these contracts and qualification assets.

## Stories

- Story 1.1: Scaffold the Runnable Canonical Module Foundation
- Story 1.2: Publish the OpenAPI Contract Spine and Typed Client
- Story 1.3: Bind Every Request to Trusted Tenant and Actor Context
- Story 1.4: Return Versioned Safe Outcomes
- Story 1.5: Establish Stable Operation Identity and Concurrency Contracts
- Story 1.6: Persist the First Isolated Policy Snapshot
- Story 1.7: Admit Commands Through the Single CommandGateway
- Story 1.8: Commit a Governed Mutation and Canonical Audit Atomically
- Story 1.9: Handle Duplicate, Conflicting, and Sensitive Non-Mutating Attempts
- Story 1.10: Complete the First Governed UI Action
- Story 1.11: Create Reproducible Safety Evaluation Assets
- Story 1.12: Accept Live Canonical Operation Execution

## Requirements & Constraints

- Derive tenant, actor, role, Project, and resource authority only from trusted server and current owner evidence. Caller input cannot broaden scope, machine identities cannot inherit human authority, and unresolved or stale evidence fails closed. Ordinary authorization cache age is at most five minutes; revocation must take effect within 60 seconds.
- Apply existence-neutral authorization and redaction across API, UI, telemetry, diagnostics, exports, and later machine surfaces. Missing and forbidden resources must not be distinguishable; restricted names, evidence, files, audit details, secrets, PII, and raw exceptions must not leak.
- Give each logical operation a lifetime-stable identity, immutable origin, correlation, stable resource identities, and expected revision or accepted equivalent guard. First commit wins; equivalent duplicates return the stored outcome, while non-equivalent reuse returns a typed conflict without another effect.
- Atomically persist each durable mutation with its event, lifetime terminal idempotency outcome, policy and approval references, and complete canonical audit envelope. Any missing element aborts the write with a typed safe failure. Sensitive denials, restricted reads, and service-client failures use a separate auditable-attempt record.
- Resolve public failure and waiting states through a versioned English/French safe-message catalog: stable code, headline of at most 80 characters, one safe explanation, terminality, and an allowed next action. Unknown codes use a deny-safe fallback.
- Return authoritative long-running status with identity, state, safe reason, origin, attempts, retry eligibility, partial-output marker, prior outcome, terminal reason, correlation, and safe next actions. Projection lag must never appear as completed work.
- Enforce first-use tenant isolation by construction and prove it with native-store and API negative tests; filters alone are insufficient. Propagate correlation through UI, client, API, gateway, EventStore, audit, publication, projection, and status.
- Accept only consented, verified-redacted, or synthetic evaluation data with provenance, version, expected result, fixture identity, and integrity hash. Sandbox resources and credentials must be tenant-scoped and production-isolated.
- A5, A6, and A13 remain open release gates. A9a blocks first use of unqualified detectors and classifiers. Tenant-material persistence requires accepted data-protection evidence. A13 requires one exact candidate with owner acceptance and Security validation of authority and fencing. Synthetic fixtures, metadata preparation, and projection evidence cannot close A13 or support pilot, tamper-evidence, or production-readiness claims.

## Technical Decisions

- OpenAPI 3.1 is the sole public HTTP contract source. Generate the typed Client from it; surfaces use only that client and cannot define competing wire models or access Dapr, stores, aggregates, or gateway internals. Failures use metadata-only RFC 9457 problem details.
- Every mutation enters one `CommandGateway` at the EventStore DomainService pre-commit seam. Authentication, tenant binding, authorization, operation identity, concurrency guard, envelope construction, and atomic-commit participation run once in order. The gateway alone selects a closed effect profile from product metadata.
- Cross-context effects go through accepted owner commands. The owner aggregate commits its effect and canonical envelope; ChatBot must not dual-write owner state or treat command preparation and projection as owner execution.
- The supported actor write path serializes turns and assigns each hash-linked envelope's predecessor and sequence. Its ACLs must exclude other writers, and provider ETag or first-write fencing must prevent competing commits. An aggregate-local event batch is not evidence that the full unit co-commits. A signed tenant checkpoint anchors stream heads without replacing or repairing a mutation envelope.
- Keep governance services internal to Server and preserve the Contracts-to-Client-to-Server/surface dependency direction. Use the canonical `.slnx` module shape, local-only AppHost, and independent architecture, conformance, integration, and browser tests.
- Policy snapshots and historical decisions are immutable and superseded by new versions. Each decision retains the exact snapshot identity and version used; unresolved policy blocks admission. For policy snapshots only, EventStore enforces logical isolation from trusted server tenant context on a shared store through Dapr. Independent runtime proof must show successful same-tenant access and no cross-tenant disclosure or mutation in persisted state. The shared-store decision does not close A6 or enable live writes.
- Publish and project only committed outcomes. SignalR is advisory, so clients re-query typed status. Verify the persisted event stream and state store, including partial failure, competing writes, duplicate predecessors, forks, reorder attempts, checkpoint rebuild, and recovery. Synthetic fixture commands stay outside the public catalog and AI allowlist.

## UX & Interaction Patterns

- The first governed route lets an authorized user inspect failure and retry only when current authority, state, revision, and retry policy permit it. Confirmation shows target and consequence; retry creates a new predecessor-linked operation rather than resuming the original effect.
- Show admission before implying work began, keep status inline, and use banners or toasts only for deduplicated transition feedback. Re-query authoritative status and preserve state and focus through conflicts, denials, degradation, and terminal outcomes.
- Use the single FrontComposer shell, `FcPageLayout`, `FcPageHeader`, and Fluent UI v5 controls for every live state. Meet WCAG 2.2 AA with keyboard/focus safety, non-color status, reduced motion, 320 CSS-pixel and 400% reflow, touch targets, and English/French parity.

## Cross-Story Dependencies

The runnable foundation enables the contract spine. Trusted context, safe outcomes, operation identity, and policy feed gateway admission, and the atomic boundary makes duplicates and conflicts safe to resolve. The UI adds no execution path. Live canonical execution depends on the operation contracts, accepted A6 policy-snapshot persistence, accepted A13 owner execution, and an approved retry profile. It must prove the contract in persisted owner state and pass the live recovery admission probe without a skip. Until then, the live path stays fail-closed.
