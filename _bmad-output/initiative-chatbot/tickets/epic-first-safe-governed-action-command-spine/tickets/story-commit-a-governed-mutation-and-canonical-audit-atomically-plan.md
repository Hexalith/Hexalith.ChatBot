---
ticket: 8
title: 'Commit a Governed Mutation and Canonical Audit Atomically'
type: 'feature'
created: '2026-12-03'
status: in-review
baseline_revision: "df4601ef6206350bdd9fbd6c8b035d1e40b580a0"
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
- [x] `T/Gateway/CommandGatewayTests.AdmissionProfiles.cs`, `T/Gateway/ChatBotCommandAdmissionSequenceTests.cs`, `A/Fitness/AdmissionProfileFitnessTests.cs` — cover safe refusal at HTTP and signed/unsigned SDK boundaries, unchanged stores, and no fixture or alternate write path in shipped code. The local AppHost and `TrivialGovernedCommandAspireE2ETests.DirectOwnerIngressShouldRefuseWithoutWritingInRealDaprTopology` cover direct owner ingress.

**Acceptance Criteria**

- Given no accepted A13 candidate, when any durable mutation reaches commit, then every production ingress refuses with unchanged authoritative state.
- Given the isolated fixture, when the matrix runs, then complete commits and zero-write failures are proven by persisted end state and the fixture remains unreachable from production.

## Implementation Notes

- Pre-edit baseline: `run-with-temp python3 .github/scripts/with-source-mapping.py aspire start --non-interactive --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` exited 2. Memories `Directory.Build.props:116` reported the missing Commons project under the selected Platform root. `aspire describe --non-interactive --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` confirmed no running AppHost. No sibling or dependency changes were made.
- ChatBot now refuses signed workflow review, AI completion and cancellation, and Story 13.2 fixture mutations while A13 is open. The browser fixture can still supply earlier admission evidence but cannot authorize a durable write. Historical replay normalization no longer mutates the stored response object.
- **Previous owner-ingress blocker (package path):** EventStore 5.8.0 (`b100b81c756c257dd3b58fe21a465890323d1680`) turns a rejected `IDomainServiceAdmissionStage` result into an `IRejectionEvent` on the owner stream. This prevents the requested domain effect but can advance the stream and persist a rejected terminal receipt. The packaged Dapr invoker recognizes pre-processing non-appending refusal only for Conversations. `AddEventStoreDomainServiceTerminalRefusal` can skip the domain-host processor for eligible requests, but its typed result is still an ordinary rejection to the EventStore actor. The local SDK transport guard covers requests sent by ChatBot, not requests submitted directly to EventStore. ChatBot still needs a supported refusal at that owner ingress before the stream or terminal outcome changes. The SDK end-state task and first acceptance criterion remain open. The fixture cannot prove either or close A13.
- **Matrix audit:** `CommandGatewayTests` exercises absent, stale, and mismatched evidence plus signed and unsigned SDK refusal, and `CommandGatewayAdmissionApiE2ETests.BrowserAcceptanceEvidenceCannotCommitAnUnguardedHttpMutation` verifies safe HTTP refusal without ChatBot-side writes. These tests do not establish owner-stream refusal. The 36 passing `AtomicMutationConformanceTests` cases cover complete co-commit, each envelope/component failure, concurrent first and successor writes, exact replay, forks/reordering, interruption, lost acknowledgement, and checkpoint rebuild from committed events. `AdmissionProfileFitnessTests` checks shipped validators and fixture isolation.
- **Release package-mode verification:** `run-with-temp bash .github/scripts/build-release-configuration.sh <project>` and individual xUnit v4 hosts. Server passed 4,122 (65 focused), Conformance passed 189 (36 atomic), and admission architecture passed 32. The full Architecture lane had 130 passes and one failure because the FrontComposer wrapper pins `Hexalith.Conversations.Client` 2.2.1 while Builds selects 2.3.0. No skips in these lanes. The Debug source-mapped solution build remains blocked by the same Memories source guard as startup. Logs are retained under `.artifacts/story-1-8-*`.
- **Live refusal:** `run-with-temp env HEXALITH_CHATBOT_TIER3=1 HEXALITH_CHATBOT_TIER3_REQUIRED=1 dotnet tests/Hexalith.ChatBot.IntegrationTests/bin/Release/net11.0/Hexalith.ChatBot.IntegrationTests.dll -method Hexalith.ChatBot.IntegrationTests.TrivialGovernedCommandAspireE2ETests.GovernedCommandsShouldFailClosedWithoutAtomicParticipationInRealDaprTopology` exited 1. Aspire/Dapr started, but Memories tenant provisioning ended in `FAILED` after `register-tenant` returned HTTP 503/500, before any refusal assertion. No live owner claim. The M2 success test is unchanged.
- **Resumed verification:** The fixture now binds each successor's predecessor to the SHA-256 digest of the complete prior committed envelope. It checks the persisted chain through concurrent successors and restart and refuses stale, operation-ID-only, and altered-envelope predecessors without another write. The Release package-mode Conformance build passed with no warnings or errors. The full Conformance host passed 189 cases (36 atomic), and focused gateway and architecture reruns passed 49 and 32 cases respectively, with no failures or skips. Logs are in `.artifacts/story-1-8-hash-link-*` and `.artifacts/story-1-8-resume-refusal-architecture.log`. No production code or dependency changed in this follow-up.
- **ChatBot SDK transport hardening:** The registered EventStore client refuses command submissions with a nonretryable `canonical-execution-unavailable` before sending to the owner, including marked workflow review and AI completion/cancellation. The old command-forwarding proof is gone. `EventStoreDaprRoutingPipelineTests.RegisteredSdkCommandClientRefusesWithoutSendingToOwner` checks signed/unsigned calls and route aliases. `LocalCommandRefusalShouldStayOutsideTheOwnerReadCircuit` uses the real Program registrations: repeated local refusals make no transport calls, a catalog read succeeds, and an open read circuit cannot mask a later local refusal. This proves local containment, not unchanged EventStore owner state for direct submissions.
- **SDK transport verification:** The Release package-mode wrapper and individual xUnit hosts passed Server 4,131 (20 focused routing), Conformance 189 (36 focused atomic), and admission Architecture 35. Full Architecture passed 133 with the same single FrontComposer/Conversations pin failure. No skips. The Debug source-mapped solution build reproduced the Memories missing-Commons error. Logs are retained under `.artifacts/story-1-8-sdk-circuit-filter-*` and `.artifacts/story-1-8-sdk-transport-debug-build.log`.

