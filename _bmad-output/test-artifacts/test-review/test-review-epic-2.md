---
workflowType: 'testarch-test-review'
runScope: 'epic'
runKey: 'epic-2'
workflowStatus: 'completed'
stepsCompleted:
  - 'step-01-load-context'
  - 'step-02-discover-tests'
  - 'step-03-quality-evaluation'
  - 'step-03f-aggregate-scores'
  - 'step-04-generate-report'
lastStep: 'step-04-generate-report'
lastSaved: '2026-12-26'
inputDocuments:
  - '.agents/skills/bmod-tea/knowledge/test-quality.md'
  - '.agents/skills/bmod-tea/knowledge/data-factories.md'
  - '.agents/skills/bmod-tea/knowledge/test-levels-framework.md'
  - '.agents/skills/bmod-tea/knowledge/selective-testing.md'
  - '.agents/skills/bmod-tea/knowledge/test-healing-patterns.md'
  - '.agents/skills/bmod-tea/knowledge/selector-resilience.md'
  - '.agents/skills/bmod-tea/knowledge/timing-debugging.md'
  - '.agents/skills/bmad-tea-test-review/steps-c/criteria-registry.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md'
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml'
  - '_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md'
  - '_bmad-output/initiative-chatbot/deferred-work.md'
  - '_bmad-output/implementation-artifacts/deferred-work.md'
---

# Test Quality Review: Epic 2 — Email Intake, Association & Production Correction (`epic-2`)

**Quality Score**: 0/100 (F - Critical Issues)
**Raw Deduction Score**: 0/100
**Score Cap**: 79/100
**Score Override Rule**: Highest severity HIGH caps effective score at 79: min(raw deduction score 0, 79) = 0.
**Review Date**: 2026-12-26
**Review Mode**: full-file
**Reviewer**: Murat (Master Test Architect)

---

Note: This review audits existing tests; it does not generate tests.
Coverage mapping and coverage gates are out of scope here. Use `trace` for coverage decisions.

## Executive Summary

**Overall Assessment**: Critical Issues

**Recommendation**: Request Changes
**Verdict Rule**: Critical = 0 and High > 0 => Request Changes (39 High).

**Context Basis**: pr_diff

**Context Waivers Applied**: 0

**Execution Mode**: subagent

### Key Strengths

✅ Consistent Shouldly assertion dialect across all 60 reviewed Epic 2 test files with zero assertion-style drift.
✅ All Epic 2 browser E2E suites (including the newly rewritten `AssociationDecisionRecordingE2ETests`, `CorrectionPropagationContractE2ETests`, and `DuplicateRetryFailureStatesE2ETests`) now host the real Kestrel Blazor Server application via `RealRenderFixture` / `LiveChatBotUiHost` with Chromium and axe-core WCAG 2.2 AA verification, eliminating all eight prior `C5` inline-HTML stubs and all nine silent non-browser fallbacks (Isolation dimension improved from 0/100 F to 90/100 A).
✅ Server scoring, aggregate, and projection suites widely adopt deterministic fake clocks and per-test isolated sandboxes.

### Summary

This post-remediation Epic 2 test quality review (`epic-2`, 60 test files totaling 31,701 lines across 12 test projects) results in a **Request Changes** recommendation (improved from Block) with an effective score of **0/100 (Grade F)** driven by **0 Critical findings**, 39 High findings, 24 Medium findings, and 14 Low findings (77 deduplicated violations total). All eight previously blocking Critical (`C5`) inline-HTML stub tests and all nine silent non-browser fallback / swallowed Chromium launch branches across `AssociationDecisionRecordingE2ETests`, `CorrectionPropagationContractE2ETests`, and `DuplicateRetryFailureStatesE2ETests` have been eliminated by migrating those suites onto live loopback Kestrel (`RealRenderFixture` / `LiveChatBotUiHost`) + Chromium + axe-core. Remaining high-severity findings are concentrated in untouched suites: 22 conditional assertions across parameterized theories and directory scans, 10 oversize test files exceeding 1,000 lines, 4 live wall-clock expiry/SLO fixtures, 1 bare startup timer wait, 1 unreset suite-level deadline pool in `RequiredTopologyTests`, and 1 shape-only registry assertion; requirement-to-test coverage and Epic 2 release-gate decisions are evaluated separately in `bmad-tea-trace`.

---

## Quality Criteria Assessment

| Criterion | Status | Violations | Basis | Notes |
| --- | --- | --- | --- | --- |
| Disabled or Focused Tests | ✅ PASS | 0 | Absolute | No skipped or focused tests detected |
| Hard Waits (sleep, waitForTimeout) | ❌ FAIL | 1 | Absolute | 1 bare timer wait ordering async worker startup |
| Determinism (assertions always run) | ❌ FAIL | 26 | Absolute | 4 wall-clock expiry/SLO fixtures and 22 conditional assertions |
| Isolation (cleanup, no shared state) | ❌ FAIL | 1 | Absolute | 0 mock-only stub tests; 1 unreset static suite deadline (`RequiredTopologyTests`) |
| Fixture Patterns | ⚠️ WARN | 15 | Applicability: files construct repeated domain payloads | 15 files repeat multi-argument payloads inline instead of extracting helpers |
| Data Factories | ⚠️ WARN | 15 | Applicability: files construct domain payloads | 15 files duplicate literal payloads 3+ times or bypass local builders |
| Network-First Pattern | ✅ PASS | 0 | Applicability: browser E2E files navigate and read data-dependent UI | All 8 Playwright navigation suites register in-process backend stubs before navigation |
| Explicit Assertions | ❌ FAIL | 1 | Absolute | 1 shape-only non-empty collection assertion without constraining content |
| Test Length (≤1000 lines) | ❌ FAIL | 10 | Absolute | 10 of 60 files exceed 1,000 lines (max 2,076 lines in `AssociationProjectionTests.cs`; 31,701 lines total) |
| Test Duration (≤1.5 min) | ➖ Not measured | - | Not measured | A static read cannot time a run |
| Flakiness Patterns | ❌ FAIL | 28 | Absolute | Hard wait (1), live wall-clock fixtures (4), conditional assertions (22), and unreset static state (1) |

**Total Violations**: 0 Critical, 39 High, 24 Medium, 14 Low

**Convention Baseline**: 8 test files sampled outside the review set

---

## Quality Score Breakdown

```text
Starting Score:          100
Critical Violations:     -0 × 10 = -0
High Violations:         -39 × 5 = -195
Medium Violations:       -24 × 2 = -48
Low Violations:          -14 × 1 = -14

Bonus Points:
  Comprehensive Fixtures: +0
  Data Factories:        +0
  Network-First:         +0
  Perfect Isolation:     +0
  All Test IDs:          +0
                         --------
Total Bonus:             +0

Raw Deduction Score:     0/100
Score Cap:               79/100 (HIGH)
Effective Score:         0/100
Grade:                   F
```

---

## Critical Issues (Must Fix)

None. Zero critical (`P0`) findings remain across the 60 reviewed Epic 2 test files after replacing the eight `C5` inline-HTML stub tests with live Kestrel + Chromium + axe-core suites.

---

## Recommendations

### P1 — High Priority (39 findings)

### 1. Hard Wait Used for Async Synchronization (`CorrectionPropagationHostedTopologyLiveTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.IntegrationTests/CorrectionPropagationHostedTopologyLiveTests.cs:572`
**Row**: H1
**Provenance**: direct-observation

**Issue**: StartWorkerHostAsync uses a bare 750 ms Task.Delay after host.StartAsync to wait for the Dapr workflow gRPC stream to register with daprd before scheduling workflows, ordering startup steps by a fixed timer rather than an observable readiness condition.

**Fix**: Poll an observable readiness signal (such as ICorrectionPropagationWorkflowRuntime.CheckAsync or daprd metadata/workflow readiness with a bounded timeout) instead of a fixed Task.Delay(750 ms).

```csharp
await Task.Delay(TimeSpan.FromMilliseconds(750), cancellationToken).ConfigureAwait(false);
```

### 2. Shape-Only Assertion Without Value Constraint (`ArtifactFamilyDuplicateRegistryArchitectureTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185`
**Row**: H10
**Provenance**: direct-observation

**Issue**: IncompleteOrInactiveArtifactFamilyRegistrationMustFailValidation only asserts `violations.ShouldNotBeEmpty(...)`, constraining only collection non-emptiness/presence and never constraining which violation message, family ID, or missing dimension was returned; any unrelated validation error passes all seven theory cases.

**Fix**: Assert that `violations` contains a message naming `baseline.FamilyId` and the specific expected missing property/inactive-family text for `missingDimension` (just as UnregisteredMailboxOrAssociationConsumerMustFailNonVacuousRegistryCheck asserts the specific message on line 148).

```csharp
violations.ShouldNotBeEmpty($"Missing '{missingDimension}' must fail registry validation.");
```

### 3. Live Wall-Clock Fixture Governing Time Boundary (`MailboxAssociationContextIsolationTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Conformance.Tests/MailboxAssociationContextIsolationTests.cs:139`
**Row**: H2
**Provenance**: direct-observation

**Issue**: MachineQueryAndGrantResolutionCannotUseTheHumanOnlyOperation instantiates live SystemClock (DateTimeOffset.UtcNow) and supplies it to SyntheticOwnerAuthorityProvider and TrustedAuthorityFixture.Authorizer, where clock.UtcNow computes 5-minute authority evidence and service-client grant expiry boundaries without a frozen fake clock.

