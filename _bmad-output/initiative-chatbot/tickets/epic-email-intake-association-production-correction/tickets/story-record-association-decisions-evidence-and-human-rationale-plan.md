---
title: Record Association Decisions, Evidence, and Human Rationale
type: feature
ticket: 8
created: '2026-12-18'
status: built
baseline_revision: 82af742acf20ef37a7b37448451f6a9d3035a6d4
route: full
route_source: pinned
risk: high
review: thorough
review_source: pinned
lenses_ran: [blind-hunter, edge-case-hunter, verification-gap, intent-alignment]
review_loop_iteration: 0
context:
  - AGENTS.md
  - docs/adrs/audit-two-phase.md
  - docs/adrs/isolated-policy-snapshots.md
  - _bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/DESIGN.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/EXPERIENCE.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R5, R6, R8, R10, R11, R21, R22

A reviewer must be able to explain a decision without exposing restricted alternatives or attaching mail on stale evidence. Extend Story 2.7 through the single CommandGateway and the canonical event fold.

## Boundaries & Constraints

**Always** Keep A6 and A13 ingress, owner and atomic audit refusals. Demonstrate success with controlled synthetic commits. Preserve historical replay, immutable sources, current authority and confidential human actions.

**Never** Enable live writes, introduce a second store, redesign the review experience (2.9) or implement general recovery (2.13).

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|---|
| R5, R6 | Decision | NeedsReview, authorized confirm, reject or defer | Require stable slot, expected revision, current tenant and Project grants, immutable source, evidence, scorer and policy versions in atomic commit | Fail closed on missing audit or authority |
| R5, R11 | Confirm | One visible current candidate | Associated with selected ID and its consequence only | Never expose alternatives |
| R6, R10 | Reject or defer | Required reason, plus owner and revisit condition for defer | Rejected or Deferred with actor, time, note reference, next action and original email | No attachment |
| R6 | Resume | Assigned reviewer, Deferred, condition met, refreshed evidence, current revision | NeedsReview only | Require later decision on new revision |
| R6, R8 | Mark | Authorized worker, Received | NeedsReview with audit | Deny human requests and omit from UI, CLI and delegated MCP |
| R8, R10 | Skip | Worker or authorized reviewer, Received, proven duplicate or declared exclusion | Terminal Skipped with actor, reason, evidence and original source | Reprocessing requires linked successor |
| R11, R21 | Evidence | Committed decision | Preserve permitted signal class/value, confidence/band, reason, visibility rule, versions, snapshot, freshness, actor/time and correlation | Apply retention and redaction to each reference |
| R5, R21 | Invalid confirmation | Stale, expired, changed, unauthorized, missing or inconsistent evidence | Finite reason and refresh/review action | No decision, occupied slot or attachment |
| R22 | Note | Optional rationale | Append separate annotation linked to canonical envelope with author, time, retention, redaction and correlation | Cannot repair missing envelope or change facts |
| R8 | Competition | Repeated, stale or concurrent decisions | First commit wins and equivalent retry returns prior result | Typed conflict with reconstructable attempt and original |

</frozen-after-approval>

## Code Map

Under `src/Hexalith.ChatBot.Server/`, `Gateway/Admission/ChatBotCommandAdmissionCatalog.cs` maps confirm to AssociateEmailToProject and leaves resume, skip and annotation empty. Reuse `Gateway/Stages/AcceptedCommandDispatcher.cs` scoring checks, `Authorization/ChatBotRequestAuthorizer.cs` grant refresh and `Association/AssociationRoutingAudit.cs` provenance. `Operations/GovernedOperationState.cs` locks an entire association after one decision. `Projections/AssociationProjectionTranslator.cs` shares evidence across candidate IDs.

## Tasks & Acceptance

- [x] Extend `src/Hexalith.ChatBot.Contracts/Commands/` and `openapi/hexalith.chatbot.v1.yaml` with typed inputs. Align server admission, routing, authority, `Audit/ChatBotAuditPathMap.cs` and `Lifecycle/StateModel/CommandSubmissionLifecycleTransitionGuard.cs` including worker-only Mark and both skip triggers.
- [x] Bind refreshed decision evidence in the dispatcher and `Gateway/ChatBotCommandAdmissionPipeline.cs`. Align `Gateway/Idempotency/CoarseIdempotencyComposer.cs` and receipts with slot equivalence and separately audit conflicts.
- [x] Update `Operations/GovernedOperationAggregate.cs`, state, `Association/AssociationDecisionSourceSnapshot.cs` and events for the matrix. Fold immutable outcomes and linked annotations. Update translator and `Projections/AssociationProjectionHandler.cs` to rebuild accurate safe views.
- [x] Align `src/Hexalith.ChatBot.UI/Services/AssociationReviewService.cs`, `Components/Governed/ChatBotAssociationReviewActions.razor` and `Components/Pages/AssociationReview.razor` with allowed inputs and actions.
- [x] Exercise all rows in `tests/Hexalith.ChatBot.Server.Tests/` under `Operations/AssociationAggregateTests.cs`, `Gateway/CommandGatewayAdmissionApiE2ETests.cs`, lifecycle and projection tests. Extend `tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs` for human exposure.

When replayed, the stored events shall reconstruct the decision, audit linkage and exact Project membership. When live execution is unavailable, production ingress shall still refuse.

## Implementation Notes

The gateway refreshes immutable capture, deterministic signals, policy and current grants. The round slot is derived from association and revision. Proof and decision use the same event, with a separate linked annotation. UI exposes only state-appropriate human actions. The controlled API fixture and event fold verify positive paths while production writes remain refused.

The existing confirmation transport remains `AssociateEmailToProject`. A deferral requires a verified assignee and a future UTC revisit instant. A terminal skip reserves a deterministic successor ID in its event and audit. Stories 2.9 and 2.13 have handoff notes for discovery before the first event and later recovery execution. No new recovery transport or production owner path was enabled.

## Plan Change Log

## Review Triage Log

Round 1. 27 high, 14 medium, 1 low, 0 false, 0 maybe-false. B, E, V and I identify blind, edge, verification and intent review in reporting order.

