---
title: 'Resolve Ambiguous Association in the Live Review Surface'
type: feature
ticket: 9
created: '2026-12-19'
status: done
baseline_revision: 04ac84c2bd4420c83cc32c51f14c8f0270275c42
route: full
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 1
context:
  - AGENTS.md
  - _bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/DESIGN.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/EXPERIENCE.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/implementation-conformance-addendum-2026-07-17.md
  - _bmad-output/initiative-chatbot/deferred-work.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R4, R5, R6, R10, R11, R12, R16, R26

**Problem:** S2 Association Review (`/association-review/{AssociationId}`) cannot load revision-zero `Received` intakes before an association stream exists, omits required context/radiogroup/comparison/freshness/escalation/E2E behaviors, and carries five Story 2.8 UI deferrals (F1, F2, F4, F7, F10).

**Approach:** Extend OpenAPI, generated Client, and `AssociationRoutingStatusQueryHandler` for human-authorized `Received` intake proof and per-reference `fresh|stale|expired` timestamps; close F1/F2/F4/F7/F10; complete S2 Fluent v5/FrontComposer UI & EN/FR parity; verify with real Kestrel + Chromium + axe-core E2E and unit/conformance suites.

## Boundaries & Constraints

**Always:** Keep A6/A13 fail-closed refusals active; route UI reads/writes solely through NSwag `IChatBotClient` (`hexalith.chatbot.v1.yaml`); enforce current tenant/intake/Project authority with existence-neutral omission parity; preserve Story 2.8 stable slots, expected revisions, and non-optimistic commits; use Fluent v5 + FrontComposer (`FcPageLayout`, `FcPageHeader`, `FcStatusBadge`, shared `FluentAccordion` with S2 candidate/decision carve-out, zero raw interactive controls or v4/FAST tokens); keep one C# top-level type per `.cs` file and central package versions only.

**Never:** Implement Stories 2.10–2.13 (correction entry/M1 signals, impact manifests/propagation, Dapr Workflow execution, `RetryMailboxIntake`/`ReprocessEmailAssociation`/quarantine workers); expose worker-only `MarkEmailAssociationNeedsReview` on UI; derive command authority from UI/projection state; weaken `MailboxAssociationContextStatus` degraded 4-key isolation or historical `AssociationEvidenceReference` digests.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|---|
| R4, R5, R10, R11, R16 | Authorized S2 load | Ambiguous `NeedsReview` with safe & suppressed candidates | Shows original message context (mailbox, conversation, thread, detected/captured time), ranked safe candidates, `auto\|ambiguous\|fail-closed` band, score, reasons, consequences, provenance, workflow state | Suppressed candidates/evidence absent from DOM, counts, ARIA, live regions, telemetry, errors |
| R5, R12 | Candidate radiogroup & comparison | >=2 safe candidates | Single named radiogroup, 1 Tab stop; arrows move focus & selection with `aria-posinset`/`aria-setsize` and count announcement without committing; desktop side-by-side comparison + sticky decision bar outside `FluentAccordion`, mobile stacking | Non-color selection/status cues |
| R5, R6 | `NeedsReview` bar & submission | Selected candidate, optional non-authoritative note | Bar accessible description repeats selected safe Project; Confirm/Reject all/Defer only in `NeedsReview`; submits Story 2.8 command (slot + revision); shows command/correlation/task/outcome without optimistic association | Invalid confirm focuses linked error summary (`aria-invalid` on affected field only), keeping selection & note |
| R6, R26 | `Deferred` & escalation | `Deferred` (`canResume` true/false) | Resume only (enabled or focusable disabled-with-reason); hides Confirm/Reject/Defer; shows responsible role & safe escalation guidance (not a lifecycle transition) | Never exposes `MarkEmailAssociationNeedsReview` |
| R6, R10, R16 | Revision-zero `Received` & `Skip` | Authorized human on `/association-review/{AssociationId}?intakeId={IntakeId}` with no association stream | `AssociationRoutingStatusQueryHandler` verifies human `MailboxAssociationContext` + `Current` capture proof (`CaptureDigest`, `SourceVersion`) and returns `Received`; UI submits revision-zero `SkipEmailAssociation` | Machine, mismatched/equal IDs, unauthorized, or non-current capture get `SafeNotFound`/`SafeDegraded`; server re-verifies command authority |
| R5, R11, R26 | In-session freshness change | Reference transitions `fresh`->`stale`->`expired` while reading | Exactly one timestamped `fresh\|stale\|expired` indicator per reference updates in place without unmounting/scroll jump/focus loss; `expired` disables affected decision with `evidence-expired`, announced once politely | Keeps focus & reading position until refresh |
| R16 | F1 authority denial & F2 re-entry | Submit returns 401/403; or leave route and re-enter same ID | F1 clears `Review`, selection, and receipt immediately; F2 clears private circuit state in `DisposeAsync` and forces a fresh authorized read on re-entry | Denied/failed load leaves zero private snapshot or draft visible |
| R6, R26 | F4 timeout & F7 double confirm | Submit times out/`DependencyDegraded`; or rapid double confirm | F4 locks round in reconciliation-required state until Refresh (preserving draft if same round remains open); F7 `Interlocked` + reducer guard emits 1 HTTP request and 1 result | Blocks blind competing disposition & duplicate commands |
| R6, R10 | F10 canonical note | Multiline/Unicode rationale submitted & replayed | Decision (Option A): `AssociationNotePolicy.TryNormalize` preserves `\n` line breaks (NFC, `\n` endings, per-line horizontal whitespace collapse, `\n` allowed while other control chars rejected, unsafe markers checked on whitespace-collapsed text); UI delegates directly so wire, hash, and replay are byte-identical | Unsafe markers across line breaks (`"Bearer\ncredential"`) and non-`\n` control chars rejected |
| R4, R26 | Empty/degraded/conflict/retry/terminal | No safe candidate, below-threshold, conflict, scorer error, stale/expired, validation, retry/quarantine, terminal | Safe catalog copy, responsible role/next action, actions enabled/disabled-with-reason/hidden; conflict reloads authoritative winner | Zero raw errors or existence leaks |

