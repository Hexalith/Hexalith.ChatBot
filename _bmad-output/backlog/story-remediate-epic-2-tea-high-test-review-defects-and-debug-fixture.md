---
id: 4
type: story
title: "Remediate Epic 2 TEA High test-review defects and legacy Debug refusal fixture"
context:
  - _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction-retrospective.md
  - _bmad-output/test-artifacts/test-review/test-review-epic-2.md
  - TESTING.md
after: []
refined: false
hitl: false
risk: medium
---

# Remediate Epic 2 TEA High test-review defects and legacy Debug refusal fixture

## Description

The Epic 2 test quality review (`test-review-epic-2.md`) returned `Request Changes` due to real test-determinism and assertion-strength defects (`H1`–`H4`, `H10`), and Story 2.7 surfaced 30/31 pre-existing failures in the legacy Debug `ChatBotTerminalRefusalTests` fixture. Remediating these concrete defects removes wall-clock flakiness, eliminates weak or unguarded assertions, strengthens the duplicate-registry architecture guard, and restores the legacy Debug refusal fixture without performing mechanical 1,000-LOC test-file splitting.

## Requirements

- **REQ-01 — Deterministic timing and clocks (`H1`, `H2`):** WHEN Epic 2 tests exercise timeouts, expiry, or retries, the affected tests shall use deterministic clocks or explicit synchronization signals instead of `Task.Delay` sleeps or live system clocks.
- **REQ-02 — Unconditional assertions (`H3`):** WHEN parameterized Epic 2 test theories execute, each test shall assert its expected outcome unconditionally without branching on system-under-test state to bypass assertions.
- **REQ-03 — Instance-scoped live deadlines (`H4`):** WHEN live topology tests compute execution deadlines, the topology test suite shall scope deadlines per test run rather than holding a static mutable deadline across tests.
- **REQ-04 — Non-shape-only duplicate registry guard (`H10`):** WHEN the artifact-family duplicate registry architecture test checks consumer contracts and test bindings, the guard shall validate semantic bindings rather than shape-only presence.
- **REQ-05 — Legacy Debug refusal fixture repair:** WHEN the legacy terminal refusal test class executes in source-mapped Debug mode, the fixture shall supply the EventStore workload operation requirements expected by the startup validator without relaxing any SDK or production validation rule.
- **REQ-06 — Zero regressions:** WHEN the Release package-mode test loop and source-mapped Debug server build run after remediation, all affected test suites shall pass with zero warnings and zero skips.

## Invariants & Boundaries

- Out of scope: mechanical splitting of >1,000-LOC legacy test files (`H5`) — explicitly skipped to match the Epic 2 retrospective decision dropping the 1,000-LOC test-file cap.
- Must not relax any EventStore startup validator, production fail-closed guard, or architecture test to make fixtures pass.

## Verification

| Case / ID | Input / Condition | Expected Observable Output | Check Method |
| --- | --- | --- | --- |
| REQ-01, REQ-02, REQ-04 | Affected Server, Workers, Conformance, and Architecture test projects in Release mode | 0 failed, 0 skipped; zero `H1`/`H2`/`H3`/`H10` violations remain | Individual Release `dotnet test` runs |
| REQ-03 | `Hexalith.ChatBot.Live.IntegrationTests` compilation & deadline-scoping test | No static shared deadline field remains; builds cleanly with 0 warnings | Code check + Release build |
| REQ-05 | Source-mapped Debug run of `ChatBotTerminalRefusalTests` | 31/31 pass with 0 failed and 0 skipped | `with-source-mapping.py` Debug build + direct assembly run |

Verify: Re-run the affected Release test projects plus source-mapped Debug `ChatBotTerminalRefusalTests`, confirming 0 failed, 0 skipped, and closure of `H1`–`H4` and `H10` from `test-review-epic-2.md`.

## References

- retrospective — `_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction-retrospective.md`, section Optional Code Follow-Ups
- tea-review — `_bmad-output/test-artifacts/test-review/test-review-epic-2.md`, findings H1, H2, H3, H4, H10
- testing — `TESTING.md`, Debug source-mapping and Release test commands

## Notes

- Target seams named in `test-review-epic-2.md` and Story 2.7: `H1` (750ms `Task.Delay`), `H2` (4 live-clock tests), `H3` (22 unguarded `[Theory]` / SUT-branched assertions), `H4` (static `_deadline` in `RequiredTopologyTests`), `H10` (`tests/Hexalith.ChatBot.Architecture.Tests/ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185`), and `ChatBotTerminalRefusalTests` (Debug fixture).
- Decision (2026-12-26): Narrowed scope to real defect/flakiness items (`H1`–`H4`, `H10`, and `ChatBotTerminalRefusalTests`), excluding mechanical splitting of 10 >1,000-LOC test files (`H5`).
