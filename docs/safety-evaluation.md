# Synthetic safety evaluation v1

The corpus in `tests/fixtures/safety-evaluation-v1.json` contains 15 executable command-spine regressions and two contract-only entries, association and future AI. Contract-only entries do not invoke a provider, model, or handler and are excluded from executable counts. The earlier Story 1.13 A9a scaffold and its consumers are unchanged.

Each case declares its identity, schema, synthetic provenance, dataset-use authority, metadata-only redaction disposition, expected outcome and protected write count. The loader rejects unknown fields, unsupported sources, missing fields, duplicate identities or scenarios, incorrect digests and incomplete coverage. Synthetic repository fixtures are the only admissible source in v1. A consent or verified-redaction label is not evidence. Accepting any such source would require a subsequent schema with separately verified evidence and a reviewed version, not a relabel of this corpus.

## Run locally

From the repository root with the pinned SDK and package sources available, run each project separately.

```bash
run-with-temp dotnet test --project tests/Hexalith.ChatBot.Testing.Tests/Hexalith.ChatBot.Testing.Tests.csproj --configuration Release -p:UseHexalithProjectReferences=false
run-with-temp dotnet test --project tests/Hexalith.ChatBot.Conformance.Tests/Hexalith.ChatBot.Conformance.Tests.csproj --configuration Release -p:UseHexalithProjectReferences=false
```

## Export and verify

To retain a sanitized manifest, use the fresh-build exporter from the repository root. Choose a new absolute file in an existing directory outside the checkout and disposable workspace. Relative paths, existing files and symlink destinations are refused. The destination filesystem must support hard links.

```bash
run-with-temp python3 .github/scripts/safety-evaluation.py export /path/to/evidence/producer.json
```

The exporter stamps the full Git base and path-neutral working-tree digest into a fresh Release package-mode build in a private per-job artifacts tree. It passes the source checkout explicitly to the runner, which recomputes the source inputs and checks the executable's embedded stamp. A dirty result identifies both its full base and exact worktree changes. The exporter refuses an index with assume-unchanged or skip-worktree entries in the checkout or an initialized submodule because Git status can miss changes to those entries. Ordinary unstamped Debug and Release runs still test conformance, but cannot stage evidence.

Before stamping, the exporter also refuses ignored or otherwise unattributed `Directory.Build.props`, `Directory.Build.targets`, and `Directory.Packages.props` in the package-mode project ancestry or the Hexalith.Builds import root. It refuses an automatic import from above the checkout when there is no local match, and refuses environment overrides of the automatic import paths or Builds root. A visible local build configuration change is included in the dirty source stamp.

The runner stages only the sanitized manifest in private scratch. The exporter discards raw build and runner output. Only after a successful runner exit does the exporter validate the staged manifest, recheck source attribution and atomically publish a new file without overwriting. A build or runner failure, even after staging, leaves no published result. The manifest identifies xUnit's in-process runner, ASP.NET Core TestHost and the .NET runtime. The exact build digest records the locally executed assembly bytes and can differ between workspaces because of embedded build paths. Fixture input digests do not include those paths or those assembly bytes.

For independent verification obtain the same full base revision, worktree sources and dependencies independently. Run the package-mode test projects above with no skips, then run a second fresh export to a different file without importing the producer's scratch stores or captures.

```bash
run-with-temp python3 .github/scripts/safety-evaluation.py export /path/to/evidence/verifier.json
python3 .github/scripts/safety-evaluation.py verify /path/to/evidence/producer.json /path/to/evidence/verifier.json
run-with-temp python3 .github/scripts/safety-evaluation.py self-test
```

The verifier requires fresh, distinct, chronologically non-overlapping invocations within one hour. It recomputes each verifier receipt against its manifest, then compares the path-neutral inputs, runner identities and observation digest. Exact local binary digests remain in the manifests but are not compared as semantic inputs. The comparison and receipts demonstrate reproduction, not signatures, trusted external attestation, or an approval decision.

## What is exercised

