# Story 1.6 A6 acceptance addendum — logical tenant isolation

**Owner decision, 2026-12-04.** Use a shared EventStore-backed store through Dapr.
EventStore enforces logical tenant isolation using trusted server tenant context.
ChatBot stays storage-provider agnostic and does not allocate a database, schema,
or EventStore actor deployment per tenant. This decision changes Story 1.6 AC5's
isolation mechanism. It does not accept A6, qualify an environment, enable writes,
or close the story.

This addendum governs future policy-snapshot isolation evidence alongside the
[policy ADR](../../../../../docs/adrs/isolated-policy-snapshots.md) and
[Story 1.6](../../../../planning-artifacts/epics.md#story-16-persist-the-first-isolated-policy-snapshot).
Keep the [2026-10-30 packet](README.md), source binding, earlier receipts, and
[refusal preflight](../native-refusal-preflight/README.md) unchanged as historical
artifacts. Their physical-partition wording is superseded for this story only.
Their source bindings establish no result for a later candidate.

## What the qualification must show

- **AC5 — Authorized access and tenant denial.** Use two test tenants on the
  same real backing store. Show that each can persist and resolve its own exact
  immutable snapshot. The EventStore boundary must derive scope from trusted
  tenant context for every supported write and read. Verify that cross-tenant
  attempts return no protected data and make no policy-state change. Include
  replay, projections, caches, cursors, and exports. Independently observe the
  committed end state for both tenants rather than relying on response codes,
  key prefixes, application filters, or in-memory fixtures.
- **AC6 — Denial before mutation.** Show that unavailability of the backing
  store or absent, stale, or failing isolation proof leaves policy persistence
  disabled. Correlate each refusal with its actual cause and independently
  verify the persisted policy end state. The bounded refusal preflight is not
  the positive AC5 qualification.
- **AC7 — Protection and recovery.** Keep the original data-class, encryption
  and key-custody, residency, retention/hold, export/deletion, backup, recovery,
  and erasure requirements. Backups may be shared only under the accepted
  protection profile. Verify that restored records remain tenant-scoped when
  exposed again and that alternate access, exports, and diagnostic artifacts
  do not disclose protected values. Tenant-facing callers do not receive
  backing-store access. Separately authorized operator access is governed by
  A6 and is not covered by the tenant-facing isolation claim.

AC1–AC4 and the other M0 data-class obligations are unchanged. Evidence must
bind the exact candidate and dependencies, deployed Dapr component and backing
provider/configuration, trusted tenant mapping and access controls, run identity,
and sanitized persisted-state observations. EventStore owns the logical boundary,
Platform owns the runtime configuration, and Security and an independent Test
Architect verify the evidence. Compliance/Data Protection and Architecture
still need to accept it through the existing exact-candidate A6 decision.
Until then, [A6 stays open](../../../../../release-metadata.json) and live
policy persistence stays disabled.