- **Owner ingress:** The already-pinned EventStore source revision `1aa9ad045eca71649e63a7cacc0e21759cb9ce2c` includes the owner command refusal behavior. ChatBot's local AppHost configures it for the `chatbot` domain before idempotency admission or actor dispatch. A separately managed topology must apply the same rule to every command-ingress replica on a supporting EventStore build. That deployment and positive A13 transaction acceptance were not performed.
- **Live owner refusal:** `run-with-temp env HEXALITH_CHATBOT_TIER3=1 HEXALITH_CHATBOT_TIER3_REQUIRED=1 dotnet tests/Hexalith.ChatBot.IntegrationTests/bin/Release/net11.0/Hexalith.ChatBot.IntegrationTests.dll -method Hexalith.ChatBot.IntegrationTests.TrivialGovernedCommandAspireE2ETests.DirectOwnerIngressShouldRefuseWithoutWritingInRealDaprTopology` passed (1, no skips). The test uses the real Dapr sidecar and committed route binding, outside ChatBot's local SDK guard. An unsigned bound request was forbidden. Both signed submissions with a protected key received nonretryable `canonical_execution_unavailable` without a status location. Redis keys and stored-value digests were unchanged. Log: `.artifacts/story-1-8-direct-owner-live-peer-binding.log`.
- **Verification against baseline `46dc630d4dc733c31071e1ecc835ee6e8bfbb44e` plus this change:** Release package-mode Server passed 4,131 (780 focused), Conformance passed 189 (36 atomic), admission architecture passed 36, and the topology model and reservation checks passed 14. Full Architecture passed 134 and failed its existing FrontComposer/Conversations pin check (2.2.1 vs 2.3.0). The source-mapped Debug solution build still stops in Memories at `Directory.Build.props:116` because Commons is missing under the selected Platform root. Logs: `.artifacts/story-1-8-owner-refusal-*`.
- **CI gap left unchanged:** The existing `Story132ProductionBrowserAspireE2ETests.AuthenticatedProductionClientShouldFailClosedWithoutPersistingAcrossRequiredChromeMatrix` is named for refusal but still asserts successful Message, Ask AI, and Stop mutations. Those expectations are incompatible with the frozen no-owner-write decision. No fixture bypass was reopened, and neither the browser nor the M2 success gate was changed.

