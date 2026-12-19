---
title: Record Association Decisions, Evidence, and Human Rationale
type: feature
ticket: 8
created: '2026-12-18'
status: in-review
baseline_revision: 82af742acf20ef37a7b37448451f6a9d3035a6d4
route: full
route_source: pinned
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 8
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

### Review iteration 4

Resume from the committed implementation. KEEP the entire prior product baseline, all previous review constraints, existing review records and both maintainer choices in Groups 2 and 3. No uncommitted product changes preceded this iteration. Preserve production refusals, authorized conflict checks, stale reject-only recovery, historical replay and immutable evidence.

- [x] Resolve all 51 open Group 2 and 3 review patches including F3 and F5, marking each only with verification. For the UI include localized draft confirmation with cancellation, retention on same-round transient failure, and browser coverage. For the schema check the generated client and checksum. Use the existing test fixtures and verify actual emitted and persisted outcomes.
- [x] Q28, Q29, Q35. In Server Gateway/Idempotency and ChatBotCommandAdmissionPipeline.cs distinguish pending competition from an established outcome. Allow a fresh authorized retry after release without treating a pending reservation as a committed winner or relaxing the guard for actual conflicts. Preserve the typed conflict and attempt audit. For reject and defer winners verify the original Project authority scope before an authorized competing human receives conflict. Keep missing proof, foreign receipts and identity collisions neutral. Exercise both stores in CommandGatewayTests.cs, including overlap, abort and competing dispositions. Cover UI recovery in AssociationReviewStateTests.cs.
- [x] Q30. In Server Association/AssociationDecisionInput.cs reject omitted expectedRevision before receipt lookup. Verify omitted and explicit zero Skip in Server.Tests/Gateway.
- [x] Q31, Q32. In Server Projections/AssociationProjectionHandler.cs and its store ensure confirmation backfill after Resume and correction yields the ordered replay annotation target without undoing correction. In Operations/GovernedOperationAggregate.cs and Projections/MailboxAssociationSourceReader.cs keep suppressed alternatives out of corrections after human confirmation. Retain prior and corrected Project authority, original audit and authorized destination evidence. Verify in AssociationProjectionTests.cs and routing scope tests.

### Review iteration 5

The follow-up review exposed missing coverage of actual correction serialization, concurrent first saves, replay after permission changes and receipt identity collisions. KEEP all iteration 4 changes except the insufficient merge and conflict checks to re-derive below. Preserve verified empty scope as distinct from missing proof, authorized retries after pending competition, earlier fixtures and tests, backwards-compatible events and selected-only evidence. The working tree includes all previous rounds and user records. Preserve those edits.

- [x] Q36. In Server Operations/GovernedOperationAggregate.cs and Association/MailboxEmailAssociationCorrected.cs carry the matching destination candidate only, when present, for Projections/AssociationProjectionTranslator.cs. Verify the actual emitted JSON through projection and routing in Server.Tests. Keep fallback for historical flattened and unmatched corrections.
- [x] Q37. In Server Projections/ReadModelAssociationProjectionStore.cs re-derive the revision-aware merge for both save orders. Retain the newest valid decision target, revision, fingerprint and history when a later correction lacks links after a concurrent first read. Do not mix different known fingerprints, scopes or roll back membership. Test both orders with no existing view in AssociationProjectionTests.cs, including a later annotation and the existing Q31 race.
- [x] Q38. In Server Gateway/Idempotency and ChatBotCommandAdmissionPipeline.cs recheck the original verified Project scope for coarse replay and same-reviewer conflict as well as different reviewers. Cover both stores, recovery and stored identity paths. Require verified scope for reject and defer. Preserve selected-only confirmation scope, worker and valid empty-set behavior. In CommandGatewayTests.cs exercise grant loss, neutral refusal without disclosure or dispatch, and valid replay.
- [x] Q39. In Server Gateway/ChatBotCommandAdmissionPipeline.cs refuse a committed cross-reviewer command ID collision neutrally before recording competition. In CommandGatewayTests.cs prove a distinct command ID still yields an authorized conflict.

Run focused affected Server checks for these amendments. All earlier evidence stays attributed to its original run. The full independent repeat covers all matrix rows after these edits.

### Review iteration 6

The maintainer authorized another pass for Q40–Q45. KEEP the working implementation and all tests from iterations 1–5, including the concurrent decision link merge, operation scope metadata, selected-only evidence, production refusals, controlled fixtures and neutral handling of missing proof and identity collisions. Preserve all prior uncommitted changes. Re-derive the insufficient checks identified below. Earlier runs remain historical evidence.

- [x] Q40–Q41. In Server Gateway/ChatBotCommandAdmissionPipeline.cs, Authorization/ChatBotRequestAuthorizer.cs and Gateway/Idempotency, authorize the original Project command scope before exposing stored results or claiming a fresh replay identity. Both stores must preserve existing identity and recovery behavior. Test in Server.Tests/Gateway/CommandGatewayTests.cs with read permission retained, original command permission revoked, and restored authority. Assert persisted identities, outcomes and dispatch count.
- [x] Q42. In the same gateway and tests, permit authorized cross-reviewer human Skip competition for a proven same round with distinct IDs. Assert audited conflict and retain neutral worker and collision refusals.
- [x] Q43. In Server Projections/ReadModelAssociationProjectionStore.cs merge a compatible scoring operation ID on concurrent first saves in either order. Verify persisted links, operation, cursor and isolation in Server.Tests/Projections/AssociationProjectionTests.cs.
- [x] Q44. In Server Projections/AssociationProjectionTranslator.cs and AssociationProjectionHandler.cs map the correcting actor from actual emitted correction JSON, preserve historical forms, and check retry identity. Test Project review history, matching and mismatched redelivery.
- [x] Q45. In Server Operations/GovernedOperationState.cs and GovernedOperationAggregate.cs preserve the latest authorized correction evidence through replay without enlarging the original scope. In Server.Tests/Operations/AssociationAggregateTests.cs verify two successive moves to unscored Projects, stale proof refusal, and absence of suppressed alternatives.

Run the affected Server suites in disposable workspaces and record the targeted evidence. The independent verification pass reruns the full verification selection and checks each matrix row.

### Review iteration 7

The maintainer approved continued implementation and review until the remaining findings are resolved. KEEP previous changes and checks, especially the authorized current destination, projected actor, retry identity, historical reads, evidence isolation, durable first winner and A6/A13 refusals. Preserve the existing working tree and frozen intent. Re-derive the insufficient portions below. Use actual emitted events and the gateway on public paths.

- [x] Q46. In Server Projections/AssociationProjectionHandler.cs and ProjectConversationItemView.cs remove destination candidates, references, score, band and identifying metadata from both prior Project item types. Preserve permitted history and full destination proof. Check the persisted items, prior-only contract response and redelivery in Server.Tests/Operations/AssociationAggregateTests.cs or Projections/AssociationProjectionTests.cs. Account for historical rows on read where identifiable.
- [x] Q47. In Server Projections/AssociationProjectionHandler.cs and ReadModelAssociationProjectionStore.cs apply consistent source, retention, redaction and capture compatibility rules for forward delivery, older backfill and concurrent saves. Cover both handler orders with compatible and incompatible metadata in AssociationProjectionTests.cs. Keep valid sparse progress and annotation recovery.
- [x] Q48. In Server Gateway/Idempotency/CoarseIdempotencyComposer.cs align decision equivalence with canonical Unicode used by caller identity and committed receipts. Test composed and decomposed rationale in both orders with original and fresh delivery IDs in CommandGatewayTests.cs. Preserve genuine conflicts and existing normal-form receipt compatibility.
- [x] Q49. The maintainer included this previously deferred limitation. In the correction composer distinguish successive authorized correction revisions for a reviewer. Keep indefinite idempotency per round, same-round conflicts and original replay. Check both stores through CommandGatewayTests.cs with distinct IDs, two revisions, retry of the first and no duplicate dispatch. Consider historical persisted keys and avoid breaking existing identities.
- [x] Q50. In Server Projections/AssociationProjectionHandler.cs restore interrupted Project writes for current propagation progress, delay and completion after an annotation. Repair only a matching delivery from the stored view, at the Project revision. Never regress an advanced correction or replay a different transition. Verify both Projects, cursor, identities, mismatch rejection and retry in AssociationProjectionTests.cs.

