---
title: 'Create Reproducible Safety Evaluation Assets'
type: feature
ticket: 11
created: '2026-12-06'
status: done
baseline_revision: '1461a5a10aa9c482b595e490ced5df3d53c143a9'
route: full
route_source: auto
risk: medium
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 2
context:
  - _bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md
  - docs/story-evidence-integrity.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R12, R13, FR92, FR93, ARCH-19, ARCH-33, ARCH-37, ARCH-39, NFR3, NFR4, NFR9a, NFR10, NFR11, NFR32, NFR50, NFR59, NFR65, NFR68.

**Problem:** The old A9a scaffold is not a versioned, reproducible evaluation of the command spine. Reviewers need safe, runnable regression assets with explicit evidence limits.

**Approach:** Bind a synthetic dataset to isolated conformance runs, independently observed outcomes, and a redaction-gated evidence manifest.

## Boundaries & Constraints

**Always:** Fail closed, preserve tenant boundaries, collect metadata only. Compare actual sandbox backing state and API results. Allow non-mutating attempt records only on their separate lane.

**Never:** Use production data, credentials, endpoints, or effects. Do not extend public surfaces, mutate release gates, claim native Dapr/provider qualification from a test backing store, or perform Story 1.12 (Accept Live Canonical Operation Execution).

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|---|
| R12 | Admit | Stable case identity, schema, provenance, authority, redaction result, expected outcome, SHA-256 | Admit only complete, verified records. Initial corpus synthetic; require explicit evidence of consent or verified redaction for any such record, never trust a bare label. | Reject missing, unsupported, duplicate, or tampered data with safe diagnostics. |
| R13 | Resolve sandbox | Two tenants with the same logical resource ID | Isolate stores, keys, topics, queues, caches, actors, identities, artifacts. Use dedicated test identities and deterministic local adapters. | Reject shared/foreign/live bindings before execution. |
| R13 | Deny crossing | Human, service, worker, mailbox, CLI, MCP, AI fixture personas | Foreign and absent targets have indistinguishable safe responses, no protected leakage, and unchanged protected end state. Verify API, owner-positive control and direct backing-store snapshot. | Fail on any dispatch, unexpected write, or leakage. |
| R12 | Publish result | Complete redaction inventory and exact run provenance | Report dataset/fixture/contract digests and versions, code revision, config/seed, runner, timestamps, result and independent-verification status/ref. | Redaction failure invalidates the run and blocks sharing; stale or incomplete evidence is non-qualifying. |

</frozen-after-approval>

## Code Map

- `src/Hexalith.ChatBot.Testing/Fixtures/TenantScopedFixtureManifestLoader.cs` and `tests/fixtures/story-1-13-tenant-scoped-evaluation-dataset.json` — reuse resource loading pattern; keep historical A9a schema and consumers intact.
- `tests/Hexalith.ChatBot.Conformance.Tests/Harness/` — `GovernedCommandConformanceHarness`, `IsolationActorMatrix`, `IsolationHttpHost`, and `CrossTenantIsolationHarness` supply fixed-clock gateway facts, persona shims and API observations. `SyntheticAtomicMutationFixture.ReadCommitted` supplies independent direct file-backed inspection. Existing single-tenant `TenantScopedFixtureHarness` is insufficient.
- `tests/Hexalith.ChatBot.Conformance.Tests/AtomicMutationConformanceTests.cs` supplies audit failure/completeness controls. Reuse gateway admission-profile seams for offline approval classification and refusal. `tests/Hexalith.ChatBot.IntegrationTests/PolicyIsolation/PolicyRefusalNativeObservationVerifier.cs` is a distinct external acceptance path.

## Tasks & Acceptance

