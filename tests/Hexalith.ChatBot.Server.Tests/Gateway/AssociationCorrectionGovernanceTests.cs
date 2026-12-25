using System.Security.Claims;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Tests.Association;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Results;

using Shouldly;

using Generated = Hexalith.ChatBot.Client.Generated;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>
/// Story 2.10 server governance tests covering eligible correction transitions, pre-commit denials,
/// and immutable decision-history preservation.
/// </summary>
public sealed class AssociationCorrectionGovernanceTests
{
    private const string Tenant = "tenant-alpha";
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string PriorProject = "project-001";
    private const string TargetProject = "project-002";
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EligibleCorrectionCommitsImmediatelyToCorrectingWithDistinctIdAndPreservesDecisionHistory()
    {
        GovernedOperationState state = CreateAssociatedState(out AssociationDecisionAudit priorAudit);
        string originalSourceDigest = state.AssociationDecisionSource!.CaptureDigest!;
        string originalProject = state.CurrentAssociationProjectId!;

        CorrectEmailProjectAssociation command = CorrectionCommand(sourceVersion: 2);
        CommandEnvelope envelope = BoundCorrectionEnvelope("01ARZ3NDEKTSV4RRFFQ69G5FB8", command, state);

        DomainResult result = GovernedOperationAggregate.Handle(command, state, envelope);

        result.IsSuccess.ShouldBeTrue();
        MailboxEmailAssociationCorrected corrected = result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxEmailAssociationCorrected>();
        corrected.CorrectionId.ShouldNotBeNullOrWhiteSpace();
        corrected.CorrectionId.ShouldNotBe(AssociationId);
        corrected.PredecessorAssociationId.ShouldBe(AssociationId);
        corrected.SupersedesAssociationId.ShouldBe(AssociationId);
        corrected.PriorProjectId.ShouldBe(PriorProject);
        corrected.CorrectedProjectId.ShouldBe(TargetProject);
        corrected.DecisionAudit.ShouldNotBeNull();
        corrected.DecisionAudit!.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(AssociationId, 2));
        corrected.DecisionAudit.ExpectedRevision.ShouldBe(2);
        corrected.DecisionAudit.NextAction.ShouldBe("wait-for-propagation");

        state.Apply(corrected);

