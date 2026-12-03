---
title: 'Commit a Governed Mutation and Canonical Audit Atomically'
type: 'feature'
created: '2026-12-03'
status: 'in-progress'
baseline_commit: 'df4601ef6206350bdd9fbd6c8b035d1e40b580a0'
story_key: '1-8-commit-a-governed-mutation-and-canonical-audit-atomically'
route: 'dispatch'
review_loop_iteration: 0
context:
  - '_bmad-output/planning-artifacts/epics.md'
  - 'docs/story-evidence-integrity.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** The SDK admission hook and legacy audit writes cannot co-commit owner state. No accepted A13 transaction is recorded.

**Approach:** Refuse durable mutations without A13. Exercise the invariant in isolated conformance.

**Delivery decision:** Stage fail-closed enforcement and synthetic conformance now. Signed workflow review and AI completion/cancellation writes are included in the refusal, so older work can remain pending. A13 stays open. Production binding and its owner-path acceptance remain outstanding against Story 1.8 until the exact transaction, owner/Architecture approvals, Security validation, ACLs, fencing, and recovery evidence are available.

## Boundaries & Constraints

**Always:** Admit through one CommandGateway. Bind the envelope to trusted tenant, actor/type, immutable origin, command, resource, decision/reason, correlation, server UTC time, policy, approvals, source evidence, operation identity, transition, redaction, predecessor, sequence, lifetime idempotency, and outcome. Require explicit applicability for absent evidence. The owner assigns and fences sequence and predecessor. Keep A6, authority, approval, and redaction requirements intact.

**Never:** Substitute a marker, preparation, separate audit write, projection outbox, or fixture for owner execution. No public/AI fixture exposure, sibling changes, migrations, deployment, or unproven A13/pilot/tamper claims. Story 1.9 owns the attempt ledger. Story 1.12 owns live operation acceptance.

## I/O & Edge-Case Matrix

| State or input | Required outcome |
| --- | --- |
| Target absent, unaccepted, stale, or mismatched | Safe `canonical-execution-unavailable`, no authoritative write regardless of origin or marker |
| Complete admitted mutation in synthetic fixture | One fenced test transaction persists event, lifetime terminal outcome, applied policy/approval references, and canonical audit envelope |
| Missing envelope fact or dependency failure before commit | Typed `audit_unavailable` or more specific safe failure, with no committed component or downstream effect |
| Equivalent repeat, competing first-write/ETag, duplicate predecessor, fork or reorder | Exact stored outcome or typed conflict; one authoritative history |
| Interrupted commit, rebuild, or projection lag | Recovery and checkpoint rebuild read committed state only; publication/projections may remain pending and never repair an incomplete transaction |

</frozen-after-approval>

## Code Map

- `S=src/Hexalith.ChatBot.Server`, `T=tests/Hexalith.ChatBot.Server.Tests`, `C=tests/Hexalith.ChatBot.Conformance.Tests`, `A=tests/Hexalith.ChatBot.Architecture.Tests`.
- `S/Gateway/ChatBotCommandAdmissionPipeline.cs` sends a placeholder to `Admission/ChatBotAdmissionEvidenceValidator.cs`, which always refuses. `ChatBotDomainServiceAdmissionStage.cs` has marked exceptions. `CommandGateway.cs` and `Stages/AcceptedCommandDispatcher.cs` use separate legacy writes.
- `S/Audit/AuditEnvelope.cs`, `AuditEnvelopeFactory.cs`, and `WormAuditChainHasher.cs` are legacy audit, not canonical receipts.
- EventStore `IDomainServiceAdmissionStage` only accepts/rejects. `AggregateActor` persists events before terminal idempotency. See PRD A13 and Story 1.7 deferrals D8/D9.

## Tasks & Acceptance

**Execution**

- [x] `S/Gateway/ChatBotCommandAdmissionPipeline.cs`, `ChatBotDomainServiceAdmissionStage.cs`, `CommandGateway.cs` — include durable marked workflow review and AI terminal mutations in fail-closed admission. Preserve reads and effect-free historical replay. No production fixture switch.
- [x] `C/AtomicMutationConformanceTests.cs`, `C/Harness/SyntheticAtomicMutationFixture.cs` — validate each envelope fact and exercise one isolated test transaction. Check stream and store across component failures, races, checkpoint rebuild, and restart. Verify consumers only see committed records.
- [ ] `T/Gateway/CommandGatewayTests.AdmissionProfiles.cs`, `T/Gateway/ChatBotCommandAdmissionSequenceTests.cs`, `A/Fitness/AdmissionProfileFitnessTests.cs` — cover safe refusal at HTTP and signed/unsigned SDK boundaries, unchanged stores, and no fixture or alternate write path in shipped code.

**Acceptance Criteria**

- Given no accepted A13 candidate, when any durable mutation reaches commit, then every production ingress refuses with unchanged authoritative state.
- Given the isolated fixture, when the matrix runs, then complete commits and zero-write failures are proven by persisted end state and the fixture remains unreachable from production.

## Implementation Notes

