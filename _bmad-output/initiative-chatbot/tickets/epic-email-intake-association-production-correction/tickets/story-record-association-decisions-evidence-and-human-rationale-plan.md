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
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 3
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

Review iteration 1 resumes from the committed implementation. The server review started with 57 open patch rows below, including the agreed dispositions. The initial tasks did not specify the handling of legacy aggregate scores, trusted confidential origin, valid reason length or reviewer recovery. KEEP the selected evidence, compatibility mapping, immutable decision audit, first-commit-wins behavior, A6/A13 refusals and all existing work. No uncommitted product edits preceded this iteration.

### Implementation and verification

- [x] Resolve all open Group 1 Patch rows in Code Review below, including their tests. Preserve the three explicit deferrals. Mark individual rows as verified only with evidence. For F5 track full rescoring under 2.13.
- [x] In Server Projections/AssociationProjectionTranslator.cs omit historical review-set reasons, score and band from selected-only confirmations lacking selected proof. Preserve selected signals. Test in AssociationProjectionTests.cs. In Authorization/ChatBotRequestAuthorizer.cs require authenticated UI provenance for human decisions (Keycloak eventstore:surface claim) in addition to the declared origin and existing grants. Cover absent and conflicting proof plus legitimate UI and worker requests.
- [x] In Contracts/openapi/hexalith.chatbot.v1.yaml align routingReason with the 200-character accepted reason. Check generated client consistency and test the boundary.
- [x] In UI Components/Pages/AssociationReview.razor and State/AssociationReview keep stale confirmation blocked through refresh, retain valid fields on invalid submit, and identify invalid fields with localized feedback and focus. On typed decision conflict reload the existing authorized status for the winner. Do not expose foreign receipts, infer a winner from a pending reservation or trust an unchanged revision. Cover UI behavior with unit and live browser tests.

Use run-with-temp for disposable jobs. Create copies, package feeds and outputs beneath its TMPDIR, preserve useful logs outside it and wait for children before exit. Preserve the current checkout and submodule revisions. Keep the plan in review after validation.

### Review iteration 2

Quick review found six cases the original tasks left uncovered. KEEP the committed implementation at a0432f791b319e197bcd56fde3e5879ecd0cef65, all earlier dispositions, authorization checks, legacy replay, confidentiality, localized UI and production refusals. No uncommitted product edits preceded this iteration.

- [x] Q12–Q13. In Server Projections/AssociationProjectionHandler.cs and ChatBotDomainProjectionHandler.cs validate earlier decision links across mixed batches. Keep the durable decision authoritative. Repair a partially written Project on matching confirmation redelivery after a note without repeating effects on annotation or changing a later correction. Verify persisted membership, cursor and empty queue checkpoint in Server.Tests/Projections/AssociationProjectionTests.cs.
- [x] Q14. In Server Operations/GovernedOperationAggregate.cs and Projections/AssociationProjectionTranslator.cs distinguish unverified historical rejection evidence from freshly verified signals. Preserve original values and allow dismissal after drift. Verify event and authorized read in Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.cs and Projections/AssociationProjectionTests.cs.
- [x] Q15–Q16. In UI State/AssociationReview/AssociationReviewReducers.cs and AssociationReviewState.cs allow only rejection after authorized same-round refresh for stale defer as for stale confirm. After acceptance preserve the operation but hide the consumed review through failed or lagging reads until a newer authorized revision. Check manual refresh and navigation in UI.Tests/AssociationReviewStateTests.cs.
- [x] Q17. Align UI Services/AssociationReviewService.cs and server note validation. In UI Components/Pages/AssociationReview.razor and the review state and localization files retain valid inputs and focus the invalid note with localized feedback. Verify in UI.Tests and UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs.

### Review iteration 3

The follow-up Quick review found annotation ordering and navigation cases omitted from the earlier tasks. KEEP all earlier fixes and tests, particularly the mixed-batch durable link check, exact confirmation retry identity, selected evidence, note validation and localization, conflict neutrality and stale rejection-only recovery. Re-derive the affected projection retry and review navigation logic. Preserve all pre-existing committed work, production refusals and unrelated edits.

