---
id: 3
type: story
title: "Replace exact upstream package-version literals with catalog-authority assertions"
context:
  - _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction-retrospective.md
  - AGENTS.md
  - TESTING.md
after: []
refined: false
hitl: false
risk: low
---

# Replace exact upstream package-version literals with catalog-authority assertions

## Description

Architecture and UI baseline tests currently hard-code exact upstream NuGet package version literals instead of verifying catalog delegation against the shared Builds package catalog or declared minimum floors. Every routine `Hexalith.Builds` bump breaks six baseline tests until literals are manually updated, as observed during Story 2.13 (`1058a09e` → `991c96ad`). Switching those assertions to catalog-authority or minimum-floor checks preserves strict supply-chain governance while removing recurring CI churn.

## Requirements

- **REQ-01 — Central catalog authority verification:** WHEN architecture and UI package-pin tests validate package versions, the test suite shall verify that projects delegate version selection to the shared central Builds package catalog without inline version overrides or unauthorized version downgrades.
- **REQ-02 — Minimum floor protection:** WHEN a shared catalog package or sibling wrapper drops below a required security or compatibility floor, the package-pin tests shall fail with a clear diagnostic naming the offending package and version.
- **REQ-03 — Bump resilience:** WHEN `references/Hexalith.Builds` advances a central package version above the minimum floor cleanly across the catalog, the architecture and UI package-pin tests shall remain green without requiring manual literal edits.
- **REQ-04 — Negative guard preservation:** IF a project introduces an inline `PackageReference` version or an unapproved dependency boundary, THEN the architecture test suite shall fail non-vacuously.

## Invariants & Boundaries

- Must not change: central package management (`ManagePackageVersionsCentrally`), the prohibition on inline `PackageReference` versions, or sibling dependency direction guards.
- Must not weaken supply-chain auditing or skip catalog validation tests.

## Verification

| Case / ID | Input / Condition | Expected Observable Output | Check Method |
| --- | --- | --- | --- |
| REQ-01, REQ-03 | `Hexalith.ChatBot.Architecture.Tests` and `Hexalith.ChatBot.UI.Tests` in Release package mode | All architecture and UI tests pass with 0 failed and 0 skipped | Individual Release `dotnet test` runs |
| REQ-02, REQ-04 | Negative unit/guard assertions for inline version override or below-floor version | Guard rejects the violation deterministically | Automated negative guard tests |

Verify: Run `Hexalith.ChatBot.Architecture.Tests` and `Hexalith.ChatBot.UI.Tests` in Release package mode and confirm zero hard-coded exact upstream version literals remain in the catalog-pin helpers while central delegation and floor checks pass.

## References

- retrospective — `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction-retrospective.md`, section Optional Code Follow-Ups
- policy — `AGENTS.md`, section Policy and Running and verifying

## Notes

- Target test files from the Epic 2 retrospective: `tests/Hexalith.ChatBot.Architecture.Tests/ScaffoldArchitectureTests.cs` and `tests/PackageCatalogTestHelper.cs` (plus any dependent pin assertions in `tests/Hexalith.ChatBot.UI.Tests/`).
