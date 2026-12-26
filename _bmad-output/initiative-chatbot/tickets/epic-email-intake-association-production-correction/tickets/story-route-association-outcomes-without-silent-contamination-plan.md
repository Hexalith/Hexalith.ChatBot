---
title: Route Association Outcomes Without Silent Contamination
type: feature
ticket: 7
created: '2026-12-18'
status: done
baseline_revision: fc82e26b2a63777b257d333358ddcbad2bf08943
route: full
route_source: pinned
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context:
  - AGENTS.md
  - docs/adrs/isolated-policy-snapshots.md
  - docs/adrs/audit-two-phase.md
  - _bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R3, R4, R8, R10, R11, R16

A stale decision can put email in the wrong Project. Reuse the Story 2.5 deterministic scorer and Story 2.6 governed policy, validate the decision at commit and let authorized callers retrieve unfinished work.

## Boundaries & Constraints

**Always** Preserve A6 data protection and A13 owner execution, ingress and atomic audit refusals. Use controlled synthetic evidence for successful commits. Preserve historical replay, metadata-only responses and tenant isolation.

**Never** Enable production writes, infer authority from a projection or introduce a new association lifecycle state. Human rationale belongs to 2.8, the live review surface to 2.9 and general recovery to 2.13.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|---|
| R3, R8, R11 | Automatic decision | Received, one authorized candidate at or above T_high, complete fresh deterministic evidence, no conflict, current policy and revision | Associate only that Project. Record actor, origin, reason, operation, correlation, scorer, evidence and policy versions with canonical audit. | Refuse an incomplete commit. |
| R4, R16 | Uncertain | Below threshold, conflicting, missing or stale evidence, unresolved authorization or no match | NeedsReview without attachment. T_low affects presentation only. | Keep restricted rows private. |
| R4, R11, R16 | Unsafe | Scorer error, malformed or non-finite result, unavailable authorization dependency or unauthorized evidence | Empty public candidates and bounded review reason | Exclude raw input and suppressed Project facts from responses and telemetry. |
| R8, R16 | Commit race | Revision, policy, authority or lifecycle invalidated | Conflict, denied or degraded with separately audited actor, reason, state and correlation | Leave association and Project projections unchanged. |
| R10, R11 | Budget exceeded | Candidate generation incomplete at ten seconds | Retrievable pending review with stable operation, correlation, reason, owner and next action | Revalidate revision, policy and current authority on later completion. |
| R10, R16 | Authorized retrieval | Pending, NeedsReview, Rejected, Deferred, Failed or Skipped | Retain permitted source and evidence links with a safe next action | Respect redaction and retention. Never imply completion. |

</frozen-after-approval>

## Code Map

Under `src/Hexalith.ChatBot.Server/`, `Gateway/Stages/AssociationScoringOrchestrator.cs` resolves source and policy then calls the v3 scorer. `Operations/GovernedOperationAggregate.cs` currently assumes first version and trusts submitted eligibility flags. `Queries/AssociationRoutingStatusQueryHandler.cs` checks native scope, intake and Project grants. Keep those checks.

## Tasks & Acceptance

- [x] In `Gateway/Stages/AssociationScoringOrchestrator.cs` enforce the full budget, distinguish timeout from caller cancellation and sanitize failures. Reuse `Governance/Policy/AssociationPolicyResolver.cs` and `Association/Scoring/DeterministicAssociationScorer.cs`.
- [x] In `Gateway/Stages/AcceptedCommandDispatcher.cs` refresh owner grants including intake and rule targets through `Authorization/ChatBotRequestAuthorizer.cs`. Bind current policy and verified scoring evidence to the commit. In `Operations/GovernedOperationAggregate.cs` and `GovernedOperationState.cs` enforce expected revision, lifecycle and pending identity on initial and delayed outcomes. Bind canonical facts to events in `Association/` and record denials via `Audit/ChatBotAttemptRecorder.cs`.
- [x] Carry operation metadata through `Projections/AssociationProjectionTranslator.cs`, `AssociationProjectionHandler.cs`, `AssociationCandidateView.cs` and `Queries/ChatBotReadQueryResultMapper.cs`. Update `src/Hexalith.ChatBot.Contracts/Queries/AssociationRoutingStatus.cs` and `openapi/hexalith.chatbot.v1.yaml` compatibly. Guard Project projection eligibility.
- [x] Extend `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.cs`, `Operations/AssociationAggregateTests.cs` and `Projections/AssociationProjectionTests.cs` for the matrix, including delayed success, intervening changes, duplicate delivery and audit failure.

