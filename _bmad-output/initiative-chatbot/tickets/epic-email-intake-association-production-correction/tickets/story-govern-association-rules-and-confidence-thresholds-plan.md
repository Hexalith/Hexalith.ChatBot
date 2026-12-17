---
title: Govern Association Rules and Confidence Thresholds
type: feature
ticket: 6
created: '2026-12-17'
status: built
baseline_revision: f5e75d0f07523c661e460f8016197749b431d157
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
  - _bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md
  - _bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/EXPERIENCE.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R9 (association policy), FR9, FR61, ARCH-17, ARCH-18, ARCH-21, ARCH-30, ARCH-41, NFR13, NFR15a, NFR23, NFR35, NFR50, NFR68, UX-DR35, UX-DR36.

Replace caller-selected scoring policy and unverified direct evidence with a single governed association policy. Prove the approval-to-activation and rollback behavior with controlled evidence while production writes remain gated.

## Boundaries & Constraints

**Always** Keep A6 protection and tenant-isolation refusal, A13 canonical execution and atomic-audit refusal, and the unavailable production Project directory. Owner-backed explicit Project extraction and release calibration require independent qualification. Preserve committed decision references and replay.

**Never** Enable live writes through flags or test evidence, infer Project authority from configuration, or expand the mailbox capture payload. Story 2.7 owns durable association orchestration and 2.9 owns live review. Story 7.4 owns the generic policy lifecycle and 7.10 owns the live S5 admin surface.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|---|
| R9 | Effective policy | Verified absence of a custom version | Resolve M0 `T_high=0.90`, `T_low=0.60`. An authorized, conflict-free result with required evidence at or above `T_high` can auto-associate. | Unavailable or invalid custom resolution routes to review. |
| R9 | Closed proposal | Rule, evidence or threshold change | Validate merged values with finite `0.80 <= T_high <= 1.00` and `0.50 <= T_low < T_high`. Match rules to verified capture evidence and current Project scope. | Reject unknown, contradictory, forged, stale or authority-expanding input. |
| R9 | Independent approval | Frozen proposal, exact values and scope | A current human policy-admin submits. A distinct current human policy-admin approves the same proposal, expected revision and expiry with justification. | Refuse self-approval, machines, drift and expiration. |
| R9 | Calibration | Either threshold falls or rules/evidence materially change | Match current trusted run to tenant, effective values, schema and scorer. Require 95% precision, 90% recall with reviewed and automated cases represented, and zero critical unauthorized-Project false positives. | Missing, stale, mismatched or failing run blocks activation. |
| R9 | Activation and rollback | Approval, current revision and canonical audit | Append one immutable prospective version with actor pair, justification, compatibility and evidence. Rollback restores valid historical values in a new version referencing the predecessor and the rollback source. | A revision race, owner/audit failure or conflict retains the active version. |

</frozen-after-approval>

## Code Map

- `src/Hexalith.ChatBot.Contracts/Commands/TenantPolicySchema.cs` owns the closed knob catalog. `MailboxRoutingRule.cs` and `MailboxConfigurationSchema.cs` supply finite source selector semantics.
- `src/Hexalith.ChatBot.Server/Governance/Policy/` owns the immutable synthetic snapshot and history. `ReviewQueueDisclosurePolicy.cs` demonstrates current tenant-qualified EventStore reads. Legacy policy handlers in `Operations/GovernedOperationAggregate.cs` route by change ID.
- `src/Hexalith.ChatBot.Server/Gateway/Stages/AssociationScoringOrchestrator.cs` prepares scoring. `Projections/MailboxAssociationSourceReader.cs` supplies verified capture provenance. `Adapters/Projects/ProjectsProjectDirectory.cs` supplies exact owner thread evidence. The scorer handles disposition and records versions.
- `src/Hexalith.ChatBot.Server/Gateway/ChatBotCommandAdmissionPipeline.cs` and `ChatBotCanonicalCommandRefusalHandler.cs` enforce runtime refusal. `AcceptedCommandDispatcher.cs` prepares the legacy threshold and policy payloads.

## Tasks & Acceptance

- [x] `src/Hexalith.ChatBot.Contracts/Commands/TenantPolicySchema.cs` and `src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml` — align defaults and hard bounds, add strictly parsed association rules and required evidence, and extend submit/approve for exact binding and rollback. Validate partial updates against the effective snapshot. Regenerate the contract client through its MSBuild target as applicable.
- [x] `src/Hexalith.ChatBot.Server/Governance/Policy/TenantPolicySnapshotHistory.cs` and `src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs` — build the controlled submit/approve fold around one tenant-qualified policy revision and separate proposal identity. Reuse append-only history, bind both current owner grants, and require immutable audit with activation. Keep legacy mutation entry points refusal-only for association and retain their event readers.
- [x] `src/Hexalith.ChatBot.Server/Governance/Policy/` — validate owner-resolved calibration evidence against the exact normalized proposal, scorer and schema. Verify freshness, adjudication and raw results using the addendum protocol. Exercise successful and rejected commits in controlled tests with explicit synthetic evidence.
- [x] `src/Hexalith.ChatBot.Server/Gateway/Stages/AssociationScoringOrchestrator.cs` and `src/Hexalith.ChatBot.Server/Association/Scoring/AssociationThresholdPolicyValidator.cs` — resolve server-selected policy. Bind rule matches to capture digest and source selectors, corroborate claims with their owner, and require exact Project grants. Cover defaults, spoofing, threshold bands and source-bound success in Contracts and Server tests.

When a scoring request submits a threshold, weight or evidence requirement, the submission shall confer no authority on scoring. When a historical decision is read after activation or rollback, it shall retain the versions stored at decision time.

