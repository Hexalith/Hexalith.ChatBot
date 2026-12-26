# Code Review Checklist (Hexalith.ChatBot)

Focused judgment checks grounded in recurring Epic 2 review escapes. Mechanical rules live in
`tests/Hexalith.ChatBot.Architecture.Tests/` and `tests/Hexalith.ChatBot.UI.Tests/`.

## 1. Authority, Freshness & TOCTOU
- Verify owner/policy freshness **at commit time after final candidate/owner verification**, not before.
- Enforce credential/grant TTL ceilings at stream fold and runtime consumption, not only at issuance.
- Check primary authorization (`CanReadProject` / tenant scope) **before** inspecting correction or routing state so denied callers never learn whether a correction is active.
- Verify human-only transitions check the trusted `eventstore:surface == "ui"` claim, never caller-supplied strings.

## 2. Fail-Closed Contracts & JSON Smuggling
- Omitted or `null` security/concurrency fields (`ExpectedRevision`, `ApproverRef`, `ProjectId`, `GrantedPermissions`) must fail closed — never default to `0` or bypass SoD/dual-Project checks.
- Reject duplicate case-variant JSON keys at every nesting level; read request properties case-insensitively where NSwag emits PascalCase (`ProjectId`) and callers send camelCase (`projectId`).
- Never let an unrequested or malformed candidate alter routing disposition before authorized-claim filtering.

## 3. Metadata-Only Redaction & Read-Model Parity
- Strip free-text notes (`DecisionNote`, `CorrectionRationale`) to `null` before persisting to metadata-only read models; persist only their `*RedactionState`.
- Never pass `@`-bearing addresses/UPNs or unvalidated caller tokens through `AuditMetadata.IsSafeToken` or response mappers.
- Never let a `correctionStale` marker override `unauthorized` or `redacted` visibility in AI context assemblers or suppressed views.

## 4. Store, Projection & Workflow Parity
- Every idempotency and coarse-key change must preserve exact parity across `InMemoryCoarseIdempotencyStore` and `DaprCoarseIdempotencyStore`, including legacy receipt continuity.
- Multi-Project projection handlers must repair partial writes on redelivery without losing `DecisionEnvelopeId` or stranding prior-Project `Correcting` blocks.
- Remember `ReadModelWritePolicy.UpdateAsync` writes even when the transform returns the existing value; use an explicit no-write ETag branch to avoid spurious invalidations.
- Never nest Dapr `WorkflowRetryPolicy` against Retry Profile v1, and do not consume rate/retry budgets on 4xx refusals, replayed receipts, or contended leases.

## 5. OpenAPI, Generated Client & UI State
- Append new OpenAPI enum values at the end (never insert mid-enum and renumber compiled constants); keep `additionalProperties: false`, `required`, and nullable schemas aligned with serialized payloads and the generated client SHA-256.
- In Fluxor/Blazor review surfaces: clear private evidence, drafts, `CurrentRound`, and `LastAcceptedOperation` on 401/403 and `DisposeAsync`; scope single-flight guards per route/load (never circuit-wide); keep timed-out rounds locked in reconciliation state until Refresh confirms authoritative state.

## 6. Review & Test Integrity
- Flag any test that uses inline HTML `SetContentAsync` stubs, swallows `PlaywrightException`, branches assertions on SUT output or unguarded `[Theory]` `if`s, or passes `null` dependencies to make a path vacuously green.
- Confirm any closed deferral from `_bmad-output/initiative-chatbot/deferred-work.md` is marked resolved in the same change.
- Confirm new DI registrations are actually invoked in the production pipeline, not only in isolated unit tests.