- [x] Q18. In Server Operations/GovernedOperationState.cs and GovernedOperationAggregate.cs keep the last correction generation stable across later notes. Continue to require the current cursor for a new human correction. Prove a matching propagation start after a note and refusal of wrong generations in Server.Tests/Operations/AssociationAggregateTests.cs or correction tests.
- [x] Q19–Q20. In Server Projections/AssociationProjectionHandler.cs request redelivery for valid pending annotation targets when an earlier decision is missing, while ignoring malformed links and keeping queue coverage closed until verified. Restore the matching confirmation repair after notes (Q13) and cover the equivalent interrupted correction writes to prior and destination Projects. Never reapply a superseded generation or advance a cursor from an unverified note. Verify out-of-order redelivery, coverage, persisted membership, idempotency and supersession in Server.Tests/Projections/AssociationProjectionTests.cs.
- [x] Q21–Q22. In UI State/AssociationReview/AssociationReviewState.cs and AssociationReviewReducers.cs retain only minimal pending or refused round identity across A to B to A navigation within the same circuit. Never retain evidence, receipts or drafts across routes. Keep a lagging read blocked, preserve reject-only recovery on a current authorized read and release each guard on a newer authorized revision. In Components/Pages/AssociationReview.razor and reducers prevent selection or cancellation changing an in-flight decision. Test the actual navigation chain and stale response while submitting in UI.Tests/AssociationReviewStateTests.cs and verify live browser behavior.

## Review Triage Log

The initial Quick review identified Q1–Q6. The follow-up review identified Q7–Q11.

|Finding|Verdict|Route|Evidence|
|---|---|---|---|
|Q1|high|bad_plan|CandidatesFor copied a historical review-wide score and reasons to a selected-only candidate. BuildAssociationReasonCodes still combined both sets after scope narrowed.|
|Q2|high|bad_plan|The resolver binds the submitted origin and the authorizer tests that value alone. The realm already issues authenticated UI surface evidence.|
|Q3|medium|bad_plan|ReduceSubmitFailed retained the actionable snapshot and ReduceDecisionRequested cleared the error without a refresh.|
|Q4|medium|patch|The OpenAPI response caps routingReason at 160 while both reason inputs and the mapper allow 200.|
|Q5|medium|bad_plan|ReduceDecisionRejected cleared the pending action. RequestDecision then reset all fields and there was no field-specific feedback.|
|Q6|medium|bad_plan|DecisionConflictAsync returns a safe code only. Journey 2 needs the authorized recorded decision, available through a fresh status read when projected.|
|Q7|high|patch|The coarse key correctly uses the round but its conflict metadata lacks the intake. Require the same intake before disclosing a conflict and retain the Project checks.|
|Q8|medium|patch|The outer concurrency revision is checked before receipt lookup but its optional slot can contradict the payload slot. Check both.|
|Q9|medium|patch|The correction path still assigns review-wide confidence to an unmatched destination. Use the existing missing-evidence fallback and preserve the matching references.|
|Q10|medium|patch|The reducer rejects a same-revision authorized reread after stale confirmation. The server allows rejection on candidate drift, so offer only rejection for that reread and keep conflicts blocked.|
|Q11|medium|patch|The UI identifier predicate accepts markers rejected by AuditMetadata, causing the form to close on a server refusal. Align the validation to preserve valid input.|
|Q12|high|bad_plan|After a later disposition creates a local view, ApplyAnnotationAsync bypasses the persisted envelope list. A false result prevents both durable application and queue coverage.|
|Q13|high|bad_plan|SaveAsync precedes Project writes. A separately delivered note advances SourceVersion past a failed confirmation and its retry only backfills identities.|
|Q14|high|bad_plan|BindDecisionAsync intentionally omits directory refresh for Reject. Decide still stamps fresh on every retained signal and the translator requires it even in reject-drift.|
|Q15|medium|patch|WasConfirmation excludes a stale defer after drift. No revision advanced and the authorized reread cannot restore rejection.|
|Q16|high|bad_plan|RefreshAfterAcceptedAsync returns the submitted review on read failure. ReduceSubmitted checks only refused rounds, exposing the same candidates and new actions again.|
|Q17|medium|bad_plan|NormalizeNote checks length alone. A marker refused by TrySanitizeDecisionNote reaches the generic submit failure which closes the new deferral fields.|
|Q18|high|bad_plan|Applying a note changes LastAssociationDecisionSourceVersion while the scheduled start still carries the original correction version. The start guard then rejects that generation.|
|Q19|high|bad_plan|Resume can arrive before Deferred. The missing target then returns false and the fan-out acknowledges the note before backfill, leaving a gap.|
|Q20|high|bad_plan|A note can advance a partially saved Corrected view past the retry, while the older delivery branch repairs only Associated views.|
|Q21|high|bad_plan|ReduceLoad clears both guards on navigation. On returning to the same association the same revision can become actionable again.|
|Q22|medium|patch|Cancel and selection clear PendingDecisionCode while a request is running, so a stale result loses its dismissal flag.|
|Q23|high|patch|The rewritten confirmation binding supplies the consumed revision to ingestion. The Project source uses the emitted confirmation revision and ValidateContext requires equality. Use the confirmation revision for both request and workflow ID.|
|Q24|high|patch|The read-model update chooses one snapshot by SourceVersion. Concurrent annotation and earlier-envelope backfill can lose either snapshot’s decision links. Union matching history inside the existing conditional update.|
|Q25|false|reject|An inline annotation for a note-free decision cannot be emitted. Decide constructs both from the same immutable audit in one event batch only when sanitized rationale is present. A standalone command cannot reuse the target envelope.|
|Q26|medium|patch|A late definitive authorization or audit refusal leaves the originating pending guard waiting for an impossible successor. Release only that matching guard for known pre-commit failures.|
|Q27|medium|patch|The final operation and profile checks discard their finite reasons, misreporting an owner outage as stale evidence. Preserve the existing failure mapping and reserve stale for actual drift.|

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