**Fix**: Replace new SystemClock() with new TrustedAuthorityClock() (already imported via Hexalith.ChatBot.Tests.TrustedAuthority) so authority evidence and grant expiry checks run against frozen deterministic time.

```csharp
var clock = new SystemClock();
```

### 4. Live Wall-Clock Fixture Governing Time Boundary (`MailboxAssociationContextIsolationTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Conformance.Tests/MailboxAssociationContextIsolationTests.cs:163`
**Row**: H2
**Provenance**: direct-observation

**Issue**: LegacyMachineRoutingStatusDoesNotLoadOrDiscloseMailboxProjection instantiates live SystemClock (DateTimeOffset.UtcNow) for SyntheticOwnerAuthorityProvider and TrustedAuthorityFixture.Authorizer, governing 5-minute authority evidence and grant expiry checks against wall-clock time without a frozen fake clock.

**Fix**: Replace new SystemClock() with new TrustedAuthorityClock() so evidence/grant freshness boundaries are deterministic.

```csharp
var clock = new SystemClock();
```

### 5. Live Wall-Clock Fixture Governing Time Boundary (`CorrectionPropagationHostedTopologyLiveTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.IntegrationTests/CorrectionPropagationHostedTopologyLiveTests.cs:832`
**Row**: H2
**Provenance**: direct-observation

**Issue**: LiveControlledTopologyState implements ISystemClock directly from live DateTimeOffset.UtcNow (used on line 377 via shared.UtcNow.AddMinutes(-12) and line 853/1138 to compute the 10-minute M0/M1 SLO deadline EstimatedCompletionAtUtc), governing the SLO breach scheduling boundary from the live wall clock with no controllable clock.

**Fix**: Anchor the in-test ISystemClock to a controllable clock instance (advancing explicitly in Scenario 5 for CorrectionPropagationSloMonitor) and separate wall-clock-bound external daprd timer tests from deterministic SLO boundary assertions.

```csharp
public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
```

### 6. Live Wall-Clock Fixture Governing Time Boundary (`NativeMailboxAssociationProjectionTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs:235`
**Row**: H2
**Provenance**: direct-observation

**Issue**: VerifyPointQueryAsync mints a JWT bearer token with Expires = DateTime.UtcNow.AddMinutes(5) derived from the live wall clock while the test WebApplication authenticates against live system time with no fake TimeProvider, even though the file already defines a frozen _time constant for domain events.

**Fix**: Configure a fake/frozen TimeProvider on JwtBearerOptions and TokenValidationParameters, derive token NotBefore/Expires from the frozen clock, and add explicit expired and still-valid boundary checks.

```csharp
Expires = DateTime.UtcNow.AddMinutes(5),
```

### 7. Conditional or Swallowed Assertion Path (`CorrectionPropagationWorkflowArchitectureTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Architecture.Tests/CorrectionPropagationWorkflowArchitectureTests.cs:17`
**Row**: H3
**Provenance**: direct-observation

**Issue**: DaprWorkflowTypesStayInsideServerWorkflowRuntimeLayer places its only assertion (`allowed.ShouldBeTrue(file)`) inside a `foreach` over Directory.EnumerateFiles filtered by `if (!source.Contains(...)) continue;` with no check that any source file was scanned or matched; if zero files match, zero assertions execute and the test passes.

**Fix**: Materialize the enumerated files and matched files, assert both scannedFiles.ShouldNotBeEmpty() and matchedFiles.ShouldNotBeEmpty() (or assert expected workflow registration files were matched), and assert disallowedFiles.ShouldBeEmpty().

```csharp
foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
```

### 8. Conditional or Swallowed Assertion Path (`CorrectionPropagationWorkflowConformanceTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Conformance.Tests/CorrectionPropagationWorkflowConformanceTests.cs:45`
**Row**: H3
**Provenance**: direct-observation

**Issue**: ContractsUiCliAndMcpMustNotReferenceDaprWorkflow places its only assertions inside a `foreach` over Directory.EnumerateFiles(fullRoot, ...) with no non-empty check; if a target directory yields zero matching files, the loop runs zero times and passes without asserting.

**Fix**: Materialize the enumerated `.cs`/`.csproj` files per project root and assert `files.ShouldNotBeEmpty(projectRoot)` before iterating.

```csharp
foreach (string file in Directory.EnumerateFiles(fullRoot, "*.*", SearchOption.AllDirectories)
```

### 9. Conditional or Swallowed Assertion Path (`CorrectionPropagationWorkflowConformanceTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Conformance.Tests/CorrectionPropagationWorkflowConformanceTests.cs:73`
**Row**: H3
**Provenance**: direct-observation

**Issue**: WorkflowRuntimeMustNotDirectlyMutateSiblingBoundedContexts places its only assertion inside a `foreach` over Directory.EnumerateFiles(workflowRoot, "*.cs", ...) with no non-empty check; an empty directory executes zero assertions and passes green.

**Fix**: Materialize `string[] workflowFiles = Directory.GetFiles(workflowRoot, "*.cs", SearchOption.AllDirectories);` and assert `workflowFiles.ShouldNotBeEmpty()` before checking forbidden tokens.

```csharp
foreach (string file in Directory.EnumerateFiles(workflowRoot, "*.cs", SearchOption.AllDirectories))
```

### 10. Conditional or Swallowed Assertion Path (`DeterministicAssociationScorerTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:163`
**Row**: H3
**Provenance**: direct-observation

**Issue**: ScoreShouldApplyExternalSenderStrictnessWithoutChangingWeights guards `result.Result.ReasonCodes.ShouldContain(expectedReason.Value)` with `if (expectedReason is not null)` and no `else`, skipping any ReasonCodes assertion for the Permissive row.

**Fix**: Add an `else` branch asserting that strict/paranoid external-sender reason codes are absent (or assert the exact expected ReasonCodes collection from the InlineData table for every row).

```csharp
if (expectedReason is not null)
```

### 11. Conditional or Swallowed Assertion Path (`DeterministicAssociationScorerTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs:214`
**Row**: H3
**Provenance**: direct-observation

**Issue**: ScoreShouldApplyStrictnessToInboundAuthenticityAnomalies guards `result.Result.ReasonCodes.ShouldContain(expectedReason.Value)` with `if (expectedReason is not null)` and no `else`, skipping any ReasonCodes assertion for the Permissive row.

**Fix**: Add an `else` branch asserting that strict/paranoid authenticity anomaly reason codes are absent (or parameterize the full expected ReasonCodes in InlineData).

```csharp
if (expectedReason is not null)
```

### 12. Conditional or Swallowed Assertion Path (`CorrectionPropagationWorkflowBridgeTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/CorrectionPropagationWorkflowBridgeTests.cs:301`
**Row**: H3
**Provenance**: direct-observation

**Issue**: RegisteredWorkflowShouldUseSharedUtcAndAdvanceTimersDespiteStatusPublicationFailures guards the persisted statusStore NextRetryAt assertion with `if (failActive)` and no `else`, skipping verification of persisted NextRetryAt for the two `failActive == false` theory rows.

**Fix**: Add an `else` branch asserting `(await statusStore.TryGetAsync("tenant-alpha", operationId, TestContext.Current.CancellationToken))!.NextRetryAt.ShouldBeNull()` when active status publication succeeds.

```csharp
if (failActive)
```

### 13. Conditional or Swallowed Assertion Path (`CorrectionPropagationManifestTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs:297`
**Row**: H3
**Provenance**: direct-observation

**Issue**: VectorOwnerConfirmsOnlyTheExpectedRebuiltVersion guards attempt-count and idempotent replay assertions with `if (!superseded)` and no `else`, skipping assertions on attempt count and re-call outcome for the `superseded == true` theory row.

**Fix**: Add an `else` branch asserting the expected attempt count and non-confirmed replay behavior when `superseded == true`.

```csharp
if (!superseded)
```

### 14. Conditional or Swallowed Assertion Path (`AssociationAggregateTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:990`
**Row**: H3
**Provenance**: direct-observation

**Issue**: OnlyWorkerCanMarkAndEitherAuthorizedActorCanSkip guards assertions on `marked.Events` behind `if (worker)` with no `else`, leaving the rejection event payload unconstrained for the `worker == false` theory row.

**Fix**: Add an `else` branch asserting `marked.IsRejection.ShouldBeTrue()` and that no `MailboxEmailAssociationMarkedNeedsReview` event was emitted.

```csharp
if (worker)
```

### 15. Conditional or Swallowed Assertion Path (`AssociationProjectionTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:278`
**Row**: H3
**Provenance**: direct-observation

**Issue**: UnfinishedRoutesKeepLinksButCannotAttachEvenWithAProjectHint guards `status.EvidenceRefs.ShouldNotBeEmpty()` behind `if (!pending)` with no `else`, skipping any check on `status.EvidenceRefs` when `pending == true`.

**Fix**: Add an `else` branch asserting `status.EvidenceRefs.ShouldBeEmpty()` when `pending == true` so leaked evidence refs while scoring is pending fail the test.

```csharp
if (!pending) { status.EvidenceRefs.ShouldNotBeEmpty(); }
```

### 16. Conditional or Swallowed Assertion Path (`AssociationProjectionTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:443`
**Row**: H3
**Provenance**: direct-observation

**Issue**: DecisionStatusKeepsBoundActionsAndOnlyAuthorizedEvidence guards the null-DecisionAudit rejection assertion behind `if (kind is AssociationDecisionKind.Resume or AssociationDecisionKind.Skip)` with no `else`, skipping the check for Defer and Reject rows.

**Fix**: Either assert the expected null-DecisionAudit outcome in an `else` branch for Defer and Reject or separate Resume/Skip audit-required contract cases into a dedicated test.