|Finding|Verdict|Route|Evidence and resolution|
|---|---|---|---|
B1|high|patch|A request-local replay has no predecessor for standalone annotations. Use the existing persistent fallback.
B2|high|patch|RequiresQueueFact prevents empty annotation checkpoints. Exclude annotation events.
B3|high|patch|The correction guard uses the pre-note decision revision. Advance its concurrency cursor with the note.
B4|medium|defer|The existing routing query starts with an association event. Pre-decision intake discovery belongs to the excluded 2.9 review surface. Verify revision-zero Skip through the gateway.
B5|high|patch|The selected fingerprint test omits required evidence completeness. Enforce at both checks.
B6|high|patch|The aggregate accepts arbitrary ULIDs. Repeat the shared round check.
B7|medium|patch|Story 2.7 stored the policy digest without thresholds. Rebind the identical verified snapshot where possible and keep missing proof closed.
B8|high|patch|A safe owner token does not establish assignment authority. Require an owner-bound stage reference.
B9|high|patch|Actor mismatch preempts verified slot conflict. Preserve foreign receipt refusal and record a bounded conflict only for authorized competition.
B10|high|patch|Replay allows unrelated positive revisions and dispositions. Check the expected consequence and event count.
B11|medium|patch|Empty review sets skip directory availability at resume. Check current evidence even for empty results.
B12|high|patch|New skip and resume projection paths allow absent audit and mismatched kinds. Check type and audit.
B13|medium|patch|The mapper replaces authoritative follow-up actions with generic defaults. Prefer verified decision actions.
B14|medium|patch|The controlled store uses Single for a multi-event operation. Replay all emitted events and all decisions.
E1|high|patch|Separate annotation requests need the same predecessor fallback as sparse correction progress.
E2|high|patch|Annotations advance the queue coverage cursor without a queue transition.
E3|high|patch|The UI uses the latest stream position for correction, including notes.
E4|high|patch|Operation refresh replaces the original workflow proof. Check the profile again.
E5|high|patch|Revisit eligibility needs proof for the named reviewer and intake.
E6|medium|patch|An omitted kind deserializes as Associate. Reject omission at the wire boundary.
E7|high|patch|Matching hashes alone cannot validate a mismatched receipt disposition or revision.
E8|high|patch|The scorer can produce incomplete candidates. Honor the same selection guard as the UI.
E9|medium|patch|Corrections can carry target IDs and evidence without candidates. Preserve correction evidence without attaching suppressed alternatives.
E10|medium|defer|Received discovery predates the new command and requires the excluded 2.9 review surface. Keep initial command admission independent of projection authority.
E11|medium|patch|Extend the recording gateway to persist multiple event outcomes.
V1|medium|patch|The second recovery scenario retried a different operation. Restore equivalent submissions.
V2|medium|patch|Assert the receipt lookup key and exact original outcome on replay.
V3|high|patch|Exercise different reviewers and dispositions sharing one reservation in both store fixtures.
V4|high|patch|Exercise both skip triggers with valid, missing and changed owner proof.
V5|high|patch|Deny final atomic participation after the earlier gate accepts the command.
V6|high|patch|Test separate annotation delivery and redelivery against persisted state.
V7|high|patch|Read both Project stores and the selected scope after a two-candidate replay.
V8|medium|patch|The ingestion test now exits before SDK acceptance. Cover post-acceptance expiry with verified evidence.
V9|high|patch|The empty local replay store fails before the persisted handler sees an annotation.
V10|low|patch|Assert that the actual duplicate note stays out of audit.
I1|high|patch|Multi-candidate membership needs assertions beyond the association view.
I2|high|patch|Server and UI disagree about incomplete evidence.
I3|high|patch|Manufactured aggregate proofs do not cover the dispatcher. Extend synthetic HTTP coverage.
I4|high|patch|Independent UI slots alone cannot prove competition. Check authorized conflicts and preserve A13.
I5|medium|defer|The browser fixture simulates eligibility, while the actual due-owner query is separately tested. Received discovery and general reprocessing remain with 2.9 and 2.13.
I6|high|patch|Incremental annotations must preserve a previously committed disposition on replay.
I7|medium|patch|Preserve safe signal metadata and retention on each evidence reference and expose permitted decision evidence on non-attachment reads.

All 39 patch rows were addressed, including overlapping reports. The three deferred rows refer to two follow-ups recorded in the initiative and ticket tree. The 178 targeted review checks passed. The test transport now preserves the SDK workload policies. The projection preserves correction concurrency across annotations and advances queue coverage without repeating membership effects.

## Design Notes

Consolidate common decision checks. Bind the slot to the review round so resume permits a later decision while old retries remain distinguishable. Use the existing confirmation mapping for compatibility. Separate rationale from authoritative facts.

## Verification

Run `run-with-temp python3 .github/scripts/with-source-mapping.py dotnet build tests/Hexalith.ChatBot.Server.Tests/Hexalith.ChatBot.Server.Tests.csproj --configuration Debug -m:1` and affected Contracts, architecture, UI and integration equivalents in disposable workspaces. Run built assemblies with `-class '*Association*'` and focused gateway, authority, lifecycle, catalog and A13 refusal filters. Require zero failures and skips, including live Kestrel and Chromium with grid layout for UI. Check serialized outcomes, projection replay, attempt audit and `git diff --check`. Record blockers separately and leave in review.

## Completion

Maintainer approval was received on 2026-12-18 for Story 2.8 at `8caf6a4fb0bfceed988364942416e70e175f6564`. The build is approved. The story remains in review pending required CI and Release package-mode evidence on that revision. The focused results below include pre-commit verification and do not establish release qualification. Controlled gateway tests exercise the commit path. The native harness proves projection rebuild and isolation only.