- **Review adjustments:** Exact SDK submission aliases now refuse without intercepting the nonmutating validation POST. A genuinely signed AI terminal with a contradictory snapshot is refused as a contract error. The fixture proves actual writer contention, isolates identical lifetime keys across tenants, and refuses unreadable or altered committed evidence without changing it.

## Spec Change Log

## Review Triage Log

| Finding | Verdict | Route | Evidence |
| --- | --- | --- | --- |
| B1 | high | defer | The required Story 13.2 browser test asks for accepted ChatBot grants and mutations. The validator at the starting HEAD already refused them, and replacing that live success gate is separate from resuming the owner guard. |
| B2 | medium | defer | The starting production validator already refused before receipt lookup. The legacy path updates status and can append a mailbox audit. Story 1.9 owns an authorization-bound, read-only replay path. |
| B3 | medium | defer | The pre-existing AI relay retry loop retries the existing local nonretryable refusal. Older work stays blocked. The worker owner must define and test how to pause and resume that work without exhausting it as if the owner committed. |
| B4 | high | defer | An exception in the worker's active cancellation catch can escape, and the loop removes tasks only after a successful await. This is present at the starting HEAD. Track it separately with the AI worker owner. |
| B5 | low | patch | The SDK filter's prefix matches EventStore's nonmutating POST preflight. Use the exact submit aliases and configured paths. |
| B6 | medium | defer | The live test proves direct bound-workload refusal against fresh state. The API aliases go through the same EventStore MediatR behavior, but the live test does not qualify every caller type, populated state, or an external deployment. |
| B7 | low | reject | The new fitness check covers the domain of declared SDK commands. The existing source scan is not an exhaustive detector of arbitrary raw HTTP clients, and an arbitrary submit call is not an alternate writer behind the configured owner refusal. |
| B8 | low | reject | The test fixture can be made inconsistent by manually editing its only committed image. Whole-image dependency failures never publish such a partial snapshot. A tamper recovery feature is outside the fixture's claimed model. |
| B9 | low | reject | The test checkpoint folds committed event order and transitions. It does not claim to verify a manually corrupted stream or replace owner hash-chain validation. |
| B10 | medium | patch | Parallel task release does not establish that the second writer reached the first writer's fence while staged. Add an observed contention point. |
| B11 | medium | patch | The committed image read occurs outside the typed IOException handling. Reject an unreadable or malformed image without a write. |
| E1 | high | defer | The same existing browser lane fails in authority setup before the UI opens. Keep the existing browser and M2 positive gates intact while their accepted setup is unresolved. |
| E2 | medium | defer | The receipt copy preserves the test path's stored object, not a production replay capability. Existing production admission already refuses before the lookup. |
| E3 | low | patch | A nonmutating validation POST is matched by the command prefix. |
| E4 | low | reject | All current staging observers read from separate instances. None can invoke the same-thread reentrant writer described by this finding. The internal fixture is not a general transaction API. |
| E5 | medium | patch | Committed-state reads must be inside the typed dependency-failure handling. |
| V1 | high | defer | CI and release select a browser scenario with successful ChatBot grant seeding. Its pre-existing contradiction cannot be closed with a source-only test change or a fixture bypass. |
| V2 | medium | patch | The invalid terminal tests use a human principal. Add an actual marked AI coordinator relay with a contradictory terminal. |
| V3 | medium | patch | The retained policy is not independently varied while keeping the original digest. Add a persisted altered-policy case. |
| V4 | medium | patch | Serial scheduling can pass the existing two-writer test even if the mutex is absent. Prove the second writer contends before the first publishes. |
| V5 | medium | patch | Existing cases reuse identities only in one tenant. Commit and replay the same operation, key, and resource independently across two tenants. |
| R2-B1 | high | defer | Carried B1. The required Chrome lane needs successful grant seeding before refusal can be observed. |
| R2-B2 | medium | defer | Carried B2. Refusal precedes replay lookup, and legacy replay is not read-only. Story 1.9 owns the remedy. |
| R2-B3 | medium | defer | Carried B3. The AI relay retries already-refused attempts, and its owner needs a resumable blocked state. |
| R2-B4 | high | defer | Carried B4. A fault from the cancellation relay can survive in the worker's active-task table. |
| R2-B5 | medium | defer | The correction-store activity applies an effect before submitting its acknowledgement. This ordering and the absence of an authorized correction-producer path predate this story. |
| R2-B6 | medium | defer | Carried B6. The live test uses fresh owner state. Populated streams and retained outcomes belong to the existing owner qualification follow-up. |
| R2-B7 | low | reject | The scoped Redis scan does not inspect the shared projection outbox shards. The refusal behavior runs before the submit handler that enqueues activation, and this live run is not an outbox-wide comparison. |
| R2-B8 | medium | defer | Carried B6. Live coverage is for bound workload ingress only, and the owner qualification follow-up covers the other enrolled routes. |
| R2-B9 | medium | patch | The workload rows set the ordinary command path and used the ordinary submit method. Exercise the actual SDK workload methods with both default and relocated routes. |
| R2-B10 | medium | patch | The staging and replacement catch omitted write-side access denial. Return the typed failure and show that an unavailable staging path leaves the prior image unchanged. |
| R2-B11 | low | reject | The isolated fixture only folds committed events and rebuilds a checkpoint. Independent checkpoint persistence and projection retry are not claimed by this model. |
| R2-E1 | high | defer | Carried E1. Mutation-dependent grant setup prevents the required Chrome lane from reaching its assertions. |
| R2-E2 | medium | defer | Carried B3. Terminal relay exhaustion through the closed owner boundary remains with the AI execution owner. |
| R2-E3 | high | defer | Carried B4. The pre-existing worker drain behavior can retain a faulted cancellation task. |
| R2-E4 | medium | defer | Carried B2. Legacy receipt lookup is not effect-free and is separate from the local refusal. |
| R2-E5 | high | defer | Carried B6. A separate owner deployment must configure the rule on all ingresses. SDK admission alone can still produce a rejection event. |
| R2-E6 | medium | defer | Carried B6. The live run does not qualify human ingress or a populated stream. |
| R2-E7 | low | reject | Carried B8. Removing just one committed component requires manually editing the complete image. Component failure injection never publishes that draft. |
| R2-E8 | medium | patch | Write-side access denial can escape the typed dependency refusal, as in R2-B10. |
| R2-E9 | medium | patch | An early contender timeout could leave the first writer active during fixture disposal. Join both paths even when staging wait fails. |
| R2-V1 | medium | patch | No prior case combined a valid system marker with conflicting service identity. Pin denial and its audit fact in the workflow matrix. |
| R2-V2 | medium | patch | The prior cases did not vary a nonempty predecessor state independently of the correct revision and digest. Assert typed conflict and an unchanged image. |
| R2-V3 | medium | patch | The replay cases did not alter the actual stored terminal receipt under the retained digest. Add that altered-evidence case. |
| R2-V4 | high | defer | Carried V1. The required Chrome lane cannot supply refusal evidence while it requires accepted mutations in setup. |
| R3-B1 | high | defer | carried B1. The required Story 13.2 Chrome lane requires accepted ChatBot grant seeding before browser assertions. |
| R3-B2 | low | reject | EventStoreGatewayClient never posts to /api/v1/commands/replay or /v1.0/invoke/... (Dapr routing uses dapr-app-id), no shipped code calls the named HttpClient directly, and EventStore OwnerCommandRefusalBehavior still blocks replay and invoke submissions. |
| R3-B3 | low | reject | HttpClient always resolves relative URIs before DelegatingHandler.SendAsync, AddChatBotCommandGateway always sets EventStoreGatewayClientOptions.BaseAddress, and EventStoreGatewayClient never emits percent-encoded or duplicate-slash paths. |
| R3-B4 | low | patch | Local 503 refusal omitted reasonCode, category, clientAction, and HttpResponseMessage.RequestMessage compared to EventStore OwnerCommandRefusedExceptionHandler. Populate those fields and assert them in EventStoreDaprRoutingPipelineTests. |
| R3-B5 | low | reject | Both shipped admission validators refuse before reservation and AcceptedCommandDispatcher is unreachable in production while A13 is open; conservatively retaining ownership on unclassified 503s preserves EventStoreDefinitiveRefusal's invariant. |
| R3-B6 | false | reject | Real Program host test proves refusal stays outside the read circuit, no other registered filter inserts resilience at index 0, and ChatBotBoundOwnerStreamGateway is read-only and throws NotSupportedException on SubmitCommandAsync. |
| R3-B7 | low | reject | Unaudited contract-invalid rejection on IsAiExecutionCoordinator and skipping payload parsing on unconditionally refused RecordWorkflowReviewTransition are intentional; the two other system writers were already unrecognized before Story 1.8 and fail closed. |
| R3-B8 | false | reject | DevelopmentRouteCatalogBootstrap verifies Serving and RootDigest before writing to a unique .tmp file and atomically moving it to chatbot.committed.json, so ReadCommittedChatBotBindingAsync cannot observe a partial or non-serving file. |
| R3-B9 | false | reject | AssertDirectOwnerRefusalAsync waits for eventstore, tenant bootstrap, and chatbot.committed.json before invoking chatbot-dapr-cli, and eventstore is the Aspire test harness's fixed EventStoreResourceName; route breadth and Redis scan scope are carried from B6, R2-B7, and R2-B8. |
| R3-B10 | medium | patch | CommandGateway.SubmitAsync changed replay normalization to allocate a copy, but no test verified that a stored receipt with non-normalized fields remains unmodified. Add a regression test. |
| R3-B11 | low | reject | SubmitCommandAsync is scoped to Server because Client and UI call IHexalithChatBotClient.SubmitCommandAsync, non-Server projects do not reference EventStore.Client, and regex scans are not exhaustive raw-HTTP detectors behind owner refusal (as in B7). |
| R3-B12 | low | reject | SyntheticAtomicMutationFixture is an internal test harness whose single synthetic command defines exact admitted-record replay and an explicit initial genesis state; changing those semantics adds unnecessary test-harness branches. |
| R3-B13 | low | reject | Whole-image writes never publish partial or duplicate-audit committed.json states (as in B8), and every FileStream in the fixture and conformance tests is disposed before AtomicMutationConformanceTests.Dispose deletes the temp directory. |
| R3-E1 | low | reject | EventStoreGatewayClient and all shipped callers are async-only and never invoke synchronous HttpClient.Send; adding a sync-over-async Send override adds complexity for an unreachable call path. |
| R3-E2 | false | reject | HttpClient always resolves relative RequestUri values against BaseAddress before invoking DelegatingHandler.SendAsync, and an unresolved relative URI cannot be sent by the primary transport. |
| R3-E3 | low | reject | EventStoreGatewayClient never sends percent-encoded paths, /v1.0/invoke/... paths, or /api/v1/commands/replay requests, no shipped code invokes the named HttpClient directly, and EventStore OwnerCommandRefusalBehavior still blocks them. |
| R3-E4 | low | reject | AddChatBotCommandGateway always assigns EventStoreGatewayClientOptions.BaseAddress, and default command routes still match directly; adding fallback relative-path matching adds guards for an undemonstrated configuration. |
| R3-E5 | false | reject | SyntheticAtomicMutationFixture.Commit is an internal test helper taking a non-nullable SyntheticAtomicMutation, no caller passes null, and loudly failing on an impossible null is not a defect. |
| R3-E6 | low | reject | Duplicate (Tenant, Operation) entries in committed.json require manual file corruption outside the fixture's whole-image commit model (as in B8). |
| R3-E7 | low | reject | carried B8. Tampering Policies, Approvals, or Outcomes independently of Audits requires manual edits to committed.json; whole-image failures never publish a partial snapshot. |
| R3-E8 | low | reject | Reaching Sequence == long.MaxValue is impossible in the isolated JSON-file conformance fixture without manual tampering. |
| R3-E9 | low | reject | Orphaned keys in Policies or Approvals require manual edits to committed.json outside the fixture's whole-image commit model (as in B8). |
| R3-E10 | low | reject | LoadOwnerRefusalCredentialSettingsAsync is a private Aspire test helper already proven live; throwing loudly on a malformed Aspire environment map is desirable test behavior. |
| R3-E11 | high | defer | carried E1. Mutation-dependent grant setup prevents the required Story 13.2 Chrome lane from reaching its assertions. |
| R3-E12 | medium | defer | carried B2. Existing production admission refuses before replay lookup, and legacy replay side effects belong to Story 1.9. |
| R3-V1 | medium | patch | Pre-verified gap: ExecutorTerminalsShouldRefuseWithoutAtomicParticipation only exercised valid markers with complete SignedSystemExtensions or absent markers on workload=true, leaving IsAiExecutionCoordinator negative bindings unverified. Add negative workload binding cases asserting AuthenticationDenied and one audit failure. |
| R3-V2 | high | defer | carried V1. The required Story 13.2 Chrome lane requires accepted ChatBot grant seeding before browser refusal assertions. |

