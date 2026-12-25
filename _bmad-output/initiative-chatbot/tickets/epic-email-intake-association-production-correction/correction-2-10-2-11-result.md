---
title: "Association correction and propagation"
status: built
integration_branch: main
interactive: true
review: medium
baseline_revision: 8096008423f58c8ce5226475de932b9d068c9cc8
---

# Association correction and propagation

Both stories are built and in review on `main`. Neither is marked done. The changes remain unstaged and uncommitted at `80960084`. Nothing was pushed. Story 2.10 keeps its original baseline.

| Story | Status | Evidence |
| --- | --- | --- |
| [2.10](tickets/story-correct-and-supersede-a-project-association-plan.md) | Built, in review | All 13 groups of fixes passed the mapped Debug build, Release build and story checks. |
| [2.11](tickets/story-coordinate-complete-correction-propagation-result.md) | Built, in review | All seven acceptance scenarios passed with controlled owners. The hosted topology and live authorization gates remain open. |

## Review

Story 2.10 kept its pinned quick review. The integration review used independent two-pass checks across admission and scoring, workflow and containment, projections, contracts and UI. The working copies of Builds, Parties and Tenants differ from the index. Verification used the original index with private local checkouts of its 16 recorded revisions.

The wider integration run included 25 additional browser checks on the verified Story 2.10 source. The distinct-destination test in `MailboxAssociationProjectionBrowserTests` could not locate the submit button. The isolated rerun reproduced it. The fixture now supplies the authorized destination list. The isolated rerun passed with the stronger assertions.

The first combined Story 2.11 browser run passed 44 checks with zero skips, including the expanded scenario. The independent domain and workflow reviews led to 22 failing cases in a focused 323-test run. Four of those cases also reproduced independently in both attachment projection stores. The projection, contract and UI review added checks on authority changes, completed context and navigation. The subsequent focused runs passed 415 server tests, 364 UI tests and eight browser cases.

## Verification & AC Proof

The [final run](tickets/story-coordinate-complete-correction-propagation-result.md#verification--ac-proof) passed the 92-project mapped Debug build and Release package build, 7,415 ordinary tests, 52 browser checks, three topology checks and 16 Python checks. Zero tests failed or skipped. The generated client checksum and Git whitespace checks passed. BMAD trace reported no uncovered requirements, missing context or plan drift.

This run covers the two requested stories. Their shared requirements are shown once. The ticket store declares no additional epic invariants or OKRs.

| Requirement | Evidence |
| --- | --- |
| R7, R23. Authorized supersession | [Story 2.10 verification](tickets/story-correct-and-supersede-a-project-association-plan.md#verification--ac-proof) covers dual authority, conflict handling and receipt replay. [Story 2.11 AC1 and AC3](tickets/story-coordinate-complete-correction-propagation-result.md#verification--ac-proof) require the full plan and every owner outcome. |
| R8, R21. Decision and correction evidence | Story 2.10 exercises idempotency, scoped evidence and denied reads. Story 2.11 AC2 and AC7 cover versioned attempts, audit participation and prior-generation authorization. |
| R29. Optional learned signals | Story 2.10 records the opt-in at commit and verifies redaction, explanation and replay. |
| R26, R28. Progress, containment and recovery | Story 2.11 AC4–AC6 exercise both Projects, AI context, pending work, failures, deadlines, P2 and recovery. No completion may rely on a coordinator assertion. |
| Epic acceptance and increment gates | **NOT VERIFIED** for the full production mailbox path, hosted restarts, live owner participation, measured p95 and A6/A13 approval. The production-topology ticket is 2.12. This run does not close the epic. |