| Matrix rows | Passing checks |
|---|---|
| Decision, confirm, invalid confirmation | Server `CommandGatewayAdmissionApiE2ETests.AssociationConfirmationRequiresCurrentOwnerEvidenceAndReplaysOnlyTheSelectedProject` covers second choice, membership, proof refresh, stale input, policy compatibility, final audit refusal and replay. |
| Reject, defer, resume | Server `CommandGatewayAdmissionApiE2ETests.AssociationReviewRequiresEligibleOwnerAndRefreshesAnEmptySetOnResume`, `AssociationAggregateTests.DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision` and `ServerBootstrapApiTests.AssociationRoutingStatusOnlyEnablesResumeForDueAssignedReviewer`. |
| Mark | Server `CommandGatewayAdmissionApiE2ETests.AssociationMarkDeniesHumanBeforeReservingReceivedItem` and the worker transition in the preceding API test. UI E2E `MailboxAssociationProjectionBrowserTests.HumanReviewShouldDeferThenResumeOnANewRevisionWithoutOfferingWorkerActions`. |
| Skip | Server `CommandGatewayAdmissionApiE2ETests.AssociationSkipRequiresIndependentProofForEitherTrigger` and `AssociationAggregateTests.OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip`. |
| Evidence | Server `AssociationAggregateTests.ConfirmationPreservesOnlyTheSelectedScoreBandAndSignal` and `AssociationProjectionTests.DecisionStatusKeepsBoundActionsAndOnlyAuthorizedEvidence`. |
| Note | Server `AssociationAggregateTests.AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence` and `AssociationProjectionTests.SeparateAnnotationAdvancesOnlyTheCursorAndEmptyCheckpointOnce`. |
| Competition | Server `CommandGatewayTests.AssociationDecisionCompetitionAcrossReviewersRetainsWinnerAndAuditsRejection` and `AssociationReceiptValidatesCommittedDispositionAndAuthorizesCompetition`. |

Stories 2.9 and 2.13 own pre-decision discovery and successor execution respectively. The A6 and A13 production gates remain closed.

Private workspaces used `run-with-temp`. Debug builds used source mapping and Release builds used `dotnet build <project> --configuration Release -p:UseHexalithProjectReferences=false -m:1 /nr:false`. Test assemblies ran individually with `dotnet <assembly> -reporter verbose` and the focused filters above. The final set passed 2,862 distinct cases, zero failed or skipped. Contracts 640, Client 154, Server 1,714 across overlapping filters, UI 300, Kestrel/Chromium 16, Architecture 36, Integration 2. The integration checks were `OwnerGatewayRefusesOnlyChatBotCommandsWhileAtomicExecutionIsUnavailable` and `CHATBOT_TEST_CONFIGURATION=Release bash tests/Hexalith.ChatBot.IntegrationTests/run-native-mailbox-association-projection.sh`. Local logs are under `.artifacts/story28-validation/final/`. `git diff --check` passed.

Additional checks outside the focused set found two pre-existing dependency blockers.

- `aspire run --non-interactive` and `python3 .github/scripts/with-source-mapping.py dotnet build tests/Hexalith.ChatBot.UI.Tests/Hexalith.ChatBot.UI.Tests.csproj --configuration Debug -m:1 /nr:false` failed at FrontComposer Directory.Build.targets line 95. Its catalog lacks qualification for EventStore 7.0.1. The Debug UI E2E, Architecture and Integration builds encountered the same guard. Release package-mode builds succeeded.
- `dotnet tests/Hexalith.ChatBot.Architecture.Tests/bin/Release/net11.0/Hexalith.ChatBot.Architecture.Tests.dll -reporter verbose -method '*IndependentlyBuiltReleaseOwnersShouldSelectAppHostEventStoreContracts'` reproduced the broader architecture failure on the unchanged baseline. Projects.Server independently selects EventStore 7.0.0 while AppHost selects 7.0.1. The broader architecture selection passed 44 of 45. No dependency pins or gates were changed.

## Code Review

### 2026-12-18 (Group 1 — Server: `src/Hexalith.ChatBot.Server/`, `82af742a..9679883b`)

> **Code review complete.** 10 `decision-needed`, 48 `patch`, 2 `defer`, 34 rejected.
> **Decisions resolved (2026-12-18):** 0 `decision-needed`, 57 `patch` (48 initial + 9 resolved), 3 `defer` (2 initial + `F29`), 34 rejected.

Remaining follow-up review groups: Group 2 — Contracts, Client, Tools, UI & Records (32 files, 1,907 diff lines); Group 3 — Tests (31 files, 2,296 diff lines).