```csharp
if (kind is AssociationDecisionKind.Resume or AssociationDecisionKind.Skip)
```

### 17. Conditional or Swallowed Assertion Path (`AssociationProjectionTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:457`
**Row**: H3
**Provenance**: direct-observation

**Issue**: DecisionStatusKeepsBoundActionsAndOnlyAuthorizedEvidence guards `status.Candidates.ShouldBeEmpty()` behind `if (kind != AssociationDecisionKind.Resume)` with no `else`, skipping verification that `status.Candidates` is populated for the Resume row.

**Fix**: Add an `else` branch asserting `status.Candidates.ShouldHaveSingleItem()` (with expected project id) for `AssociationDecisionKind.Resume`.

```csharp
if (kind != AssociationDecisionKind.Resume) { status.Candidates.ShouldBeEmpty(); }
```

### 18. Conditional or Swallowed Assertion Path (`AssociationProjectionTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:1041`
**Row**: H3
**Provenance**: direct-observation

**Issue**: SparsePropagationRetryAfterNoteRepairsOnlyTheMatchingProjectTransition guards `FailedStoreKeys` and failed-item count assertions behind `if (transition == "failure")` with no `else`, leaving failure markers unasserted for the other four transitions.

**Fix**: Add an `else` branch asserting `before.FailedStoreKeys` is null/empty (or parameterize expected failed count in InlineData and assert unconditionally).

```csharp
if (transition == "failure")
```

### 19. Conditional or Swallowed Assertion Path (`AssociationProjectionTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:1046`
**Row**: H3
**Provenance**: direct-observation

**Issue**: SparsePropagationRetryAfterNoteRepairsOnlyTheMatchingProjectTransition guards `ResponsibleOwnerRole`, `SafeNextAction`, and `IsCorrectedContextStale` assertions behind `if (transition == "completion")` with no `else`, skipping stale-context and owner assertions for the four non-completed transitions.

**Fix**: Add an `else` branch asserting `before.IsCorrectedContextStale.ShouldBeTrue()`, `before.ResponsibleOwnerRole.ShouldNotBeNullOrWhiteSpace()`, and `before.SafeNextAction.ShouldNotBeNullOrWhiteSpace()` (or parameterize them in InlineData).

```csharp
if (transition == "completion")
```

### 20. Conditional or Swallowed Assertion Path (`CorrectionProgressProjectionTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:66`
**Row**: H3
**Provenance**: direct-observation

**Issue**: LateOwnerCompletionReconcilesOnlyItsOperation guards assertions on `final.CompletionStatus`, `final.WorkflowLastFailureCode`, and `final.AuditStatus` behind `if (binding == "matching")` with no `else`, skipping those field-preservation assertions for wrong-tenant, wrong-operation, and wrong-workflow rows.

**Fix**: Add an `else` branch asserting `final.CompletionStatus.ShouldBe(delayed.CompletionStatus)`, `final.WorkflowLastFailureCode.ShouldBe(delayed.WorkflowLastFailureCode)`, and `final.AuditStatus.ShouldBe(delayed.AuditStatus)`.

```csharp
if (binding == "matching")
```

### 21. Conditional or Swallowed Assertion Path (`CorrectionProgressProjectionTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:358`
**Row**: H3
**Provenance**: direct-observation

**Issue**: RoutingExposesOnlyAuthorizedProgressAndBothProjectsRemainBlockedUntilCompletion guards `result.Status` and `IsCorrectedContextStale` assertions inside VerifyProjectsAsync behind `if (!completed)` with no `else`, skipping assertions that status unblocks and staleness clears when `completed == true`.

**Fix**: Add an `else` branch asserting the unblocked `result.Status` and that `result.Items` are no longer marked stale when `completed == true`.

```csharp
if (!completed)
```

### 22. Conditional or Swallowed Assertion Path (`MailboxAssociationProjectionBrowserTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:421`
**Row**: H3
**Provenance**: direct-observation

**Issue**: ReviewRoundSurvivesNavigationWithoutDraftOrReceipt guards `Expect(note).ToHaveValueAsync(string.Empty)` behind `if (stale)` with no `else`, leaving the decision note locator unasserted before refresh when `stale == false`.

**Fix**: Add an `else` branch asserting `await Assertions.Expect(note).ToHaveCountAsync(0).ConfigureAwait(true)` (or expected empty value) when `stale == false`.

```csharp
if (stale) { await Assertions.Expect(note).ToHaveValueAsync(string.Empty).ConfigureAwait(true); }
```

### 23. Conditional or Swallowed Assertion Path (`ParticipantContainmentBrowserTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:53`
**Row**: H3
**Provenance**: direct-observation

**Issue**: ContainmentShowsOnlySafeReviewActionsAndNeverDisplaysAnUnverifiedParty guards `Expect(card).ToContainTextAsync("Directory degraded")` behind `if (!quarantined)` with no `else`, skipping verification of the blocked-reason copy (and absence of 'Directory degraded') for the `quarantined == true` row.

**Fix**: Parameterize the expected blocked-reason text in `[InlineData]` (or add an `else` branch asserting the quarantined blocked-reason text and `Not.ToContainTextAsync("Directory degraded")`).

```csharp
if (!quarantined) { await Assertions.Expect(card).ToContainTextAsync("Directory degraded").ConfigureAwait(true); }
```

### 24. Conditional or Swallowed Assertion Path (`AssociationReviewEffectsTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewEffectsTests.cs:323`
**Row**: H3
**Provenance**: direct-observation

**Issue**: OnlyDefinitiveLateRefusalsReleaseTheSubmittedRound guards `RefusedDecision` and `Review` assertions behind `if (code == "canonical_execution_unavailable" && returned)` with no `else`, skipping `RefusedDecision` checks for all other theory combinations.

**Fix**: Move the expected `RefusedDecision` code and `Review` state into the `[InlineData]` parameter table (or assert both branches with an `else`).

```csharp
if (code == "canonical_execution_unavailable" && returned)
```

### 25. Conditional or Swallowed Assertion Path (`AssociationReviewEffectsTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewEffectsTests.cs:328`
**Row**: H3
**Provenance**: direct-observation

**Issue**: OnlyDefinitiveLateRefusalsReleaseTheSubmittedRound guards `state.Value.Review.ShouldBeSameAs(other)` behind `if (!returned)` with no `else`, skipping verification of `state.Value.Review` before navigation when `returned == true` and `code != "canonical_execution_unavailable"`.

**Fix**: Add an `else` branch asserting the expected `state.Value.Review` state for the `returned == true` rows before `Navigate(first)`.

```csharp
if (!returned) { state.Value.Review.ShouldBeSameAs(other); }
```

### 26. Conditional or Swallowed Assertion Path (`AssociationReviewEffectsTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewEffectsTests.cs:389`
**Row**: H3
**Provenance**: direct-observation

**Issue**: CorrectionEffectShouldSubmitOnlyForLifecyclesTheSurfaceOffers guards the dispatched-action check behind `if (!expectSubmit)` with no `else`, skipping verification of dispatched actions when `expectSubmit == true` (Associated and Corrected rows).

**Fix**: Add an `else` branch asserting `dispatcher.Actions.OfType<AssociationCorrectionSubmittedAction>().ShouldHaveSingleItem()` and `dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>().ShouldBeEmpty()`.

```csharp
if (!expectSubmit)
```

### 27. Conditional or Swallowed Assertion Path (`AssociationReviewEffectsTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewEffectsTests.cs:676`
**Row**: H3
**Provenance**: direct-observation

**Issue**: DeniedBackgroundReadClearsPrivateReviewAfterInvalidCorrectionAsync branches assertions on the system's own output (`if (dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>().SingleOrDefault() is { } invalid)`), accepting either a validation-rejection action or the else path checking IsRefreshing/IsSubmitting; a regression that omits the rejection action can still pass.

**Fix**: Assert the single deterministic expected outcome directly (e.g., `var invalid = dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>().ShouldHaveSingleItem();`) without branching on dispatcher.Actions.

```csharp
if (dispatcher.Actions.OfType<AssociationCorrectionValidationRejectedAction>().SingleOrDefault() is { } invalid)
```

### 28. Conditional or Swallowed Assertion Path (`Story213MailboxRecoveryWorkerTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:98`
**Row**: H3
**Provenance**: direct-observation

**Issue**: ProcessWithRecoveryShouldClassifyAllTenGraphAndWorkerFailureScenarios guards `result.RecoveryClassification.NextRetryAtUtc.ShouldBe(clock.UtcNow.AddSeconds(45))` behind `if (scenario == "throttled")` with no `else`, skipping any NextRetryAtUtc assertion for the other nine scenarios.

**Fix**: Add an `else` branch (or parameterize expected retry scheduling in `[InlineData]`) asserting `NextRetryAtUtc.ShouldBeNull()` for terminal/dead-letter scenarios and the expected scheduled retry time for retryable scenarios.

```csharp
if (scenario == "throttled")
```

### 29. Unreset Shared Suite-Level Mutable State (`RequiredTopologyTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs:8`
**Row**: H4
**Provenance**: direct-observation

**Issue**: Suite-level static field _deadline (TopologyTestDeadline) holds mutable lazy-initialized state (_started = new Lazy<long>(Stopwatch.GetTimestamp)) that is written when the first [Fact] executes and never reset across the five [Fact] methods (lines 12, 18, 24, 30, 36). Each subsequent test receives a smaller remaining budget and throws TimeoutException if prior tests consumed the 25-minute pool, making test pass/fail outcomes depend on execution order.

