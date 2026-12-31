---
title: "Show Workflow Decisions, Status, Failures, and Review History"
ticket: 5
status: built
interactive: true
review: "medium"
baseline_revision: "7b7b2c51e752293954b30a7f8da2e4210a5e4b69"
---

# Story 3.5 — Workflow decisions and review history

**Built pending maintainer approval.** Local implementation on main in `e09d8ab56530cb0aa71513ec0264afcaf8052bdf`. The review covers the working tree against the baseline above. No completion transition or remote publication.

The conversation now groups authorized transitions for the same subject across pages. Both projection stores retain earlier task and attachment transitions. The server reads permitted notes from the canonical mailbox stream for each human query. It does not persist note text in conversation projections. A refreshed withdrawal takes effect immediately even if the user is reading earlier items.

**Ruling** — Use the existing conversation API and optional fields on its typed review entry. Append expired and invalidated approval values without renumbering existing values. A missing legacy decision slot stays absent. Use the server projection time for attachment results when the producer supplies no transition timestamp. Show approval and command states from committed data or contract fixtures. HTTP acceptance and change notifications cannot complete a command.

## Verification & AC Proof

Paths below use `Server` for `src/Hexalith.ChatBot.Server`, `Cards` for `src/Hexalith.ChatBot.UI/Components/Governed`, and `State` for `src/Hexalith.ChatBot.UI/State/ProjectConversation`. Test methods without a class prefix belong to `Hexalith.ChatBot.Server.Tests.Projections.ConversationWorkflowTests` or `Hexalith.ChatBot.UI.E2E.Tests.Story35WorkflowBrowserTests`. The annotation case is `Hexalith.ChatBot.Server.Tests.Queries.Story34WhyThisProjectExplanationTests.AnnotatedHumanConfirmationAndExistenceNeutralCandidateRedactionAndConflictCheckShouldHold`.

| ID | Implementation (file:line) | Executed Test / Command | Observed Result |
|---|---|---|---|
| AC1 · R2 R4 R8 | Server/Projections/ProjectConversationItemView.cs:536 and ConversationWorkflowHistory.cs:189 | Annotation case, ApprovalHasIndependentStateAndAuthority, CommandProgressKeepsIdentityWithoutInferringCompletion, AttachmentStorageFailureIsNotPendingScan, ReplacingTaskStatePreservesPermittedHistoryInBothStores, RetryAndExhaustionKeepCatalogAndLineageWithoutDiagnosticCauses | Typed entries identify the subject, transition, actor or origin, UTC time, safe code, available references, action and terminality. Contract fixtures exercise unsupported producers. |
| AC2 · R2 R8 | Server/Projections/MailboxAssociationSourceReader.cs:227 and Cards/ChatBotConversationItemReviewHistory.razor:21 | Annotation case and DecisionShowsAuthorityAndOrderedHistory | Verified the reviewer, disposition, timestamp, slot, affected association, predecessor, successor and permitted note in decision context. |
| AC3 · R2 R4 | Server/Projections/ConversationWorkflowHistory.cs:29 and Cards/ChatBotApprovalConversationItem.razor:64,244 | ApprovalHasIndependentStateAndAuthority, ApprovalEvidenceRetainsItsFreshnessPairs, UnexecutedApprovalCannotExposeOutcomeOrAuditReference and ApprovalSeparatesReviewFromExecution | Eight states, requester and reviewer, outcome link only on execution. No new decision buttons on a previously rejected request. Evidence keeps positional freshness. |
| AC4 · R2 R4 | Server/Projections/ConversationWorkflowHistory.cs:74 and Cards/ChatBotFailureStateConversationItem.razor:67,213 | RetryAndExhaustionKeepCatalogAndLineageWithoutDiagnosticCauses and FailureShowsSafeRetryLimitsAndOwnership | Stable code, attempts and ceiling, eligibility, owner, safe action, terminality and correlation. No diagnostic cause. No retry instruction at the ceiling. |
| AC5 · R8 | Server/Queries/ChatBotReadQueryResultMapper.cs:118 and Server/Projections/ProjectConversationItemView.cs:264,280 | ApprovalHistoryIncludesEarlierPagesAndUsesOutcomeTime, SameVersionTaskAdvancementPreservesCapture, ReplacingTaskStatePreservesPermittedHistoryInBothStores, annotation case and DecisionShowsAuthorityAndOrderedHistory | Earlier decisions, notes, corrections and retry links remain ordered by server UTC. Paired source rows and replays do not duplicate task transitions. |
| AC6 · R4 | Server/Projections/ProjectConversationItemView.cs:641 and State/ProjectConversationReducers.cs:501 | CommandProgressKeepsIdentityWithoutInferringCompletion, ServerBootstrapApiTests.ProjectConversationEndpointShouldExposeStatusSummaryMetadataOnly, CommandProgressHasIdentityAndAccessibleActions, ProjectConversationEffectsTests.AcceptedCommandShouldPollExactProjectedItemIdentityAndIgnoreHigherVersionDistractor and NudgeEffectShouldRequeryIffReducerAcceptedTheNudgeSoEffectAndReducerAgree | Each of eight states shows operation identity and next step. Acceptance stays projection-pending. No Done label. |
| AC7 · R2 R4 R8 | Server/Queries/ProjectConversationQueryHandler.cs:101,197 and State/ProjectConversationReducers.cs:98 | Annotation case, PrivateRequestCannotEnrichPublicDecision, RestrictedWorkflowDoesNotAppearInPayloadOrStreamCoverage, Story31ProjectConversationSurfaceStateTests.RevokedReviewCannotRemainVisibleWhileReadingHistory and CommandProgressHasIdentityAndAccessibleActions | Denied metadata absent from payload and coverage. Neither delivery order copies restricted evidence. Revoked note purged. Chromium DOM contains no restricted canary. |
| AC8 · R2 | tests/Hexalith.ChatBot.UI.E2E.Tests/Story35WorkflowBrowserTests.cs:28,50,66,88 | RemovingEachConcernOnlyRemovesItsOwnRenderedEvidence and the separate projection and browser cases for AC2, AC3 and AC4 | All seven omissions removed exactly the matching article. Each remaining concern retained its own content. |
| R2 | Cards/ChatBotConversationItemReviewHistory.razor:13 | AC2, AC3, AC4 and AC8 | Seven concerns independently observable. |
| R4 | Cards/ChatBotConversationItemStatusSummary.razor:28 | AC1, AC4 and AC6 | Projected state and safe action visible. |
| R8 | Server/Projections/ConversationWorkflowHistory.cs:117 | AC5 and AC7 | Authorized immutable history retained. |