</frozen-after-approval>

## Code Map

- `src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml` + `src/Hexalith.ChatBot.Client/` -- Add optional `intakeId` query param on `/api/v1/associations/{associationId}/routing-status`, add `expired` to `AssociationEvidenceReference.freshnessState` + optional `observedAt`/`expiresAt`; regenerate `Generated/HexalithChatBotClient.g.cs` + `tests/fixtures/hexalith-chatbot-generated-client.sha256`; add optional `intakeId` to `IChatBotClient.GetAssociationRoutingStatusAsync`.
- `src/Hexalith.ChatBot.Contracts/Commands/AssociationEvidenceReference.cs`, `AssociationNotePolicy.cs` -- Init-only `[JsonIgnore(WhenWritingNull)]` `ObservedAtUtc`/`ExpiresAtUtc` (keep positional ctor unchanged); unify canonical multiline note normalization (F10).
- `src/Hexalith.ChatBot.Server/Queries/AssociationRoutingStatusQuery.cs`, `AssociationRoutingStatusQueryHandler.cs`, `Gateway/ChatBotCompatibilityEndpointExtensions.cs`, `Projections/MailboxAssociationSourceReader.cs`, `Projections/MailboxAssociationScoringCapture.cs` -- Human-only revision-zero `Received` intake fallback ONLY on verified-empty association stream (`IsAuthoritative && Head == 0 && Events.Count == 0 && NativeProof is not { Erased: true }` with `NativeSourceProofCodec.IsValid` when native proof present); carry `CapturedAtUtc` in memory on `MailboxAssociationScoringCapture` (NOT on persisted `MailboxAssociationContextView` so `v1`/`fold.v1` record equality stays untouched); reject non-authoritative/erased/corrupt reads and mismatched `intakeId`.
- `src/Hexalith.ChatBot.UI/State/AssociationReview/` (`AssociationReviewState.cs`, `AssociationReviewModel.cs`, `AssociationEvidenceModel.cs`, `AssociationReviewActionPolicy.cs`, `AssociationReviewReducers.cs`, `AssociationReviewEffects.cs`, `LoadAssociationReviewAction.cs`, + new leave action) & `Services/AssociationReviewService.cs` -- F1/F2/F4/F7/F10, optional `intakeId`, non-destructive `IsRefreshing`, per-reference freshness + `evidence-expired`.
- `src/Hexalith.ChatBot.UI/Components/Pages/AssociationReview.razor`, `Components/Governed/` (`ChatBotAssociationCandidateRow.razor`, `ChatBotAssociationEvidenceComparison.razor`, `ChatBotAssociationReviewActions.razor`, `ChatBotEvidenceChip.razor`), `wwwroot/css/chatbot.tokens.css`, `wwwroot/js/chatbot.focus.js`, `Localization/` (`ChatBotUiTextKey.cs`, `ChatBotUiTextLocalizer.cs`, `SharedResource*.resx`) -- Message context, radiogroup focus/`aria-posinset`/`aria-setsize`/non-color cues, side-by-side comparison in `FluentAccordion`, sticky bar with selected Project description & operation outcome, `Deferred` Resume + escalation guidance, single timestamped freshness chip + polite announcement, linked error summary, `auto|ambiguous|fail-closed` band fix, EN/FR parity.
- `tests/` (`Contracts.Tests`, `Client.Tests`, `Architecture.Tests`, `Server.Tests`, `Conformance.Tests`, `UI.Tests`, `UI.E2E.Tests`) -- Unit, conformance, Server `Received`+`Skip`, and Chromium + Kestrel + `Deque.AxeCore.Playwright` E2E matrix.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.ChatBot.Contracts/` + `src/Hexalith.ChatBot.Client/` -- Update `hexalith.chatbot.v1.yaml` (`intakeId`, `expired`, `observedAt`/`expiresAt`), `AssociationEvidenceReference.cs`, `AssociationNotePolicy.cs` (Option A), regenerate NSwag client + SHA-256 fixture, extend `IChatBotClient`/`ChatBotClient` -- Aligns wire/freshness/note contracts without breaking historical digests.
- [x] `src/Hexalith.ChatBot.Server/` -- Implement human-only revision-zero `Received` intake proof on `AssociationRoutingStatusQueryHandler` + compatibility endpoint + `MailboxAssociationContextFold`/`View` (`CapturedAtUtc`) -- Satisfies ticket note with zero new query handlers and fail-closed isolation.
- [x] `src/Hexalith.ChatBot.UI/State/AssociationReview/` + `Services/AssociationReviewService.cs` -- Close F1, F2, F4, F7, F10; add `intakeId` load, non-destructive background refresh, and per-reference `fresh|stale|expired` + `evidence-expired` gating -- Fixes all five Story 2.8 deferrals and preserves focus during live freshness changes.
- [x] `src/Hexalith.ChatBot.UI/Components/` + `Localization/` + `wwwroot/` -- Complete S2 UI: message context, radiogroup focus/position/consequence/non-color cues, desktop side-by-side comparison in `FluentAccordion` + responsive stack, sticky decision bar with selected Project & full outcome, `Deferred` Resume/escalation guidance, single timestamped freshness indicator + polite announcement, linked candidate/decision error summary, and EN/FR + band-mapping fix -- Meets all S2 UX/a11y/i18n specs with empty Fluent/FC allowlists.
- [x] `tests/` -- Add Server, Conformance, Contracts, Client, UI tests for all I/O matrix rows (incl. `Received`+`Skip` and F1/F2/F4/F7/F10), reference centrally pinned `Deque.AxeCore.Playwright` in `UI.E2E.Tests.csproj`, and run live Kestrel + Chromium S2 acceptance matrix -- Proves WCAG 2.2 AA, visual modes, EN/FR, and zero-skip compliance.

**Acceptance Criteria:**
- R4, R5, R11, R12, R16: WHEN live `/association-review/{id}` runs in Chromium + Kestrel across loading, empty, all decisions (`Confirm`, `Reject all`, `Defer`, `Resume`, `Skip`), unauthorized/redacted, degraded, conflict, retryable/quarantined, terminal, freshness transition, keyboard, 200%/400% zoom, phone/tablet/desktop, light/dark/forced-colors, reduced-motion, and EN/FR, the system shall pass WCAG 2.2 AA (axe-core), `.fluent-layout` grid, and Fluent/FrontComposer checks with zero skips.
- R6, R10, R16: WHEN an authorized human reads a revision-zero `Received` intake via `IChatBotClient` before an association stream exists and submits `SkipEmailAssociation`, the Server shall expose immutable capture proof only when `MailboxAssociationContext` is authorized and `Current`, and validate command authority/capture proof independently of the view.
- R5, R6, R16, R26: WHEN F1 (authority denial), F2 (leave & re-enter), F4 (timeout/degraded submit), F7 (double confirm), or F10 (multiline rationale replay) occur, the system shall clear private state, reauthorize, reconcile, deduplicate, and preserve `\n` byte-identically under automated unit and Chromium tests.

## Implementation Notes

Iteration 0 delivered the OpenAPI/NSwag contract changes + SHA-256 fixture, F1/F2/F4/F7/F10 core implementation, S2 Fluent v5/FrontComposer UI, EN/FR localization, and initial test suites (Release build clean; Contracts 657/657, Client 157/157, UI 775/775, Conformance 263/263, UI.E2E full lane 347/347). Quick review surfaced Q1–Q10 (4 high, 6 medium); iteration 1 re-derived all 10 seams while preserving verified work. Follow-up Quick review surfaced 7 patch findings (Q11–Q17: 4 high, 3 medium), all patched and verified: Release solution build 0 warnings/0 errors; Contracts 660/660; Client 157/157; UI 792/792; Conformance 263/263; CLI 64/64; MCP 74/74; Workers 61/61; Server association/projection/aggregate/gateway suites 330/330; full UI.E2E Chromium zero-skip lane (`-maxThreads 4`) 348/348. Pre-existing unrelated failures outside this change: 2 in untouched `references/Hexalith.Projects` (`Architecture.Tests` 134/136) and 11 in untouched Server capability/auth tests.

## Plan Change Log

### Review iteration 1

Triggered by Quick review findings Q1–Q10 (4 high, 6 medium). KEEP the OpenAPI contract (`hexalith.chatbot.v1.yaml`), NSwag generated client + SHA-256 fixture, `IChatBotClient`/`ChatBotClient` `intakeId` parameter, `AssociationEvidenceReference` init-only timestamps, EN/FR resources and `ConfidenceBandLabel` fix, F1/F2/F7 guards, sticky decision bar, desktop side-by-side comparison in `FluentAccordion`, `Deferred` Resume/escalation card, and all passing tests except where explicitly re-derived below. `MailboxAssociationContextView.cs`, `MailboxAssociationContextFold.cs`, and `NativeMailboxAssociationProjectionTests.cs` were reverted to baseline so `v1`/`fold.v1` persisted record equality stays intact.

- [x] Q1 (`medium`, `bad_plan`). In `src/Hexalith.ChatBot.UI/Components/Pages/AssociationReview.razor`, render `AssociationReviewReconciliationRequired` visibly inside the `_errorSummary` wrapper beneath `<ChatBotStatusBanner>` whenever `State.Value.RefusedDecision?.Code` is an uncertain outcome (`DependencyDegraded`/`"dependency-degraded"`/`"dispatch-unavailable"`/`"timeout"`), instead of passing it as suppressed `ChildContent` to a catalog failure banner. Assert DOM visibility in E2E tests.
- [x] Q2 (`high`, `bad_plan`). In `src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs` and `Queries/AssociationRoutingStatusQueryHandler.cs`, return a 3-state scope lookup distinguishing `Scope`, `VerifiedEmpty` (`result.IsAuthoritative && stream is { Head: 0, Events.Count: 0 } && stream.Identity == identity && stream.NativeProof is not { Erased: true }`, validating `NativeSourceProofCodec.IsValid` when native proof is present), and `UnavailableOrCorrupt`. Enter `ExecuteReceivedFallbackAsync` ONLY on `VerifiedEmpty`; fail closed with `SafeNotFound` on non-authoritative, erased, or corrupt reads. Add regression tests in `AssociationRoutingStatusReceivedFallbackTests.cs`.
- [x] Q3 (`high`, `bad_plan`). Keep `MailboxAssociationContextView` and `MailboxAssociationContextFold` untouched (preserving `v1`/`fold.v1` record equality). Carry `DateTimeOffset? CapturedAtUtc = null` in memory on `MailboxAssociationScoringCapture` (populated in `MailboxAssociationSourceReader.ReadScoringCaptureAsync` from `captured.CapturedAtUtc ?? item.Timestamp` only when `view.Status == "current"`), and read `(status, scoring)` via `mailboxContext.ReadScoringAsync` in `AssociationRoutingStatusQueryHandler.ExecuteReceivedFallbackAsync`. Test legacy persisted `v1` row compatibility in `AssociationRoutingStatusReceivedFallbackTests.cs`.
- [x] Q4 (`high`, `bad_plan`). In `src/Hexalith.ChatBot.UI/Components/Pages/AssociationReview.razor` and `Components/Governed/ChatBotAssociationCandidateRow.razor`: (a) remove the thread-pool `State.StateChanged` subscription and run `TrackFreshnessTransitions()` strictly on Blazor's renderer thread (e.g., `OnParametersSet` / `ShouldRender`), (b) aggregate all simultaneous freshness transitions in one refresh into one combined polite announcement instead of overwriting `_freshnessAnnouncement`, and (c) deduplicate rendered freshness indicators by `(evidence.Reference, evidence.Fingerprint)` across candidates so strictly ONE timestamped badge renders per unique reference even when shared. Test shared evidence dedup and multi-reference simultaneous transition.
- [x] Q5 (`high`, `bad_plan`). In `src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationReviewReducers.cs`, include `action.IsUncertainActiveOutcome` in the off-route branch of `ReduceSubmitFailed` so a late timeout/`DependencyDegraded` after navigation stamps `OtherRounds[id].Code = action.ErrorCode` instead of stranding the round in `AwaitingProjection`. Test off-route timeout -> return -> Refresh recovery in `AssociationReviewStory29Tests.cs`.
- [x] Q6 (`medium`, `bad_plan`). In `src/Hexalith.ChatBot.UI/Components/Governed/ChatBotAssociationReviewActions.razor`, `Components/Pages/AssociationReview.razor`, and `wwwroot/js/chatbot.focus.js`: (a) place the validation fix `<FluentButton>` outside `<ChatBotStatusBanner>` (inside the `[data-chatbot-validation-summary]` wrapper) so `aria-description` carries only error text, (b) focus `[data-chatbot-validation-summary]` on invalid decision note / candidate / disabled-action attempts while syncing ARIA via `syncAssociationErrors(false)`, and (c) forward every disabled action attempt (`evidence-expired`, `awaiting-other-actor`, `stale-evidence`, `candidate-required`, etc.) in `HandleDisabledActionAttemptAsync` to focus the linked error summary while preserving selection and note. Update affected unit/E2E assertions.
- [x] Q7 (`medium`, `bad_plan`). In `src/Hexalith.ChatBot.UI/Components/Governed/ChatBotAssociationCandidateRow.razor` and `Localization/SharedResource*.resx`, render safe Project ID and decision consequence inside each candidate option and connect `aria-describedby` on the `<FluentButton role="radio">` to the candidate body + evidence/freshness summary (so screen readers receive safe Project identity, position/count, confidence/band, deterministic reasons, evidence, and consequence without relying on color).
- [x] Q8 (`medium`, `patch`). In `src/Hexalith.ChatBot.UI/State/AssociationReview/AssociationReviewEffects.cs` (`HandleLoadAsync`), map HTTP `401`/`403` `HexalithChatBotApiException<ProblemDetails>` to `AuthenticationDenied`/`AuthorizationDenied` so `ReduceFailed` never retains `LastAcceptedOperation` on load-path authority denial. Test in `AssociationReviewStory29Tests.cs`.
- [x] Q9 (`medium`, `patch`). In `src/Hexalith.ChatBot.Contracts/Commands/AssociationNotePolicy.cs`, normalize `\u2028` and `\u2029` to `\n` alongside `\r\n`/`\r`. Test in `AssociationNotePolicyTests.cs`.
- [x] Q10 (`medium`, `bad_plan`). Add an HTTP + `IChatBotClient` end-to-end Server test exercising `GET /api/v1/associations/{id}/routing-status?intakeId=...` and `SkipEmailAssociation` submission through `ChatBotCompatibilityEndpointExtensions` + `CommandGateway` (`AssociationRoutingStatusReceivedFallbackTests.cs`), and extend `AssociationReviewSurfaceAcceptanceE2ETests.cs` to run `RunAxe` on loading, unauthorized/redacted, conflict, freshness transition (asserting timestamp + zero scroll jump), `Reject all`, `Defer`, and eligible `Resume` (`canResume: true`).

## Review Triage Log

### Quick review — iteration 0 (4 high, 6 medium, 0 low, 0 false, 0 maybe-false)

| Finding | Verdict | Route | Evidence |
|---|---|---|---|
| Q1 | medium | bad_plan | `ChatBotStatusBanner.HasCatalogFailure` suppresses `ChildContent` when `MessageCatalogCode="dependency-degraded"` + `Kind=Warning`, so `FailureBody(error)`'s `AssociationReviewReconciliationRequired` text never renders in the DOM. |
| Q2 | high | bad_plan | `MailboxAssociationSourceReader.ReadExactAsync` returns `null` on non-authoritative/erased/corrupt reads and `ReadRoutingScopeStateAsync` maps `null` to `(null, false)`, failing open into revision-zero `Received` fallback without a verified empty head. |
| Q3 | high | bad_plan | Adding `CapturedAtUtc` to persisted record `MailboxAssociationContextView` without bumping `v1`/`fold.v1` breaks `persisted == capture` and `prior == candidate` for historical persisted rows. |
| Q4 | high | bad_plan | `State.StateChanged` fires on a thread-pool thread (`ConfigureAwait(false)`), mutating `_knownFreshness`/`AnnouncementDeduplication` unsafely; multi-reference freshness changes overwrite `_freshnessAnnouncement`; shared candidate evidence renders duplicate freshness badges. |
| Q5 | high | bad_plan | Off-route `ReduceSubmitFailed` omits `action.IsUncertainActiveOutcome`, stranding `OtherRounds[id]` in `AwaitingProjection` (`Code: null`) so Refresh cannot unlock a still-open round after returning. |
| Q6 | medium | bad_plan | Invalid note focus targets shadow `<textarea>` instead of `[data-chatbot-validation-summary]`, fix button inside banner pollutes `aria-description`, and `HandleDisabledActionAttemptAsync` ignores non-`candidate-required` disabled attempts. |
| Q7 | medium | bad_plan | Candidate `<FluentButton role="radio">` sets `aria-label` without `aria-describedby`, overriding child text and hiding safe Project ID, reasons, evidence, and consequence from assistive technology. |
| Q8 | medium | patch | `HandleLoadAsync` omits HTTP 401/403 status-code mapping, letting generic-code 401/403 load failures retain `LastAcceptedOperation` when `AwaitingProjection != null`. |
| Q9 | medium | patch | `AssociationNotePolicy.TryNormalize` does not normalize `\u2028`/`\u2029` line/paragraph separators to `\n`. |
| Q10 | medium | bad_plan | `AssociationRoutingStatusReceivedFallbackTests` lacks an HTTP + `IChatBotClient` `Received`+`Skip` gateway test, and `AssociationReviewSurfaceAcceptanceE2ETests` omits `RunAxe` on loading, unauthorized/redacted, conflict, freshness (plus timestamp/scroll-jump checks), `Reject all`, `Defer`, and eligible `Resume`. |

### Quick review — iteration 1 (4 high, 3 medium, 0 low, 0 false, 0 maybe-false)

| Finding | Verdict | Route | Evidence |
|---|---|---|---|
| Q11 | high | patch | `TopLevelOnlyEvidence(review)` in `AssociationReview.razor:796-807` does not filter `!item.IsRestricted`, rendering redacted `ChatBotEvidenceChip` elements for suppressed exclusions from `ChatBotReadQueryResultMapper.BuildAssociationEvidenceRefs` and leaking suppressed candidate existence/cardinality; `ConfigureTwoCandidates` omits exclusion refs. |
| Q12 | high | patch | Circuit-wide `_decisionSubmitInFlight` / `_correctionSubmitInFlight` flags in `AssociationReviewEffects.cs:22-23, 98-101, 194-197` silently drop confirms on route B while route A's HTTP submit is still in flight, deadlocking route B in `IsSubmitting = true`. |
| Q13 | high | patch | `ReduceFailed` and `ReduceCorrectionFailed` (`AssociationReviewReducers.cs:192-214, 517-533`) clear `Review` and drafts on 401/403 authority denial but leave `CurrentRound` (private `IntakeId`/`AwaitingProjection`) and `RefreshedAfterConflict` in circuit state. |
| Q14 | medium | patch | `HandleConfirmedDecisionAsync` (`AssociationReviewEffects.cs:108, 119-120, 162`) dispatches `AssociationDecisionValidationRejectedAction` without `FocusSummary = true`, so `FailureActivation` is not incremented for non-field validation codes and `[data-chatbot-validation-summary]` loses focus after any earlier failure. |
| Q15 | medium | patch | `FirstCandidateFocusTarget(review)` (`AssociationReview.razor:793-794`) returns `#association-candidates-group` even when `review.Candidates.Count == 0` (element not rendered), making the `"Focus candidate projects"` fix button a no-op. |
| Q16 | high | patch | `MailboxAssociationSourceReader.ReadRoutingScopeStateAsync` (`MailboxAssociationSourceReader.cs:229-256`) treats `Head == 0` with `NativeProof == null` as `VerifiedEmpty` (failing open for non-native/erased streams) and passes `nonEmptyProof.RetainedFloor` instead of requiring `floor: 1`. |
| Q17 | medium | patch | `AssociationReviewActionPolicy.DisabledReason` (`AssociationReviewActionPolicy.cs:36-39`) short-circuits `Deferred` `!CanResume` to `"awaiting-other-actor"` ahead of `isSubmitting` and server-supplied `DisabledActionReasonCodes` (`not-authorized`, `policy-blocked`, `projection-pending`, `audit-unavailable`). |

