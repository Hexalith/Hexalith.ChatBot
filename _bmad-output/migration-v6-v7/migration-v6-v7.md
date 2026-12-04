---
type: migration
title: "ChatBot BMad Method v6 to v7 staged migration"
status: done
created: 2026-12-04
---

# ChatBot BMad Method v6 → v7

## Approved decision

The maintainer approved this staged migration on 2026-12-04.

Move active BMad planning and tracking to one in-repository initiative, `initiative-chatbot`. Keep the old story-evidence gate intact during the cutover. This is a staged compatibility migration, not a retirement of the v6 evidence store. The approval below is for implementation of this plan, not for changes to application or gate code.

- Request: move now instead of waiting for the six active stories. Carry forward the ledger status of open work. Keep the existing repository as the ticket store and use the configured source folders, `_bmad-output/planning-artifacts` (140 files) and `_bmad-output/implementation-artifacts` (404), plus the two ChatBot spec folders under `_bmad-output/specs`. No additional source or repository was requested.
- Keep one initiative. The ChatBot architecture, recovery-provenance architecture, UX system, PRD, product brief and canonical specs support the same product. Keep all dated versions and run companions; archive no versions by age.
- Keep unstarted current stories as entries without plans. Retain all original pre-slice and out-of-scope records, no resurrection of historical story IDs as active assignments. Loose maintenance specs remain valid standalone build input. Create the required `backlog/` and `archive/` with `.gitkeep` only if empty.
- The installed Method 7.2.0 ships the matching **6 → 7** migration. The old epics, sprint ledger, v6 build frontmatter and document folders are present, as are two classic `SPEC.md` folders without `stories.yaml`. No active initiative, v7-preview flat breakdown, or `spec-<slug>.md` plus `.memlog.md` pre-release pair was found.
- Verified backup: `.v6-v7-migration-backup-20261204-2113/` contains the complete original `_bmad/` and output tree. It is ignored by Git. It will never be staged or modified.
- Repository checkpoint: `973f0390` is the current committed starting point. Keep the existing dirty paths (`.cursor/rules/root-submodules-only.mdc`, `.github/copilot-instructions.md`, `AGENTS.md`, `CLAUDE.md`, `README.md`, and `docs/story-evidence-integrity.md`) outside every migration commit. Do not fetch, switch branches, amend, pull, or push. Use path-scoped Conventional Commits for the approved migration steps and the repository's commit validator. The local initiative selector is ignored and will not be committed.

## Compatibility boundary

The validator reads legacy path bytes and compares lifecycle values across commits. In particular `TransitionDetector.cs` rejects removal of completed old records or removal of terminal sprint or technical-ledger statuses, and evidence contracts bind to the old story paths. Some architecture, contracts, integration and E2E tests also open specific v6 paths. No gate, CI, policy, test, source or outside-store documentation files are modified in this migration.

- Preserve the **entire** `implementation-artifacts/` tree at current paths and exact bytes during migration, including original story records, sprint ledger, historical records/retrospectives, test summaries, evidence reports and contracts. Keep the old `technical-enablers.md` at its original path and link it as the sole authoritative TE-1/TE-2 ledger.
- Preserve at their old paths the external readers' planning inputs listed as copies or links in the file map. This includes the full PRD document folder and its addendum, `architecture.md`, `epics.md`, the release decision log, and the two cited evidence-policy proposals. Do not replace these files with symlinks or regenerate evidence.
- The v7 initiative is the active planning tree, not a new way to approve completions. Until the compatibility paths can be retired, approved future completion still goes through the v6 records-only lifecycle and CI gate first. Mirror a terminal result into v7 only after the gate accepts it. The archived sprint ledger in the initiative is a migration snapshot, not an editable ledger. No status is promoted by this migration. Keep the old deferral ledger at its original path and link it from the initiative, avoiding duplicate ownership.
- Treat old compatibility documents as read-only migration snapshots except where a current gate or release workflow still owns an update. Do not create two editable copies of the release decision log; keep its authoritative old file and route the v7 tree to it. Verify pinned old paths and new authority links in the cutover rehearsal.
- The repository's approved September evidence crosswalk forbids status carry-forward from superseded story numbers. Match by approved current scope and title, not the numeric ID alone. The older scoped recovery record numbered `12-15` stays historical; the separate, current exact-candidate qualification story remains `backlog`. The current Story 8.1 ledger says `review`, but its local canonical build record says `done`; keep the original byte-for-byte, and project `in-review` for 8.1 until the discrepancy is cleared in a separately approved completion. This does not undo any prior implementation evidence. For 1.3, use the numbered canonical follow-up as the latest build record and merge the original current-scope build history under **Prior builds**. Story 1.6 startup and owner-service remediation records remain separate historical/standalone evidence, not replacements for the policy-snapshot story.

## Cutover order

1. Confirm this plan with the maintainer. Record the approval and confirm the backup hashes and worktree still match the scoped input inventory. Rehearse the changes in an isolated temporary repository before touching live artifacts.
2. Relocate unpinned planning documents and both current spec folders according to the map, preserving history with `git mv` for tracked moves. Copy the pinned planning inputs needed in v7 and keep their original bytes at the paths consumed outside the tree. Add the UX run router named after its folder and an inherited-data index for the historical implementation artifacts and retrospectives. Do not imply those retrospectives apply to the recut epic tree.
3. Build the initiative envelope from the approved PRD and addendum, and create the thirteen epic envelopes and story breakdowns. Use the canonical coverage map and every story's given/when/then criteria, preserve original order and ID, explicitly cite every covered requirement, and preserve actual prerequisite language without inferring blockers from sequence alone. Derive epic **Done when** checks from their approved source outcomes and criteria. Keep all four open sprint action items with owner and original wording, retaining completed action history only in the source snapshot.
4. Create eleven canonical build plans using the exact records below, preserving original acceptance, implementation and review history and copying valid recorded baselines. Do not synthesize baselines from today's HEAD. Leave older or currently unstarted records in their original historical paths. Render the two classic specs as companion runs with main file names matching their folders; keep their memlogs, source roles, capabilities, and companions intact rather than folding them as preview specs.
5. Calculate and verify all live reference rewrites, including relative paths in moved files, canonical source references, and the project UX design-system configuration. Preserve archival bytes and leave outside-store references unedited and listed below. Update the initiative index's old 146-story snapshot to the verified 147-entry crosswalk, clearly marking the dated September crosswalk historical. Use the ignored `_bmad/custom/config.user.toml` for `[core].active_initiative = "initiative-chatbot"`; keep `core.output_folder` within this repository. Update only the team `[modules.core-tools].design_system` old UX path to the same `DESIGN.md` in the initiative, leaving installer-managed settings unchanged. Run the installed retired-key cleanup only if a matching legacy custom override exists.
6. Verify all fourteen Method checklist items and record results, including the deliberate compatibility exceptions. Compare preserved inputs to the backup and each commit's old Git blob, exercise the active `StoryEvidenceGate detect` on baseline versus candidate (zero transitions), and validate referenced data paths through the focused StoryEvidenceGate, architecture and contracts checks applicable to the changed artifacts. Use `run-with-temp` for the rehearsal and disposable verification; use the repository's .NET 11 Release package mode and project-by-project tests for any test build needed. Run `git diff --check` and BMad `tickets.py status` and `find` against the real candidate. A failing rehearsal blocks the live move; an already-broken input link is listed separately from any introduced break. Report moved paths, historical inputs that stayed, out-of-store links, and baselines unavailable or unverified.

## Target ticket tree

One initiative at `_bmad-output/initiative-chatbot/initiative-chatbot.md`, one initiative order file at `tickets/tickets.toml`, and one story order file at `<epic>/tickets/tickets.toml` per epic. No leaf story files are created for epic entries, only their order entries and, where indicated, a plan. The expected canonical product counts are **13 epics / 147 stories** with **136 backlog, 5 done, 5 in review, and 1 in progress**. TE-1/TE-2, retrospectives and standalone maintenance are excluded.

| Epic | v7 container (relative to initiative) | Ledger state | Current stories |
| --- | --- | --- | ---: |
| 1. First Safe Governed Action & Command Spine | `tickets/epic-first-safe-governed-action-command-spine` | in-progress | 12 |
| 2. Email Intake, Association & Production Correction | `tickets/epic-email-intake-association-production-correction` | backlog | 13 |
| 3. Project Conversation Context, Files & Attachments | `tickets/epic-project-conversation-context-files-attachments` | backlog | 13 |
| 4. Governed AI Action Mediation | `tickets/epic-governed-ai-action-mediation` | backlog | 13 |
| 5. Cross-Surface Parity — CLI & MCP | `tickets/epic-cross-surface-parity-cli-mcp` | backlog | 10 |
| 6. Outbound Communication & Inbound Authenticity | `tickets/epic-outbound-communication-inbound-authenticity` | backlog | 10 |
| 7. Tenant Policy & Bounded Administration | `tickets/epic-tenant-policy-bounded-administration` | backlog | 12 |
| 8. Review Operations, Notifications & Escalation | `tickets/epic-review-operations-notifications-escalation` | in-progress | 10 |
| 9. Runtime Governance Control Plane | `tickets/epic-runtime-governance-control-plane` | backlog | 11 |
| 10. Command Allowlist & Lifecycle Governance | `tickets/epic-command-allowlist-lifecycle-governance` | backlog | 10 |
| 11. Operational Dashboards & Observability | `tickets/epic-operational-dashboards-observability` | backlog | 10 |
| 12. Audit, Compliance Investigation & Recovery | `tickets/epic-audit-compliance-investigation-recovery` | backlog | 15 |
| 13. Governed Interactive Workspace & UI Conformance | `tickets/epic-governed-interactive-workspace-ui-conformance` | in-progress | 8 |

