---
ticket: 9
title: 'Handle Duplicate, Conflicting, and Sensitive Non-Mutating Attempts'
type: 'feature'
created: '2026-12-03'
status: in-review
baseline_revision: "efa20a53d5722dcb4fb964c50aa2e8701d040493"
story_key: '1-9-handle-duplicate-conflicting-and-sensitive-non-mutating-atte'
route: 'dispatch'
review_loop_iteration: 0
context:
  - '_bmad-output/implementation-artifacts/epic-1-context.md'
  - 'docs/story-evidence-integrity.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** The write gate runs before receipt lookup, legacy replay writes bookkeeping, and sensitive refusals lack a separate durable record.

**Approach:** Resolve existing operations with an authorized, read-only canonical receipt lookup. Keep sensitive non-mutating attempts separate from domain commits and idempotency.

**Delivery decision:** Stage fail-closed behavior now. Prove successful replay, decision fencing and separate attempt recording in isolated synthetic storage. Keep live writes refused. Track the qualified owner receipt and durable attempt bindings as outstanding under A6 and A13.

## Boundaries & Constraints

**Always:** Bind lookups to current trusted tenant, actor and target authority. Verify the owner-committed terminal receipt and current authority for both submitted and stored scopes before disclosure, and compare normalized payload, tenant, target, authority, policy, approvals and original expected revision. Preserve committed identity, revision and correlation. For attempts use server UTC and closed metadata: applicable tenant/scope, actor/type, operation/decision, reason, correlation, policy/evidence references, redaction and outcome. Mark unavailable facts explicitly. Use approved family retry rules only.

**Never:** Probe foreign scopes, infer commitment from coarse admission, status projections or recovery queues, or repair state during replay. No raw payloads, credentials or protected metadata in responses or exports. Do not weaken Story 1.8’s write refusal or use attempt evidence as a mutation receipt. No new public command, migration or deployment.

## I/O & Edge-Case Matrix

| Given | When | Then |
| --- | --- | --- |
| Authorized equivalent committed request | Redelivery or resubmission after lost acknowledgement | Return the original outcome with no writes, dispatch or downstream effect. |
| Same lifetime ID, differing semantic input | Authorized lookup finds a committed receipt | Return typed `idempotency-conflict` without prior outcome or state change. Unauthorized and absent targets remain indistinguishable. |
| Two human decisions for one tenant-scoped slot | Both compete at the owner fence | The first committed decision stands. The losing authorized request receives the recorded disposition without another decision. |
| No verified commit | Outcome is queried or request retried | Do not imply completion. Only the approved family rule may authorize continuation or a linked successor. |
| Sensitive denial, restricted read, service-client failure or invalid transition | Attempt is handled | Record only the separate redacted attempt. If recording is unavailable, preserve safe refusal with no protected read or domain effect. |

</frozen-after-approval>

## Code Map

- `S=src/Hexalith.ChatBot.Server`, `T=tests/Hexalith.ChatBot.Server.Tests`, `C=tests/Hexalith.ChatBot.Conformance.Tests`.
- `S/Gateway/ChatBotCommandAdmissionPipeline.cs` checks atomic participation before lookup. `RecordDuplicateReplaySideEffectsAsync` and `Idempotency/DaprCoarseIdempotencyStore.cs` mutate bookkeeping. `CommandGateway.cs` maps safe conflicts and legacy replay. Preserve legacy mailbox duplicate bookkeeping separately. Committed revision belongs to authoritative operation status, not the legacy 202.
- `S/Gateway/Stages/ChainedAuditWriter.cs` sends denials only to in-memory storage. `ChatBotDomainServiceAdmissionStage.cs` can emit ordinary SDK rejections. Neither is the separate durable attempt path.
- `S/Operations/CommandOperationReducer.cs` defines scoped slot/retry behavior, not persistence. Story 1.8’s synthetic fence and lost-ack test supply the persisted test base.

## Tasks & Acceptance