## Verification

- Build with the README source-mapping wrapper in Debug and run each affected xUnit host. Use Release package-mode lanes for completion.
- Keep synthetic, live refusal (`TrivialGovernedCommandAspireE2eTests`), and owner evidence separate. Preserve the M2 success gate.

- Final Release lanes on the reviewed tree: Server 4,137 passed, Conformance 195 passed (42 atomic), and Architecture 134 passed with one existing FrontComposer/Conversations pin failure. No skips. Build with `run-with-temp bash .github/scripts/build-release-configuration.sh <project>`, then run each project's Release xUnit host individually with `run-with-temp dotnet <test-assembly>`. Evidence: `.artifacts/story-1-8-final-{server,conformance,architecture}.log`.
- The matrix maps to `ProfileEvidenceCannotSupplyMissingOwnerAtomicity`, the marked terminal and workflow refusal tests, the HTTP and registered transport refusal tests, and the direct live owner-state probe for unavailable targets. The remaining matrix rows map to `CompleteMutationCoCommitsEveryComponentBeforePublication`, `IncompleteEnvelopeCannotCommit`, `ComponentFailureLeavesStoreAndStreamUnchanged`, `CompetingWritersReturnOneTerminalOrItsExactReplay`, `ReorderedAndDivergentMutationsCannotReplaceCommittedHistory`, and `RestartAndCheckpointRebuildConsumeOnlyCommittedState`. The shipped-validator and alternate-path fitness tests prove fixture isolation.
- Final Debug command `run-with-temp python3 .github/scripts/with-source-mapping.py dotnet build Hexalith.ChatBot.slnx --configuration Debug -m:1` exited 1 at the existing Memories missing-Commons check. Evidence: `.artifacts/story-1-8-final-debug.log`.