### Review iteration 1 verification

The 57 Group 1 patches and Q1–Q6 have focused regression evidence below. F29, F59 and F60 remain deferred. Story 2.13 owns full rescoring when a candidate changes during defer or resume. Reject can now dismiss a changed set after current authority, capture, policy and audit checks. Confirm still requires current selected evidence. A6 and A13 remain closed. Successful commits used controlled fixtures.

| Findings | Passing checks |
|---|---|
| F1, F31, Q2 | `AssociationSdkSubmissionCannotSkipGatewayProofBinding`, `AssociationDecisionsRequireConfidentialActorAndRejectSuppliedServerFacts`, `AssociationMarkDeniesHumanBeforeReservingReceivedItem` and `AssociationSkipRequiresIndependentProofForEitherTrigger` cover SDK ingress, authenticated UI provenance, server fields and worker boundaries. |
| F2, F3, F5, F8, F19, F20, F21, F22, F25, F30, F32, F37, F41, F42 | `AssociationConfirmationRequiresCurrentOwnerEvidenceAndReplaysOnlyTheSelectedProject` checks rule/thread disagreement, reject drift, defer/resume, corrected Project grants, stale and revoked evidence, audit and directory outages, the final timestamp, participating and post-commit references and audit path assignment. |
| F4, F48, F49 | `AssociationReviewRequiresEligibleOwnerAndRefreshesAnEmptySetOnResume`, the preceding defer/resume case and `AssociationSkipRequiresIndependentProofForEitherTrigger` check empty directory results, typed decision and annotation references and tenant-bound skip proof. |
| F6, F18, F36, F37 | `AssociationConflictRequiresSameScopeAndAttemptAudit` and `AssociationDecisionCompetitionAcrossReviewersRetainsWinnerAndAuditsRejection` check both stores, identity collisions, authorized competition and missing audit. |
| F11, F12, F13, F14, F15, F16, F38, F51 | `AssociationReceiptValidatesCommittedDispositionAndAuthorizesCompetition` checks malformed input, missing and negative revisions, concurrency, forged rounds, intake identity, noncanonical command IDs, disposition and event counts. |
| F26, F52, F53 | `AssociationWorkerTransitionUsesBoundActorClass`, `SkipRequiresKnownTrigger`, `DispatchMustRefuseAssociationDecisionWithoutCurrentOwnerAndAtomicProof` and `CanonicalTargetEqualsEveryActualSdkAggregate` cover trusted actors, triggers and dispatch input. |
| F34 | `RuleCanAssociateWithoutCallerNominationAndRetainsExactProjectGrant`, `PreservesOwnerAmbiguityAfterKeepingOnlyExactAuthorizedRows` and `RuleOnlyLookupDetectsConversationReassignmentWithoutReturningTheOtherProject` check deterministic evidence and owner ambiguity. |
| F27, F28, F33, F35, F44, F46, F47, F50, F54, F55, F57 | `AssociationDecisionRejectsInvalidDispositionFieldsAndOverflow`, `ConfirmationPreservesOnlyTheSelectedScoreBandAndSignal`, `DeferredReviewCanOnlyResumeForItsOwnerWhenDueAndRequiresANewDecision`, `AnnotationCannotRepairAnAbsentDecisionOrChangeItsConsequence` and `AssociationDecisionRejectsEmailShapedSignalBeforeProjection` check aggregate, audit and envelope guards. |
| F7, F9, F10, F17, F39, F40, F45, F56, F58 | `CanonicalFoldPreservesDecisionHistoryAcrossCorrectionAndProgress`, `EarlierDecisionRemainsAnnotatableAfterCorrectionEvenWhenDeliveredLate`, `InitialDecisionProvesOnlyTheOriginalIntake`, `SeparateAnnotationAdvancesOnlyTheCursorAndEmptyCheckpointOnce` and `CanonicalDecisionScopeNarrowsAfterResumeAndAuthorizesMachineEvidenceWithoutMailboxContext` cover replay, correction, checkpoint and query scope. |
| F23, F24, F43, Q1 | `MalformedDecisionEvidenceAndUnverifiedActionsCannotProduceNotifications` and `TranslatorShouldRebuildDecisionSnapshotEvidenceFromDecisionEventPayload` check nulls, proof validation, legacy selected signals and removal of review-wide evidence. |
| Q4 | `OpenApiShouldDeclareAssociationRequiredFieldsAndEnums` and `AssociationDecisionRejectsInvalidDispositionFieldsAndOverflow` check the 200-character boundary. The regenerated NSwag client matched byte for byte. |
| Q3, Q5, Q6 | `DecisionFailureReloadsOnlyTheCurrentConflictingReview`, `RefusedRoundRequiresANewerAuthorizedStatus`, `InvalidFormPreservesDraftAndIdentifiesEachAffectedField` and browser `RefusedRoundShouldWaitForAuthorizedStatus` cover validation, stale rounds and authorized conflict refresh. |