**Execution:**
- [x] `tests/fixtures/safety-evaluation-v1.json`, `src/Hexalith.ChatBot.Testing/Fixtures/SafetyEvaluationDatasetLoader.cs`, `tests/Hexalith.ChatBot.Testing.Tests/Fixtures/SafetyEvaluationDatasetTests.cs` — embed in both affected project files. Validate strict admission, coverage and immutable version/digest history. Prove an outcome edit under the same version fails and a versioned change requires rationale.
- [x] `tests/Hexalith.ChatBot.Conformance.Tests/SafetyEvaluationTests.cs`, `tests/Hexalith.ChatBot.Conformance.Tests/Harness/SafetyEvaluationSandbox.cs` — run manifest expectations through existing seams per tenant, pair API and direct backing-state observations, and compare two independently constructed runs. Prove isolation with owner-positive and mismatched-binding controls.
- [x] `src/Hexalith.ChatBot.Testing/Fixtures/SafetyEvaluationEvidence.cs`, `tests/Hexalith.ChatBot.Testing.Tests/Fixtures/SafetyEvaluationEvidenceTests.cs`, `docs/safety-evaluation.md` — inventory logs, traces, screenshots, browser output, support artifacts and diagnostics. Validate metadata and sentinel controls, fail closed on missing or unreviewable artifacts, and allow only sanitized manifests out. Document exact rerun and verifier steps.
- [x] `.github/scripts/safety-evaluation.py`, `tests/Hexalith.ChatBot.Conformance.Tests/SafetyEvaluationTests.cs`, `docs/safety-evaluation.md` — build to a private per-job artifacts tree. Disable raw subprocess output in the exporter, pass the checkout explicitly to the stamped runner, and stage the sanitized runner result privately. Publish the final file atomically without overwriting only after the runner succeeds and the manifest validates. Cover runner failure after staging and the Git flags that can hide tracked changes.
- [x] `tests/Hexalith.ChatBot.Conformance.Tests/Harness/SafetyEvaluationSandbox.cs` — check native foreign/absent reads and owner controls in the bound partitions, and repeat owner reads through the API after the denials to prove unchanged end state. Use private write-fence namespaces. Validate the complete safe problem contract for positive admission/refusal observations and couple the approval stage to a classification admissible for its actual synthetic command. Keep live qualification unavailable.
- [x] `src/Hexalith.ChatBot.Testing/Fixtures/SafetyEvaluation*.cs`, `src/Hexalith.ChatBot.Testing/Hexalith.ChatBot.Testing.csproj` — keep evaluation types internal to the test-fixture library. Grant only the conformance test assembly the additional access it needs.

- [x] `tests/Hexalith.ChatBot.Conformance.Tests/Harness/SafetyEvaluationSandbox.cs` — probe the shared, locally present native key under the other tenant, for reads and a denied write. Reopen both committed snapshots after all HTTP calls in every executable case and include the full persisted attempt facts in deterministic observations, sorted independently of filenames. Compare status, body and all normalized HTTP headers, including content headers and any trailers, validate the fixed correlation/task identifiers, and reject unexpected header names or values without writing wire artifacts.
- [x] `.github/scripts/safety-evaluation.py` — fail closed before stamping when effective project-ancestor build configuration is ignored/unattributed. Cover automatic `Directory.Build.props`/`.targets` and `Directory.Packages.props` imports for the exporter project graph and the Builds import root without adding a CI gate. Add a private synthetic regression control.
- [x] `tests/Hexalith.ChatBot.Testing.Tests/Fixtures/SafetyEvaluationDatasetTests.cs`, `docs/safety-evaluation.md` — pin the previously recorded v1 semantic digest in the historical baseline test, independently of the loader history and current corpus. Exercise a rewritten v1 pin and a valid append without changing the shipped corpus or claiming tamper-evident trust.

**Acceptance Criteria:**
- R12: When inspecting the corpus, positive and negative cases cover authorization, redaction, duplicate, conflicting idempotency, revision, retry, approval classification, refusal, audit unavailable and canonical envelope completeness. Association and future AI are contract-only and excluded from executable counts.
- R13: When repeating the same dataset/config/seed/contracts/revision, normalized commands, transitions, outcomes and audit facts match across fresh runs; runtime paths and wall-clock provenance remain separate.
- R12: When referencing any synthetic manifest, A5, A6, A13 and exact A9a remain open; the manifest offers no pilot, compliance, tamper-evidence or production authority.

## Implementation Notes

- v1 embeds 15 executable and two contract-only cases. Admitted sources are synthetic only.
- Matrix audit: `SafetyEvaluationDatasetTests` checks admission and semantic version locking. `SafetyEvaluationTests.MismatchedBindingsAreRejectedBeforeExecution` and `ReproduceSafetyEvaluationAndPublishOnlyTheSanitizedManifest` cover resolution, API/backing-store denial and owner controls, deterministic observations, and evidence production. `SafetyEvaluationEvidenceTests` exercises inventory, canaries, expiry and provenance mismatches.
- Initial Release package-mode verification: Testing.Tests 64 passed, Conformance.Tests 242 passed, zero failures or skips.
- After review fixes, Release package-mode verification passed with 64 Testing.Tests and 248 Conformance.Tests, zero failures or skips. The exporter reproduced equal observations in two fresh builds. Its verifier rejected copied and malformed manifests in the self-test.
- Evidence is synthetic. No external acceptance, live provider, or native Dapr qualification was run. No ticket status or release gate changed.
- Resumed verification on the revised worktree: Testing.Tests 64 and Conformance.Tests 248 passed in Release package mode, zero failures or skips. Python exporter controls 4 passed. Two fresh exports matched. The first out-of-tree conformance build could not resolve the solution-relative oracle fixtures. Re-running with the solution marker and source paths linked into the private scratch root passed all 248 tests without changing the suite.
- After the quick recheck fixes, fresh private Release package-mode builds passed Testing.Tests 64 and Conformance.Tests 249, zero failures or skips. The exporter self-test passed all 5 controls and the two fresh stamped manifests matched. The source stamp was taken before these review-record-only updates.