**Fix**: Replace the static shared TopologyTestDeadline with a per-test instance deadline (or per-test CancellationTokenSource / xUnit Timeout) created fresh for each [Fact], and enforce any whole-lane wall-clock ceiling at the CI job or runner level rather than via unreset static test state.

```csharp
private static readonly TopologyTestDeadline _deadline = new();
```

### 30. Oversize Test File Exceeding 1,000 Lines (`CorrectionPropagationHostedTopologyLiveTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.IntegrationTests/CorrectionPropagationHostedTopologyLiveTests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 1172 lines, exceeding the 1000-line threshold by 172 lines.

**Fix**: Extract DaprSidecarProcess, LiveControlledTopologyState, ControlledLiveOwnerActivity, and InMemoryStreamReader into dedicated fixture files and split scenario runners so the test file stays <= 1000 lines.

```csharp
internal sealed class CorrectionPropagationHostedTopologyLiveTests(ITestOutputHelper output) /* 1172 lines */
```

### 31. Oversize Test File Exceeding 1,000 Lines (`CorrectionLearnedSignalScorerTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 1541 lines, exceeding the 1000-line threshold by 541 lines.

**Fix**: Split M1 learned-signal unit tests, store/bounds tests, and end-to-end projection/aggregate verification into separate focused test files <= 1000 lines each.

```csharp
public sealed class CorrectionLearnedSignalScorerTests /* 1541 lines */
```

### 32. Oversize Test File Exceeding 1,000 Lines (`AssociationScoringOrchestratorTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 1145 lines, exceeding the 1000-line threshold by 145 lines.

**Fix**: Split M0 deterministic orchestrator tests and M1 learned-signal authority/scope overflow tests into separate test files <= 1000 lines each.

```csharp
public sealed class AssociationScoringOrchestratorTests(ITestOutputHelper output) /* 1145 lines */
```

### 33. Oversize Test File Exceeding 1,000 Lines (`GovernedMailboxProvisioningTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 1172 lines, exceeding the 1000-line threshold by 172 lines.

**Fix**: Split service-client grant validation, aggregate rotation/TTL lifecycle, and mailbox activation evaluator/coordinator tests into separate files <= 1000 lines each.

```csharp
public sealed class GovernedMailboxProvisioningTests /* 1172 lines */
```

### 34. Oversize Test File Exceeding 1,000 Lines (`Story213RecoveryEndStateTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 1082 lines, exceeding the 1000-line threshold by 82 lines.

**Fix**: Split failure classification, intake retry convergence, association successor reprocessing, duplicate artifact suppression, and audit lineage reconstruction tests into focused files <= 1000 lines each.

```csharp
public sealed class Story213RecoveryEndStateTests /* 1082 lines */
```

### 35. Oversize Test File Exceeding 1,000 Lines (`AssociationAggregateTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 1257 lines, exceeding the 1000-line threshold by 257 lines.

**Fix**: Split aggregate scoring, human decision/deferral/resume, annotation, and correction-transition tests into focused files <= 1000 lines each.

```csharp
public static class AssociationAggregateTests /* 1257 lines */
```

### 36. Oversize Test File Exceeding 1,000 Lines (`AssociationProjectionTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 2076 lines (up +2 from 2074 lines after the lines 1765-1795 redaction update), exceeding the 1000-line threshold by 1076 lines.

**Fix**: Split into focused projection test files by capability (e.g., AssociationProjectionRoutingTests.cs, AssociationProjectionDecisionBackfillTests.cs, AssociationProjectionCorrectionPropagationTests.cs) so each file stays <= 1000 lines.

```csharp
public sealed class AssociationProjectionTests /* 2076 lines */
```

### 37. Oversize Test File Exceeding 1,000 Lines (`AssociationReviewSurfaceAcceptanceE2ETests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 1382 lines, exceeding the 1000-line threshold by 382 lines.

**Fix**: Split into focused browser acceptance suites by surface capability (e.g., NeedsReview/Deferred/Skip, Freshness/Deferrals, Story 2.10 Correction, and Correction Progress) so each file stays <= 1000 lines.

```csharp
public sealed class AssociationReviewSurfaceAcceptanceE2ETests /* 1382 lines */
```

### 38. Oversize Test File Exceeding 1,000 Lines (`AssociationReviewEffectsTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewEffectsTests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 1261 lines, exceeding the 1000-line threshold by 261 lines.

**Fix**: Split Fluxor load/decision effect tests and correction/reconciliation effect tests into separate test files <= 1000 lines each, extracting shared test doubles into a dedicated helper file.

```csharp
public sealed class AssociationReviewEffectsTests /* 1261 lines */
```

### 39. Oversize Test File Exceeding 1,000 Lines (`GraphMailboxIntakeWorkerTests.cs`)

**Severity**: P1 (High)
**Location**: `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/GraphMailboxIntakeWorkerTests.cs:1`
**Row**: H5
**Provenance**: direct-observation

**Issue**: File is 1181 lines, exceeding the 1000-line threshold by 181 lines.

**Fix**: Split Graph header/authenticity mapping tests, mailbox source control/rate-limit tests, and worker fakes into focused files <= 1000 lines each.

```csharp
public sealed class GraphMailboxIntakeWorkerTests /* 1181 lines */
```

### P2 — Medium Priority (24 findings)

### 40. Repeated Inline Domain Payload Literal (`CorrectionLearnedSignalScorerTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:308`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 12-argument AssociationScoringInput payload is constructed inline 5 times (lines 308, 521, 822, 964, and 1078) bypassing the file's own ScoringInput(...) helper, alongside 3 repeated inline ScoreMailboxMessageAssociation + AssociationRoutingAudit + CommandEnvelope payload triples (lines 335-364, 558-587, and 856-885).

**Fix**: Extend the existing ScoringInput(...) helper with optional signals/requiredEvidence parameters and extract a BuildScoreCommitEnvelope(...) helper to remove the repeated 30-line command/audit/envelope blocks.

```csharp
AssociationScoringInput nextInput = new(
            NextAssociationId,
            NextIntakeId,
            "mailbox-001",
```

### 41. Repeated Inline Domain Payload Literal (`CommandGatewayAdmissionApiE2ETests.Story213.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs:88`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 10-argument ReprocessEmailAssociation command payload is constructed inline 6 times across lines 88, 96, 104, 129, 137, and 275 with repeated ReviewId/ReviewIntake/capture/slot/schema literals.

**Fix**: Extract a local CreateReprocessCommand(...) helper or build one baseline ReprocessEmailAssociation and derive negative test variants with C# `with { ... }` expressions.

```csharp
var wrongSuccessor = new ReprocessEmailAssociation(
            ReviewId, AssociationWorkflowId.New().Value, ReviewIntake, capture.CaptureDigest,
            capture.SourceVersion, DecisionSchema, skipSlot, 1, "policy-updated", skipDelivery);
```

### 42. Repeated Inline Domain Payload Literal (`CommandGatewayTests.Iteration8.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Iteration8.cs:395`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 12-field ContractDeferEmailProjectAssociation command payload is constructed inline 3 times (lines 395, 422, and 587) with repeated literal properties despite existing decision command helpers in the file.

**Fix**: Extract a local DeferCommand(...) factory helper (or reuse ReviewScopeCommand) and override only RevisitAt/DecisionNote with `with { ... }`.

```csharp
new ContractDeferEmailProjectAssociation(valid.AssociationId, valid.IntakeId, ContractAssociationDecisionKind.Defer,
                null, valid.CandidateEvidenceFingerprint, 1, valid.SchemaVersion)
            {
```

### 43. Repeated Inline Domain Payload Literal (`AssociationScoringOrchestratorTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs:690`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 22-argument CorrectionLearnedSignalRecord domain payload is constructed inline 7 times across tests (lines 690, 732, 783, 872, 895, 918, and 994) with nearly identical literal fields.

**Fix**: Extract a local ValidLearnedSignal(string signalId, string targetProjectId, double weight = 0.20, ...) helper factory (matching CorrectionLearnedSignalScorerTests.ValidLearnedSignal) so tests specify only the fields under test.

```csharp
await learnedStore.RecordAsync(new CorrectionLearnedSignalRecord(
            "sig-reinforce",
            Tenant,
            "project-001",
```

### 44. Repeated Inline Domain Payload Literal (`CorrectionPropagationWorkflowBridgeTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/CorrectionPropagationWorkflowBridgeTests.cs:90`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 13-argument CorrectionPropagationRequest payload is constructed inline 4 times (lines 90, 141, 199, and 271) with identical tenant/actor/project/correlation literals, paired with 4 identical inline CommandSubmissionResponse payloads (lines 72, 121, 179, and 250).

**Fix**: Extract CreateAcceptedSubmission(...) and CreatePropagationRequest(...) factory helpers (plus a shared workflow activation helper) to eliminate the repeated literal payloads.

```csharp
CorrectionPropagationRequest request = new("tenant-alpha", "actor-alpha", "01ARZ3NDEKTSV4RRFFQ69G5FAV", accepted.CommandId,
            "correction-1", context.InstanceId, "project-001", "project-002", 3, correlationId,
            context.UtcNow, context.UtcNow.AddMinutes(10), OperationId: operationId);
```

### 45. Repeated Inline Domain Payload Literal (`Story213RecoveryEndStateTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:168`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 7-argument RetryMailboxIntake command payload is constructed inline 10 times (lines 168, 197, 208, 215, 223, 231, 614, 654, 666, and 674), and the 30+-argument PublishedAssociationEvent payload is constructed inline 3 times (lines 306, 365, and 796).

