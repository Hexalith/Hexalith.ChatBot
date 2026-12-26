---
title: 'Provision a Governed Mailbox Source and Ingestion Client'
type: feature
ticket: 1
created: '2026-12-08'
status: done
baseline_revision: '3e84c599b3cb9d7ceb86bc523f02f5b736698e5f'
route: full
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 1
context:
  - '_bmad-output/initiative-chatbot/tickets/epic-email-intake-association-production-correction/epic-email-intake-association-production-correction.md'
  - '_bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md'
  - '_bmad-output/initiative-chatbot/prd-Hexalith.ChatBot-2026-05-28/addendum.md'
  - 'docs/adrs/isolated-policy-snapshots.md'
  - 'docs/story-evidence-integrity.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R18, R19, FR18, FR19, FR55, FR61, FR68, ARCH-11, ARCH-12, ARCH-13, ARCH-20, ARCH-21, ARCH-22, ARCH-23, ARCH-39, NFR1, NFR4, NFR5, NFR6, NFR7, NFR15a, NFR31, NFR35, NFR50

**Problem:** M0 mailbox provisioning lacks two-owner separation of duty on bootstrap grants, closed `strict|paranoid` participation and monitored-folder/event validation, strict `mailbox-ingestion-client` least-privilege/90-day-rotation/revocation checks, isolated freshness degradation, A6/A13 readiness refusal, and complete grant/revoke/rotation/activation audit refs.

**Approach:** Extend existing `CommandGateway`, authority, aggregate, worker, and audit seams append-only to enforce two-owner governance, closed `mailbox-ingestion-client` permissions (`MailboxEvent.Receive`, `Message.Capture`, `Attachment.Capture`) and 90-day lifecycle, per-source freshness degradation, fail-closed A6/A13 activation blocking, and metadata-only canonical audit with `AuditUnavailable`.

## Boundaries & Constraints

**Always:**
- Route mutations through `CommandGateway` (`governance-v1`) with current `Tenants` owner evidence, exact scope, expected revision, two-owner SoD, pre-commit audit, and ordinal case-sensitive checks on tenant, client, mailbox pattern, and permissions.
- Restrict `mailbox-ingestion-client` to 1 tenant, 1 mailbox pattern, `Mailbox` origin, exact closed permissions (`MailboxEvent.Receive`, `Message.Capture`, `Attachment.Capture`), zero human/Project/association/AI/outbound authority, and `<= 90`-day TTL with governed rotation and revocation without fallback.
- Keep `A6` (`TenantPolicyPersistenceGate`) and `A13` (`ChatBotAdmissionEvidenceValidator`, `ChatBotCanonicalCommandRefusalHandler`) fail-closed; block production activation, tenant-material capture, and M0/onboarding/pilot/compliance readiness claims unless exact-candidate A6 & A13 are `approved-current`.
- Keep 9-project `src/` layout, 1 top-level C# type per `.cs` file, `ISystemClock` only, and metadata-only audit/contracts (zero secrets, tokens, email bodies, or PII).

**Never:**
- Allow DB/state seeding, claims-only auth, self-approval, broad bootstrap workarounds, or `permissive` mode on governed mailbox sources or `TenantPolicySchema`.
- Grant mailbox-content read, Project access, association-decision, or broader tenant authority to a configuring `mailbox-admin`.
- Bleed into sibling Epic 2 tickets: `2.2` (intake capture/dedup), `2.3` (projections/rebuild/SignalR), `2.4` (participant resolution), `2.5` (scoring), `2.6` (threshold calibration), `2.7`–`2.9` (routing/decisions/UI), `2.10`–`2.12` (correction propagation/Dapr workflow), `2.13` (retries).
- Add `src/` projects, vendor SDKs outside `AppHost`, or features in frozen `Cli`/`Mcp`.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----|----------|--------------|---------------------------|----------------|
| R18 | Two-owner bootstrap | Distinct current `TenantOwner` initiator + approver, exact scope & revision | Admitted via `CommandGateway` with owner evidence, SoD, revision check, canonical audit | Rejects self-approval, claims-only, machine caller, missing owner (`403`), stale revision (`400`) |
| R18 | Mailbox source config | 1 tenant, M365 pattern, folders/events, `strict\|paranoid`, routing rules, policy version | Validated by `MailboxConfigurationSchema`; configuring `mailbox-admin` gains no content/Project/association authority | Rejects `permissive`, wildcard `*`, broken provider ref, missing fields (`400`/`403`) |
| R19 | Ingestion client auth | 1 tenant, 1 mailbox pattern, exact 3 permissions, `Mailbox` origin, TTL `<= 90d` | Admits `CaptureMailboxMessageIntake` only; blocks Project queries, association, AI, policy, outbound, human roles | Fails closed on expired, revoked, over/under-scoped, tenant/case mismatch (`403`) |
| R19 | Rotation & revocation | Rotation (`PredecessorGrantId`, `RotationGeneration + 1`, TTL `<= 90d`) or `RevokeChatBotAuthority` | Atomically supersedes prior grant; revokes without fallback; immediate cache tombstone (`< 60s`) | Rejects `> 90d`, reused `GrantId`, non-monotonic generation, self-approval |
| R18 | Evidence degradation | Membership, delegation, provider permission, or tenant lifecycle missing/stale/malformed/unavailable | Affected source stays `Inactive`/`Degraded` with safe reason + owner/next action; worker skips fetch | Sibling mailboxes and tenants remain active and unbroadened |
| R18 | Unaccepted A6 / A13 | A6 or A13 not `approved-current`, expired, revision mismatch, or synthetic/metadata-only | Activation `Blocked`; worker persists 0 email records; readiness check refuses M0/onboarding/pilot/compliance | Fail-closed (`a6_gate_unaccepted`/`a13_gate_unaccepted`/`503 canonical_execution_unavailable`) |
| R19 | Audit & outage | Grant, revoke, rotation, activation, denial, or service-client failure | Record includes principal, tenant, mailbox scope, permissions, expiry, approvers, policy, reason, correlation, outcome | Audit unavailable returns redacted `503 AuditUnavailable`, 0 dispatch, 0 grant/config/data |