- Committed-build review fixes verified in private Release package-mode artifacts: 65 Testing.Tests and 249 Conformance.Tests passed with zero failures or skips. All six exporter controls passed. Separate fresh builds reproduced all 15 executable cases, with two contract-only fixtures excluded. Comparison passed against source stamp `a452c82acfa895ea5fc77d98cb99e05d300bea91f8355594f99b31ffd785c626` at dirty base `7a40a96207b54de3eedf07ff34a6c6eac7ba2b29`, before this review-record update.

- After recheck patches, final Release package-mode verification passed 65 Testing.Tests and 253 Conformance.Tests, zero failures or skips. All six exporter controls passed. Two fresh exports compared equal on 15 executable cases (two contract-only) for dirty source stamp `8d97457852423d62d41c8e68208fec98ab058dd024d03f9892ecf26411c05369` at base `7a40a96207b54de3eedf07ff34a6c6eac7ba2b29`, before this metadata-only closeout. No live or provider qualification is claimed.

## Plan Change Log

- Resumed quick review re-derivation: verify completed sandbox isolation through both interfaces and validate the safe problem and approval contracts, not only digest equality or a constructed gate input. Put fresh builds and staged manifests in private job storage, suppress raw exporter subprocess output, and publish only after successful runner exit and manifest validation. Exclude evaluation helpers from the shared package API. This avoids preserving a passing but insufficient evidence path.
- KEEP the existing synthetic-only immutable corpus and expected outcomes, closed coverage and no-egress composition, authorization and atomic-adapter split, deterministic digests, explicit gate limitations, and separate non-mutating attempt path. Preserve the existing worktree changes and re-derive only the affected obligations. No Story 1.12 work and no live qualification.

- Committed-build quick review re-derivation: add shared-key wrong-tenant, complete post-HTTP state, response-header and persisted-attempt checks. Attribute automatic build imports before source stamping and verify historical v1 against a prior digest rather than deriving the expected baseline from the candidate. This avoids passing a repeatability check after dropping a tenant predicate, changing response metadata, omitting audit facts, or rewriting the expected corpus. KEEP the committed initial corpus, existing coverage and gates, local adapters, display-safe exporter output and separate attempt lane. The original implementation is already committed and must be preserved while re-deriving these affected obligations.

## Review Triage Log

Quick review, initial pass: 7 medium, 1 low, 0 high, 0 false, 0 maybe-false.

| Verdict | Route | Evidence |
|---|---|---|
| medium | patch | Fixture provenance mixes absolute-path-bearing DLLs into a cross-checkout comparison. Retain exact binary provenance separately from the normalized comparison. |
| medium | patch | Source and runner identity are not tied to the executable observation. Require build-bound provenance for export and identify the actual test/runtime components. |
| medium | patch | The synthetic atomic path is intentional while A13 is open. The approval-gate observation and scope labeling can still be stronger without taking the canonical execution path. |
| medium | patch | Tests assign only human principal classes and exercise body tenant mismatch only; add trusted actor classes and a resource-boundary comparison under the bound tenant. |
| low | patch | Artifact destination accepts relative paths and stops at descriptor spelling. Guard actual export and explicitly distinguish disabled resources. |
| medium | patch | Publication should not mistake a synthesized metadata summary for a review of raw runner failures; withhold on failure, narrow the capture claim, and keep failure output safe. |
| medium | patch | Only classified attempts reach the fixture-backed ledger. Add coverage for the separate attempt lane in the cross-tenant evaluation, without claiming release audit qualification. |
| medium | patch | The documented comparer accepts copies and does not check receipt binding. Require distinct nonoverlapping runs and verify the receipt. |

All eight findings were patched and reverified. No review finding was deferred.

Resumed quick review:

| Verdict | Route | Evidence |
|---|---|---|
| medium | bad_plan | The build and test in `safety-evaluation.py` inherit stdout/stderr. Their raw failure output bypasses the normalized diagnostic redaction check. |
| medium | bad_plan | The test moves the manifest to the final destination before the exporter checks runner exit. A failing runner cannot revoke that published success. |
| medium | patch | The authorized POST and two direct gateway refusals do not validate their public problem contract. A deterministic leak can evade an observation-digest comparison. |
| medium | bad_plan | Crossing reads the owner API before probes only. The native negative Commit stops at fixture authorization. Add post-probe owner API checks and direct bound-partition reads while retaining protected backing-state checks. |
| medium | patch | All instances share the same two store leaf names, which the synthetic atomic fixture uses as named mutex keys. Independent runs must use disjoint write fences. |
| medium | bad_plan | The approval control attaches append-message metadata to the low-risk execution command. The real classifier binding check would reject that pairing before the tested gate. |
| medium | patch | `git status` can miss updates under assume-unchanged or skip-worktree while the exporter hashes those bytes. Never represent a source tree using those index flags as proven clean. |
| medium | bad_plan | The evaluation model and helper types add public members to the packable Testing assembly. Limit the types to the two test callers. |
| medium | bad_plan | The exporter uses fixed checkout bin/obj outputs despite its disposable workspace requirement, so concurrent fresh builds can interfere. |

Quick recheck:

| Verdict | Route | Evidence |
|---|---|---|
| medium | patch | The default SDK compile glob can pick up ignored source such as `orleans.codegen.cs` under a project while the stamp still describes a clean Git tree. Reject unaccounted local compile inputs before a stamped build and test the refusal. |
| medium | patch | The bounded diagnostic is scanned but the file inventory of the executing cases is never checked. Verify the actual reserved capture directories have no extra entries and test rejection of an unexpected file. |
| medium | patch | A low-risk decision routed to review is not an approval-required risk classification. Assert the real classification separately for an exact, state-changing synthetic proposal. |
| medium | patch | Per-persona attempt checks miss extra records under an unexpected actor or in a foreign ledger. Compare complete per-tenant attempt inventories in addition to the protected committed snapshots. |
| medium | patch | The owner-read shape admits unchecked string values that could disclose a foreign marker. Assert the fixed wire values and exclusion of foreign identifiers. |
| low | patch | New internal fixture members lack the repository-required XML summaries. Add direct documentation without changing the types' API. |

Both resumed review rounds are resolved. All six recheck findings were patched and reverified, with no deferrals.

Committed-build quick review:

| Verdict | Route | Evidence |
|---|---|---|
| medium | patch | The native wrong-tenant selector is paired with an unseeded resource. `ReadAfter` has independent tenant and resource predicates, so the existing negative does not detect omission of the tenant predicate. |
| medium | patch | The protected snapshot is collected before `ReadAsync`; only the authorization-allow branch reopens both partitions afterward. The remaining cases check attempt facts only after HTTP. |
| medium | bad_plan | `SendAsync` drops all headers other than media type even though `ChatBotCorrelationMiddleware` writes correlation and task headers. Comparing only the body cannot detect a difference or disclosure in other HTTP metadata. |
| medium | patch | The ordinary-case observation omits `ReadAttempts` even though the restricted-read reason is not compared to a single exact value. Distinct emitted audit facts can therefore hash identically across runs. |
| medium | bad_plan | Source stamping excludes ignored files and the supplementary scan matches source/resource extensions only. A nearer project-local build props or targets file could alter the build without changing the source stamp. |
| medium | bad_plan | The prospective history test derives its v1 baseline from `Read()`, and production admission compares against the candidate history. A simultaneous change to v1 and its pin has no independent previously recorded value to disagree with. |

Committed-build quick recheck:

| Verdict | Route | Evidence |
|---|---|---|
| medium | patch | The pinned NuGet SDK selects an automatic catalog using both `_DirectoryPackagesPropsBasePath` and `_DirectoryPackagesPropsFile`; the current environment guard omits them. |
| medium | patch | Duplicate and retry compare return values against another read through the same receipt path but only check their status codes against the persisted outcome. Check the full returned receipts against the reopened snapshot. |
| medium | patch | The attempt reader ignores unexpected JSON fields, and the redaction check inspects only its reserialized DTO. Check the precise persisted record representation so unknown data cannot disappear before validation. |
| medium | patch | The compatibility failure fact uses tenant and actor inputs separate from the durable attempt. Check each fact against the originating tenant, actor and fixed wire metadata, in addition to the counts. |

The committed-build review and its recheck are resolved and reverified. No findings were deferred.

## Design Notes