- [x] `S/Gateway/ChatBotCommandAdmissionPipeline.cs`, `CommandGateway.cs` — isolate verified receipt lookup after authorization and before fresh admission. Preserve safe typed results and no-write refusal on lookup ambiguity.
- [x] `S/Gateway/ChatBotCommandAdmissionPipeline.cs`, `ChatBotDomainServiceAdmissionStage.cs`, `S/Authentication/ChatBotApplicationBoundaryResultHandler.cs`, `S/Queries/ChatBotReadQueryHandler.cs`, `AdminQueueSummaryQueryHandler.cs` — route authorization, restricted reads, invalid transitions and blocked AI (including indeterminate classification and unresolved policy) to a typed attempt recorder. Never masquerade as an owner write or return audit-required data without the required evidence.
- [x] `T/Gateway/CommandGatewayAdmissionApiE2ETests.cs`, `T/Authentication/ChatBotApplicationBoundaryResultHandlerTests.cs` — exercise matrix edges, unavailable dependencies, cross-scope lookups, changed transport correlation, and unchanged denial responses.
- [x] `C/AtomicMutationConformanceTests.cs`, `C/Harness/SyntheticAtomicMutationFixture.cs` — inspect reopened stream/store and distinct attempt records after replay, conflict, slot contention, lost acknowledgement and attempt outage. Scan outputs and records with synthetic leakage sentinels.

- Given an authorized duplicate or competing decision, when the conformance matrix runs, then reopened state shows one authoritative decision/effect and unchanged committed evidence.
- Given a restricted request, when the attempt sink succeeds or fails, then responses stay safe and no domain event or terminal mutation record is created by the attempt.

## Implementation Notes

- Receipt replay is read only after current authorization of submitted and stored scopes. A configured reader uses one refusal for missing, unavailable and inaccessible receipts. No production receipt reader is registered. Legacy mailbox suppression is separate.
- The attempt recorder has no live sink. Denials stay safe and audit-required queue summaries stop before reading. Bound operation ULIDs and owner-verified, tenant-scoped opaque decision-slot references are recorded only when applicable. Invalid transitions stop before reservation.
- Live owner reads, durable attempt recording and direct SDK owner end-state proof remain outstanding under A6/A13. Story 1.12 owns live execution acceptance.

## Spec Change Log

## Review Triage Log

