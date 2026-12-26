---
id: 1
type: bug
title: "UI E2E validation failure, parallel flake, and debug log spam block CI wiring"
context:
  - _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction-retrospective.md
  - .github/workflows/ci.yml
  - TESTING.md
after: []
refined: false
hitl: false
risk: medium
severity: P1
---

# UI E2E validation failure, parallel flake, and debug log spam block CI wiring

## Description

The UI browser end-to-end suite cannot yet be wired into the pull-request topology acceptance job because an association validation test fails deterministically on `HEAD`, a priority-queue browser test failed under parallel execution during the Epic 2 retrospective check, and the real-render UI test host emits ~54.5 MB of debug localization logs per full run. Wiring the live browser suite into continuous integration requires a green, non-flaky zero-skip run with bounded diagnostic output.

## Reproduction

- **Environment:** Linux x64, .NET `11.0.1` (`global.json` `11.0.100`), Release package-mode build at `HEAD` (`1edeac8d`), Chromium installed.
- **Deterministic failure (reproduced on `HEAD`, 2026-12-26):**
  ```bash
  XUNIT_REQUIRE_ZERO_SKIPS=1 dotnet tests/Hexalith.ChatBot.UI.E2E.Tests/bin/Release/net11.0/Hexalith.ChatBot.UI.E2E.Tests.dll \
    -method Hexalith.ChatBot.UI.E2E.Tests.Story12CssRetirementE2ETests.AssociationValidationShouldDescribeOnlyTheRenderedFieldThatCanCauseTheError \
    -method Hexalith.ChatBot.UI.E2E.Tests.RealRenderApprovalE2ETests.PriorityQueueShouldRenderOrderedGroupsAndKeepBatchApprovalUnavailable \
    </dev/null
  ```
- **Actual output:**
  - `Story12CssRetirementE2ETests.AssociationValidationShouldDescribeOnlyTheRenderedFieldThatCanCauseTheError(validationCode: "correction-target-required", canCorrect: True, decisionInvalid: "false", correctionInvalid: "true")` failed with `Shouldly.ShouldAssertException`: the rendered correction rationale `fluent-textarea` did not contain `aria-invalid="true"`.
  - `RealRenderApprovalE2ETests.PriorityQueueShouldRenderOrderedGroupsAndKeepBatchApprovalUnavailable` passed in isolation on `HEAD`, after failing during the full 367-test parallel run (`-maxThreads 4`, 83.6s, 0 skipped) recorded in the Epic 2 retrospective.
  - The real-render UI host emitted tens of thousands of `LogLevel: Debug` `Microsoft.Extensions.Localization.ResourceManagerStringLocalizer` JSON lines to stdout during the run (~54.5 MB across the full suite).
- **Expected output:** Both tests pass reliably in isolation and under parallel full-suite execution with zero skips, stdout remains free of debug localization spam, and the pull-request topology acceptance workflow executes the UI E2E suite cleanly.

## Cause Hypothesis

- The association validation failure likely stems from drift between Story 2.10/2.11 correction-target error mapping in `ChatBotAssociationReviewActions` (which may have separated target-project validation from the correction rationale field) and the older Story 1.2 CSS retirement theory row expecting `correction-target-required` to mark the rationale textarea invalid.
- The intermittent priority-queue failure under `-maxThreads 4` likely stems from parallel load or rendering-timing contention across concurrent Kestrel/Chromium hosts, aggravated by `LiveChatBotUiHost` forcing the `"Development"` environment without suppressing `Microsoft.Extensions.Localization.ResourceManagerStringLocalizer` debug console logging.

## Acceptance Criteria

- **BUG-01 — Deterministic validation semantics:** WHEN the association validation test runs for every declared validation code case, the association actions component and test suite shall agree on the exact field marked `aria-invalid="true"` and referenced by `aria-describedby` without stale expectations or silent suppression.
- **BUG-02 — Parallel reliability and bounded logs:** WHEN the full UI browser end-to-end suite runs under `-maxThreads 4` with zero skips allowed, every test including the prioritized approval queue browser test shall pass reliably and the test host shall suppress debug localization log spam from stdout.
- **BUG-03 — Pull-request CI wiring:** WHEN the pull-request topology acceptance workflow runs, the workflow shall execute the UI browser end-to-end suite with zero skips allowed and pass cleanly.
- **BUG-04 — Regression tests:** WHEN the test suite runs, regression verification shall confirm both previously failing tests and the full zero-skip browser lane pass consecutively without flakiness.
- **BUG-05 — No-change proof:** IF any reproduced symptom already passes on current code without a defect, THEN the implementer shall record proof in `bug-ui-e2e-failures-and-debug-spam-block-ci-wiring-result.md` without editing this ticket file (superseding the affected criterion above).

## References

- retrospective — `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction-retrospective.md`, section Environment Improvements (#2) and Optional Code Follow-Ups
- ci — `.github/workflows/ci.yml`, job `topology-acceptance`
- testing — `TESTING.md`, UI E2E zero-skip command

## Notes

- Target seams named by the Epic 2 retrospective (kept here for traceability): `tests/Hexalith.ChatBot.UI.E2E.Tests/Story12CssRetirementE2ETests.cs`, `tests/Hexalith.ChatBot.UI.E2E.Tests/RealRenderApprovalE2ETests.cs`, `tests/Hexalith.ChatBot.UI.E2E.Tests/LiveChatBotUiHost.cs`, and `.github/workflows/ci.yml`.
- Recommended execution order: run first before Epic 3 starts so every Epic 3 UI PR has live Chromium regression coverage in CI.