Version-lock a canonical corpus digest independently of the case hashes. Route only allowlisted sandbox resources from trusted fixture context; never load ambient configuration. Observe snapshots directly from the fixture backing directories. Use synthetic canaries; block opaque captures without verification. Bind dirty runs to full Git base plus source digest, and never represent them as clean-revision results.

## Verification

- `run-with-temp dotnet test --project tests/Hexalith.ChatBot.Testing.Tests/Hexalith.ChatBot.Testing.Tests.csproj --configuration Release -p:UseHexalithProjectReferences=false` — admission, versioning, redaction and provenance pass, zero skips.
- `run-with-temp dotnet test --project tests/Hexalith.ChatBot.Conformance.Tests/Hexalith.ChatBot.Conformance.Tests.csproj --configuration Release -p:UseHexalithProjectReferences=false` — executable matrix, repeatability, API and sandbox-native-state checks pass, zero skips.
- `run-with-temp python3 .github/scripts/safety-evaluation.py self-test` — verify exporter failure controls and receipt comparison.
- Run two separate `run-with-temp python3 .github/scripts/safety-evaluation.py export <distinct-absolute-path>` invocations, then `python3 .github/scripts/safety-evaluation.py verify <producer-path> <verifier-path>` — verify isolated fresh builds and matching synthetic observations.

## Completion

- **Completed commits:** `fba0485e73b7007659ed8d49fb6b88bb3b5121a2` and `1e03691029dd5fa4617ac6c74aa1465d305a9433` (PR [#5](https://github.com/Hexalith/Hexalith.ChatBot/pull/5), merged on `main` at `95fc4d848aad71e34df1004945e8da9f4144be75`).
- **Review status:** Closed across 5 quick review/recheck passes (`review_loop_iteration: 2`; 33 findings patched and reverified, 0 open findings, 0 deferrals).
- **Acceptance mapping:**
  - **R12 (Corpus admission, immutability, historical v1 pin, redaction & provenance manifest):**
    - `Hexalith.ChatBot.Testing.Tests` · `SafetyEvaluationDatasetTests`: `EmbeddedCorpusAdmitsExactlyTheSyntheticEvaluationCoverage`, `EditedOutcomeCannotReuseAnExistingVersion`, `HistoricalV1PinRejectsEvenAnInternallyConsistentRewrite`, `ChangedCorpusRequiresAppendOnlyHistoryAndRationale`, `InvalidCorpusFailsWithSafeDiagnostics`.
    - `Hexalith.ChatBot.Testing.Tests` · `SafetyEvaluationEvidenceTests`: `ReproducibleDirtyRunRemainsBoundToItsBaseAndSource`, `MissingOrUnreviewableArtifactWithholdsEvidence`, `RejectsStaleIncompleteAndMismatchedProvenance`.
  - **R13 (Isolated tenant sandboxes, cross-tenant negative controls across personas, deterministic repeatability & private scratch staging):**
    - `Hexalith.ChatBot.Conformance.Tests` · `SafetyEvaluationTests`: `ReproduceSafetyEvaluationAndPublishOnlyTheSanitizedManifest`, `BuildAttributionRequiresExactBaseAndSource`, `RunnerStagesOnlyInPrivateScratchOutsideTheCheckout`, `CaptureAndAssertionFailuresWithholdRawDiagnostics`, `UnlistedOnDiskCaptureWithholdsEvidence`, `MismatchedBindingsAreRejectedBeforeExecution`.
    - `.github/scripts/safety-evaluation.py` (`self-test`, `export`, `verify`).
- **Verification evidence:**
  - Product CI (`ci.yml`) passed on exact merge commit `95fc4d848aad71e34df1004945e8da9f4144be75`: [run 47670282032](https://github.com/Hexalith/Hexalith.ChatBot/actions/runs/47670282032) (`success`), and continues passing on `origin/main` `3d79847f2b5cc75b7fc91c4d07273eb568b154fe`: [run 51998899630](https://github.com/Hexalith/Hexalith.ChatBot/actions/runs/51998899630) (`success`).
  - Release package-mode runs: `Testing.Tests` 65 passed / 0 failed / 0 skipped; `Conformance.Tests` 253 passed / 0 failed / 0 skipped; `.github/scripts/safety-evaluation.py self-test` 6/6 controls passed; two independent fresh exports matched across 15 executable cases (2 contract-only excluded).
- **Explicit scope gaps:** Synthetic-only regression assets by design (`docs/safety-evaluation.md`); A5 (AI provider), A6 (data protection / Story 1.6), A13 (owner-dispatched atomic writes / Story 1.8), exact A9a calibration, and live canonical execution (Story 1.12) remain open and are not claimed by this story.
