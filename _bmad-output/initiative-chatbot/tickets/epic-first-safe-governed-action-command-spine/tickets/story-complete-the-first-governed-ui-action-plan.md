---
title: 'Complete the First Governed UI Action'
type: feature
ticket: 10
created: '2026-12-06'
status: built
baseline_revision: 'a5f312187b48cd8b3e2adc28dbb07aa2c3423ba6'
route: full
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context:
  - AGENTS.md
  - _bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/DESIGN.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/EXPERIENCE.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R4, R8, R9, R10, R11

**Problem:** An authorized user cannot open a command by operation ID, inspect the authoritative outcome, or retry a proven pre-effect failure.

**Approach:** Add an authenticated FrontComposer detail route backed by generated typed status. Use the same typed transport and single gateway for the eventual canonical retry.

**Delivery decision:** Stage the authorized detail and its retry-unavailable behavior now. This slice submits no retry. Keep positive retry and its live acceptance open until Story 1.12 supplies the owner contract and approved profile.

## Boundaries & Constraints

**Always:** The server owns authorization, eligibility, revision and retry identity semantics, state and effect truth. Render only returned safe metadata and localized catalog outcomes. Treat status notifications as invalidation only.

**Never:** Bypass the gateway or read an internal store; alias `RequestFailedWorkflowRetry`; seed a live write, infer eligibility from legacy status, or weaken the EventStore fence. Story 1.12 owns activation, approved retry profile, successor uniqueness and native owner end-state proof after Stories 1.6 (A6) and 1.8 (A13).

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|---------------------------|----------------|
| R4, R8 | Inspect | Authorized ULID | Typed identity, canonical state and reason, immutable origin, attempt count and ceiling, eligibility, partial marker, prior outcome, terminal reason, correlation and safe next action | Missing canonical fields stay unavailable, never inferred |
| R8 | Resolve | No ID, invalid input, unauthorized, missing, delayed or unavailable read | Empty/validation, existence-neutral denial, loading, or retrievable pending/degraded as applicable | Cancel stale route reads, clear protected details on denial, retain safe context |
| R9, R10 | Blocked retry | Owner/profile activation is unavailable | Show localized retry-unavailable guidance and no actionable Retry, even if a legacy record says retryable | Status refresh performs only a typed read |

**Post-activation acceptance, not part of this slice:**

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|---------------------------|----------------|
| R9, R10, R11 | Retry | Explicitly eligible pre-effect failure, current authority, confirmation | Catalog `RetryCommandExecution` with stable successor ID, predecessor, expected revision, actor, tenant, target, correlation and UI origin via typed Client | Disable duplicate activation in flight; rely on gateway for correctness |
| R8, R9, R10 | Admit or refuse | Accepted, needs-review, approval-required, denied, unsupported, typed failure; committed, stale, unauthorized, exhausted or terminal predecessor | Show exact admission before any progress; server repeats no original effect for refusal; preserve valid state and return focus | Use safe, existence-neutral catalog guidance |
| R4, R8 | Follow | In-flight status change or scoped advisory nudge | Coalesce typed re-reads; show pending, partial, completed, failed or terminal only from status | No automatic mutation or false completion |

</frozen-after-approval>

## Code Map

- `src/Hexalith.ChatBot.UI/Components/Pages/GovernedOperations.razor` is the summary route, without a detail or retry flow. `Services/GovernedOperationService.cs` maps legacy post-note fields only.
- `src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml` and `src/Hexalith.ChatBot.Client/ChatBotClient.cs` already provide typed `GetOperationStatusAsync`, the wire operation for catalog `GetWorkflowOperationStatus`.
- `src/Hexalith.ChatBot.Server/Queries/OperationStatusQueryHandler.cs` protects the lookup. `Gateway/Status/OperationStatusHttpResults.cs` exposes optional canonical metadata and deliberately withholds canonical retry. No accepted operation-scoped SignalR contract or canonical retry command is callable today.
- `tests/Hexalith.ChatBot.UI.E2E.Tests/RealRenderFixture.cs` and `LiveChatBotUiHost.cs` host the real UI with a controlled typed client. `DuplicateRetryFailureStatesE2ETests.cs` uses static markup and is not qualification.