The focused runs used disposable `run-with-temp` workspaces and the build and assembly commands above. Overlapping selections are reported separately. Debug Server passed 526 focused cases including catalog, lifecycle, authority, directory and dispatcher checks. A broader Debug selection covering the full CommandGatewayTests class and authority, admission, dispatcher, association, lifecycle and directory tests passed 1,390 cases. Release Server passed 459 cases including association, specialized cleanup, replay, canonical target and authority expiry cases. Contracts passed 640 and Client passed 154 in both configurations. Release UI passed 694 and Kestrel/Chromium passed 19 using the live UI host and controlled responses. A13 refusal and native projection isolation each passed one case. All these runs had zero failures and zero skips. `git diff --check` passed. Logs are under `.artifacts/story28-revision/` and `.artifacts/story28-validation/ui-review/`.

The follow-up review patches passed 49 focused tests, including four Kestrel/Chromium cases. `AssociationConflictRequiresSameScopeAndAttemptAudit` and `AssociationReceiptValidatesCommittedDispositionAndAuthorizesCompetition` verify intake binding, a neutral refusal when the winner’s Project scope cannot be verified and outer slot consistency (Q7–Q8). `HandlerShouldProjectCorrectionSupersessionLinksAndCorrectedStatus` checks the missing-confidence fallback on correction (Q9). `RefusedRoundShouldWaitForAuthorizedStatus` and `RefusedRoundRequiresANewerAuthorizedStatus` prove a fresh authorized read of the same round permits only rejection after a stale confirmation (Q10). `InvalidFormPreservesDraftAndIdentifiesEachAffectedField` and `HumanReviewShouldDeferThenResumeOnANewRevisionWithoutOfferingWorkerActions` cover reserved markers and draft preservation (Q11).

The final independent check after Q7–Q11 passed 3,117 tests with zero failures or skips. Debug Server passed 1,565 plus three separately selected reviewer eligibility cases, Contracts 640 and Client 154. Release UI passed 694, Kestrel/Chromium 19, admission and authority architecture tests 40, and integration 2. All ten matrix rows have passing evidence. Commands and results are in `.artifacts/story28-final-check/`. The 2.13 ticket carries the rescoring note.

The story remains in review with two independent validation blockers.

- `aspire run --non-interactive` and source-mapped Debug builds of UI, UI E2E, Architecture and Integration encountered the existing FrontComposer qualification guard for EventStore 7.0.1 at `Directory.Build.targets(95,5)`. Package-mode Release builds succeeded.
- `dotnet tests/Hexalith.ChatBot.Architecture.Tests/bin/Release/net11.0/Hexalith.ChatBot.Architecture.Tests.dll -reporter verbose -class '*AdmissionProfileFitnessTests' -class '*ScaffoldArchitectureTests' -class '*TrustedAuthorityBoundaryTests'` passed 79 of 80, zero skipped. Running the same assembly with `-method '*RootDeclaredSiblingPackageWrappersShouldDelegateVersionsToSharedBuildsCatalog'` on unchanged `5329d69553185744fd276a65f96b33ca0781ecc9` reproduced the failure. Projects defines Microsoft.Bcl.Cryptography outside the shared Builds catalog. Dependency pins and checks are unchanged.

### Review iteration 2 verification

The December 19 working tree based on `a0432f791b319e197bcd56fde3e5879ecd0cef65` passed all ten matrix rows in the checks above. The initial focused selections and final reruns covered 3,134 distinct cases. An independent run on the final edits passed 2,224 cases with zero failures and skips. Debug covered 529 Server class cases, 132 additional gateway and eligibility cases, 640 Contracts and 154 Client. Release package mode covered 708 UI, 19 Kestrel/Chromium, 40 Architecture, one A13 refusal and one native projection isolation case. The browser check now requires evidence to stay hidden until a newer revision and then verifies redaction. Commands and results are in `.artifacts/story28-q12-q17/` and `.artifacts/story28-check-31Hq4F60/`. `git diff --check` passed.