**Fix**: Extract RetryIntakeCommand(...) and PublishedEvent(...) local factory helpers so each test passes only the varying revision, reason code, or lifecycle state.

```csharp
RetryMailboxIntake cmd = new(
                retryId,
                SourceIntakeId,
                MailboxId,
```

### 46. Repeated Inline Domain Payload Literal (`AssociationCorrectionContainmentTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs:462`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The CommandSubmissionRequest domain envelope is constructed inline 3 times (lines 462, 487, and 552) with identical RequestSchemaVersion and CommandType/CommandId structure, bypassing the existing Submission(ClaimsPrincipal, object) helper at line 671.

**Fix**: Extend the existing Submission(...) helper with an optional commandId/commandType parameter so raw JsonElement command tests reuse it instead of duplicating CommandSubmissionRequest initializers.

```csharp
new Generated.CommandSubmissionRequest
                {
                    CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FE1",
                    CommandType = nameof(ExecuteApprovedAIAction),
                    Command = pascalCaseCommand,
```

### 47. Repeated Inline Domain Payload Literal (`AssociationAggregateTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs:136`
**Row**: M2
**Provenance**: direct-observation

**Issue**: Human decision command payloads are constructed inline repeatedly across tests despite a CorrectionCommand(...) helper existing in the same file: AssociateEmailToProject 6 times (lines 136, 179, 237, 269, 1154, and 1219), RejectEmailProjectAssociation 4 times (lines 227, 247, 963, and 1168), DeferEmailProjectAssociation 3 times (lines 931, 942, and 1177), and AddWorkflowResolutionAnnotation 4 times (lines 1020, 1077, 1095, and 1183).

**Fix**: Extract concise factory helpers (ConfirmCommand, RejectCommand, DeferCommand, AnnotationCommand) mirroring the existing CorrectionCommand helper at line 1237.

```csharp
AssociateEmailToProject command = new(
            AssociationId,
            IntakeId,
            "project-001",
            AssociationDecisionKind.Associate,
```

### 48. Repeated Inline Domain Payload Literal (`CorrectionProgressProjectionTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs:120`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 7-argument QueryEnvelope wrapping serialized AssociationRoutingStatusQuery bytes is constructed inline 3 times across tests (lines 120, 250, and 604) with identical domain, queryType, actor, and JSON serializer wiring.

**Fix**: Extract a CreateRoutingStatusQueryEnvelope(string tenantId, string associationId, string correlationId) helper method.

```csharp
var envelope = new Hexalith.EventStore.Contracts.Queries.QueryEnvelope(first.TenantId, "chatbot", first.AssociationId,
            query.QueryType, JsonSerializer.SerializeToUtf8Bytes(new AssociationRoutingStatusQuery(first.AssociationId, null)),
            current.CorrelationId, "actor-alpha");
```

### 49. Repeated Inline Domain Payload Literal (`AssociationDecisionRecordingE2ETests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:276`
**Row**: M2
**Provenance**: direct-observation

**Issue**: Three domain payload shapes are constructed inline three or more times across ConfigureTwoCandidates, ConfigureFailClosedExpiredAuditUnavailable, and ConfigureTerminalDecided: Generated.AssociationEvidenceReference 4 times (lines 276, 286, 355, and 365), Generated.MailboxAssociationContextStatus 3 times (lines 314, 387, and 431), and Generated.AssociationCandidate 3 times (lines 323, 334, and 396).

**Fix**: Extract local CreateEvidence(...), CurrentContext(long sourceVersion), and CreateCandidate(...) factory helpers so each scenario configures only the varying evidence, freshness, or candidate fields.

```csharp
Generated.AssociationEvidenceReference alphaEvidence = new()
```

### 50. Repeated Inline Domain Payload Literal (`CorrectionPropagationContractE2ETests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:338`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The Generated.AssociationCorrectionProgress domain payload is constructed inline 3 times across ConfigureCorrecting, ConfigureDelayed, and ConfigureCorrected (lines 338, 376, and 415) repeating the same 4 store items (association-routing, evidence-snapshot, operation-status, ai-context-readiness), SourceVersion, and StartedAtUtc wiring (alongside duplicated P2 AssociationCorrectionIncident literals at lines 389 and 430).

**Fix**: Extract a CreateCorrectionProgress(...) factory helper (and a P2Incident(DateTimeOffset startedAt) helper) mirroring the existing ConfigurePropagationBase and Item helpers.

```csharp
status.CorrectionProgress = new Generated.AssociationCorrectionProgress
```

### 51. Repeated Inline Domain Payload Literal (`DuplicateRetryFailureStatesE2ETests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:54`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 23-25-property Generated.OperationStatus payload is constructed inline 3 times across tests (lines 54, 169, and 349) and the 26-28-property Generated.ProjectConversationItem FailureState payload is constructed inline 3 times across tests (lines 90, 202, and 378) with repeated boilerplate correlation, mailbox, conversation, catalog, redaction, and attempt fields.

**Fix**: Extract CreateOperationStatus(...) and CreateFailureConversationItem(...) factory helpers so each test overrides only the scenario-specific lifecycle, failure reason, and retry fields.

```csharp
OperationStatusRead = (id, _) => Task.FromResult(new Generated.OperationStatus
```

### 52. Repeated Inline Domain Payload Literal (`MailboxAssociationProjectionBrowserTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:115`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The MailboxAssociationContextStatus payload (`status.MailboxAssociationContext = new() { State = ..., SourceVersion = ..., CorrelationId = ..., NextSafeAction = ... }`) is constructed inline 6 times across tests (lines 115, 171, 361, 453, 614, and 731).

**Fix**: Extract a CurrentContext(long version, string correlationId) helper (matching AssociationReviewSurfaceAcceptanceE2ETests.CurrentContext).

```csharp
status.MailboxAssociationContext = new()
                {
                    State = GatewayContextState.Current,
                    SourceVersion = status.SourceVersion,
                    CorrelationId = status.CorrelationId,
```

### 53. Repeated Inline Domain Payload Literal (`AssociationReviewStory29Tests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:31`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 12-field AssociationReviewState record is constructed inline 4 times (lines 31, 180, 223, and 325), and CommandSubmissionResponse with identical hardcoded ULIDs (`01ARZ3NDEKTSV4RRFFQ69G5FCM`, `01ARZ3NDEKTSV4RRFFQ69G5FAW`) is constructed inline 3 times (lines 305, 412, and 435).

**Fix**: Extract CreateSubmittingState(...) and AcceptedSubmissionResponse(...) factory helpers so tests mutate only the properties relevant to each scenario.

```csharp
var state = new MutableState(new AssociationReviewState(
            IsLoading: false,
            IsSubmitting: true,
            Review: review,
            SelectedCandidateId: "project-a",
```

### 54. Repeated Inline Domain Payload Literal (`Story213RecoverySurfaceTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs:157`
**Row**: M2
**Provenance**: direct-observation

**Issue**: The 23-argument AssociationReviewModel domain payload is constructed inline 4 times (lines 157, 220, 281, and 334) with repeated boilerplate literals, and MailboxAssociationContextStatus is constructed inline 4 times (lines 51, 118, 229, and 289).

**Fix**: Extract CreateReviewModel(...) and CurrentMailboxContext(long sourceVersion) local helpers and derive test-specific overrides with C# `with { ... }` expressions.

```csharp
AssociationReviewModel blocked = new(
            PredecessorId, IntakeId, "mbx-1", "conv-1", null, "Skipped", "skipped", "fail-closed", 0,
            [], [], [], ["not-authorized"], [], "policy-v1", "kernel-v1", DateTimeOffset.UtcNow,
            "m365-mailbox-intake", "metadata_only", "collaboration_input", "schema-v1", 1, CorrelationId)
```

### 55. Multi-Concern Test Covering Unrelated Subjects (`CorrectionPropagationHostedTopologyLiveTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.IntegrationTests/CorrectionPropagationHostedTopologyLiveTests.cs:63`
**Row**: M3
**Provenance**: direct-observation

**Issue**: Single test entry point (invoked by one [Fact] in RequiredTopologyTests.cs:37) runs sidecar metadata/health checks plus 6 unrelated end-to-end scenarios sequentially (success, crash-restart, duplicate start, transient failure + lease expiry, SLO delay + P2 escalation, and poison dead-letter + multi-tenant fairness); any earlier failure prevents remaining scenarios from running.

**Fix**: Expose each scenario as an independent test case sharing a class/collection topology fixture (or separate test invocations) so each scenario reports pass/fail independently.

```csharp
internal async Task RunHostedTopologySixScenarioMatrixAsync(CancellationToken cancellationToken)
```

### 56. Multi-Concern Test Covering Unrelated Subjects (`CorrectionLearnedSignalScorerTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs:1000`
**Row**: M3
**Provenance**: direct-observation

**Issue**: Single 111-line [Fact] executes 4 completely independent M1 scoring scenarios numbered (1)-(4) with separate inputs: all-null & cross-tenant redaction, 0.0 ceiling no-op, AutoAssociated conflict pre-scan downgrade, and tie-breaking re-ranking/ReasonPrecedence.

**Fix**: Split sections (1), (2), (3), and (4) into four dedicated [Fact] tests so each invariant fails independently.

```csharp
public void ZeroContributionNoOpAllNullSignalsAndAutoConflictPreScanRespectM1InvariantsAndReasonPrecedence()
```

### 57. Multi-Concern Test Covering Unrelated Subjects (`Story213RecoveryEndStateTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs:459`
**Row**: M3
**Provenance**: direct-observation