</frozen-after-approval>

## Code Map

- `src/Hexalith.ChatBot.Contracts/Identities/ServiceClientGrant.cs` & `ServiceClientGrantEvidence.cs` -- Append optional `MailboxPatternRef`, `GrantedPermissions`, `RotationGeneration`, `PredecessorGrantId`, `KeyFingerprint`, `InitiatorActorId`, `ApproverActorId`, `PolicySnapshotId` (no `Secret`/`Token`/`RawClaim`/`RawJwt`/`ProviderPayload`/`Assertion`).
- `src/Hexalith.ChatBot.Contracts/Commands/GrantChatBotAuthority.cs`, `RevokeChatBotAuthority.cs`, `AssignTenantAdminRole.cs` -- Append optional SoD, `ExpectedRevision`, `PolicySnapshotId`, `CorrelationId`, `ReasonCode`; on `RevokeChatBotAuthority` also optional `PrincipalId`, `MailboxPatternRef`, `GrantedPermissions`, `ExpiresAt` for complete revocation audit refs.
- `src/Hexalith.ChatBot.Contracts/Commands/MonitoredMailboxPattern.cs`, `SubmitMailboxConfigurationChange.cs`, `MailboxConfigurationSchema.cs`, `TenantPolicySchema.cs` (`L107`) -- Add closed `MailboxParticipationMode` (`Strict`, `Paranoid`), folders/events, policy version, provider cross-ref validation; drop `"permissive"` from `TenantPolicySchema.cs:107`.
- `src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml` (`L6316-6371`, `L6461-6488`), `src/Hexalith.ChatBot.Client/Generated/HexalithChatBotClient.g.cs`, `tests/fixtures/hexalith-chatbot-generated-client.sha256` -- Declare `MailboxParticipationMode` (`strict`/`paranoid`) and the new optional properties on `MonitoredMailboxPattern` and `SubmitMailboxConfigurationChange`, regenerate NSwag client byte-for-byte, and update the SHA-256 fixture.
- `src/Hexalith.ChatBot.Server/Authorization/ChatBotRequestAuthorizer.cs` (`L24-80`, `L240-280`, `L305-442`), `Gateway/Stages/ServiceClientGrantValidator.cs` (`L40-245`), `ParticipantAuthorizationStage.cs` (`L678-742`) -- Enforce mandatory two-owner `Tenants`+`Parties` verification & SoD on `AssignTenantAdminRole` and two-owner `GrantChatBotAuthority`/`RevokeChatBotAuthority`, verify `SubmitMailboxConfigurationChange.ApproverRef` caller binding + `TenantOwner` authority, fix `AuthorizeReceiptScopeAsync` to revalidate second-owner `Tenants`/`Parties` entries in `ReceiptScope`, restrict `MailboxIngestion` to `ActorClass == "service"` only, and require exact single case-insensitive match (`matches.Length == 1`) in `ServiceClientGrantValidator.ExtractMailboxId`.
- `src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs` (`L68-136`), `GovernedOperationState.cs`, `Authorization/ChatBotGrantSourceEvidence.cs` -- Enforce 90-day `MailboxIngestion` TTL, `ExpectedRevision`, `ActorClass == "service"`, mandatory `MailboxPatternRef`/`GrantedPermissions`/`ApproverPrincipalId` for `MailboxIngestion`, strictly monotonic `RotationGeneration` even after revocation/expiry (`> state.AuthorityRotationGeneration`), and revocation without fallback. Keep `SubmitMailboxConfigurationChange` refusal (`L173`) and `TenantPolicyPersistenceGate` intact.
- `src/Hexalith.ChatBot.Server/Governance/Mailbox/` & `Gateway/CommandGatewayServiceCollectionExtensions.cs` -- Add `MailboxSourceActivationEvaluator` (enforcing matching `A6Gate.GateSetId == A13Gate.GateSetId` per AD-12 and strict no-`@` PII sanitization), `MailboxSourceActivationCoordinator` (invoking `AuditEnvelopeFactory.MailboxSourceActivationEvaluated` + pre-commit `IAuditWriter`, failing closed with `AuditUnavailable`), and register both in DI.
- `src/Hexalith.ChatBot.Workers/Mailbox/ControlledMailboxPattern.cs`, `IMailboxSourceActivationProjection.cs`, `StaticMailboxSourceActivationProjection.cs`, `ProjectionBackedMailboxConfigurationProvider.cs`, `GraphMailboxIntakeWorker.cs` (`L57-120`) -- Project `ActivationState`/`DegradationReasonCode` through `ProjectionBackedMailboxConfigurationProvider` and block Graph fetch before submission.
- `src/Hexalith.ChatBot.Server/Audit/AuditEnvelopeFactory.cs` (`L100-210`, `L1721-2040`) -- Emit all 10 required Story 2.1 metadata-only audit refs for grant, revoke, rotation, admin role, mailbox config, activation (with strict no-`@` sanitization), and service-client evidence.
- `tests/Hexalith.ChatBot.IntegrationTests/Recovery/RecoveryMailboxOwnerProvisioner.cs` (`L109-126`), `tests/Hexalith.ChatBot.IntegrationTests/PolicyIsolation/PolicyRefusalPreflightTopology.cs` (`L453-469`), `tests/Hexalith.ChatBot.Server.Tests/Gateway/Stages/AssociationThresholdAuthorizationTests.cs` (`L575`), `tests/Hexalith.ChatBot.Conformance.Tests/TenantAdminPermissionConformanceTests.cs` (`L164`) -- Update existing test fixtures to supply required two-owner `ApproverPrincipalId`/`RequesterRef`/`ApproverRef` and `MailboxIngestion` `MailboxPatternRef`/`GrantedPermissions`.
- **Do NOT change:** `TenantPolicyPersistenceGate` (8 pinned commands), `ChatBotAdmissionEvidenceValidator.ValidateAtomicParticipationAsync`, `ChatBotCanonicalCommandRefusalHandler`, `ChatBotCommandAdmissionPipeline.DenyAsync` pre-existing `DependencyDegraded` catch (pinned by `CommandGatewayTests.OperationContracts.cs:692`), `StableConcreteContracts` legacy debt, `Cli`/`Mcp`.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.ChatBot.Contracts/` & `src/Hexalith.ChatBot.Client/` -- Add `MailboxParticipationMode.cs`, `MailboxSourceActivationState.cs`, `MailboxIngestionClientPermissions.cs`; extend grant/revoke/admin/mailbox records; tighten `MailboxConfigurationSchema.cs` and `TenantPolicySchema.cs:107`; update `openapi/hexalith.chatbot.v1.yaml`, regenerate `Generated/HexalithChatBotClient.g.cs` via NSwag, and update `tests/fixtures/hexalith-chatbot-generated-client.sha256` -- Closes contracts and keeps OpenAPI + generated client byte-for-byte synchronized.
- [x] `src/Hexalith.ChatBot.Server/Authorization/ChatBotRequestAuthorizer.cs`, `Gateway/Stages/ServiceClientGrantValidator.cs`, `ParticipantAuthorizationStage.cs` -- Enforce mandatory two-owner SoD on `AssignTenantAdminRole` and `GrantChatBotAuthority`, caller-bound `TenantOwner` check for `SubmitMailboxConfigurationChange.ApproverRef`, two-owner `AuthorizeReceiptScopeAsync` replay support, `ActorClass == "service"` only for `MailboxIngestion`, exact single-key JSON extraction in `ExtractMailboxId`, and `mailbox-admin` non-escalation -- Implements AC1–AC4 gateway controls without breaking receipt replay or permitting key smuggling.
- [x] `src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs`, `GovernedOperationState.cs`, `Authorization/ChatBotGrantSourceEvidence.cs` -- Enforce 90-day `MailboxIngestion` TTL, `ExpectedRevision`, `ActorClass == "service"`, mandatory `MailboxPatternRef`/`GrantedPermissions`/`ApproverPrincipalId` for `MailboxIngestion`, strictly monotonic `RotationGeneration` across revocations/expiries, and revocation without fallback -- Implements AC1 & AC4 durable aggregate lifecycle.
- [x] `src/Hexalith.ChatBot.Server/Governance/Mailbox/` & `Gateway/CommandGatewayServiceCollectionExtensions.cs` -- Add single-type-per-file `MailboxEvidenceFreshnessState.cs`, `MailboxEvidenceFreshness.cs`, `GovernanceGateStatus.cs`, `GovernanceGateEvidence.cs`, `MailboxSourceActivationEvidence.cs`, `MailboxSourceActivationDecision.cs`, `MailboxSourceActivationEvaluator.cs` (with AD-12 matching `GateSetId` check and no-`@` PII redaction), `MailboxSourceActivationCoordinator.cs` (pre-commit audit + `AuditUnavailable` fail-closed), and DI registration -- Implements & wires AC5 freshness degradation/isolation, AC6 A6/A13 gate, and AC7 activation audit.
- [x] `src/Hexalith.ChatBot.Workers/Mailbox/` -- Extend `ControlledMailboxPattern.cs`, add `IMailboxSourceActivationProjection.cs` + `StaticMailboxSourceActivationProjection.cs`, wire optional projection into `ProjectionBackedMailboxConfigurationProvider.cs`, and gate `GraphMailboxIntakeWorker.cs` before Graph fetch -- Proves AC5 & AC6 worker containment in production composition.
- [x] `src/Hexalith.ChatBot.Server/Audit/AuditEnvelopeFactory.cs` -- Emit complete metadata-only no-`@` audit refs for grant, revoke (including principal, mailbox scope, permissions, expiry), rotation, admin role, mailbox config, activation, and service-client evidence -- Implements AC7 audit completeness.
- [x] `tests/Hexalith.ChatBot.{Contracts,Server,Workers,Conformance,IntegrationTests}/` -- Update legacy two-owner/mailbox fixtures (`AssociationThresholdAuthorizationTests`, `TenantAdminPermissionConformanceTests`, `RecoveryMailboxOwnerProvisioner`, `PolicyRefusalPreflightTopology`) and add comprehensive unit, gateway, receipt-replay, duplicate-JSON-key, PII-redaction, activation-coordinator `AuditUnavailable`, and worker tests covering every I/O Matrix row -- Proves all 7 ACs with zero skips.

**Acceptance Criteria:**
- R18/NFR35: WHEN `GrantChatBotAdminRole`, `ConfigureMailboxSource`, `UpdateTenantPolicy`, or `GrantServiceClientPermission` runs in production while A6 or A13 is open, existing `TenantPolicyPersistenceGate` and `ChatBotAdmissionEvidenceValidator` fail-closed refusals shall remain active and unweakened.
- R18/R19/NFR4: WHEN any Story 2.1 command, grant, degradation decision, or audit envelope is serialized or returned, the system shall emit metadata-only tokens with zero raw secrets, bearer tokens, email bodies, or `@`-bearing PII.
- R18/R19/ARCH-11: WHEN the solution builds in Release package mode and runs the Architecture, Contracts, Client, Server, Workers, and Conformance lanes plus `RecoveryMailboxOwnerProvisionerTests`, all tests shall pass with 0 warnings and 0 skipped tests.

## Implementation Notes

- Pass 2 re-derived the implementation cleanly against the Loopback 1 amendments: OpenAPI `hexalith.chatbot.v1.yaml` + NSwag `HexalithChatBotClient.g.cs` + SHA-256 fixture synchronized; two-owner `AuthorizeReceiptScopeAsync` replay supported; `AssignTenantAdminRole` and `SubmitMailboxConfigurationChange.ApproverRef` two-owner `TenantOwner` + caller-binding enforced; `MailboxIngestion` restricted to `ActorClass == "service"` with mandatory `MailboxPatternRef`/`GrantedPermissions`/two-owner SoD and strictly monotonic `RotationGeneration` across revocations/expiries; `ServiceClientGrantValidator.ExtractMailboxId` enforces single-key case-insensitive JSON matching; `MailboxSourceActivationEvaluator` enforces AD-12 matching `GateSetId` and strict no-`@` PII sanitization; `MailboxSourceActivationCoordinator` wired into DI with pre-commit `AuditUnavailable` fail-closed; `IMailboxSourceActivationProjection` wired into `ProjectionBackedMailboxConfigurationProvider`; `RevokeChatBotAuthority` carries optional principal/mailbox-scope/permissions/expiry audit refs; legacy fixtures updated.

- Pass 2 review patches applied (`ChatBotAdmissionEvidenceValidator` nullable `long? ExpectedRevision`, `ChatBotRequestAuthorizer` duplicate `ApproverRef` fail-closed + `AuthorizeAsync` `CaptureMailboxMessageIntake` mailbox binding, `MailboxSourceActivationEvaluator` null `ObservedAtUtc` & AD-3 `MaxAge` bounds, runtime/fold 90-day `MailboxIngestion` ceiling, and `GovernedOperationAggregate` revoke metadata match + `envelope.UserId` SoD binding) and verified across all 7 suites (5,551 passed, 0 failed, 0 skipped, 0 warnings).

## Plan Change Log

- **Loopback 1 (from Review Pass 1):** Triggered by 9 `high` and 2 `medium` verified review findings (`bad_plan`: OpenAPI wire drift on `MonitoredMailboxPattern`/`SubmitMailboxConfigurationChange`, broken two-owner `AuthorizeReceiptScopeAsync` replay, non-monotonic `RotationGeneration` deadlock after revocation/expiry, duplicate case-variant JSON key bypass in `ExtractMailboxId`, unwired `MailboxSourceActivationEvaluator`/`ProjectionBackedMailboxConfigurationProvider`, missing AD-12 `GateSetId` equality check, raw `'@'` PII leak via `AuditMetadata.SafeOptionalToken`, optional-field SoD bypass on `AssignTenantAdminRole` & unverified `ApproverRef` on `SubmitMailboxConfigurationChange`, incomplete aggregate `MailboxIngestion` & `ActorClass == "service"` guards, broken `RecoveryMailboxOwnerProvisioner`/`PolicyRefusalPreflightTopology` fixtures, and missing revocation audit refs). Amended Code Map, Tasks, Design Notes, and Verification to resolve every root cause coherently. Known-bad states avoided: OpenAPI `additionalProperties: false` violation, post-revocation generation deadlock, duplicate-key mailbox scope smuggling, raw email PII in Blocked/Audit records, and broken IntegrationTests. **KEEP:** append-only contract records avoiding forbidden secret/token/body property fragments, closed `MailboxParticipationMode`/`MailboxSourceActivationState`/`MailboxIngestionClientPermissions`, 90d `MailboxIngestion` vs 30d non-ingestion TTL split with `HandleGrantAt(..., ISystemClock)`, `TenantPolicySchema` closing `strict|paranoid` while preserving legacy `MailboxAuthenticityStrictness.Permissive` enum symbol, unweakened A6/A13 gates, 1 top-level type per `.cs` file, and 9-project `src/` layout.

## Review Triage Log

### Pass 1 (`quick` lens — 11 findings: 9 high, 2 medium, 0 low, 0 false, 0 maybe-false)

| # | Location | Verdict | Route | Evidence |
|---|----------|---------|-------|----------|
| 1 | `ChatBotRequestAuthorizer.cs` (`AuthorizeGrantChangeAsync`, `AuthorizeAsync`, `AuthorizeReceiptScopeAsync`) | `high` | `bad_plan` | Verified: `ChatBotAuthorityPrincipal.ReceiptScope` (`L80`) stores second-owner `Tenants`/`Parties` requests whose `PrincipalId != context.SubjectId`; `AuthorizeReceiptScopeAsync` (`L31`) rejects `request.PrincipalId != context.SubjectId`, breaking receipt replay for all two-owner operations. |
| 2 | `GovernedOperationAggregate.cs` (`HandleGrantAt`), `GovernedOperationState.cs` (`Apply`) | `high` | `bad_plan` | Verified: after revoking/expiring gen 2 (`AuthorityRotationGeneration == 2`), issuing gen 1 with `PredecessorGrantId == null` bypasses line 117 and succeeds, deadlocking all future rotations (gen 2 fails `<= 2`, gen 3 fails `!= 1 + 1`). |
| 3 | `ServiceClientGrantValidator.cs` (`ExtractMailboxId`, `TryGetPropertyIgnoreCase`) | `high` | `bad_plan` | Verified: `TryGetPropertyIgnoreCase` returns first case-insensitive match while `AcceptedCommandDispatcher.ReadPayload` deserializes last-wins and `ChatBotAdmissionEvidenceValidator` only checks top-level duplicate keys, permitting nested `source` duplicate-key mailbox scope smuggling. |
| 4 | `MailboxSourceActivationEvaluator.cs`, `AuditEnvelopeFactory.cs`, `ProjectionBackedMailboxConfigurationProvider.cs`, `CommandGatewayServiceCollectionExtensions.cs` | `medium` | `bad_plan` | Verified: evaluator and activation audit factory are unregistered in DI and unused in `src/`; `ProjectionBackedMailboxConfigurationProvider` never populates `ActivationState`/`DegradationReasonCode`. |
| 5 | `MailboxSourceActivationEvaluator.cs` (`Evaluate`, `IsGateApprovedCurrent`) | `high` | `bad_plan` | Verified: checks `IsSafeScopeToken(gate.GateSetId)` per gate without enforcing `A6Gate.GateSetId == A13Gate.GateSetId` (Ordinal), violating AD-12 single immutable `gate_set_id`. |
| 6 | `MailboxSourceActivationEvaluator.cs`, `AuditEnvelopeFactory.cs` (`MailboxSourceActivationEvaluated`) | `high` | `bad_plan` | Verified: `AuditMetadata.IsSafeToken` (`AuditMetadata.cs:29`) allows `'@'`, so `AuditMetadata.SafeOptionalToken` passes raw email addresses verbatim into `Blocked` decisions and `AuditEnvelope` fields/refs. |
| 7 | `ChatBotRequestAuthorizer.cs`, `ParticipantAuthorizationStage.cs` (`IsValidAdminAssignment`, `IsValidMailboxConfigurationChange`) | `high` | `bad_plan` | Verified: omitting `RequesterRef`/`ApproverRef` on `AssignTenantAdminRole` skips two-owner SoD completely; `SubmitMailboxConfigurationChange.ApproverRef` only checks `Parties` identity without caller binding or `TenantOwner` authority. |
| 8 | `GovernedOperationAggregate.cs` (`HandleGrantAt`, `ValidServiceGrant`), `ChatBotRequestAuthorizer.cs`, `ServiceClientGrantValidator.cs` | `high` | `bad_plan` | Verified: `ValidServiceGrant` permits `MailboxIngestion` grants with null `GrantedPermissions`/`MailboxPatternRef`/`ApproverPrincipalId`, and none of aggregate/authorizer/validator restrict `MailboxIngestion` to `ActorClass == "service"` (allowing `"ai"`). |
| 9 | `MonitoredMailboxPattern.cs`, `SubmitMailboxConfigurationChange.cs` vs `openapi/hexalith.chatbot.v1.yaml` | `high` | `bad_plan` | Verified: `v1.yaml:6316-6371,6461-6488` declare `additionalProperties: false` without the newly serialized `participationMode`/`monitoredFolders`/`monitoredEventKinds`/`policySnapshotVersion`/`policySnapshotId`/`approverRef` properties. |
| 10 | `ChatBotRequestAuthorizer.cs` vs `RecoveryMailboxOwnerProvisioner.cs`, `PolicyRefusalPreflightTopology.cs` | `high` | `bad_plan` | Verified: both `IntegrationTests` fixtures submit `GrantChatBotAuthority` (`MailboxIngestion` and `admin:policy`) with null `ApproverPrincipalId`/`MailboxPatternRef`/`GrantedPermissions`, which now fail with HTTP 403. |
| 11 | `AuditEnvelopeFactory.cs` (`AdminEvidenceRefs` revoke) & `ChatBotCommandAdmissionPipeline.cs` (`DenyAsync`) | `medium` | `bad_plan` | Verified: `RevokeChatBotAuthority` audit omits principal/mailbox scope/permissions/expiry (`bad_plan`); `DenyAsync` returning `DependencyDegraded` on `RecordAuthorizationFailureAsync` throw is pre-existing pinned behavior (`CommandGatewayTests.OperationContracts.cs:692`, preserved). |

### Pass 2 (`quick` lens — 6 findings: 6 high, 0 medium, 0 low, 0 false, 0 maybe-false)

| # | Location | Verdict | Route | Evidence |
|---|----------|---------|-------|----------|
| 1 | `ChatBotAdmissionEvidenceValidator.cs` (`TryReadDeclaredRevisions` L337–363) | `high` | `patch` | Verified: nullable `long? ExpectedRevision = null` on `GrantChatBotAuthority`/`RevokeChatBotAuthority`/`AssignTenantAdminRole` serializes as `"expectedRevision": null` under `JsonSerializerDefaults.Web`, causing `TryReadDeclaredRevisions` to return `false` (`400 CommandContractInvalid`) before reaching `ValidateAtomicParticipationAsync` (`503 canonical_execution_unavailable`). |
| 2 | `ChatBotRequestAuthorizer.cs` (`AuthorizeAsync` L328–342, `HasNonNullProperty` L824–830) | `high` | `patch` | Verified: `HasNonNullProperty` returns `false` when `matches.Length > 1`, so duplicate case-variant `ApproverRef` keys skip `TryResolveTwoOwnerSecondPrincipal` and second-owner `TenantOwner` verification instead of failing closed. |
| 3 | `MailboxSourceActivationEvaluator.cs` (`Evaluate` L132–152) | `high` | `patch` | Verified: `ObservedAtUtc == null` skips staleness validation and returns `Active`; `MaxAge` permits values `> 5 minutes` (violating AD-3) and silently falls back instead of degrading when `MaxAge <= TimeSpan.Zero`. |
| 4 | `ServiceClientGrantValidator.cs`, `ChatBotRequestAuthorizer.cs`, `ChatBotGrantSourceEvidence.cs` | `high` | `patch` | Verified: `<= 90`-day `MailboxIngestionClientPermissions.MaxGrantLifetime` ceiling is checked only at issuance, not at stream fold (`FromStream`) or runtime consumption (`ResolveServiceGrantResolutionCoreAsync`, `ValidateMailboxIngestionGrant`). |
| 5 | `GovernedOperationAggregate.cs` (`Handle(RevokeChatBotAuthority)` L181–200, `HasValid*SeparationOfDuty` L215–264) | `high` | `patch` | Verified: `Handle(RevokeChatBotAuthority)` does not verify optional audit-ref fields (`PrincipalId`, `MailboxPatternRef`, `GrantedPermissions`, `ExpiresAt`) match `state.CurrentAuthorityGrant`, and neither SoD helper verifies `envelope.UserId` matches `initiator` or `approver`. |
| 6 | `ChatBotRequestAuthorizer.cs` (`AuthorizeAsync` L385–394, `ValidateMailboxIngestionGrantScope` L632–639) | `high` | `patch` | Verified: `AuthorizeAsync` validates `grant.MailboxPatternRef` syntax but does not bind `CaptureMailboxMessageIntake` `source.mailboxId` (with single-key check) to `grant.MailboxPatternRef`, leaving direct `AuthorizeAsync` / default `ParticipantAuthorizationStage` callers exposed to foreign-mailbox intake. |

## Design Notes

- **OpenAPI + NSwag stay authoritative and synchronized:** Add `MailboxParticipationMode` and optional Story 2.1 fields to `hexalith.chatbot.v1.yaml`, regenerate `HexalithChatBotClient.g.cs` with the pinned NSwag tool, and update `tests/fixtures/hexalith-chatbot-generated-client.sha256` so `ClientGenerationTests` passes byte-for-byte.
- **Close `strict|paranoid` at schema & provisioning boundary:** `TenantPolicySchema` and `MailboxParticipationMode` allow only `strict|paranoid`; `MailboxAuthenticityStrictness.Permissive` remains on the legacy enum only so existing `DeterministicAssociationScorerTests` stay green until Story 2.5.
- **90-day TTL scoped to `ServiceClientClass.MailboxIngestion`:** keeps existing 30-day cap on other `GrantChatBotAuthority` grants, requires `ActorClass == "service"` and strictly monotonic `RotationGeneration` across the full stream lifetime.
- **Strict no-`@` metadata sanitization:** `MailboxSourceActivationEvaluator` and `AuditEnvelopeFactory.MailboxSourceActivationEvaluated`/grant/revoke refs must reject `'@'` tokens rather than relying on `AuditMetadata.SafeOptionalToken` alone.

## Verification

**Commands:**
- `dotnet restore Hexalith.ChatBot.slnx -p:Configuration=Release -p:UseHexalithProjectReferences=false -m:1 /nr:false && dotnet build Hexalith.ChatBot.slnx --no-restore --configuration Release -p:UseHexalithProjectReferences=false -m:1 /nr:false` -- expected: 0 errors, 0 warnings.
- `for p in Architecture Contracts Client Server Workers Conformance; do dotnet test --project tests/Hexalith.ChatBot.$p.Tests/Hexalith.ChatBot.$p.Tests.csproj --configuration Release --no-build --no-restore || exit 1; done` -- expected: all 6 lanes pass with 0 failed and 0 skipped.
- `dotnet tests/Hexalith.ChatBot.IntegrationTests/bin/Release/net11.0/Hexalith.ChatBot.IntegrationTests.dll -class Hexalith.ChatBot.IntegrationTests.Recovery.RecoveryMailboxOwnerProvisionerTests` -- expected: all provisioner unit tests pass with 0 failed and 0 skipped.

## Completion

- **Completed commits:** `904655023c5fc2940b38f08bb5069f8157b48bda` (PR [#6](https://github.com/Hexalith/Hexalith.ChatBot/pull/6), merged on `main` at `05f49d475bb656e2d2a25fd83a492cff44dec48b`), verified on green `origin/main` `3d79847f2b5cc75b7fc91c4d07273eb568b154fe`.
- **Review status:** Closed across Quick review Pass 1 (Loopback 1: 11 findings re-derived) and Pass 2 (6 high findings patched and reverified; 0 open findings, 0 deferrals).
- **Acceptance mapping:**
  - **R18 (Two-owner bootstrap governance, closed `strict|paranoid` mailbox configuration, non-escalating `mailbox-admin`, freshness degradation isolation, A6/A13 activation blocking):**
    - `Hexalith.ChatBot.Server.Tests` · `GovernedMailboxProvisioningTests`: `TwoOwnerBootstrapGrantVerifiesBothTenantOwnersAndReplaysReceiptScope`, `TwoOwnerBootstrapGrantRejectsViolations`, `AssignTenantAdminRoleAndMailboxConfigTwoOwnerApproverVerifyCallerBindingAndSecondOwner`, `MailboxAdminCannotEscalateToTenantAdminPolicyOrProjectOperations`, `ActivationEvaluatorEnforcesA6A13GateSetMatchFreshnessIsolationAndNoAtPiiSanitization`, `ActivationEvaluatorDegradesWhenObservedAtNullOrMaxAgeOutOfAd3Bounds`, `SubmitMailboxConfigurationChangeRejectsDuplicateCaseVariantApproverRefKeys`.
    - `Hexalith.ChatBot.Workers.Tests` · `MailboxSourceActivationWorkerTests`: `WorkerBlocksGraphFetchAndPersistsZeroEmailRecordsWhenSourceIsNotActive`, `DegradedOrBlockedSourceRemainsIsolatedFromActiveSiblingMailboxAndSiblingTenant`.
  - **R19 (Least-privilege `mailbox-ingestion-client` auth, 90-day TTL/rotation/revocation, metadata-only canonical audit & `AuditUnavailable`):**
    - `Hexalith.ChatBot.Server.Tests` · `GovernedMailboxProvisioningTests`: `MailboxIngestionClientValidatorEnforcesSingleMailboxExactPermissionsServiceActorAndRejectsDuplicateJsonKeys`, `AggregateEnforces90DayTtlAtomicRotationMonotonicGenerationAfterRevocationAndNoFallback`, `MailboxIngestion90DayCeilingIsEnforcedInSourceFoldAuthorizerAndGrantValidator`, `AggregateRejectsMismatchedRevokeAuditMetadataAndUnboundEnvelopeUserInSeparationOfDuty`, `AuthorizeAsyncBindsCaptureMailboxMessageIntakeMailboxIdToGrantMailboxPatternRef`, `ActivationCoordinatorAuditsPreCommitFailsClosedOnAuditUnavailableAndResolvesFromDi`, `AuditEnvelopeFactoryEmitsCompleteMetadataOnlyRefsForGrantRotationAndRevocation`, `AdmissionValidatorAllowsNullOptionalExpectedRevisionToReachCanonicalRefusalAndRejectsNegativeOrMismatched`.
    - `Hexalith.ChatBot.Contracts.Tests` & `Hexalith.ChatBot.Client.Tests` (`ClientGenerationTests` OpenAPI/NSwag parity) + `Hexalith.ChatBot.IntegrationTests` (`RecoveryMailboxOwnerProvisionerTests`).
- **Verification evidence:**
  - Product CI (`ci.yml`, full `build` + `required Aspire + DAPR topology acceptance`) passed on `origin/main` `3d79847f2b5cc75b7fc91c4d07273eb568b154fe`: [run 51998899630](https://github.com/Hexalith/Hexalith.ChatBot/actions/runs/51998899630) (`success`).
  - Pass 2 Release package-mode verification on `90465502`: 7 suites (Architecture, Contracts, Client, Server, Workers, Conformance, `RecoveryMailboxOwnerProvisionerTests`) passed 5,551 passed / 0 failed / 0 skipped, 0 warnings.
- **Explicit scope gaps:** A6 (Story 1.6 data-protection acceptance) and A13 (Story 1.8 owner-dispatched atomic writes) remain open and fail closed per AC6; live tenant-material activation and live canonical execution remain owned by Stories 1.6, 1.8, and 1.12.
