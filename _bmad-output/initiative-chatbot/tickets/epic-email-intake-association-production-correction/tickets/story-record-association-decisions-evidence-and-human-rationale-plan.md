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
