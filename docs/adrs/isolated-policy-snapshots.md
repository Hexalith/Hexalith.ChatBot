# ADR: Isolated policy snapshots — synthetic foundation, live writes denied

## Status

Partially implemented. Story 1.6 remains in review. A6 protection and independent
runtime proof of logical tenant isolation remain incomplete. This decision does
not authorize live policy persistence, onboarding, pilot data, compliance claims,
or production readiness.

## Context

A6 is the data-protection release gate: the `openBlockers` entry with `gate: "A6"`
in [`release-metadata.json`](../../release-metadata.json) requires accepted
data-protection and owner-runtime evidence for the exact candidate.

## Decision

### Logical tenant boundary on shared storage

The story owner confirmed on 2026-12-04 that Story 1.6 uses a shared
EventStore-backed store through Dapr. ChatBot stays storage-provider agnostic.
No database, schema, or EventStore actor deployment is allocated per tenant for
this design. This supersedes the earlier requirement for a physical tenant
partition for policy snapshots only.

EventStore must enforce the logical tenant boundary before reads or writes,
using tenant identity derived from authenticated, authorized server context.
Scope snapshot identity and version lookup, history and replay, projections,
caches, cursors, and export or recovery readback to that same tenant. A
caller-supplied tenant value cannot select another tenant's scope. Tenant-qualified
keys help address records but do not grant access. Filtering results after
retrieval is not an authorization boundary. Backing-store access remains limited
to the EventStore path and separately authorized operations. This is not a claim
that PostgreSQL or another provider enforces row isolation between tenants.

### Current refusal behavior

The gate covers commands that propose a replacement tenant policy or configuration
snapshot, plus policy approval and direct threshold activation. Its eight members are:

- `SubmitTenantPolicyChange`
- `ApproveTenantPolicyChange`
- `SetAssociationConfidenceThresholds`
- `SubmitEscalationPolicyChange`
- `SubmitNotificationRoutingChange`
- `SubmitMailboxConfigurationChange`
- `SubmitRetentionConfigurationChange`
- `SubmitDataClassInventoryChange`

The persistence gate covers every command the audit map classifies as
`tenant-policy-mutation`, unioned with every Contracts `IChatBotCommand` that has a
public `Proposed*SnapshotId`, `Pending*SnapshotId`, or `Activated*SnapshotId` property.
The guard test
`TenantPolicyPersistenceGateTests.GateMustDenyEveryAuditClassifiedOrStructuralPolicySnapshotCommand`
discovers that structural set independently of the gate and asserts it is nonempty
before checking denial coverage.
The retention and inventory contracts and their suspended admission are also
documented in [`data-class-inventory-and-retention-policy.md`](data-class-inventory-and-retention-policy.md).