The following checks cover each linked requirement within this story's conversation read and display scope.

| ID | Implementation (file:line) | Executed Test / Command | Observed Result |
|---|---|---|---|
| FR22 | Cards/ChatBotConversationItemReviewHistory.razor:13 | AC8 | Independent decision, approval and failure cards. |
| FR24 | Server/Projections/ProjectConversationItemView.cs:415 | AC1 and AC6 | Projected status facets and actions. |
| FR28 | Server/Projections/ConversationWorkflowHistory.cs:117 | AC5 | Earlier reviews survive current-state selection. |
| FR57 | Server/Queries/ChatBotReadQueryResultMapper.cs:54 | AC7 | Restricted entries omitted before grouping. |
| FR62 | Server/Projections/MailboxAssociationSourceReader.cs:415 | Annotation case | Canonical annotation linked to the permitted decision. |
| FR63 | Server/Projections/ProjectConversationItemView.cs:799 | Annotation case | Original decision and correction remain distinct. |
| FR66 | Cards/ChatBotFailureStateConversationItem.razor:67 | AC4 | Retryable and terminal outcomes distinguished. |
| FR80 | Cards/ChatBotConversationItemStatusSummary.razor:28 | AC6 | Operation identity, progress, next step and correlation. |
| ARCH-17 | Server/Projections/ProjectConversationItemView.cs:264 | AC5 | Both stores preserve prior transitions through replay. |
| ARCH-18 | src/Hexalith.ChatBot.Contracts/Queries/ProjectConversationReviewHistoryEntry.cs:5 | ProjectConversationContractTests.ProjectConversationDtoShouldSerializeMetadataOnlyWireTokens and AC1 | Additive metadata within the existing tenant-scoped, versioned item. |
| NFR2 | Server/Queries/ProjectConversationQueryHandler.cs:101 | AC7 | Denial does not disclose reviewer or note. |
| NFR17 | Server/Projections/ProjectConversationItemView.cs:641 | AC6 | Partial and waiting states remain visible. |
| NFR32 | src/Hexalith.ChatBot.Contracts/openapi/hexalith.chatbot.v1.yaml:3889 | ProjectConversationContractTests.ProjectConversationEnumsShouldHaveStableWireTokens and client checksum | Generated client matches additive wire contract. |
| NFR36 | Server/Projections/ConversationWorkflowHistory.cs:117 | AC5 | Server UTC order and distinct outcome time. |
| NFR38 | Server/Projections/ConversationWorkflowHistory.cs:29 | AC4 and AC7 | Privileged diagnostics omitted. |
| NFR39 | Cards/ChatBotConversationItemStatusSummary.razor:28 | AC4 and AC6 | Safe actions distinguish ongoing and terminal work. |
| NFR40 | Cards/ChatBotFailureStateConversationItem.razor:89 | AC4 | Catalog guidance respects the ceiling. |
| NFR50 | Server/Projections/MailboxAssociationSourceReader.cs:227 | Annotation case | Existing decision envelope supplies actor, provenance and correlation. |
| NFR51 | Server/Projections/ConversationWorkflowHistory.cs:189 | AC2 and AC5 | Reconstructs disposition, references and lineage as authorized. |
| NFR60 | tests/Hexalith.ChatBot.UI.E2E.Tests/Story35WorkflowBrowserTests.cs:114 | CommandProgressHasIdentityAndAccessibleActions | No axe violations for the tested WCAG A/AA tags. Manual WCAG certification NOT VERIFIED. |
| NFR62 | Cards/ChatBotFailureStateConversationItem.razor:52 | AC4 and AC7 | Textual state and reason with no privileged details. |
| NFR63 | Cards/ChatBotApprovalConversationItem.razor:244 | AC3 | Historical requests cannot reopen approval controls. |
| NFR70 | Server/Projections/ConversationWorkflowHistory.cs:189 | AC1, AC4 and AC6 | State, lineage, retry semantics and redaction remain explicit. |
| UX-DR20 | Cards/ChatBotApprovalConversationItem.razor:65 | AC2 and AC3 | Attributed actors and origin. |
| UX-DR37 | Cards/ChatBotConversationItemStatusSummary.razor:28 | AC4 and AC6 | Inline command and retry details. |
| UX-DR44 | Cards/ChatBotFailureStateConversationItem.razor:52 | AC4 and AC6 | Persistent blocked state and safe guidance. |
| UX-DR45 | State/ProjectConversationReducers.cs:501 | AC6 | Persistent state comes from the read model. |
| UX-DR65 | Cards/ChatBotFailureStateConversationItem.razor:89 | AC4 | Localized catalog guidance. |
| UX-DR67 | src/Hexalith.ChatBot.UI/Services/ProjectConversationService.cs:53,687 | AC7 | Redaction precedes DOM and accessible text. Separate downstream export systems NOT VERIFIED. |