        state.AssociationLifecycleState.ShouldBe(LifecycleState.Correcting);
        state.CurrentAssociationProjectId.ShouldBe(TargetProject);
        state.CorrectionPropagationCorrectionId.ShouldBe(corrected.CorrectionId);
        state.CorrectionPropagationSourceVersion.ShouldBe(3);
        state.DecisionHistory.ShouldContainKey(priorAudit.EnvelopeId);
        state.DecisionHistory[priorAudit.EnvelopeId].ShouldBe(priorAudit);
        state.DecisionHistory.ShouldContainKey(corrected.DecisionAudit.EnvelopeId);
        state.AssociationDecisionSource!.CaptureDigest.ShouldBe(originalSourceDigest);
        originalProject.ShouldBe(PriorProject);
    }

    [Theory]
    [InlineData(LifecycleState.NeedsReview)]
    [InlineData(LifecycleState.Rejected)]
    [InlineData(LifecycleState.Deferred)]
    [InlineData(LifecycleState.Correcting)]
    public void CorrectionMustFailClosedInIneligibleOrInFlightLifecycleStates(LifecycleState ineligibleState)
    {
        GovernedOperationState state = CreateStateInLifecycle(ineligibleState);
        long version = Math.Max(1, state.LastAppliedSourceVersion);
        CorrectEmailProjectAssociation command = CorrectionCommand(sourceVersion: version);
        CommandEnvelope envelope = UiEnvelope("01ARZ3NDEKTSV4RRFFQ69G5FB9", nameof(CorrectEmailProjectAssociation));

        DomainResult result = GovernedOperationAggregate.Handle(command, state, envelope);

        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>()
            .ReasonCode.ShouldBe("invalid_association_lifecycle_transition");
    }

    [Fact]
    public void CorrectionMustRejectSelfReassignmentUnsupportedKindStaleRevisionAndNonUiOrigin()
    {
        GovernedOperationState state = CreateAssociatedState(out _);
        CommandEnvelope uiEnvelope = UiEnvelope("01ARZ3NDEKTSV4RRFFQ69G5FBA", nameof(CorrectEmailProjectAssociation));

        // Self reassignment (Prior == Target)
        CorrectEmailProjectAssociation sameProject = CorrectionCommand(sourceVersion: 2) with { TargetProjectId = PriorProject };
        GovernedOperationAggregate.Handle(sameProject, state, uiEnvelope).IsRejection.ShouldBeTrue();

        // Unsupported correction kind
        CorrectEmailProjectAssociation badKind = CorrectionCommand(sourceVersion: 2) with { CorrectionKind = (AssociationCorrectionKind)99 };
        GovernedOperationAggregate.Handle(badKind, state, uiEnvelope).IsRejection.ShouldBeTrue();

        // Stale revision / mismatched slot
        CorrectEmailProjectAssociation stale = CorrectionCommand(sourceVersion: 1);
        GovernedOperationAggregate.Handle(stale, state, uiEnvelope).Events.Single()
            .ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>().ReasonCode.ShouldBe("stale_evidence");

        // Non-UI origin
        CommandEnvelope apiEnvelope = uiEnvelope with
        {
            Extensions = new Dictionary<string, string>(uiEnvelope.Extensions!) { ["surfaceOrigin"] = "api" },
        };
        GovernedOperationAggregate.Handle(CorrectionCommand(sourceVersion: 2), state, apiEnvelope).IsRejection.ShouldBeTrue();

        // Non-human actor
        CommandEnvelope machineEnvelope = uiEnvelope with
        {
            Extensions = new Dictionary<string, string>(uiEnvelope.Extensions!) { ["actorType"] = "service" },
        };
        GovernedOperationAggregate.Handle(CorrectionCommand(sourceVersion: 2), state, machineEnvelope).IsRejection.ShouldBeTrue();

        // Unsafe rationale containing credential/PII marker
        CorrectEmailProjectAssociation unsafeRationale = CorrectionCommand(sourceVersion: 2) with { CorrectionRationale = "Bearer secret-token-123" };
        GovernedOperationAggregate.Handle(unsafeRationale, state, uiEnvelope).Events.Single()
            .ShouldBeOfType<MailboxAssociationCorrectionInvalidRejection>().ReasonCode.ShouldBe("invalid_correction_rationale");

        // Zero state mutation
        state.AssociationLifecycleState.ShouldBe(LifecycleState.Associated);
        state.CurrentAssociationProjectId.ShouldBe(PriorProject);
    }

    [Theory]
    [InlineData("prior-missing")]
    [InlineData("target-missing")]
    [InlineData("intake-missing")]
    [InlineData("non-ui-origin")]
    [InlineData("machine-actor")]
    public async Task AuthorizerMustDenyCorrectionWhenAnyRequiredScopeOrHumanUiOriginIsMissing(string failureCase)
    {
        TrustedAuthorityClock clock = new() { UtcNow = Now };
        SyntheticOwnerAuthorityProvider owner = new(clock)
        {
            Allows = request => failureCase switch
            {
                "prior-missing" => request.ResourceId != PriorProject,
                "target-missing" => request.ResourceId != TargetProject,
                "intake-missing" => request.ResourceId != IntakeId,
                _ => true,
            },
        };

        ClaimsPrincipal principal = TrustedAuthorityFixture.Principal();
        ClaimsIdentity identity = (ClaimsIdentity)principal.Identity!;
        if (failureCase != "non-ui-origin")
        {
            identity.AddClaim(new Claim("eventstore:surface", "ui"));
        }

        if (failureCase == "machine-actor")
        {
            Claim? actorType = identity.FindFirst(ParticipantAuthorizationStage.ActorTypeClaim);
            if (actorType is not null)
            {
                identity.RemoveClaim(actorType);
            }

            identity.AddClaim(new Claim(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.ServiceActorValue));
            identity.AddClaim(new Claim(ClaimsServiceClientGrantResolver.ServiceClientIdClaim, "svc-client-01"));
        }

        ChatBotSurfaceOrigin origin = failureCase == "non-ui-origin" ? ChatBotSurfaceOrigin.Api : ChatBotSurfaceOrigin.Ui;
        ChatBotRequestContextResolver.TryResolve(principal, origin, out ChatBotRequestContext? context, out _).ShouldBeTrue();
        ParticipantAuthorizationStage stage = new(clock: clock, requestAuthorizer: TrustedAuthorityFixture.Authorizer(clock, owner));
        ChatBotCommandSubmission submission = new(
            principal,
            new Generated.CommandSubmissionRequest
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FBC",
                CommandType = nameof(CorrectEmailProjectAssociation),
                Command = CorrectionCommand(sourceVersion: 2),
                RequestSchemaVersion = Generated.CommandSubmissionRequestRequestSchemaVersion.V1,
            },
            CorrelationId,
            null,
            origin);

        ChatBotAuthorizationResult result = await stage.AuthorizeAsync(
            submission,
            new ChatBotAuthenticatedActor("actor-alpha", principal, RequestContext: context),
            new ChatBotTenantBinding(Tenant),
            TestContext.Current.CancellationToken);

        result.IsAllowed.ShouldBeFalse();
    }

    private static GovernedOperationState CreateAssociatedState(out AssociationDecisionAudit confirmAudit)
    {
        EffectiveAssociationPolicy policy = EffectiveAssociationPolicy.DefaultM0;
        string policyDigest = AssociationRoutingAudit.PolicyFingerprint(policy);
        string digest = new('a', 64);

        AssociationEvidenceReference priorRef = new("ref:prior", "hash-project", "mailbox-metadata",
            nameof(AssociationSignalClass.ExplicitProjectIdentifier), "project-prior", "available", "metadata_only", "fresh")
        { RetentionClass = "collaboration_input" };
        AssociationEvidenceReference targetRef = new("ref:target", "hash-project-002", "mailbox-metadata",
            nameof(AssociationSignalClass.ExplicitProjectIdentifier), "project-target", "available", "metadata_only", "fresh")
        { RetentionClass = "collaboration_input" };

        AssociationCandidate[] candidates =
        [
            new(PriorProject, "Project One", 0.78, 1, [AssociationReasonCode.ExplicitProjectIdentifierMatched], [priorRef],
                [new AssociationConfidenceInput(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.78, "ref:prior", "hash-project")], true),
            new(TargetProject, "Project Two", 0.76, 2, [AssociationReasonCode.ExplicitProjectIdentifierMatched], [targetRef],
                [new AssociationConfidenceInput(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.76, "ref:target", "hash-project-002")], true),
        ];

        MailboxAssociationCandidatesGenerated generated = new(
            AssociationId, IntakeId, Tenant, "mailbox-001", "conv-001", "thread-001",
            candidates, [], LifecycleState.NeedsReview, 0.78, AssociationThresholdBand.Ambiguous,
            AssociationScoringOutcome.CandidatesGenerated, [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            policy.Thresholds.PolicyVersion, DeterministicAssociationScorer.CurrentKernelVersion,
            Now, "metadata_only", "collaboration_input", 1, "chatbot.association-decision-command.v1", CorrelationId,
            RoutingAudit: new AssociationRoutingAudit("01ARZ3NDEKTSV4RRFFQ69G5FB1", "01ARZ3NDEKTSV4RRFFQ69G5FB1",
                Tenant, "actor-alpha", "service", "worker", CorrelationId, 0, 1, digest, policyDigest,
                policy.RequiredEvidence, digest, "scored", false),
            Thresholds: policy.Thresholds);

        confirmAudit = new AssociationDecisionAudit(
            "01ARZ3NDEKTSV4RRFFQ69G5FB2", "actor-alpha", "human", "ui", CorrelationId,
            digest, AssociationDecisionSlot.ForRound(AssociationId, 1), 1,
            digest, digest, digest, digest, 1, policyDigest, Now, Now.AddMinutes(5),
            nameof(AssociateEmailToProject), "view-project", null, null, null, null);

        MailboxEmailAssociationConfirmed confirmed = new(
            AssociationId, IntakeId, Tenant, "actor-alpha", "human", "mailbox-001", "conv-001", "thread-001",
            AssociationDecisionKind.Associate, PriorProject, "Project One", [PriorProject],
            [priorRef], candidates[0].ConfidenceInputs, 0.78, AssociationThresholdBand.Ambiguous,
            [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            policy.Thresholds.PolicyVersion, DeterministicAssociationScorer.CurrentKernelVersion,
            Now, Now, AssociationCandidateView.MailboxSourceProvenance, "metadata_only", "collaboration_input",
            2, "chatbot.association-decision-command.v1", CorrelationId, "ui", null, "metadata_only",
            policy.Thresholds.PolicyVersion, confirmAudit, [candidates[0]]);

        GovernedOperationState state = new();
        state.Apply(generated);
        state.Apply(confirmed);
        return state;
    }

    private static GovernedOperationState CreateStateInLifecycle(LifecycleState targetState)
    {
        if (targetState == LifecycleState.Correcting)
        {
            GovernedOperationState associated = CreateAssociatedState(out _);
            CorrectEmailProjectAssociation correction = CorrectionCommand(sourceVersion: 2);
            DomainResult corrected = GovernedOperationAggregate.Handle(
                correction,
                associated,
                BoundCorrectionEnvelope("01ARZ3NDEKTSV4RRFFQ69G5FB7", correction, associated));
            associated.Apply(corrected.Events.Single().ShouldBeOfType<MailboxEmailAssociationCorrected>());
            return associated;
        }

        GovernedOperationState needsReview = new();
        EffectiveAssociationPolicy policy = EffectiveAssociationPolicy.DefaultM0;
        string digest = new('a', 64);
        AssociationEvidenceReference priorRef = new("ref:prior", "hash-project", "mailbox-metadata",
            nameof(AssociationSignalClass.ExplicitProjectIdentifier), "project-prior", "available", "metadata_only", "fresh")
        { RetentionClass = "collaboration_input" };
        AssociationCandidate candidate = new(PriorProject, "Project One", 0.78, 1, [AssociationReasonCode.ExplicitProjectIdentifierMatched], [priorRef],
            [new AssociationConfidenceInput(AssociationSignalClass.ExplicitProjectIdentifier, AssociationReasonCode.ExplicitProjectIdentifierMatched, 0.78, "ref:prior", "hash-project")], true);
        needsReview.Apply(new MailboxAssociationCandidatesGenerated(
            AssociationId, IntakeId, Tenant, "mailbox-001", "conv-001", "thread-001",
            [candidate], [], LifecycleState.NeedsReview, 0.78, AssociationThresholdBand.Ambiguous,
            AssociationScoringOutcome.CandidatesGenerated, [AssociationReasonCode.ExplicitProjectIdentifierMatched],
            policy.Thresholds.PolicyVersion, DeterministicAssociationScorer.CurrentKernelVersion,
            Now, "metadata_only", "collaboration_input", 1, "chatbot.association-decision-command.v1", CorrelationId,
            RoutingAudit: new AssociationRoutingAudit("01ARZ3NDEKTSV4RRFFQ69G5FB1", "01ARZ3NDEKTSV4RRFFQ69G5FB1",
                Tenant, "actor-alpha", "service", "worker", CorrelationId, 0, 1, digest, AssociationRoutingAudit.PolicyFingerprint(policy),
                policy.RequiredEvidence, digest, "scored", false),
            Thresholds: policy.Thresholds));

        if (targetState == LifecycleState.Rejected)
        {
            needsReview.Apply(new MailboxEmailAssociationRejected(
                AssociationId, IntakeId, Tenant, "actor-alpha", "human", "mailbox-001", "conv-001", "thread-001",
                AssociationDecisionKind.Reject, [PriorProject], [priorRef], 0.78,
                AssociationThresholdBand.Ambiguous, [AssociationReasonCode.ExplicitProjectIdentifierMatched],
                policy.Thresholds.PolicyVersion, DeterministicAssociationScorer.CurrentKernelVersion,
                Now, Now, AssociationCandidateView.MailboxSourceProvenance, "metadata_only", "collaboration_input",
                2, "chatbot.association-decision-command.v1", CorrelationId, "ui", null, "metadata_only",
                policy.Thresholds.PolicyVersion));
        }
        else if (targetState == LifecycleState.Deferred)
        {
            needsReview.Apply(new MailboxEmailAssociationDeferred(
                AssociationId, IntakeId, Tenant, "actor-alpha", "human", "mailbox-001", "conv-001", "thread-001",
                AssociationDecisionKind.Defer, [PriorProject], [priorRef], 0.78,
                AssociationThresholdBand.Ambiguous, [AssociationReasonCode.ExplicitProjectIdentifierMatched],
                policy.Thresholds.PolicyVersion, DeterministicAssociationScorer.CurrentKernelVersion,
                Now, Now, AssociationCandidateView.MailboxSourceProvenance, "metadata_only", "collaboration_input",
                2, "chatbot.association-decision-command.v1", CorrelationId, "ui", null, "metadata_only",
                policy.Thresholds.PolicyVersion));
        }

        return needsReview;
    }

    private static CorrectEmailProjectAssociation CorrectionCommand(long sourceVersion)
        => new(
            AssociationId,
            IntakeId,
            PriorProject,
            TargetProject,
            AssociationCorrectionKind.ProjectReassignment,
            "Wrong project selected from safe metadata.",
            AssociationId,
            "hash-project-002",
            sourceVersion,
            "chatbot.association-correction-command.v1")
        {
            DecisionSlotId = AssociationDecisionSlot.ForRound(AssociationId, sourceVersion),
            ExpectedRevision = sourceVersion,
        };

    private static CommandEnvelope BoundCorrectionEnvelope(
        string messageId,
        CorrectEmailProjectAssociation command,
        GovernedOperationState state)
    {
        AssociationDecisionInput input = AssociationDecisionInput.From(command);
        AssociationDecisionSourceSnapshot source = state.AssociationDecisionSource!;
        AssociationDecisionAudit audit = AssociationDecisionAudit.Create(
            input,
            source,
            messageId,
            "actor-alpha",
            "human",
            "ui",
            CorrelationId,
            new string('a', 64),
            new string('b', 64),
            Now,
            Now.AddMinutes(5));
        return UiEnvelope(messageId, nameof(CorrectEmailProjectAssociation)) with
        {
            Payload = JsonSerializer.SerializeToUtf8Bytes(audit.Bind(input, source, impactManifest:
                TestCorrectionImpactInventory.For(Tenant, command, messageId, CorrelationId, Now))),
        };
    }

    private static CommandEnvelope UiEnvelope(string messageId, string commandType)
        => new(
            messageId,
            Tenant,
            ChatBotEventStore.DomainName,
            AssociationId,
            commandType,
            [],
            CorrelationId,
            null,
            "actor-alpha",
            new Dictionary<string, string>
            {
                ["surfaceOrigin"] = "ui",
                ["actorType"] = "human",
                ["decidedAt"] = Now.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            });
}