| Finding | Verdict | Route | Evidence |
| --- | --- | --- | --- |
| B1 SDK replay rejection | high | patch | The SDK router treats a domain admission rejection as events. The staged receipt lookup must be HTTP-only. |
| B2 authoritative revision read | medium | defer | The submission schema has no revision and status is a separate read model. An owner-backed status binding and no-repair proof require Story 1.12. |
| B3 real decision-slot winner lookup | medium | defer | The receipt seam is actor/operation-scoped. The isolated owner fixture fences the slot. The authorized live winner lookup belongs to owner acceptance. |
| B4 non-payload policy or approval equivalence | high | defer | Fingerprints cover declared inputs, not evidence held only by the owner. The staged fixture compares those values. Require exact fact binding at live integration. |
| B5 evidence delimiter collision | medium | patch | Owner evidence IDs and versions can both contain colons. Fingerprint them as separate structured fields. |
| B6 SDK lacks equivalent concurrency fields | medium | defer | The SDK submission adapter does not preserve the HTTP revision/slot envelope. No canonical replay on that route is in the accepted stage. |
| B7 compliance audit reads require a separate acknowledgement | maybe-false | defer | S9 grants and per-project redaction protect these existing investigation routes. Verify which authorized S9 read classes require a separate pre-read acknowledgement under the qualified scope. |
| B8 denied reads lose closed reason | medium | patch | The read base collapses distinct grant failures into `SafeNotFound` for the record as well as the response. Retain the safe internal reason and do not infer existence from a neutral miss. |
| B9 classifier evidence and remediation absent | medium | defer | The new attempt contract does not retain classifier lineage or remediation for an otherwise valid artifact. Bind only validated artifact/input metadata when A9a qualifies the exact classifier. |
| B10 blocked AI can attribute unrelated policy | medium | patch | The approval gate drops the policy reference on block. Do not substitute unrelated profile evidence. |
| B11 nonhuman slot lookup | high | patch | Fixture read bypasses the `Commit` actor/slot shape guard. Apply the same guard before lookup. |
| B12 stalled audit sink | high | patch | Denials await the sink, so caller cancellation alone cannot guarantee an eventual safe refusal. |
| E1 SDK ordinary rejection may append | high | patch | Same native behavior as B1. Disable new SDK receipt lookup and leave native zero-write proof to the owner rather than interpreting SDK responses as end state. |
| E2 read tenant prechecks bypass audit | medium | patch | Project conversation and task-intent handlers can return before the shared dispatcher records the denial. |
| E3 receipt token not lifetime identity | medium | patch | Generic safe-token validation accepts inputs outside the operation ULID contract. |
| E4 dictionary key casing | medium | patch | Proposal metadata supports ordinal dictionary keys, which are not case-insensitive typed members. |
| E5 invalid policy evidence reference | medium | patch | Require a valid identifier, positive version and current applicable proof before recording a policy reference. |
| E6 stalled attempt with connected caller | high | patch | Same acknowledgment bound as B12. |
| E7 malformed slot lookup | high | patch | Same fixture validation hole as B11. |
| E8 orphaned owner component | medium | patch | An event for the same operation can exist in a different resource without an audit receipt. Fixture must refuse rather than append a second effect. |
| E9 contention wait unbounded | medium | patch | If the first write cannot stage, waiting for its callback has no local bound. |
| V1 compatibility route denial coverage | medium | patch | Both routes need an attempt count and public redaction assertions in addition to the existing HTTP result. |
| V2 authority expires during acknowledgment | medium | patch | Exercise revoked/expired authority after a successful acknowledgement but before the protected stream read. |
| V3 payload-only differential | medium | patch | Changing the note target also changes owner scope. Use a policy/approval input change with identical scope. |
| V4 SDK staged-path verification | medium | patch | The new negative control must prove SDK does not invoke receipt replay. A `/process` result is not native owner proof. |
| V5 positive summary test fails | medium | patch | The old test fixture did not register a separate sink, so the 503 prevented its existing authority assertions. |
| Full Server Folders dependency-mode discrepancy | medium | defer | The source-mapped Debug suite fails the untouched Folders canonical key test when owner observations change. The pre-edit Release binary passes that test. Qualify against the Folders client source and package modes separately. |

## Verification

- Use `run-with-temp python3 .github/scripts/with-source-mapping.py dotnet build <project> -c Debug -m:1` for the Server, Conformance and Architecture test projects. Run each xUnit host individually. Record baseline blockers separately from focused results. Synthetic evidence is not native owner acceptance.

- Focused Debug fallback compiled Server, Conformance and Architecture using the same source-mapping command with `--no-restore -p:BuildProjectReferences=false`. `dotnet <test-assembly> -class <class>` or `-method <method>` ran each lane individually.
- Final matrix: Server 28 passed (owner receipt, concealed absence, restricted read, blocked AI and boundary denial). Conformance 213 passed, including 60 atomic cases: committed duplicate/ambiguity, conflict, concurrent decision, lost acknowledgement, uncommitted refusal, and separate attempt records across storage success/outage. All had zero failures or skips. Earlier focused regression checks passed 31 SDK refusal, 4 transition, 2 order, and 4 authority architecture cases. Logs: `../../.artifacts/story19-gapfix-*.log` and `../../.artifacts/story19-*.log`.
- Exact source-mapped builds for all three projects exited 1 in `references/Hexalith.Memories/Directory.Build.props(116,5)`, which expects Commons under the selected Platform root. Full Architecture: 134 passed, 1 failed, 0 skipped. The unchanged FrontComposer wrapper pins `Hexalith.Conversations.Client` 2.2.1 while Builds selects 2.3.0. No dependency or gate change.