Run focused affected Server checks in a disposable workspace. The independent verification pass covers the full matrix. Record only verified results for these rows.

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

|Finding|Verdict|Route|Evidence|
|---|---|---|---|
|Q28|high|bad_plan|Both coarse stores signal conflict while dispatch is pending. AbortUndispatchedIndependentlyAsync can then release the round, while ReduceLoaded waits indefinitely for an advance.|
|Q29|high|bad_plan|The composer only supplies a Project for Associate. Coarse competition after reject or defer lacks verified scope even for an authorized second human and exits before attempt audit.|
|Q30|medium|patch|Skip deserializes a missing long as zero. Parse only checks kind presence and receipt comparison uses normalized input before the fresh revision check.|
|Q31|high|bad_plan|A correction inherits Resume's envelope. Confirmation backfill only fills a null current envelope, so the annotation target differs from ordered replay.|
|Q32|high|bad_plan|Apply confirmation preserves the original scoring set. Correction emits all its candidates and confidence inputs, widening routing scope after selected-only confirmation.|
|Q33|high|bad_plan|The choose-candidate guard hides the note for reject-only reads. Annotation uses only the reference and ReduceSubmitted clears an unrelated draft. Address with F3 and F9.|
|Q34|medium|bad_plan|ReduceSubmitFailed clears the action. RequestDecision then resets valid deferral fields on reopening. Address with F15.|
|Q35|medium|bad_plan|The competition test awaits the first submission before the second. F24 needs overlap and the abort path in Q28.|

|Finding|Verdict|Route|Evidence|
|---|---|---|---|
|Q36|medium|bad_plan|The correction event lacks Candidates. The translator replaces even a known destination score and reasons with missing evidence.|
|Q37|high|bad_plan|MergeDecisionLinks returns a later correction without links on a null fingerprint. Simultaneous reads of an empty view can lose a valid confirmation in either save order.|
|Q38|high|bad_plan|Replay returns before BindDecisionAsync and conflict skips Project checks for the same actor. Reject and defer lack a Project in the inbound command, so the original review grants can lapse without detection.|
|Q39|high|patch|DecisionReceiptScope reauthorizes cross-reviewer competition but the caller checks only stored ID consistency. A reused command ID escapes the neutral collision treatment of coarse admission.|

### Quick review after iteration 5

The maintainer approved a sixth implementation and review iteration for these findings after the five-iteration limit.

|Finding|Verdict|Route|Evidence|
|---|---|---|---|
|Q40|high|bad_plan|ChatBotCommandAdmissionPipeline.CanDiscloseDecisionAsync checks AssociationRoutingStatus. RefreshAssociationAsync binds the original command operation, so a retained query grant can allow replay after command permission is revoked. Test an operation-specific revocation.|
|Q41|high|bad_plan|InMemoryCoarseIdempotencyStore adds the replay identity and DaprCoarseIdempotencyStore.ClaimReplayIdentityAsync persists it before CanDiscloseDecisionAsync. A refusal leaves a fresh tenant command ID bound. Verify absence of a new identity on denial in both stores.|
|Q42|medium|patch|CanDiscloseDecisionAsync groups Skip with worker-only Mark. It rejects a second authorized human even after checking UI origin and identity, contrary to DecisionReceiptScope. Verify the conflict attempt for human Skip while keeping worker refusals.|
|Q43|medium|bad_plan|ReadModelAssociationProjectionStore.MergeDecisionLinks drops the scoring OperationId when concurrent initial saves contain disjoint scoring and confirmation metadata. The sequential backfill in AssociationProjectionHandler never observes the other save. Test both orders.|
|Q44|high|bad_plan|AssociationProjectionTranslator receives ActorId and ActorType from MailboxEmailAssociationCorrected but reads absent correction-specific fields. ProjectConversationItemView uses the latter and MatchesProjectWrite compares null actor fields. Verify history and retry against emitted JSON.|
|Q45|high|bad_plan|GovernedOperationAggregate.Handle filters the original snapshot to correction endpoints and clears exclusions. After a move to an unscored Project, a second move to another unscored Project has no matching evidence. Preserve the authorized correction proof without restoring unrelated candidates.|

### Quick review after iteration 6

Q40–Q45 have targeted regression evidence below. Four additional gaps require a new implementation pass. Q49 predates this change and limits the scope of the Q45 aggregate result. The maintainer subsequently approved continuation through resolution, including Q49. Production writes remain refused.

|Finding|Verdict|Route|Evidence|
|---|---|---|---|
|Q46|high|bad_plan|AssociationProjectionHandler.ProjectConversationAsync clears the destination identity on the prior Project copy but keeps its candidates, score and band. ProjectConversationItemView.EvidenceReferenceSummaryFor and ChatBotReadQueryResultMapper.ToContractItem expose the destination references to the prior Project. Check both persisted copies and the prior-only read.|
|Q47|medium|bad_plan|AssociationProjectionHandler.HandleAsync backfills OperationId before comparing capture digests and inherits prior links on intake alone in forward delivery. MergeDecisionLinks sees the copied metadata as belonging to the new view. Exercise both handler orders with incompatible scope.|
|Q48|medium|bad_plan|ComposeAssociationDecisionRecord hashes serialized input before Unicode normalization. AssociationNotePolicy, caller identity and committed receipt comparison normalize to NFC. Equivalent composed and decomposed rationale can therefore produce an unavailable response or conflict on coarse replay. Verify same and fresh IDs.|
|Q49|medium|defer|The baseline ComposeAssociationCorrectionRecord already keys indefinitely by tenant, intake, actor and correction kind. A later source revision changes equivalence but shares that key. Q45 proves successive moves only in the aggregate. Correction maintainers need a gateway test of two distinct authorized revisions and a retry of the first.|
|Q50|high|bad_plan|ApplyAnnotationAsync advances SourceVersion after a saved progress view. Redelivery of that progress revision after an interrupted Project write misses the null or Pending repair branch, then the older delivery branch returns without rebuilding Project items. Test correction progress, delayed and completed events after a note.|

### Quick review after iteration 7

|Finding|Verdict|Route|Evidence|
|---|---|---|---|
|Q51|high|patch|FromParticipant and FromAttachment copy the email’s confidence and band but have their own revisions. ForProjectRead missed both historical row types. Match them through the authoritative email row for their association.|
|Q52|medium|patch|ReadRoutingScopeAsync adds each correction’s endpoints to the existing set. After A to B to C, AssociationRoutingStatusQueryHandler still requires A and eventually exceeds the 32-Project limit. Reset the set at each correction.|
|Q53|medium|patch|The durable store saves the reservation before its caller identity. A crash in that interval leaves a legacy correction key that DomainDecisionAsync cannot recover after the lease expires. Reuse the current receipt and primary key cleanup before reading historical reservations.|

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