## Review

Medium, three independent two-pass reviews of server, UI and cross-layer contracts, including new files, tests and shared callers. All assigned areas covered. No reviewer target override. Confirmed and fixed withdrawn details, audit IDs, restricted request inheritance, mispaired evidence, stale controls, exhausted retry guidance, duplicate task transitions, attachment state and time, and legacy correction identity. Kept the original envelope in the association store for valid annotation replay. The conversation uses the legacy correction's own identity. Rejected the proposed submission impact of evidence filtering because the UI submits IDs and version. The verified display and approval eligibility issue was fixed.

## Execution

The Release restore and build passed with .NET SDK 11.0.101. The generated client SHA-256 matches `tests/fixtures/hexalith-chatbot-generated-client.sha256`. All commands ran from the repository root. Logs from local test runs stayed in the ignored `.artifacts/story35/` directory.

```bash
run-with-temp dotnet restore Hexalith.ChatBot.slnx -p:Configuration=Release -p:UseHexalithProjectReferences=false -m:1 /nr:false
run-with-temp dotnet build Hexalith.ChatBot.slnx --no-restore --configuration Release -p:UseHexalithProjectReferences=false -m:1 /nr:false
for p in AppHost Architecture Cli Client Conformance Contracts Mcp Testing UI Workers
do
  run-with-temp dotnet test --project "tests/Hexalith.ChatBot.$p.Tests/Hexalith.ChatBot.$p.Tests.csproj" --configuration Release --no-build --no-restore
done
DOTNET_PROCESSOR_COUNT=4 run-with-temp dotnet test --project tests/Hexalith.ChatBot.Server.Tests/Hexalith.ChatBot.Server.Tests.csproj --configuration Release --no-build --no-restore
s=tests/Hexalith.ChatBot.Server.Tests/bin/Release/net11.0/Hexalith.ChatBot.Server.Tests
XUNIT_REQUIRE_ZERO_SKIPS=1 run-with-temp "$s" -maxThreads 4 \
  -class Hexalith.ChatBot.Server.Tests.Projections.ConversationWorkflowTests \
  -class Hexalith.ChatBot.Server.Tests.Queries.Story34WhyThisProjectExplanationTests \
  -class Hexalith.ChatBot.Server.Tests.Projections.AssociationProjectionTests \
  -class Hexalith.ChatBot.Server.Tests.Queries.Story32AssociatedEmailProjectionAndQueryTests \
  -class Hexalith.ChatBot.Server.Tests.Projections.ProjectConversationProjectionTests </dev/null
XUNIT_REQUIRE_ZERO_SKIPS=1 run-with-temp "$s" -maxThreads 4 -method Hexalith.ChatBot.Server.Tests.ServerBootstrapApiTests.ProjectConversationEndpointShouldExposeStatusSummaryMetadataOnly </dev/null
e=tests/Hexalith.ChatBot.UI.E2E.Tests/bin/Release/net11.0/Hexalith.ChatBot.UI.E2E.Tests
XUNIT_REQUIRE_ZERO_SKIPS=1 run-with-temp "$e" -maxThreads 4 -class Hexalith.ChatBot.UI.E2E.Tests.Story35WorkflowBrowserTests </dev/null
XUNIT_REQUIRE_ZERO_SKIPS=1 run-with-temp "$e" -maxThreads 4 </dev/null
```

