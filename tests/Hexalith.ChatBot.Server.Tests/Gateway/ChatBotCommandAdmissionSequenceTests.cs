using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Verifies ordered common admission stages and failure containment without accepted commit authority.</summary>
public sealed class ChatBotCommandAdmissionSequenceTests
{
    /// <summary>A refused first attempt never creates a historical receipt that a repeat can replay.</summary>
    [Fact]
    public async Task RepeatedRefusalShouldNotReserveIdentityOrCreateAPriorOutcome()
    {
        SyntheticAdmissionSequenceFixture fixture = new(nameof(RecordGovernedNote), ChatBotAdmissionProfile.CommandExecution);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            fixture.Calls.Clear();
            ChatBotGatewayResult result = await fixture.Gateway.SubmitAsync(fixture.Submission, TestContext.Current.CancellationToken);

            result.IsAccepted.ShouldBeFalse();
            var problem = result.Problem.ShouldNotBeNull();
            problem.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
            problem.Retryable.ShouldBeFalse();
            fixture.Calls.ShouldBe(["operation", "profile", "envelope", "atomic"]);
            fixture.Evidence.Context!.AdmissionEnvelope.ShouldNotBeNull().StateTransition.ShouldBe("Received->Proposed");
            fixture.AssertNoEffects();
        }
    }

    /// <summary>Proves applicable stage order, single invocation and envelope construction before atomic denial.</summary>
    [Theory]
    [InlineData(nameof(ExecuteLowRiskAIAssistance), (int)ChatBotAdmissionProfile.AiRead, "operation,classify,qualification,approval,profile,envelope,atomic")]
    [InlineData(nameof(ProposeAIAction), (int)ChatBotAdmissionProfile.AiEffect, "operation,classify,qualification,approval,profile,envelope,atomic")]
    [InlineData(nameof(DecideAiActionApproval), (int)ChatBotAdmissionProfile.AiEffect, "operation,approval,profile,envelope,atomic")]
    [InlineData(nameof(MarkAiActionProposalInvalidatedByCorrection), (int)ChatBotAdmissionProfile.AiEffect, "operation,approval,profile,envelope,atomic")]
    [InlineData(nameof(ExecuteApprovedOutboundDraft), (int)ChatBotAdmissionProfile.HumanEffect, "operation,approval,profile,envelope,atomic")]
    [InlineData(nameof(RecordGovernedNote), (int)ChatBotAdmissionProfile.CommandExecution, "operation,profile,envelope,atomic")]
    [InlineData(nameof(AssociateEmailToProject), (int)ChatBotAdmissionProfile.Workflow, "operation,profile,envelope,atomic")]
    public async Task CommonAdmissionShouldRunEachRequiredStageOnceBeforeTheUnavailableAtomicBoundary(
        string commandType, int profile, string expectedCalls)
    {
        ArgumentNullException.ThrowIfNull(expectedCalls);
        SyntheticAdmissionSequenceFixture fixture = new(commandType, (ChatBotAdmissionProfile)profile);
        bool association = commandType == nameof(AssociateEmailToProject);
        if (association)
        {
            fixture.Submission.Request.Command = new AssociateEmailToProject(
                "01ARZ3NDEKTSV4RRFFQ69G5FAB", "01ARZ3NDEKTSV4RRFFQ69G5FAC", "project-alpha", AssociationDecisionKind.Associate,
                null, "synthetic-candidate-evidence", 7, "chatbot.association-decision-command.v1")
            {
                ExpectedRevision = 7,
                DecisionSlotId = Contracts.Identities.AssociationDecisionSlot.ForRound("01ARZ3NDEKTSV4RRFFQ69G5FAB", 7),
            };
            ((System.Security.Claims.ClaimsIdentity)fixture.Submission.Principal.Identity!).AddClaim(new("eventstore:surface", "ui"));
        }

        var submission = association ? fixture.Submission with { Origin = ChatBotSurfaceOrigin.Ui } : fixture.Submission;
        ChatBotGatewayResult result = await fixture.Gateway.SubmitAsync(submission, TestContext.Current.CancellationToken);

        result.Problem!.Code.ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
        fixture.Calls.ShouldBe(expectedCalls.Split(','));
        fixture.Evidence.Context!.AdmissionEnvelope.ShouldNotBeNull().StateTransition
            .ShouldBe(association ? "NeedsReview->Associated" : "Received->Proposed");
        fixture.AssertNoEffects();
    }

    /// <summary>Proves operation, qualification and profile failures prevent later calls and all mutation bookkeeping.</summary>
    [Theory]
    [InlineData(nameof(ExecuteLowRiskAIAssistance), (int)ChatBotAdmissionProfile.AiRead, "operation", "operation")]
    [InlineData(nameof(ProposeAIAction), (int)ChatBotAdmissionProfile.AiEffect, "operation", "operation")]
    [InlineData(nameof(ExecuteApprovedOutboundDraft), (int)ChatBotAdmissionProfile.HumanEffect, "operation", "operation")]
    [InlineData(nameof(RecordGovernedNote), (int)ChatBotAdmissionProfile.CommandExecution, "operation", "operation")]
    [InlineData(nameof(ExecuteLowRiskAIAssistance), (int)ChatBotAdmissionProfile.AiRead, "profile", "operation,classify,qualification,approval,profile")]
    [InlineData(nameof(ProposeAIAction), (int)ChatBotAdmissionProfile.AiEffect, "profile", "operation,classify,qualification,approval,profile")]
    [InlineData(nameof(ExecuteApprovedOutboundDraft), (int)ChatBotAdmissionProfile.HumanEffect, "profile", "operation,approval,profile")]
    [InlineData(nameof(RecordGovernedNote), (int)ChatBotAdmissionProfile.CommandExecution, "profile", "operation,profile")]
    [InlineData(nameof(ExecuteLowRiskAIAssistance), (int)ChatBotAdmissionProfile.AiRead, "qualification", "operation,classify,qualification")]
    [InlineData(nameof(ProposeAIAction), (int)ChatBotAdmissionProfile.AiEffect, "qualification", "operation,classify,qualification")]
    public async Task CommonAdmissionFailureShouldStopBeforeLaterStagesEnvelopeOrReservation(
        string commandType, int profile, string failure, string expectedCalls)
    {
        ArgumentNullException.ThrowIfNull(expectedCalls);
        SyntheticAdmissionSequenceFixture fixture = new(commandType, (ChatBotAdmissionProfile)profile, failure);

        ChatBotGatewayResult result = await fixture.Gateway.SubmitAsync(fixture.Submission, TestContext.Current.CancellationToken);

        result.Problem!.Code.ShouldBe(failure == "qualification" ? ChatBotMessageCodes.ClassifierIndeterminate : ChatBotMessageCodes.CommandContractInvalid);
        fixture.Calls.ShouldBe(expectedCalls.Split(','));
        fixture.Evidence.Context!.AdmissionEnvelope.ShouldBeNull();
        fixture.AssertNoEffects();
    }
}