- Final broader live command `run-with-temp env HEXALITH_CHATBOT_TIER3=1 HEXALITH_CHATBOT_TIER3_REQUIRED=1 dotnet tests/Hexalith.ChatBot.IntegrationTests/bin/Release/net11.0/Hexalith.ChatBot.IntegrationTests.dll -method Hexalith.ChatBot.IntegrationTests.TrivialGovernedCommandAspireE2ETests.GovernedCommandsShouldFailClosedWithoutAtomicParticipationInRealDaprTopology` exited 1 (1 failed, no skips). Dapr placement health checks timed out and Aspire startup exceeded the 25-minute test budget before assertions. The independent direct owner run passed and remains separate evidence. Log: `.artifacts/story-1-8-owner-refusal-full-live.log`.

- **Resumed review on `111a109144674eb46d2be5331c9455dcc80fe56d` plus uncommitted test changes:** The new write-side staging test reproduced an unhandled `UnauthorizedAccessException`. The test-only fixture now returns typed `audit_unavailable`, retains the committed bytes, and succeeds on retry after the staging path is restored. The updated cases also join both racing writers, reject conflicting relay identities with a denial audit, pin prior-state and terminal-digest checks, and exercise the real workload SDK methods and relocated paths. No production code, dependencies, or CI gates changed.
- **Rerun:** `run-with-temp bash .github/scripts/build-release-configuration.sh <project>` succeeded for Server and Conformance. `run-with-temp dotnet <Release net11.0 test assembly>` passed Server 4,140 and Conformance 197 (44 atomic). The admission Architecture filter passed 36. No skips. The full Architecture rerun on the same product code passed 134 and exited 1 because FrontComposer still selects Conversations.Client 2.2.1 while Builds selects 2.3.0.
- **Source and live limits:** `run-with-temp python3 .github/scripts/with-source-mapping.py dotnet build Hexalith.ChatBot.slnx --configuration Debug -m:1` exited 1. `run-with-temp python3 .github/scripts/with-source-mapping.py aspire start --non-interactive --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` exited 2. Both hit Memories' missing Commons project under the selected Platform root, and the targeted Aspire inspection found no running AppHost. See `.artifacts/story-1-8-resumed-*.log`. The recorded live bound-workload proof still applies to unchanged product code. The broader live smoke and positive A13 owner transaction remain unverified, so the story stays in review.
- **Round 3 review on `644e4590` plus review patches (`R3-B4`, `R3-B10`, `R3-V1`):** Aligned local 503 Problem Details in `ChatBotCanonicalCommandRefusalHandler` with EventStore's `OwnerCommandRefusedExceptionHandler` (`reasonCode`, `category`, `clientAction`, `RequestMessage`), added negative workload binding coverage for `IsAiExecutionCoordinator` (`ExecutorTerminalsShouldDenyInvalidWorkloadBindings`, 6 cases), and added replay immutability coverage (`HistoricalReplayNormalizationShouldNotMutateStoredReceipt`). Release package-mode builds succeeded with 0 warnings/0 errors; individual Release xUnit hosts passed Server 4,147 (7 focused new cases + 27 routing pipeline cases), Conformance 197, and Admission Architecture 36, with no skips; full Architecture passed 134 and failed only the pre-existing FrontComposer `Hexalith.Conversations.Client` 2.2.1 vs 2.3.0 pin check. The broader live smoke and positive A13 owner transaction remain unverified.

