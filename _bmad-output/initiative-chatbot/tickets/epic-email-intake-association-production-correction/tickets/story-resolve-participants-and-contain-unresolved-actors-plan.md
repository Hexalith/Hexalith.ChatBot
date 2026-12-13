---
title: 'Resolve Participants and Contain Unresolved Actors'
type: feature
ticket: 4
created: '2026-12-08'
status: built
baseline_revision: '19952145d6c37ae5fff0f25b20d754d334158267'
route: full
route_source: auto
risk: high
review: quick
review_source: pinned
lenses_ran: [quick]
review_loop_iteration: 0
context:
  - AGENTS.md
  - _bmad-output/initiative-chatbot/architecture-chatbot-2026-09-14/architecture-chatbot-2026-09-14.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/EXPERIENCE.md
  - _bmad-output/initiative-chatbot/ux-Hexalith.ChatBot-2026-05-28/DESIGN.md
  - docs/adrs/consent-and-lawful-basis-metadata.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** R13, R14, R15, R16, R17.

**Problem:** Participant resolution accepts caller-supplied evidence. The pinned Parties integration cannot prove a current unique email binding, and a resolved participant is not an authorized Project actor.

**Approach:** Resolve from immutable captured mail through the existing tenant-bound Parties seam, keep unverified participants in contained review, and independently require current actor and resource authority for every Project-facing operation.

## Boundaries & Constraints

**Always:** Use trusted tenant scope, current owner evidence and the closed workflow and authorization catalogs. Preserve A6's native/API isolation and data-protection gates and A13's canonical execution refusal. Keep Story 2.3's production subscription, operator rebuild, post-promotion notification and machine context access deferred.

**Never:** Promote a search result, display mirror, claim, email, prior resolution or consent to authority. Do not copy owner PII, infer identity, grant portal or Project rights, bypass EventStore, change sibling versions, or take over candidate scoring (2.5) or the live association review workflow (2.9).

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
|---|---|---|---|---|
| R13 | Resolve capture | Verified tenant, immutable sender and recipient slots, current unambiguous owner match | One outcome per slot with tenant Party ID, internal/external type, owner version, safe evidence, policy snapshot, actor, time, confidence/disposition and correlation | Reject forged source bindings before lookup. No Party or Project grant created. |
| R14 | Review lifecycle | No match, ambiguity, invalid or unsafe evidence, reviewer action | Safe reason and next action. NeedsReview/Deferred are reviewer postures over Unresolved. Mark may reject/quarantine and Resume creates a linked Unresolved successor after fresh evidence. | Stale revision, invalid transition or competing attempt changes nothing. Preserve the predecessor. |
| R15 | Email-only | Unresolved external sender with committed permitted participation and lawful basis | Authorized reviewers can see retained email context with an unresolved/external label | Absent or contradictory policy blocks use. No identity inference or sender portal access. |
| R16, R17 | Project request | Unresolved, email-only, unauthorized, revoked or foreign participant | Deny before protected candidate/file reads, task/command mutation, AI context or outbound send | Foreign, forbidden and missing details are indistinguishable. Keep safe correlated attempt facts. |
| R13, R16 | Owner degraded | Unavailable, stale, malformed or conflicting Parties/Tenants evidence | No verified match or Project authority. Safe degraded review for authorized readers. | No cache or mirror fallback that can authorize. |

</frozen-after-approval>

## Code Map

- `src/Hexalith.ChatBot.Server/Adapters/Parties/PartiesParticipantDirectory.cs` uses projection search with email mode and case ID. The pinned Parties `PartySdkQueryService` rejects both. Signed `ResolveChatBotPartyAuthority` proves eligibility for a known ID, not exact email binding, uniqueness or internal/external type. Keep the product adapter non-authorizing until the owner supplies that proof. Use explicit contract fixtures for positive resolution.
- `src/Hexalith.ChatBot.Server/Projections/MailboxAssociationSourceReader.cs` verifies the exact committed capture with native proof. Reuse that path, not the derived Story 2.3 view. `MailboxSourceRecord` owns captured participants, consent and external-sender evidence.
- `src/Hexalith.ChatBot.Server/Authorization/` owns current Parties/Projects evidence. `ChatBotRequestAuthorizer` and `ChatBotReadQueryHandler` own authorization and neutral denial. `AssociationRoutingStatusQueryHandler` currently maps candidate and correction detail without exact grants for those Projects.

