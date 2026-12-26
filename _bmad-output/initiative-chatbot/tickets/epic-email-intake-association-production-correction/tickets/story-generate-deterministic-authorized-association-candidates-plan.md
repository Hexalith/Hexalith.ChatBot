---
title: Generate Deterministic Authorized Association Candidates
type: feature
ticket: 5
created: '2026-12-17'
status: built
baseline_revision: 2db31441f5fa98304eb76a9a951401a78f9507e4
route: full
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context:
  - AGENTS.md
  - references/Hexalith.AI.Tools/hexalith-llm-instructions.md
  - references/Hexalith.AI.Tools/hexalith-state-instructions.md
  - _bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R3 (deterministic association), R11 (machine-readable reasons), R16 (tenant and Project authorization).

The scorer currently checks conflicts against unfiltered claims and the dispatch payload can retain excluded Project references. Assemble candidates from authorized, source-linked evidence and make equivalent scoring runs produce equivalent machine-readable results.

## Boundaries & Constraints

- Require current tenant, actor, association resource, intake resource and exact Project scope before ranking or exposing candidate data.
- Keep generic admission denial for unauthorized submitted claims. Filter unexpected directory rows before they can affect scoring.
- Preserve the unavailable production directory and canonical-write refusal under A13. Keep the scorer independent of live AI and preserve the A5 gate.
- Story 2.6 owns policy changes and calibration activation. Story 2.7 owns durable pending workflow orchestration. Story 2.9 owns the live review surface.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|---|
| R3, R11 | Authorized scoring | Explicit Project ID, mailbox rule, conversation/thread evidence | Ranked rows with finite scores in [0,1], bands, reason codes, signal class and value, evidence references, version, and UTC evaluation time | Learned or AI signals contribute zero evidence or score |
| R16 | Mixed directory data | Cross-tenant, unauthorized, or unrequested Project alongside permitted rows | Candidate output matches the run with only permitted data | Excluded rows leave no IDs, evidence, count, reason, error, or telemetry markers |
| R3, R11 | Permuted evidence | Equivalent eligible evidence, policy snapshot, version and evaluation context | Identical normalized payload, scores, reasons and ranks | Duplicate evidence cannot boost confidence and conflicting evidence cannot auto-associate |
| R3, R16 | Unsafe input | Malformed, non-finite, incomplete, conflicting or unavailable input | Typed safe refusal or review, with the original intake linked wherever disclosure is authorized | No automatic association |

</frozen-after-approval>

## Code Map

Paths under `src/Hexalith.ChatBot.Server/`:

- `Authorization/ChatBotRequestAuthorizer.cs` recursively binds submitted Project references. `ChatBotAuthorityPrincipal.HasProject` and `IsCurrent` use the existing exact grants.
- `Gateway/Stages/AssociationScoringOrchestrator.cs` checks the intake grant and capture locators, calls the directory and builds the prepared command. `AcceptedCommandDispatcher.cs` serializes it.
- `Audit/AuditEnvelopeFactory.cs` extracts scoring evidence before the dispatcher fills the result.
- `Association/Scoring/DeterministicAssociationScorer.cs` owns the M0 signals, thresholds and authenticity routing. `Operations/GovernedOperationAggregate.cs` routes failed scoring to source-linked review.
- `Adapters/Projects/` owns directory availability and Projects response binding. `Gateway/CommandGatewayServiceCollectionExtensions.cs` selects `UnavailableProjectDirectory`.

## Tasks & Acceptance

- [x] In `Gateway/Stages/AssociationScoringOrchestrator.cs` filter claims before directory lookup. Intersect returned evidence with exact scoped claims before passing it to the scorer. Sanitize prepared signals and exclusions before serialization. Preserve the final authority freshness check. In `Audit/AuditEnvelopeFactory.cs` keep caller-supplied result fields out of precommit evidence.
- [x] In `Adapters/Projects/ProjectsProjectDirectory.cs` and `UnavailableProjectDirectory.cs` discard unverified references, match owner responses to requested identities and preserve caller cancellation. Bound the scoring lookup using the operation's ten-second budget and use the existing review disposition on timeout where admission permits.
- [x] In `Association/Scoring/DeterministicAssociationScorer.cs` and `AssociationScoringInput.cs` canonicalize authorized evidence before validation, summation and output. Validate required-evidence consistency and stamp the current implementation version. Preserve existing wire shape and historical versions. Adjust the narrow scoring guard in `Operations/GovernedOperationAggregate.cs` to accept a source-linked failed-closed result with empty sanitized signals.
- [x] Extend `tests/Hexalith.ChatBot.Server.Tests/Association/Scoring/DeterministicAssociationScorerTests.cs`, `Adapters/Projects/ProjectsProjectDirectoryTests.cs`, `Gateway/Stages/AssociationScoringOrchestratorTests.cs`, `Gateway/CommandGatewayAdmissionApiE2ETests.cs` and `Operations/AssociationAggregateTests.cs` within their projects to cover the matrix and persisted review state. Bind the synthetic scoring corpus to exact case inputs, expected outcomes, thresholds, kernel version and regression history.
**Acceptance Criteria:**