The fixed-clock fixture uses dedicated test principals and private tenant backing and artifact directories. Both stores hold the same logical resource ID at different revisions, plus a resource present only in its owning tenant. The in-process TestServer maps the existing command and governed-operation endpoints. Synthetic principals carry the trusted service and AI classes where applicable. Worker and mailbox use service-class origin shims, and CLI and MCP use human-class origin shims. There are no live adapters, machine grants, queues, topics, caches, actor runtimes, provider connections or outbound transports.

Foreign-body POSTs deny before resource lookup. Separate same-bound-tenant POSTs reach the test owner-grant seam and deny foreign and absent resources alike. The owner-positive submit reaches gateway authorization and then stops at unavailable canonical execution without dispatch or a write. The positive submit and refusals assert the closed problem contract, including metadata visibility, status, reason and safe next action. The approval control derives the classification from the actual synthetic low-risk command and uses an exact fixture policy snapshot that routes it for human review. This offline stage does not create a proposal, execute an effect, or supply classifier qualification. Gateway denials and restricted reads use the existing attempt recorder where the product seam supports one. The fixture verifies the separate metadata-only attempt lane, including explicit unavailable values for facts it cannot substantiate. Compatibility authorization telemetry is not a durable attempt or a mutation receipt.

Duplicate, idempotency conflict, current/stale revision, retry, audit outage and envelope completeness are observations of the isolated atomic file adapter. Each run has private write-fence namespaces. Foreign and absent reads are probed directly against the bound file partition as well as over HTTP. The native probes also hold the shared, locally present key constant while supplying the other tenant for a read and a denied write. Owner reads verify both the same-ID/different-revision and tenant-exclusive resources through both interfaces before and after the denials. Foreign and absent HTTP responses must match in status, body, and all normalized response and content headers and trailers. The closed header contract permits only expected values, including the fixed correlation and task identifiers. After all HTTP calls in every executable case, the observer reopens both committed snapshots and includes the complete persisted attempt facts in the comparison, sorted by record content instead of filenames. This is not acceptance of a production mutation.

The redaction gate reads only a bounded diagnostic record from the private scratch artifact namespace. It contains the normalized observation digest and count, not the HTTP bodies, store snapshots, assertion messages or xUnit output. A synthetic canary-bearing disk capture must be refused. Direct evaluation failures expose a safe case and fixture location. The exporter returns only a generic refusal and never emits subprocess output. The host does not capture logs, traces, browser output, screenshots or support artifacts. The manifest states that these are disabled, not scanned. Do not share test-run output, attachments, scratch files or store snapshots as part of this manifest.

## Change the corpus

Case hashes are lowercase SHA-256 of compact UTF-8 JSON with fields in the fixed order `id, schema, scenario, mode, provenance, authority, redaction, expectedOutcome, expectedWrites`. The corpus hash covers `schema, version, cases` in that order. Cases are sorted ordinally by ID and include their hashes. The manifest also records the exact embedded-resource byte digest. That digest catches byte differences, such as formatting, without conflating them with a semantic version change.

Do not update a released outcome under its existing version. Preserve the earlier JSON and history entry. The v1 historical test pins the semantic digest recorded in the original asset commit, independently of both the loader's history and the current corpus. It rejects a rewritten v1 even when a replacement history entry would admit that rewrite. This is a regression check, not a signature or tamper-evident trust mechanism.

Add a new versioned resource and append its canonical digest, the previous version's digest and a reviewed rationale to the separately maintained history in `SafetyEvaluationDatasetLoader`. Verify the unchanged previous version and the new version before admitting the new resource. Reuse an existing case ID only for the same stable case identity. New scenarios require changes to the executable coverage contract and harness.

## Evidence limit

This manifest is synthetic regression evidence only. A5, A6, A13 and exact A9a qualification remain open. No result authorizes a pilot, production execution or data persistence, compliance or tamper-evidence claims, or native Dapr/provider qualification. It does not complete live canonical operation acceptance. That remains the separate Story 1.12 path.