## Design Notes

- **Revision-zero `Received` via `AssociationRoutingStatus?intakeId=`:** Reuses the single S2 read endpoint without adding a 14th query handler or touching `MailboxAssociationContextStatus` (used in `ProblemDetails` and pinned to 4 keys when degraded). Once `SkipEmailAssociation` or `MarkEmailAssociationNeedsReview` commits, the same query automatically serves the projected association.
- **Single freshness chip & non-destructive refresh:** Render one timestamped `fresh|stale|expired` indicator per evidence reference (never duplicated across candidate row and comparison panel) and separate background `IsRefreshing` from cold `IsLoading` so `CurrentReview` stays mounted without focus/scroll loss while `ChatBotAnnouncementDeduplicationState` announces freshness changes once.
- **F4 reconciliation with draft continuity:** Uncertain submit failure (`DependencyDegraded`/timeout) puts `CurrentRound` into a reconciliation-required guard (hiding actionable buttons until Refresh), reusing Q57's same-round draft retention if Refresh confirms the round is still open.

## Verification

**Commands:**
- `bash .github/scripts/build-release-configuration.sh Hexalith.ChatBot.slnx` -- expected: clean Release build, 0 warnings/errors.
- `dotnet test --project tests/Hexalith.ChatBot.Contracts.Tests/Hexalith.ChatBot.Contracts.Tests.csproj --configuration Release --no-build --no-restore` -- expected: 0 failed, 0 skipped.
- `dotnet test --project tests/Hexalith.ChatBot.Client.Tests/Hexalith.ChatBot.Client.Tests.csproj --configuration Release --no-build --no-restore` -- expected: 0 failed, 0 skipped (NSwag & SHA-256 parity).
- `dotnet test --project tests/Hexalith.ChatBot.Architecture.Tests/Hexalith.ChatBot.Architecture.Tests.csproj --configuration Release --no-build --no-restore` -- expected: 0 failed, 0 skipped.
- `dotnet test --project tests/Hexalith.ChatBot.UI.Tests/Hexalith.ChatBot.UI.Tests.csproj --configuration Release --no-build --no-restore` -- expected: 0 failed, 0 skipped.
- `dotnet test --project tests/Hexalith.ChatBot.Server.Tests/Hexalith.ChatBot.Server.Tests.csproj --configuration Release --no-build --no-restore` -- expected: 0 failed, 0 skipped.
- `dotnet test --project tests/Hexalith.ChatBot.Conformance.Tests/Hexalith.ChatBot.Conformance.Tests.csproj --configuration Release --no-build --no-restore` -- expected: 0 failed, 0 skipped.
- `XUNIT_REQUIRE_ZERO_SKIPS=1 bash .github/scripts/run-xunit-v4.sh tests/Hexalith.ChatBot.UI.E2E.Tests/bin/Release/net11.0/Hexalith.ChatBot.UI.E2E.Tests TestResults/ui-e2e.ctrf.json -method- Hexalith.ChatBot.UI.E2E.Tests.Confidential.ConfidentialHostQualificationTests.AuthenticatedMountAndLiveRefusalsAsync` -- expected: 0 failed, 0 skipped, 0 pending.