## Tasks & Acceptance

**Execution:**

- [x] `src/Hexalith.ChatBot.Server/Gateway/Stages/ParticipantResolutionOrchestrator.cs` and `Adapters/Parties/` — authorize the exact intake before reading it, derive opaque sender/recipient references, and bind owner proof to tenant, request and freshness. Do not persist addresses or names in resolution payloads. Treat missing tenant policy evidence as degraded.
- [x] `src/Hexalith.ChatBot.Server/Operations/GovernedOperationAggregate.cs`, `GovernedOperationState.cs`, `Association/Participants/` and `src/Hexalith.ChatBot.Contracts/Commands/` — extend the existing Link alias and add Mark/Resume through the Workflow catalog, not new ingress. Validate exact per-slot result coverage. Append revision-checked outcomes and links, preserving terminal history. Keep Party revision separate from stream and projection revisions.
- [x] `src/Hexalith.ChatBot.Server/Queries/AssociationRoutingStatusQueryHandler.cs`, `Authorization/ChatBotRequestAuthorizer.cs` and `Projections/ParticipantResolutionProjectionHandler.cs` — require current participant proof and exact Project grants before exposing candidate-derived fields or performing effects. Preserve separately scoped machine authority without inventing machine Parties. Reuse safe attempt recording and the existing participant UI for redacted review and next actions.
- [x] `tests/Hexalith.ChatBot.Server.Tests/`, `tests/Hexalith.ChatBot.Conformance.Tests/TrustedAuthorityParityTests.cs`, `tests/Hexalith.ChatBot.IntegrationTests/Recovery/` and `tests/Hexalith.ChatBot.UI.E2E.Tests/` — exercise the matrix through aggregate replay, protected HTTP/SDK, disposable two-tenant native storage and Kestrel/Chromium. Verify denied I/O and unchanged persisted state, not just status codes.

**Acceptance Criteria:**

- R13–R17. When the same logical IDs are presented from two tenants, native and API tests shall expose only the owner tenant's authorized records and shall retain safe correlation on denials.
- R13, R16. When exact owner proof or gate approval is absent, disposable positive fixtures shall not enable product persistence, resolution or new reader scope.

## Implementation Notes

- Resolution reads the exact committed capture after intake authorization, derives opaque participant slots, and only accepts a fresh owner proof bound to that lookup. The product default remains unavailable. Resolution, Mark and Resume use metadata-only immutable events and revision checks through the existing workflow profile.
- Association routing now obtains exact Project scope under the caller's current identity before reading the candidate projection. A no-proof request receives the same safe denial as a missing record. Retained email-only review requires matching committed lawful-basis evidence and current tenant permission, returns redacted metadata, and does not create access.
- The pinned owner contracts do not prove exact email binding or live email-only participation. The implementation deferred-work ledger names the owner closure conditions. No production binding, A6 approval, A13 owner refusal, or Story 2.3 enablement state changed.
- The independent Release Client run found a stale generated-client digest after NSwag generation. Refreshed the byte-for-byte fixture and preserved authored CRLF using the repository's existing scoped whitespace attributes. No test assertion was removed.
- Matrix evidence: `ParticipantResolutionOrchestratorTests` (R13 source slots, stale/cross-tenant/contradictory or missing owner facts), `ParticipantResolutionAggregateTests` and `ParticipantContainmentBrowserTests` (R14 revision/history and safe posture), `MailboxSourceRecordIntegrationTests` (R15 redacted email-only review), and `AssociationProjectionTests`, `TrustedAuthorityParityTests` and `NativeMailboxAssociationProjectionTests` (R16/R17 neutral denial before projection read, refusal without durable state, and isolated tenant source rows). Positive owner results are from explicit fixtures.
- Release package-mode validation built Contracts, Client, Server, Conformance, Integration and UI.E2E. Independent focused runs passed 16 Contracts, 154 Client, 68 Server, 34 Conformance, 1 mailbox source, 1 disposable native and 3 Chromium cases, zero skips. The implementation run also passed 58 HTTP/SDK dispatch cases and 31 refusal regressions. Broader runs reproduced one unrelated Contracts ProblemDetails failure and two legacy scoring API failures on the unchanged baseline. Plain `git diff --check` passes with the scoped CRLF attributes.