## Tasks & Acceptance

**Execution:**

- [x] `src/Hexalith.ChatBot.UI/Components/Pages/GovernedOperationDetail.razor` and `Components/Pages/GovernedOperations.razor` — implement `/governed-operations/{OperationId}` and link known results. Reuse shared metadata, status and Fluent components; keep the summary behavior intact.
- [x] `src/Hexalith.ChatBot.UI/Services/GovernedOperationService.cs`, `Localization/ChatBotUiTextKey.cs`, `Localization/SharedResource*.resx`, `Components/App.razor` — project typed detail, bound refresh and stale responses, localize EN/FR states and ensure document language matches the request culture. Preserve scoped CSS.
- [x] `tests/Hexalith.ChatBot.UI.Tests/GovernedOperationServiceTests.cs` and `tests/Hexalith.ChatBot.UI.E2E.Tests/RealRenderOperationDetailE2ETests.cs` — verify the status matrix including live-route ineligibility and no submission on refusal. Verify culture, scoped CSS, computed grid, single shell and conformance guards.

**Acceptance Criteria:**

- R8, R9: When the route renders any exposed state, it shall use FrontComposer and Fluent components, one shell, scoped CSS and computed grid, without authored raw form controls.
- R8, R9: When tested in EN/FR with keyboard and screen reader, 200%/400% zoom, phone/tablet, light/dark/forced colors and reduced motion, the real route shall retain safe reasons, visible focus, correct announcements and 24px general/44px touch-primary targets.
- R4, R8: When a read exceeds the two-second UI budget, the route shall show a retrievable pending/degraded state and allow safe refresh. Measure healthy-dependency p95 separately from controlled browser timing.
- R4: After activation, an accepted retry shall correlate UI, Client, API, gateway, EventStore, audit, publication, projection and retrieval.

## Implementation Notes

- The new page makes only typed status reads. Existing known results link to it. An in-place refresh cancels the outdated read, maps denial and not-found to the same copy, and offers a safe refresh after the two-second budget.
- Release package-mode verified on the working tree from `a5f312187b48cd8b3e2adc28dbb07aa2c3423ba6`: UI tests 666/666, new Kestrel/Chromium cases 7/7, focused server status isolation and canonical retry refusal 3/3, all zero skips. Read-only inspection is covered by `CanonicalOutcomeShouldReflowAndRemainReadOnly` and `DetailShouldProjectCanonicalMetadataWithoutSubmissionOrAuditRead`. Delay, degradation and stale clearing are covered by `DelayedReadShouldBecomeRetrievableAndRefreshShouldOnlyRead` and `RouteChangeShouldCancelTheOldReadAndDenialShouldRemoveProtectedMetadata`. `SummaryShouldValidateAndLinkKnownResultsWithoutOfferingLegacyRetry` covers empty/invalid lookup and historical retry metadata. Evidence is under `TestResults/story-1-10/`.
- Headed Chrome + Orca with the real UI and controlled canonical failure spoke the heading, Back and Refresh with matching EN/FR voice languages. Enter retained Refresh focus. Actual 200% and 400% browser zoom produced 640 and 320 CSS pixels without horizontal overflow. See `TestResults/story-1-10/orca-headed.log`. Automated assertions check the live-region content and forced colors/reduced motion separately. The pinned Fluent input leaves custom validation attributes on its host, so summary validation focuses a separately named, localized error.
- Source-mapped Aspire started, but `timeout 35s aspire wait chatbot-ui --non-interactive --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` exited 124 while `security` was Starting and `chatbot`/`chatbot-ui` were Waiting. AppHost stopped normally. Healthy-dependency p95 was not measured. Positive retry, native owner end-state and end-to-end correlation remain open until 1.12.
- After review, the route shows a one-based attempt for canonical status and a separately labeled completion for historical status. The localized live region changes on projection-only refresh and includes partial and terminal facts. Catalog notices keep status refresh distinct from effect retry. A non-animated, aria-hidden skeleton preserves the status card while clearing the protected values. The lookup places its help and error in a named group and retains focused validation feedback. Native textbox ARIA forwarding remains an upstream Fluent limitation.
- Final Release package-mode rerun: 670 UI unit, 13 Kestrel/Chromium, and 3 focused server tests passed with no skips. The browser cases include EN/FR stale/denied/timeout behavior, `ProjectionOnlyRefreshShouldAnnounceNewProjectionWithoutChangingExecutionOrSubmitting`, `LegacyCompletionShouldStaySeparateFromCanonicalExecution`, visible keyboard focus and both 44px touch targets. These do not replace healthy-topology or positive-retry proof.
- The post-review headed Chrome/Orca check retained Refresh focus through a controlled projection-only update in both languages and verified real 200%/400% reflow at 640/320 CSS pixels. Keyboard submit on the empty lookup reached the localized validation error in both languages. `TestResults/story-1-10/orca-reviewed.log` distinguishes live-region DOM content from logged spoken output.