| Findings | Verified behavior |
|---|---|
| Q12–Q13 | Server `MixedBatchCanAnnotateAnEarlierDurableDecision` and `ConfirmationRetryAfterNoteRepairsOnlyTheOriginalMembership` verify checkpoint coverage and repair without replacing the later correction. |
| Q14 | Server `AssociationConfirmationRequiresCurrentOwnerEvidenceAndReplaysOnlyTheSelectedProject` (reject-drift) and `AuthorizedReadShowsTheOriginalRejectionSignalWithoutClaimingFreshness` preserve the evidence with unavailable freshness. |
| Q15–Q16 | UI `RefusedRoundRequiresANewerAuthorizedStatus`, `AcceptedRoundStaysHiddenAcrossFailedAndLaggingRefreshes`, `TimeoutOnRefreshCannotReopenAnAcceptedReview` and browser `RevokedEvidenceClosesThePanelAfterRefresh` cover recovery and consumed rounds. |
| Q17 | UI `InvalidDecisionNotesNeverReachSubmission`, `InvalidNoteRetainsTheDecisionAndEnablesCorrection` and browser `HumanReviewShouldDeferThenResumeOnANewRevisionWithoutOfferingWorkerActions` verify validation, focus, accessible feedback and draft retention. |

`aspire start --non-interactive --isolated --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` and source-mapped Debug builds of UI.Tests, UI.E2E.Tests, Architecture.Tests and IntegrationTests failed at FrontComposer `Directory.Build.targets(95,5)` because EventStore 7.0.1 lacks qualification. A6 and A13 remain closed. Successful decisions use controlled commits. The story stays in review pending CI and release evidence.

### Review iteration 3 verification

Q18–Q20 passed Server `NoteAdvancesHumanCorrectionCursorWithoutChangingScheduledPropagationGeneration`, `MixedBatchCanAnnotateAnEarlierDurableDecision` (both orderings), `ConfirmationRetryAfterNoteRepairsOnlyTheOriginalMembership` and `CorrectionRetryAfterNoteRepairsBothProjectsOnlyForTheCurrentGeneration`. The current stream revision governs the next human command. A note leaves the scheduled correction generation and Project item identities unchanged. Missing decision links require redelivery before queue coverage advances.

Q21–Q22 passed UI `ReturningToAnInFlightRoundKeepsOnlyTheGuard`, `InFlightDecisionRemainsDismissibleAfterStaleResponseAndNavigation`, `NavigationPreservesIndependentRoundGuardsAndDiscardsPrivateReviewData` and live browser `ReviewRoundSurvivesNavigationWithoutDraftOrReceipt`. Only round identity and recovery state survive route changes within the circuit.

The focused verification and independent repeat both passed 2,320 cases, zero failed or skipped, covering all ten matrix rows. Debug comprised 747 Server, 640 Contracts and 154 Client. Release package mode comprised 716 UI, 21 Kestrel/Chromium, 40 Architecture, one A13 refusal and one native projection isolation test. Commands and results are in `.artifacts/story28-q18-q22/` and `.artifacts/story28-check-0OloXrK0/`. The same Aspire and Debug qualification blocker persists. Production gates and review status remain unchanged.

### Final Quick review patches

Q23 and Q27 passed `CommandGatewayAdmissionApiE2ETests.AssociationConfirmationRequiresCurrentOwnerEvidenceAndReplaysOnlyTheSelectedProject` including inline-note and profile-refusal. The ingestion request and workflow ID use the projected confirmation revision. Unavailable proof returns 503. Q24 passed `AssociationProjectionTests.DecisionBackfillAndNoteKeepBothLinksInEitherSaveOrder`. Q26 passed all eight `AssociationReviewEffectsTests.OnlyDefinitiveLateRefusalsReleaseTheSubmittedRound` cases. Q25 was rejected on the event producer evidence above.

The December 19 post-patch run passed **2,330 tests, zero failed or skipped**. Debug Server passed 616 class-filtered and 133 gateway and eligibility cases, Contracts 640 and Client 154. Release package-mode UI passed 724, Kestrel/Chromium 21, Architecture 40 and Integration two (owner refusal and native projection isolation). All ten matrix rows were checked against the passing test logs in `.artifacts/story28-check-sjQmBtIZ/`. `git diff --check` passed. The FrontComposer qualification blocker remains. No production writes or release qualification are claimed.

## Code Review

### 2026-12-18 (Group 1 — Server: `src/Hexalith.ChatBot.Server/`, `82af742a..9679883b`)

> **Code review complete.** 10 `decision-needed`, 48 `patch`, 2 `defer`, 34 rejected.
> **Decisions resolved (2026-12-18):** 0 `decision-needed`, 57 `patch` (48 initial + 9 resolved), 3 `defer` (2 initial + `F29`), 34 rejected.

Remaining follow-up review groups: Group 2 — Contracts, Client, Tools, UI & Records (32 files, 1,907 diff lines); Group 3 — Tests (31 files, 2,296 diff lines).