## Plan Change Log

## Review Triage Log

### Quick pass 1

Verified findings: 3 high, 3 medium, 1 false.

| Verdict | Route | Evidence |
| --- | --- | --- |
| High | Patch | The per-slot binding check in `ParticipantResolutionOrchestrator` drops expiry before the batch is complete. Recheck all proofs at the final decision time. |
| High | Patch | Separate lookups can disagree on the current identity for the same mailbox address. Contain every slot in that conflicting address group. |
| Medium | Defer | EventStore reports a pure aggregate NoOp as accepted, while a rejection event would append. The A13 owner transaction must provide a no-write typed conflict and correlated attempt. The current ingress refusal prevents either path reaching product. |
| Medium | Patch | `FromParticipant` returned a successor workflow ID as the aggregate ID. Preserve the root aggregate key. The 2.9 live review command UI is not part of this story. |
| High | Patch | The source read chose richer data from a captured internal label, which is not an authoritative email binding. Remove the bypass and test denied current-policy cases. |
| False | Reject | The read ahead of exact Projects authority is the operation-authorized ChatBot association stream, solely used to determine scope. It performs no Projects resource I/O or candidate projection read. Missing actor proof denies before either ChatBot read. The pinned source API reads the full stream internally, so no metadata-only native wire claim is made. |
| Medium | Patch | The paired native and API tests prove tenant scope and unchanged state, but the API denial test only inspected echoed correlation. Assert the canonical safe-attempt facts and no protected projection I/O. |

All patch findings were addressed. Current proof is checked again after the full batch and conflicting bindings for one captured address remain unresolved. No captured internal claim unlocks a richer read. The participant view preserves the aggregate key and renders safe review/degraded labels. Protected SDK/HTTP tests verify scoped owner reads and correlated refusal facts without accessing the candidate view on denial.

The final Story 2.3 regression pass restored only the redacted degraded response for a verified intake link. Full human and machine routing details still require exact Project scope, and machines cannot read mailbox context. The stage catalog fitness test pins the two participant-only additions without changing correction admission.

Final Release evidence, all with zero skips: 16 Contracts, 154 Client, 82 selected Server, 41 Conformance, 1 mailbox source, 1 native Redis/Dapr, 4 Chromium, 670 UI and 136 Architecture. `git diff --check` passed. Native evidence is disposable and does not qualify production. No product CI, records-only completion or production enablement is claimed.

## Design Notes

Use the PRD Shared Workflow Contract for canonical states. Do not turn a review posture into a new mutation. Record the missing Parties/Tenants owner proof with its closure conditions separately from Story 2.3's existing deferrals.

## Verification

**Commands:**

- Establish the repository's Aspire baseline before code edits. Build affected test projects in Release package mode with `dotnet build <project> -c Release -p:UseHexalithProjectReferences=false -m:1 /nr:false`.
- Use `dotnet test --project <project> -c Release --no-build --no-restore` per affected project or invoke its xUnit assembly with `-class` for focused checks. Run disposable native and live browser lanes via `run-with-temp`. Require zero skips for new live claims and retain A13 ingress and Story 2.3 isolation regressions.
- `git diff --check` — clean. Keep story status out of `done`.