- Pre-edit baseline: `run-with-temp python3 .github/scripts/with-source-mapping.py aspire start --non-interactive --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` exited 2. Memories `Directory.Build.props:116` reported the missing Commons project under the selected Platform root. `aspire describe --non-interactive --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` confirmed no running AppHost. No sibling or dependency changes were made.
- ChatBot now refuses signed workflow review, AI completion and cancellation, and Story 13.2 fixture mutations while A13 is open. The browser fixture can still supply earlier admission evidence but cannot authorize a durable write. Historical replay normalization no longer mutates the stored response object.
- **Acceptance blocker:** EventStore 5.8.0 (`b100b81c756c257dd3b58fe21a465890323d1680`) turns a rejected `IDomainServiceAdmissionStage` result into an `IRejectionEvent` on the owner stream. This prevents the requested domain effect but can advance the stream and persist a rejected terminal receipt. The packaged Dapr invoker recognizes pre-processing non-appending refusal only for Conversations. `AddEventStoreDomainServiceTerminalRefusal` can skip the domain-host processor for eligible requests, but its typed result is still an ordinary rejection to the EventStore actor. The local SDK transport guard covers requests sent by ChatBot, not requests submitted directly to EventStore. ChatBot still needs a supported refusal at that owner ingress before the stream or terminal outcome changes. The SDK end-state task and first acceptance criterion remain open. The fixture cannot prove either or close A13.
- **Matrix audit:** `CommandGatewayTests` exercises absent, stale, and mismatched evidence plus signed and unsigned SDK refusal, and `CommandGatewayAdmissionApiE2ETests.BrowserAcceptanceEvidenceCannotCommitAnUnguardedHttpMutation` verifies safe HTTP refusal without ChatBot-side writes. These tests do not establish owner-stream refusal. The 36 passing `AtomicMutationConformanceTests` cases cover complete co-commit, each envelope/component failure, concurrent first and successor writes, exact replay, forks/reordering, interruption, lost acknowledgement, and checkpoint rebuild from committed events. `AdmissionProfileFitnessTests` checks shipped validators and fixture isolation.
- **Release package-mode verification:** `run-with-temp bash .github/scripts/build-release-configuration.sh <project>` and individual xUnit v4 hosts. Server passed 4,122 (65 focused), Conformance passed 189 (36 atomic), and admission architecture passed 32. The full Architecture lane had 130 passes and one failure because the FrontComposer wrapper pins `Hexalith.Conversations.Client` 2.2.1 while Builds selects 2.3.0. No skips in these lanes. The Debug source-mapped solution build remains blocked by the same Memories source guard as startup. Logs are retained under `.artifacts/story-1-8-*`.
- **Live refusal:** `run-with-temp env HEXALITH_CHATBOT_TIER3=1 HEXALITH_CHATBOT_TIER3_REQUIRED=1 dotnet tests/Hexalith.ChatBot.IntegrationTests/bin/Release/net11.0/Hexalith.ChatBot.IntegrationTests.dll -method Hexalith.ChatBot.IntegrationTests.TrivialGovernedCommandAspireE2ETests.GovernedCommandsShouldFailClosedWithoutAtomicParticipationInRealDaprTopology` exited 1. Aspire/Dapr started, but Memories tenant provisioning ended in `FAILED` after `register-tenant` returned HTTP 503/500, before any refusal assertion. No live owner claim. The M2 success test is unchanged.
- **Resumed verification:** The fixture now binds each successor's predecessor to the SHA-256 digest of the complete prior committed envelope. It checks the persisted chain through concurrent successors and restart and refuses stale, operation-ID-only, and altered-envelope predecessors without another write. The Release package-mode Conformance build passed with no warnings or errors. The full Conformance host passed 189 cases (36 atomic), and focused gateway and architecture reruns passed 49 and 32 cases respectively, with no failures or skips. Logs are in `.artifacts/story-1-8-hash-link-*` and `.artifacts/story-1-8-resume-refusal-architecture.log`. No production code or dependency changed in this follow-up.
- **ChatBot SDK transport hardening:** The registered EventStore client refuses command submissions with a nonretryable `canonical-execution-unavailable` before sending to the owner, including marked workflow review and AI completion/cancellation. The old command-forwarding proof is gone. `EventStoreDaprRoutingPipelineTests.RegisteredSdkCommandClientRefusesWithoutSendingToOwner` checks signed/unsigned calls and route aliases. `LocalCommandRefusalShouldStayOutsideTheOwnerReadCircuit` uses the real Program registrations: repeated local refusals make no transport calls, a catalog read succeeds, and an open read circuit cannot mask a later local refusal. This proves local containment, not unchanged EventStore owner state for direct submissions.
- **SDK transport verification:** The Release package-mode wrapper and individual xUnit hosts passed Server 4,131 (20 focused routing), Conformance 189 (36 focused atomic), and admission Architecture 35. Full Architecture passed 133 with the same single FrontComposer/Conversations pin failure. No skips. The Debug source-mapped solution build reproduced the Memories missing-Commons error. Logs are retained under `.artifacts/story-1-8-sdk-circuit-filter-*` and `.artifacts/story-1-8-sdk-transport-debug-build.log`.

## Spec Change Log

## Review Triage Log

## Verification

- Build with the README source-mapping wrapper in Debug and run each affected xUnit host. Use Release package-mode lanes for completion.
- Keep synthetic, live refusal (`TrivialGovernedCommandAspireE2eTests`), and owner evidence separate. Preserve the M2 success gate.