When stored records are replayed, the projected membership and audit facts shall match each disposition. When a production gate refuses execution, the operation shall remain unavailable.

## Implementation Notes

The pre-edit AppHost check `run-with-temp timeout --signal=INT --kill-after=10s 45s python3 .github/scripts/with-source-mapping.py aspire run --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` exited 6. FrontComposer lacks qualification for EventStore 7.0.1. Use focused verification. Use `run-with-temp` for disposable jobs, put temporary workspaces and build outputs under `$TMPDIR`, retain useful logs outside it and wait for child work to finish.

The gateway now distinguishes a delivery from the original scoring operation. A verified receipt can be replayed. A stale delivery without a receipt receives a separately audited conflict. The projection preserves an active correction's safe next action on resolved participants.

A controlled gateway test serializes and reads back the event, rebuilds association and Project views and correlates the audit. It covers the inclusive high boundary, owner ambiguity, stale and unauthorized evidence, no match, scorer errors and a revision race. The delayed test persists both review and completion and verifies authenticated status and receipt replay. These are synthetic writes only.

Both Debug builds passed after review with zero warnings. The focused runs passed 22 Contracts, 654 Server class cases and 332 Server method cases. The overlapping filters cover 788 distinct cases across the two rebuilt assemblies with no failures or skips. The nine gateway scenarios and three authorization availability and timeout cases checked serialized dispositions, projection membership and audit evidence. The two timeout paths also checked status and delayed completion. Logs are local under `.artifacts/story27-current-*.log`. `git diff --check` passed.

The existing integration assembly passed `run-with-temp dotnet tests/Hexalith.ChatBot.IntegrationTests/bin/Debug/net11.0/Hexalith.ChatBot.IntegrationTests.dll -method '*OwnerGatewayRefusesOnlyChatBotCommandsWhileAtomicExecutionIsUnavailable' -reporter verbose`. This checks unchanged A13 composition only. A6 and A13 continue to block production writes. No live persistence was exercised.

An additional SDK fixture check, `dotnet tests/Hexalith.ChatBot.Server.Tests/bin/Debug/net11.0/Hexalith.ChatBot.Server.Tests.dll -verbose -class '*ChatBotTerminalRefusalTests'`, had 30 failures among 31 tests. EventStore's startup validator at line 69 rejects the test fixture's missing workload operation requirements before route execution. No validator or SDK policy was relaxed.

Rebuilding the baseline revision in the same disposable workspace and running the same command reproduced all 30 failing case names and exception messages exactly. See `.artifacts/story27-baseline-terminal.log` and `.artifacts/story27-current-terminal.log`.

## Plan Change Log

## Review Triage Log

Quick review identified 4 high and 5 medium issues. All concern existing scoring, audit, receipt or projection paths covered by the plan.

| Finding | Verdict | Route | Evidence |
|---|---|---|---|
| Archived alternate | medium | patch | The directory can exclude a second nominated Project as archived. The scorer drops its signal but retains the exclusion, causing a digest mismatch on recomputation. |
| Contradictory exclusion | high | patch | The directory check handled Unauthorized alone. TenantMismatch and malformed exclusions can disappear during filtering. |
| Owner assignment drift | high | patch | Refreshing access grants cannot reveal changes to conversation assignment or owner ambiguity. The admitted lookup must remain valid at commit. |
| Dispatch versus commitment | high | patch | The gateway only observes SDK acceptance and its recovery path requires the dispatch reason. The stored event carries the actual disposition. |
| Rejection state | medium | patch | The revision-race fixture moves the owner head to one while the attempt reports zero. The requested operation alone cannot establish lifecycle. |
| Degraded read | medium | patch | The authorized SafeDegraded branch discards pending identity and substitutes the query correlation when the intake view falls behind. |
| Confirmation replay | medium | patch | Human confirmations carry no scoring operation ID. The equal-revision guard compared that null to an inherited identity and prevented repair. |
| Pending queue | medium | patch | The operational queue consumes the translated notification directly and otherwise defaults to human review. |
| Receipt scope | high | patch | ReceiptScope excludes supplemental grants. A terminal scoring receipt needs the refreshed intake and Project scopes when replayed. |

