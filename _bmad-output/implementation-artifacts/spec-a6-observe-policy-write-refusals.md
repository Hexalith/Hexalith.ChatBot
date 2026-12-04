---
title: 'Observe A6 policy-write refusals'
type: 'feature'
created: '2026-12-04'
status: 'done'
route: 'dispatch'
review_loop_iteration: 0
baseline_commit: '64549defa2306323cc502413f2425db4c4d298bd'
context:
  - 'docs/adrs/isolated-policy-snapshots.md'
  - '_bmad-output/implementation-artifacts/evidence/story-1-6/policy-snapshot-a6/logical-isolation-acceptance.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

The Story 1.6 AC6 preflight cannot distinguish the policy gate's safe HTTP 503
from an unrelated dependency failure. Add a private, correlated observation
of the exact HTTP policy gate to make a later independent native run possible.

## Boundaries & Constraints

- Observe only the actual policy-denial branch, after trusted tenant and actor
  resolution. Bind the command type and ID, trusted tenant and actor IDs,
  resolved correlation and task IDs, and digest of the exact accepted body
  bytes. Use a versioned fingerprint so diagnostics expose none of these
  fields directly. The independent observer recomputes it from the bound
  request and trusted fixture identities.
- Use a local process diagnostic channel in an explicitly enabled
  Development or Testing qualification profile. Never expose the signal via
  HTTP, normal application logging, production telemetry, or persistent state.
  Observation must not change authorization, denial, or write behavior.
- No production policy write/read path, evidence self-signing, deployment,
  provider or custody changes, or edits to historical receipts. Story 1.6
  stays in review, A6 stays open, and live writes stay disabled.

## I/O & Edge-Case Matrix

| Input | Observation |
| --- | --- |
| Two valid test-tenant requests that reach the gate | One distinct fingerprint per refusal, with safe 503 unchanged |
| Equivalent parsed data with different wire bytes | Different fingerprint, not a match for the original request |
| Earlier authentication, tenant, or dependency refusal | No policy-gate fingerprint |
| Disabled profile, production, or body beyond the capture budget | No capture. Existing request handling is unchanged |

</frozen-after-approval>

## Code Map

- `Gateway/CommandSubmissionContractAdapter.cs` consumes the request stream;
  `Gateway/ChatBotCompatibilityEndpointExtensions.cs` resolves correlation
  and constructs the immutable `ChatBotCommandSubmission`. These paths are
  relative to `src/Hexalith.ChatBot.Server/`.
- `Gateway/ChatBotCommandAdmissionPipeline.cs` checks
  `TenantPolicyPersistenceGate.Denies` before receipt lookup or mutation.
  Do not instrument generic `DenyAsync`, which also handles other causes.
- `tests/Hexalith.ChatBot.Server.Tests/Gateway/PolicyPersistenceAdmissionTests.cs`
  exercises the actual HTTP adapter and pipeline with synthetic owner authority.
- `tests/Hexalith.ChatBot.IntegrationTests/PolicyIsolation/PolicyRefusalNativeObservationVerifier.cs`
  already requires two independently witnessed causes with exact request
  bindings. Do not remove the historical preflight guard in this slice.

## Tasks & Acceptance

**Execution**

- [x] `src/Hexalith.ChatBot.Server/Observability/PolicyRefusalQualificationObservation.cs`
  and `src/Hexalith.ChatBot.Server/Program.cs` — add a dedicated local .NET
  diagnostic event and opt-in constrained to Development or Testing. Emit only
  the versioned fingerprint and fixed cause metadata.
- [x] `src/Hexalith.ChatBot.Server/Gateway/{CommandSubmissionContractAdapter,ChatBotCompatibilityEndpointExtensions,ChatBotCommandSubmission,ChatBotCommandAdmissionPipeline}.cs`
  — carry the optional bounded, exact-byte body digest through ingress and emit
  the matching fingerprint only at the actual gate. Do not buffer unbounded,
  unknown-length, or ineligible requests for observation.
- [x] `tests/Hexalith.ChatBot.Server.Tests/Gateway/PolicyPersistenceAdmissionTests.cs`
  — capture the local event, exercise the matrix, and assert safe refusal
  and no reservation or dispatch.
- [x] `docs/adrs/isolated-policy-snapshots.md` — describe how a separate
  observer selects and matches the signal, what it omits, and what remains
  blocked. Document the versioned fingerprint encoding and a synthetic vector.

**Acceptance Criteria**

- Given two trusted, authorized tenants in the local profile, when each valid
  HTTP policy request reaches the gate, then its private event matches only
  its exact request and the command causes no policy mutation.
- Given an ineligible capture or a refusal before the gate, when the request
  is handled, then its original outcome is preserved and no event is emitted.
- Given focused tests without independent native observations, when evidence
  is reported, then it is only diagnostic readiness, not AC5, AC6, AC7, or
  A6 acceptance. Native observation, current owner authority and protection
  approval remain separate prerequisites.

## Implementation Notes

