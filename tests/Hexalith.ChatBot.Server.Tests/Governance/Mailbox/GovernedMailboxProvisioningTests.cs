using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.Mailbox;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Streams;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using CommandSubmissionRequest = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequest;
using CommandSubmissionRequestRequestSchemaVersion = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequestRequestSchemaVersion;
using ContractMonitoredMailboxPattern = Hexalith.ChatBot.Contracts.Commands.MonitoredMailboxPattern;
using ContractMailboxConfigurationChangeSet = Hexalith.ChatBot.Contracts.Commands.MailboxConfigurationChangeSet;
using ContractMailboxPermissionFreshnessState = Hexalith.ChatBot.Contracts.Enums.MailboxPermissionFreshnessState;
using ContractMailboxPermissionStatus = Hexalith.ChatBot.Contracts.Commands.MailboxPermissionStatus;
using ContractMailboxProviderConnectionMetadata = Hexalith.ChatBot.Contracts.Commands.MailboxProviderConnectionMetadata;
using ContractMailboxProviderKind = Hexalith.ChatBot.Contracts.Enums.MailboxProviderKind;
using ContractMailboxRoutingRule = Hexalith.ChatBot.Contracts.Commands.MailboxRoutingRule;
using ContractMailboxRoutingRuleKind = Hexalith.ChatBot.Contracts.Enums.MailboxRoutingRuleKind;
using ContractSubmitMailboxConfigurationChange = Hexalith.ChatBot.Contracts.Commands.SubmitMailboxConfigurationChange;

namespace Hexalith.ChatBot.Server.Tests.Governance.Mailbox;

public sealed class GovernedMailboxProvisioningTests
{
    private const string TenantId = "tenant-alpha";
    private const string InitiatorId = "owner-alpha";
    private const string ApproverId = "owner-beta";
    private const string ClientId = "mailbox-ingestion-client";
    private const string MailboxId = "controlled-mailbox-001";
    private const string CandidateRev = "3e84c599b3cb9d7ceb86bc523f02f5b736698e5f";
    private const string GateSetId = "gate-set-2026-12-08-001";

    [Fact]
    public async Task TwoOwnerBootstrapGrantVerifiesBothTenantOwnersAndReplaysReceiptScope()
    {
        TrustedAuthorityClock clock = new();
        SyntheticOwnerAuthorityProvider owner = new(clock);
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ChatBotRequestContext context = ContextFor(InitiatorId, TenantId, origin: ChatBotSurfaceOrigin.Ui);
        GrantChatBotAuthority command = MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(90), generation: 1);

        ChatBotAuthorityDecision decision = await authorizer.AuthorizeAsync(
            context,
            nameof(GrantChatBotAuthority),
            isQuery: false,
            command,
            TestContext.Current.CancellationToken);

        decision.IsAllowed.ShouldBeTrue();
        owner.Requests.ShouldContain(r => r.PrincipalId == InitiatorId && r.Owner == "Tenants" && r.Authority == "TenantOwner" && r.RequireCurrent);
        owner.Requests.ShouldContain(r => r.PrincipalId == InitiatorId && r.Owner == "Parties" && r.ResourceId == InitiatorId && r.RequireCurrent);
        owner.Requests.ShouldContain(r => r.PrincipalId == ApproverId && r.Owner == "Tenants" && r.Authority == "TenantOwner" && r.RequireCurrent);
        owner.Requests.ShouldContain(r => r.PrincipalId == ApproverId && r.Owner == "Parties" && r.ResourceId == ApproverId && r.RequireCurrent);

        // ReceiptScope replay must accept the verified two-owner scope and revalidate both owners live.
        IReadOnlyList<ChatBotOwnerAuthorityRequest> receiptScope = decision.Principal!.ReceiptScope;
        receiptScope.ShouldContain(r => r.PrincipalId == ApproverId && r.Owner == "Tenants");
        receiptScope.ShouldContain(r => r.PrincipalId == ApproverId && r.Owner == "Parties");

        bool replayAllowed = await authorizer.AuthorizeReceiptScopeAsync(
            decision.Principal,
            nameof(GrantChatBotAuthority),
            receiptScope,
            TestContext.Current.CancellationToken);
        replayAllowed.ShouldBeTrue();

        // If the second owner loses TenantOwner authority before replay, AuthorizeReceiptScopeAsync fails closed.
        owner.Allows = r => !(r.PrincipalId == ApproverId && r.Owner == "Tenants");
        bool replayDeniedAfterRevocation = await authorizer.AuthorizeReceiptScopeAsync(
            decision.Principal,
            nameof(GrantChatBotAuthority),
            receiptScope,
            TestContext.Current.CancellationToken);
        replayDeniedAfterRevocation.ShouldBeFalse();