## Migrated canonical acceptance criteria

**Traces:** R1 (FR55), R5 (FR61), R6 (FR68), R10 (FR81a)

**Acceptance Criteria:**

**Given** A13 does not identify one accepted owner-dispatched write target with supported ACL, concurrency, fencing, and recovery semantics
**When** any mutating command reaches the gateway commit stage
**Then** the operation fails closed and no authoritative record is written
**And** a local metadata preparation path, projection outbox, or test fixture cannot claim owner execution or close A13.

**Given** the exact A13 candidate has been accepted by its required owners and Security
**When** an admitted mutation commits
**Then** the owner-dispatched write atomically persists the domain event, lifetime-terminal idempotency outcome, policy and approval references, and canonical audit envelope
**And** any failure of one element causes all elements to remain uncommitted.

**Given** a canonical mutation envelope
**When** completeness validation executes
**Then** it contains the required tenant, actor, actor type, immutable origin, command, resource, decision, reason, correlation, server-UTC time, policy, approval, source evidence, identity, transition, redaction, predecessor, sequence, idempotency, and outcome facts
**And** completeness is 100 percent for committed mutations.

**Given** concurrent or repeated writes to the same aggregate stream
**When** provider ETag or first-write fencing is evaluated
**Then** exactly one valid predecessor and sequence commits and competing writes receive their stored or typed conflict outcomes
**And** duplicate predecessors, forks, and reorder attempts cannot create a second authoritative history.

