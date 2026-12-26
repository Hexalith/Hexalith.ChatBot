---
epic: epic-email-intake-association-production-correction
date: 2026-12-26
verdict: rejected
criteria: declared
headless: false
---

# Epic 2 Retrospective — Email Intake, Association & Production Correction

## Epic Summary

- **Ticket statuses** (`tickets.py status _bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction`): **13 total** — **1 `done`** (`2.9`, PR #12/#13 `bc186db0`/`29ba29ab`), **12 `built` (`state: review`)** (`2.1`, `2.2`, `2.3`, `2.4`, `2.5`, `2.6`, `2.7`, `2.8`, `2.10`, `2.11`, `2.12`, `2.13`).
- **`pending_tickets`:** None (`0` — every ticket is `built` or `done`).
- **Git span (`90465502^..1058a09e`):** 55 commits (`13 feat`, `13 fix`, `12 build/build(deps)`, `7 docs`, `7 PR merges`, `2 test`, `1 ci`); ~49% unplanned rework/churn concentrated in Story 2.8 (8 review loops, 3 multi-group Code Reviews, ~9,108 LOC rework), Story 2.10 (3 quick passes + 3 Code Reviews), and a 14-commit platform/CI/AppHost burst (2026-12-24–25). By contrast, Stories 2.12–2.13 switched to `review: medium` (two-pass independent review) and compact `*-result.md` receipts, closing in 1 remediation pass with 0 false positives.
- **Primary sources checked:**
  - `epic-email-intake-association-production-correction.md`, `tickets/tickets.toml`, all 13 story plans/results (`2.1`–`2.10` `*-plan.md`, `2.11`–`2.13` `*-result.md`), and `correction-2-10-2-11-result.md`
  - `_bmad-output/initiative-chatbot/deferred-work.md` and `_bmad-output/implementation-artifacts/deferred-work.md`
  - TEA reports on `1058a09e`: `_bmad-output/test-artifacts/test-review/test-review-epic-2.md`, `nfr/nfr-assessment-epic-2.md`, `trace/traceability-matrix-epic-chatbot--e2.md`, `trace/gate-decision-epic-chatbot--e2.json`, `trace/e2e-trace-summary-epic-chatbot--e2.json`
  - Git history (`90465502^..HEAD`), `AGENTS.md`, `docs/story-evidence-integrity.md`, `.github/workflows/ci.yml`, `.github/workflows/release.yml`, `.github/actions/*`, `Hexalith.ChatBot.slnx`, `.gitattributes`, `.editorconfig`, `.releaserc.json`, `commitlint.config.cjs`, `Directory.Build.*`, `tests/Hexalith.ChatBot.Architecture.Tests/*`, and `tests/PackageCatalogTestHelper.cs`

## Environment Improvements

1. **[Applied — simplified] Add E2E stub & browser-fallback guard (`tests/Hexalith.ChatBot.Architecture.Tests/TestHygieneArchitectureTests.cs`)** — *Sources:* `test-review-epic-2.md:120-260,546-647` (8 Critical C5 `SetContentAsync` stubs, 9 swallowed `PlaywrightException`/`WithoutBrowser` fallbacks). Uses Roslyn AST parsing to block new `SetContentAsync` invocations, `WithoutBrowser` identifiers, and `catch (PlaywrightException)` clauses in `UI.E2E.Tests`, with a strict 15-file shrink-only legacy allowlist (0 Epic 2 files). Dropped the proposed 1,000-LOC test-file cap (42 legacy files exceed 1,000 LOC). Verified: `Hexalith.ChatBot.Architecture.Tests` passed **148/148** (0 failed, 0 skipped, 16.2s).
2. **[Deferred — blocked by 2 pre-existing E2E failures] Wire `Hexalith.ChatBot.UI.E2E.Tests` into `.github/workflows/ci.yml` (`topology-acceptance`)** — *Sources:* `.github/workflows/ci.yml:95-131` (Chromium installed, `UI.E2E.Tests` never run), Story 2.9 `L140,L166`, `correction-2-10-2-11-result.md:22`. Timed local check (`XUNIT_REQUIRE_ZERO_SKIPS=1 ... -maxThreads 4 </dev/null`) ran **367 tests in 83.6s** (0 skipped, 1 explicit `Not Run`), proving speed is viable, but surfaced **2 failing tests** (`RealRenderApprovalE2ETests.PriorityQueueShouldRenderOrderedGroupsAndKeepBatchApprovalUnavailable` and `Story12CssRetirementE2ETests.AssociationValidationShouldDescribeOnlyTheRenderedFieldThatCanCauseTheError`). Left `ci.yml` untouched until those 2 failures are resolved so PR CI stays green.
3. **[Applied — simplified] Replace 97 per-file lines in `.gitattributes` with `.editorconfig`-aligned whitespace wildcards** — *Sources:* `.gitattributes:1-98` (touched in 10 Epic 2 commits), Story 2.4 `L76`, Story 2.6 `L97`. Uses `whitespace=cr-at-eol` / `whitespace=-cr-at-eol` only (no `eol=lf` normalization risk). Verified clean via `git diff --check`.
4. **[Applied] Refresh `AGENTS.md`, `docs/story-evidence-integrity.md`, and freeze legacy `_bmad-output/implementation-artifacts/deferred-work.md`** — *Sources:* `AGENTS.md:65-115` (6 stale/false claims after `6bb08df6`/`ffd863eb`: 18 vs 19 test projects, 1 vs 0 `tools/`, nonexistent `_bmad-output/specs/`, deleted `story-evidence-policy.json`, deleted `package.json`, deleted `run-merge-test-lanes.sh` / 13 vs 11 CI lanes); split-brain deferral ledger edited in `2db35e94`, `9679883b`, `a0432f79`; EventStore proof/query pitfalls (`55902e39`, `a0eb67d1`); `/pushall` submodule bundling (`80960084`); `review: medium` + compact `*-result.md` lessons (`2.8`/`2.10` vs `2.12`/`2.13`).
5. **[Applied] Delete broken orphan `.releaserc.json`** — *Sources:* `.releaserc.json:14-15` (invoked `.github/scripts/{pack,publish}-release-packages.sh`, deleted in `6bb08df6`/`ffd863eb`), `.github/workflows/release.yml:11-13`, `git grep` confirming zero tracked references.
6. **[Applied] Add `REVIEW.md` (40 lines)** — *Sources:* 87 verified findings in 2.1–2.7, 220+ patches in 2.8/2.10, 24 findings in 2.12–2.13. Captures Epic 2's recurring non-mechanical judgment traps (commit-time TOCTOU, fail-closed optional/JSON keys, metadata-only stripping, `InMemory`/`Dapr` + `ReadModelWritePolicy.UpdateAsync` parity, append-only OpenAPI enums, Fluxor circuit cleanup, Dapr vs Retry Profile v1 separation) without bloating `AGENTS.md`.
7. **[Applied — compact] Add `TESTING.md` (28 lines)** — *Sources:* `test-review-epic-2.md` (85 violations), `traceability-matrix-epic-chatbot--e2.md:1347-1385`, Story 2.9/2.12/2.13 commands. Documents exact runnable commands (including the 11-project CI loop from `ci.yml`) and Epic 2 test-authoring/traceability rules.
8. **[Skipped] Add `CONTRIBUTING.md`** — High overlap with `AGENTS.md`, `hexalith-git-instructions.md`, and `docs/story-evidence-integrity.md`; folded the 3 genuinely new bullets directly into `AGENTS.md` and `docs/story-evidence-integrity.md`.
9. **[Skipped] Add `.github/scripts/run-ordinary-tests.sh`** — Avoids duplicating `ci.yml`'s 11-project list ahead of `Hexalith.CiCd` adoption; embedded the exact loop in `TESTING.md` instead.

## Optional Code Follow-Ups (for `bmad-agent-dev`)

- Fix the 2 failing `UI.E2E.Tests` surfaced by the local check (`RealRenderApprovalE2ETests.PriorityQueueShouldRenderOrderedGroupsAndKeepBatchApprovalUnavailable` and `Story12CssRetirementE2ETests.AssociationValidationShouldDescribeOnlyTheRenderedFieldThatCanCauseTheError`), suppress the 54.5 MB `LogLevel: Debug` `ResourceManagerStringLocalizer` stdout spam in `LiveChatBotUiHost`, and then wire `UI.E2E.Tests` into `.github/workflows/ci.yml` (`topology-acceptance`).
- Decompose top Epic 2 monoliths before Epic 3 compounds churn: `GovernedOperationAggregate.cs` (5,779 LOC), `AuditEnvelopeFactory.cs` (4,140 LOC), `ParticipantAuthorizationStage.cs` (2,735 LOC), `AcceptedCommandDispatcher.cs` (2,127 LOC), `DaprCoarseIdempotencyStore.cs` (1,673 LOC), `ProjectConversationItemView.cs` (1,644 LOC), and `AssociationReview.razor` (1,075 LOC).
- Replace exact upstream package-version literals in `tests/Hexalith.ChatBot.Architecture.Tests/ScaffoldArchitectureTests.cs` and `tests/PackageCatalogTestHelper.cs` with catalog-authority or minimum-floor assertions so routine `Hexalith.Builds` bumps stop breaking 6 baseline tests.
- Mark Story 2.13's two resolved deferrals (`ReprocessEmailAssociation` successor creation and Story 2.5 equivalent scoring idempotency) as resolved in `_bmad-output/initiative-chatbot/deferred-work.md`, and schedule open Story 2.8 deferrals (`F29`, `F9`/`F59`, `F16`, `F60`).
- Remediate remaining `test-review-epic-2.md` High findings (`H1` 750ms `Task.Delay`, `H2` 4 live-clock tests, `H3` 22 unguarded `[Theory]`/SUT-branched assertions, `H4` static `_deadline`, `H5` 10 >1,000-LOC Epic 2 test files, `H10` shape-only check at `ArtifactFamilyDuplicateRegistryArchitectureTests.cs:185`).
- Execute `Live.IntegrationTests`, `Recovery.Tests`, and `RecoveryGate.Tests` on the candidate commit (emitting `_bmad-output/test-artifacts/live-verification-results.json`), fix legacy Debug fixture `ChatBotTerminalRefusalTests`, and clean untracked local leftovers (`tools/Hexalith.ChatBot.StoryEvidenceGate/`, `node_modules/`, stale `.bmad-loop/`).

## Verdict

**`rejected`** (against declared `Done when` in `epic-email-intake-association-production-correction.md`).

All 13 stories are `built` (`12`) or `done` (`1`: Story 2.9) with `0` `pending_tickets`, and the controlled-verification implementation is in place, **but declared `Done when` criteria remain unmet** on `1058a09e`:
1. 12 of 13 stories remain in `review` (`status: built`) awaiting CI and records-only maintainer `done` transitions.
2. Required platform and increment gates remain open and fail-closed (`A6` KMS/data-class/erasure, `A13` canonical `chatbot` write refusal + Conversations/Folders reassignment/compensation acks, `A9a` M1 calibration, `A11` live p95 SLOs, EventStore 5.8 projection/replay/absence/no-write-conflict gaps, and Parties email-binding proof).
3. Live/recovery qualification suites (`Live.IntegrationTests`, `Recovery.Tests`, `RecoveryGate.Tests`) and source-mapped full Debug verification (`HXW004` in Story 2.12) are `NOT VERIFIED` at `1058a09e`, TEA gates report `FAIL`/`Block` on `1058a09e` (with local C5/pin/`F22`/`F30` remediation currently in progress in the working tree), and 2 `UI.E2E.Tests` fail locally.