        // Forged second-owner scope for a non-two-owner operation must still fail closed.
        owner.Allows = _ => true;
        bool forgedNonTwoOwnerScope = await authorizer.AuthorizeReceiptScopeAsync(
            decision.Principal,
            nameof(RecordGovernedNote),
            receiptScope,
            TestContext.Current.CancellationToken);
        forgedNonTwoOwnerScope.ShouldBeFalse();
    }

    [Theory]
    [InlineData("self-approval")]
    [InlineData("missing-approver")]
    [InlineData("unbound-caller")]
    [InlineData("missing-approver-tenant-owner")]
    [InlineData("missing-approver-party")]
    [InlineData("machine-caller")]
    [InlineData("ai-actor-class-for-mailbox-ingestion")]
    [InlineData("ttl-exceeds-90-days")]
    public async Task TwoOwnerBootstrapGrantRejectsViolations(string scenario)
    {
        TrustedAuthorityClock clock = new();
        SyntheticOwnerAuthorityProvider owner = new(clock)
        {
            Allows = request => scenario switch
            {
                "missing-approver-tenant-owner" => !(request.PrincipalId == ApproverId && request.Owner == "Tenants"),
                "missing-approver-party" => !(request.PrincipalId == ApproverId && request.Owner == "Parties"),
                _ => true,
            },
        };
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ChatBotRequestContext context = scenario switch
        {
            "unbound-caller" => ContextFor("owner-gamma", TenantId, origin: ChatBotSurfaceOrigin.Ui),
            "machine-caller" => ContextFor("service-client-x", TenantId, actorClass: "service", origin: ChatBotSurfaceOrigin.Api),
            _ => ContextFor(InitiatorId, TenantId, origin: ChatBotSurfaceOrigin.Ui),
        };

        GrantChatBotAuthority command = scenario switch
        {
            "self-approval" => MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(30), approverId: InitiatorId),
            "missing-approver" => MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(30), approverId: null) with
            {
                ApproverPrincipalId = null,
                ServiceGrant = MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(30)).ServiceGrant! with { ApproverActorId = null },
            },
            "ai-actor-class-for-mailbox-ingestion" => MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(30), actorClass: "ai"),
            "ttl-exceeds-90-days" => MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(90).AddSeconds(1)),
            _ => MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(30)),
        };

        ChatBotAuthorityDecision decision = await authorizer.AuthorizeAsync(
            context,
            nameof(GrantChatBotAuthority),
            isQuery: false,
            command,
            TestContext.Current.CancellationToken);

        decision.IsAllowed.ShouldBeFalse();
    }

    [Fact]
    public async Task AssignTenantAdminRoleAndMailboxConfigTwoOwnerApproverVerifyCallerBindingAndSecondOwner()
    {
        TrustedAuthorityClock clock = new();
        SyntheticOwnerAuthorityProvider owner = new(clock);
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ChatBotRequestContext context = ContextFor(InitiatorId, TenantId, origin: ChatBotSurfaceOrigin.Ui);

        // AssignTenantAdminRole omitting RequesterRef/ApproverRef fails closed.
        AssignTenantAdminRole missingSoD = new("assign-001", "actor-target", AdminRole.MailboxAdmin, "bootstrap", "policy-v1", 1);
        (await authorizer.AuthorizeAsync(context, nameof(AssignTenantAdminRole), false, missingSoD, TestContext.Current.CancellationToken))
            .IsAllowed.ShouldBeFalse();

        // AssignTenantAdminRole with self-approval fails closed.
        AssignTenantAdminRole selfApproved = missingSoD with { RequesterRef = InitiatorId, ApproverRef = InitiatorId };
        (await authorizer.AuthorizeAsync(context, nameof(AssignTenantAdminRole), false, selfApproved, TestContext.Current.CancellationToken))
            .IsAllowed.ShouldBeFalse();

        // AssignTenantAdminRole with distinct owners verifies second owner's Tenants + Parties.
        AssignTenantAdminRole validTwoOwner = missingSoD with { RequesterRef = InitiatorId, ApproverRef = ApproverId };
        ChatBotAuthorityDecision adminDecision = await authorizer.AuthorizeAsync(
            context, nameof(AssignTenantAdminRole), false, validTwoOwner, TestContext.Current.CancellationToken);
        adminDecision.IsAllowed.ShouldBeTrue();
        owner.Requests.ShouldContain(r => r.PrincipalId == ApproverId && r.Owner == "Tenants" && r.Authority == "TenantOwner");
        owner.Requests.ShouldContain(r => r.PrincipalId == ApproverId && r.Owner == "Parties" && r.ResourceId == ApproverId);

        // SubmitMailboxConfigurationChange with ApproverRef verifies caller binding + second owner's TenantOwner authority.
        ContractSubmitMailboxConfigurationChange mailboxChange = MailboxConfigurationCommand(InitiatorId, ApproverId);
        owner.Requests.Clear();
        ChatBotAuthorityDecision mailboxDecision = await authorizer.AuthorizeAsync(
            context, nameof(SubmitMailboxConfigurationChange), false, mailboxChange, TestContext.Current.CancellationToken);
        mailboxDecision.IsAllowed.ShouldBeTrue();
        owner.Requests.ShouldContain(r => r.PrincipalId == ApproverId && r.Owner == "Tenants" && r.Authority == "TenantOwner");

        // Unbound caller submitting ApproverRef fails closed.
        ChatBotRequestContext unrelatedCaller = ContextFor("owner-gamma", TenantId, origin: ChatBotSurfaceOrigin.Ui);
        (await authorizer.AuthorizeAsync(unrelatedCaller, nameof(SubmitMailboxConfigurationChange), false, mailboxChange, TestContext.Current.CancellationToken))
            .IsAllowed.ShouldBeFalse();

        // Second owner missing TenantOwner fails closed.
        owner.Allows = r => !(r.PrincipalId == ApproverId && r.Owner == "Tenants");
        (await authorizer.AuthorizeAsync(context, nameof(SubmitMailboxConfigurationChange), false, mailboxChange, TestContext.Current.CancellationToken))
            .IsAllowed.ShouldBeFalse();
    }

    [Fact]
    public async Task MailboxAdminCannotEscalateToTenantAdminPolicyOrProjectOperations()
    {
        TrustedAuthorityClock clock = new();
        ParticipantAuthorizationStage stage = new(clock: clock, requestAuthorizer: RegressionAuthorityFixture.StageAuthorizer(clock));
        ClaimsPrincipal mailboxAdminPrincipal = RegressionAuthorityFixture.Principal(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "mailbox-admin-only"),
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
            new Claim(ParticipantAuthorizationStage.TenantRoleClaim, AdminRoles.MailboxAdmin),
        ], "test")), bindTenant: true);
        string subject = mailboxAdminPrincipal.FindFirst("sub")!.Value;
        ChatBotAuthenticatedActor actor = new(subject, mailboxAdminPrincipal);

        // Cannot assign tenant admin role.
        AssignTenantAdminRole assign = new("assign-001", "actor-target", AdminRole.TenantAdmin, "escalate", "policy-v1", 1, subject, ApproverId);
        ChatBotAuthorizationResult assignResult = await stage.AuthorizeAsync(
            Submission(mailboxAdminPrincipal, assign, nameof(AssignTenantAdminRole)),
            actor,
            new ChatBotTenantBinding(TenantId),
            TestContext.Current.CancellationToken);
        assignResult.IsAllowed.ShouldBeFalse();

        // Cannot mutate tenant policy thresholds.
        SetAssociationConfidenceThresholds thresholds = new("association", 0.9, 0.6, "policy-v1", null, null);
        ChatBotAuthorizationResult policyResult = await stage.AuthorizeAsync(
            Submission(mailboxAdminPrincipal, thresholds, nameof(SetAssociationConfidenceThresholds)),
            actor,
            new ChatBotTenantBinding(TenantId),
            TestContext.Current.CancellationToken);
        policyResult.IsAllowed.ShouldBeFalse();

        // Cannot associate email to a project without project authority.
        AssociateEmailToProject associate = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
            "project-alpha",
            AssociationDecisionKind.Associate,
            "mailbox-admin-escalation",
            "sha256:ev001",
            1,
            "v1");
        ChatBotAuthorizationResult projectResult = await stage.AuthorizeAsync(
            Submission(mailboxAdminPrincipal, associate, nameof(AssociateEmailToProject)),
            actor,
            new ChatBotTenantBinding(TenantId),
            TestContext.Current.CancellationToken);
        projectResult.IsAllowed.ShouldBeFalse();
    }

    [Fact]
    public async Task MailboxIngestionClientValidatorEnforcesSingleMailboxExactPermissionsServiceActorAndRejectsDuplicateJsonKeys()
    {
        TrustedAuthorityClock clock = new();
        ServiceClientGrant validGrant = MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(90)).ServiceGrant!;
        ServiceClientGrantValidator validator = new(
            new StaticGrantResolver(ServiceClientGrantResolution.Resolved(validGrant)),
            clock,
            new ChatBotSpineCommandAllowlist());

        ChatBotAuthenticatedActor serviceActor = ServiceActor(ClientId, "service");
        ChatBotTenantBinding binding = new(TenantId);

        // Valid CaptureMailboxMessageIntake for exact bound mailbox succeeds and carries all metadata-only evidence.
        ChatBotAuthorizationResult allowed = await validator.ValidateAsync(
            MailboxIntakeSubmission(MailboxId),
            serviceActor,
            binding,
            TestContext.Current.CancellationToken);
        allowed.IsAllowed.ShouldBeTrue();
        allowed.ServiceClientGrantEvidence.ShouldNotBeNull();
        allowed.ServiceClientGrantEvidence.MailboxPatternRef.ShouldBe(MailboxId);
        allowed.ServiceClientGrantEvidence.GrantedPermissions.ShouldBe(MailboxIngestionClientPermissions.Required);

        // Wrong mailbox (or case variant) fails closed.
        (await validator.ValidateAsync(MailboxIntakeSubmission("controlled-mailbox-002"), serviceActor, binding, TestContext.Current.CancellationToken))
            .IsAllowed.ShouldBeFalse();
        (await validator.ValidateAsync(MailboxIntakeSubmission("CONTROLLED-MAILBOX-001"), serviceActor, binding, TestContext.Current.CancellationToken))
            .IsAllowed.ShouldBeFalse();

        // ActorClass "ai" is forbidden for MailboxIngestion.
        ChatBotAuthorizationResult aiDenied = await validator.ValidateAsync(
            MailboxIntakeSubmission(MailboxId),
            ServiceActor(ClientId, "ai"),
            binding,
            TestContext.Current.CancellationToken);
        aiDenied.IsAllowed.ShouldBeFalse();
        aiDenied.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped);

        // Wrong surface fails closed.
        ChatBotAuthorizationResult wrongSurface = await validator.ValidateAsync(
            MailboxIntakeSubmission(MailboxId, origin: ChatBotSurfaceOrigin.Api),
            serviceActor,
            binding,
            TestContext.Current.CancellationToken);
        wrongSurface.IsAllowed.ShouldBeFalse();
        wrongSurface.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientWrongSurface);

        // Nested duplicate case-variant JSON keys ("mailboxId" + "MailboxId") cannot smuggle a foreign mailbox.
        using JsonDocument smuggledNested = JsonDocument.Parse(
            $$$"""{"intakeId":"01ARZ3NDEKTSV4RRFFQ69G5FAY","source":{"mailboxId":"{{{MailboxId}}}","MailboxId":"foreign-mailbox-999"}}""");
        ServiceClientGrantValidator.ExtractMailboxId(smuggledNested.RootElement).ShouldBeNull();

        ChatBotCommandSubmission smuggledSubmission = new(
            serviceActor.Principal,
            new CommandSubmissionRequest
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                CommandType = nameof(CaptureMailboxMessageIntake),
                Command = smuggledNested.RootElement.Clone(),
                RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
            },
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            null,
            ChatBotSurfaceOrigin.Mailbox);
        ChatBotAuthorizationResult smuggledDenied = await validator.ValidateAsync(
            smuggledSubmission,
            serviceActor,
            binding,
            TestContext.Current.CancellationToken);
        smuggledDenied.IsAllowed.ShouldBeFalse();

        // Top-level duplicate case-variant "source" + "Source" also fails closed.
        using JsonDocument smuggledTopLevel = JsonDocument.Parse(
            $$$"""{"intakeId":"01ARZ3NDEKTSV4RRFFQ69G5FAY","source":{"mailboxId":"{{{MailboxId}}}"},"Source":{"mailboxId":"foreign-mailbox-999"}}""");
        ServiceClientGrantValidator.ExtractMailboxId(smuggledTopLevel.RootElement).ShouldBeNull();

        // Under-scoped (only 2 permissions) and over-scoped (extra permission) grants fail closed.
        ServiceClientGrant underScoped = validGrant with { GrantedPermissions = [MailboxIngestionClientPermissions.MailboxEventReceive, MailboxIngestionClientPermissions.MessageCapture] };
        ServiceClientGrantValidator underValidator = new(new StaticGrantResolver(ServiceClientGrantResolution.Resolved(underScoped)), clock, new ChatBotSpineCommandAllowlist());
        (await underValidator.ValidateAsync(MailboxIntakeSubmission(MailboxId), serviceActor, binding, TestContext.Current.CancellationToken))
            .ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped);

        ServiceClientGrant overScoped = validGrant with { GrantedPermissions = [.. MailboxIngestionClientPermissions.Required, "Project.Read"] };
        ServiceClientGrantValidator overValidator = new(new StaticGrantResolver(ServiceClientGrantResolution.Resolved(overScoped)), clock, new ChatBotSpineCommandAllowlist());
        (await overValidator.ValidateAsync(MailboxIntakeSubmission(MailboxId), serviceActor, binding, TestContext.Current.CancellationToken))
            .ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped);
    }

    [Fact]
    public void AggregateEnforces90DayTtlAtomicRotationMonotonicGenerationAfterRevocationAndNoFallback()
    {
        TrustedAuthorityClock clock = new();
        GovernedOperationState state = new();

        // Rejects > 90-day TTL on MailboxIngestion.
        GrantChatBotAuthority over90Days = MailboxIngestionGrant("grant-over", clock.UtcNow.AddDays(90).AddSeconds(1), generation: 1, expectedRevision: 0);
        GovernedOperationAggregate.HandleGrantAt(over90Days, state, Envelope(over90Days), clock).IsRejection.ShouldBeTrue();

        // Accepts exact 90-day TTL for gen 1.
        GrantChatBotAuthority gen1 = MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(90), generation: 1, expectedRevision: 0);
        DomainResult gen1Result = GovernedOperationAggregate.HandleGrantAt(gen1, state, Envelope(gen1), clock);
        ChatBotAuthorityGranted gen1Event = gen1Result.Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityGranted>();
        state.Apply(gen1Event);
        state.AuthorityRotationGeneration.ShouldBe(1);
        state.LastAppliedSourceVersion.ShouldBe(1);

        // Stale ExpectedRevision rejects.
        GrantChatBotAuthority staleRotation = MailboxIngestionGrant("grant-002", clock.UtcNow.AddDays(90), generation: 2, predecessorGrantId: "grant-001", expectedRevision: 0);
        DomainResult staleResult = GovernedOperationAggregate.HandleGrantAt(staleRotation, state, Envelope(staleRotation), clock);
        staleResult.Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityChangeRejected>().Reason.ShouldBe("authority_revision_mismatch");

        // Atomic rotation from active gen 1 -> gen 2 revokes gen 1 and grants gen 2 in one result (no fallback).
        GrantChatBotAuthority gen2 = MailboxIngestionGrant("grant-002", clock.UtcNow.AddDays(90), generation: 2, predecessorGrantId: "grant-001", expectedRevision: 1);
        DomainResult gen2Result = GovernedOperationAggregate.HandleGrantAt(gen2, state, Envelope(gen2), clock);
        gen2Result.IsSuccess.ShouldBeTrue();
        gen2Result.Events.Count.ShouldBe(2);
        ChatBotAuthorityRevoked gen1AutoRevoked = gen2Result.Events[0].ShouldBeOfType<ChatBotAuthorityRevoked>();
        ChatBotAuthorityGranted gen2Event = gen2Result.Events[1].ShouldBeOfType<ChatBotAuthorityGranted>();
        gen1AutoRevoked.GrantId.ShouldBe("grant-001");
        state.Apply(gen1AutoRevoked);
        state.Apply(gen2Event);
        state.AuthorityRotationGeneration.ShouldBe(2);
        state.CurrentAuthorityGrant!.GrantId.ShouldBe("grant-002");
        state.LastAppliedSourceVersion.ShouldBe(3);

        // Source fold accepts the atomic revocation + rotation stream and surfaces only gen 2.
        ChatBotOwnerAuthorityRequest foldRequest = new("ChatBot", ClientId, TenantId, ClientId,
            nameof(CaptureMailboxMessageIntake), "service-grant", "service", ChatBotSurfaceOrigin.Mailbox, true);
        AuthoritativeEventStream rotatedStream = new(
            new AggregateIdentity(TenantId, "chatbot", gen1.AuthorityKey),
            3,
            clock.UtcNow,
            [
                StreamEvent(1, gen1Event, clock.UtcNow),
                StreamEvent(2, gen1AutoRevoked, clock.UtcNow),
                StreamEvent(3, gen2Event, clock.UtcNow),
            ],
            "obs-rotated");
        ChatBotOwnerAuthorityEvidence folded = ChatBotGrantSourceEvidence.FromStream(foldRequest, rotatedStream, clock.UtcNow).ShouldNotBeNull();
        folded.ServiceGrant!.GrantId.ShouldBe("grant-002");

        // Explicit revocation of gen 2.
        RevokeChatBotAuthority revokeGen2 = new(gen2.AuthorityKey, "grant-002", InitiatorId, ApproverId, ExpectedRevision: 3);
        DomainResult revokeResult = GovernedOperationAggregate.Handle(revokeGen2, state, Envelope(revokeGen2));
        ChatBotAuthorityRevoked gen2Revoked = revokeResult.Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityRevoked>();
        state.Apply(gen2Revoked);
        state.AuthorityGrantRevoked.ShouldBeTrue();

        // Finding #2 guard: after revoking gen 2 (AuthorityRotationGeneration == 2), issuing gen 1 or gen 2
        // with PredecessorGrantId == null MUST be rejected (prevents rotation deadlock).
        GrantChatBotAuthority regressToGen1 = MailboxIngestionGrant("grant-003", clock.UtcNow.AddDays(90), generation: 1, predecessorGrantId: null, expectedRevision: 4);
        GovernedOperationAggregate.HandleGrantAt(regressToGen1, state, Envelope(regressToGen1), clock)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityChangeRejected>()
            .Reason.ShouldBe("authority_rotation_invalid");

        GrantChatBotAuthority repeatGen2 = MailboxIngestionGrant("grant-003", clock.UtcNow.AddDays(90), generation: 2, predecessorGrantId: null, expectedRevision: 4);
        GovernedOperationAggregate.HandleGrantAt(repeatGen2, state, Envelope(repeatGen2), clock)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityChangeRejected>()
            .Reason.ShouldBe("authority_rotation_invalid");

        // Reusing an old GrantId is always rejected.
        GrantChatBotAuthority reuseGrantId = MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(90), generation: 3, predecessorGrantId: null, expectedRevision: 4);
        GovernedOperationAggregate.HandleGrantAt(reuseGrantId, state, Envelope(reuseGrantId), clock)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityChangeRejected>()
            .Reason.ShouldBe("authority_issuance_reused");

        // Monotonic gen 3 after revocation succeeds cleanly!
        GrantChatBotAuthority gen3 = MailboxIngestionGrant("grant-003", clock.UtcNow.AddDays(90), generation: 3, predecessorGrantId: null, expectedRevision: 4);
        DomainResult gen3Result = GovernedOperationAggregate.HandleGrantAt(gen3, state, Envelope(gen3), clock);
        gen3Result.IsSuccess.ShouldBeTrue();
        state.Apply(gen3Result.Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityGranted>());
        state.AuthorityRotationGeneration.ShouldBe(3);
    }

    [Fact]
    public void ActivationEvaluatorEnforcesA6A13GateSetMatchFreshnessIsolationAndNoAtPiiSanitization()
    {
        TrustedAuthorityClock clock = new();
        MailboxSourceActivationEvaluator evaluator = new(clock);

        // Happy path: exact-candidate A6 & A13 approved-current with matching GateSetId and fresh evidence -> Active.
        MailboxSourceActivationEvidence healthy = HealthyActivationEvidence(clock.UtcNow);
        MailboxSourceActivationDecision activeDecision = evaluator.Evaluate(healthy);
        activeDecision.State.ShouldBe(MailboxSourceActivationState.Active);
        activeDecision.CanActivateProduction.ShouldBeTrue();
        activeDecision.CanPersistTenantMaterial.ShouldBeTrue();
        activeDecision.CanClaimReadiness.ShouldBeTrue();
        activeDecision.GateSetId.ShouldBe(GateSetId);

        // Open, expired, revision-mismatched, or synthetic A6 or A13 -> Blocked.
        evaluator.Evaluate(healthy with { A6Gate = healthy.A6Gate! with { Status = GovernanceGateStatus.Open } })
            .ShouldSatisfyAllConditions(
                d => d.State.ShouldBe(MailboxSourceActivationState.Blocked),
                d => d.ReasonCode.ShouldBe("a6_gate_unaccepted"),
                d => d.CanActivateProduction.ShouldBeFalse(),
                d => d.CanPersistTenantMaterial.ShouldBeFalse(),
                d => d.CanClaimReadiness.ShouldBeFalse());

        evaluator.Evaluate(healthy with { A6Gate = healthy.A6Gate! with { IsSyntheticOrMetadataOnly = true } })
            .ReasonCode.ShouldBe("a6_gate_unaccepted");

        evaluator.Evaluate(healthy with { A13Gate = healthy.A13Gate! with { ExpiresAtUtc = clock.UtcNow.AddSeconds(-1) } })
            .ReasonCode.ShouldBe("a13_gate_unaccepted");

        evaluator.Evaluate(healthy with { A13Gate = healthy.A13Gate! with { CandidateRevision = "other-commit-sha" } })
            .ReasonCode.ShouldBe("a13_gate_unaccepted");

        // AD-12 Finding #5: A6 and A13 with different GateSetIds must fail closed.
        MailboxSourceActivationDecision mismatchedGateSet = evaluator.Evaluate(healthy with
        {
            A13Gate = healthy.A13Gate! with { GateSetId = "gate-set-different" },
        });
        mismatchedGateSet.State.ShouldBe(MailboxSourceActivationState.Blocked);
        mismatchedGateSet.ReasonCode.ShouldBe("gate_set_mismatch");
        mismatchedGateSet.CanActivateProduction.ShouldBeFalse();
        mismatchedGateSet.CanClaimReadiness.ShouldBeFalse();

        // Isolated per-source freshness degradation: degraded mailbox does not affect sibling mailbox or sibling tenant.
        MailboxSourceActivationEvidence degradedMailbox = healthy with
        {
            MailboxId = "controlled-mailbox-degraded",
            MailboxPatternRef = "pattern-degraded",
            Freshness = healthy.Freshness! with { Membership = MailboxEvidenceFreshnessState.Stale },
        };
        MailboxSourceActivationEvidence siblingMailbox = healthy with
        {
            MailboxId = "controlled-mailbox-sibling",
            MailboxPatternRef = "pattern-sibling",
        };
        MailboxSourceActivationEvidence siblingTenantMailbox = healthy with
        {
            TenantId = "tenant-beta",
            MailboxId = "controlled-mailbox-beta",
            MailboxPatternRef = "pattern-beta",
        };
        IReadOnlyList<MailboxSourceActivationDecision> batch = evaluator.EvaluateAll([degradedMailbox, siblingMailbox, siblingTenantMailbox]);
        batch[0].State.ShouldBe(MailboxSourceActivationState.Degraded);
        batch[0].ReasonCode.ShouldBe("mailbox_membership_degraded");
        batch[0].OwnerRole.ShouldBe("mailbox-admin");
        batch[0].NextSafeAction.ShouldBe("refresh_mailbox_membership_evidence");
        batch[1].State.ShouldBe(MailboxSourceActivationState.Active);
        batch[2].State.ShouldBe(MailboxSourceActivationState.Active);

        // Finding #6: strict no-'@' PII sanitization in BOTH decision and audit envelope.
        MailboxSourceActivationEvidence piiEvidence = healthy with
        {
            MailboxId = "secret.user@contoso.test",
            MailboxPatternRef = "pattern-secret@contoso.test",
            PolicySnapshotId = "policy@contoso.test",
            CorrelationId = "corr@contoso.test",
            InitiatorActorId = "initiator@contoso.test",
            ApproverActorId = "approver@contoso.test",
        };
        MailboxSourceActivationDecision piiDecision = evaluator.Evaluate(piiEvidence);
        piiDecision.State.ShouldBe(MailboxSourceActivationState.Blocked);
        piiDecision.ReasonCode.ShouldBe("mailbox_scope_invalid");
        string serializedDecision = JsonSerializer.Serialize(piiDecision, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serializedDecision.ShouldNotContain("@");
        serializedDecision.ShouldNotContain("contoso.test");

        AuditEnvelope piiAudit = AuditEnvelopeFactory.MailboxSourceActivationEvaluated(piiDecision, piiEvidence, clock.UtcNow);
        string serializedAudit = JsonSerializer.Serialize(piiAudit, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serializedAudit.ShouldNotContain("@");
        serializedAudit.ShouldNotContain("contoso.test");
    }

    [Fact]
    public async Task ActivationCoordinatorAuditsPreCommitFailsClosedOnAuditUnavailableAndResolvesFromDi()
    {
        TrustedAuthorityClock clock = new();
        MailboxSourceActivationEvidence evidence = HealthyActivationEvidence(clock.UtcNow);
        InMemoryAuditWriter recordingAudit = new();
        InMemoryOperatorAlertSink alerts = new();

        MailboxSourceActivationCoordinator coordinator = new(
            new MailboxSourceActivationEvaluator(clock),
            recordingAudit,
            clock,
            alerts);

        MailboxSourceActivationDecision recorded = await coordinator.EvaluateAndAuditAsync(evidence, TestContext.Current.CancellationToken);
        recorded.State.ShouldBe(MailboxSourceActivationState.Active);
        recorded.AuditRecorded.ShouldBeTrue();
        AuditEnvelope envelope = recordingAudit.Envelopes.ShouldHaveSingleItem();
        envelope.Phase.ShouldBe(AuditCommitPhase.PreCommit);
        envelope.SourceEvidenceRefs.ShouldContain($"tenant:{TenantId}");
        envelope.SourceEvidenceRefs.ShouldContain($"mailbox-scope:{evidence.MailboxPatternRef}");
        envelope.SourceEvidenceRefs.ShouldContain($"gate-set:{GateSetId}");
        envelope.SourceEvidenceRefs.ShouldContain($"initiator:{InitiatorId}");
        envelope.SourceEvidenceRefs.ShouldContain($"approver:{ApproverId}");
        envelope.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-m0-v1");
        envelope.SourceEvidenceRefs.ShouldContain("reason:mailbox_source_active");
        envelope.SourceEvidenceRefs.ShouldContain($"correlation:{evidence.CorrelationId}");
        envelope.SourceEvidenceRefs.ShouldContain("outcome:active");

        // When IAuditWriter fails (Unavailable or throws), coordinator fails closed with AuditUnavailable and raises alert.
        foreach (IAuditWriter failingWriter in new IAuditWriter[] { new FailingAuditWriter(throwException: false), new FailingAuditWriter(throwException: true) })
        {
            InMemoryOperatorAlertSink failingAlerts = new();
            MailboxSourceActivationCoordinator failingCoordinator = new(
                new MailboxSourceActivationEvaluator(clock),
                failingWriter,
                clock,
                failingAlerts);

            MailboxSourceActivationDecision blocked = await failingCoordinator.EvaluateAndAuditAsync(evidence, TestContext.Current.CancellationToken);
            blocked.State.ShouldBe(MailboxSourceActivationState.Blocked);
            blocked.ReasonCode.ShouldBe(AuditFailureReasonCodes.AuditUnavailable);
            blocked.AuditRecorded.ShouldBeFalse();
            blocked.CanActivateProduction.ShouldBeFalse();
            blocked.CanPersistTenantMaterial.ShouldBeFalse();
            blocked.CanClaimReadiness.ShouldBeFalse();
            failingAlerts.Alerts.ShouldHaveSingleItem().Kind.ShouldBe(OperatorAlertKind.AuditUnavailable);
        }

        // DI registration check (Finding #4).
        ServiceCollection services = new();
        services.AddChatBotCommandGateway();
        using ServiceProvider provider = services.BuildServiceProvider();
        provider.GetRequiredService<MailboxSourceActivationEvaluator>().ShouldNotBeNull();
        provider.GetRequiredService<MailboxSourceActivationCoordinator>().ShouldNotBeNull();
    }

    [Fact]
    public void AuditEnvelopeFactoryEmitsCompleteMetadataOnlyRefsForGrantRotationAndRevocation()
    {
        TrustedAuthorityClock clock = new();
        DateTimeOffset expiresAt = clock.UtcNow.AddDays(90);
        GrantChatBotAuthority rotation = MailboxIngestionGrant(
            "grant-002",
            expiresAt,
            generation: 2,
            predecessorGrantId: "grant-001",
            expectedRevision: 1);

        AuditEnvelope grantAudit = AuditEnvelopeFactory.PreCommit(
            GatewayContext(rotation, nameof(GrantChatBotAuthority)),
            new LifecycleTransitionDefinition(LifecycleStates.Received, LifecycleStates.Proposed),
            clock.UtcNow);
        grantAudit.SourceEvidenceRefs.ShouldContain("admin-operation:rotate-service-client-grant");
        grantAudit.SourceEvidenceRefs.ShouldContain($"tenant:{TenantId}");
        grantAudit.SourceEvidenceRefs.ShouldContain($"principal:{ClientId}");
        grantAudit.SourceEvidenceRefs.ShouldContain($"mailbox-scope:{MailboxId}");
        grantAudit.SourceEvidenceRefs.ShouldContain("granted-permissions:MailboxEvent.Receive|Message.Capture|Attachment.Capture");
        grantAudit.SourceEvidenceRefs.ShouldContain($"grant-expiry:{expiresAt.UtcDateTime:yyyyMMddTHHmmssZ}");
        grantAudit.SourceEvidenceRefs.ShouldContain($"initiator:{InitiatorId}");
        grantAudit.SourceEvidenceRefs.ShouldContain($"approver:{ApproverId}");
        grantAudit.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-m0-v1");
        grantAudit.SourceEvidenceRefs.ShouldContain("reason:mailbox-ingestion-bootstrap");
        grantAudit.SourceEvidenceRefs.ShouldContain("rotation-generation:2");
        grantAudit.SourceEvidenceRefs.ShouldContain("predecessor-grant:grant-001");
        grantAudit.SourceEvidenceRefs.ShouldContain("key-fingerprint:sha256:keyfp001");

        // Finding #11: RevokeChatBotAuthority audit emits principal, mailbox scope, permissions, expiry, approvers, policy, reason.
        RevokeChatBotAuthority revoke = new(
            rotation.AuthorityKey,
            "grant-002",
            InitiatorId,
            ApproverId,
            ExpectedRevision: 3,
            PolicySnapshotId: "policy-snapshot-m0-v1",
            CorrelationId: "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            ReasonCode: "credential-rotation-revoke",
            PrincipalId: ClientId,
            MailboxPatternRef: MailboxId,
            GrantedPermissions: MailboxIngestionClientPermissions.Required,
            ExpiresAt: expiresAt);

        AuditEnvelope revokeAudit = AuditEnvelopeFactory.PreCommit(
            GatewayContext(revoke, nameof(RevokeChatBotAuthority)),
            new LifecycleTransitionDefinition(LifecycleStates.Received, LifecycleStates.Proposed),
            clock.UtcNow);
        revokeAudit.SourceEvidenceRefs.ShouldContain("admin-operation:revoke-authority");
        revokeAudit.SourceEvidenceRefs.ShouldContain($"tenant:{TenantId}");
        revokeAudit.SourceEvidenceRefs.ShouldContain($"principal:{ClientId}");
        revokeAudit.SourceEvidenceRefs.ShouldContain($"mailbox-scope:{MailboxId}");
        revokeAudit.SourceEvidenceRefs.ShouldContain("granted-permissions:MailboxEvent.Receive|Message.Capture|Attachment.Capture");
        revokeAudit.SourceEvidenceRefs.ShouldContain($"grant-expiry:{expiresAt.UtcDateTime:yyyyMMddTHHmmssZ}");
        revokeAudit.SourceEvidenceRefs.ShouldContain($"initiator:{InitiatorId}");
        revokeAudit.SourceEvidenceRefs.ShouldContain($"approver:{ApproverId}");
        revokeAudit.SourceEvidenceRefs.ShouldContain("policy-snapshot:policy-snapshot-m0-v1");
        revokeAudit.SourceEvidenceRefs.ShouldContain("reason:credential-rotation-revoke");

        string serialized = JsonSerializer.Serialize(new[] { grantAudit, revokeAudit }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        serialized.ShouldNotContain("@");
    }

    [Fact]
    public async Task AdmissionValidatorAllowsNullOptionalExpectedRevisionToReachCanonicalRefusalAndRejectsNegativeOrMismatched()
    {
        TrustedAuthorityClock clock = new();
        ChatBotAdmissionEvidenceValidator unavailableValidator = new(new UnavailableChatBotAdmissionEvidenceSource(), clock);

        // GrantChatBotAuthority with nullable ExpectedRevision = null passes TryReadDeclaredRevisions and reaches 503 canonical_execution_unavailable.
        GrantChatBotAuthority grantWithNullRevision = MailboxIngestionGrant("grant-null-rev", clock.UtcNow.AddDays(30), expectedRevision: null);
        ChatBotGatewayContext nullRevisionContext = GatewayContext(grantWithNullRevision, nameof(GrantChatBotAuthority));
        nullRevisionContext.SelectAdmissionProfile(ChatBotAdmissionProfile.Governance);

        string? nullRevisionOutcome = await unavailableValidator.ValidateOperationAsync(nullRevisionContext, TestContext.Current.CancellationToken);
        nullRevisionOutcome.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);

        // Negative ExpectedRevision still fails closed as CommandContractInvalid before reaching the evidence source.
        GrantChatBotAuthority grantWithNegativeRevision = grantWithNullRevision with { ExpectedRevision = -1 };
        ChatBotGatewayContext negativeContext = GatewayContext(grantWithNegativeRevision, nameof(GrantChatBotAuthority));
        negativeContext.SelectAdmissionProfile(ChatBotAdmissionProfile.Governance);
        (await unavailableValidator.ValidateOperationAsync(negativeContext, TestContext.Current.CancellationToken))
            .ShouldBe(ChatBotMessageCodes.CommandContractInvalid);

        // Non-null ExpectedRevision mismatched against owner proof returns CommandContractInvalid.
        GrantChatBotAuthority grantWithMismatchedRevision = grantWithNullRevision with { ExpectedRevision = 5 };
        ChatBotGatewayContext mismatchedContext = GatewayContext(grantWithMismatchedRevision, nameof(GrantChatBotAuthority));
        mismatchedContext.SelectAdmissionProfile(ChatBotAdmissionProfile.Governance);
        ChatBotProfileAdmissionEvidence proof = new(
            TenantId,
            InitiatorId,
            nameof(GrantChatBotAuthority),
            mismatchedContext.Submission.Request.CommandId,
            ChatBotAdmissionProfile.Governance,
            CurrentRevision: 2,
            OwnerConcurrencyGuardReference: null,
            new Dictionary<string, string>(StringComparer.Ordinal),
            clock.UtcNow.AddSeconds(-5),
            clock.UtcNow.AddMinutes(5));
        ChatBotAdmissionEvidenceValidator proofValidator = new(new StaticAdmissionEvidenceSource(proof), clock);
        (await proofValidator.ValidateOperationAsync(mismatchedContext, TestContext.Current.CancellationToken))
            .ShouldBe(ChatBotMessageCodes.CommandContractInvalid);

        // Non-nullable long ExpectedSourceVersion set to null on another contract still fails closed as CommandContractInvalid.
        using JsonDocument nonNullableNullPayload = JsonDocument.Parse("""{"expectedSourceVersion":null}""");
        ChatBotGatewayContext nonNullableContext = GatewayContext(nonNullableNullPayload.RootElement.Clone(), nameof(RecordProjectConversationMessage));
        nonNullableContext.SelectAdmissionProfile(ChatBotAdmissionProfile.Workflow);
        (await unavailableValidator.ValidateOperationAsync(nonNullableContext, TestContext.Current.CancellationToken))
            .ShouldBe(ChatBotMessageCodes.CommandContractInvalid);
    }

    [Fact]
    public async Task SubmitMailboxConfigurationChangeRejectsDuplicateCaseVariantApproverRefKeys()
    {
        TrustedAuthorityClock clock = new();
        SyntheticOwnerAuthorityProvider owner = new(clock);
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ChatBotRequestContext context = ContextFor(InitiatorId, TenantId, origin: ChatBotSurfaceOrigin.Ui);

        using JsonDocument duplicateApproverPayload = JsonDocument.Parse(
            $$$"""
            {
              "configurationChangeId": "mailbox-change-001",
              "sourceConfigurationSnapshotId": "mailbox-config-current",
              "proposedConfigurationSnapshotId": "mailbox-config-proposed",
              "sourceVersion": 4,
              "reasonCode": "mailbox-admin-update",
              "requesterRef": "{{{InitiatorId}}}",
              "approverRef": "{{{ApproverId}}}",
              "ApproverRef": "owner-gamma",
              "schemaVersion": "mailbox-config-schema.v1",
              "correlationId": "01ARZ3NDEKTSV4RRFFQ69G5FAW",
              "oldConfigurationFingerprint": "sha256:oldfingerprint001",
              "newConfigurationFingerprint": "sha256:newfingerprint001"
            }
            """);

        ChatBotAuthorityDecision decision = await authorizer.AuthorizeAsync(
            context,
            nameof(SubmitMailboxConfigurationChange),
            isQuery: false,
            duplicateApproverPayload.RootElement.Clone(),
            TestContext.Current.CancellationToken);

        decision.IsAllowed.ShouldBeFalse();
        owner.Requests.ShouldBeEmpty();
    }

    [Fact]
    public void ActivationEvaluatorDegradesWhenObservedAtNullOrMaxAgeOutOfAd3Bounds()
    {
        TrustedAuthorityClock clock = new();
        MailboxSourceActivationEvaluator evaluator = new(clock);
        MailboxSourceActivationEvidence healthy = HealthyActivationEvidence(clock.UtcNow);

        // Missing ObservedAtUtc must fail closed as Degraded (mailbox_evidence_stale).
        MailboxSourceActivationDecision nullObserved = evaluator.Evaluate(healthy with
        {
            Freshness = healthy.Freshness! with { ObservedAtUtc = null },
        });
        nullObserved.State.ShouldBe(MailboxSourceActivationState.Degraded);
        nullObserved.ReasonCode.ShouldBe("mailbox_evidence_stale");
        nullObserved.CanActivateProduction.ShouldBeFalse();

        // MaxAge <= 0 must fail closed as Degraded (mailbox_evidence_stale).
        foreach (TimeSpan invalidMaxAge in new[] { TimeSpan.Zero, TimeSpan.FromSeconds(-1), TimeSpan.FromMinutes(5).Add(TimeSpan.FromSeconds(1)) })
        {
            MailboxSourceActivationDecision invalidAgeDecision = evaluator.Evaluate(healthy with
            {
                Freshness = healthy.Freshness! with { MaxAge = invalidMaxAge },
            });
            invalidAgeDecision.State.ShouldBe(MailboxSourceActivationState.Degraded);
            invalidAgeDecision.ReasonCode.ShouldBe("mailbox_evidence_stale");
            invalidAgeDecision.CanActivateProduction.ShouldBeFalse();
        }

        // Exact 5-minute AD-3 boundary with current timestamp remains Active.
        evaluator.Evaluate(healthy with
        {
            Freshness = healthy.Freshness! with { MaxAge = TimeSpan.FromMinutes(5) },
        }).State.ShouldBe(MailboxSourceActivationState.Active);
    }

    [Fact]
    public async Task MailboxIngestion90DayCeilingIsEnforcedInSourceFoldAuthorizerAndGrantValidator()
    {
        TrustedAuthorityClock clock = new();
        DateTimeOffset expiresAt91Days = clock.UtcNow.AddDays(91);
        GrantChatBotAuthority over90Grant = MailboxIngestionGrant("grant-91d", expiresAt91Days, generation: 1);
        ServiceClientGrant serviceGrant91d = over90Grant.ServiceGrant!;

        // 1. ChatBotGrantSourceEvidence.FromStream returns null for now + 91 days.
        ChatBotAuthorityGranted grantedEvent = new(
            over90Grant.GrantId,
            TenantId,
            ClientId,
            ClientId,
            nameof(CaptureMailboxMessageIntake),
            "service-grant",
            "service",
            ChatBotSurfaceOrigin.Mailbox,
            expiresAt91Days,
            serviceGrant91d);
        ChatBotOwnerAuthorityRequest foldRequest = new("ChatBot", ClientId, TenantId, ClientId,
            nameof(CaptureMailboxMessageIntake), "service-grant", "service", ChatBotSurfaceOrigin.Mailbox, true);
        AuthoritativeEventStream over90Stream = new(
            new AggregateIdentity(TenantId, "chatbot", over90Grant.AuthorityKey),
            1,
            clock.UtcNow,
            [StreamEvent(1, grantedEvent, clock.UtcNow)],
            "obs-91d");
        ChatBotGrantSourceEvidence.FromStream(foldRequest, over90Stream, clock.UtcNow).ShouldBeNull();

        // 2. ChatBotRequestAuthorizer.ResolveServiceGrantResolutionAsync returns ServiceClientGrantOverScoped for now + 91 days.
        SyntheticOwnerAuthorityProvider owner = new(clock)
        {
            Transform = evidence => evidence.Request.Authority == "service-grant"
                ? evidence with { ExpiresAt = expiresAt91Days, ServiceGrant = serviceGrant91d }
                : evidence,
        };
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ChatBotRequestContext serviceContext = ContextFor(ClientId, TenantId, actorClass: "service", origin: ChatBotSurfaceOrigin.Mailbox);
        ServiceClientGrantResolution authorizerResolution = await authorizer.ResolveServiceGrantResolutionAsync(
            serviceContext,
            nameof(CaptureMailboxMessageIntake),
            isQuery: false,
            requireCurrent: true,
            TestContext.Current.CancellationToken);
        authorizerResolution.IsResolved.ShouldBeFalse();
        authorizerResolution.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped);

        // 3. ServiceClientGrantValidator.ValidateAsync returns ServiceClientGrantOverScoped for now + 91 days.
        ServiceClientGrantValidator validator = new(
            new StaticGrantResolver(ServiceClientGrantResolution.Resolved(serviceGrant91d)),
            clock,
            new ChatBotSpineCommandAllowlist());
        ChatBotAuthorizationResult validatorResult = await validator.ValidateAsync(
            MailboxIntakeSubmission(MailboxId),
            ServiceActor(ClientId, "service"),
            new ChatBotTenantBinding(TenantId),
            TestContext.Current.CancellationToken);
        validatorResult.IsAllowed.ShouldBeFalse();
        validatorResult.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped);
    }

    [Fact]
    public void AggregateRejectsMismatchedRevokeAuditMetadataAndUnboundEnvelopeUserInSeparationOfDuty()
    {
        TrustedAuthorityClock clock = new();
        GovernedOperationState state = new();
        DateTimeOffset expiresAt = clock.UtcNow.AddDays(30);
        GrantChatBotAuthority grant = MailboxIngestionGrant("grant-001", expiresAt, generation: 1, expectedRevision: 0);

        // Unbound envelope.UserId (neither initiator nor approver) is rejected on GrantChatBotAuthority.
        GovernedOperationAggregate.HandleGrantAt(grant, state, Envelope(grant, userId: "owner-unrelated"), clock)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityChangeRejected>()
            .Reason.ShouldBe("invalid_authority_grant");

        // Bound envelope.UserId (approver) succeeds.
        DomainResult grantedResult = GovernedOperationAggregate.HandleGrantAt(grant, state, Envelope(grant, userId: ApproverId), clock);
        state.Apply(grantedResult.Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityGranted>());

        // Unbound envelope.UserId on two-owner RevokeChatBotAuthority is rejected.
        RevokeChatBotAuthority validRevoke = new(
            grant.AuthorityKey,
            grant.GrantId,
            InitiatorId,
            ApproverId,
            ExpectedRevision: 1,
            PrincipalId: ClientId,
            MailboxPatternRef: MailboxId,
            GrantedPermissions: MailboxIngestionClientPermissions.Required,
            ExpiresAt: expiresAt);
        GovernedOperationAggregate.Handle(validRevoke, state, Envelope(validRevoke, userId: "owner-unrelated"))
            .Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityChangeRejected>()
            .Reason.ShouldBe("authority_grant_mismatch");

        // Mismatched optional audit-ref fields on RevokeChatBotAuthority each reject with authority_grant_mismatch.
        foreach (RevokeChatBotAuthority mismatched in new[]
        {
            validRevoke with { PrincipalId = "other-client" },
            validRevoke with { MailboxPatternRef = "controlled-mailbox-999" },
            validRevoke with { ExpiresAt = expiresAt.AddMinutes(1) },
            validRevoke with { GrantedPermissions = [MailboxIngestionClientPermissions.MailboxEventReceive, MailboxIngestionClientPermissions.MessageCapture] },
            validRevoke with { GrantedPermissions = ["mailboxevent.receive", MailboxIngestionClientPermissions.MessageCapture, MailboxIngestionClientPermissions.AttachmentCapture] },
        })
        {
            GovernedOperationAggregate.Handle(mismatched, state, Envelope(mismatched, userId: InitiatorId))
                .Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityChangeRejected>()
                .Reason.ShouldBe("authority_grant_mismatch");
        }

        // Exact matching audit-ref fields with bound envelope.UserId succeed.
        DomainResult revoked = GovernedOperationAggregate.Handle(validRevoke, state, Envelope(validRevoke, userId: ApproverId));
        revoked.IsSuccess.ShouldBeTrue();
        revoked.Events.ShouldHaveSingleItem().ShouldBeOfType<ChatBotAuthorityRevoked>().GrantId.ShouldBe("grant-001");
    }

    [Fact]
    public async Task AuthorizeAsyncBindsCaptureMailboxMessageIntakeMailboxIdToGrantMailboxPatternRef()
    {
        TrustedAuthorityClock clock = new();
        ServiceClientGrant mailboxGrant = MailboxIngestionGrant("grant-001", clock.UtcNow.AddDays(30)).ServiceGrant!;
        SyntheticOwnerAuthorityProvider owner = new(clock)
        {
            Transform = evidence => evidence.Request.Authority == "service-grant"
                ? evidence with { ExpiresAt = mailboxGrant.ExpiresAt, ServiceGrant = mailboxGrant }
                : evidence,
        };
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, owner);
        ChatBotRequestContext serviceContext = ContextFor(ClientId, TenantId, actorClass: "service", origin: ChatBotSurfaceOrigin.Mailbox);

        // Exact matching mailbox succeeds directly in AuthorizeAsync.
        ChatBotAuthorityDecision allowed = await authorizer.AuthorizeAsync(
            serviceContext,
            nameof(CaptureMailboxMessageIntake),
            isQuery: false,
            MailboxIntakeSubmission(MailboxId).Request.Command,
            TestContext.Current.CancellationToken);
        allowed.IsAllowed.ShouldBeTrue();

        // Foreign mailbox fails closed with ServiceClientGrantUnderScoped.
        ChatBotAuthorityDecision foreign = await authorizer.AuthorizeAsync(
            serviceContext,
            nameof(CaptureMailboxMessageIntake),
            isQuery: false,
            MailboxIntakeSubmission("controlled-mailbox-002").Request.Command,
            TestContext.Current.CancellationToken);
        foreign.IsAllowed.ShouldBeFalse();
        foreign.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped);

        // Case mismatch fails closed with ServiceClientGrantUnderScoped.
        ChatBotAuthorityDecision wrongCase = await authorizer.AuthorizeAsync(
            serviceContext,
            nameof(CaptureMailboxMessageIntake),
            isQuery: false,
            MailboxIntakeSubmission("CONTROLLED-MAILBOX-001").Request.Command,
            TestContext.Current.CancellationToken);
        wrongCase.IsAllowed.ShouldBeFalse();
        wrongCase.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped);

        // Duplicate case-variant nested mailboxId and top-level source keys fail closed directly in AuthorizeAsync.
        foreach (string rawJson in new[]
        {
            $$$"""{"intakeId":"01ARZ3NDEKTSV4RRFFQ69G5FAY","source":{"mailboxId":"{{{MailboxId}}}","MailboxId":"foreign-mailbox-999"}}""",
            $$$"""{"intakeId":"01ARZ3NDEKTSV4RRFFQ69G5FAY","source":{"mailboxId":"{{{MailboxId}}}"},"Source":{"mailboxId":"foreign-mailbox-999"}}""",
        })
        {
            using JsonDocument smuggled = JsonDocument.Parse(rawJson);
            ChatBotAuthorityDecision smuggledDecision = await authorizer.AuthorizeAsync(
                serviceContext,
                nameof(CaptureMailboxMessageIntake),
                isQuery: false,
                smuggled.RootElement.Clone(),
                TestContext.Current.CancellationToken);
            smuggledDecision.IsAllowed.ShouldBeFalse();
            smuggledDecision.ReasonCode.ShouldBe(ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped);
        }
    }

    private static GrantChatBotAuthority MailboxIngestionGrant(
        string grantId,
        DateTimeOffset expiresAt,
        int? generation = 1,
        string? predecessorGrantId = null,
        long? expectedRevision = null,
        string actorClass = "service",
        string? approverId = ApproverId)
    {
        string key = ChatBotAuthorityGrantKey.For(
            TenantId,
            ClientId,
            ClientId,
            nameof(CaptureMailboxMessageIntake),
            "service-grant",
            actorClass,
            ChatBotSurfaceOrigin.Mailbox);
        ServiceClientGrant serviceGrant = new(
            grantId,
            TenantId,
            ClientId,
            ServiceClientClass.MailboxIngestion,
            [nameof(CaptureMailboxMessageIntake)],
            [],
            ChatBotSurfaceOrigin.Mailbox,
            expiresAt,
            false,
            ["mailbox.ingest"],
            "command-set-v1",
            MailboxPatternRef: MailboxId,
            GrantedPermissions: MailboxIngestionClientPermissions.Required,
            RotationGeneration: generation,
            PredecessorGrantId: predecessorGrantId,
            KeyFingerprint: "sha256:keyfp001",
            InitiatorActorId: InitiatorId,
            ApproverActorId: approverId,
            PolicySnapshotId: "policy-snapshot-m0-v1");
        return new GrantChatBotAuthority(
            key,
            grantId,
            ClientId,
            ClientId,
            nameof(CaptureMailboxMessageIntake),
            "service-grant",
            actorClass,
            ChatBotSurfaceOrigin.Mailbox,
            expiresAt,
            serviceGrant,
            InitiatorPrincipalId: InitiatorId,
            ApproverPrincipalId: approverId,
            ExpectedRevision: expectedRevision,
            PolicySnapshotId: "policy-snapshot-m0-v1",
            CorrelationId: "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            ReasonCode: "mailbox-ingestion-bootstrap");
    }

    private static ContractSubmitMailboxConfigurationChange MailboxConfigurationCommand(string requesterRef, string? approverRef)
        => new(
            "mailbox-change-001",
            "mailbox-config-current",
            "mailbox-config-proposed",
            4,
            new ContractMailboxConfigurationChangeSet(
                [new ContractMonitoredMailboxPattern(MailboxId, "graph-message-v1", "provider-connection-001", true, "mailbox-pattern-001", MailboxParticipationMode.Strict, ["inbox"], ["created"], "policy-v1")],
                [new ContractMailboxRoutingRule("rule-001", ContractMailboxRoutingRuleKind.MailboxSource, "graph-message-v1", "project-alpha", 10, "exact-match")],
                [new ContractMailboxProviderConnectionMetadata("provider-connection-001", ContractMailboxProviderKind.MicrosoftGraph, "sha256:cred001", "perm-evidence-001", ContractMailboxPermissionFreshnessState.Fresh, new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero))],
                [new ContractMailboxPermissionStatus("perm-status-001", "provider-connection-001", MailboxConfigurationSchema.LeastPrivilegeInboundPermission, ContractMailboxPermissionFreshnessState.Fresh, "perm-evidence-001", new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero), "verified-least-privilege")]),
            "mailbox-admin-update",
            requesterRef,
            MailboxConfigurationSchemaVersions.V1,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            "sha256:oldfingerprint001",
            "sha256:newfingerprint001",
            PolicySnapshotId: "policy-snapshot-m0-v1",
            ApproverRef: approverRef);

    private static MailboxSourceActivationEvidence HealthyActivationEvidence(DateTimeOffset nowUtc)
        => new(
            TenantId,
            MailboxId,
            "mailbox-pattern-001",
            CandidateRev,
            IsConfiguredEnabled: true,
            new MailboxEvidenceFreshness(
                MailboxEvidenceFreshnessState.Current,
                MailboxEvidenceFreshnessState.Current,
                MailboxEvidenceFreshnessState.Current,
                MailboxEvidenceFreshnessState.Current,
                ObservedAtUtc: nowUtc.AddSeconds(-30),
                MaxAge: TimeSpan.FromMinutes(5)),
            new GovernanceGateEvidence("A6", GovernanceGateStatus.ApprovedCurrent, GateSetId, CandidateRev, nowUtc.AddDays(14), IsSyntheticOrMetadataOnly: false, EvidenceDigest: "sha256:a6bundle"),
            new GovernanceGateEvidence("A13", GovernanceGateStatus.ApprovedCurrent, GateSetId, CandidateRev, nowUtc.AddDays(14), IsSyntheticOrMetadataOnly: false, EvidenceDigest: "sha256:a13bundle"),
            PolicySnapshotId: "policy-snapshot-m0-v1",
            CorrelationId: "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            InitiatorActorId: InitiatorId,
            ApproverActorId: ApproverId);

    private static ChatBotRequestContext ContextFor(
        string subject,
        string tenant = TenantId,
        string actorClass = "human",
        ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Ui)
    {
        List<Claim> claims =
        [
            new("sub", subject),
            new("eventstore:tenant", tenant),
            new(ParticipantAuthorizationStage.ActorTypeClaim, actorClass),
        ];
        if (actorClass is "service" or "ai")
        {
            claims.Add(new(ClaimsServiceClientGrantResolver.ServiceClientIdClaim, subject));
        }

        ClaimsPrincipal principal = new(new ClaimsIdentity(claims, "test"));
        if (!ChatBotRequestContextResolver.TryResolve(principal, origin, out ChatBotRequestContext? context, out _))
        {
            throw new InvalidOperationException("Invalid test request context.");
        }

        return context!;
    }

    private static ChatBotCommandSubmission Submission(ClaimsPrincipal principal, object command, string commandType, ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Ui)
        => new(
            principal,
            new CommandSubmissionRequest
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                CommandType = commandType,
                Command = command,
                RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
            },
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            null,
            origin);

    private static ChatBotCommandSubmission MailboxIntakeSubmission(string mailboxId, ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Mailbox)
    {
        CaptureMailboxMessageIntake intake = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            new MailboxMessageSourceIdentity(
                "graph-msg-001",
                "<msg@example.test>",
                "graph-conv-001",
                null,
                mailboxId,
                new MailboxParticipantIdentity("sender@example.test", "Sender"),
                new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero),
                null,
                null,
                null,
                "graph-message-v1",
                1),
            [],
            []);
        return Submission(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", ClientId)], "test")), intake, nameof(CaptureMailboxMessageIntake), origin);
    }

    private static ChatBotAuthenticatedActor ServiceActor(string serviceClientId, string actorClass)
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity(
        [
            new Claim("sub", serviceClientId),
            new Claim("eventstore:tenant", TenantId),
            new Claim(ParticipantAuthorizationStage.ActorTypeClaim, actorClass),
            new Claim(ClaimsServiceClientGrantResolver.ServiceClientIdClaim, serviceClientId),
        ], "test"));
        return new ChatBotAuthenticatedActor(serviceClientId, principal, actorClass, serviceClientId);
    }

    private static ChatBotGatewayContext GatewayContext(object command, string commandType)
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity([new Claim("sub", InitiatorId)], "test"));
        return new ChatBotGatewayContext(
            Submission(principal, command, commandType),
            new ChatBotAuthenticatedActor(InitiatorId, principal),
            new ChatBotTenantBinding(TenantId));
    }

    private static CommandEnvelope Envelope(IChatBotCommand command, string userId = InitiatorId)
        => new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            TenantId,
            "chatbot",
            command switch
            {
                GrantChatBotAuthority g => g.AuthorityKey,
                RevokeChatBotAuthority r => r.AuthorityKey,
                _ => "aggregate-001",
            },
            command.GetType().Name,
            JsonSerializer.SerializeToUtf8Bytes(command),
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            null,
            userId,
            null);

    private static StreamReadEvent StreamEvent(long sequence, object payload, DateTimeOffset timestamp)
        => new(sequence, payload.GetType().FullName!, JsonSerializer.SerializeToUtf8Bytes(payload), "json", 1,
            $"msg-{sequence}", null, null, timestamp, InitiatorId);

    private sealed class StaticGrantResolver(ServiceClientGrantResolution resolution) : IServiceClientGrantResolver
    {
        public ValueTask<ServiceClientGrantResolution> ResolveAsync(
            ChatBotCommandSubmission submission,
            ChatBotAuthenticatedActor actor,
            ChatBotTenantBinding tenantBinding,
            CancellationToken cancellationToken)
            => ValueTask.FromResult(resolution);
    }

    private sealed class StaticAdmissionEvidenceSource(ChatBotProfileAdmissionEvidence? proof) : IChatBotAdmissionEvidenceSource
    {
        public ChatBotClassifierRuntimeIdentity? RuntimeIdentity => null;

        public ValueTask<ChatBotClassifierQualification?> ReadQualificationAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult<ChatBotClassifierQualification?>(null);

        public ValueTask<ChatBotProfileAdmissionEvidence?> ReadProfileEvidenceAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult(proof);
    }

    private sealed class FailingAuditWriter(bool throwException) : IAuditWriter
    {
        public ValueTask<AuditWriteResult> RecordPreCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
            => throwException
                ? throw new InvalidOperationException("Simulated audit store outage.")
                : ValueTask.FromResult(AuditWriteResult.Unavailable());

        public ValueTask<AuditWriteResult> RecordPostCommitAsync(AuditEnvelope envelope, CancellationToken cancellationToken)
            => RecordPreCommitAsync(envelope, cancellationToken);

        public ValueTask RecordAuthorizationFailureAsync(ChatBotAuthorizationFailureAuditFact fact, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }
}