### Quick review after the December 19 Group 1 findings

Inspection at `a336e4de3902012043967e9dd7e6689e2367a12d` identified five further issues. The 21 open Group 1 patches remain outstanding. Iteration 8 exceeds the workflow limit and awaits escalation.

|Finding|Verdict|Route|Evidence|
|---|---|---|---|
|Q54|high|bad_plan|In ChatBotCommandAdmissionPipeline.cs, when no receipt reader is registered, ValidateOperationAsync rejects an earlier revision before RecordAdmissionAsync. The controlled HTTP fixture reads the event count, so after a successful decision the same round loses both equivalent replay and typed competition. The existing replay test adds a receipt reader.|
|Q55|high|bad_plan|AssociationProjectionHandler.cs saves the association before writing both Projects. If A to B misses A and B to C completes, redelivery of A to B backfills links alone. A retains the old associated item and GetIngestionSourceAsync reads its old revision. Repair must preserve newer membership and avoid repeated side effects.|
|Q56|high|bad_plan|AcceptedCommandDispatcher.cs can reject Resume on temporary directory drift without moving the head. AssociationReviewReducers.cs blocks the same revision even when an authorized reload again reports CanResume. A deferred round has no reject action to recover through.|
|Q57|medium|bad_plan|AssociationReview.razor clears the form when a pending conflict hides Review. ReduceLoaded compares the refreshed slot against that missing view and drops the note too. An authorized retry after release loses the draft even on the same route and round.|
|Q58|medium|patch|AssociationProjectionTranslator.cs supplies only the current Project on confirmation and correction. The UI correction gate checks selection but lacks the source and distinct target checks enforced by AssociationReviewService.cs. An otherwise enabled action can only fail on this single candidate. Preserve confidentiality and gate the action on a distinct authorized destination.|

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

### Review iteration 4 verification

The following checks cover the 51 Group 2 and 3 patches and Q28–Q35. The earlier matrix still applies.

| Findings | Evidence |
|---|---|
| F3, F5–6, F8–9, F15, F17–19, F40–44, F48–56, Q28, Q33–34 | UI state, effects, service and rendering tests and live Kestrel/Chromium. `AnnotationConfirmsDiscardOfAnUnsentDecisionNote` exercised cancellation and submission in both languages. `DeferralFieldsSurviveTransientFailureOnlyOnTheOriginalRound`, `SecondCandidateUsesItsOwnIdentityAndEvidenceOnRetry`, `LateRefusalRequiresFreshMatchingRead` and `PendingCompetitionRequiresFreshAuthorityBeforeRetry` checked retry, navigation and stale restrictions. |
| F11–14, F16, F45–47 | Contract schema, serialized requests, historical evidence and published slot vectors. Client `MarkNeedsReviewPostsOnlyTheClosedWorkerCommand` and `RoutingStatusReadsDeferredReviewEligibility` exercised the wire format. NSwag regeneration matched the checked-in client and SHA-256 fixture. The four decision request types now use command-specific enums. |
| F20–23, F26–29, F33–34, F36, F38 | The API and aggregate checks above include threshold restoration, stale refusal, changed resume evidence, both skip actors and reasons, post-acceptance expiry and separate annotation replay. `AssociationSdkSubmissionCannotSkipGatewayProofBinding` checked denial with and without forged fields. The interrupted inline decision and `SpecializedDifferentCallerShouldReconcileLaterValidQueueItemAndAcknowledgeOnlyThatItem` exercised durable recovery. |
| F24–25, F37, Q28–30, Q35 | `AssociationPendingCompetitionAllowsRetryOnlyAfterRelease`, `AssociationCompetitionReauthorizesTheWinningReviewSet` and `AssociationRationaleChangeConflictsWithoutReplacingOriginalOutcome` checked both stores. Reservation competition records the conflict attempt and allows retry following a fresh authorized read. An established conflict still requires an advanced round. Receipt checks covered returned slots and omitted versus explicit zero revision. |
| F30–32, F35, F39, Q31–32 | `ConfirmationBackfillAfterResumePreservesTheCorrectionAndLatestAnnotationTarget` covered both delivery orders and a concurrent note. `ConfirmationRetryAfterNoteRepairsOnlyTheOriginalMembership` compared both Projects. The routing scope, corrected annotation, initial decision and machine query cases checked suppressed alternatives, destination evidence, immutable audit links, digest bindings and the revision-three slot. |

The final focused Release package-mode run passed **3,191 tests with zero failures and zero skips**. Server passed 1,505 class-filtered tests and 79 separate API tests, Contracts 642, Client 156, UI 740, live Kestrel/Chromium 27, Architecture 40, A13 owner refusal one and native projection isolation one. The browser checks included the grid layout. After correcting two membership assertions to compare persisted values, the source-mapped Debug association rerun passed all 237 cases. Debug Contracts and Client also passed. Logs and commands are in `.artifacts/story28-iv/`, including `association-final.log`, `api-final.log` and `Server.Tests-check-debug.log`. `git diff --check` passed.

The independent repeat passed 2,383 focused checks with zero failures and skips. All ten matrix rows were matched to completed tests in both sets of logs. See `.artifacts/story28-validation-FOTO9PPf/iteration4/` for the individual commands and summaries.

The same FrontComposer qualification guard at `Directory.Build.targets(95,5)` blocked `aspire run --non-interactive` and the four source-mapped Debug builds for UI, UI E2E, Architecture and Integration listed above. The selected EventStore version is 7.0.1. No dependency pins or production gates changed. The story remains in review pending CI and release qualification.

### Review iteration 5 verification

The Release package-mode Server run passed 222 focused cases. The overlapping source-mapped Debug repeat passed 288 cases, including 66 association API cases. Both runs had zero failures and skips. The Debug repeat included all ten cases that had failed in the first wider Debug selection because their synthetic submissions defaulted to API origin. The fixtures now explicitly submit confidential human actions from the UI. Logs are in `.artifacts/story28-q36-q39/` as `updated-release.log`, `updated-tests.log`, `amended-build.log` and `amended.log`. `git diff --check` passed. `aspire run --non-interactive` remains blocked at FrontComposer `Directory.Build.targets(95,5)` because EventStore 7.0.1 lacks qualification. Success paths used controlled commits. A6 and A13 remain closed.

| Findings | Passing checks |
|---|---|
| Q36 | `HandleAssociationCorrectionShouldSupersedePriorDecisionWithoutMutatingHistory` passed the emitted JSON through the domain projection and routing scope reader. The corrected view retained only the destination candidate and its confidence, reasons and evidence. |
| Q37 | `ConcurrentFirstSavesKeepCorrectionAndConfirmationForLaterAnnotation` exercised both save orders and a conditional write collision. A subsequent note retained the correction and linked confirmation. `ConfirmationBackfillAfterResumePreservesTheCorrectionAndLatestAnnotationTarget` covered the earlier resume and note race. |
| Q38 | `AssociationCompetitionReauthorizesTheWinningReviewSet`, `AssociationReplayRequiresVerifiedScopeEvenForAnEmptyReview` and `AssociationRecoveredReceiptAndStoredIdentityRetainTheReviewScope` checked both stores, permission loss and restoration, missing and empty scope, queued recovery and identity repair. Coverage includes reject, defer, resume and standalone annotation. |
| Q39 | `AssociationReceiptValidatesCommittedDispositionAndAuthorizesCompetition` verified a neutral refusal without a conflict attempt for a reused command ID and an audited conflict for a distinct ID. |