**Issue**: Single 165-line [Fact] asserts duplicate suppression across 8 unrelated command/artifact families (CaptureMailboxMessageIntake, ExecuteApprovedOutboundDraft, CorrectEmailProjectAssociation, RecordProjectConversationMessage, CaptureTaskIntent, ProposeAIAction, RequestFailedWorkflowRetry, and RetryMailboxIntake) using separate aggregate states.

**Fix**: Split into one focused [Fact] per artifact/command family so failures immediately identify the regressing command handler or coarse-idempotency rule.

```csharp
public async Task DuplicateSourceDeliveryShouldProduceZeroDuplicateDownstreamArtifacts()
```

### 58. Multi-Concern Test Covering Unrelated Subjects (`AssociationReviewSurfaceAcceptanceE2ETests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:403`
**Row**: M3
**Provenance**: direct-observation

**Issue**: Single [Fact] tests 3 unrelated browser behaviors sequentially (F2 route leave/re-entry fresh read, F1 403 authority denial clearing state, and F7 rapid double-confirm idempotency on a second RealRenderFixture host at line 461), so a failure does not localize which behavior regressed.

**Fix**: Split into 3 independent [Fact] tests: RouteLeaveAndReentryForcesFreshAuthorizedRead, AuthorityDenialOnSubmitClearsPrivateReviewState, and RapidDoubleConfirmEmitsSingleSubmission.

```csharp
public async Task DeferralsF1AuthorityDenialF2LeaveReentryAndF7DoubleConfirmHoldInBrowser()
```

### 59. Multi-Concern Test Covering Unrelated Subjects (`AssociationReviewSurfaceAcceptanceE2ETests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:626`
**Row**: M3
**Provenance**: direct-observation

**Issue**: Single 164-line [Fact] spins up 3 separate RealRenderFixture hosts to assert 7 unrelated UI states/workflows (cold loading aria-busy, 403 unauthorized error, F4 timeout reconciliation lock, Defer, eligible Resume, Reject all, and 409 conflict reload).

**Fix**: Split into separate [Fact] tests per concern (ColdLoadingState, UnauthorizedRedactedLoad, TimeoutReconciliationLock, DeferAndEligibleResume, RejectAll, and ConflictReload).

```csharp
public async Task LoadingUnauthorizedConflictReconciliationRejectDeferAndEligibleResumePassAxe()
```

### 60. Multi-Concern Test Covering Unrelated Subjects (`AssociationReviewSurfaceAcceptanceE2ETests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:869`
**Row**: M3
**Provenance**: direct-observation

**Issue**: Single 192-line [Theory] mutates a shared `phase` variable and invokes `page.ReloadAsync()` 4 times to test 6+ unrelated Story 2.10 subjects (non-modal rendering, missing-target/unsafe-rationale validation, F4 timeout reconciliation, eligible commit, 409 conflict reload, 403 denial clearing, and ineligible state).

**Fix**: Split into focused tests per Story 2.10 scenario so each test exercises one state transition without mutating shared phase state across reloads.

```csharp
public async Task Story210CorrectionEntryCommitValidationConflictTimeoutAndAuthDenialPassAxe(string language)
```

### 61. Multi-Concern Test Covering Unrelated Subjects (`DuplicateRetryFailureStatesE2ETests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:161`
**Row**: M3
**Provenance**: direct-observation

**Issue**: Single 167-line [Fact] sequentially navigates to and asserts 3 independent Blazor routes backed by 3 separate FakeChatBotClient delegates with zero shared state: (1) /governed-operations/{RetryOperationId} rendering rejected idempotency_conflict_retry operation detail, (2) /projects/project-alpha/conversation rendering an accepted-retry failure card, and (3) /association-review/{AssociationId} submitting a candidate association to trigger a 409 conflict banner and authoritative refresh recovery.

**Fix**: Split into 3 independent [Fact] tests (one for GovernedOperationDetail conflict display, one for ProjectConversation retry-accepted rendering, and one for AssociationReview 409 conflict + refresh recovery) so each surface fails and reports independently.

```csharp
public async Task RetryAdmission_ReplaysAcceptedRetryAndRejectsConflictingDuplicate()
```

### 62. Multi-Concern Test Covering Unrelated Subjects (`DuplicateRetryFailureStatesE2ETests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:339`
**Row**: M3
**Provenance**: direct-observation

**Issue**: Single 175-line [Fact] sequentially navigates to and asserts 3 independent Blazor routes backed by 3 separate FakeChatBotClient delegates with zero shared state: (1) /governed-operations/{TerminalOperationId} confirming terminal retry_exhausted and unavailable retry banner, (2) /projects/project-alpha/conversation verifying terminal failure supersession and unavailable audit explanation, and (3) /association-review/{AssociationId} submitting ReprocessEmailAssociation while keeping the original record terminal Failed.

**Fix**: Split into 3 independent [Fact] tests (GovernedOperationDetail terminal exhaustion, ProjectConversation terminal supersession/audit-unavailable item, and AssociationReview linked reprocess workflow) so failures localize immediately.

```csharp
public async Task RetryExhaustion_ReprocessCreatesNewWorkflowWithoutMutatingTerminalRecord()
```

### 63. Multi-Concern Test Covering Unrelated Subjects (`MailboxAssociationProjectionBrowserTests.cs`)

**Severity**: P2 (Medium)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:688`
**Row**: M3
**Provenance**: direct-observation

**Issue**: Single 154-line [Fact] verifies 4 unrelated concerns sequentially (Q57 503 pending-competition draft retention, Q56 409 stale-evidence resume recovery, Q58 distinct correction-target exclusion, and route-change state reset).

**Fix**: Split Q57, Q56, Q58, and route-change cleanup into independent [Fact] methods.

```csharp
public async Task PendingCompetitionPreservesDraftStaleResumeRecoversAndCorrectionRequiresDistinctDestination()
```

### P3 — Low Priority (14 findings)

### 64. Fragile CSS or Implementation-Coupled Selector (`AssociationDecisionRecordingE2ETests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:39`
**Row**: L1
**Provenance**: direct-observation

**Issue**: Locates interactive inputs, radios, status banners, and containers via CSS ids, classes, and descendant tags (NoteSelector `fluent-textarea[id$='association-decision-note'] textarea` at line 39, `#association-candidate-radio-0` at lines 75 and 227, `#association-review-accepted` at line 91, `#association-review-status` at lines 111 and 183, `[data-chatbot-stable-id$='association-action-choose-candidate'] .chatbot-governed-action__reason` at line 162, and `.chatbot-association-review__body` at line 267) where ARIA role, label, or `data-chatbot-stable-id` / `data-chatbot-association-candidate` locators are rendered by the Blazor components.

**Fix**: Replace CSS id/class and descendant `textarea` selectors with Playwright `GetByLabel(...)`, `GetByRole(AriaRole.Radio, ...)` / `[data-chatbot-association-candidate=...]`, and `[data-chatbot-stable-id='association-review-accepted']` / `[data-chatbot-stable-id='association-review-status']` locators (keeping `.fluent-layout` only for the CSS grid layout check).

```csharp
private const string NoteSelector = "fluent-textarea[id$='association-decision-note'] textarea";
```

### 65. Fragile CSS or Implementation-Coupled Selector (`AssociationReviewSurfaceAcceptanceE2ETests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs:85`
**Row**: L1
**Provenance**: direct-observation

**Issue**: Locates interactive and semantic DOM elements using CSS ids, classes, and descendant tag selectors (e.g., `#association-candidates-group` at line 85 even though line 86 asserts `role="radiogroup"`, `#association-candidate-radio-0`/`1` at lines 89-90, `fluent-textarea[id$='association-decision-note'] textarea` at line 39, `#association-decision-reason input` at line 253, `.chatbot-association-review__body` at line 646, `#association-refresh` at lines 607/760/993, and `.chatbot-association-correction` at lines 1126/1241) where role-, label-, or `data-chatbot-stable-id` locators are available.

**Fix**: Prefer Playwright role/label locators (`GetByRole(AriaRole.RadioGroup, ...)`, `GetByRole(AriaRole.Radio, ...)`, `GetByLabel(...)`, `GetByRole(AriaRole.Button, ...)`) or explicit `data-chatbot-stable-id` attributes rather than CSS ids/classes and descendant tag selectors (keep `.fluent-layout` only for the CSS grid layout check).

```csharp
ILocator group = page.Locator("#association-candidates-group");
```

### 66. Fragile CSS or Implementation-Coupled Selector (`CorrectionPropagationContractE2ETests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs:35`
**Row**: L1
**Provenance**: direct-observation

**Issue**: Locates correction controls, banners, and sections via CSS tag/id/class and descendant selectors (`fluent-button[id$='correction-target-0']` at line 35, `fluent-textarea[id$='association-correction-rationale'] textarea` at line 36, `.chatbot-association-correction` at lines 94 and 160, `#association-refresh` at lines 116 and 171, `.chatbot-governed-action__reason` at line 213, `#association-review-failed` at line 256, and `.chatbot-association-review__body` at line 285) where ARIA role, label, or `data-chatbot-stable-id` locators are rendered by the Blazor components.

**Fix**: Use `GetByRole(AriaRole.Radio, new() { Name = ProjectBeta })`, `GetByLabel(...)` for rationale, `GetByRole(AriaRole.Button, ...)` for Refresh, `GetByRole(AriaRole.Region, ...)` for the correction section, and `[data-chatbot-stable-id='association-review-failed']` instead of CSS ids, classes, and descendant tag selectors (keeping `.fluent-layout` only for the CSS grid layout check).