## Completion

- **Completed commits:** `bc186db00c73a069856ce951aff87d9f6387cc2b` (PR [#12](https://github.com/Hexalith/Hexalith.ChatBot/pull/12), merged on `main` at `137d201474d8fde7a91dbb5d981b66e290e165da`).
- **Review status:** Closed. Quick review iterations 0–1 raised 17 findings (`Q1`–`Q17`); all 17 were resolved and verified before commit `bc186db00c73a069856ce951aff87d9f6387cc2b` with zero new deferrals.
- **Acceptance mapping:**
  - **R4, R5, R11, R12, R16 (Live S2 surface, radiogroup, side-by-side comparison, `NeedsReview`/`Deferred`/empty/degraded/conflict/quarantined/terminal states, freshness transitions, EN/FR, visual modes, WCAG 2.2 AA):**
    - `Hexalith.ChatBot.UI.E2E.Tests` · `AssociationReviewSurfaceAcceptanceE2ETests`: `NeedsReviewRadiogroupComparisonInvalidConfirmMultilineNoteAndSubmissionPassAxe`, `DeferredEscalationAndRevisionZeroReceivedSkipWorkAndPassAxe`, `InSessionFreshnessTransitionsPreserveFocusAndDisableConfirmWithEvidenceExpired`, `DeferralsF1AuthorityDenialF2LeaveReentryAndF7DoubleConfirmHoldInBrowser`, `ResponsiveVisualModesAndBilingualParityPassAxeAndReflow`, `EmptyDegradedQuarantinedAndTerminalStatesRenderSafeCopyAndPassAxe` (and live loading/unauthorized/redacted/conflict/Reject/Defer/Resume `axe-core` coverage in the same class).
    - `Hexalith.ChatBot.UI.E2E.Tests` · `MailboxAssociationProjectionBrowserTests` (SignalR advisory refresh, deferral/resume/conflict/F4 reconciliation) & `RealRenderCrossSurfaceE2ETests` (`.fluent-layout` grid, EN/FR, Light/Dark/ForcedColors, ReducedMotion).
    - `Hexalith.ChatBot.UI.Tests` · `AssociationReviewStory29Tests`, `AssociationReviewRenderingTests`, `ChatBotFluentConformanceTests`, `ChatBotLayoutCompositionConformanceTests`, `Story13AccordionMigrationTests`, `ChatBotLocalizationContractTests`.
  - **R6, R10, R16 (Revision-zero `Received` intake discovery & `SkipEmailAssociation`):**
    - `Hexalith.ChatBot.Server.Tests` · `AssociationRoutingStatusReceivedFallbackTests`: `AuthorizedHumanReadsRevisionZeroReceivedIntakeProofBeforeAssociationStreamExists`, `TypedClientOverHttpReadsRevisionZeroReceivedProofAndSubmitsSkipThroughCommandGateway`, plus negative isolation tests (machine caller, equal/malformed `intakeId`, unauthorized `MailboxAssociationContext`, non-current capture, mismatched `intakeId`, non-authoritative/erased/null-proof/`RetainedFloor > 1` fail-closed checks, legacy `v1` row compatibility).
    - `Hexalith.ChatBot.Client.Tests` · `AssociationRoutingStatusTransportTests.RoutingStatusPassesOptionalIntakeIdAndDeserializesExpiredTimestampedEvidence` & `ClientGenerationTests`.
  - **R5, R6, R16, R26 (Story 2.8 UI deferrals F1, F2, F4, F7, F10):**
    - `Hexalith.ChatBot.Contracts.Tests` · `AssociationNotePolicyTests`; `Hexalith.ChatBot.Server.Tests` · `AssociationAggregateTests.HandleAssociateEmailToProjectShouldPreserveMultilineRationaleAcrossJsonAndReplay`; `Hexalith.ChatBot.UI.Tests` · `AssociationReviewStory29Tests` (`F1`–`F10`, `Q5`/`Q8`/`Q12`/`Q13`/`Q14`/`Q17`); `Hexalith.ChatBot.UI.E2E.Tests` · `AssociationReviewSurfaceAcceptanceE2ETests` & `MailboxAssociationProjectionBrowserTests`.
- **Verification evidence (Release package-mode on `bc186db00c73a069856ce951aff87d9f6387cc2b`):**
  - `bash .github/scripts/build-release-configuration.sh Hexalith.ChatBot.slnx` → 0 warnings, 0 errors.
  - `Contracts.Tests`: 660 passed / 0 failed / 0 skipped; `Client.Tests`: 157/0/0; `UI.Tests`: 792/0/0; `Conformance.Tests`: 263/0/0; `Cli.Tests`: 64/0/0; `Mcp.Tests`: 74/0/0; `Workers.Tests`: 61/0/0.
  - `Server.Tests` (`AssociationRoutingStatusReceivedFallbackTests`, `AssociationAggregateTests`, `AssociationProjectionTests`, `MailboxAssociationProjectionTests`, `AssociationProjectionAuthorityTests`, `CommandGatewayAdmissionApiE2ETests`): 330 passed / 0 failed / 0 skipped.
  - Live Kestrel + Chromium + SignalR + `axe-core` zero-skip lane (`XUNIT_REQUIRE_ZERO_SKIPS=1 bash .github/scripts/run-xunit-v4.sh tests/Hexalith.ChatBot.UI.E2E.Tests/bin/Release/net11.0/Hexalith.ChatBot.UI.E2E.Tests /tmp/story29-final-ui-e2e.ctrf.json -maxThreads 4 -method- Hexalith.ChatBot.UI.E2E.Tests.Confidential.ConfidentialHostQualificationTests.AuthenticatedMountAndLiveRefusalsAsync </dev/null`): **348 passed / 0 failed / 0 skipped / 0 pending**.
  - Pre-existing unrelated failures observed outside Story 2.9: 2 in untouched `references/Hexalith.Projects` (`Architecture.Tests` 134/136) and 11 in untouched Server capability/auth tests (matching baseline `04ac84c2`, CI run `https://github.com/Hexalith/Hexalith.ChatBot/actions/runs/50598422143`).
- **Explicit scope gaps:** A6 (data-protection/KMS/erasure/runtime proof) and A13 (cross-owner sibling execution/atomic audit activation) remain open and fail-closed. Correction entry/M1 learned signals (Story 2.10), correction impact manifests/propagation (Story 2.11), Dapr Workflow execution (Story 2.12), and successor recovery (`RetryMailboxIntake`/`ReprocessEmailAssociation`/quarantine workers, Story 2.13) remain owned by their respective tickets.