The independent repeat passed 2,403 focused checks with zero failures and skips across all ten matrix rows. Debug covered 796 Server, 642 Contracts and 156 Client cases. Release package mode covered 740 UI, 27 Kestrel/Chromium, 40 Architecture and two integration cases. Logs and commands are in `.artifacts/story28-validation-FOTO9PPf/`. The same four source-mapped Debug projects hit the FrontComposer qualification guard.

### Review iteration 6 verification

The final source-mapped Debug Server build passed with zero warnings or errors. The affected selection passed 1,766 cases with zero failures or skips, including all 19 Q40–Q45 cases. The disposable workspace used the Debug build command above with `/nr:false`, then `dotnet tests/Hexalith.ChatBot.Server.Tests/bin/Debug/net11.0/Hexalith.ChatBot.Server.Tests.dll -reporter verbose -class '*CommandGatewayTests' -class '*Association*' -class '*TrustedAuthority*' -class '*LifecycleStateModelTests' -class '*Admission*'`. Logs are in `.artifacts/story28-q40-q45/final-build.log` and `.artifacts/story28-q40-q45/final.log`. `git diff --check` passed.

The Release package-mode Server checks passed 354 cases with zero failures or skips in disposable `run-with-temp` workspaces. The build used `dotnet build tests/Hexalith.ChatBot.Server.Tests/Hexalith.ChatBot.Server.Tests.csproj --configuration Release -p:UseHexalithProjectReferences=false -m:1 /nr:false`. The built test assembly ran 248 cases with `-class '*Association*'` and 106 with `-method '*CommandGatewayTests.Association*' -method '*InMemoryConcurrentIdenticalCallerClaimAfterExpiryMustReplayWinningDomainOutcome'`. The logs are in `.artifacts/story28-q40-q45/` as `release-final-build.log`, `release-association.log` and `release-gateway.log`.

| Findings | Passing checks |
|---|---|
| Q40–Q41 | `AssociationReplayChecksOriginalCommandBeforeClaimingDelivery` verified both stores with read access retained, the winning Project command grant revoked and then restored. Rejected requests left one identity, one outcome and one dispatch. A failed Dapr identity write also preserved the winner and allowed a later retry. The recovery and concurrent identity tests passed. |
| Q42 | `AssociationSkipCompetitionRequiresDistinctHumanDeliveries` verified an audited conflict for a second human reviewer and neutral refusals for a worker winner and a reused command ID in both stores. |
| Q43 | `ConcurrentFirstSavesPreserveOnlyCompatibleScoringOperation` verified both save orders, a conditional write collision, incompatible intake, capture and retention, and preservation of an existing operation, decision links and cursor. |
| Q44 | `HandleAssociationCorrectionShouldSupersedePriorDecisionWithoutMutatingHistory` used emitted correction JSON to check both Projects’ review history and exact actor matching on redelivery. `HandlerShouldProjectCorrectionSupersessionLinksAndCorrectedStatus` covered historical actor fields. |
| Q45 | `ReplayedCorrectionAllowsAnotherUnscoredDestinationWithoutRestoringAlternatives` verified two unscored moves after replay, stale cursor and unrelated fingerprint refusal, immutable scoring and suppression of the other candidate. |

`aspire run --non-interactive` failed at FrontComposer `Directory.Build.targets(95,5)` because EventStore 7.0.1 lacks qualification. `aspire describe` found no running AppHost. A6 and A13 remain closed. Successful decisions used controlled fixtures.

The independent verification passed 2,421 checks with no failures or skips. All ten matrix rows matched completed test cases. Debug covered 814 Server, 642 Contracts and 156 Client cases. Release package mode covered 740 UI, 27 Kestrel/Chromium, 40 Architecture and two integration cases. The FrontComposer guard also blocked source-mapped Debug builds of UI, UI E2E, Architecture and Integration. Commands and results are in `.artifacts/story28-validation-0VlpCLgQ/`.

### Review iteration 7 verification

The source-mapped Debug Server build passed with zero warnings and errors. The affected selection passed 1,883 cases with no failures or skips after restoring omission of absent delay fields on historical publications. The disposable workspace used the Debug build command above with `/nr:false` and `MinVerVersionOverride=1.0.0`, then `dotnet tests/Hexalith.ChatBot.Server.Tests/bin/Debug/net11.0/Hexalith.ChatBot.Server.Tests.dll -reporter verbose -class '*CommandGatewayTests' -class '*Association*' -class '*TrustedAuthority*' -class '*LifecycleStateModelTests' -class '*Admission*' -class '*ProjectConversation*' -class '*CoarseIdempotency*'`. Logs are in `.artifacts/story28-q46-q50/verified-build.log` and `verified.log`. `git diff --check` passed.

The Release package-mode Server build passed with zero warnings and errors. The affected selection passed 229 cases with no failures or skips, including the 22 cases below and both historical correction replay cases in `CanonicalFoldPreservesDecisionHistoryAcrossCorrectionAndProgress`. The disposable workspace used `run-with-temp`, `MinVerVersionOverride=1.0.0 dotnet build tests/Hexalith.ChatBot.Server.Tests/Hexalith.ChatBot.Server.Tests.csproj --configuration Release -p:UseHexalithProjectReferences=false -m:1 /nr:false` and `dotnet tests/Hexalith.ChatBot.Server.Tests/bin/Release/net11.0/Hexalith.ChatBot.Server.Tests.dll -reporter verbose -method '*CommandGatewayTests.Association*' -method '*AssociationProjectionTests.*' -method '*AssociationAggregateTests.*'`. Logs are in `.artifacts/story28-q46-q50/release-build.log` and `release.log`.

| Findings | Passing checks |
|---|---|
| Q46 | `HandleAssociationCorrectionShouldSupersedePriorDecisionWithoutMutatingHistory` verified both stored Project item types after repeated delivery of the emitted correction, the destination references and confidence, prior-only historical responses split across pages and retained review history. |
| Q47 | `HandlerCarriesOnlyCompatibleDecisionAndScoringLinksInEitherOrder` checked both orders for nine source and capture combinations. The concurrent first-save and annotation tests also passed. |
| Q48 | `AssociationRationaleReplaysCanonicalUnicodeAcrossDeliveryIds` verified composed and decomposed text in either order with original and fresh command IDs on both stores. It compared the stored digest with the historical NFC encoding. The changed-rationale conflict tests passed. |
| Q49 | `AssociationCorrectionReservesEachRevisionAndReplaysEarlierWinner` checked two revisions, same-round competition and earlier retries on both stores. `AssociationCorrectionKeepsHistoricalActorReservationAndUsesItsAuditedRevision` verified original replay, older generation proof and modern replay after audit history expiry. A differing command under a legacy key remains blocked when the prior generation cannot be established. |
| Q50 | `SparsePropagationRetryAfterNoteRepairsOnlyTheMatchingProjectTransition` verified emitted start, successful and failed store acknowledgements, delay and completion. Both Projects retained the transition revision and identities while the annotation advanced only the cursor. Mismatches and superseded deliveries did not repair Project rows. |

`aspire run --non-interactive` failed at FrontComposer `Directory.Build.targets(95,5)` because EventStore 7.0.1 lacks qualification. `aspire describe` found no running AppHost. A6 and A13 remain closed. Success paths used controlled fixtures.

Before the final Quick review, the independent run passed 2,442 checks with zero failures or skips. All ten matrix rows matched completed test cases. Debug covered 835 Server, 642 Contracts and 156 Client cases. Release package mode covered 740 UI, 27 Kestrel/Chromium, 40 Architecture and two integration cases. The FrontComposer qualification guard blocked Debug builds of UI, UI E2E, Architecture and Integration. Commands and results are in `.artifacts/story28-validation-k4GrjzUR/earlier-7WU3/`. The tested source and test files matched the working tree and `git diff --check` passed.