```csharp
private const string CorrectionTarget0Selector = "fluent-button[id$='correction-target-0']";
```

### 67. Fragile CSS or Implementation-Coupled Selector (`DuplicateRetryFailureStatesE2ETests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs:138`
**Row**: L1
**Provenance**: direct-observation

**Issue**: Locates interactive controls and status banners via CSS classes, ids, and raw DOM tag queries (`document.querySelectorAll('.operation-detail input, .operation-detail button')` at line 138, `#association-candidate-radio-0` at line 319, `#association-review-conflict` at line 323, `#association-refresh` at line 325, `#association-review-refreshed` at line 326, `#association-review-status` at lines 327 and 496, `#operation-detail-retry-unavailable` at line 468, `#association-decision-reason input` at line 492, and `#association-review-accepted` at line 495) where ARIA role, label, or `data-chatbot-stable-id` locators are available.

**Fix**: Use `detail.GetByRole(AriaRole.Button)` / `detail.GetByRole(AriaRole.Textbox)` scoped inside `section[aria-labelledby='operation-detail-title']`, `GetByRole(AriaRole.Radio, ...)` / `GetByRole(AriaRole.Button, ...)`, `GetByLabel(...)` for the reprocess reason input, and `[data-chatbot-stable-id=...]` locators for status banners (keeping `.fluent-layout` only for the CSS grid layout check).

```csharp
(await page.EvaluateAsync<int>("() => document.querySelectorAll('.operation-detail input, .operation-detail button').length")).ShouldBe(0);
```

### 68. Fragile CSS or Implementation-Coupled Selector (`MailboxAssociationProjectionBrowserTests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs:80`
**Row**: L1
**Provenance**: direct-observation

**Issue**: Locates interactive inputs, status banners, and containers using CSS ids, classes, and descendant tag selectors (e.g., `#association-discard-warning` at line 80, `fluent-textarea[id$='association-decision-note'] textarea` at line 30, `#association-decision-reason input` at lines 134/269/532/797, `#association-refresh` at lines 146/153/205/417/509/802/817, `.chatbot-association-candidate-list` at lines 554/651, `.chatbot-why-project-panel` at line 651, and `.chatbot-association-correction` at line 832) where role-, label-, or `data-chatbot-stable-id` locators are available.

**Fix**: Replace CSS id/class and descendant `input`/`textarea` selectors with `GetByRole`, `GetByLabel`, or `data-chatbot-stable-id` locators (keeping `.fluent-layout` only for the CSS grid layout assertion).

```csharp
await Assertions.Expect(page.Locator("#association-discard-warning")).ToContainTextAsync(warning).ConfigureAwait(true);
```

### 69. Fragile CSS or Implementation-Coupled Selector (`ParticipantContainmentBrowserTests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs:50`
**Row**: L1
**Provenance**: direct-observation

**Issue**: Locates the participant conversation card by CSS class `.chatbot-participant-conversation-item` rather than an ARIA role/label or stable `data-chatbot-*` attribute.

**Fix**: Locate the participant card via an accessible role/region label or a stable `data-chatbot-*` test attribute so styling/class refactors do not break the E2E test.

```csharp
ILocator card = page.Locator(".chatbot-participant-conversation-item").First;
```

### 70. Fragile CSS or Implementation-Coupled Selector (`Story213RecoveryStatusBrowserE2ETests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs:133`
**Row**: L1
**Provenance**: direct-observation

**Issue**: Locates form controls and status elements via CSS id/class and descendant tags (`#association-decision-reason input` at line 133, `#association-review-accepted` at line 135, `#operation-detail-retry-unavailable` at line 238, and `document.querySelectorAll('.operation-detail input, .operation-detail button')` at line 239) where role-, label-, or `data-chatbot-stable-id` locators are available.

**Fix**: Use `GetByLabel(...)` for the decision reason input, `GetByRole(AriaRole.Status/Alert)` or `data-chatbot-stable-id` for status banners, and `detail.GetByRole(AriaRole.Button)` / `detail.GetByRole(AriaRole.Textbox)` scoped inside the `section[aria-labelledby='operation-detail-title']` landmark.

```csharp
await page.Locator("#association-decision-reason input").FillAsync("policy-updated");
```

### 71. Fragile CSS or Implementation-Coupled Selector (`WhyProjectCorrectionProgressBrowserTests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs:35`
**Row**: L1
**Provenance**: direct-observation

**Issue**: Locates interactive buttons and panels by structural tag hierarchy and CSS classes (`panel.Locator("header fluent-button")` at lines 35 and 66, `.chatbot-association-correction` at line 42, and `.chatbot-approval-conversation-item fluent-button[data-chatbot-approval-evidence-freshness]` at line 80) where role-, label-, or `data-chatbot-*` locators are available.

**Fix**: Use `panel.GetByRole(AriaRole.Button, ...)` for the panel header close button and `data-chatbot-*` / ARIA region locators instead of CSS class prefixes and structural tag chains.

```csharp
await panel.Locator("header fluent-button").FocusAsync().ConfigureAwait(true);
```

### 72. Unexplained Magic Literal in Assertion or Setup (`MailboxSourceRecordLeakageScanTests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.Conformance.Tests/MailboxSourceRecordLeakageScanTests.cs:60`
**Row**: L6
**Provenance**: direct-observation

**Issue**: Unexplained domain string literal `"109"` is passed positionally into MailboxAuthenticationResultSnapshot (alongside positional `365` at line 113 in MailboxSourceDataClassContract) with no named parameter, constant, or comment explaining its domain meaning.

**Fix**: Use named arguments or constants (e.g., `CompositeAuthReasonCode: "109"` with a brief comment explaining the M365 compauth reason code, and `RetentionDays: 365`).

```csharp
"109",
```

### 73. Unexplained Magic Literal in Assertion or Setup (`CommandGatewayTests.Iteration8.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Iteration8.cs:354`
**Row**: L6
**Provenance**: direct-observation

**Issue**: Unexplained numeric literal `80` in `r.Length == 80` encodes domain digest-reference formatting (`"original-digest:".Length + 64` SHA-256 hex characters) with no named constant or comment.

**Fix**: Express the expected length symbolically (e.g., `const int Sha256HexLength = 64; const string OriginalDigestPrefix = "original-digest:";` and assert `r.Length == OriginalDigestPrefix.Length + Sha256HexLength`).

```csharp
attempt.EvidenceReferences.ShouldContain(static r => r.StartsWith("original-digest:", StringComparison.Ordinal) && r.Length == 80);
```

### 74. Unexplained Magic Literal in Assertion or Setup (`AssociationCalibrationValidatorTests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationCalibrationValidatorTests.cs:79`
**Row**: L6
**Provenance**: direct-observation

**Issue**: Unexplained domain boundary literals (`Count = 39` at line 79, `91`/`29` at lines 81-82, `281` at line 84, `40` at line 90, `9` at line 125, `161`/`19` at line 134, and `100`/`90`/`160` at lines 146-147) encode calibration sample-size, partition-share, precision/recall, and Wilson lower-bound thresholds without named constants or comments.

**Fix**: Define named constants (or reference validator threshold constants) and compute boundary offsets explicitly (e.g., `MinPartitionCount - 1`, `MaxPartitionShareCount + 1`) so readers can see why each threshold fails.

```csharp
"too-few-total" => Replace(rows, anomaly with { Count = 39, IndependentlyAdjudicatedCount = 39, SyntheticCount = 39 }),
```

### 75. Unexplained Magic Literal in Assertion or Setup (`AssociationDecisionRecordingE2ETests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs:236`
**Row**: L6
**Provenance**: direct-observation

**Issue**: Unexplained numeric literal `24f` in `box.Height.ShouldBeGreaterThanOrEqualTo(24f, ...)` encodes the WCAG 2.2 AA SC 2.5.8 minimum target size (24 CSS pixels) with no named constant or explanatory comment.

**Fix**: Extract a named constant (e.g., `private const float WcagMinimumTargetSizePx = 24f;`) explaining the WCAG 2.2 AA minimum target-size threshold.

```csharp
box.Height.ShouldBeGreaterThanOrEqualTo(24f, $"{selector} at {width}x{height} {locale}");
```

### 76. Unexplained Magic Literal in Assertion or Setup (`AssociationReviewStory29Tests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs:486`
**Row**: L6
**Provenance**: direct-observation

**Issue**: Unexplained numeric literal `31` in `observed.AddMinutes(31)` carries domain meaning (exceeding the evidence freshness expiration window) with no constant or comment.

**Fix**: Extract a named constant (e.g., `TimeSpan PastEvidenceExpiryOffset = TimeSpan.FromMinutes(31);` or reference the domain expiry TTL constant `+ TimeSpan.FromMinutes(1)`).

```csharp
var expiredReview = CreateReview("expired", observed.AddMinutes(31));
```

### 77. Unexplained Magic Literal in Assertion or Setup (`Story213MailboxRecoveryWorkerTests.cs`)

**Severity**: P3 (Low)
**Location**: `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs:165`
**Row**: L6
**Provenance**: direct-observation

**Issue**: Unexplained domain retry-profile literals `5000` (5-second initial backoff in ms) and `15` (15-minute max backoff) are hardcoded in the backoff-cap calculation instead of reading the RetryProfileCatalog baseline, even though `RetryProfileCatalog.MinJitterFloor` is referenced on the very next line.

**Fix**: Read `RetryProfileSpecification baseline = RetryProfileCatalog.GetBaseline(RecoveryOperationFamily.MailboxIntake);` and compute `Math.Min(baseline.InitialBackoff.TotalMilliseconds * Math.Pow(2, attempt - 1), baseline.MaxBackoff.TotalMilliseconds)`.