- After review patches, all 34 focused Server and all 66 focused atomic Conformance cases passed. Full Debug hosts: Server 4,214 passed, 1 failed, Conformance 219 passed, Architecture 134 passed, 1 failed. No skips or other errors. Exact hosts and logs: `run-with-temp dotnet tests/Hexalith.ChatBot.<lane>.Tests/bin/Debug/net11.0/Hexalith.ChatBot.<lane>.Tests.dll` (`../../.artifacts/story19-final-{server,conformance,architecture}.log`).
- The full Server failure is the unchanged `FoldersFolderStoreTests.StoreMailboxAttachmentShouldKeepCanonicalIdentityWhenOwnerObservationsChange` source-mode case. The pre-edit Release assembly passed that method; the pinned source-mode result differs. Architecture still fails the unchanged FrontComposer pin check. The stage stays in review under the repository completion policy. No native owner claims.

## Migrated canonical acceptance criteria

**Traces:** R1 (FR55), R3 (FR57), R6 (FR68), R8 (FR80), R11 (FR90)

**Acceptance Criteria:**

**Given** an already committed operation and an equivalent request carrying the same lifetime-stable operation ID
**When** the request is submitted again from an authorized equivalent context
**Then** the gateway returns the stored canonical outcome without dispatching, publishing, projecting, notifying, or invoking an external effect again
**And** the returned response retains the original committed identity, revision, and correlation relationships.

**Given** an existing operation ID and a request with a non-equivalent normalized payload, tenant, target, authority, policy, approval, or expected revision
**When** idempotency validation runs
**Then** the request receives typed `idempotency-conflict` without changing either operation
**And** the response does not disclose the conflicting operation to an unauthorized actor.

**Given** two human decisions competing for one authoritative decision slot
**When** they arrive concurrently
**Then** first commit wins and the losing request returns the recorded current or terminal outcome
**And** neither decision is overwritten, retried in place, or represented as a second authoritative decision.

**Given** an at-least-once delivery or a retry after an ambiguous transport response
**When** the original operation outcome is queried or resubmitted
**Then** committed work replays the stored outcome and uncommitted work follows its family-specific retry contract
**And** no repeated committed domain or external effect occurs.

**Given** a denial, restricted read, service-client authentication or authorization failure, invalid transition, or other declared security-sensitive non-mutating attempt
**When** it is handled
**Then** a separate canonical attempt record captures the authorized metadata required for actor, scope, reason, correlation, policy, redaction, and outcome
**And** it is not misrepresented as a committed domain mutation.

**Given** security-attempt recording is unavailable
**When** a restricted read or unauthorized mutation is attempted
**Then** access and mutation remain denied with an existence-neutral safe response
**And** unavailable recording never broadens access, returns protected content, or causes an untracked domain mutation.

**Given** conformance tests for equivalent duplicates, conflicting duplicates, concurrent decisions, transport retries, denials, restricted reads, and service-client failures
**When** they execute
**Then** event-stream and state-store assertions prove exactly-once authoritative outcomes and the required separate attempt records
**And** redaction scans prove no restricted payload, PII, or secret entered public responses or diagnostic exports.

**Requirements:** FR55, FR57, FR68, FR80, FR90, ARCH-13, ARCH-16, ARCH-17, NFR2, NFR4, NFR10, NFR13, NFR13a, NFR15, NFR15a, NFR19, NFR32, NFR50, NFR51.

## Migration provenance

- Original build record: [spec-1-9-handle-duplicate-conflicting-and-sensitive-non-mutating-attempts.md](../../../../implementation-artifacts/spec-1-9-handle-duplicate-conflicting-and-sensitive-non-mutating-attempts.md).
- Baseline is the recorded original build baseline, not the migration revision.