- R3, R11. When live AI is disabled or unavailable, deterministic scoring and the admitted review path shall work without an AI call.
- R3, R11. When the classifier fixtures run, association, task intent and action risk shall use separate implementations, versions, score spaces and fixture data.
- R3, R11, R16. When candidate generation is measured, record p95 against the ten-second target and identify the workload. Verify the review fallback with a stable identity and next action under simulated delay. Live MVP workload and A9a calibration evidence remain gated on owner qualification.

## Implementation Notes

- The pre-edit AppHost check `run-with-temp timeout --signal=INT --kill-after=10s 45s python3 .github/scripts/with-source-mapping.py aspire run --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` exited 6. FrontComposer lacks qualification for the selected EventStore 7.0.1 catalog, so Aspire resource inspection was unavailable. Use the focused fallback ladder if the same mismatch affects tests.

- Scoring v2 uses exact admitted claims throughout candidate selection and evidence construction. The legacy v1 default remains in the historical idempotency key.
- The synthetic gateway test exercises the production projection binder and retrieves the delayed association through the authorized routing endpoint. It verifies the original intake and association identifiers, the persisted reason, and the retry-later next action. A separate test resolves the production directory and confirms the A13 refusal.
- The final Debug build succeeded with no warnings or errors. Scorer, directory, orchestrator, gateway, aggregate, projection and classifier checks passed 268 tests. Compatibility and historical idempotency checks passed another 5 tests. All ran with zero failures and skips. The final logs are in `.artifacts/story25-final-*.log`.
- Candidate generation measured 0.205 ms p95 over 100 warm sequential synthetic runs, with two equally scored authorized Projects, mailbox and thread claims, and in-memory dependencies. The live MVP workload and A9a calibration remain open.

## Plan Change Log

## Review Triage Log

Quick review found 2 high, 6 medium, and 1 low issue.

| Finding | Verdict | Route | Evidence |
|---|---|---|---|
| Verify explicit identifier and rule extraction | high | defer | Capture context currently proves only locators and intake provenance. Both the baseline directory and this version rely on the admitted claim for direct evidence. Owner-backed extraction and rule provenance are prerequisites for activation. |
| Reused reference across classes | medium | patch | The conflict key contains the signal class. Reusing the same evidence reference with a different class and fingerprint adds both weights. |
| Contradictory resolution envelope | medium | patch | Projects emits NoMatch only with zero matching rows. The adapter can accept a contradictory exact thread row. |
| Stale or unavailable exact optional claim | high | patch | An optional exact claim may lose owner freshness while a different strong candidate still qualifies for automatic association. |
| Missing projected scoring reason | medium | patch | The source event has the finite reason list. The status currently reconstructs reasons from rows and loses failures with empty rows. |
| Supplied result fields affect audit grants | medium | patch | Recursive authority extraction can traverse undeclared JSON within the supplied result and retain an unrelated owner proof. |
| Duplicate-sensitive historical idempotency key | medium | defer | The baseline hashes raw ordered fingerprints and the caller's version into persistent keys. Changing that contract needs legacy receipt interoperability across retries. |
| Ambiguous timing and status retrieval | medium | patch | The p95 test covers a single automatic match. The delay fixture verifies the projection mapper without an authorized read path. |
| Missing internal XML documentation | low | patch | The new scoring helpers lack the baseline-required summaries. |

The patches reject repeated evidence references, contradictory owner resolution and stale or unavailable exact evidence. The gateway ignores caller result references during authority extraction. The projection preserves finite recorded reasons and still derives fallback reasons for historical rows. The patched verification passed.

## Design Notes

Reuse admitted Project grants to prevent owner-directory output from expanding the caller's authority. Stable comparison holds evaluation metadata fixed or normalizes it away for replay comparisons. The immutable intake remains the link to permitted source evidence when invalid inputs are dropped from the prepared payload.

## Verification

- Build with `run-with-temp python3 .github/scripts/with-source-mapping.py dotnet build tests/Hexalith.ChatBot.Server.Tests/Hexalith.ChatBot.Server.Tests.csproj --configuration Debug -m:1`.
- Run the built test assembly with `dotnet tests/Hexalith.ChatBot.Server.Tests/bin/Debug/net11.0/Hexalith.ChatBot.Server.Tests.dll -class '*AssociationScoring*' -class '*ProjectsProjectDirectoryTests' -class '*AssociationAggregateTests' -class '*CommandGatewayAdmissionApiE2ETests' -class '*DeterministicTaskIntentKernelTests' -class '*AiActionRiskClassifierTests'`. Require zero failures and skips in focused tests.
- Include `-class '*DeterministicAssociationScorerTests' -class '*AssociationProjectionTests' -class '*AssociationProjectionAuthorityTests'` in that run.
- Run the same assembly with `-method '*AssociationScoringIdempotencyShouldUseDefaultKernelForEmptySubmissionKernel*' -method '*CommandEndpointShouldRouteAmbiguousAssociationToNeedsReviewThroughCommandSpine*' -method '*CommandEndpointShouldFailClosedToNeedsReviewWhenProjectEvidenceIsUnavailable*' -method '*AssociationRoutingStatusEndpointShould*'`.
- Run `git diff --check` and verify the production registration and A13 refusal through the applicable authority tests.