### Final verification after Q51–Q53

The three Quick review patches passed all 16 focused Release checks in `.artifacts/story28-q46-q50/review1.log`. The expanded correction history test checks off-page participant and attachment redaction, unrelated rows and authorized destination data. The routing query test verifies access after A to B to C using only B and C grants. Three legacy reservation tests cover the interrupted primary, interrupted primary plus receipt and an active dispatch that must remain blocked.

The independent repeat passed 2,445 checks with zero failures or skips. All ten matrix rows had passing tests. Debug covered 838 Server, 642 Contracts and 156 Client cases. Release package mode covered 740 UI, 27 Kestrel/Chromium, 40 Architecture and two integration cases. The qualification blocker above still applies. The tested files matched the working tree and `git diff --check` passed. Commands and results are in `.artifacts/story28-validation-k4GrjzUR/`. A6 and A13 remain closed. The story stays in review pending CI and release evidence.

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

### 2026-12-19 (Groups 2 and 3, `82af742a..3305e207`)

**Code review complete.** 2 `decision-needed`, 49 `patch`, 5 `defer`, 15 rejected.

Reviewed 39 files in Contracts, Client, UI and records, then 23 Server test files and 14 remaining test files and fixtures. No Tools files changed. Finding numbers below are local to this review. All four lenses ran for each group. The serializer probe reproduced the unexpected null Mark field and multiline normalization. The generated client checksum matched. This review adds no release or live qualification.

**Decisions resolved.** The maintainer selected option 2 for both decisions. At triage, 51 patches remained open, with five pre-existing deferrals and 15 rejected findings. Review iteration 4 addressed the 51 patches.

- [x] [Review][Patch] [F3][high] Require explicit confirmation to discard an unsent inline draft before submitting a reference-only annotation. Preserve the draft on cancel. [src/Hexalith.ChatBot.UI/Components/Governed/ChatBotAssociationReviewActions.razor:18]
- [x] [Review][Patch] [F5][medium] After a late canonical-execution refusal, allow another action on a fresh authorized read of the same association, intake and revision, even if the receipt remains uncertain. Preserve any earlier reject-only restriction. [src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationDecisionSubmitFailedAction.cs:10]

#### Group 2 — Contracts, Client, UI and records

- [x] [Review][Patch] [F6][medium] Restore the stale round’s reject-only restriction after a late definitive refusal of the attempted rejection. [src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationReviewReducers.cs:21]
- [x] [Review][Patch] [F8][medium] Disable editable decision fields and rationale while the submitted values are in flight. [src/Hexalith.ChatBot.UI/Components/Pages/AssociationReview.razor:222]
- [x] [Review][Patch] [F9][medium] Offer the optional note whenever rejection is allowed, including after a stale same-round refresh. [src/Hexalith.ChatBot.UI/Components/Governed/ChatBotAssociationReviewActions.razor:18]
- [x] [Review][Patch] [F11][medium] Omit decisionNote on the Newtonsoft Mark request and verify the actual serialized payload against the closed schema. [src/Hexalith.ChatBot.Contracts/Commands/MarkEmailAssociationNeedsReview.cs:14]
- [x] [Review][Patch] [F12][medium] Constrain each kind-bearing command in OpenAPI to its accepted literal. Keep the broader enum for outcomes. [src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml:8703]
- [x] [Review][Patch] [F13][medium] Document the exact v1 slot derivation and a reference example for independent OpenAPI consumers. [src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml:5027]
- [x] [Review][Patch] [F14][medium] Preserve the nine-argument evidence constructor and deconstructor by moving optional retention to an init property. Check historical serialization. [src/Hexalith.ChatBot.Contracts/Commands/AssociationEvidenceReference.cs:15]
- [x] [Review][Patch] [F15][medium] Keep valid supplementary inputs when reopening the same action after a transient failure on the same unconsumed round. Clear on route or round change. [src/Hexalith.ChatBot.UI/Components/Pages/AssociationReview.razor:644]
- [x] [Review][Patch] [F16][medium] Pin independently recorded decision-slot literals at revision zero and a positive revision. [src/Hexalith.ChatBot.Contracts/Identities/AssociationDecisionSlot.cs:12]
- [x] [Review][Patch] [F17][medium] Select the second of two Projects with distinct fingerprints and a separate source digest. Verify its displayed identity and both submitted commands. [src/Hexalith.ChatBot.UI/Services/AssociationReviewService.cs:206]
- [x] [Review][Patch] [F18][medium] Explicitly select incomplete and mixed fresh/stale evidence. Assert stale refusal and zero submissions. [src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationReviewActionPolicy.cs:41]
- [x] [Review][Patch] [F19][medium] Exercise the annotation form from a routed terminal status and verify its envelope, reference, revision and slot. [src/Hexalith.ChatBot.UI/Services/AssociationReviewService.cs:92]
- [x] [Review][Patch] [F20][medium] Assert correct-request and retryable false on the redacted stale-evidence HTTP response. [src/Hexalith.ChatBot.Contracts/Messages/ChatBotMessageCatalog.cs:254]
- [x] [Review][Patch] [F55][low] Explain reserved identifier restrictions in English and French when a token passes the character and length checks. [src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationDecisionInputs.cs:51]

#### Group 3a — Server tests

- [x] [Review][Patch] [F21][medium] Feed the same threshold-free historical event to the reader and aggregate. Verify confirmation needs restored policy. [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.cs:1466]
- [x] [Review][Patch] [F22][medium] Replay the emitted inline annotation through the projection. Check the advanced cursor, stable membership and ingestion revision. [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.cs:1646]
- [x] [Review][Patch] [F23][medium] Exercise interrupted decision recovery and queued replay after service replacement, including an inline note and no redispatch. [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.DurableRecovery.cs:215]
- [x] [Review][Patch] [F24][medium] Overlap submissions by two reviewers with distinct command IDs for the same slot. Check one dispatch, one winner and the losing attempt in both stores. [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.cs:5183]
- [x] [Review][Patch] [F25][medium] Return wrong-slot and missing-slot receipts for valid lookups and verify refusal without replay, disclosure or dispatch. [tests/Hexalith.ChatBot.Server.Tests/Gateway/SyntheticCommittedReceiptReader.cs:15]
- [x] [Review][Patch] [F26][medium] Exercise an unmarked SDK decision with no forged fields. Require denial before reservation and proof binding. [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.cs:4998]
- [x] [Review][Patch] [F27][medium] Verify accepted SDK and external-effect flags on the successful post-acceptance expiry path. Separate the pre-dispatch refusal case. [tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AcceptedCommandDispatcherTests.CanonicalTargets.cs:127]
- [x] [Review][Patch] [F28][medium] Use per-operation typed payloads in canonical target tests instead of a union of unrelated fields. [tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AcceptedCommandDispatcherTests.cs:2389]
- [x] [Review][Patch] [F29][medium] Give deliveries and slots distinct IDs in aggregate fixtures. Prove an annotation cannot target the slot alone. [tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:596]
- [x] [Review][Patch] [F30][medium] Compare both prior and destination Project membership after replay of a superseded confirmation. [tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:712]
- [x] [Review][Patch] [F31][medium] Use independent initial Mark and Skip fixtures. Verify the absence of skip proof on Mark and a linked successor for Skip. [tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:884]
- [x] [Review][Patch] [F32][medium] Use distinct valid digests for every audit binding and assert each projected value independently. [tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:1002]
- [x] [Review][Patch] [F33][medium] Cross both authorized actors with both skip reasons and verify cross-tenant proof refusal for each. [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.cs:1245]
- [x] [Review][Patch] [F34][medium] Replay an emitted note from a later reviewer. Assert author, time, correlation, retention, redaction and immutable original decision. [tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:150]
- [x] [Review][Patch] [F35][medium] Project the exact revision-three confirmation used in the machine-query history, including its matching expected revision and slot. [tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:915]
- [x] [Review][Patch] [F36][medium] Derive resume eligibility from a serialized deferred event through projection and the authorized query. [tests/Hexalith.ChatBot.Server.Tests/ServerBootstrapApiTests.cs:2093]
- [x] [Review][Patch] [F37][medium] Change only the rationale on a fresh delivery through coarse idempotency. Require conflict, one dispatch and the original outcome. [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.cs:5104]
- [x] [Review][Patch] [F38][medium] Return a changed but available candidate set on resume. Require stale refusal and unchanged deferral and reservation counts. [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.cs:1303]
- [x] [Review][Patch] [F39][medium] Test a valid annotation against a missing prior fingerprint separately from an invalid incoming digest. [tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:866]