### Canonical story entry map

Epic order file is the corresponding container's `tickets/tickets.toml`. IDs below retain the original value after the dot. `v6_key` is the literal source ledger key, including any historical filename truncation.

| Entry | v6 key | v7 status | v7 plan basename |
| --- | --- | --- | --- |
| 1.1 | `1-1-scaffold-the-runnable-canonical-module-foundation` | done | `story-scaffold-the-runnable-canonical-module-foundation-plan.md` |
| 1.2 | `1-2-publish-the-openapi-contract-spine-and-typed-client` | done | `story-publish-the-openapi-contract-spine-and-typed-client-plan.md` |
| 1.3 | `1-3-bind-every-request-to-trusted-tenant-and-actor-context` | done | `story-bind-every-request-to-trusted-tenant-and-actor-context-plan.md` |
| 1.4 | `1-4-return-versioned-safe-outcomes` | done | `story-return-versioned-safe-outcomes-plan.md` |
| 1.5 | `1-5-establish-stable-operation-identity-and-concurrency-contract` | in-review | `story-establish-stable-operation-identity-and-concurrency-contracts-plan.md` |
| 1.6 | `1-6-persist-the-first-isolated-policy-snapshot` | in-review | `story-persist-the-first-isolated-policy-snapshot-plan.md` |
| 1.7 | `1-7-admit-commands-through-the-single-commandgateway` | done | `story-admit-commands-through-the-single-commandgateway-plan.md` |
| 1.8 | `1-8-commit-a-governed-mutation-and-canonical-audit-atomically` | in-review | `story-commit-a-governed-mutation-and-canonical-audit-atomically-plan.md` |
| 1.9 | `1-9-handle-duplicate-conflicting-and-sensitive-non-mutating-atte` | in-review | `story-handle-duplicate-conflicting-and-sensitive-non-mutating-attempts-plan.md` |
| 1.10 | `1-10-complete-the-first-governed-ui-action` | backlog | — |
| 1.11 | `1-11-create-reproducible-safety-evaluation-assets` | backlog | — |
| 1.12 | `1-12-accept-live-canonical-operation-execution` | backlog | — |
| 2.1 | `2-1-provision-a-governed-mailbox-source-and-ingestion-client` | backlog | — |
| 2.2 | `2-2-capture-an-immutable-mailbox-source-record` | backlog | — |
| 2.3 | `2-3-separate-immutable-mail-sources-from-rebuildable-projections` | backlog | — |
| 2.4 | `2-4-resolve-participants-and-contain-unresolved-actors` | backlog | — |
| 2.5 | `2-5-generate-deterministic-authorized-association-candidates` | backlog | — |
| 2.6 | `2-6-govern-association-rules-and-confidence-thresholds` | backlog | — |
| 2.7 | `2-7-route-association-outcomes-without-silent-contamination` | backlog | — |
| 2.8 | `2-8-record-association-decisions-evidence-and-human-rationale` | backlog | — |
| 2.9 | `2-9-resolve-ambiguous-association-in-the-live-review-surface` | backlog | — |
| 2.10 | `2-10-correct-and-supersede-a-project-association` | backlog | — |
| 2.11 | `2-11-coordinate-complete-correction-propagation` | backlog | — |
| 2.12 | `2-12-run-correction-propagation-in-the-supported-production-topol` | backlog | — |
| 2.13 | `2-13-recover-mailbox-and-association-work-without-duplicate-effec` | backlog | — |
| 3.1 | `3-1-establish-the-tenant-isolated-project-conversation` | backlog | — |
| 3.2 | `3-2-render-associated-email-as-authoritative-conversation-contex` | backlog | — |
| 3.3 | `3-3-show-authorized-participant-and-origin-attribution` | backlog | — |
| 3.4 | `3-4-explain-why-an-email-belongs-to-the-project` | backlog | — |
| 3.5 | `3-5-show-workflow-decisions-status-failures-and-review-history` | backlog | — |
| 3.6 | `3-6-distinguish-informational-and-actionable-conversation-intent` | backlog | — |
| 3.7 | `3-7-distinguish-ai-summaries-and-outcomes-from-source-evidence` | backlog | — |
| 3.8 | `3-8-capture-email-attachments-into-governed-quarantine` | backlog | — |
| 3.9 | `3-9-scan-and-quarantine-unsafe-attachments` | backlog | — |
| 3.10 | `3-10-store-a-clean-attachment-in-the-governed-project-folder` | backlog | — |
| 3.11 | `3-11-inspect-attachment-status-in-conversation-context` | backlog | — |
| 3.12 | `3-12-package-authorized-project-files-for-governed-ai-context` | backlog | — |
| 3.13 | `3-13-complete-the-live-project-conversation-experience` | backlog | — |
| 4.1 | `4-1-capture-complete-task-intent-from-authorized-evidence` | backlog | — |
| 4.2 | `4-2-record-terminal-task-intent-dispositions` | backlog | — |
| 4.3 | `4-3-review-captured-task-intent-and-source-evidence` | backlog | — |
| 4.4 | `4-4-classify-action-risk-with-an-independent-categorical-kernel` | backlog | — |
| 4.5 | `4-5-convert-reviewed-task-intent-into-a-governed-proposal` | backlog | — |
| 4.6 | `4-6-execute-eligible-read-only-assistance-without-external-effec` | backlog | — |
| 4.7 | `4-7-establish-mandatory-approval-for-every-boundary-effect` | backlog | — |
| 4.8 | `4-8-decide-an-ai-action-proposal-without-changing-its-scope` | backlog | — |
| 4.9 | `4-9-review-and-preview-the-frozen-ai-action` | backlog | — |
| 4.10 | `4-10-execute-the-exact-approved-allowlisted-command-once` | backlog | — |
| 4.11 | `4-11-inspect-and-recover-ai-mediation-outcomes-safely` | backlog | — |
| 4.12 | `4-12-invalidate-ai-work-when-association-or-authority-changes` | backlog | — |
| 4.13 | `4-13-complete-the-live-governed-ai-mediation-journey` | backlog | — |
| 5.1 | `5-1-pin-the-singular-m1-parity-contract` | backlog | — |
| 5.2 | `5-2-authenticate-and-tenant-bind-the-cli-user` | backlog | — |
| 5.3 | `5-3-inspect-the-full-parity-set-from-the-cli` | backlog | — |
| 5.4 | `5-4-perform-governed-parity-decisions-from-the-cli` | backlog | — |
| 5.5 | `5-5-separate-human-delegated-and-tool-scoped-mcp-identity` | backlog | — |
| 5.6 | `5-6-expose-the-restricted-mcp-tool-surface` | backlog | — |
| 5.7 | `5-7-perform-human-delegated-parity-decisions-through-mcp` | backlog | — |
| 5.8 | `5-8-preserve-immutable-origin-on-canonically-normalized-commands` | backlog | — |
| 5.9 | `5-9-prove-differential-conformance-across-production-surfaces` | backlog | — |
| 5.10 | `5-10-confirm-live-cross-surface-attribution-and-adoption` | backlog | — |
| 6.1 | `6-1-preserve-provider-authenticity-and-sender-evidence` | backlog | — |
| 6.2 | `6-2-enforce-strict-or-paranoid-inbound-authenticity` | backlog | — |
| 6.3 | `6-3-resolve-the-five-outbound-sender-authority-classes` | backlog | — |
| 6.4 | `6-4-create-an-immutable-outbound-project-email-draft` | backlog | — |
| 6.5 | `6-5-freeze-outbound-content-in-a-mandatory-approval-proposal` | backlog | — |
| 6.6 | `6-6-decide-the-frozen-outbound-proposal` | backlog | — |
| 6.7 | `6-7-review-outbound-communication-on-the-live-s6-surface` | backlog | — |
| 6.8 | `6-8-send-the-exact-approved-project-email-once` | backlog | — |
| 6.9 | `6-9-reconcile-an-unknown-outbound-send-outcome` | backlog | — |
| 6.10 | `6-10-reconstruct-and-qualify-the-complete-communication-history` | backlog | — |
| 7.1 | `7-1-govern-the-closed-chatbot-admin-role-hierarchy` | backlog | — |
| 7.2 | `7-2-separate-aggregate-admin-visibility-from-project-detail` | backlog | — |
| 7.3 | `7-3-operate-only-mailbox-client-or-opaque-queue-partitions` | backlog | — |
| 7.4 | `7-4-enforce-the-closed-versioned-tenant-policy-schema` | backlog | — |
| 7.5 | `7-5-configure-low-risk-eligibility-and-approval-routing-safely` | backlog | — |
| 7.6 | `7-6-configure-mailbox-patterns-and-provider-connections-within-s` | backlog | — |
| 7.7 | `7-7-inspect-mailbox-permission-and-processing-health` | backlog | — |
| 7.8 | `7-8-bound-compliance-administration-and-retention-changes` | backlog | — |
| 7.9 | `7-9-audit-every-administrative-operation-and-qualifying-read` | backlog | — |
| 7.10 | `7-10-administer-tenant-policy-and-mailboxes-on-the-live-s5-surfac` | backlog | — |
| 7.11 | `7-11-govern-service-client-grants-and-revocation` | backlog | — |
| 7.12 | `7-12-prove-the-bounded-administration-safety-matrix` | backlog | — |
| 8.1 | `8-1-build-persistent-tenant-safe-review-queues` | in-review | `story-build-persistent-tenant-safe-review-queues-plan.md` |
| 8.2 | `8-2-filter-sort-and-prioritize-review-queues-server-side` | backlog | — |
| 8.3 | `8-3-resolve-safe-review-actions-and-disabled-reasons` | backlog | — |
| 8.4 | `8-4-claim-and-assign-review-items-without-granting-authority` | backlog | — |
| 8.5 | `8-5-show-the-next-human-action-for-each-review-item` | backlog | — |
| 8.6 | `8-6-detect-stale-waiting-blocked-and-escalation-needed-work` | backlog | — |
| 8.7 | `8-7-configure-bounded-notification-and-escalation-routing` | backlog | — |
| 8.8 | `8-8-dispatch-actionable-notifications-without-approval-fatigue` | backlog | — |
| 8.9 | `8-9-operate-review-queues-on-the-live-s10-surface` | backlog | — |
| 8.10 | `8-10-qualify-review-operations-and-notification-safety-end-to-end` | backlog | — |
| 9.1 | `9-1-establish-the-durable-closed-safety-control-view` | backlog | — |
| 9.2 | `9-2-apply-and-release-controls-through-independent-approval` | backlog | — |
| 9.3 | `9-3-enforce-current-controls-at-commandgateway-admission` | backlog | — |
| 9.4 | `9-4-enforce-controls-in-workers-with-fair-scheduling-and-leases` | backlog | — |
| 9.5 | `9-5-enforce-all-mailbox-source-control-modes-and-release` | backlog | — |
| 9.6 | `9-6-enforce-all-service-client-control-modes-and-release` | backlog | — |
| 9.7 | `9-7-enforce-all-ai-actor-control-modes-and-release` | backlog | — |
| 9.8 | `9-8-enforce-all-command-capability-control-modes-and-release` | backlog | — |
| 9.9 | `9-9-govern-tenant-limits-quotas-and-circuit-breakers` | backlog | — |
| 9.10 | `9-10-operate-runtime-safety-controls-on-the-live-admin-surface` | backlog | — |
| 9.11 | `9-11-qualify-every-safety-control-cell-and-release-flow` | backlog | — |
| 10.1 | `10-1-publish-the-canonical-workflow-family-lifecycle-catalog` | backlog | — |
| 10.2 | `10-2-validate-every-transition-against-its-family-model` | backlog | — |
| 10.3 | `10-3-reject-and-audit-invalid-transitions-consistently` | backlog | — |
| 10.4 | `10-4-separate-catalog-surface-mcp-ai-and-owner-mappings` | backlog | — |
| 10.5 | `10-5-govern-immutable-command-allowlist-versions` | backlog | — |
| 10.6 | `10-6-qualify-the-exact-m0-and-m1-ai-allowlist-members` | backlog | — |
| 10.7 | `10-7-detect-and-contain-owner-contract-or-identifier-drift` | backlog | — |
| 10.8 | `10-8-govern-family-specific-retry-and-successor-semantics` | backlog | — |
| 10.9 | `10-9-govern-command-allowlist-versions-on-the-live-admin-surface` | backlog | — |
| 10.10 | `10-10-prove-lifecycle-and-allowlist-conformance-end-to-end` | backlog | — |
| 11.1 | `11-1-establish-tenant-safe-opentelemetry-contracts` | backlog | — |
| 11.2 | `11-2-project-complete-tenant-safe-operational-health` | backlog | — |
| 11.3 | `11-3-measure-latency-failure-retry-saturation-and-audit-lag` | backlog | — |
| 11.4 | `11-4-publish-versioned-operating-baselines-and-slo-definitions` | backlog | — |
| 11.5 | `11-5-qualify-a11-m1-metrics-and-a11-m2-candidate-bound-observabil` | backlog | — |
| 11.6 | `11-6-run-non-invasive-tenant-safe-synthetics` | backlog | — |
| 11.7 | `11-7-route-alerts-and-prove-error-budget-burns` | backlog | — |
| 11.8 | `11-8-prove-fairness-and-noisy-neighbor-isolation` | backlog | — |
| 11.9 | `11-9-deliver-the-live-s8-operational-dashboard` | backlog | — |
| 11.10 | `11-10-prove-operational-observability-for-the-exact-candidate` | backlog | — |
| 12.1 | `12-1-build-the-reconstructable-investigation-projection` | backlog | — |
| 12.2 | `12-2-query-audit-by-every-authorized-investigation-axis` | backlog | — |
| 12.3 | `12-3-reconstruct-governed-decisions-and-outcomes` | backlog | — |
| 12.4 | `12-4-verify-hash-links-and-signed-tenant-checkpoints` | backlog | — |
| 12.5 | `12-5-orchestrate-recipient-bound-data-export` | backlog | — |
| 12.6 | `12-6-orchestrate-hold-aware-data-erasure` | backlog | — |
| 12.7 | `12-7-place-and-release-exact-scope-legal-holds` | backlog | — |
| 12.8 | `12-8-execute-retention-disposition-through-data-owners` | backlog | — |
| 12.9 | `12-9-produce-a-redacted-support-bundle` | backlog | — |
| 12.10 | `12-10-rebuild-the-audit-investigation-projection-safely` | backlog | — |
| 12.11 | `12-11-create-a-credential-free-replay-only-composition-root` | backlog | — |
| 12.12 | `12-12-replace-every-replay-effect-and-deny-undeclared-egress` | backlog | — |
| 12.13 | `12-13-prove-production-resource-invariance-around-replay` | backlog | — |
| 12.14 | `12-14-deliver-live-compliance-investigation-and-data-rights-operat` | backlog | — |
| 12.15 | `12-15-qualify-exact-candidate-recovery-without-evidence-substituti` | backlog | — |
| 13.1 | `13-1-adopt-the-frontcomposer-shell-and-enforce-ui-composition` | backlog | — |
| 13.2 | `13-2-deliver-governed-project-chat-with-safe-streaming-and-interr` | in-progress | `story-deliver-governed-project-chat-with-safe-streaming-and-interruption-plan.md` |
| 13.3 | `13-3-conform-the-live-association-review-surface` | backlog | — |
| 13.4 | `13-4-conform-ai-action-and-outbound-approval-surfaces` | backlog | — |
| 13.5 | `13-5-conform-correction-tenant-administration-and-review-operatio` | backlog | — |
| 13.6 | `13-6-conform-attribution-and-operational-dashboard-routes` | backlog | — |
| 13.7 | `13-7-conform-compliance-investigation-and-data-rights-routes` | backlog | — |
| 13.8 | `13-8-confirm-live-cross-surface-ui-conformance` | backlog | — |