- [ ] [Review][Patch] [F1][high] Unmarked SDK submissions can forge DecisionAudit/ReceivedSource/RestoredPolicy and bypass BindDecisionAsync [src/Hexalith.ChatBot.Server/Gateway/ChatBotDomainServiceAdmissionStage.cs:101-143] — Option 1 — reject unmarked association-decision commands at ChatBotDomainServiceAdmissionStage after auth/tenant binding (line 110) and forbid DecisionAudit/ReceivedSource/RestoredPolicy in ChatBotRequestAuthorizer:404.
- [ ] [Review][Patch] [F3][high] Confirming a conversation-linked project in a rule-vs-thread conflict is falsely rejected as stale [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1316-1355] — Option 1 — add optional bool? OwnerConversationAmbiguous = null to ProjectDirectoryAssociationResult, AssociationRoutingAudit, and AssociationDecisionSourceSnapshot; separate owner ambiguity from cross-candidate mismatch in ProjectsProjectDirectory:121 and check in BindDecisionAsync:1347.
- [ ] [Review][Patch] [F4][high] ResumeEmailAssociationReview falsely rejects zero-candidate items on ConversationAmbiguous mismatch [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1331-1356] — Option 1 — compare ConversationAmbiguous on Resume only when candidates.Length > 0 while preserving directory availability and zero-exclusion checks.
- [ ] [Review][Patch] [F5][high] Exact-snapshot directory matching blocks Resume, Reject, and Defer when any candidate changes, with no re-score path [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1316-1356] — Option 1 — relax RejectEmailProjectAssociation so candidate snapshot drift (renamed/archived candidate) does not block rejecting all candidates (keep authority/capture/audit checks and keep Associate strict; record full re-score follow-up for Story 2.13).
- [ ] [Review][Patch] [F6][high] Coarse-idempotency conflict discloses slot occupancy and logs cross-association/actor metadata without scope authorization [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:549-553] — Option 1 (slim) — add nullable ResourceProjectId and IsHumanUi to CoarseIdempotencyRecord and conflict metadata on CoarseIdempotencyDecision; reuse HasProjectAuthoritiesAsync on cross-actor same-slot conflicts and return canonical_execution_unavailable without DecisionConflictAsync when unauthorized or on cross-association/cross-actor identity-key collisions.
- [ ] [Review][Patch] [F19][medium] BindDecisionAsync collapses validation, authorization, and dependency failures into 409 AssociationStaleEvidence [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1264-1434] — Option 1 — reuse CommandGateway 400/403/503/409 handlers (!input.Valid/invalid note -> 400 CommandDispatchValidationException, !Permitted/missing IntakeId/!IsCurrent -> 403 AuthorizationDenied, missing deps/null policy/unavailable directory/unexpected exception -> 503 DependencyDegraded, evidence/revision drift -> 409 AssociationStaleEvidence; update wrong-slot test to 400).
- [ ] [Review][Patch] [F20][medium] AuditUnavailable dispatch refusals are classified as ChatBotAttemptKind.AuthorizationDenial [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1423-1424] — Option 2 — skip attempts.RecordAsync when reason is AuditUnavailable or DependencyDegraded in BindDecisionAsync (matching ChatBotCommandAdmissionPipeline:476-480 and RefuseFreshAsync:971).
- [x] [Review][Defer] [F29][medium] Auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation [src/Hexalith.ChatBot.Server/Operations/GovernedOperationState.cs:950] — Option 1 — deferred: keep Story 2.8 annotations scoped to DecisionAudit-bearing decision events; avoid conflating RoutingAudit with DecisionAudit or widening DecisionEnvelopeId projection semantics.
- [ ] [Review][Patch] [F46][low] AssociationDecisionInput.Permitted accepts 'system' and omits Supports(operation) on human/ui branch [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:55-58] — Option 1 (slim) — add Supports(operation) && to the human/ui branch of AssociationDecisionInput.Permitted; keep 'system' and leave ChatBotAttemptRecorder:45 untouched.
- [ ] [Review][Patch] [F57][low] GovernedOperationAggregate collapses all MatchesDecision rejections to 'stale_evidence' [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3303-3306] — Option 1 (slim) — 2-line check in GovernedOperationAggregate.Decide returning 'association_already_decided' on slot/envelope reuse (including prior annotations per F54) and 'stale_evidence' otherwise.
- [ ] [Review][Patch] [F2][high] AuditEnvelopeFactory.PostCommit drops BindDecisionAsync PolicySnapshotId, authority refs, and decision binding refs [src/Hexalith.ChatBot.Server/Audit/AuditEnvelopeFactory.cs:53-64]
- [ ] [Review][Patch] [F7][high] ReadDecisionStateAsync omits correction, propagation, and auto-associated events, blocking post-correction annotations [src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs:137-168]
- [ ] [Review][Patch] [F8][high] BindDecisionAsync skips Projects authority refresh on post-correction annotation when corrected project was not an original candidate [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1320]
- [ ] [Review][Patch] [F9][high] AssociationProjectionHandler overwrites DecisionEnvelopeId and DecisionEvidenceFingerprint with null on non-decision events [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:294-299]
- [ ] [Review][Patch] [F10][high] Out-of-order decision projection discards earlier DecisionEnvelopeId instead of merging into DecisionEnvelopeIds [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:205-214]
- [ ] [Review][Patch] [F11][medium] AssociationDecisionInput.Parse failures are misclassified outside the HTTP contract adapter [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:517,679,731-735]
- [ ] [Review][Patch] [F12][medium] ResolveCommittedReceiptAsync omits negative revision check before calling committedReceipts.ReadAsync [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:680-684]
- [ ] [Review][Patch] [F13][medium] CoarseIdempotencyComposer substitutes SourceVersion when nullable ExpectedRevision is omitted [src/Hexalith.ChatBot.Server/Gateway/Idempotency/CoarseIdempotencyComposer.cs:351-353]
- [ ] [Review][Patch] [F14][medium] ResolveCommittedReceiptAsync does not verify Concurrency.ExpectedRevision == decision.Revision [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:680-686]
- [ ] [Review][Patch] [F15][medium] DecisionReceiptScope does not reject decision.IntakeId == decision.AssociationId [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:744-753]
- [ ] [Review][Patch] [F16][medium] DecisionReceiptScope omits Corrected, Correcting, and CorrectionDelayed states for AddWorkflowResolutionAnnotation receipts [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:718-719,770-771]
- [ ] [Review][Patch] [F17][medium] ApplyAnnotationAsync allows null proof.CaptureDigest to match null prior.DecisionEvidenceFingerprint [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:42-83]
- [ ] [Review][Patch] [F18][medium] Inconsistent conflict metadata across Dapr/InMemory stores and untyped/empty-suffix audit tokens [src/Hexalith.ChatBot.Server/Gateway/Idempotency/DaprCoarseIdempotencyStore.cs:724]
- [ ] [Review][Patch] [F21][medium] Refusal and conflict attempt audit forwards stale or unverified AdmissionEvidence and AuthorizedDecisionSlotId [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1358-1376,1426-1428]
- [ ] [Review][Patch] [F22][medium] RefuseFreshAsync omits decisionSlot on stale-revision refusals for association decision commands [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:984-992]
- [ ] [Review][Patch] [F23][medium] AssociationProjectionTranslator throws NullReferenceException on null candidate/EvidenceRefs/ConfidenceInputs elements [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionTranslator.cs:92-97,299-317]
- [ ] [Review][Patch] [F24][medium] AssociationProjectionTranslator omits Permitted, CaptureDigest, Reason, and NextAction validation on decision events [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionTranslator.cs:62-100,169,172]
- [ ] [Review][Patch] [F25][medium] Double clock.UtcNow read between BindDecisionAsync and BuildExtensions and missing lower-bound check [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1407-1414,1457]
- [ ] [Review][Patch] [F26][medium] CommandSubmissionLifecycleTransitionGuard reads Actor.ActorType instead of RequestContext.ActorClass (and omits Permitted on Skip) [src/Hexalith.ChatBot.Server/Lifecycle/StateModel/CommandSubmissionLifecycleTransitionGuard.cs:17-34]
- [ ] [Review][Patch] [F27][medium] Revision == long.MaxValue - 1 with inline note overflows annotation SourceVersion [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:102]
- [ ] [Review][Patch] [F28][medium] AssociationDecisionAudit.Read omits canonical ULID check on MessageId/CorrelationId and TenantId safety check [src/Hexalith.ChatBot.Server/Association/AssociationDecisionAudit.cs:110-111]
- [ ] [Review][Patch] [F30][medium] [Test gap] Stale-revision association decisions and refusal attempt evidence are untested [src/Hexalith.ChatBot.Server/Gateway/Admission/ChatBotAdmissionEvidenceValidator.cs:110-117]
- [ ] [Review][Patch] [F31][medium] [Test gap] Non-UI human origins and machine callers on human-only association decisions are untested at authorization [src/Hexalith.ChatBot.Server/Authorization/ChatBotAuthorityCatalog.cs:24]
- [ ] [Review][Patch] [F32][medium] [Test gap] Dispatch-time authority revocation and candidate-bearing `Reject`/`Defer`/`Resume` refresh are untested [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1316-1356]
- [ ] [Review][Patch] [F33][medium] [Test gap] Aggregate lifecycle-state checks at current revision and cross-candidate fingerprint mismatches are untested [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3425-3444]
- [ ] [Review][Patch] [F34][medium] [Test gap] `MatchesCurrentSignals` rule/rejection paths and `ProjectsProjectDirectory` ambiguity semantics are not exercised [src/Hexalith.ChatBot.Server/Gateway/Stages/AssociationScoringOrchestrator.cs:417-428]
- [ ] [Review][Patch] [F35][medium] [Test gap] Server-side rejection of invalid disposition fields in `AssociationDecisionInput.Valid` is untested [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:99-116]
- [ ] [Review][Patch] [F36][medium] [Test gap] Same-`CommandId` conflict metadata is untested across `DaprCoarseIdempotencyStore` and `InMemoryCoarseIdempotencyStore` [src/Hexalith.ChatBot.Server/Gateway/Idempotency/DaprCoarseIdempotencyStore.cs:724]
- [ ] [Review][Patch] [F37][medium] [Test gap] Fail-closed `AuditUnavailable` when attempt recording fails is untested for decision conflicts and refusals [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:629-638]
- [ ] [Review][Patch] [F38][medium] [Test gap] Committed-receipt replay and conflict for `Deferred`/`NeedsReview`, forged slots, and non-annotatable counts are untested [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:680-684]
- [ ] [Review][Patch] [F39][medium] [Test gap] Invalid-annotation checkpoint guard, earlier-envelope annotations, out-of-order annotations, and `TranslateAsync` routing are untested [src/Hexalith.ChatBot.Server/Projections/ChatBotDomainProjectionHandler.cs:65-66]
- [ ] [Review][Patch] [F40][medium] [Test gap] `MailboxAssociationSourceReader` skips `Skipped`, `Resumed`, `Confirmed`, and `FailedClosed` coverage [src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs:210-211]
- [ ] [Review][Patch] [F41][medium] [Test gap] Participating audit envelope fields and `AuditEnvelopeFactory.PostCommit` adoption are untested for association decisions [src/Hexalith.ChatBot.Server/Authorization/ChatBotRequestAuthorizer.cs:68-72]
- [ ] [Review][Patch] [F42][medium] [Test gap] `ChatBotAuditPathMap` path assignment for moved and added decision commands is not pinned [src/Hexalith.ChatBot.Server/Audit/ChatBotAuditPathMap.cs:34-38]
- [ ] [Review][Patch] [F43][medium] [Test gap] Legacy decision candidate stripping, exclusion clearing, correction input filtering, and `AssociationDecisionNeedsReview` code are untested [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionTranslator.cs:121-122]
- [ ] [Review][Patch] [F44][medium] [Test gap] Annotating a prior annotation envelope is not distinguished from an absent envelope [src/Hexalith.ChatBot.Server/Operations/GovernedOperationState.cs:1003-1010]
- [ ] [Review][Patch] [F45][low] IsAssociationLinkedAsync omits MarkedNeedsReview and Skipped initial decision events [src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs:106-134]
- [ ] [Review][Patch] [F47][low] Removed ArgumentNullException.ThrowIfNull(command) on association decision Handle overloads [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3267-3292]
- [ ] [Review][Patch] [F48][low] AssociationDecisionEvidenceRefs omits decision-kind for Resume/Skip and envelopeId/noteReference for AddWorkflowResolutionAnnotation [src/Hexalith.ChatBot.Server/Audit/AuditEnvelopeFactory.cs:1204-1230]
- [ ] [Review][Patch] [F49][low] SkipEmailAssociation stage-reference digest omits TenantId unlike defer-owner digest [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1370-1371]
- [ ] [Review][Patch] [F50][low] AddWorkflowResolutionAnnotation.EnvelopeId accepts non-canonical ULID casing [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:114]
- [ ] [Review][Patch] [F51][low] Committed receipt outcome.CommandId allows non-canonical ULID casing [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:713]
- [ ] [Review][Patch] [F52][low] BuildPlanAsync does not wrap AssociationDecisionInput.Parse JsonException as CommandDispatchValidationException [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1166]
- [ ] [Review][Patch] [F53][low] Lifecycle guard matches Skip reason only as 'reason' or 'Reason' [src/Hexalith.ChatBot.Server/Lifecycle/StateModel/CommandSubmissionLifecycleTransitionGuard.cs:29]
- [ ] [Review][Patch] [F54][low] Decide allows reusing EnvelopeId of an earlier standalone MailboxAssociationAnnotated [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3304]
- [ ] [Review][Patch] [F55][low] ValidCandidate allows '@' in EvidenceFingerprint, which projection translator rejects when MatchedValueDisplayToken is null [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3455]
- [ ] [Review][Patch] [F56][low] ApplyAnnotationAsync overflows prior.SourceVersion + 1 at long.MaxValue [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:72]
- [ ] [Review][Patch] [F58][low] Machine callers of AssociationRoutingStatusQueryHandler omit DecisionEnvelopeId and DecisionEvidenceFingerprint [src/Hexalith.ChatBot.Server/Queries/AssociationRoutingStatusQueryHandler.cs:98-104]
- [x] [Review][Defer] [F59][low] ChatBotAttemptRecorder records DecisionSlotReference as 'unavailable' for non-human actors [src/Hexalith.ChatBot.Server/Audit/ChatBotAttemptRecorder.cs:75] — deferred: Pre-existing shared behavior at `ChatBotAttemptRecorder.cs:75` (untouched by this diff) affecting all non-human attempt records; AC10 cites human decisions. Changing it requires verifying repository-wide `ChatBotAttemptRecorder` privacy tests in a separate change.
- [x] [Review][Defer] [F60][maybe-false] Standalone AddWorkflowResolutionAnnotation accepts only NoteReference, not free-text rationale [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:93] — deferred: All members are `maybe-false`; if true, severity would be `medium` (unverified). Settled by maintainer confirmation on whether standalone `AddWorkflowResolutionAnnotation` should accept inline free-text rationale in addition to `NoteReference` (which also requires Contracts/OpenAPI changes in Group 2).