All nine findings were patched. Owner assignment and ambiguity are checked again within the ten-second budget. Archived alternatives remain separate from evidence for the winner. Contradictory exclusions block automatic routing. Receipt validation includes refreshed intake and Project grants. Dispatch audit preserves the proposed outcome and the event records the committed transition. Refusal evidence separates expected and observed revisions. Authorized degraded reads and the queue preserve pending actions. Replaying a confirmation can repair an incomplete projection.

### Resumed Quick review

| Finding | Verdict | Route | Evidence |
|---|---|---|---|
| Rule versus linked conversation | high | patch | The Projects adapter checks the linked Project only for thread signals. A rule for A can survive a single linked result for B unchanged. |
| Owner lookup race | high | patch | A change during the second directory call escapes the earlier policy and grant checks. Finish candidate verification before refreshing commit evidence. |
| Candidate deadline and latency | medium | patch | Commit reads currently precede final candidate verification and the latency sample omits it. Keep both lookups within the same budget and measure through verification. Even a pending write requires successful commit checks. |
| Implicit initial revision | high | patch | An absent or null expected revision produces an empty revision list. With an owner guard a stale submission can reach coarse replay before dispatch. |
| Grant references | high | patch | The refreshed request digest contains no grant versions. The scoring envelope drops the original references and omits the refreshed intake and rule grants. |
| Automatic replay | medium | patch | The status projection now exposes winner evidence and archived exclusions while the aggregate still folds empty lists. Its correction fingerprint check cannot match the recorded evidence. |
| Unrequested malformed candidate | medium | patch | A null signal list on an unrelated Project can change the disposition before the scorer filters rows by authorized claims. |

All seven findings were patched. Automatic routing now checks the owner assignment before refreshing the revision, policy and grants under the same deadline. A timeout requires independent validation before a pending disposition can be written. Initial delivery cannot substitute a positive revision for pending operation identity.

The rebuilt Debug projects passed 22 Contracts, 675 Server class and 335 Server method cases with no failures or skips. The overlapping selections cover 812 distinct cases including the Projects adapter, refreshed grant versions, stale duplicates, reassignment, both policy and grant races, a stalled revision read, delayed completion and correction after replay. The existing integration assembly passed the separate owner gateway refusal check. Local logs are under `.artifacts/story27-review-*.log`. The AppHost check above again exited 6 with the same FrontComposer qualification error. Production writes remain blocked.

## Design Notes

AD-9 excludes persisted Proposed. Treat a proposal as input while Received. Preserve worker scoring and the distinct AssociateEmailToProject reviewer command. Express pending as operation metadata on review and fence completion against intervening decisions. Use one validation path for initial and delayed scoring. Keep attempt records separate from canonical mutation evidence.

## Verification

- Run `run-with-temp python3 .github/scripts/with-source-mapping.py dotnet build tests/Hexalith.ChatBot.Server.Tests/Hexalith.ChatBot.Server.Tests.csproj --configuration Debug -m:1` and the Contracts equivalent.
- Run the built assemblies with `-class '*Association*'` and focused gateway, authority, policy refusal and ingress tests. Require zero failures and skips. Inspect serialized event, projection and audit contents and run `git diff --check`.

## Completion