### Build record and baseline map

Old records remain at their original paths under `implementation-artifacts/`. Targets below are relative to the initiative. Baseline existence is a Git object check only, not a new qualification claim.

| Entry | Original record | v7 plan | Recorded equivalent | Git object |
| --- | --- | --- | --- | --- |
| 1.1 | `spec-1-1-scaffold-the-runnable-canonical-module-foundation.md` | `tickets/epic-first-safe-governed-action-command-spine/tickets/story-scaffold-the-runnable-canonical-module-foundation-plan.md` | `1047ef38d3845406227891639aaeb853e5d4f116` | recorded and resolves |
| 1.2 | `spec-1-2-publish-the-openapi-contract-spine-and-typed-client.md` | `tickets/epic-first-safe-governed-action-command-spine/tickets/story-publish-the-openapi-contract-spine-and-typed-client-plan.md` | `097a45e53f7bb5320d50ac96c5aeddd871605ae8` | recorded and resolves |
| 1.3 | `spec-1-3-bind-every-request-to-trusted-tenant-and-actor-context-2.md` | `tickets/epic-first-safe-governed-action-command-spine/tickets/story-bind-every-request-to-trusted-tenant-and-actor-context-plan.md` | `d29f7f28c128f86f7034caf4ca93453adc349673` | recorded and resolves |
| 1.4 | `spec-1-4-return-versioned-safe-outcomes.md` | `tickets/epic-first-safe-governed-action-command-spine/tickets/story-return-versioned-safe-outcomes-plan.md` | `8437900622d5bf7a9d34ca5cc543cd802f653cb1` | recorded and resolves |
| 1.5 | `spec-1-5-establish-stable-operation-identity-and-concurrency-contracts.md` | `tickets/epic-first-safe-governed-action-command-spine/tickets/story-establish-stable-operation-identity-and-concurrency-contracts-plan.md` | `5bb56567499c6df1c621184d3c3d35aa45521166` | recorded and resolves |
| 1.6 | `spec-1-6-persist-the-first-isolated-policy-snapshot.md` | `tickets/epic-first-safe-governed-action-command-spine/tickets/story-persist-the-first-isolated-policy-snapshot-plan.md` | `38ca946f1dca9978f0eed5c5948d69421d6dac17` | recorded and resolves |
| 1.7 | `spec-1-7-admit-commands-through-the-single-commandgateway.md` | `tickets/epic-first-safe-governed-action-command-spine/tickets/story-admit-commands-through-the-single-commandgateway-plan.md` | `cd8314401488c7ba3453cec25bdf305e34e0d146` | recorded and resolves |
| 1.8 | `spec-1-8-commit-a-governed-mutation-and-canonical-audit-atomically.md` | `tickets/epic-first-safe-governed-action-command-spine/tickets/story-commit-a-governed-mutation-and-canonical-audit-atomically-plan.md` | `df4601ef6206350bdd9fbd6c8b035d1e40b580a0` | recorded and resolves |
| 1.9 | `spec-1-9-handle-duplicate-conflicting-and-sensitive-non-mutating-attempts.md` | `tickets/epic-first-safe-governed-action-command-spine/tickets/story-handle-duplicate-conflicting-and-sensitive-non-mutating-attempts-plan.md` | `efa20a53d5722dcb4fb964c50aa2e8701d040493` | recorded and resolves |
| 8.1 | `spec-8-1-build-persistent-tenant-safe-review-queues.md` | `tickets/epic-review-operations-notifications-escalation/tickets/story-build-persistent-tenant-safe-review-queues-plan.md` | `034dd5f8a687087ebcc62aa57d0598f566b321fb` | recorded and resolves |
| 13.2 | `spec-13-2-work-converse-and-interrupt-ai-safely-in-project-context.md` | `tickets/epic-governed-interactive-workspace-ui-conformance/tickets/story-deliver-governed-project-chat-with-safe-streaming-and-interruption-plan.md` | `397507bebd85a672988e960e167c8cab6d102630` | recorded and resolves |