#### Rejected

- `R4` (`false`, `blind-hunter`) ResumeEmailAssociationReview fails when IProjectDirectory is null or UnavailableProjectDirectory [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1344-1356] — False finding: intentional fail-closed directory refresh on resume per plan Round 1 B11. (Disproved as a defect: checking directory availability even for empty resume sets is intentional fail-closed behavior from plan Round 1 B11 ('Check current evidence even for empty results'), and UnavailableProjectDirectory is the default A13 fail-closed registration. (Returning 409 instead of 503 is tracked separately under BH-13a.))
- `R16` (`false`, `blind-hunter`) Rejected/Deferred status masks Candidates to [] while EvidenceRefs, ReasonCodes, and DisabledActionReasonCodes still read view.Candidates [src/Hexalith.ChatBot.Server/Queries/ChatBotReadQueryResultMapper.cs:170-174,498-535,589-592] — False finding: intentional behavior per plan Round 1 I7 and pinned by AssociationProjectionTests:463; caller authority is verified across all candidates. (Disproved as unwanted: plan Round 1 I7 explicitly requires exposing permitted decision evidence on non-attachment reads; AssociationProjectionTests.cs:463 asserts status.EvidenceRefs.Single() on Reject/Defer; the sole caller (AssociationRoutingStatusQueryHandler.cs:79-83) enforces project authority for every project in scope.ProjectIds and ViewMatchesAuthorizedScope; and omitting candidate-required on Rejected/Deferred is harmless because AssociationReviewActionPolicy disables selection on lifecycle state.)
- `R45` (`false`, `edge-case-hunter`) Non-ULID CommandId or CorrelationId reaches EventStore dispatch in BindDecisionAsync [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1273-1282] — False finding: unreachable from HTTP entry point (enforced by CommandSubmissionContractAdapter and ResolveCorrelationContext). (Disproved for reachable production paths: CommandGateway.SubmitAsync has only one production caller (ChatBotCompatibilityEndpointExtensions.cs:114), which enforces canonical ULIDs via CommandSubmissionContractAdapter.cs:136 and ResolveCorrelationContext. Only direct C# calls bypassing the HTTP adapter can pass non-ULIDs.)
- `R54` (`false`, `edge-case-hunter`) source.Exclusions containing null element throws NRE in AllEvidenceRefs [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3406-3435] — False finding: unreachable via aggregate-emitted events (guarded at GovernedOperationAggregate.cs:3129). (Disproved for reachable states: GovernedOperationAggregate.cs:3129 rejects exclusion is null before emitting CandidatesGenerated or FailedClosed, and Mark/Skip emit []; only corrupt storage JSON or crafted unit-test state can put null in Exclusions.)
- `R56` (`false`, `edge-case-hunter`) Apply(MailboxAssociationAnnotated) with null DecisionAudit throws NRE [src/Hexalith.ChatBot.Server/Operations/GovernedOperationState.cs:1009] — False finding: unreachable on valid committed events (non-nullable parameter emitted solely by Decide). (Disproved for reachable states: MailboxAssociationAnnotated is only emitted by GovernedOperationAggregate.Decide with non-null DecisionAudit (non-nullable parameter); only corrupt JSON or crafted direct calls can pass null.)
- `R57` (`false`, `edge-case-hunter`) ApplyDisposition throws on duplicate or null DecisionAudit.EnvelopeId [src/Hexalith.ChatBot.Server/Operations/GovernedOperationState.cs:1021] — False finding: unreachable on valid committed events (guarded by Decide:3304 and Read:110). (Disproved for reachable states: Decide rejects duplicate EnvelopeId at line 3304 and AssociationDecisionAudit.Read guarantees non-null ULID EnvelopeId; only corrupt storage JSON or crafted direct calls can supply duplicate/null EnvelopeId.)
- `R58` (`false`, `edge-case-hunter`) ApplyAnnotationAsync throws NRE when passed null PublishedAssociationEvent [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:45] — False finding: unreachable internal null dereference; callers guarantee non-null. (Disproved for reachable states: ApplyAnnotationAsync is internal with a non-nullable parameter, and both callers (TranslateAsync:100 and ChatBotDomainProjectionHandler:290-291) pass non-null values.)
- `R60` (`false`, `edge-case-hunter`) TranslateAsync throws NRE when passed null PublishedAssociationEvent [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:98] — False finding: unreachable internal null dereference; all callers guarantee non-null. (Disproved for reachable states: TranslateAsync is internal with a non-nullable parameter; minimal API rejects null body for non-nullable PublishedAssociationEvent, fan-out pattern-matches non-null, and SDK handler checks 'is { }'.)
- `R64` (`false`, `edge-case-hunter`) ReadDecisionStateAsync throws on null/malformed JSON or null EventTypeName [src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs:148-157] — False finding: internal method whose sole caller catches all non-cancellation exceptions. (Disproved as an unhandled crash: ReadDecisionStateAsync is internal and its sole caller (AcceptedCommandDispatcher.cs:1293) runs inside try/catch converting exceptions to AssociationStaleEvidence.)
- `R66` (`false`, `edge-case-hunter`) ReadRoutingScopeAsync throws InvalidOperationException on non-string ProjectId [src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs:234] — False finding: internal method whose sole caller catches exceptions and returns SafeNotFound. (Disproved as an unhandled crash: ReadRoutingScopeAsync is internal and its sole caller (AssociationRoutingStatusQueryHandler.cs:45) catches all non-cancellation exceptions and returns SafeNotFound (consistent with lines 220-222/240/245/253).)
- `R67` (`false`, `edge-case-hunter`) Rejected/Deferred masks Candidates while retaining EvidenceRefs/ReasonCodes and omitting candidate-required [src/Hexalith.ChatBot.Server/Queries/ChatBotReadQueryResultMapper.cs:171] — False finding: intentional authorized evidence exposure per plan Round 1 I7 and pinned test. (Disproved as unwanted: intentional per plan Round 1 I7 and AssociationProjectionTests.cs:463; sole caller enforces project authority across all candidates; candidate-required is not used on Rejected/Deferred.)
- `R69` (`false`, `edge-case-hunter`) Deletion: replaced published.ProjectDisplayName with candidate lookup when CorrectedProjectId != null [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionTranslator.cs:121-122] — False finding: intentional stale-display-name clearing on correction events. (Disproved as a defect: intentional fix preventing stale prior ProjectDisplayName from leaking onto a corrected view; MailboxEmailAssociationCorrected does not have ProjectDisplayName (only CorrectedProjectDisplayName) and AssociationProjectionTests.cs:648 passes null.)
- `R90` (`false`, `verification-gap`) DecisionEnvelopeIds appends without deduplicating on same-SourceVersion redelivery when PropagationStatus != Complete [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:205-222,298-299] — False finding: AssociationProjectionTranslator never pairs non-null DecisionEnvelopeId with non-null PropagationStatus, so line 188 ignores redeliveries. (Disproved for reachable paths: AssociationProjectionTranslator:64 allows DecisionAudit (hence DecisionEnvelopeId) only on decision events, and PropagationFor returns PropagationStatus=null for all decision events, so line 188 already returns ProjectionOutcome.Ignored on same-SourceVersion redelivery.)
- `R93` (`false`, `intent-alignment`) Supplied patch omits tests and caller-facing surfaces [src/Hexalith.ChatBot.Server/] — False finding: intentional Step 1 review chunk boundary. (Disproved: this run is intentionally chunked to Group 1 (Server); Contracts/Client/UI/records are queued for Group 2 and tests for Group 3.)
- `R94` (`false`, `intent-alignment`) Shipped DI and transport seams remain fail-closed (A13, unavailable adapters, Concurrency!=null, HTTP 202 Proposed) [src/Hexalith.ChatBot.Server/Gateway/CommandGatewayServiceCollectionExtensions.cs] — Rejected: changing this would violate the plan's frozen intent section (keep A6/A13 refusals; never enable live writes). (Disproved / excluded by frozen plan: the plan mandates 'Always Keep A6 and A13 ingress, owner and atomic audit refusals... Never Enable live writes', and HTTP 202 Proposed is the repository-wide async gateway contract.)
- `R95` (`false`, `intent-alignment`) ConfirmEmailProjectAssociation uses AssociateEmailToProject wire command name [src/Hexalith.ChatBot.Server/Gateway/Admission/ChatBotCommandAdmissionCatalog.cs:95,173] — False finding: intentional documented wire-compatibility mapping. (Disproved as unwanted: intentional documented compatibility choice in plan Code Map, Implementation Notes, and Design Notes ('The existing confirmation transport remains AssociateEmailToProject').)
- `R96` (`false`, `intent-alignment`) AddWorkflowResolutionAnnotation does not cover participant, approval, retry, or quarantine envelopes [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:93] — Rejected: out of scope for Story 2.8's frozen plan intent. (Out of Story 2.8 scope: frozen plan bounds 2.8 to extending Story 2.7 association decisions; non-association workflow families belong to their own stories.)
- `R100` (`false`, `intent-alignment`) DecisionNote is null and NoteReference/annotations are omitted on projections and routing status [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionTranslator.cs:139] — False finding: intentional non-disclosure of rationale text on projections. (Disproved as unwanted: rationale text is intentionally excluded from projections (MailboxAssociationAnnotated XML doc: 'never copied to a projection'), and NoteReference is preserved on the canonical event and DecisionAudit.)
- `R101` (`false`, `intent-alignment`) AddWorkflowResolutionAnnotation shares the decision round slot/coarse key and consumes a stream revision [src/Hexalith.ChatBot.Server/Gateway/Idempotency/CoarseIdempotencyComposer.cs:350-352] — False finding: intentional concurrency and cursor-advancement design. (Disproved as unwanted: intentional concurrency design from plan Round 1 B3/E3 and Design Notes ('Advance its concurrency cursor with the note').)
- `R102` (`false`, `intent-alignment`) Deferral revisit condition is strictly a future UTC timestamp RevisitAt [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:109-110] — False finding: intentional scope choice in plan. (Disproved as unwanted: intentional choice documented in plan Implementation Notes ('a future UTC revisit instant').)
- `R103` (`false`, `intent-alignment`) defer-owner stage reference has no production provider [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1366-1369] — Rejected: changing this would violate the plan's frozen intent section (keep A13 refusals). (Disproved / excluded by frozen plan: part of the intentional A13 fail-closed posture.)
- `R104` (`low`, `intent-alignment`) ReviewOwnerId and RevisitAt are omitted from AssociationRoutingStatus [src/Hexalith.ChatBot.Server/Queries/AssociationRoutingStatusQueryHandler.cs:116-125] — Rejected low finding: rarely needed beyond CanResume, and exposing new fields requires a Contracts/OpenAPI/UI change rather than a direct correction. (Verified: reviewers cannot see when a deferred item becomes due via AssociationRoutingStatus, though CanResume covers eligibility and omitting ReviewOwnerId avoids disclosing assignee identity.)
- `R106` (`false`, `intent-alignment`) No ReprocessEmailAssociation command creates a successor workflow; SuccessorAssociationId omitted from status [src/Hexalith.ChatBot.Server/Gateway/Admission/ChatBotCommandAdmissionCatalog.cs:179] — Rejected: out of scope for Story 2.8's frozen plan intent (assigned to Story 2.13). (Disproved / excluded by frozen plan: 'Never... implement general recovery (2.13)'; plan Completion explicitly assigns successor execution to Story 2.13.)
- `R107` (`false`, `intent-alignment`) skip-* stage reference has no production provider [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1370-1371] — Rejected: changing this would violate the plan's frozen intent section (keep A13 refusals). (Disproved / excluded by frozen plan: part of the intentional A13 fail-closed posture.)
- `R108` (`false`, `intent-alignment`) ReadRoutingScopeAsync returns null for empty association stream (Received), blocking status read before first event [src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs:191-258] — Rejected: deferred to Story 2.9 per plan (frozen plan excludes Story 2.9 review experience). (Disproved / excluded by plan: pre-decision discovery before the first event was explicitly deferred to Story 2.9 (plan Round 1 B4/E10/I5 and Completion note).)
- `R109` (`false`, `intent-alignment`) Event-level evidence attributes live on enclosing candidate/event/audit rather than every evidence reference; fixed retention/redaction tokens [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3357-3367] — False finding: intentional normalized representation using M0 constants. (Disproved as unwanted: satisfies the plan matrix ('Apply retention and redaction to each reference') without duplicating immutable event-level metadata; metadata_only and collaboration_input are the sole M0 constants in DeterministicAssociationScorer.)
- `R112` (`false`, `intent-alignment`) MatchesCurrentSignals returns false for ExplicitProjectIdentifier [src/Hexalith.ChatBot.Server/Gateway/Stages/AssociationScoringOrchestrator.cs:417-428] — False finding: consistent with M0 ScoreCoreAsync. (Disproved as unwanted: matches AssociationScoringOrchestrator.cs:197, where ExplicitProjectIdentifier is intentionally unverified and rejected in M0.)
- `R113` (`false`, `intent-alignment`) Reject/Defer retain Candidates snapshot on event/view while mapper returns [] and ReadRoutingScopeAsync collects all candidate ProjectIds [src/Hexalith.ChatBot.Server/Queries/ChatBotReadQueryResultMapper.cs:171] — False finding: intentional retention for Resume and fail-closed query scoping. (Disproved as unwanted: intentional so Resume preserves source.Candidates and AssociationRoutingStatusQueryHandler remains fail-closed across every retained candidate scope.)
- `R114` (`false`, `intent-alignment`) ResolveCommittedReceiptAsync runs only on AdmitAsync, not AdmitSdkAsync [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:211-216] — False finding: intentional SDK contract. (Disproved as unwanted: intentional per line 214 comment ('SDK admission has no read-only outcome shape and must not consult the canonical receipt source').)
- `R115` (`false`, `intent-alignment`) ChatBotReceiptFingerprint retains ReceiptAuthorityEvidence EvidenceId and Version, so retries after authority rotation conflict [src/Hexalith.ChatBot.Server/Gateway/Receipts/ChatBotReceiptFingerprint.cs:43-57] — False finding: intentional pre-existing receipt fingerprint contract pinned by tests. (Disproved as unwanted: pre-existing repository-wide fingerprint contract explicitly pinned by ChatBotReceiptFingerprintTests.cs:32-33 (authority evidence version is part of the bound receipt tuple).)
- `R116` (`false`, `intent-alignment`) Unauthorized second reviewer or cross-actor collision receives canonical_execution_unavailable instead of typed conflict [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:699-706,780-795] — False finding: intentional disclosure protection per plan Round 1 B9. (Disproved as unwanted: intentional existence-neutral disclosure protection from plan Round 1 B9 ('Preserve foreign receipt refusal and record a bounded conflict only for authorized competition').)
- `R118` (`false`, `intent-alignment`) ChatBotCatalogDeclarations labels MarkEmailAssociationNeedsReview and SkipEmailAssociation as 'UI-only' [src/Hexalith.ChatBot.Server/Routing/ChatBotCatalogDeclarations.cs:45,112] — False finding: intentional contract pinned by ChatBotCatalogTests:41. (Disproved as unwanted: intentional workload-only marker (meaning not enrolled in McpCli) explicitly pinned by ChatBotCatalogTests.cs:41.)
- `R119` (`false`, `intent-alignment`) Five human commands restricted to human+ui; legacy Cli/Mcp adapters remain unchanged [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:56-58] — False finding: matches repository confidential-UI policy and frozen plan. (Disproved as unwanted: AGENTS.md and architecture-chatbot-2026-09-14.md:36 keep confidential human association decisions on UI and freeze legacy Cli/Mcp adapters; frozen plan mandates preserving confidential human actions.)
- `R123` (`false`, `intent-alignment`) No live EventStore/DAPR/Aspire end-to-end tests; tests use in-memory/synthetic doubles [tests/] — Rejected: changing this would violate the plan's frozen intent section (A6/A13 closed; synthetic commits). (Disproved / excluded by frozen plan: live writes remain disabled behind A6/A13 and the plan specifies controlled synthetic commits; concrete Reading 2 test gaps are tracked separately in VG-G1..VG-G15 (and tests/ are in Group 3).)