## Implementation Notes

- The pre-edit AppHost check `run-with-temp timeout --signal=INT --kill-after=10s 45s python3 .github/scripts/with-source-mapping.py aspire run --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` exited 6 because FrontComposer has no qualification for EventStore catalog version 7.0.1. Aspire resources were unavailable for inspection. Use the repository's focused verification fallback. Run disposable jobs via `run-with-temp`, keeping scratch work beneath `$TMPDIR`.

- Verified the matrix in `AssociationPolicyContractTests` (closed values and merged bounds), `AssociationScoringOrchestratorTests` (defaults and source-bound disposition), `AssociationPolicyChangeWorkflowTests` (approval, rollback, and unchanged history after denial), and `AssociationCalibrationValidatorTests` (owner evidence and recomputed outcomes). The server now prepares verified proof using scoring kernel v3.
- Debug builds of Contracts and Server succeeded. The focused run passed 125 Contracts tests, 338 Server tests, 38 HTTP and gateway cases, and 3 signed SDK admission cases with zero skips. The existing EventStore ingress composition proof passed.
- The live ingress test exited before submission because the available Integration assembly and child owner used different SDK builds. Rebuilding Integration Debug reproduced the AppHost's FrontComposer qualification blocker. The broader SDK HTTP fixtures returned 403 before ChatBot admission, including unrelated command families. Broader terminal-routing fixtures stopped in EventStore startup policy validation. Production activation and explicit Project extraction remain gated.

- Post-review patches preserve the Projects owner's review requirement, grant policy-derived rules exact Project authority without caller nominations, and retain approved mailbox scope and both administrators' Tenants and ChatBot grants. The controlled history co-appends the validated canonical envelope and supports rollback to revision-zero defaults. Historical policy shapes remain readable. The generated client retains existing enum values.
- Final Debug builds passed with zero warnings and errors. The test assemblies ran 170 Contracts tests, 404 Server tests for policy, scoring, authorization and historical projections, 46 Server admission and gateway cases, and 1 EventStore ingress composition case. All passed with zero skips. Logs are in `.artifacts/story26-final-*.log`. `git diff --check` passed.
- The current EventStore native stream endpoint cannot prove absence for a never-created tenant policy aggregate. An unavailable observation routes to review. The composition test verifies the owner gateway configuration. Live ingress, owner-backed explicit Project extraction, exact-candidate calibration, and durable activation remain gated.

## Plan Change Log

## Review Triage Log

Quick review identified 7 high, 5 medium, and 1 low issue.

| Finding | Verdict | Route | Evidence |
|---|---|---|---|
| Default resolution on a new tenant | high | defer | The pinned owner workload path returns 503 when native metadata for an uncreated policy stream lacks proof. Its non-native 404 also represents erased streams. The owner must distinguish fresh absence from erasure and unavailable proof. |
| Ambiguous Projects owner response | high | patch | The authority-filtered directory can reduce an owner-reported ambiguous result to one requested Project. Retain the review requirement without disclosing additional rows. |
| Rules depend on caller nomination | high | patch | The pre-dispatch signal gate and precomputed Project grants admit only caller-selected targets. Obtain exact owner evidence for the policy-derived target and accept an empty hint list. |
| Scoring does not enforce approved rule scope | high | patch | The policy read discards verified mailbox/context scope. Bind application to the immutable approved scope and require activation audit on a custom selection. |
| Missing Tenants grant for policy administrators | high | patch | The controlled fold validates only ChatBot grants while the closed authority map requires current Tenants ownership for both actors. |
| Incomplete activation audit artifact | high | patch | An opaque audit reference and echoed intent cannot exercise canonical co-commit. Validate and append a bound synthetic envelope alongside the policy version. |
| Adversarial case distribution | medium | patch | A total count allows all new adversarial examples to come from one partition even when the owner declares several affected. |
| Full A9a reporting and independent qualification | high | defer | The activation validator binds an immutable evaluation reference and recomputes the policy thresholds. Production release qualification requires the full owner-verified study and approved-current record. |
| Rollback to built-in defaults | medium | patch | Revision zero is a recognized predecessor but no history snapshot exists for its built-in values. Support rollback with the exact default reference and fingerprint. |
| Historical schema read compatibility | medium | patch | Prior v1 shapes lack an evidence field and may have opaque rule tokens. Preserve historical reconstruction and fail closed on prospective selection. |
| Existing ambiguous HTTP fixture | medium | patch | It uses an explicit identifier without source-owner proof and caller-selected weight. Adapt the fixture to governed thread evidence and the expected threshold band. |
| Generated enum value ordering | medium | patch | Inserting the new knob ahead of existing values renumbers compiled constants in three generated enums. Append the new option. |
| C# line endings and XML docs | low | patch | New files include LF endings and primary record parameters without required XML documentation. |


## Design Notes

Apply the existing five-minute security-sensitive approval default and ten-minute maximum. Bind exact values by canonical fingerprint. Treat the legacy direct threshold command as compatibility refusal. Use owner-provided evidence in controlled tests and keep production adapters fail-closed pending qualification.

## Verification

- Run `run-with-temp python3 .github/scripts/with-source-mapping.py dotnet build tests/Hexalith.ChatBot.Server.Tests/Hexalith.ChatBot.Server.Tests.csproj --configuration Debug -m:1` and the Contracts equivalent. Run the built assemblies with `-class` targeting policy, scoring, Project directory, association aggregate and gateway admission tests. Require zero failures and skips in focused lanes.
- Verify legacy and canonical HTTP, signed SDK, direct aggregate and separately composed ingress refusals. Assert unchanged policy history on failed commits and unchanged decision versions after rollback. Run `git diff --check`.