- The gated EventPipe source emits only a versioned fingerprint and fixed cause.
  An eligible body is hashed as the existing parser consumes it, without a
  second buffer. The original parser overload stays available to non-observation
  callers. A fallback dependency response is not an observation.
- All four matrix rows ran and passed in `Gateway/Qualification/PolicyPersistenceAdmissionTests.cs`.
  Two tenant receipts and equivalent bodies with different bytes were matched
  independently. Earlier denials and ineligible requests preserved outcomes
  with no event, reservation, receipt lookup, or dispatch.
- Mapped Debug builds of Server.Tests and Conformance.Tests passed with zero
  warnings and errors. The direct xUnit lanes passed 52 qualification, gate
  and adapter cases, 160 original policy regression cases, and 18 contract
  drift cases, with zero skips. Logs are retained under `.artifacts/a6-review-*.log`.
- `git diff --check` passed. The closed policy gate, sprint and release metadata,
  historical receipts, native preflight, and public wire contract are unchanged.
  The local Aspire baseline started and was stopped, but ChatBot did not reach
  readiness in the bounded check. No independent native observation was attempted.
- After review, the same mapped Debug builds passed with zero warnings and
  errors. The final direct xUnit lanes passed 57 qualification, gate, adapter,
  and cold-start cases, 160 original policy regression cases, and 18 wire-contract
  cases, with zero skips. Logs are retained under `.artifacts/a6-final-*.log`.
  The two tenants now share one test host and listener. External EventPipe
  attachment remains a separate verification step in the deferred-work ledger.

## Spec Change Log

## Review Triage Log

| Finding | Verdict and route | Evidence |
| --- | --- | --- |
| Blind 1 — native verifier timing | medium, patch | The existing verifier starts its after-state capture after submissions, but the event occurs before the response. Document the two clocks and successor evidence handoff without changing historical code or artifacts. |
| Blind 2 — digest errors can affect denial | medium, patch | The adapter creates and updates the hash in the parser path. A cryptographic exception is not a JSON error and can escape before authorization. Disable only the diagnostic on crypto failures. |
| Blind 3 — provider-only enablement check | low, patch | Parameterless enablement does not test the level of event 1. Check Informational enablement at capture and emission. |
| Blind 4 — no external trace smoke test | medium, defer | The tests use managed EventListener, which can run with runtime diagnostic IPC disabled. Cover separate-process collection in the disposable launcher follow-up. |
| Blind 5 — tenant cases use separate hosts | low, patch | Each invocation constructs a fresh server host. Use one host and one listener with two fixture principals to check attribution in the actual collection shape. |
| Blind 6 — observer ID normalization | medium, patch | The command and correlation/task contracts normalize accepted ULIDs. Distinguish their resolved uppercase values from the original body bytes and pin lowercase wire input in a test. |
| Blind 7 — framing endpoints | low, patch | The maximum allowed body is documented as inclusive, and the digest is also dropped for a short parsed stream against a longer claimed length. Pin both cases in the synthetic tests. |
| Blind 8 — SDK exclusion unverified with opt-in | low, reject | SDK admission has no HTTP capture and the pipeline also checks the HTTP admission path. No reachable SDK record can carry a digest under current construction, and setting up a separate full SDK fixture is beyond the requested HTTP matrix. |
| Blind 9 — standalone digest retention | medium, patch | The adapter supplies a digest for every eligible parsed command, and the generated public positional property is included in record ToString. Keep only applicable digests in a non-public, init-only member. |
| Edge 1 — digest initialization exception | medium, patch | Initialization happens before `JsonDocument.ParseAsync`, with no diagnostic exception handling. Group with Blind 2. |
| Edge 2 — Warning-only observer | low, patch | A Warning-only EventSource subscription can enable the provider without receiving Informational event 1. Group with Blind 3. |
| Edge 3 — ambient test opt-in | low, patch | The default-off row does not override ambient configuration. Explicitly shadow it with a missing or empty effective test value. |
| Edge 4 — early refusal precedence if crypto fails | medium, patch | Hash initialization runs before tenant resolution so a crypto failure can prevent the normal denial. Group with Blind 2. |
| Verification 1 — exact budget boundary | low, patch | The positive requests are short and the only size edge is 65,537. Group with Blind 7. |
| Verification 2 — external EventPipe delivery | medium, defer | An isolated probe showed managed delivery survives when `DOTNET_EnableDiagnostics=0` removes the IPC socket. Group with Blind 4. |
| Verification 3 — cold-start reflection ambiguity | medium, patch | The existing cold-load concurrency fixture uses name-only reflection over public static ReadAsync. Give the qualification read a distinct name and run the unchanged fixture. |

## Verification

- Build the Server.Tests project in Debug using the repository source-mapping
  wrapper and `run-with-temp`. Run the resulting xUnit v3 assembly with
  `-class '*PolicyPersistenceAdmissionTests' -class '*TenantPolicyPersistenceGateTests'`
  under `timeout` with stdin closed. No unrelated skipped cases count as passes.
- Run `git diff --check` and confirm that the policy gate, sprint and release
  metadata, historical receipts, and public wire contract did not change.
