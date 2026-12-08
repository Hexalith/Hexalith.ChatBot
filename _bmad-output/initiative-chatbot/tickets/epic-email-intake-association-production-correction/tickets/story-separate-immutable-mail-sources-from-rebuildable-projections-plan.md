---
title: 'Separate Immutable Mail Sources from Rebuildable Projections'
type: feature
ticket: 3
created: '2026-12-08'
status: built
baseline_revision: '7f19013c68bb66cd0b24122dc72624408658c9b4'
route: full
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context:
  - AGENTS.md
  - _bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md
  - docs/adrs/projection-rebuild-validation.md
  - docs/adrs/live-recovery-validation-drivers.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R10, R27.

**Problem:** The immutable mailbox capture exists but the shared conversation read copy is not a freshness-checked association input or an approved native tenant partition.

**Approach:** Derive a separate intake-keyed association context from committed capture events, make its status explicit, and rebuild it through EventStore without touching the source.

**Decision:** Build and verify behind the gate. Use disposable two-tenant qualification to exercise the code end to end. Leave production persistence, machine access, and live acceptance blocked until the exact binding passes native/API isolation and A6 approval. A13 stays closed to canonical ingress.

## Boundaries & Constraints

**Always:** Keep source and association sequence spaces separate. Require trusted tenant binding, exact-store native/API proof and A6 approval before first product persistence or use. Preserve A13 canonical-ingress denial. No data or existence disclosure without current owner authorization.

**Never:** Rewrite a captured source, fetch Graph on rebuild, trust caller scope or a SignalR payload, add machine capabilities, or take over participant resolution (2.4), scoring policy (2.5/2.6), or correction propagation (2.10–2.12).

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|---------------------------|----------------|
| R10, R27 | Commit | Matched tenant, `chatbot` stream and capture intake | Separate view stamps source ID/version, provenance, derivation/schema versions, redaction, retention, correlation and status | Reject malformed or mismatched scope without writes |
| R27 | Replay ordering | Duplicate, delayed, concurrent or replayed capture | Winning canonical capture sequence is retained independently of arrival time | Equal-version conflict cannot write or notify |
| R27 | Isolation | Missing/failed proof, or foreign native credential, topic, or API identity | No product writes or machine disclosure without proof; owner-positive/foreign-negative evidence for each boundary | Foreign and unknown remain indistinguishable |
| R10, R27 | Context not current | Authorized source with missing, stale, rebuilding or unavailable view | Safe state, verified source version if known, correlation and permitted next action; no stale content or scoring work | Unverified references do not reveal source metadata |
| R27 | Rebuild | Authorized, pinned canonical source/event set | Independently built and rebuilt normalized persisted contents match; compare measured duration to four hours | Record divergence, measured overrun or unmeasurable distinctly |
| R27 | Invalidation | Effective committed change | Tenant-grouped bounded `ProjectionChangedDetail`; UI re-queries typed status | No nudge on failed/duplicate/stale write; reconnect re-queries |
| R10, R27 | Failure diagnostics | Source, store, rebuild or delivery failure | Log and trace only bounded correlation, versions, state and safe reason | No raw mail, participants, evidence, restricted Project data or exception text |

</frozen-after-approval>

## Code Map

- `src/Hexalith.ChatBot.Server/Association/Intake/MailboxSourceRecord.cs` — canonical write-once aggregate state. `Projections/ProjectConversationSourceEmailView.cs` is a derived copy, never rebuild or authority input.
- `src/Hexalith.ChatBot.Server/Projections/ChatBotDomainProjectionHandler.cs` and `ChatBotProjectionFanOutEndpoints.cs` — legacy mailbox replay/fan-out, including attachment work. Do not use the unbound shared-topic fallback for the new projection.
- `src/Hexalith.ChatBot.Server/Projections/ReviewQueueStore.cs` and `Authorization/ChatBotBoundOwnerStreamGateway.cs` — authoritative owner-stream checks. EventStore 5.8 supports named async rebuild handlers as used by Projects' `ProjectReadProjectionHandler`.
- `src/Hexalith.ChatBot.Server/Queries/ChatBotReadQueryHandler.cs`, `AssociationRoutingStatusQueryHandler.cs`, `Gateway/Stages/AssociationScoringOrchestrator.cs` — trusted query scope and existing downstream consumer.

## Tasks & Acceptance

**Execution:**