- **Completed commits:** `75ccb190d265ca3b90c7aedfc6a8912a184193ac` and `82af742acf20ef37a7b37448451f6a9d3035a6d4`, verified in Release package mode on green `origin/main` `3d79847f2b5cc75b7fc91c4d07273eb568b154fe`.
- **Review status:** Closed across Quick review Pass 1 (9 findings patched) and Resumed Quick review (7 findings patched; 0 open findings, 0 deferrals).
- **Acceptance mapping:**
  - **R3, R8, R11 (Automatic high-boundary association, complete version/policy/evidence binding, canonical audit):**
    - `Hexalith.ChatBot.Server.Tests` · `CommandGatewayAdmissionApiE2ETests`: `CommandGatewayApi_ShouldScoreMailboxAssociationBeforeEventStoreSubmission`, `AssociationRoutingPersistsOnlyTheAuthorizedDisposition`, `AssociationCommitRechecksCurrentPolicyAndRuleOnlyProject`, `AssociationPreCommitAuditFailurePreventsDispatch`.
  - **R4, R16 (Ambiguous/uncertain/unsafe fail-closed routing to `NeedsReview` with empty public candidates and suppressed Project privacy):**
    - `Hexalith.ChatBot.Server.Tests` · `AssociationScoringOrchestratorTests`: `OwnerAmbiguityForcesReviewWithoutExposingUnrequestedProjects`, `ConflictingMatchesFromSourceAndMailboxSelectorsCannotAutoAssociate`, `RuleWithoutCurrentProjectsResponseCannotBeBypassedByAnotherThreadMatch`, `ScoreAsyncShouldFailClosedWhenAuthorizationEvidenceIsUnavailable`, `DependencyErrorsAndMalformedResultsBecomeEmptyMetadataOnlyReview`, `ContradictoryOwnerExclusionCannotBeHiddenByAnEligibleCandidate`, `ExcludedRowsCannotAffectPreparedPayload`, `LapsedOwnerEvidenceCannotExposeDirectoryCandidates`.
  - **R8, R10, R11, R16 (Commit races, budget-exceeded pending retrieval, authorized non-terminal/terminal status retrieval & separate attempt auditing):**
    - `Hexalith.ChatBot.Server.Tests` · `CommandGatewayAdmissionApiE2ETests`: `AssociationRevisionRefreshTimeoutRequiresIndependentPendingAdmission`, `CommandGatewayApi_ShouldPersistSourceLinkedReviewWhenAssociationAuthorizationEvidenceIsUnavailable`, `AssociationDispatchStaleRevisionAttemptIncludesObservedOwnerRevisionAndState`, `AssociationRefreshRefusesRevocationAndRecordsOnlyTheAttempt`, `AssociationScoringUsesUnavailableProductionDirectoryAndRefusesCanonicalWrite`.
    - `Hexalith.ChatBot.Server.Tests` · `AssociationScoringOrchestratorTests`: `CallerCancellationDuringCaptureCannotBecomePendingReview`, `CallerCancellationDuringOwnerRefreshCannotBecomePendingReview`, `MissingStaleOrMismatchedCaptureContextNeverInvokesTheDirectory`.
    - `Hexalith.ChatBot.Server.Tests` · `AssociationAggregateTests` & `AssociationProjectionTests`.
- **Verification evidence:**
  - Product CI (`ci.yml`, full Release package-mode `build` across all 11 ordinary test projects + `required Aspire + DAPR topology acceptance`) passed on `origin/main` `3d79847f2b5cc75b7fc91c4d07273eb568b154fe`: [run 51998899630](https://github.com/Hexalith/Hexalith.ChatBot/actions/runs/51998899630) (`success`), fulfilling the Release package-mode requirement after earlier Debug-only development runs (`812` distinct Contracts/Server cases passed on `82af742a`, 0 failed, 0 skipped).
- **Explicit scope gaps:** A6 (Story 1.6) and A13 (Story 1.8) remain open and fail closed; commits in Story 2.7 tests use controlled synthetic fixtures while production writes stay refused (`503 canonical_execution_unavailable`). Live canonical execution is owned by Story 1.12; human decision rationale (Story 2.8), live S2 UI (Story 2.9), correction (Stories 2.10–2.12), and recovery (Story 2.13) remain owned by their respective tickets. Legacy Debug fixture `ChatBotTerminalRefusalTests` is tracked separately in `_bmad-output/backlog/story-remediate-epic-2-tea-high-test-review-defects-and-debug-fixture.md`.