## Plan Change Log

## Review Triage Log

Quick pass: six medium, two low, no high, false, or maybe-false findings.

| Finding | Verdict | Route | Evidence |
|---|---|---|---|
| Lookup input validation | medium | patch | The browser finds `aria-invalid` and `aria-describedby` only on the custom element. The separately named, focused error is useful but does not restore field association. |
| Current attempt | low | patch | The canonical writer publishes `RetryCount = Attempt - 1`. The page showed that retry count, but no one-based attempt beside the ceiling. |
| Legacy state | medium | patch | `OperationStatusHttpResults` emits a separate typed `CompletionStatus` on historical rows. The new mapper dropped it and left those users without current state. |
| Scoped announcement | medium | patch | An execution code and first-outcome reason are stable across projection-only changes. The announcement therefore omitted projection, partial and terminal differences. |
| Versioned outcomes | medium | patch | Read failures and the retry fence rendered generic banners even though the same shared banner accepts recognized catalog outcomes without an action. |
| Loading layout | low | patch | Protected details must clear on reauthorization, but removing the card while busy collapses the region. A decorative Fluent skeleton can keep the card shape without retaining values. |
| Browser parity evidence | medium | patch | The four responsive rows covered one record shape and the other state rows were EN-only. Expand the affected assertions without treating controlled browser or Orca checks as complete assistive-technology qualification. |
| Healthy topology evidence | medium | defer | The previously fenced owner environment did not become ready. The current Kestrel fixture replaces the client boundary. Neither it nor a fallback timer can establish healthy p95 or a browser-to-protected-server success. |

## Design Notes

After 1.12, extend the detail and browser lane for confirmed retry, typed admission and advisory refresh. Add approved concurrency to `src/Hexalith.ChatBot.Client/ChatBotClient.cs` and bind actor and tenant via trusted authentication. Neither an interim command nor a substitute SignalR topic belongs in this slice.

## Verification

- Build the UI and affected test projects individually in Release package mode (`-p:UseHexalithProjectReferences=false -m:1 /nr:false`) with `run-with-temp`; run UI tests individually and the existing `OperationStatusMonotonicityTests` canonical retry refusal and `ServerBootstrapApiTests` cross-tenant/unknown collapse.
- Run `run-with-temp env CHROME_EXECUTABLE_PATH=/usr/bin/google-chrome XUNIT_REQUIRE_ZERO_SKIPS=1 bash .github/scripts/run-xunit-v4.sh tests/Hexalith.ChatBot.UI.E2E.Tests/bin/Release/net11.0/Hexalith.ChatBot.UI.E2E.Tests TestResults/story-1-10/ui.ctrf.json -class Hexalith.ChatBot.UI.E2E.Tests.RealRenderOperationDetailE2ETests`. Record actual keyboard and screen-reader checks separately from automated accessibility assertions.
- Keep real UI evidence distinct from the healthy-topology baseline, owner-side retry and whole-path correlation. Qualify retry in supported Aspire/Dapr with the accepted profile and owner end-state assertions. Do not mark the story complete on simulated or skipped evidence.
