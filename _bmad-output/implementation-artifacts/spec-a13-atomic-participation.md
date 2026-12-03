---
title: 'Commit ChatBot Governed Mutations Atomically at the Owner'
type: 'feature'
created: '2026-12-03'
status: 'draft'
baseline_commit: 'efa20a53d5722dcb4fb964c50aa2e8701d040493'
route: 'dispatch'
review_loop_iteration: 0
context:
  - '_bmad-output/implementation-artifacts/spec-1-8-commit-a-governed-mutation-and-canonical-audit-atomically.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** ChatBot refuses durable governed commands because its supported EventStore path does not co-commit the governed mutation, lifetime terminal receipt, and canonical audit envelope.

**Approach:** Bind ChatBot admission and dispatch to an accepted EventStore owner transaction. Enable canonical execution only for supported operations on that binding.

## Boundaries & Constraints

**Always:** Bind trusted tenant, actor, origin, command, target, request identity, expected revision, decision, redaction, policy, approvals, and applicable source evidence. Have the owner assign and fence the canonical audit sequence and predecessor. Commit mutation, receipt, evidence references, and audit together before publication. Keep the .NET SDK at 11.0.100 and validate the Release package configuration with warnings as errors.

**Never:** Substitute a preflight marker, transitional checkpoint, separate WORM write, derived view, or synthetic fixture for the owner commit. Do not bypass EventStore or other owner contracts or weaken assertions. Do not change CiCd-owned files, initialize nested submodules, or claim A13 approval without exact-candidate evidence.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|
| Supported | Current authority and complete exact evidence | One fenced owner transaction commits all components | None |
| Missing support or evidence | Binding absent, stale, invalid, or mismatched | No authoritative writes or effects | Typed safe refusal |
| Concurrent or retried | Equivalent repeat, identity mismatch, or stale revision | Exact original receipt for authorized equivalent replay, otherwise one history | Typed conflict for divergence |
| Interrupted or restarted | Failure before save, lost acknowledgement, or publication lag | No partial commit. Reconcile only an exact owner outcome. Rebuild only committed state. | No blind second execution |

</frozen-after-approval>

## Open Questions

- Owner dependency scope — authorize a separate EventStore change first, with tracked package consumption only after owner acceptance, or supply an already accepted EventStore revision and package implementing this contract. The pinned source and released package expose no supported ordinary-command transaction with all required guarantees. Keep the current refusal in either case until the binding is proven.

## Code Map

- `src/Hexalith.ChatBot.Server/Gateway/{Admission/ChatBotAdmissionEvidenceValidator.cs,ChatBotCommandAdmissionPipeline.cs,ChatBotDomainServiceAdmissionStage.cs}` and `src/Hexalith.ChatBot.Server/Acceptance/Story132AcceptanceAdmissionEvidenceValidator.cs` enforce admission. The default evidence source is unavailable. The live v1 grant and note bodies omit expected revision, so any accepted append must use an actual owner fence. Fixture evidence cannot confer owner authority, and A6 remains independently enforced.
- `src/Hexalith.ChatBot.Server/Gateway/{CommandGateway.cs,Stages/AcceptedCommandDispatcher.cs,ChatBotCanonicalCommandRefusalHandler.cs}` separate legacy bookkeeping, async dispatch and WORM audit. A queued status is not a terminal owner receipt.
- `src/Hexalith.ChatBot.AppHost/Aspire/ChatBotAspireModule.cs` blocks direct ingress. The EventStore source pin is `1aa9ad045eca71649e63a7cacc0e21759cb9ce2c`. Its `AggregateActor.cs` saves events before publishing and recording ordinary terminal idempotency. `IDomainServiceAdmissionStage` yields acceptance or rejection events, not a transaction. The atomic trusted-effect receipt is scoped to authenticated delegated effects, not ordinary commands. Builds currently selects EventStore 5.8.0 for package mode.
- `tests/Hexalith.ChatBot.IntegrationTests/TrivialGovernedCommandAspireE2eTests.cs` holds the positive M2 and origin-parity methods. `tests/Hexalith.ChatBot.Release.Tests/GovernedStateReleaseGateTests.cs` runs both. They require real grant and note commits before asserting projections and parity. Preserve the audit API’s compatibility fields without treating its historical envelopes as proof.

## Tasks & Acceptance

**Execution:**

- [ ] EventStore `src/Hexalith.EventStore.Server/Actors/AggregateActor.cs` and owner ingress contracts — deliver or identify an owner-approved ordinary-command transaction that fences revision, exact receipt, and audit against the event append. Refuse invalid participation before authoritative writes.
- [ ] ChatBot gateway and AppHost files above — consume the approved package and require the exact owner binding. Preserve refusal for unavailable operations and prevent legacy dispatch from committing separately.
- [ ] Server, Conformance, and Integration test projects — cover failure injection, contention, restart, exact replay, no-write refusal on direct ingress, and origin parity. Retain all positive gate assertions.

**Acceptance Criteria:**

- Given qualified operation and topology, when the unchanged M2 and origin-parity gates run, then both pass with real durable state.
- Given an unqualified topology or inadmissible command, when any supported ingress receives it, then it cannot mutate canonical state.

## Implementation Notes

## Spec Change Log

## Review Triage Log

## Design Notes

The owner makes the durable decision once. Save the original outcome and audit with the append. Treat publication, status and projection as recoverable consequences, not evidence that the mutation committed. If acknowledgement is lost, inspect the owner receipt under current authority and compare the bound request before returning it. Prove a pre-save fault cannot leave a receipt or advance the stream, and a post-save fault cannot create a second append or audit link.

## Verification

- `run-with-temp bash .github/scripts/build-release-configuration.sh <project>` — affected Release package builds with zero warnings and errors.
- `run-with-temp dotnet <Release net11.0 test assembly>` — affected unit and conformance hosts pass individually. Run the direct-owner refusal probe and both release methods with Tier 3 required and no skips.