- [x] `src/Hexalith.ChatBot.Server/Projections/` and `Routing/ChatBotCatalogDeclarations.cs` — register a named mailbox association context fold with gated EventStore writer and rebuild preparation. Use optimistic ETags and an effective-write outcome. Bind tenant, topic, source stream and store before projection I/O. Share normalization across delivery and rebuild, not effectful handlers.
- [ ] `docs/adrs/projection-rebuild-validation.md` — qualify the production EventStore operator path once the owned SDK supports the exact authorized domain/projection pair, canonical conflict recovery, and a post-promotion hook. Retain the A6 and product native/API enablement gate. No production acceptance or story `done` transition is claimed.
- [x] `src/Hexalith.ChatBot.Server/Queries/` and `Gateway/Stages/AssociationScoringOrchestrator.cs` — reuse protected query and command admission. Verify freshness against the capture event sequence, not stream head. Expose a typed intake-point status and include it in routing status only with a verified association-to-intake link. Bind API changes in `src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml` and the generated client. Prevent missing/stale context from reaching scoring dependencies.
- [x] `src/Hexalith.ChatBot.Server/Projections/ChatBotProjectConversationHub.cs` and `src/Hexalith.ChatBot.UI/State/AssociationReview/` and `State/ProjectConversation/` — reuse FrontComposer scoped projection subscriptions with authenticated tenant membership and typed reload on signal/reconnect. Preserve existing hub methods. Use metadata-only source-generated logs and `EventStoreDomainDiagnostics` traces.
- [x] `tests/Hexalith.ChatBot.IntegrationTests/Recovery/` and `src/Hexalith.ChatBot.Server/Audit/RecoveryTargets.cs` — reuse the recovery dataset/digest reporting pattern and target. Compare independently seeded and rebuilt persisted rows against canonical capture inputs, without the legacy attachment path. Include elapsed time, failure semantics and source-immutability assertions.
- [x] `tests/Hexalith.ChatBot.{Server,Conformance,Integration,UI.E2E}.Tests/` — cover the matrix in disposable qualification, including native persisted state across two isolated identities, HTTP negatives with owner positives, topic denial, real tenant-group delivery and Chromium typed refresh.

**Acceptance Criteria:**

- R10. When rebuilding or projecting, canonical capture history and retained source fields shall remain unchanged.
- R27. When exact-candidate proof is absent, live qualification shall remain blocked even if disposable qualification tests pass.

## Implementation Notes

- The named fold compares exact committed capture evidence before writing. EventStore's SDK receiver scopes the disposable subscription and durably admits the delivery before the handler compares the raw fingerprint. The product registers no approved binding. Source capture, legacy projection delivery, and A13 ingress refusal are unchanged.
- Matrix evidence: `MailboxAssociationProjectionTests` covers commit, concurrent/duplicate/stale/conflicting delivery, intake eligibility, typed freshness and safe diagnostics. `MailboxAssociationContextIsolationTests` covers qualified identity and neutral HTTP refusals. `AssociationScoringOrchestratorTests` covers downstream refusal, authorized typed detail and no directory work. `MailboxAssociationChangeHubE2ETests` and `MailboxAssociationProjectionBrowserTests` cover authorized SignalR delivery and typed refresh on signal/reconnect.
- `NativeMailboxAssociationProjectionTests` ran through the SDK broker callback and named rebuild dispatcher on disposable Redis/Dapr. Two persisted synthetic source streams and the control projection retained their bytes and ETags. The independently stamped and rebuilt row matched in 63.026 ms. Both tenants' provider credentials were denied foreign row reads/writes and topic access. This is bounded qualification, not product EventStore ingress or production-scale recovery evidence.
- The pinned EventStore `/api/v1/admin/projections/{tenantId}/{projectionName}/replay` controller uses the same value for domain and projection name and requires GlobalAdministrator. The named dispatcher supports the internal replay, but this controller does not provide a tenant-authorized product trigger for it. No alternate privileged ChatBot route was added. The full-replay SDK promotes the prepared batch without a post-commit notification callback. Ordinary effective delivery does signal; replay preparation does not. These limits and A6/native product approval remain open.
- Seven Debug test projects built. Server 29, Conformance 15, Client 154, Architecture 136, Chromium 2, immutable-source integration 1 and native replay/isolation 1 all passed with zero skips. The regular UI lane was 668/670. `EveryCatalogCodeShouldHaveCompleteLocaleSpecificCopy` fails for English and French at `Failure_Catalog_authenticity_strictness_invalid`. This also reproduced in a pre-story Release artifact, and the key is absent in the unchanged baseline resources. No CI or test gate was weakened.
- After review, the same native-qualified fixture verified the protected HTTP owner read returned `Current` with source version 2 and only four status fields. The foreign and unknown requests returned byte-identical denials. The native rebuild measured 82.368 ms, matched the independently stamped row, and left both source histories and the control tenant unchanged.
- Final verification passed with zero skips in the 155-case CI-style Release package Server selection, 17 Conformance cases, 154 Client cases, 136 Architecture cases, all 670 UI tests, two Chromium cases, source-immutability integration and the native test. The English/French resources now include the three missing mailbox-policy messages, with unchanged test assertions. The extra Debug source-mode Server bootstrap selection encountered 26 SDK startup-policy errors because its legacy fixture replaces workload policies. The same selection passed in Release package mode. No test or policy was bypassed in the delivered change.