## File inventory and dispositions

Each path below is relative to `_bmad-output/`. The snapshot copies in `archive-v6/` are `epics.md` and `sprint-status.yaml`; the technical-enabler ledger is authoritative only at its original path. Full original bytes of every file are in the verified backup. New v7 envelope, router and order files are listed in the tree and procedure above.

| Original | Action | Destination |
| --- | --- | --- |
| `implementation-artifacts/1-1-scaffold-the-buildable-hexalith-chatbot-module.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-10-architecture-dependency-fitness-tests.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-11-differential-conformance-harness.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-12-cross-tenant-isolation-harness.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-13-tenant-scoped-fixture-and-evaluation-scaffold.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-14-visual-inheritance-and-semantic-token-foundation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-15-shared-governed-component-primitives.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-16-interaction-guardrails-and-streaming-stop-cancel-behavior.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-17-responsive-and-touch-foundation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-18-accessibility-and-focus-management-floor.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-19-live-region-and-reduced-motion-behavior.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-1e-centralize-nuget-package-reference-version-authority.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-1e-standalone-validation-evidence-2026-08-23.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-2-establish-the-openapi-contract-spine-typed-client-and-ichatbotcommand.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-20-english-french-localization-infrastructure.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-21-redaction-safe-off-surface-affordances-and-recovery-patterns.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-3-commandgateway-admission-spine-with-tenant-binding-and-authorization.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-4-fail-closed-audit-commit-seam-with-pre-and-post-commit-audit-emission.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-5-two-altitude-idempotency.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-6-canonical-lifecycle-state-model-and-transition-enforcement.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-7-versioned-user-safe-message-catalog-and-redaction-stage.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-8-correlation-propagation-and-long-running-operation-status.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/1-9-first-governed-command-end-to-end-with-surface-origin-attribution.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/10-1-frontcomposer-shell-integration.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/10-2-migrate-m0-governed-surfaces-onto-shell.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/10-3-migrate-operational-surfaces-onto-shell.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/10-4-project-workspace-landing-route.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/10-5-governed-chat-composer.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/10-6a-streaming-transport-adr.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/10-6b-streaming-ai-response-and-stop-cancel.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/10-7-cross-surface-a11y-visual-parity-reverification.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/11-1-host-reuse-adr-domainservice-sdk-adoption-decision-record.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/11-2-platform-pre-commit-admission-hook-in-the-domainservice-sdk.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/11-3-migrate-chatbot-query-endpoints-to-idomainqueryhandler-and-iquerycursorcodec.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/11-4-migrate-projections-telemetry-and-health-to-sdk-contracts.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/11-5-reduce-the-server-host-to-the-sdk-shape-with-the-commandgateway-admission-hook.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/11-6-retire-apphost-aspire-servicedefaults-and-compose-via-addeventstoredomainmodule.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/11-7-apphost-security-service-initialization-via-eventstore-aspire.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-1-fluent-only-governance-guard.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-14-wire-the-m2-audit-and-recovery-runtime-scheduler.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-15-stand-up-live-recovery-continuity-fault-injection-drivers-and-recalibrate-a10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-2-migrate-governed-chat-composer-to-fluent.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-3-migrate-conversation-stream-and-items-to-fluent.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-4-migrate-association-review-surface-to-fluent.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-5-migrate-approval-and-governed-action-surfaces-to-fluent.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-6-migrate-policy-notification-escalation-editors-to-fluent.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-7-migrate-operational-and-audit-pages-to-fluent.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-8-retire-chatbot-tokens-css-custom-design-system.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/12-9-cross-surface-a11y-visual-reverification.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-1-frontcomposer-layout-composition-guard.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-2-adopt-fcpagelayout-fcpageheader-across-pages.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-3-replace-content-boxes-with-fluent-composition.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-3-resolve-ambiguous-association-review-findings.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-4-migrate-definition-lists-to-fluent-data.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-5-operational-dashboards-fluent-data-viz.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-6-compliance-audit-form-fluent-grid.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-7-group-sections-in-fluent-accordion.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-8-retire-chatbot-layout-css.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/13-9-real-render-cross-surface-reverification.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/2-1-microsoft-365-mailbox-intake-and-source-identity-capture.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/2-2-participant-resolution-and-unresolved-unauthorized-handling.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/2-3-deterministic-association-scorer-and-candidate-generation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/2-4-ambiguous-association-detection-and-fail-closed-routing.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/2-5-ambiguous-association-review-surface-s2.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/2-6-association-decision-recording-evidence-preservation-and-notes.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/2-7-association-correction-and-supersession.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/2-8-correction-propagation-contract.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/2-9-duplicate-detection-retry-and-failure-states.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-1-render-email-derived-project-conversation-s1.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-10-conversation-item-status-and-next-action.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-11-informational-actionable-classification-ai-summary-distinction-and-review-history.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-12-attachment-capture-and-governed-folder-storage.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-13-attachment-status-states-and-authorization.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-14-scoped-ai-context-packaging-from-authorized-files.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-2-associated-email-rendering-in-the-conversation-stream.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-3-participant-rendering-in-the-conversation-stream.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-4-attachment-rendering-in-the-conversation-stream.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-5-association-and-correction-decision-rendering.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-6-approval-event-rendering.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-7-failure-retry-and-blocked-state-rendering.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-8-ai-outcome-rendering.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/3-9-why-this-project-evidence-and-provenance-panel.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/4-1-task-intent-detection-and-data-contract.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/4-2-task-intent-review-conversion-and-disposition.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/4-3-ai-action-risk-classification.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/4-4-low-risk-ai-assistance-execution.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/4-5-approval-gate-and-ai-action-approval-surface-s3.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/4-6-ai-action-preview-and-inspection.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/4-7-allowlisted-command-execution.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/4-8-refusal-and-safe-block-behavior.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/4-9-correction-invalidates-ai-action-proposals.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/5-1-service-client-identities-and-scoped-grants.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/5-2-cli-adapter-and-workflow-parity.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/5-3-mcp-adapter-and-governed-tool-surface.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/5-4-cross-surface-equivalence-verification.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/6-1-sender-authority-classes-and-m365-mapping.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/6-2-outbound-draft-creation-within-authority.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/6-3-outbound-approval-gate-and-approval-record.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/6-4-inbound-authenticity-passthrough-and-header-inspection.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/6-5-on-behalf-of-disambiguation-and-external-sender-posture.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-1-tenant-admin-permission-model-and-bounded-scopes.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-10-reviewer-backlog-alerting.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-11-rubber-stamp-rate-observable.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-12-disable-mailbox-source.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-13-quarantine-mailbox-source.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-14-rate-limit-mailbox-source.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-15-disable-service-client.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-16-quarantine-service-client.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-17-rate-limit-service-client.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-18-disable-ai-actor.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-19-quarantine-ai-actor.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-2-policy-admin-scope-tenant-policy-schema-editor-and-ai-action-policy.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-20-rate-limit-ai-actor.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-21-disable-command-capability.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-22-quarantine-command-capability.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-23-rate-limit-command-capability.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-24-disable-outbound-channel.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-25-quarantine-outbound-channel.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-26-rate-limit-outbound-channel.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-27-command-allowlist-v1-and-full-lifecycle-completion.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-3-mailbox-admin-scope-and-mailbox-configuration.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-4-compliance-admin-scope.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-5-operational-queue-management.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-6-notification-routing-and-delivery.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-7-escalation-policy-for-unresolved-states.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-8-approval-queue-prioritization-and-grouping.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/7-9-notification-throttling-and-digest-rollup.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/8-1-operational-dashboards-s8-s10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/8-2-operational-telemetry-emission.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/8-3-slo-publication-and-error-budgets.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/8-4-tenant-safe-alert-wiring.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/8-5-degraded-state-operability-and-runbook-diagnostics.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/8-6-hosted-dapr-workflow-production-binding-and-saga-readiness-validation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/8-7a-durable-control-state-rate-limit-projection-and-enforcement-seam-activation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/8-7b-periodic-enforcement-trigger-and-deferred-evaluator-consolidation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-1-tamper-evident-worm-audit-chain.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-10-consent-and-lawful-basis-metadata.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-11-continuity-drill-and-rpo-rto-validation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-12-projection-rebuild-validation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-13-scoped-outage-degradation-validation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-2-audit-completeness-as-a-production-observable.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-3-audit-query-and-compliance-investigation-surface-s9.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-4-replay-and-simulation-isolation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-5-derived-store-cross-tenant-isolation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-6-correction-driven-vector-reindexing.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-7-data-class-inventory-and-retention-policy.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-8-tenant-export-workflow.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/9-9-deletion-and-erasure-workflow.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/bmad-build-auto-result-recovery-cleanup-state-isolation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/deferred-work-archive.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/deferred-work.md` | Retain; link from initiative | — |
| `implementation-artifacts/epic-1-context.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-1-documentation-update-audit-2026-05-31.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-1-documentation-update-audit-2026-06-09.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-1-retro-2026-05-31.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-1-retro-2026-06-09.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-10-retro-2026-07-17.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-11-retro-2026-06-19.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-12-context.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-12-documentation-update-audit-2026-06-21.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-12-retro-2026-06-21.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-13-context.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-13-retro-2026-06-23.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-2-documentation-update-audit-2026-06-01.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-2-documentation-update-audit-2026-06-10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-2-retro-2026-06-01.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-2-retro-2026-06-10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-3-documentation-update-audit-2026-06-01.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-3-retro-2026-06-01.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-4-documentation-update-audit-2026-06-01.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-4-documentation-update-audit-2026-06-10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-4-retro-2026-06-01.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-4-retro-2026-06-10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-5-documentation-update-audit-2026-06-02.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-5-documentation-update-audit-2026-06-10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-5-retro-2026-06-02.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-5-retro-2026-06-10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-6-documentation-update-audit-2026-06-11.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-6-retro-2026-06-04.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-6-retro-2026-06-11.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-7-documentation-update-audit-2026-06-03.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-7-documentation-update-audit-2026-06-11.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-7-retro-2026-06-03.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-7-retro-2026-06-11.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-8-context.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-8-documentation-update-audit-2026-06-03.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-8-documentation-update-audit-2026-06-11.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-8-retro-2026-06-03.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-8-retro-2026-06-11.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-9-documentation-update-audit-2026-06-03.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/epic-9-retro-2026-06-03.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/1-1-scaffold-the-runnable-canonical-module-foundation.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/1-2-publish-the-openapi-contract-spine-and-typed-client.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/1-3-bind-every-request-to-trusted-tenant-and-actor-context.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/1-4-return-versioned-safe-outcomes.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/1-7-admit-commands-through-the-single-commandgateway.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/five-deferred-evidence-gate-fixes.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/five-deferred-recovery-boundaries.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/five-deferred-recovery-followups.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/reports/1-1-scaffold-the-runnable-canonical-module-foundation-approved-preflight.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/reports/1-1-scaffold-the-runnable-canonical-module-foundation-current-status-preflight.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/reports/1-1-scaffold-the-runnable-canonical-module-foundation-dispatch-current-status-preflight.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/reports/1-1-scaffold-the-runnable-canonical-module-foundation-dispatch-preflight.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/reports/1-1-scaffold-the-runnable-canonical-module-foundation.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/reports/1-3-bind-every-request-to-trusted-tenant-and-actor-context.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/reports/1-4-return-versioned-safe-outcomes.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/reports/1-7-admit-commands-through-the-single-commandgateway.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/reports/te-2-mechanical-story-evidence-integrity-gate.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/.gitattributes` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/README.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/native-refusal-preflight/README.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/native-refusal-preflight/contract-proposal.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/native-refusal-preflight/source-binding.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/owner-service-provider-2026-10-25.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/owner-service-provider-2026-10-25.provenance.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/owner-service-provider-final-2026-10-25.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/owner-service-provider-final-2026-10-25.provenance.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/owner-service-provider.cs.txt` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/owner-service-provider.csproj.txt` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/owner-service-verification-final-2026-10-25.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/policy-snapshot-a6/README.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/policy-snapshot-a6/logical-isolation-acceptance.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/story-1-6/policy-snapshot-a6/source-binding.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/evidence/te-2-mechanical-story-evidence-integrity-gate.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/review-findings-story-13-4-canonical-2026-08-25.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/review-findings-story-13.2-2026-08-25.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/review-prompt-recovery-cleanup-blind-hunter-iteration-5.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/review-prompt-recovery-cleanup-edge-case-iteration-5.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/review-prompt-recovery-cleanup-verification-gap-iteration-5.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/review-sync-repository-agent-instructions-blind-hunter.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/review-sync-repository-agent-instructions-edge-case-hunter.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-1-1-scaffold-the-runnable-canonical-module-foundation.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-1-1c-aspire-dapr-topology-review-remediation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-1-1e-initialize-hexalith-works-submodule.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-1-2-publish-the-openapi-contract-spine-and-typed-client.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-1-3-bind-every-request-to-trusted-tenant-and-actor-context-2.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-1-3-bind-every-request-to-trusted-tenant-and-actor-context.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-1-4-return-versioned-safe-outcomes.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-1-5-establish-stable-operation-identity-and-concurrency-contracts.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-1-6-fix-aspire-startup.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-1-6-persist-the-first-isolated-policy-snapshot.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-1-6-platform-owner-service-access.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-1-7-admit-commands-through-the-single-commandgateway.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-1-8-commit-a-governed-mutation-and-canonical-audit-atomically.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-1-9-handle-duplicate-conflicting-and-sensitive-non-mutating-attempts.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-12-14-unblock-forced-colors-regression.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-12-16-bind-the-live-hexalith-memories-derived-store-backing.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-13-2-work-converse-and-interrupt-ai-safely-in-project-context.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-8-1-build-persistent-tenant-safe-review-queues.md` | Retain; derive v7 plan | — |
| `implementation-artifacts/spec-a13-atomic-participation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-a6-observe-policy-write-refusals.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-align-compiled-owner-sdk.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-browser-oidc-profile-scope.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-builds-catalog-consumer-authority-completeness.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-catalog-sync-compatibility.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-ci-owner-authority-fixtures.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-deferred-work-priority-batch-2.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-deferred-work-priority-batch.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-dw-132-retain-recovery-evidence-on-cancellation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-dw-52-loss-path-rpo-evidence.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-association-review.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-ci-evidence-guards.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-contract-guards.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-evidence-completeness.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-evidence-gate-fixes.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-maintenance-evidence.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-read-model-coverage.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-recovery-boundaries.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-recovery-contracts.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-recovery-diagnostics.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-recovery-followups.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-runtime-guards.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-ui-fallbacks.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-ui-presentation-lifecycle.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-five-deferred-validation-limits.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-fix-folders-attachment-owner-evidence.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-fix-generated-idempotency-helper-non-nullable-enum.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-independent-worm-rebuild.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-native-folders-inline-attachments.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-recovery-cleanup-state-isolation.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-release-package-inventory.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-release-workflow-safety.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-retention-failure-marker.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-run-all-tests-and-fix-issues.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-shared-recovery-read-model-keys.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-six-deferred-workflow-and-recovery-fixes.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-sync-repository-agent-instructions.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-synchronized-package-release-ci.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-te-2-mechanical-story-evidence-integrity-gate.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/spec-update-dotnet-sdk-to-10-0-302.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/sprint-status.yaml` | Copy; keep live gate source | `initiative-chatbot/archive-v6/sprint-status.yaml` |
| `implementation-artifacts/tests/screenshots/operational-dashboards-13-5-live-shell.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/association-review.en.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/association-review.en.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/association-review.en.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/association-review.en.light.mobile.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/association-review.fr.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/association-review.fr.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/association-review.fr.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/compliance-audit-investigation.en.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/compliance-audit-investigation.en.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/compliance-audit-investigation.en.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/compliance-audit-investigation.en.light.mobile.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/compliance-audit-investigation.fr.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/compliance-audit-investigation.fr.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/compliance-audit-investigation.fr.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/governed-operations.en.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/governed-operations.en.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/governed-operations.en.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/governed-operations.en.light.mobile.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/governed-operations.fr.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/governed-operations.fr.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/governed-operations.fr.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/operational-dashboards.en.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/operational-dashboards.en.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/operational-dashboards.en.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/operational-dashboards.en.light.mobile.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/operational-dashboards.fr.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/operational-dashboards.fr.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/operational-dashboards.fr.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-conversation.en.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-conversation.en.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-conversation.en.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-conversation.en.light.mobile.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-conversation.fr.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-conversation.fr.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-conversation.fr.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-workspace.en.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-workspace.en.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-workspace.en.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-workspace.en.light.mobile.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-workspace.fr.dark.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-workspace.fr.forced-colors.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/screenshots/story-13.9/project-workspace.fr.light.desktop.png` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-7-11.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-1.10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-1.11.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-1.12.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-1.13.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-1.14.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-1.16.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-1.17.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-1.8.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-1.9.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-10.6a.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-10.7.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-12.1.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-12.2.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-12.3.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-12.4.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-12.5.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-12.6.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-12.7.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-12.8.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-12.9.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-13.1.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-13.2.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-13.3.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-13.4.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-13.5.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-13.6.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-13.7.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-13.8.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-13.9.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-3.1.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.12.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.13.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.14.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.15.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.17.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.20.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.21.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.22.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.24.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.25.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.26.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.27.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.6.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.7.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.8.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-7.9.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-8.1.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-8.3.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-8.4.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-8.5.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-8.7b.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-9.10.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-9.11.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-9.12.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-9.13.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-9.2.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-9.5.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary-story-9.9.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/tests/test-summary.md` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/validation/five-deferred-association-review.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/validation/five-deferred-contract-guards.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/validation/five-deferred-evidence-completeness.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/validation/five-deferred-maintenance-evidence.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/validation/five-deferred-read-model-coverage.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/validation/five-deferred-runtime-guards.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/validation/five-deferred-ui-fallbacks.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/validation/five-deferred-ui-presentation-lifecycle.json` | Retain; v6 evidence or standalone history | — |
| `implementation-artifacts/validation/five-deferred-validation-limits.json` | Retain; v6 evidence or standalone history | — |
| `planning-artifacts/.decision-log.md` | Retain; link from initiative | — |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/.memlog.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/.memlog.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/ARCHITECTURE-SPINE.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/reconcile-a13.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/reconcile-a13.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/reconcile-addendum.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/reconcile-addendum.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/reconcile-architecture-surfaces-2026-09-15.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/reconcile-architecture-surfaces-2026-09-15.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/reconcile-prd-addendum-2026-09-15.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/reconcile-prd-addendum-2026-09-15.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/reconcile-prd.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/reconcile-prd.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/reconcile-qualification-evidence.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/reconcile-qualification-evidence.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/reconcile-source-manifest.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/reconcile-source-manifest.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/reconcile-sprint-change-2026-09-15.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/reconcile-sprint-change-2026-09-15.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/review-2026-09-15-adversarial-divergence.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/review-2026-09-15-adversarial-divergence.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/review-2026-09-15-rubric.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/review-2026-09-15-rubric.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/review-2026-09-15-version-reality.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/review-2026-09-15-version-reality.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/review-adversarial-divergence.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/review-adversarial-divergence.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/review-companion-structure-prose.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/review-companion-structure-prose.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/review-rubric-security-data.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/review-rubric-security-data.md` |
| `planning-artifacts/architecture/architecture-chatbot-2026-09-14/reviews/review-version-reality.md` | Move | `initiative-chatbot/architecture-chatbot-2026-09-14/reviews/review-version-reality.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/.memlog.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/.memlog.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/ARCHITECTURE-SPINE.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/architecture-chatbot-epic-12-recovery-provenance-2026-08-24.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-adversarial.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-adversarial.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-finalize-2026-09-14-adversarial.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-finalize-2026-09-14-adversarial.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-finalize-2026-09-14-reality.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-finalize-2026-09-14-reality.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-finalize-2026-09-14-rubric.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-finalize-2026-09-14-rubric.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-reality.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-reality.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-rubric.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-rubric.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-validation-2026-09-13-adversarial.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-validation-2026-09-13-adversarial.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-validation-2026-09-13-reality.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-validation-2026-09-13-reality.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-validation-2026-09-13-rubric.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/reviews/review-validation-2026-09-13-rubric.md` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/validation-report-2026-09-13.html` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/validation-report-2026-09-13.html` |
| `planning-artifacts/architecture/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/validation-report-2026-09-13.md` | Move | `initiative-chatbot/architecture-chatbot-epic-12-recovery-provenance-2026-08-24/validation-report-2026-09-13.md` |
| `planning-artifacts/architecture.md` | Copy; keep original | `initiative-chatbot/architecture-chatbot-detailed/architecture-chatbot-detailed.md` |
| `planning-artifacts/epics.md` | Copy; keep original | `initiative-chatbot/archive-v6/epics.md` |
| `planning-artifacts/historical-story-evidence-crosswalk-2026-09-17.md` | Move | `initiative-chatbot/historical-story-evidence-crosswalk-2026-09-17.md` |
| `planning-artifacts/implementation-readiness-report-2026-05-29.md` | Move | `initiative-chatbot/implementation-readiness-report-2026-05-29.md` |
| `planning-artifacts/implementation-readiness-report-2026-05-30-pass-2.md` | Move | `initiative-chatbot/implementation-readiness-report-2026-05-30-pass-2.md` |
| `planning-artifacts/implementation-readiness-report-2026-05-30.md` | Move | `initiative-chatbot/implementation-readiness-report-2026-05-30.md` |
| `planning-artifacts/implementation-readiness-report-2026-06-04.md` | Move | `initiative-chatbot/implementation-readiness-report-2026-06-04.md` |
| `planning-artifacts/implementation-readiness-report-2026-06-09-pass-2.md` | Move | `initiative-chatbot/implementation-readiness-report-2026-06-09-pass-2.md` |
| `planning-artifacts/implementation-readiness-report-2026-06-09.md` | Move | `initiative-chatbot/implementation-readiness-report-2026-06-09.md` |
| `planning-artifacts/implementation-readiness-report-2026-07-17.md` | Move | `initiative-chatbot/implementation-readiness-report-2026-07-17.md` |
| `planning-artifacts/index.md` | Move | `initiative-chatbot/index.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/.decision-log.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/.decision-log.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/.memlog.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/.memlog.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/addendum.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/memlog-audit-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/memlog-audit-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/memlog-audit-recommended-update-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/memlog-audit-recommended-update-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/orient-extract.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/orient-extract.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/orient-validation-current.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/orient-validation-current.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/prd-validation-report.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-validation-report.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/prd.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/prd-Hexalith.ChatBot-2026-05-28.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/qualification-evidence.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-current-prd-decisions.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-current-prd-decisions.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-current-sibling-contracts-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-current-sibling-contracts-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-full-sibling-a13-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-full-sibling-a13-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-latest-prd-reviews.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-latest-prd-reviews.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-product-brief-architecture-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-product-brief-architecture-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-product-brief.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-product-brief.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-recommended-edit-map-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-recommended-edit-map-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-recommended-final-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-recommended-final-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-recommended-inputs-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-recommended-inputs-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-recommended-update-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-recommended-update-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/reconcile-sibling-contexts-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/reconcile-sibling-contexts-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-current.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-current.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14-v2.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14-v2.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14-v3.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14-v3.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14-v4.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14-v4.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14-v5.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14-v5.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-final-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-general.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-general.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-v2.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-adversarial-v2.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14-v2.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14-v2.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14-v3.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14-v3.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14-v4.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14-v4.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14-v5.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14-v5.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-recommended-update-2026-09-14-v2.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-recommended-update-2026-09-14-v2.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-recommended-update-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-contract-verification-recommended-update-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-editorial-final-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-editorial-final-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v2.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v2.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v3.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v3.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v4.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v4.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v5.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v5.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v6.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14-v6.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-final-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-recommended-update-2026-09-14-v2.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-recommended-update-2026-09-14-v2.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-recommended-update-2026-09-14-v3.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-recommended-update-2026-09-14-v3.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-recommended-update-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-recommended-update-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric-v2.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric-v2.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-rubric.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-rubric.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-source-integrity-current.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-source-integrity-current.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-source-integrity-recommended-update-2026-09-14-v2.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-source-integrity-recommended-update-2026-09-14-v2.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/review-source-integrity-recommended-update-2026-09-14.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/review-source-integrity-recommended-update-2026-09-14.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/source-manifest.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/source-manifest.md` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/validation-report.html` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/validation-report.html` |
| `planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/validation-report.md` | Copy; keep original | `initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/validation-report.md` |
| `planning-artifacts/product-brief-Hexalith.ChatBot.md` | Move | `initiative-chatbot/product-brief-Hexalith.ChatBot/product-brief-Hexalith.ChatBot.md` |
| `planning-artifacts/sprint-change-proposal-2026-05-30-pass-2.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-05-30-pass-2.md` |
| `planning-artifacts/sprint-change-proposal-2026-05-30.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-05-30.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-04.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-04.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-05.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-05.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-09-host-reuse.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-09-host-reuse.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-09-packages.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-09-packages.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-09-readiness-alignment.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-09-readiness-alignment.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-09-readiness-blockers.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-09-readiness-blockers.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-09.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-09.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-19.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-19.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-20-ai-response-progress-transport.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-20-ai-response-progress-transport.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-22.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-22.md` |
| `planning-artifacts/sprint-change-proposal-2026-06-26.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-06-26.md` |
| `planning-artifacts/sprint-change-proposal-2026-07-06.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-07-06.md` |
| `planning-artifacts/sprint-change-proposal-2026-07-17.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-07-17.md` |
| `planning-artifacts/sprint-change-proposal-2026-07-18-ci-cd-alignment.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-07-18-ci-cd-alignment.md` |
| `planning-artifacts/sprint-change-proposal-2026-07-18.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-07-18.md` |
| `planning-artifacts/sprint-change-proposal-2026-07-20-epic12-recovery-deferrals.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-07-20-epic12-recovery-deferrals.md` |
| `planning-artifacts/sprint-change-proposal-2026-07-20.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-07-20.md` |
| `planning-artifacts/sprint-change-proposal-2026-08-03.md` | Copy; keep original | `initiative-chatbot/sprint-change-proposal-2026-08-03.md` |
| `planning-artifacts/sprint-change-proposal-2026-09-15.md` | Move | `initiative-chatbot/sprint-change-proposal-2026-09-15.md` |
| `planning-artifacts/sprint-change-proposal-2026-11-21.md` | Copy; keep original | `initiative-chatbot/sprint-change-proposal-2026-11-21.md` |
| `planning-artifacts/technical-enablers.md` | Retain; link from initiative | — |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/.decision-log.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/.decision-log.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/.memlog.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/.memlog.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/DESIGN.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/DESIGN.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/EXPERIENCE.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/EXPERIENCE.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/epic10-chat-surface-elaboration.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/epic10-chat-surface-elaboration.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/implementation-conformance-addendum-2026-07-17.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/implementation-conformance-addendum-2026-07-17.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/index.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/index.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/m1-m2-surface-elaboration.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/m1-m2-surface-elaboration.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/reconcile-architecture-2026-09-14.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/reconcile-architecture-2026-09-14.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/reconcile-architecture-and-change-2026-09-16.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/reconcile-architecture-and-change-2026-09-16.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/reconcile-existing-ux-inputs-2026-09-14.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/reconcile-existing-ux-inputs-2026-09-14.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/reconcile-existing-ux-inputs-2026-09-16.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/reconcile-existing-ux-inputs-2026-09-16.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/reconcile-product-contracts-2026-09-14.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/reconcile-product-contracts-2026-09-14.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/reconcile-product-contracts-2026-09-16.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/reconcile-product-contracts-2026-09-16.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/review-accessibility.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/review-accessibility.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/review-fluent-conformance.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/review-fluent-conformance.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/review-governance-safety.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/review-governance-safety.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/review-rubric.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/review-rubric.md` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/validation-report.html` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/validation-report.html` |
| `planning-artifacts/ux-designs/ux-Hexalith.ChatBot-2026-05-28/validation-report.md` | Move | `initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/validation-report.md` |
| `specs/spec-Hexalith.ChatBot/.memlog.md` | Move | `initiative-chatbot/spec-Hexalith.ChatBot/.memlog.md` |
| `specs/spec-Hexalith.ChatBot/SPEC.md` | Move | `initiative-chatbot/spec-Hexalith.ChatBot/spec-Hexalith.ChatBot.md` |
| `specs/spec-Hexalith.ChatBot/authority-and-contracts.md` | Move | `initiative-chatbot/spec-Hexalith.ChatBot/authority-and-contracts.md` |
| `specs/spec-Hexalith.ChatBot/planning-follow-up.md` | Move | `initiative-chatbot/spec-Hexalith.ChatBot/planning-follow-up.md` |
| `specs/spec-epic-12-recovery-provenance/.memlog.md` | Move | `initiative-chatbot/spec-epic-12-recovery-provenance/.memlog.md` |
| `specs/spec-epic-12-recovery-provenance/SPEC.md` | Move | `initiative-chatbot/spec-epic-12-recovery-provenance/spec-epic-12-recovery-provenance.md` |
| `specs/spec-epic-12-recovery-provenance/provenance-contract.md` | Move | `initiative-chatbot/spec-epic-12-recovery-provenance/provenance-contract.md` |
| `story-automator/.orchestrator-working/epic.json` | Retain; historical automation records | — |
| `story-automator/.orchestrator-working/preflight-config.json` | Retain; historical automation records | — |
| `story-automator/.orchestrator-working/range.json` | Retain; historical automation records | — |
| `story-automator/.orchestrator-working/state_path.txt` | Retain; historical automation records | — |
| `story-automator/.orchestrator-working/stories-complexity-all-20260609T211337Z.json` | Retain; historical automation records | — |
| `story-automator/.orchestrator-working/stories.json` | Retain; historical automation records | — |
| `story-automator/agents/agents-orchestration-1-20260609-212026.md` | Retain; historical automation records | — |
| `story-automator/agents/agents-orchestration-10-20260619-173555.md` | Retain; historical automation records | — |
| `story-automator/agents/agents-orchestration-13-20260622-114558.md` | Retain; historical automation records | — |
| `story-automator/agents/agents-orchestration-4-20260601-145742.md` | Retain; historical automation records | — |
| `story-automator/complexity-orchestration-1-20260609-212026.json` | Retain; historical automation records | — |
| `story-automator/complexity-orchestration-10-20260619-173555.json` | Retain; historical automation records | — |
| `story-automator/complexity-orchestration-13-20260622-114558.json` | Retain; historical automation records | — |
| `story-automator/complexity-orchestration-4-20260601-145742.json` | Retain; historical automation records | — |
| `story-automator/init-log-20260601T144126Z.md` | Retain; historical automation records | — |
| `story-automator/init-log-20260609T183154Z.md` | Retain; historical automation records | — |
| `story-automator/init-log-20260609T210938Z.md` | Retain; historical automation records | — |
| `story-automator/init-log-20260619-172527.md` | Retain; historical automation records | — |
| `story-automator/init-log-20260622-110012.md` | Retain; historical automation records | — |
| `story-automator/learnings.md` | Retain; historical automation records | — |
| `story-automator/orchestration-1-20260609-212026.md` | Retain; historical automation records | — |
| `story-automator/orchestration-10-20260619-173555.md` | Retain; historical automation records | — |
| `story-automator/orchestration-13-20260622-114558.md` | Retain; historical automation records | — |
| `story-automator/orchestration-4-20260601-145742.md` | Retain; historical automation records | — |
| `story-automator/policy-snapshots/20260601-145742-e4dcf2fa.json` | Retain; historical automation records | — |
| `story-automator/policy-snapshots/20260609-212026-1d877fff.json` | Retain; historical automation records | — |
| `story-automator/policy-snapshots/20260619-173556-1d877fff.json` | Retain; historical automation records | — |
| `story-automator/policy-snapshots/20260622-114558-1d877fff.json` | Retain; historical automation records | — |
| `story-automator/preflight-1-20260609T211555Z.md` | Retain; historical automation records | — |
| `story-automator/preflight-10-20260619-173204.md` | Retain; historical automation records | — |
| `story-automator/preflight-13-20260622-114322.md` | Retain; historical automation records | — |
| `story-automator/preflight-4-20260601T144607Z.md` | Retain; historical automation records | — |
| `story-automator/preflight-8-20260609T183616Z.md` | Retain; historical automation records | — |
| `story-automator/preflight-selection-10-6a-10-6b-epic-12.json` | Retain; historical automation records | — |
| `test-artifacts/12-14/m2-release-gate-tier3.trx` | Retain; TEA-owned | — |
| `test-artifacts/nfr-assessment.md` | Retain; TEA-owned | — |

## References outside the store

These remain outside the migration scope. The inventory includes direct old paths and segmented path references detected in tracked files. Compatibility keeps the live inputs at their old locations. Sample paths, issue-history mentions, and fixture-only locators are not migration inputs.

- `.agent/skills/bmad-loop-resolve/SKILL.md` — 36, 223
- `.agent/skills/bmad-spec/SKILL.md` — 158
- `.agent/skills/bmad-workflow-builder/assets/sample-customize-product-brief.toml` — 27
- `.agents/skills/bmad-loop-resolve/SKILL.md` — 36, 225
- `.agents/skills/bmad-spec/SKILL.md` — 158
- `.agents/skills/bmad-tea-test-design/steps-c/step-01-detect-mode.md` — 75
- `.agents/skills/bmad-workflow-builder/assets/sample-customize-product-brief.toml` — 27
- `.claude/skills/bmad-spec/SKILL.md` — 158
- `.claude/skills/bmad-workflow-builder/assets/sample-customize-product-brief.toml` — 27
- `AGENTS.md` — 70, 88
- `README.md` — 71, 211, 212
- `docs/adrs/ai-response-streaming-transport.md` — 147
- `docs/adrs/audit-investigation-surface.md` — 83
- `docs/adrs/consent-and-lawful-basis-metadata.md` — 130, 132, 136, 137
- `docs/adrs/correction-driven-vector-reindexing.md` — 114, 116
- `docs/adrs/data-class-inventory-and-retention-policy.md` — 118, 119, 124
- `docs/adrs/deletion-and-erasure-workflow.md` — 128, 129
- `docs/adrs/derived-store-cross-tenant-isolation.md` — 114, 115, 116
- `docs/adrs/domainservice-sdk-host-adoption.md` — 147
- `docs/adrs/isolated-policy-snapshots.md` — 60, 208, 227
- `docs/adrs/live-recovery-validation-drivers.md` — 319, 320, 321
- `docs/adrs/replay-simulation-isolation.md` — 112
- `docs/adrs/tenant-export-workflow.md` — 122
- `docs/story-evidence-integrity.md` — 5, 24, 50
- `evidence/epic8/8.8-P3-H/host-manifest.json` — 50, 51
- `story-evidence-policy.json` — 220
- `tests/Hexalith.ChatBot.Architecture.Tests/AiResponseStreamingTransportAdrTests.cs` — 77, 90
- `tests/Hexalith.ChatBot.Architecture.Tests/DomainServiceSdkHostAdoptionAdrTests.cs` — 73
- `tests/Hexalith.ChatBot.Architecture.Tests/Fitness/AdmissionProfileFitnessTests.cs` — 179
- `tests/Hexalith.ChatBot.Contracts.Tests/OperatingBaselineAddendumDriftTests.cs` — 16
- `tests/Hexalith.ChatBot.IntegrationTests/PolicyIsolation/PolicyRefusalPreflightTopology.cs` — 289, 657, 689
- `tests/Hexalith.ChatBot.StoryEvidenceGate.Tests/GateFixture.cs` — 32, 33, 34, 57, 135, 136, 144, 145, 146, 147, 155, 156, 157, 158, 162, 165, 166, 167, 168, 200, 217, 436, 437, 562, 563, 622, 623, 660, 661, 671, 686, 687, 688, 691, 722, 723, 724, 733, 739, 740, 751, 752, 753, 754, 842, 843, 844, 869, 870, 871, 886, 918, 919, 920, 950, 968, 969, 987, 996, 1031, 1032, 1056
- `tests/Hexalith.ChatBot.StoryEvidenceGate.Tests/StoryEvidenceGateTests.cs` — 652, 982, 2095, 2097, 2135, 2169, 2197, 2288, 2372, 2417, 2430, 2431, 2472, 2474, 2554, 2555, 2609, 2629, 2649, 2662, 2713, 2746, 2775, 2804, 2819, 4302, 4304, 4325, 4329, 4330
- `tests/Hexalith.ChatBot.UI.E2E.Tests/Epic10ReleaseReadinessE2ETests.cs` — 251
- `tools/Hexalith.ChatBot.StoryEvidenceGate/LifecycleTransitionValidator.cs` — 12, 13, 37
- `tools/Hexalith.ChatBot.StoryEvidenceGate/ScopeEvaluator.cs` — 85
- `tools/Hexalith.ChatBot.StoryEvidenceGate/StoryEvidenceValidator.cs` — 34, 162, 412, 701, 718, 740, 744, 782
- `tools/Hexalith.ChatBot.StoryEvidenceGate/TransitionDetector.cs` — 18, 19, 20, 230, 373, 406

## Verification record

Completed on 2026-12-04. BMad Method v7 uses [Hexalith.ChatBot](../initiative-chatbot/initiative-chatbot.md) as the active local initiative. The preserved v6 inputs remain authoritative for story-completion CI until the separate evidence-gate cutover. No story was promoted and no runtime capability or release gate was qualified by this migration.

| Method checklist | Result |
| --- | --- |
| 1. Account for all original files | Passed. All 587 source files accounted for in the inventory above. Moved 87, made 59 scoped copies, and retained every legacy evidence input at its original path and bytes. |
| 2. Document folders and target layout | Passed. Named PRD, architecture, UX and SPEC folders keep their companion sets and main documents or router. Initiative, empty backlog and empty global archive exist; the empty folders have `.gitkeep`. |
| 3. Dated and numbered document versions | Passed. Kept all versions, with the old release decision log linked from the initiative instead of duplicated. |
| 4. Status and source counts | Passed. `uv run _bmad/method/scripts/tickets.py --project-root "$PWD" status _bmad-output/initiative-chatbot` and the default active-initiative lookup agree on 13 epics and 147 stories. BMad reports 136 planned, 5 done, 5 review and 1 in progress; the separate backlog is empty. |
| 5. Unique entries and joined plans | Passed. All 147 canonical keys and their criteria appear once. `tickets.py find` resolves all 11 plans to the expected folder. There are no epic story leaf files. |
| 6. Status, type, history and baseline | Passed under the approved compatibility plan. The 11 build types and source-ledger statuses are retained in v7, all 11 recorded baseline commits resolve, and no completion was added. Story 8.1 remains in review while its old record stays unchanged. Superseded retrospectives remain indexed at their original paths; none is attached as a verdict on a current epic. |
| 7. Requirement traceability | Passed. `tickets.py trace` is clean: 117 source FRs have valid initiative-to-epic-to-story coverage, and the 11 plans cite their applicable v7 IDs. |
| 8. Pre-release SPEC folds | Not applicable. No 6.13 pre-release spec folders or epic-generating `stories.yaml` files existed. The two classic SPEC folders moved whole as companions and retain their original capabilities, memlogs and source roles. |
| 9. Live paths and reference preservation | Passed with pre-existing exceptions below. Checked 2591 existing source reference occurrences and 239 rendered live Markdown destinations on disk. Archive snapshot bytes were untouched. Outside-store references are listed above and were not edited. |
| 10. Active initiative and output config | Passed. The ignored local `_bmad/custom/config.user.toml` selects `initiative-chatbot`; the installer-managed output folder still resolves to this repository. |
| 11. Module overrides | Passed. The tracked team override points core-tools at the relocated UX `DESIGN.md`. The base installer configuration and unrelated overrides were not edited. |
| 12. Repository scope | Passed. Repo store stayed in ChatBot. Every moved tracked file reaches its pre-move commit via `git log --follow`. Migration commits contain no outside changes. |
| 13. Backup and ignore rules | Passed. The complete backup at `.v6-v7-migration-backup-20261204-2113/` matched the source trees before the move and remains ignored and uncommitted. |
| 14. Decisions and record | Passed. Approved scope, inventory, before/after story map, all baselines and disposition exceptions are recorded in this file. |

### Compatibility proof

- The existing Release StoryEvidenceGate CLI `detect` returned an empty transition list for each migration step and for the complete baseline-to-cutover range. The production `plan` command exited 0 on the same cutover range.
- Existing Release test binaries ran against the migrated repository. Passed StoryEvidenceGate (344), Architecture ADR and addendum-path tests (20), Architecture admission profile check (1), Contracts addendum checks (2). No test failed, skipped or was not run in those selected lanes.
- The migration-range whitespace check passed. The entire original implementation tree, technical-enabler ledger, policy, source, tests and CI files have no committed diff. Pre-existing unrelated working-tree edits were verified unchanged. Nothing was pushed.

### Pre-existing unresolved references

The following targets could not be resolved before the migration. They are historical references and were not rewritten to invented locations.

- `_bmad-output/planning-artifacts/architecture.md` → `references/Hexalith.Commons/_bmad-output/project-context.md`
- `_bmad-output/planning-artifacts/prds/prd-Hexalith.ChatBot-2026-05-28/prd-validation-report.md` → `D:/Hexalith.ChatBot/_bmad-output/planning-artifacts/product-brief-Hexalith.ChatBot.md`
- `_bmad-output/planning-artifacts/sprint-change-proposal-2026-07-06.md` → `./Hexalith.AI.Tools/hexalith-llm-instructions.md`
- `_bmad-output/planning-artifacts/sprint-change-proposal-2026-07-06.md` → `./references/Hexalith.AI.Tools/hexalith-llm-instructions.md`
- `_bmad-output/planning-artifacts/sprint-change-proposal-2026-11-21.md` → `../story-evidence-integrity.md`

### Cutover commits

- `a0b39f1a` docs: record approved bmad v7 migration plan
- `d8cb66f9` docs: relocate bmad planning and spec artifacts
- `64ff68ce` docs: activate the bmad v7 initiative and ticket tree

Sofia (`bmad-agent-po`) now owns initiative tickets, slicing and backlog planning. Use `bmad-build` for the next eligible entry or `bmad-code-review` for a historical plan; use `bmad-retrospective` for completed v7 epic work. The original implementation records and archived snapshots remain available for provenance. The ignored backup is the maintainer’s to remove once satisfied.