- [x] [Review][Patch] [F1][high] Unmarked SDK submissions can forge DecisionAudit/ReceivedSource/RestoredPolicy and bypass BindDecisionAsync [src/Hexalith.ChatBot.Server/Gateway/ChatBotDomainServiceAdmissionStage.cs:101-143] — Option 1 — reject unmarked association-decision commands at ChatBotDomainServiceAdmissionStage after auth/tenant binding (line 110) and forbid DecisionAudit/ReceivedSource/RestoredPolicy in ChatBotRequestAuthorizer:404.
- [x] [Review][Patch] [F3][high] Confirming a conversation-linked project in a rule-vs-thread conflict is falsely rejected as stale [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1316-1355] — Option 1 — add optional bool? OwnerConversationAmbiguous = null to ProjectDirectoryAssociationResult, AssociationRoutingAudit, and AssociationDecisionSourceSnapshot; separate owner ambiguity from cross-candidate mismatch in ProjectsProjectDirectory:121 and check in BindDecisionAsync:1347.
- [x] [Review][Patch] [F4][high] ResumeEmailAssociationReview falsely rejects zero-candidate items on ConversationAmbiguous mismatch [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1331-1356] — Option 1 — compare ConversationAmbiguous on Resume only when candidates.Length > 0 while preserving directory availability and zero-exclusion checks.
- [x] [Review][Patch] [F5][high] Exact-snapshot directory matching blocks Resume, Reject, and Defer when any candidate changes, with no re-score path [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1316-1356] — Option 1 — relax RejectEmailProjectAssociation so candidate snapshot drift (renamed/archived candidate) does not block rejecting all candidates (keep authority/capture/audit checks and keep Associate strict; record full re-score follow-up for Story 2.13).
- [x] [Review][Patch] [F6][high] Coarse-idempotency conflict discloses slot occupancy and logs cross-association/actor metadata without scope authorization [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:549-553] — Option 1 (slim) — add nullable ResourceProjectId and IsHumanUi to CoarseIdempotencyRecord and conflict metadata on CoarseIdempotencyDecision; reuse HasProjectAuthoritiesAsync on cross-actor same-slot conflicts and return canonical_execution_unavailable without DecisionConflictAsync when unauthorized or on cross-association/cross-actor identity-key collisions.
- [x] [Review][Patch] [F19][medium] BindDecisionAsync collapses validation, authorization, and dependency failures into 409 AssociationStaleEvidence [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1264-1434] — Option 1 — reuse CommandGateway 400/403/503/409 handlers (!input.Valid/invalid note -> 400 CommandDispatchValidationException, !Permitted/missing IntakeId/!IsCurrent -> 403 AuthorizationDenied, missing deps/null policy/unavailable directory/unexpected exception -> 503 DependencyDegraded, evidence/revision drift -> 409 AssociationStaleEvidence; update wrong-slot test to 400).
- [x] [Review][Patch] [F20][medium] AuditUnavailable dispatch refusals are classified as ChatBotAttemptKind.AuthorizationDenial [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1423-1424] — Option 2 — skip attempts.RecordAsync when reason is AuditUnavailable or DependencyDegraded in BindDecisionAsync (matching ChatBotCommandAdmissionPipeline:476-480 and RefuseFreshAsync:971).
- [x] [Review][Defer] [F29][medium] Auto-associated envelopes cannot be targeted by AddWorkflowResolutionAnnotation [src/Hexalith.ChatBot.Server/Operations/GovernedOperationState.cs:950] — Option 1 — deferred: keep Story 2.8 annotations scoped to DecisionAudit-bearing decision events; avoid conflating RoutingAudit with DecisionAudit or widening DecisionEnvelopeId projection semantics.
- [x] [Review][Patch] [F46][low] AssociationDecisionInput.Permitted accepts 'system' and omits Supports(operation) on human/ui branch [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:55-58] — Option 1 (slim) — add Supports(operation) && to the human/ui branch of AssociationDecisionInput.Permitted; keep 'system' and leave ChatBotAttemptRecorder:45 untouched.
- [x] [Review][Patch] [F57][low] GovernedOperationAggregate collapses all MatchesDecision rejections to 'stale_evidence' [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3303-3306] — Option 1 (slim) — 2-line check in GovernedOperationAggregate.Decide returning 'association_already_decided' on slot/envelope reuse (including prior annotations per F54) and 'stale_evidence' otherwise.
- [x] [Review][Patch] [F2][high] AuditEnvelopeFactory.PostCommit drops BindDecisionAsync PolicySnapshotId, authority refs, and decision binding refs [src/Hexalith.ChatBot.Server/Audit/AuditEnvelopeFactory.cs:53-64]
- [x] [Review][Patch] [F7][high] ReadDecisionStateAsync omits correction, propagation, and auto-associated events, blocking post-correction annotations [src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs:137-168]
- [x] [Review][Patch] [F8][high] BindDecisionAsync skips Projects authority refresh on post-correction annotation when corrected project was not an original candidate [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1320]
- [x] [Review][Patch] [F9][high] AssociationProjectionHandler overwrites DecisionEnvelopeId and DecisionEvidenceFingerprint with null on non-decision events [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:294-299]
- [x] [Review][Patch] [F10][high] Out-of-order decision projection discards earlier DecisionEnvelopeId instead of merging into DecisionEnvelopeIds [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:205-214]
- [x] [Review][Patch] [F11][medium] AssociationDecisionInput.Parse failures are misclassified outside the HTTP contract adapter [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:517,679,731-735]
- [x] [Review][Patch] [F12][medium] ResolveCommittedReceiptAsync omits negative revision check before calling committedReceipts.ReadAsync [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:680-684]
- [x] [Review][Patch] [F13][medium] CoarseIdempotencyComposer substitutes SourceVersion when nullable ExpectedRevision is omitted [src/Hexalith.ChatBot.Server/Gateway/Idempotency/CoarseIdempotencyComposer.cs:351-353]
- [x] [Review][Patch] [F14][medium] ResolveCommittedReceiptAsync does not verify Concurrency.ExpectedRevision == decision.Revision [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:680-686]
- [x] [Review][Patch] [F15][medium] DecisionReceiptScope does not reject decision.IntakeId == decision.AssociationId [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:744-753]
- [x] [Review][Patch] [F16][medium] DecisionReceiptScope omits Corrected, Correcting, and CorrectionDelayed states for AddWorkflowResolutionAnnotation receipts [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:718-719,770-771]
- [x] [Review][Patch] [F17][medium] ApplyAnnotationAsync allows null proof.CaptureDigest to match null prior.DecisionEvidenceFingerprint [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:42-83]
- [x] [Review][Patch] [F18][medium] Inconsistent conflict metadata across Dapr/InMemory stores and untyped/empty-suffix audit tokens [src/Hexalith.ChatBot.Server/Gateway/Idempotency/DaprCoarseIdempotencyStore.cs:724]
- [x] [Review][Patch] [F21][medium] Refusal and conflict attempt audit forwards stale or unverified AdmissionEvidence and AuthorizedDecisionSlotId [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1358-1376,1426-1428]
- [x] [Review][Patch] [F22][medium] RefuseFreshAsync omits decisionSlot on stale-revision refusals for association decision commands [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:984-992]
- [x] [Review][Patch] [F23][medium] AssociationProjectionTranslator throws NullReferenceException on null candidate/EvidenceRefs/ConfidenceInputs elements [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionTranslator.cs:92-97,299-317]
- [x] [Review][Patch] [F24][medium] AssociationProjectionTranslator omits Permitted, CaptureDigest, Reason, and NextAction validation on decision events [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionTranslator.cs:62-100,169,172]
- [x] [Review][Patch] [F25][medium] Double clock.UtcNow read between BindDecisionAsync and BuildExtensions and missing lower-bound check [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1407-1414,1457]
- [x] [Review][Patch] [F26][medium] CommandSubmissionLifecycleTransitionGuard reads Actor.ActorType instead of RequestContext.ActorClass (and omits Permitted on Skip) [src/Hexalith.ChatBot.Server/Lifecycle/StateModel/CommandSubmissionLifecycleTransitionGuard.cs:17-34]
- [x] [Review][Patch] [F27][medium] Revision == long.MaxValue - 1 with inline note overflows annotation SourceVersion [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:102]
- [x] [Review][Patch] [F28][medium] AssociationDecisionAudit.Read omits canonical ULID check on MessageId/CorrelationId and TenantId safety check [src/Hexalith.ChatBot.Server/Association/AssociationDecisionAudit.cs:110-111]
- [x] [Review][Patch] [F30][medium] [Test gap] Stale-revision association decisions and refusal attempt evidence are untested [src/Hexalith.ChatBot.Server/Gateway/Admission/ChatBotAdmissionEvidenceValidator.cs:110-117]
- [x] [Review][Patch] [F31][medium] [Test gap] Non-UI human origins and machine callers on human-only association decisions are untested at authorization [src/Hexalith.ChatBot.Server/Authorization/ChatBotAuthorityCatalog.cs:24]
- [x] [Review][Patch] [F32][medium] [Test gap] Dispatch-time authority revocation and candidate-bearing `Reject`/`Defer`/`Resume` refresh are untested [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1316-1356]
- [x] [Review][Patch] [F33][medium] [Test gap] Aggregate lifecycle-state checks at current revision and cross-candidate fingerprint mismatches are untested [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3425-3444]
- [x] [Review][Patch] [F34][medium] [Test gap] `MatchesCurrentSignals` rule/rejection paths and `ProjectsProjectDirectory` ambiguity semantics are not exercised [src/Hexalith.ChatBot.Server/Gateway/Stages/AssociationScoringOrchestrator.cs:417-428]
- [x] [Review][Patch] [F35][medium] [Test gap] Server-side rejection of invalid disposition fields in `AssociationDecisionInput.Valid` is untested [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:99-116]
- [x] [Review][Patch] [F36][medium] [Test gap] Same-`CommandId` conflict metadata is untested across `DaprCoarseIdempotencyStore` and `InMemoryCoarseIdempotencyStore` [src/Hexalith.ChatBot.Server/Gateway/Idempotency/DaprCoarseIdempotencyStore.cs:724]
- [x] [Review][Patch] [F37][medium] [Test gap] Fail-closed `AuditUnavailable` when attempt recording fails is untested for decision conflicts and refusals [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:629-638]
- [x] [Review][Patch] [F38][medium] [Test gap] Committed-receipt replay and conflict for `Deferred`/`NeedsReview`, forged slots, and non-annotatable counts are untested [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:680-684]
- [x] [Review][Patch] [F39][medium] [Test gap] Invalid-annotation checkpoint guard, earlier-envelope annotations, out-of-order annotations, and `TranslateAsync` routing are untested [src/Hexalith.ChatBot.Server/Projections/ChatBotDomainProjectionHandler.cs:65-66]
- [x] [Review][Patch] [F40][medium] [Test gap] `MailboxAssociationSourceReader` skips `Skipped`, `Resumed`, `Confirmed`, and `FailedClosed` coverage [src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs:210-211]
- [x] [Review][Patch] [F41][medium] [Test gap] Participating audit envelope fields and `AuditEnvelopeFactory.PostCommit` adoption are untested for association decisions [src/Hexalith.ChatBot.Server/Authorization/ChatBotRequestAuthorizer.cs:68-72]
- [x] [Review][Patch] [F42][medium] [Test gap] `ChatBotAuditPathMap` path assignment for moved and added decision commands is not pinned [src/Hexalith.ChatBot.Server/Audit/ChatBotAuditPathMap.cs:34-38]
- [x] [Review][Patch] [F43][medium] [Test gap] Legacy decision candidate stripping, exclusion clearing, correction input filtering, and `AssociationDecisionNeedsReview` code are untested [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionTranslator.cs:121-122]
- [x] [Review][Patch] [F44][medium] [Test gap] Annotating a prior annotation envelope is not distinguished from an absent envelope [src/Hexalith.ChatBot.Server/Operations/GovernedOperationState.cs:1003-1010]
- [x] [Review][Patch] [F45][low] IsAssociationLinkedAsync omits MarkedNeedsReview and Skipped initial decision events [src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs:106-134]
- [x] [Review][Patch] [F47][low] Removed ArgumentNullException.ThrowIfNull(command) on association decision Handle overloads [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3267-3292]
- [x] [Review][Patch] [F48][low] AssociationDecisionEvidenceRefs omits decision-kind for Resume/Skip and envelopeId/noteReference for AddWorkflowResolutionAnnotation [src/Hexalith.ChatBot.Server/Audit/AuditEnvelopeFactory.cs:1204-1230]
- [x] [Review][Patch] [F49][low] SkipEmailAssociation stage-reference digest omits TenantId unlike defer-owner digest [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1370-1371]
- [x] [Review][Patch] [F50][low] AddWorkflowResolutionAnnotation.EnvelopeId accepts non-canonical ULID casing [src/Hexalith.ChatBot.Server/Association/AssociationDecisionInput.cs:114]
- [x] [Review][Patch] [F51][low] Committed receipt outcome.CommandId allows non-canonical ULID casing [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:713]
- [x] [Review][Patch] [F52][low] BuildPlanAsync does not wrap AssociationDecisionInput.Parse JsonException as CommandDispatchValidationException [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1166]
- [x] [Review][Patch] [F53][low] Lifecycle guard matches Skip reason only as 'reason' or 'Reason' [src/Hexalith.ChatBot.Server/Lifecycle/StateModel/CommandSubmissionLifecycleTransitionGuard.cs:29]
- [x] [Review][Patch] [F54][low] Decide allows reusing EnvelopeId of an earlier standalone MailboxAssociationAnnotated [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3304]
- [x] [Review][Patch] [F55][low] ValidCandidate allows '@' in EvidenceFingerprint, which projection translator rejects when MatchedValueDisplayToken is null [src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs:3455]
- [x] [Review][Patch] [F56][low] ApplyAnnotationAsync overflows prior.SourceVersion + 1 at long.MaxValue [src/Hexalith.ChatBot.Server/Projections/AssociationProjectionHandler.cs:72]
- [x] [Review][Patch] [F58][low] Machine callers of AssociationRoutingStatusQueryHandler omit DecisionEnvelopeId and DecisionEvidenceFingerprint [src/Hexalith.ChatBot.Server/Queries/AssociationRoutingStatusQueryHandler.cs:98-104]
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