**Given** the event, idempotency, policy-reference, approval-reference, or audit storage is unavailable before commit
**When** the mutation is attempted
**Then** the caller receives typed `AuditUnavailable` or the more specific safe failure and no authoritative state changes
**And** no branch permits an unaudited continuation or a later projection to repair the missing envelope.

**Given** a successful atomic commit
**When** publication and projection processing occur
**Then** they consume only the committed authoritative outcome and may visibly remain pending or retryable
**And** projection success is never part of, or a substitute for, the atomic mutation boundary.

**Given** the atomic-boundary conformance fixture
**When** success, injected partial failure, concurrency, duplicate predecessor, fork, reorder, checkpoint rebuild, and recovery cases run
**Then** assertions inspect the persisted state-store and event-stream end state rather than only an HTTP response or mock call
**And** the fixture command is explicitly non-production, cannot enter the public operation catalog or AI allowlist, and cannot support a pilot or tamper-evidence claim.

**Requirements:** FR55, FR61, FR68, FR81a, ARCH-4, ARCH-7, ARCH-13, ARCH-15, ARCH-17, ARCH-37, ARCH-39, NFR13, NFR15, NFR15a, NFR19, NFR49, NFR49a, NFR50, NFR65, NFR70.

## Migration provenance

- Original build record: [spec-1-8-commit-a-governed-mutation-and-canonical-audit-atomically.md](../../../../implementation-artifacts/spec-1-8-commit-a-governed-mutation-and-canonical-audit-atomically.md).
- Baseline is the recorded original build baseline, not the migration revision.