#### Group 3b — Remaining tests and fixtures

- [x] [Review][Patch] [F40][medium] Exercise a genuine late 409 Conflict while away and after returning. Assert no automatic reload of the obsolete route. [tests/Hexalith.ChatBot.UI.Tests/AssociationReviewEffectsTests.cs:300]
- [x] [Review][Patch] [F41][medium] Keep submission pending across browser navigation. Check late results cannot transfer receipts or drafts. [tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:187]
- [x] [Review][Patch] [F42][medium] Check the stored selection ID after refusal and prevent stale reselection on an advanced round. [tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStateTests.cs:26]
- [x] [Review][Patch] [F43][medium] Supply complete disposition inputs in invalid-lifecycle cases and assert the specific refusal before dispatch. [tests/Hexalith.ChatBot.UI.Tests/AssociationReviewServiceTests.cs:85]
- [x] [Review][Patch] [F44][medium] Require two submissions and compare both captured retry payloads independently. [tests/Hexalith.ChatBot.UI.Tests/AssociationReviewServiceTests.cs:104]
- [x] [Review][Patch] [F45][medium] Check the complete required fields of each schema, especially sourceVersion and evidence fingerprints. [tests/Hexalith.ChatBot.Contracts.Tests/AssociationContractTests.cs:386]
- [x] [Review][Patch] [F46][medium] Check forbidden caller authority fields in OpenAPI properties and serialized commands alongside CLR names. [tests/Hexalith.ChatBot.Contracts.Tests/AssociationContractTests.cs:402]
- [x] [Review][Patch] [F47][medium] Deserialize an actual routing response through the generated client and verify eligibility, envelope and evidence fields. [tests/Hexalith.ChatBot.Client.Tests/ClientGenerationTests.cs:815]
- [x] [Review][Patch] [F48][medium] Place foreign receipt markers in typed problem metadata and check the rendered markup and accessible descriptions. [tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:254]
- [x] [Review][Patch] [F49][medium] Assert exact defer and resume slots and the deferral source fingerprint in the browser fixture. [tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:121]
- [x] [Review][Patch] [F50][medium] Verify valid-envelope annotations still honor authorization, policy and audit denial. [tests/Hexalith.ChatBot.UI.Tests/AssociationReviewRenderingTests.cs:65]
- [x] [Review][Patch] [F51][medium] Cover immediate projected evidence revocation while the panel is mounted in addition to lagging refresh. [tests/Hexalith.ChatBot.UI.E2E.Tests/RealRenderAssociationEvidenceE2ETests.cs:59]
- [x] [Review][Patch] [F52][medium] Advance the browser fixture by both events when deferral has an inline note. Verify resume uses the resulting cursor. [tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:35]
- [x] [Review][Patch] [F53][medium] Submit a rejection with rationale after stale recovery and verify the actual command, with no attachment. [tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:304]
- [x] [Review][Patch] [F54][medium] Keep a lagging Received read with positive capture version hidden after skip. Release on projected Skipped. [tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStateTests.cs:194]
- [x] [Review][Patch] [F56][low] Assert that the post-acceptance refresh actually ran and the pending projection guard survived its timeout. [tests/Hexalith.ChatBot.UI.Tests/AssociationReviewServiceTests.cs:59]

#### Pre-existing issues

- [x] [Review][Defer] [F1][high] Authority denial leaves evidence visible [src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationReviewReducers.cs:307] — deferred: The baseline submission-failure reducer already retained the review after access denial. UI maintainers should require a fresh authorized read and verify that denial hides the snapshot.
- [x] [Review][Defer] [F2][high] Same-item re-entry uses cached authority [src/Hexalith.ChatBot.UI/Components/Pages/AssociationReview.razor:370] — deferred: The baseline already skipped same-ID loads and kept circuit state on disposal. UI maintainers should verify re-entry through an unrelated page clears all private state and reauthorizes.
- [x] [Review][Defer] [F4][medium] Timeout leaves the active round open [src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationReviewReducers.cs:307] — deferred: The baseline already reopened the active review after transport failure. UI maintainers should reconcile uncertain dispatch outcomes before allowing a new disposition.
- [x] [Review][Defer] [F7][medium] Two queued confirmations dispatch twice [src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationReviewEffects.cs:90] — deferred: The baseline effect already ignored duplicate submissions. UI maintainers should prove rapid double activation produces one request and one result.
- [x] [Review][Defer] [F10][medium] Canonical note differs from submitted text [src/Hexalith.ChatBot.UI/Services/AssociationReviewService.cs:313] — deferred: The baseline UI preserved line breaks while the aggregate collapsed whitespace. Contracts and UI maintainers should agree on canonical whitespace and test a multiline rationale through replay.

#### Rejected

