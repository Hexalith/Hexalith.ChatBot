---
title: "Coordinate Complete Correction Propagation"
ticket: 11
status: built
baseline_revision: "8096008423f58c8ce5226475de932b9d068c9cc8"
interactive: true
review: medium
---

# Coordinate complete correction propagation

**Traces:** R7, R8, R21, R26, R28, FR7, FR8, FR59, FR60, FR66, FR91a, ARCH-17, ARCH-18, ARCH-25, ARCH-27, NFR13, NFR15, NFR17, NFR17a, NFR18, NFR19, NFR34, NFR39, NFR41, NFR50, NFR51, NFR70, UX-DR34, UX-DR59

The starting tree includes the verified Story 2.10 changes over the baseline. The acceptance criteria are in [ticket 11](tickets.toml). The [architecture decision on derived state and correction](../../../architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md#ad-9--derived-state-isolation-and-correction-adopted) and FR91a require the aggregate to freeze membership when it enters `Correcting`. The start activity can bind workflow metadata but cannot select new members.

## Plan

1. Freeze versioned, tenant-bound impact identities from trusted evidence at correction commit. Include each derived store, owner record and effect. Preserve the predecessor, scope, operation and correlation.
2. Admit only matching, versioned owner outcomes. Preserve failed attempts, explicit dispositions, P2 incidents and late completion evidence on replay. Prevent the legacy completion path from bypassing the manifest.
3. Coordinate protected store work with the existing workflow, deadlines and incident sink. Keep unavailable owners outstanding. Preserve the A6 and A13 production gates. Leave hosting and topology qualification to Story 2.12.
4. Project safe progress, completed and remaining work, owner, estimate, next action, incident history and correlation to authorized readers. Test source and destination containment, replay, independent failures and the live English and French surface.

## Integration decisions

- R7 and R28 require positive evidence of membership. An unavailable inventory cannot imply that an owner has no affected records. A13 owner mappings remain unapproved. Use controlled inventory and owner responses for verification. Keep production writes closed.
- R8 and R21 require historical events to remain readable. Preserve replay of corrections created before manifests existed. Block new completion claims for those corrections pending trusted recovery of the original inventory.
- R26 requires safe progress through outages and delays. Keep the P2 incident visible after late completion. Restrict resource identities and proof digests to trusted processing. Use stable item identifiers and owner names on the authorized review surface.

## Implementation and test boundaries

The original event `MailboxEmailAssociationCorrected` records the superseding decision and frozen plan. `MailboxAssociationCorrectionPropagationCompleted` records the terminal outcome. The last matching receipt and that event commit together. The original decision and operation remain addressable. There is no independent coordinator command that can complete new work.

The coordinator checks the association stream before dispatch and after owner work. A call returning success cannot substitute for an authenticated receipt. The manifest determines the ten-minute M0/M1 or sixty-minute M2 deadline. A missed deadline must have an audited incident before a late receipt can advance the correction. The UI shows the recorded outcomes, current owner, estimate and action in English and French.

The controlled cases exercise the admission marker, aggregate reduction, event replay, workflow activities, conditional projections, in-memory vector store and Kestrel UI. They use simulated owners and a test browser client. Live owner mappings, native store qualification, hosted restarts and cross-process alert delivery are **NOT VERIFIED**. Production remains subject to A6 and A13. Story 2.12 covers the hosted topology.

## Verification & AC Proof

**Final integrated run on 2026-12-25.** The 92-project mapped Debug build completed with seven existing Platform `CS0618` warnings and zero errors. The Release package build had zero warnings and zero errors. All 7,415 ordinary tests passed, including 5,079 server and 829 UI tests. The additional 52 browser checks, three scaffold topology checks and 16 Python checks passed. Zero failures and zero skips. The generated client checksum and `git diff --check` passed. No earlier or focused counts are added to these totals.

The browser selection includes 21 association review cases and six progress-link cases on the real Kestrel and Chromium surface, plus 25 additional checks including supporting fixtures. This evidence does not establish live owner operation, hosted recovery, manual screen-reader results or CI qualification.

`CorrectionWithoutTrustedInventoryCannotEnterCorrecting` failed against the previous aggregate. It accepted the correction without a complete inventory. The new path checks the manifest and signed admission evidence. The first combined aggregate and HTTP run passed 400 tests.

The initial 772-case run caught three projection fixture mismatches and five workflow failures. The follow-up projection run passed 11 tests. The workflow run passed 81, including the registered Dapr activities with a controlled runtime and cross-tenant M2 checks over the in-memory derived store. The broader correction and association run passed 780 tests. These are overlapping checks.

The post-review focused runs passed 415 server tests, 364 UI tests, two browser tests on the next correction draft and six browser tests on keyboard navigation and denial. Each had zero skips. The wider correction and association selection passed 796 tests.

| AC | Requirement | Evidence from the controlled checks |
| --- | --- | --- |
| 1 | R7, R28. Freeze the complete plan | `CorrectionCommitsCompleteScopeBeforeStartAndRefusesSubstitution` verifies 20 M0/M1 or 23 M2 obligations in the example inventory, including two distinct folder records. It rejects a reduced, expanded, duplicated or cross-tenant plan. These counts describe the fixture. The inventory determines actual membership. |
| 2 | R8, R28. Scope and fence owner work | `VectorOwnerConfirmsOnlyTheExpectedRebuiltVersion`, `IndependentResourcesAtTheSameVersionRebuildEveryPartition` and `ConcurrentDeliverySerializesTheMutationAndResourceWatermark` check the tenant, resource and source version. A version skip without matching records cannot produce a receipt. |
| 3 | R7, R8, R28. Finish once | `OnlyTheFrozenActorMaySubmitAVersionedAuditedReceipt` and `RetriesRetainFailuresAndLastOwnerCompletesExactlyOnceWithP2History` exercise owner identity, expected revision, explicit dispositions, failed attempts, duplicate delivery and the final linked transition. |
| 4 | R7, R21, R28. Show progress and contain context | `RoutingExposesOnlyAuthorizedProgressAndBothProjectsRemainBlockedUntilCompletion` and `ReassignmentReleasesEmailEvidenceOnlyAfterCompletion` cover withheld files and recovery. `CorrectionProgressRetainsFailuresAndIncidentsAfterCompletionAsync` and `CompletedCorrectionKeepsItsDestinationWhileDraftingTheNextCorrectionAsync` exercise localized status in a live browser. |
| 5 | R26, R28. Delay and recover | `FirstLateOwnerDeliveryRequiresIncidentEvenIfFinishedOnTime`, `TimeoutAcrossDeadlineDefersFailureUntilIncident` and `DelayedVectorOwnerCanVerifyTheRebuildAndComplete` cover both sides of the 10/60 minute deadlines. The tests use controlled time. They do not measure production p95. |
| 6 | R26, R28. Isolate failures | `PoisonOwnerRecoveringAfterTheDeadlineRetainsOneAuditedP2`, `MissingAndUnconfirmedOwnersRemainOutstandingAfterRetries`, `DelayAuditRetriesAreBoundedAndDoNotInventIncidents` and `LateOwnerCompletionReconcilesOnlyItsOperation` verify independent work, safe exhaustion and matching late completion. |
| 7 | R8, R21, R28. Reconstruct history | `MissingOwnerAuditPreventsAcknowledgement` and `SparseAndFlattenedDeliveriesCannotBypassFrozenMembership` reject absent or altered evidence. `RoutingHistoryRestoresPriorAttemptsWithoutExposingPrivateOwnerEvidence` reads an earlier completed correction after a second correction. Revocation of an earlier Project grant withholds that history without dropping current authorized status. |

## Integration review

The independent integration review covered 36 admission and domain paths and 32 workflow and attachment paths in two passes each. Both checked the owner audit path. The correction work must bind each receipt to recorded, matching evidence, including the trusted observation time. History must remain available for the original authorized scope after a later correction.

The third reviewer covered 51 projection, contract, UI and test paths. The review included the generated client and callers on both sides of the status contract. The 51 paths include supporting history changes and a new vector regression. All three reviews included untracked work.

| Area | Regression and required outcome |
| --- | --- |
| Admission and audit | A vector owner requires M2. A failed audit, changed proof or same-item evidence reuse must fail in the aggregate and the projection. Every valid owner outcome binds the observed receipt time and consumed revision. |
| Delivery and delay | Handle a deadline crossed during a call or before receipt delivery. Retry transient incident audit failures without sending an unaudited alert. Allow verified late vector recovery while preserving P2. |
| Isolation and receipts | Serialize competing reindexes for one resource without skipping unrelated resources at the same version. Publish catalogued failure codes. Reconcile only the matching operation after automatic retries stop. |
| History and status | Check current grants before returning prior generations. Retain the completed next action even with no candidates. Show the authoritative pending owner. |
| Attachments | Roll back only a known unsubmitted fence. No replay or competing write may erase another upload. A completed destination can use authorized email evidence while an old file remains withheld. |
| Review UI | Honor delayed permission denial and unrecognized conflicts. Keep a draft destination distinct from the committed one. Link authorized progress from the source panel to the association workflow. |

An independent two-pass review covered the remaining 13 paths introduced during fixes. It found three issues. Rolling back a provisional upload restored the underlying reference but left the page at the later retryable version. A simultaneous unsuccessful confirmation could also clear the original submission token. `UnsubmittedInitialCaptureCanMoveToCorrectedProject` now checks both interleavings on both stores. History reconstruction also needed to distinguish a completed legacy prefix from a malformed modern event. The history test now verifies that an earlier Project grant is still required even if that Project predates the first manifest.

The first full rerun passed the browser checks and reported one failed server test out of 5,076. `CorrectionTranslationRequiresBoundProofAndSafeEvidenceAndIgnoresPrematureLifecycle` expected the historical owner on a manifest-backed correction. The updated test checks both `operations` for current pending work and `project-owner` for older decisions. The focused run covering these changes passed 208 tests with zero skips.

## Reproduction

The [Story 2.10 isolation steps](story-correct-and-supersede-a-project-association-plan.md#resume-on-2026-12-25) apply to both builds. The SHA-256 of the sorted source and test checksum list was `f9b9c6f49851db9d40e88cae4c189f09256a62a20bb5a8a8ae3f11d5208b1835` in the shared tree and both disposable copies. All 16 root gitlinks matched the original index. Run these commands inside the isolated copy.

```bash
set -euo pipefail
python3 .github/scripts/with-source-mapping.py dotnet build Hexalith.ChatBot.slnx --configuration Debug -m:1
dotnet restore Hexalith.ChatBot.slnx -p:Configuration=Release -p:UseHexalithProjectReferences=false -m:1 /nr:false
dotnet build Hexalith.ChatBot.slnx --no-restore --configuration Release -p:UseHexalithProjectReferences=false -m:1 /nr:false
for project in Server Contracts Client Architecture Conformance UI AppHost Cli Mcp Testing Workers; do
  dotnet test --project "tests/Hexalith.ChatBot.$project.Tests/Hexalith.ChatBot.$project.Tests.csproj" --configuration Release --no-build --no-restore
done
XUNIT_REQUIRE_ZERO_SKIPS=1 dotnet tests/Hexalith.ChatBot.UI.E2E.Tests/bin/Release/net11.0/Hexalith.ChatBot.UI.E2E.Tests.dll \
  -class Hexalith.ChatBot.UI.E2E.Tests.AssociationReviewSurfaceAcceptanceE2ETests \
  -class Hexalith.ChatBot.UI.E2E.Tests.CorrectionPropagationContractE2ETests \
  -class Hexalith.ChatBot.UI.E2E.Tests.AssociationDecisionRecordingE2ETests \
  -class Hexalith.ChatBot.UI.E2E.Tests.MailboxAssociationProjectionBrowserTests \
  -class Hexalith.ChatBot.UI.E2E.Tests.WhyProjectCorrectionProgressBrowserTests
XUNIT_REQUIRE_ZERO_SKIPS=1 dotnet tests/Hexalith.ChatBot.IntegrationTests/bin/Release/net11.0/Hexalith.ChatBot.IntegrationTests.dll \
  -class Hexalith.ChatBot.IntegrationTests.ScaffoldTopologySmokeTests
python3 -m unittest discover -s tests/ci-actions -v
python3 -m unittest discover -s .github/scripts/tests -v
test "$(sha256sum src/Hexalith.ChatBot.Client/Generated/HexalithChatBotClient.g.cs | cut -d' ' -f1)" = "$(tr -d '[:space:]' <tests/fixtures/hexalith-chatbot-generated-client.sha256)"
```