The [2026-10-17 Story 1.6 code-review scope decision](../../_bmad-output/implementation-artifacts/spec-1-6-persist-the-first-isolated-policy-snapshot.md#review-findings-round-14)
keeps the per-target `Submit*RateLimit` and disable/quarantine controls for AI
actors, service clients, mailbox sources, command capabilities and outbound
channels outside this gate: these are operational controls with
no proposed snapshot or old/new snapshot fingerprints. `SubmitConsentLawfulBasisRecord`
also stays outside the gate because it records per-subject consent, rather than
proposing a replacement tenant policy or configuration snapshot.
`SubmitTenantExportRequest` and `SubmitDeletionErasureRequest` also stay outside
this gate because they reference snapshot identifiers rather than propose replacements.
This exclusion does not establish A6 acceptance for either workflow.

All eight commands are denied before committed-receipt lookup, admission reservation,
or dispatch. This applies to legacy and canonical HTTP requests, SDK `/process`
requests, and correctly signed admission markers. A marker proves transport
integrity, not protection or isolation approval. HTTP admission runs the gate
after authentication, tenant binding (including payload tenant targets) and grant
authorization, so those denials keep their reason and spike counter. SDK `/process`
runs it after authentication and the envelope tenant check but before payload
validation, the canonical-target check, payload tenant-target binding and grant
authorization. A caller whose envelope subject and tenant match therefore receives
`policy-snapshot-unavailable`, recorded without a spike-counter increment, where
the ungated path would return another reason. A malformed payload would get
`invalid_command_payload`, which would record no authorization-failure fact and no
increment. `SubmitEscalationPolicyChange`, `SubmitMailboxConfigurationChange`,
`SubmitRetentionConfigurationChange` and `SubmitDataClassInventoryChange` have no
canonical dispatch target, so every other unmarked request for them would get
`authorization_denied` at the canonical-target check. For the other four, a
misrouted aggregate would get `authorization_denied`, a payload naming another tenant
would get `tenant_mismatch`, and a caller without a grant, such as a relayed
`service-account-*` subject, would get the command's authorization reason:
`notification_routing_unauthorized` for `SubmitNotificationRoutingChange`,
otherwise `threshold_policy_unauthorized`. Each of those authorization reasons
would record the fact and increment the spike counter. This order is decided; the
request is denied either way. The SDK check enforces A6 on the validly marked
`/process` path before `RevalidateMarkedCommitAsync`. That revalidation checks
the common commit boundary and does not run the shared fresh-admission policy
gate. An unmarked request would still be denied without the SDK check, at the
canonical-target check, by authorization, or by the shared pipeline gate. Policy
denials record the existing
metadata-only authorization-failure fact with `policy-snapshot-unavailable`, mapped
by the safe-message catalog to `dependency_degraded`. No protected policy values
are included in that outcome. Denials with `policy-snapshot-unavailable` do not
increment the authorization-failure spike counter. These facts are currently kept
in process. Live durable attempt-sink binding remains open. On SDK `/process`,
the denial also returns the metadata-only `ChatBotDomainServiceAdmissionRejected`
event. EventStore treats it as an ordinary domain rejection: it persists and
publishes the event on the target stream and returns that cached terminal rejection
to a retry with the same message ID, so an SDK producer gets no retryable outcome,
unlike the gateway 503 below. The event carries no policy values.

The gateway reports this denial as a retryable HTTP 503 `dependency_degraded` with
`retryable: true` and `clientAction: retry-later` by design. Policy persistence keeps
being denied until A6 protection and runtime proof of logical isolation are accepted.
An unresolved-policy AI decision retains `policy-snapshot-unavailable` internally;
the caller sees non-retryable HTTP 403 `refusal_blocked_action`. Admission calls
`ChatBotAttemptRecorder` for these blocked AI outcomes. That in-process invocation
does not establish durable recording because live attempt-sink binding remains open.
The gateway 503 and the AI-path 403 differ intentionally.

### Local observation of the HTTP policy gate

For a disposable qualification run only, set `ChatBot:PolicyRefusalQualification:Enabled=true`
(`ChatBot__PolicyRefusalQualification__Enabled=true` in the environment) on the
ChatBot Server. The setting is off by default and is honored only in `Development`
or `Testing`. The exact ChatBot Server process must make .NET diagnostic IPC
available locally to the independent observer. Attach through that IPC with .NET
EventPipe before sending the bound requests. Select the
`Hexalith-ChatBot-PolicyRefusalQualification` provider at Informational level and
match event ID `1` (`PolicyWriteRefused`) with `cause` equal to
`policy-snapshot-unavailable`. Collect one matching `fingerprint` for each request
in the run window. Do not infer the cause from a 503, a missing event, or a duplicate.

The event occurs during its HTTP request, even if an observer reads the trace
later. A future preflight successor must bind the EventPipe occurrence time to the
submission window and distinguish it from the observer's trace-read time and the
native backing-store after-capture window. The historical verifier requires its
`observedAtUtc` in that later after-capture window. Do not relabel an earlier
occurrence as a later observation to satisfy it or modify historical evidence.

The provider emits only `fingerprint` and the fixed `cause`. It does not expose
tenant, actor, command, correlation or task IDs, request contents, or the standalone
body digest. It does not add a response field, log entry, production telemetry
signal, or persisted record. The HTTP adapter streams a digest only with an active
observer and a known, exact body length of 1 through 65,536 bytes. Bodies outside
that budget or without a length still follow normal request handling. Earlier
refusals and fallback dependency errors do not emit the event. The separate SDK
`/process` path does not emit it.

To match a request, independently recompute the `v1` fingerprint using the exact
HTTP entity bytes as received by the contract parser (including any whitespace),
the accepted command type and ID, the fixture's trusted tenant and actor IDs, and
the **resolved** correlation and optional task IDs. Parsed command, correlation,
and task ULIDs use their canonical uppercase values regardless of wire casing.
Apply the gateway's existing resolution rules, including a command ID fallback for
an invalid or missing correlation header and a null task ID for an invalid or
missing task header. Do not change the body bytes to reflect these resolved values.
In order, hash the following byte sequence with SHA-256:

1. The ASCII bytes `hexalith.chatbot.policy-refusal.v1`, with no terminator.
2. Command type, command ID, trusted tenant ID, trusted actor ID, resolved
   correlation ID, and resolved task ID. Encode each as a signed 32-bit big-endian
   UTF-8 byte length followed by its exact UTF-8 bytes, with no further normalization.
   An absent task ID is length `-1` (`ff ff ff ff`) with no bytes following it.
3. The 32 raw bytes of the SHA-256 digest of the exact request body. Do not hash a
   reserialized command, HTTP headers, transfer framing, or the hex digest text.

Encode the outer digest as 64 lowercase hex characters prefixed with `v1:`.
This is a binding, not a signature or proof of the sender. For example, the following
synthetic encoding vector is not an admissible policy body:

| Field | Value |
| --- | --- |
| Command type | `SubmitTenantPolicyChange` |
| Command ID | `01ARZ3NDEKTSV4RRFFQ69G5FAY` |
| Trusted tenant ID | `tenant-alpha` |
| Trusted actor ID | `actor-alpha` |
| Resolved correlation ID | `01ARZ3NDEKTSV4RRFFQ69G5FAW` |
| Resolved task ID | `01ARZ3NDEKTSV4RRFFQ69G5FAX` |
| Body bytes in hex (`{"example":true}` plus LF) | `7b226578616d706c65223a747275657d0a` |
| Body SHA-256 in hex | `d15be58e7eb7f9813a8f87e0f093475bdaeb61a22917641168ced318ca61b2e2` |
| Fingerprint | `v1:e925e1bdda5804e01ff6157c064740611ab95bcd9912e4f95d3aac94e6ed0529` |

This signal provides diagnostic readiness only. The historical refusal preflight
guard remains in place. Story 1.6 stays in review, A6 stays open, and live policy
writes stay disabled. AC5, AC6, and AC7 still need the independent native observations,
current owner authority, and protection approval for the exact candidate.

The internal snapshot, history fold, and resolver are explicitly synthetic. They
have no DI registration, store, event subscription, or runtime persistence path.
Snapshot construction copies nested lists and dictionaries, validates the closed
policy schema, and retains tenant, snapshot ID, policy/schema versions, effective
UTC, actor, provenance, redaction, retention, legal hold, export/deletion, backup,
encryption, supersession, and rollback references. All protection references are
unaccepted synthetic metadata; the model cannot confer A6 acceptance. Diagnostics
must label this material synthetic and must not export policy values or secrets.

History is append-only: exact equivalent ID/version reuse replays the original;
conflicting reuse retains it without change. Replacement and rollback append new
versions with later effective times and explicit predecessor references. A
rollback also identifies its historical source and must reproduce that source's
values and schema. Historical decision references remain exact tenant/ID/version
tuples. The synthetic resolver requires trusted tenant context, authorization,
fresh evidence, and a single exact match; it returns no default on ambiguity,
malformed references, missing versions, or foreign tenants. The AI evaluator also
matches the trusted request tenant and the requested snapshot ID, requires a
positive resolved policy version, and retains that exact tuple in resolved decisions
and in `ChatBotApprovalResult`. Carrying it into persisted events remains deferred
to Story 1.6's open live-persistence scope, tracked in
[`deferred-work.md`](../../_bmad-output/implementation-artifacts/deferred-work.md).
The request carries no expected version. The evaluator returns a redacted unavailable outcome for unresolved,
stale, invalid, or foreign snapshots. The production snapshot
provider remains unavailable. A future live provider must resolve the tenant's
current effective snapshot for new decisions and deny a caller-selected superseded
snapshot as stale. Exact historical resolution remains available only for audit
and replay.

## Consequences

Before enabling live persistence, qualify the exact candidate using two test
tenants on the same real backing store. Independently witness successful
authorized writes and reads for both tenants, denied cross-tenant access, and
the persisted end state after each. Bind the effective configuration, logical
tenant mapping, access controls, and provider identity to the evidence. Cover
replay, projections, caches, cursors, exports, backups, and recovery. Native
evidence means observing the actual backing store, not requiring a physical
tenant split. Missing, stale, or failing evidence or unavailable storage must
deny before mutation. The
[A6 acceptance addendum](../../_bmad-output/implementation-artifacts/evidence/story-1-6/policy-snapshot-a6/logical-isolation-acceptance.md)
records the evidence requirements and preserves the protection, custody,
retention, legal hold, export/deletion, backup, restore, and crypto-erasure gates.
Keys, filters, admission markers, flags, and in-memory tests cannot establish
runtime acceptance by themselves.

The evaluator now fails closed: a missing, invalid or stale AI policy snapshot is
`Blocked` (`policy-snapshot-unavailable`) instead of routed to approval, and early
routes no longer echo the requested snapshot id. This outcome change is intentional
and signed off by the story owner; no code or contract consumed the old reason codes.
This fail-closed outcome supersedes Story 7.2 AC4's route-to-approval requirement
for unavailable, invalid or stale policy; the Story 7.2 artifact remains a historical record.

Any future domain write must use Hexalith.EventStore; queries, projections, read
models, and cursors must use the domain-service SDK seams. There is no history
migration or sibling change in this work. Atomic command admission and mutation /
audit commitment remain Stories 1.7 and 1.8. Completion also requires the native
persisted-end-state evidence described above, recorded under the Story Completion
policy in [`story-evidence-integrity.md`](../story-evidence-integrity.md).