## Plan Change Log

## Review Triage Log

### Quick pass 1

Verified findings: 4 high, 5 medium, 1 low.

| Verdict | Route | Evidence |
| --- | --- | --- |
| High | Patch | `AssociationScoringOrchestrator` checks supplemental intake authority only on the failed branch. The scoring admission row covers the association and Projects, not the selected intake. Add the separate existing operation-resource owner check before reading or scoring. |
| High | Patch | `AssociationRoutingStatusQueryHandler.SuppressContext` retains intake identity/source provenance and correction Project data after the link fails. Remove these fields on the suppressed response and assert the leak boundary in the HTTP test. |
| Medium | Patch | `MailboxAssociationContextProjection.ProjectAsync` selects only the lowest capture before verification. A valid earlier delivery can hide a conflicting later event in the same request. Verify every capture against one authoritative stream read before writing. |
| High | Defer | EventStore 5.8 `DaprEventStoreDomainEventMarkerStore` admits the raw fingerprint before handler invocation and cannot release it to a different fingerprint. The native test intentionally isolates the identity that encounters a conflict. The production SDK binding remains unregistered pending an owner-supported pre-admission source check or canonical recovery protocol. |
| Medium | Patch | `ProjectVerifiedAsync` conflates pre-write read failures and indeterminate write failures. Only the latter should hold the SDK delivery fence. Keep distinct outcomes and test that a pre-write failure is retryable without a write. |
| Medium | Patch | `MailboxAssociationContextReader` returns `Current` before testing for a pending rebuild envelope. A same-source staged promotion can leave the matching previous value visible. Check the compacted state before offering current scoring input. |
| High | Defer | EventStore 5.8's admin replay cannot name ChatBot's domain and this projection independently, and requires GlobalAdministrator. Its SDK replay dispatcher provides no post-promotion notification hook. Both are pinned platform integration gaps; no production operator route or replay SignalR claim was made. |
| Medium | Patch | `NativeMailboxAssociationProjectionTests` reports elapsed results on returned dispatch outcomes but not when replay throws or reaches the fixture deadline. Record measured elapsed and `unmeasurable` on that failure path. The proven dataset remains the bounded synthetic baseline, not a production-scale four-hour proof. |
| Medium | Patch | The HTTP test proves authorized degraded results and foreign denial while the native test proves stored current state, but no HTTP positive reads the qualified native row. Add the owner-current and foreign/unknown requests to the qualified fixture without enabling the product binding. |
| Low | Patch | New native and client test files add three helper types in the test class file. Move each helper to its own type-named file per the Hexalith baseline. |

All eight patch findings were addressed and exercised. The two platform deferrals are recorded in the initiative deferred-work ledger. Release verification exercised the retained legacy machine routing, the exact intake authority check, prepared-marker freshness, full capture batch verification, known-no-effect retry and indeterminate-write fencing. The disposable native fixture now checks both qualified provider isolation and the protected API against the persisted current row.

## Design Notes

- A point read adds no cache or cursor. Never accept a cache key or cursor as authority; any existing paged consumer keeps its authenticated tenant/query cursor scope. A tenant prefix in the shared `chatbot-statestore` is not a native boundary.
- `ReadModelWritePolicy.UpdateAsync` saves even when its transform returns the old value. Use the supported ETag path with a no-write branch or a named SDK batch, so duplicate arrivals cannot emit false invalidations.

## Verification

- Use `run-with-temp` for ad hoc verification jobs that create scratch workspaces. Keep scratch paths under its `$TMPDIR`, retain useful result logs outside it, and wait for child work to finish.
- `run-with-temp python3 .github/scripts/with-source-mapping.py dotnet build tests/Hexalith.ChatBot.IntegrationTests/Hexalith.ChatBot.IntegrationTests.csproj --configuration Debug -m:1` — repeat for the other changed lanes, then run each focused test assembly with `-class` and require zero skips.
- Add and run `run-with-temp bash tests/Hexalith.ChatBot.IntegrationTests/run-native-mailbox-association-projection.sh` — disposable tenant-scoped Dapr/native clients, authorized HTTP and protected-topic tests, measured baseline rebuild, zero skips. Require a real provider-negative observation, not different-key absence.