- `R7` (`false`, `blind-hunter`) Missing mailbox status releases guard [src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationReviewReducers.cs:388] — The authorized human query supplies a mailbox status or fails. Only machine reads intentionally omit the context. No human advanced response without it was established.
- `R16` (`false`, `blind-hunter`) Built versus review lifecycle [_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-record-association-decisions-evidence-and-human-rationale-plan.md:6] — BMAD status maps built to review. The completion record explicitly limits approval to the earlier commit and withholds qualification.
- `R35` (`false`, `intent-alignment`) Annotation scope limited to association references [src/Hexalith.ChatBot.Contracts/Commands/AddWorkflowResolutionAnnotation.cs:12] — The approved plan limits this slice to association decisions. Standalone free text and automatic-envelope targets already have named owners.
- `R36` (`false`, `intent-alignment`) Received discovery and skip successors not live [_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-record-association-decisions-evidence-and-human-rationale-plan.md:72] — Discovery and successor execution are assigned to Stories 2.9 and 2.13. Their absence is deliberate and recorded.
- `R37` (`false`, `intent-alignment`) Proof spans separate surfaces [_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/story-record-association-decisions-evidence-and-human-rationale-plan.md:35] — The agreed grouping separates server and tests. Group 2 alone was never intended to prove atomic persistence.
- `R53` (`false`, `intent-alignment`) Controlled commit has no durable atomicity proof [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.cs:6190] — The frozen plan explicitly requires synthetic commits and keeps the owner execution gate closed. No durable live proof is claimed.
- `R54` (`false`, `intent-alignment`) Skip stops at reserved successor [tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:674] — Story 2.13 owns successor execution. The aggregate verifies the reserved identity and immutability required here.
- `R57` (`false`, `intent-alignment`) Annotations exclude automatic routing [tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:988] — Automatic-envelope annotation is already deferred to the association maintainers and does not belong to this implementation.
- `R58` (`false`, `intent-alignment`) Visibility lies beyond server assertions [tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.cs:1209] — This chunk is limited to server tests. Human action exposure is assessed separately in Group 3b.
- `R86` (`false`, `intent-alignment`) Resume fixture supplies eligibility [tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:29] — The reviewer eligibility flag is supplied by design in this UI test. Eligibility itself is tested separately in the authorized query.
- `R88` (`false`, `intent-alignment`) Independent clients only prove slot identity [tests/Hexalith.ChatBot.UI.Tests/AssociationReviewServiceTests.cs:119] — The test explicitly checks slot identity. Simultaneous arbitration is covered as a separate server gap.
- `R90` (`false`, `intent-alignment`) Post-acceptance redaction differs from refusal [tests/Hexalith.ChatBot.UI.E2E.Tests/RealRenderAssociationEvidenceE2ETests.cs:70] — The panel test is explicitly about post-acceptance redaction. Separate stale refusal tests address the pre-commit behavior.
- `R91` (`false`, `intent-alignment`) Skip and annotation use supplied models [tests/Hexalith.ChatBot.UI.Tests/AssociationReviewServiceTests.cs:160] — The service layer consumes supplied models. Discovery and successor execution are assigned elsewhere and the gateway verifies independent proof.
- `R92` (`false`, `intent-alignment`) Human surface tests only establish UI exposure [tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:176] — Human UI tests are not evidence of machine behavior. The current CLI and MCP adapters declare no Mark operation and the server tests both actor classes.
- `R93` (`false`, `intent-alignment`) Retention serialization has limited scope [tests/Hexalith.ChatBot.Contracts.Tests/AssociationContractTests.cs:22] — The serialization test is for historical digest compatibility. Aggregate and projection tests separately verify evidence metadata.


### 2026-12-19 (Group 1 — Server Production: Gateway, Auth, Audit, Lifecycle, Routing & Adapters)

> **Code review complete.** 2 `decision-needed`, 19 `patch`, 2 `defer`, 15 rejected.
> **Decisions resolved (2026-12-19):** 0 `decision-needed`, 21 `patch` (19 initial + `F4`, `F7`), 2 `defer`, 15 rejected.

Remaining follow-up review groups: Group 2 — Server production (Association, Operations, Projections & Queries); Group 3 — Contracts, Client, Schema & UI production; Group 4 — Server tests (Gateway, Auth/Fixtures, Audit, Lifecycle, Routing & Adapters); Group 5 — Server tests (Operations & Projections); Group 6 — Contracts, Client, UI, E2E & Architecture tests; Group 7 — Planning, Metadata & Repo config.

- [ ] [Review][Patch] [F4][high] BindDecisionAsync ignores conversation ambiguity changes on zero-candidate ResumeEmailAssociationReview [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1367-1396] — Option 1: always check `source.OwnerConversationAmbiguous is { } ownerAmbiguous && ownerAmbiguous != result.OwnerConversationAmbiguous` on `ResumeEmailAssociationReview` even when `candidates.Length == 0`, while keeping `candidates.Length > 0` only on the legacy `ConversationAmbiguous != ConflictingDeterministicEvidence` clause.
- [ ] [Review][Patch] [F7][medium] Pending conflicts on Reject/Defer/Resume/Annotation bypass conflict-attempt auditing [src/Hexalith.ChatBot.Server/Gateway/CommandGateway.cs:264-274, src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:686-695] — Option 1: when `stored.Pending` is `true` and `projects is null` on `Reject`/`Defer`/`Resume`/`Annotation`, allow `sameActor` to proceed to `DecisionConflictAsync(..., pending: true)` while keeping cross-actor pending overlap neutral and unaudited until dispatch verifies project scope.
- [ ] [Review][Patch] [F1][high] Reconciled outcomes for Reject/Defer/Resume/Annotation permanently lose VerifiedDecisionProjects [src/Hexalith.ChatBot.Server/Gateway/CommandGateway.cs:264-322]
- [ ] [Review][Patch] [F2][high] DaprCoarseIdempotencyStore.DomainDecisionAsync stalls in RecoveryPending when identity DomainReservation is null [src/Hexalith.ChatBot.Server/Gateway/Idempotency/DaprCoarseIdempotencyStore.cs:854-866]
- [ ] [Review][Patch] [F3][high] CanDiscloseDecisionAsync skips ChatBot operation authority check for differing OriginalCommandType [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:685-697]
- [ ] [Review][Patch] [F5][high] ProjectsProjectDirectory leaves OwnerConversationAmbiguous false on malformed SingleCandidate responses [src/Hexalith.ChatBot.Server/Adapters/Projects/ProjectsProjectDirectory.cs:121-126]
- [ ] [Review][Patch] [F6][high] BindDecisionAsync permanently blocks AddWorkflowResolutionAnnotation after tenant policy updates [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1343]
- [ ] [Review][Patch] [F8][medium] CoarseIdempotencyDecision.FromOriginal strips original metadata on same-actor cross-revision or cross-association CommandId reuse [src/Hexalith.ChatBot.Server/Gateway/Idempotency/CoarseIdempotencyDecision.cs:36-42]
- [ ] [Review][Patch] [F10][medium] BindDecisionAsync drops the fetched owner proof before attempt recording on stale-revision refusals [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1403-1435]
- [ ] [Review][Patch] [F11][medium] CommandSubmissionLifecycleTransitionGuard collapses Corrected/Correcting/CorrectionDelayed to unchanged->unchanged for AddWorkflowResolutionAnnotation [src/Hexalith.ChatBot.Server/Lifecycle/StateModel/CommandSubmissionLifecycleTransitionGuard.cs:40-47]
- [ ] [Review][Patch] [F12][medium] Time-independent decision contract checks are deferred until dispatch [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:329-347]
- [ ] [Review][Patch] [F13][medium] Unmapped ProjectId/ProjectRefs properties on non-confirm association decisions are harvested into ReceiptScope and VerifiedDecisionProjects [src/Hexalith.ChatBot.Server/Authorization/ChatBotRequestAuthorizer.cs:411-445]
- [ ] [Review][Patch] [F14][medium] ClaimReplayIdentityAsync DAPR write is not guarded against authority lapse [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:558-573]
- [ ] [Review][Patch] [F15][medium] DaprCoarseIdempotencyStore.IsEarlierCorrection blocks successor-association corrections against a legacy correction on a different AssociationId [src/Hexalith.ChatBot.Server/Gateway/Idempotency/DaprCoarseIdempotencyStore.cs:734-750]
- [ ] [Review][Patch] [F17][medium] AuditEnvelopeFactory emits empty-value refs on unsafe tokens and omits decision refs on PascalCase JSON keys [src/Hexalith.ChatBot.Server/Audit/AuditEnvelopeFactory.cs:1223-1244]
- [ ] [Review][Patch] [F18][medium] CoarseIdempotencyCanonicalizer preserveTypedEncoding raw-string preservation for DateTimeOffset (+00:00) is unverified [src/Hexalith.ChatBot.Server/Gateway/Idempotency/CoarseIdempotencyCanonicalizer.cs:54-60]
- [ ] [Review][Patch] [F19][medium] AcceptedCommandDispatcher.BindDecisionAsync owner-ambiguity drift and rule-only narrowedToThread checks are unverified [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1389-1394]
- [ ] [Review][Patch] [F20][medium] AcceptedCommandDispatcher.BindDecisionAsync post-lookup policy and authority TOCTOU rechecks are unverified [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1436-1449]
- [ ] [Review][Patch] [F21][medium] ChatBotCommandAdmissionPipeline re-authorization loop after losing a deferred ClaimReplayIdentityAsync race is unverified [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:554-572]
- [ ] [Review][Patch] [F22][medium] DaprCoarseIdempotencyStore same-instance _pendingOutcomes recovery preserving VerifiedDecisionProjects is unverified [src/Hexalith.ChatBot.Server/Gateway/Idempotency/DaprCoarseIdempotencyStore.cs:835-840]
- [ ] [Review][Patch] [F23][medium] ChatBotAuthorityCatalog RequiresHuman: true rejection of over-scoped ServiceClientGrant entries for human-only association commands is unverified [src/Hexalith.ChatBot.Server/Authorization/ChatBotAuthorityCatalog.cs:24-49]
- [x] [Review][Defer] [F9][medium] ChatBotAttemptRecorder drops "system" actor class and non-human verified decision slots to "unavailable" [src/Hexalith.ChatBot.Server/Audit/ChatBotAttemptRecorder.cs:44,75] — deferred: Pre-existing shared behavior untouched by this diff; line 44 was explicitly left untouched per 2026-12-18 F46 and line 75 is already tracked under deferred item F59 in deferred-work.md.
- [x] [Review][Defer] [F16][medium] CallerFingerprint raw-JSON hashing mismatches typed CanonicalEquivalenceHash on equivalent same-ID retries [src/Hexalith.ChatBot.Server/Gateway/Idempotency/CoarseIdempotencyComposer.cs:11-26] — deferred: Pre-existing behavior in ComposeCommandExecutionRecord across all 13 command families; changing CallerFingerprint affects persisted caller-identity fingerprints and belongs to gateway idempotency maintainers.