- Focused server tests passed 203/203 plus the HTTP status test 1/1 with zero skips. Earlier failures for legacy placeholders, correction replay and pending command identity now pass.
- Live Story 3.5 passed 11/11 with zero skips, page errors, console errors or axe violations. `RealRenderFixture` ran the Blazor app on loopback Kestrel with Chromium and a fixture client, asserting computed `.fluent-layout` display grid on every run. See [live results](../../../../test-artifacts/live-verification-results.json).
- Ordinary projects passed with zero skips for AppHost 21, Cli 64, Client 202, Conformance 263, Contracts 669, Mcp 74, Testing 65, UI 909 and Workers 89. The final Server run passed 5,207/5,207 with zero skips and exit 0 using four processors. Earlier transient AI exhaustion and route activation failures cleared on rerun.
- Architecture returned exit 2 with 147 passed, one failed and zero skipped. `ScaffoldArchitectureTests.RootDeclaredSiblingPackageWrappersShouldDelegateVersionsToSharedBuildsCatalog` reports Folders changes EventStore.Admin.Abstractions 8.2.0 to 8.1.1. The source lifecycle guard passed after using the typed contract states. No dependency changes.
- Full browser suite returned exit 1 with 417 total, two failures, zero skips and one explicit confidential-host qualification not run. Both failures also reproduced in disposable builds of baseline `7b7b2c51`. `Story12CssRetirementE2ETests.AssociationValidationShouldDescribeOnlyTheRenderedFieldThatCanCauseTheError` expects the correction rationale field to be invalid when the target is missing. `RealRenderOperationDetailE2ETests.SummaryShouldValidateAndLinkKnownResultsWithoutOfferingLegacyRetry` times out on the operation lookup error. The separate Story 2.13 recovery timeout passed on rerun in English and French.
- NOT VERIFIED for external producers, live Dapr/Aspire integration, confidential-host qualification and remote CI. `run-with-temp python3 .github/scripts/with-source-mapping.py aspire start --non-interactive --apphost src/Hexalith.ChatBot.AppHost/Hexalith.ChatBot.AppHost.csproj` exited 1. `references/Hexalith.FrontComposer/Directory.Build.targets:92` lacks qualification for the selected EventStore 8.2.0 catalog. This does not affect the Kestrel browser host.