```csharp
TimeSpan expectedCap = TimeSpan.FromMilliseconds(Math.Min(5000 * Math.Pow(2, attempt - 1), TimeSpan.FromMinutes(15).TotalMilliseconds));
```

### Advisory Observations

- Eliminate conditional assertions in parameterized [Theory] tests (add explicit `else` branches or move expected outcomes into `[InlineData]` tables) and never branch assertions on SUT output (`AssociationReviewEffectsTests.cs:676`).
- Replace live SystemClock / DateTime.UtcNow in time-bounded authority, JWT expiry, and SLO scheduling fixtures with frozen controllable clocks (`TrustedAuthorityClock` / fake `TimeProvider`).
- Replace the bare 750 ms startup `Task.Delay` in `CorrectionPropagationHostedTopologyLiveTests.cs:572` with bounded readiness polling.
- Add non-empty file-scan checks to `Directory.EnumerateFiles` architecture/conformance loops and assert specific violation messages in `ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185`.
- Replace the static shared TopologyTestDeadline in RequiredTopologyTests.cs with per-test timeout budgets so each live topology [Fact] is independent of test execution order, delegating lane-wide duration ceilings to the CI job runner.
- Split the 10 oversize test files (>1000 lines, led by AssociationProjectionTests.cs at 2076 lines and CorrectionLearnedSignalScorerTests.cs at 1541 lines) into focused suites by capability or lifecycle phase.
- Extract shared/local factory helpers for repeated multi-argument domain payloads across the 15 affected files (including the newly rewritten E2E suites repeating AssociationEvidenceReference 4x, MailboxAssociationContextStatus 3x, AssociationCandidate 3x, AssociationCorrectionProgress 3x, OperationStatus 3x, and FailureState ProjectConversationItem 3x).
- Decompose the 9 multi-concern tests (including the 2 newly rewritten 3-surface tests in DuplicateRetryFailureStatesE2ETests.cs alongside the 3 monolithic browser tests in AssociationReviewSurfaceAcceptanceE2ETests.cs, the 8-family duplicate test in Story213RecoveryEndStateTests.cs, and the 6-scenario runner in CorrectionPropagationHostedTopologyLiveTests.cs) into isolated single-concern test cases.
- Migrate CSS id/class and descendant-tag locators in all 8 real-browser UI E2E suites (including AssociationDecisionRecordingE2ETests.cs, CorrectionPropagationContractE2ETests.cs, and DuplicateRetryFailureStatesE2ETests.cs) to Playwright ARIA role/label or `data-chatbot-stable-id` / `data-chatbot-association-candidate` locators (retaining `.fluent-layout` strictly for the CSS grid layout check).
- Replace unexplained domain magic literals across the 6 affected files (including WCAG target-size `24f` in AssociationDecisionRecordingE2ETests.cs alongside calibration threshold counts, `r.Length == 80`, raw backoff constants `5000`/`15`, `observed.AddMinutes(31)`, and positional `"109"`) with named constants or references to the production catalog.

---

## Decision

**Recommendation**: Request Changes

---

## Reviewed Files

- `tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs` (264 lines)
- `tests/Hexalith.ChatBot.Architecture.Tests/CorrectionPropagationWorkflowArchitectureTests.cs` (44 lines)
- `tests/Hexalith.ChatBot.Client.Tests/MailboxAssociationContextTransportTests.cs` (87 lines)
- `tests/Hexalith.ChatBot.Conformance.Tests/CorrectionPropagationWorkflowConformanceTests.cs` (93 lines)
- `tests/Hexalith.ChatBot.Conformance.Tests/M365MailboxEventActorIsolationTests.cs` (133 lines)
- `tests/Hexalith.ChatBot.Conformance.Tests/MailboxAssociationContextIsolationTests.cs` (235 lines)
- `tests/Hexalith.ChatBot.Conformance.Tests/MailboxSourceRecordLeakageScanTests.cs` (191 lines)
- `tests/Hexalith.ChatBot.Contracts.Tests/AssociationNotePolicyTests.cs` (120 lines)
- `tests/Hexalith.ChatBot.Contracts.Tests/AssociationPolicyContractTests.cs` (76 lines)
- `tests/Hexalith.ChatBot.Contracts.Tests/MailboxProvisioningContractsTests.cs` (225 lines)
- `tests/Hexalith.ChatBot.IntegrationTests/CorrectionPropagationHostedTopologyLiveTests.cs` (1172 lines)
- `tests/Hexalith.ChatBot.IntegrationTests/MailboxSourceRecordIntegrationTests.cs` (444 lines)
- `tests/Hexalith.ChatBot.IntegrationTests/Recovery/NativeMailboxAssociationProjectionTests.cs` (359 lines)
- `tests/Hexalith.ChatBot.Live.IntegrationTests/RequiredTopologyTests.cs` (39 lines)
- `tests/Hexalith.ChatBot.Recovery.Tests/LiveContinuityAspireE2eTests.cs` (14 lines)
- `tests/Hexalith.ChatBot.RecoveryGate.Tests/RetainedRecoveryGateTests.cs` (58 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Adapters/ParticipantDirectoryTests.cs` (136 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/CorrectionLearnedSignalScorerTests.cs` (1541 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs` (447 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Gateway/AssociationCorrectionGovernanceTests.cs` (378 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayAdmissionApiE2ETests.Story213.cs` (483 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Iteration8.cs` (993 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Gateway/CommandGatewayTests.Story210Correction.cs` (354 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Gateway/ParticipantResolutionOrchestratorTests.cs` (240 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationScoringOrchestratorTests.cs` (1145 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationThresholdAuthorizationTests.cs` (857 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/GovernedMailboxProvisioningTests.cs` (1172 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Governance/Mailbox/MailboxSourceCaptureGovernanceTests.cs` (812 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationCalibrationValidatorTests.cs` (182 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyChangeWorkflowTests.cs` (391 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Governance/Policy/AssociationPolicyResolverTests.cs` (99 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/CorrectionPropagationCoordinatorTests.cs` (575 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/CorrectionPropagationWorkflowBridgeTests.cs` (320 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Story213RecoveryEndStateTests.cs` (1082 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/AssociationCorrectionContainmentTests.cs` (732 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationManifestTests.cs` (795 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Lifecycle/Workflows/CorrectionPropagationProductionTopologyTests.cs` (579 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Operations/AssociationAggregateTests.cs` (1257 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Operations/CorrectionPropagationAggregateTests.cs` (544 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Operations/ParticipantResolutionAggregateTests.cs` (106 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationProjectionTests.cs` (2076 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Projections/AssociationRoutingStatusReceivedFallbackTests.cs` (810 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Projections/CorrectionProgressProjectionTests.cs` (654 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationChangeHubE2ETests.cs` (82 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Projections/MailboxAssociationProjectionTests.cs` (264 lines)
- `tests/Hexalith.ChatBot.Server.Tests/Projections/ParticipantResolutionProjectionTests.cs` (188 lines)
- `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationDecisionRecordingE2ETests.cs` (474 lines)
- `tests/Hexalith.ChatBot.UI.E2E.Tests/AssociationReviewSurfaceAcceptanceE2ETests.cs` (1382 lines)
- `tests/Hexalith.ChatBot.UI.E2E.Tests/CorrectionPropagationContractE2ETests.cs` (530 lines)
- `tests/Hexalith.ChatBot.UI.E2E.Tests/DuplicateRetryFailureStatesE2ETests.cs` (629 lines)
- `tests/Hexalith.ChatBot.UI.E2E.Tests/MailboxAssociationProjectionBrowserTests.cs` (841 lines)
- `tests/Hexalith.ChatBot.UI.E2E.Tests/ParticipantContainmentBrowserTests.cs` (59 lines)
- `tests/Hexalith.ChatBot.UI.E2E.Tests/Story213RecoveryStatusBrowserE2ETests.cs` (255 lines)
- `tests/Hexalith.ChatBot.UI.E2E.Tests/WhyProjectCorrectionProgressBrowserTests.cs` (134 lines)
- `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewEffectsTests.cs` (1261 lines)
- `tests/Hexalith.ChatBot.UI.Tests/AssociationReviewStory29Tests.cs` (737 lines)
- `tests/Hexalith.ChatBot.UI.Tests/Story213RecoverySurfaceTests.cs` (447 lines)
- `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/GraphMailboxIntakeWorkerTests.cs` (1181 lines)
- `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/MailboxSourceActivationWorkerTests.cs` (165 lines)
- `tests/Hexalith.ChatBot.Workers.Tests/Mailbox/Story213MailboxRecoveryWorkerTests.cs` (758 lines)

## Review Context

- `.agents/skills/bmod-tea/knowledge/test-quality.md`
- `.agents/skills/bmod-tea/knowledge/data-factories.md`
- `.agents/skills/bmod-tea/knowledge/test-levels-framework.md`
- `.agents/skills/bmod-tea/knowledge/selective-testing.md`
- `.agents/skills/bmod-tea/knowledge/test-healing-patterns.md`
- `.agents/skills/bmod-tea/knowledge/selector-resilience.md`
- `.agents/skills/bmod-tea/knowledge/timing-debugging.md`
- `.agents/skills/bmad-tea-test-review/steps-c/criteria-registry.md`
- `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md`
- `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/tickets/tickets.toml`
- `_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md`
- `_bmad-output/initiative-chatbot/deferred-work.md`
- `_bmad-output/implementation-artifacts/deferred-work.md`