#### Rejected (Group 1 — 2026-12-19)

- `R4` (`false`, `blind-hunter`) Cross-actor conflict disclosure and auditing for worker-initiated Revision-0 dispositions [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:675-676] — Intentional design per plan Iteration 6 / Q42: cross-reviewer conflict disclosure is restricted to authorized human UI reviewers while keeping worker refusals neutral.
- `R7` (`false`, `blind-hunter`) BindDecisionAsync overwrites ValidateAtomicParticipationAsync refusal codes with AuditUnavailable [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs:1451-1453] — Intentional behavior matching BindScoreAsync and verified by CommandGatewayAdmissionApiE2ETests.cs:1611-1616; AdmitAsync already enforces the earlier CanonicalExecutionUnavailable gate.
- `R11` (`false`, `blind-hunter`) AuditEnvelopeFactory.PostCommit does not propagate scoring.StateTransition [src/Hexalith.ChatBot.Server/Audit/AuditEnvelopeFactory.cs:53-62] — PostCommit intentionally preserves the admission transition with outcome `proposed` and `intended-routing:{scoring.Outcome}` as verified by CommandGatewayAdmissionApiE2ETests.cs:1155, 1957.
- `R13` (`false`, `blind-hunter`) AuthorizeAsync enforces eventstore:surface only for human actors [src/Hexalith.ChatBot.Server/Authorization/ChatBotRequestAuthorizer.cs:295-297] — Worker origin authority is bound via ServiceClientGrant (`grant.SurfaceOrigin == request.Origin`); `eventstore:surface == "ui"` is specifically for human actors per plan Q2.
- `R19` (`false`, `blind-hunter`) CoarseIdempotencyCanonicalizer preserveTypedEncoding disables key sorting [src/Hexalith.ChatBot.Server/Gateway/Idempotency/CoarseIdempotencyCanonicalizer.cs:29-60] — Internal opt-in parameter (`default: false`) called solely on freshly serialized typed command records (`CoarseIdempotencyComposer.cs:355`), never on raw wire JSON.
- `R20` (`false`, `blind-hunter`) ResolveCommittedReceiptAsync does not check CommandId collisions across slots [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs:762] — Committed decision receipts are keyed by `decision_slot_id` by design (AD-4, CommandGatewayAdmissionApiE2ETests.cs:1838); cross-slot CommandId identity belongs to the EventStore/identity-key layer.
- `R25` (`false`, `edge-case-hunter`) Duplicate case-variant expectedRevision bypasses expected.Length==1 [src/Hexalith.ChatBot.Server/Gateway/Admission/ChatBotAdmissionEvidenceValidator.cs:110-116] — ValidateOperationAsync line 46 rejects duplicate case-variant top-level JSON properties before TryReadDeclaredRevisions runs, and no association decision contract declares multiple Expected*Revision properties.
- `R28` (`false`, `edge-case-hunter`) Unhandled exception from _auditHistory.GetPostCommitEnvelopes during legacy Correction check [src/Hexalith.ChatBot.Server/Gateway/Idempotency/DaprCoarseIdempotencyStore.cs:734-750] — CommandGateway.SubmitAsync lines 81–87 catch exceptions from AdmitAsync and return a retryable 503 DependencyUnavailable; returning false inside IsEarlierCorrection would turn a transient outage into a permanent 409 Conflict.
- `R37` (`false`, `intent-alignment`) Domain aggregate, projections, contracts, UI/CLI/MCP, and tests absent from diff — Artifact of chunking this review to Group 1; the remaining surfaces are in Groups 2–6.
- `R38` (`false`, `intent-alignment`) ConfirmEmailProjectAssociation vs AssociateEmailToProject naming [src/Hexalith.ChatBot.Server/Gateway/Admission/ChatBotCommandAdmissionCatalog.cs] — Deliberate, plan-approved compatibility mapping.
- `R40` (`false`, `intent-alignment`) Human UI surface confinement diverges from legacy Cli and Mcp adapters [src/Hexalith.ChatBot.Server/Authorization/ChatBotRequestAuthorizer.cs:295-297] — Confining human association decisions to confidential UI is required by AGENTS.md, architecture-chatbot-2026-09-14.md, and plan Q2; Cli/Mcp are frozen legacy adapters.
- `R41` (`false`, `intent-alignment`) Stale/expired/unauthorized/inconsistent refusals collapse to AssociationStaleEvidence [src/Hexalith.ChatBot.Server/Gateway/Stages/AcceptedCommandDispatcher.cs] — BindDecisionAsync preserves distinct 403/503/400 codes for auth, outages, audit, and contract errors, and intentionally allows RejectEmailProjectAssociation to dismiss drifted candidate sets per plan Q14.
- `R42` (`false`, `intent-alignment`) ReprocessEmailAssociation left unmapped in ChatBotCommandAdmissionCatalog [src/Hexalith.ChatBot.Server/Gateway/Admission/ChatBotCommandAdmissionCatalog.cs] — Story 2.13 explicitly owns ReprocessEmailAssociation successor execution per the approved plan.
- `R43` (`false`, `intent-alignment`) Pending-reservation and unauthorized-scope contention return CanonicalExecutionUnavailable [src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs] — Explicitly required by the approved plan (Q28, Q29, Q38, Q39) for released pending reservations and existence-neutral refusals.
- `R44` (`false`, `intent-alignment`) CorrectEmailProjectAssociation idempotency key refinement beyond Story 2.8 ACs [src/Hexalith.ChatBot.Server/Gateway/Idempotency/CoarseIdempotencyComposer.cs] — Explicitly approved and included in Story 2.8 by the maintainer in Review Iteration 7 (Q49).
