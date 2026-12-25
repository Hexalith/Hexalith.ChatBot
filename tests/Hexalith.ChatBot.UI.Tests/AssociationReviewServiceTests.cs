using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.Services;
using Hexalith.ChatBot.UI.State.AssociationReview;

using Shouldly;

using Commands = Hexalith.ChatBot.Contracts.Commands;
using IChatBotCommand = Hexalith.ChatBot.Contracts.Commands.IChatBotCommand;
using ChatBotSurfaceOrigin = Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigin;

namespace Hexalith.ChatBot.UI.Tests;

public sealed class AssociationReviewServiceTests
{
    [Fact]
    public async Task ServiceShouldReadRoutingStatusThroughClientAndMapAuthorizedMetadataOnlyCandidates()
    {
        FakeChatBotClient client = new();
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());

        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        client.LastAssociationId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAZ");
        review.LifecycleState.ShouldBe("NeedsReview");
        review.ThresholdBand.ShouldBe("ambiguous");
        review.Candidates.ShouldHaveSingleItem().Evidence.ShouldHaveSingleItem().State.ShouldBe(ChatBotEvidenceState.Available);
        review.DisabledActionReasonCodes.ShouldBeEmpty();
        review.NextActionReasonCodes.ShouldContain("association_ambiguous_routed");
        review.Candidates.Single().DisplayLabel.ShouldBe("Authorized candidate");
    }

    /// <summary>Progress belongs to an authorized human correction read and is detached from the transport DTO.</summary>
    [Theory]
    [InlineData(LifecycleState.CorrectionDelayed, MailboxAssociationContextState.Current, true)]
    [InlineData(LifecycleState.Correcting, MailboxAssociationContextState.Stale, false)]
    [InlineData(LifecycleState.Corrected, MailboxAssociationContextState.Unavailable, false)]
    [InlineData(LifecycleState.Corrected, null, false)]
    [InlineData(LifecycleState.Associated, MailboxAssociationContextState.Current, false)]
    public async Task CorrectionProgressRequiresCurrentCorrectionContextAsync(
        LifecycleState lifecycle, MailboxAssociationContextState? context, bool visible)
    {
        const string operation = "01ARZ3NDEKTSV4RRFFQ69G5FCM";
        DateTimeOffset start = new(2026, 12, 19, 10, 15, 0, TimeSpan.Zero);
        AssociationCorrectionProgress progress = new()
        {
            SourceVersion = 3,
            StartedAtUtc = start,
            Items = [new()
            {
                ItemId = new string('a', 64), Kind = "sent-mail", Owner = "Mailbox", SourceVersion = 4,
                RequiredOutcome = "disposition", State = "failed",
                Attempts = [new() { Revision = 5, Outcome = "failed", OldSourceVersion = 4, NewSourceVersion = 4,
                    StartedAtUtc = start, CompletedAtUtc = start.AddMinutes(2) }],
            }],
            Incidents = [new()
            {
                IncidentId = new string('b', 64), Revision = 6, Severity = "P2", DelayedAtUtc = start.AddMinutes(11),
                ResponsibleOwnerRole = "operations", SafeNextAction = "escalate-to-operations",
            }],
        };
        AssociationReviewService service = new(new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                status.LifecycleState = lifecycle;
                status.MailboxAssociationContext = context is null ? null : new() { State = context.Value };
                status.OperationId = operation;
                status.CorrectionProgress = progress;
            },
        }, AssociationReviewTestText.Create());

        var review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);
        progress.Items.Single().Attempts.Clear();
        progress.Items.Clear();
        progress.Incidents.Clear();
        review.CanCorrect.ShouldBeFalse();
        if (visible)
        {
            review.CorrectionOperationId.ShouldBe(operation);
            var snapshot = review.CorrectionProgress.ShouldNotBeNull();
            snapshot.Items.Single().Attempts.Single().Outcome.ShouldBe("failed");
            snapshot.Incidents.Single().Severity.ShouldBe("P2");
        }
        else
        {
            review.CorrectionOperationId.ShouldBeNull();
            review.CorrectionProgress.ShouldBeNull();
        }
    }

    /// <summary>Malformed identifiers must never render or turn a partial owner list into an apparent success.</summary>
    [Theory]
    [InlineData("item")]
    [InlineData("incident")]
    [InlineData("operation")]
    [InlineData("correlation")]
    public async Task CorrectionProgressRejectsRawIdentifiersAsync(string field)
    {
        const string privateReference = "owner@example.test";
        AssociationReviewService service = new(new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                status.LifecycleState = LifecycleState.CorrectionDelayed;
                status.MailboxAssociationContext = new() { State = MailboxAssociationContextState.Current };
                status.OperationId = field == "operation" ? privateReference : "01ARZ3NDEKTSV4RRFFQ69G5FCM";
                if (field == "correlation") { status.CorrelationId = privateReference; }
                status.CorrectionProgress = new()
                {
                    Items = [new() { ItemId = field == "item" ? privateReference : new string('a', 64) }],
                    Incidents = [new() { IncidentId = field == "incident" ? privateReference : new string('b', 64) }],
                };
            },
        }, AssociationReviewTestText.Create());

        InvalidDataException failure = await Should.ThrowAsync<InvalidDataException>(() =>
            service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken));
        failure.Message.ShouldNotContain(privateReference);
    }

    private static AssociationLearnedSignalProvenance LearnedProvenance(string? targetProjectId)
        => new()
        {
            DatasetVersion = "association-learned.dataset.m1.v1",
            SourceCorrectionId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ:correction:3",
            SourceAssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ",
            TargetProjectId = targetProjectId,
            PolicySnapshotVersion = "policy-m1-v1",
            AuthorizationEvidenceRef = "correction-decision:01ARZ3NDEKTSV4RRFFQ69G5FB1",
            FeatureKind = "conversation-thread-correction",
            FeatureKey = "thread-001",
            WeightClass = "bounded-m1-candidate",
            RawWeight = 0.20,
            AppliedContribution = 0.15,
            CalibrationRunReference = "eval-run-m1-2026-06",
            RedactionState = AssociationLearnedSignalProvenanceRedactionState.Metadata_only,
            ReasonCode = AssociationReasonCode.CorrectionLearnedSignalApplied,
            RecordedAtUtc = new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero),
            ExpiresAtUtc = new DateTimeOffset(2026, 6, 30, 9, 0, 0, TimeSpan.Zero),
        };

    [Fact]
    public async Task ServicesShouldMapLearnedSignalEvaluationsAndCandidateLearnedProvenance()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        AssociationLearnedSignalProvenance learnedProvenance = LearnedProvenance(null);
        FakeChatBotClient client = new()
        {
            ConfigureAssociationRead = status =>
            {
                status.LearnedSignalEvaluations = [learnedProvenance];
                status.Candidates.Single().ConfidenceInputs = [CorrectionInput(learnedProvenance)];
            },
        };
        AssociationReviewService reviewService = new(client, AssociationReviewTestText.Create());
        ProjectConversationService conversationService = new(client);

        AssociationReviewModel review = await reviewService.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", token);
        AssociationLearnedSignalModel reviewLearned = review.LearnedSignalEvaluations.ShouldHaveSingleItem();
        reviewLearned.DatasetVersion.ShouldBe("association-learned.dataset.m1.v1");
        reviewLearned.SourceCorrectionId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAZ:correction:3");
        reviewLearned.AppliedContribution.ShouldBe(0.15);
        reviewLearned.CalibrationRunReference.ShouldBe("eval-run-m1-2026-06");
        reviewLearned.ReasonCode.ShouldBe("correction-learned-signal-applied");

        AssociationLearnedSignalModel candidateLearned = review.Candidates.ShouldHaveSingleItem().LearnedSignals.ShouldHaveSingleItem();
        candidateLearned.ShouldBe(reviewLearned);

        Hexalith.ChatBot.UI.State.ProjectConversation.ProjectAssociationWhyPanelModel whyPanel = await conversationService
            .GetAssociationWhyPanelAsync("01ARZ3NDEKTSV4RRFFQ69G5FBB", "01ARZ3NDEKTSV4RRFFQ69G5FAZ", token);
        whyPanel.LearnedSignalEvaluations.ShouldHaveSingleItem().ShouldBe(reviewLearned);
    }

    /// <summary>After confirmation only the current Project's retained confidence inputs explain the decision.</summary>
    [Fact]
    public async Task ConfirmedWhyPanelUsesOnlyCurrentCandidateLearnedProvenanceAsync()
    {
        const string currentProject = "01ARZ3NDEKTSV4RRFFQ69G5FBB";
        const string otherProject = "01ARZ3NDEKTSV4RRFFQ69G5FBC";
        const string associationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
        AssociationLearnedSignalProvenance current = LearnedProvenance(currentProject);
        current.AppliedContribution = 0.0004;
        AssociationLearnedSignalProvenance other = LearnedProvenance(otherProject);
        other.SourceCorrectionId = "01ARZ3NDEKTSV4RRFFQ69G5FAX:correction:4";
        FakeChatBotClient client = new()
        {
            ConfigureAssociationRead = status =>
            {
                status.LifecycleState = LifecycleState.Associated;
                status.CurrentProjectId = currentProject;
                status.LearnedSignalEvaluations = [];
                status.Candidates.Single().ConfidenceInputs = [CorrectionInput(current), CorrectionInput(other)];
                status.Candidates.Add(new()
                {
                    ProjectId = otherProject,
                    Rank = 2,
                    EvidenceRefs = [],
                    ReasonCodes = [other.ReasonCode],
                    ConfidenceInputs = [CorrectionInput(other)],
                });
            },
        };
        ProjectConversationService service = new(client);
        var panel = await service.GetAssociationWhyPanelAsync(currentProject, associationId, TestContext.Current.CancellationToken);
        AssociationLearnedSignalModel retained = panel.LearnedSignalEvaluations.ShouldHaveSingleItem();
        retained.SourceCorrectionId.ShouldBe(current.SourceCorrectionId);
        retained.AppliedContribution.ShouldBe(current.AppliedContribution);
        retained.CalibrationRunReference.ShouldBe(current.CalibrationRunReference);

        var otherPanel = await service.GetAssociationWhyPanelAsync(otherProject, associationId, TestContext.Current.CancellationToken);
        otherPanel.LearnedSignalEvaluations.ShouldBeEmpty();
    }

    private static AssociationConfidenceInput CorrectionInput(AssociationLearnedSignalProvenance signal)
        => new()
        {
            SignalClass = AssociationSignalClass.Correction,
            ReasonCode = signal.ReasonCode,
            Weight = signal.AppliedContribution,
            EvidenceReference = $"correction-learned:{signal.SourceCorrectionId}",
            EvidenceFingerprint = "fp-learned-1",
            LearnedProvenance = signal,
        };

    [Fact]
    public async Task ServiceShouldSubmitChooseCandidateThroughClientAndRefreshRoutingStatus()
    {
        FakeChatBotClient client = new();
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        AssociationDecisionSubmitResult result = await service.SubmitDecisionAsync(
            review,
            "choose-candidate",
            review.Candidates.Single().ProjectId,
            " Safe note ",
            TestContext.Current.CancellationToken);

        client.SubmitCount.ShouldBe(1);
        client.SubmittedCommand.ShouldBeOfType<Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject>()
            .CandidateEvidenceFingerprint.ShouldBe("fingerprint-1");
        client.SubmittedOrigin.ShouldBe(ChatBotSurfaceOrigin.Ui);
        result.CommandId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAC");
        result.Review.AssociationId.ShouldBe(review.AssociationId);
        client.RoutingReadCount.ShouldBe(2);
    }

    [Fact]
    public async Task TimeoutOnRefreshCannotReopenAnAcceptedReview()
    {
        FakeChatBotClient client = new() { TimeoutAfterAcceptance = true };
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        var token = TestContext.Current.CancellationToken;
        var review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", token);
        var result = await service.SubmitDecisionAsync(review, "choose-candidate", review.Candidates.Single().ProjectId, null, token);
        var state = new AssociationReviewState(false, true, review, review.Candidates.Single().ProjectId, "draft", "", null, null);
        var accepted = AssociationReviewReducers.ReduceSubmitted(state, new(result));
        accepted.LastAcceptedOperation.ShouldNotBeNull().CommandId.ShouldBe(result.CommandId);
        accepted.Review.ShouldBeNull();
        accepted.AwaitingProjection.ShouldNotBeNull().Revision.ShouldBe(review.ExpectedRevision);
        client.RoutingReadCount.ShouldBe(2);
        client.SubmitCount.ShouldBe(1);
    }

    /// <summary>Direct service calls must honor the same state and authority gates as the visible actions.</summary>
    [Theory]
    [InlineData("Received", "mark-needs-review")]
    [InlineData("NeedsReview", "mark-needs-review")]
    [InlineData("Deferred", "choose-candidate")]
    [InlineData("Deferred", "reject-all")]
    [InlineData("Deferred", "defer")]
    [InlineData("Deferred", "resume")]
    [InlineData("NeedsReview", "skip")]
    [InlineData("NeedsReview", "resume")]
    [InlineData("Skipped", "choose-candidate")]
    [InlineData("Rejected", "annotate")]
    public async Task InvalidActionShouldNeverSubmit(string lifecycle, string code)
    {
        FakeChatBotClient client = new();
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        var token = TestContext.Current.CancellationToken;
        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", token);
        review = review with { LifecycleState = lifecycle, DecisionEvidenceFingerprint = "source" };
        var inputs = new AssociationDecisionInputs("duplicate", "reviewer", "2099-12-24 13:15", "proof");
        var refusal = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(review, code, review.Candidates.Single().ProjectId, null, inputs, token));
        refusal.Message.ShouldBe(lifecycle == "Deferred" && code == "resume" ? "awaiting-other-actor" : "terminal-state");
        client.SubmitCount.ShouldBe(0);
    }

    /// <summary>Review retries preserve the operation slot and carry the selected candidate's exact fingerprint.</summary>
    [Fact]
    public async Task RetryShouldUseTheSameSlotAndNeverUseTheSourceDigestForConfirmation()
    {
        FakeChatBotClient client = new();
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        var token = TestContext.Current.CancellationToken;
        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", token);
        const string project = "01ARZ3NDEKTSV4RRFFQ69G5FBC";
        var first = review.Candidates.Single();
        var second = first with
        {
            Rank = 2,
            ProjectId = project,
            DisplayLabel = "Second project",
            Evidence = [first.Evidence.Single() with { Fingerprint = "fingerprint-2" }],
        };
        review = review with { DecisionEvidenceFingerprint = "source", Candidates = [first, second] };
        await service.SubmitDecisionAsync(review, "choose-candidate", project, null, token);
        await service.SubmitDecisionAsync(review, "choose-candidate", project, null, token);
        client.SubmitCount.ShouldBe(2);
        client.Submissions.Count.ShouldBe(2);
        foreach (var submission in client.Submissions)
        {
            var command = submission.ShouldBeOfType<Commands.AssociateEmailToProject>();
            command.ProjectId.ShouldBe(project);
            command.CandidateEvidenceFingerprint.ShouldBe("fingerprint-2");
            command.ExpectedRevision.ShouldBe(review.SourceVersion);
            command.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(review.AssociationId, review.SourceVersion));
        }
        client.Submissions[1].ShouldBe(client.Submissions[0]);
    }

    /// <summary>A fresh signal cannot compensate for missing or stale required evidence.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectedIncompleteOrMixedEvidenceIsRefused(bool mixed)
    {
        FakeChatBotClient client = new()
        {
            ConfigureAssociationRead = status =>
            {
                status.DecisionEvidenceFingerprint = "source";
                var selected = status.Candidates.Single();
                selected.RequiredEvidenceComplete = mixed;
                selected.EvidenceRefs.Single().FreshnessState = AssociationEvidenceReferenceFreshnessState.Fresh;
                if (mixed)
                {
                    selected.EvidenceRefs.Add(new()
                    {
                        EvidenceReference = "another-signal",
                        EvidenceFingerprint = "fingerprint-2",
                        EvidenceKind = "thread",
                        FreshnessState = AssociationEvidenceReferenceFreshnessState.Stale,
                    });
                }
            },
        };
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        var token = TestContext.Current.CancellationToken;
        var review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", token);
        var candidate = review.Candidates.Single();
        candidate.Evidence.First().State.ShouldBe(ChatBotEvidenceState.Available);
        if (mixed) { candidate.Evidence.Last().State.ShouldBe(ChatBotEvidenceState.Unavailable); }
        var failure = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(review, "choose-candidate", candidate.ProjectId, null, token));
        failure.Message.ShouldBe("stale-evidence");
        client.SubmitCount.ShouldBe(0);
    }

    /// <summary>Independent sessions contend for one slot even when they submit different decisions.</summary>
    [Fact]
    public async Task IndependentReviewersShareOneSlotPerAssociationRevision()
    {
        const string associationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
        FakeChatBotClient first = new();
        FakeChatBotClient second = new();
        AssociationReviewService alice = new(first, AssociationReviewTestText.Create());
        AssociationReviewService bob = new(second, AssociationReviewTestText.Create());
        var token = TestContext.Current.CancellationToken;
        AssociationReviewModel aliceReview = await alice.GetAssociationReviewAsync(associationId, token);
        AssociationReviewModel bobReview = await bob.GetAssociationReviewAsync(associationId, token);
        await alice.SubmitDecisionAsync(aliceReview, "choose-candidate", aliceReview.Candidates.Single().ProjectId, null, token);
        await bob.SubmitDecisionAsync(bobReview, "reject-all", null, null, new AssociationDecisionInputs("no-match"), token);
        var confirm = first.SubmittedCommand.ShouldBeOfType<Commands.AssociateEmailToProject>();
        var reject = second.SubmittedCommand.ShouldBeOfType<Commands.RejectEmailProjectAssociation>();
        confirm.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(associationId, aliceReview.SourceVersion));
        reject.DecisionSlotId.ShouldBe(confirm.DecisionSlotId);
        (bobReview with { SourceVersion = 3 }).DecisionSlotId.ShouldNotBe(confirm.DecisionSlotId);
    }

    /// <summary>Reasons, proof and note references are independent of candidate selection.</summary>
    [Fact]
    public async Task NonAttachmentActionsShouldCarryOnlyTheirRequiredInputs()
    {
        FakeChatBotClient client = new();
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        var token = TestContext.Current.CancellationToken;
        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", token);
        review = review with { DecisionEvidenceFingerprint = "source", Candidates = [], Evidence = [] };
        await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(review, "reject-all", null, "note alone", token));
        await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(review, "defer", null, null, new AssociationDecisionInputs("pending"), token));
        client.SubmitCount.ShouldBe(0);

        await service.SubmitDecisionAsync(review, "reject-all", null, "optional", new AssociationDecisionInputs("no-match"), token);
        var reject = client.SubmittedCommand.ShouldBeOfType<Commands.RejectEmailProjectAssociation>();
        reject.Reason.ShouldBe("no-match");
        reject.DecisionNote.ShouldBe("optional");
        reject.CandidateEvidenceFingerprint.ShouldBe("source");

        AssociationReviewModel received = review with { LifecycleState = "Received" };
        await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(received, "skip", null, null, new AssociationDecisionInputs("unknown", Reference: "proof"), token));
        await service.SubmitDecisionAsync(received, "skip", null, null, new AssociationDecisionInputs("duplicate", Reference: "proof"), token);
        var skip = client.SubmittedCommand.ShouldBeOfType<Commands.SkipEmailAssociation>();
        skip.EvidenceReference.ShouldBe("proof");
        skip.Reason.ShouldBe("duplicate");
        skip.ExpectedRevision.ShouldBe(0);
        skip.SourceVersion.ShouldBe(received.SourceVersion);
        skip.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(received.AssociationId, 0));
        skip.DecisionSlotId.ShouldNotBe(reject.DecisionSlotId);

        AssociationReviewModel rejected = review with
        {
            LifecycleState = "Rejected",
            DecisionEnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            DisabledActionReasonCodes = ["terminal-state"],
        };
        await service.SubmitDecisionAsync(rejected, "annotate", null, null, new AssociationDecisionInputs(Reference: "note-ref"), token);
        var note = client.SubmittedCommand.ShouldBeOfType<Commands.AddWorkflowResolutionAnnotation>();
        note.EnvelopeId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FAW");
        note.NoteReference.ShouldBe("note-ref");
        note.ExpectedRevision.ShouldBe(review.SourceVersion);
    }

    [Fact]
    public async Task ServiceShouldSubmitCorrectionThroughClientAndRefreshRoutingStatus()
    {
        FakeChatBotClient client = new()
        {
            ConfigureAssociationRead = status =>
            {
                if (status.LifecycleState != LifecycleState.Corrected)
                {
                    status.LifecycleState = LifecycleState.Associated;
                    status.CurrentProjectId = "01ARZ3NDEKTSV4RRFFQ69G5FB9";
                    status.PriorProjectId = null;
                    status.CorrectionTargetProjectIds = ["01ARZ3NDEKTSV4RRFFQ69G5FBC"];
                    status.DecisionEvidenceFingerprint = "current-source-digest";
                    status.MailboxAssociationContext = new() { State = MailboxAssociationContextState.Current };
                }
            },
        };
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        AssociationCorrectionSubmitResult result = await service.SubmitCorrectionAsync(
            review,
            "01ARZ3NDEKTSV4RRFFQ69G5FBC",
            " Safe correction rationale ",
            TestContext.Current.CancellationToken);

        client.SubmitCount.ShouldBe(1);
        Hexalith.ChatBot.Contracts.Commands.CorrectEmailProjectAssociation command = client.SubmittedCommand
            .ShouldBeOfType<Hexalith.ChatBot.Contracts.Commands.CorrectEmailProjectAssociation>();
        command.CandidateEvidenceFingerprint.ShouldBe("current-source-digest");
        command.PriorProjectId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FB9");
        command.TargetProjectId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FBC");
        command.CorrectionKind.ShouldBe(Hexalith.ChatBot.Contracts.Enums.AssociationCorrectionKind.ProjectReassignment);
        command.CorrectionRationale.ShouldBe("Safe correction rationale");
        client.SubmittedOrigin.ShouldBe(ChatBotSurfaceOrigin.Ui);
        result.Review.LifecycleState.ShouldBe("Corrected");
        result.Review.CorrectedProjectId.ShouldBe("01ARZ3NDEKTSV4RRFFQ69G5FBC");
        client.RoutingReadCount.ShouldBe(2);
    }

    [Fact]
    public async Task ServiceShouldPreserveNoAuthorizedCandidatesAsVisibleReviewState()
    {
        FakeChatBotClient client = new() { ReturnEmptyCandidates = true };
        AssociationReviewModel review = await new AssociationReviewService(client, AssociationReviewTestText.Create())
            .GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        review.HasAuthorizedCandidates.ShouldBeFalse();
        review.DisabledActionReasonCodes.ShouldContain("candidate-required");
        review.ReasonCodes.ShouldContain("no-authorized-candidate");
    }

    [Fact]
    public async Task ServiceShouldClassifyRestrictedEvidenceUsingServerLabels()
    {
        FakeChatBotClient client = new() { ReturnRestrictedEvidence = true };
        AssociationReviewModel review = await new AssociationReviewService(client, AssociationReviewTestText.Create())
            .GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        AssociationEvidenceModel evidence = review.Candidates.Single().Evidence.Single();
        evidence.State.ShouldBe(ChatBotEvidenceState.Redacted);
        evidence.UnavailableReason.ShouldBe("Evidence restricted");
    }

    [Theory]
    [InlineData("unauthorized")]
    [InlineData("restricted")]
    [InlineData("suppressed")]
    [InlineData("redacted")]
    [InlineData("unavailable")]
    [InlineData("expired")]
    [InlineData("stale")]
    public async Task AvailableEvidenceNamesShouldNotOverrideServerLabels(string word)
    {
        foreach (bool omitLabels in new[] { false, true })
        {
            FakeChatBotClient client = new()
            {
                EvidenceOverride = new AssociationEvidenceReference
                {
                    EvidenceReference = $"project-{word}-reference",
                    EvidenceKind = $"{word}-signal",
                    EvidenceFingerprint = "fingerprint-1",
                    VisibilityState = omitLabels ? null : AssociationEvidenceReferenceVisibilityState.Available,
                    RedactionState = omitLabels ? null : AssociationEvidenceReferenceRedactionState.Metadata_only,
                    FreshnessState = omitLabels ? null : AssociationEvidenceReferenceFreshnessState.Fresh,
                },
            };
            AssociationReviewService service = new(client, AssociationReviewTestText.Create());
            AssociationReviewModel review = await service.GetAssociationReviewAsync("association-001", TestContext.Current.CancellationToken);

            review.Evidence.Single().State.ShouldBe(ChatBotEvidenceState.Available);
            review.Candidates.Single().Evidence.Single().State.ShouldBe(ChatBotEvidenceState.Available);
            await service.SubmitDecisionAsync(review, "choose-candidate", review.Candidates.Single().ProjectId, null, TestContext.Current.CancellationToken);
            client.SubmittedCommand.ShouldBeOfType<Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject>()
                .CandidateEvidenceFingerprint.ShouldBe("fingerprint-1");
        }
    }

    [Theory]
    [InlineData("visibility", 1, ChatBotEvidenceState.Redacted)]
    [InlineData("visibility", 2, ChatBotEvidenceState.Unavailable)]
    [InlineData("visibility", 999, ChatBotEvidenceState.Unavailable)]
    [InlineData("redaction", 1, ChatBotEvidenceState.Redacted)]
    [InlineData("redaction", 2, ChatBotEvidenceState.Unavailable)]
    [InlineData("redaction", 999, ChatBotEvidenceState.Unavailable)]
    [InlineData("freshness", 1, ChatBotEvidenceState.Unavailable)]
    [InlineData("freshness", 2, ChatBotEvidenceState.Unavailable)]
    [InlineData("freshness", 3, ChatBotEvidenceState.Unavailable)]
    [InlineData("freshness", 999, ChatBotEvidenceState.Unavailable)]
    public async Task StructuredRestrictionShouldWithholdNeutralNamedEvidence(string label, int value, ChatBotEvidenceState expected)
    {
        AssociationEvidenceReference evidence = new()
        {
            EvidenceReference = "neutral-reference",
            EvidenceKind = "subject-signal",
            EvidenceFingerprint = "fingerprint-1",
        };
        switch (label)
        {
            case "visibility": evidence.VisibilityState = (AssociationEvidenceReferenceVisibilityState)value; break;
            case "redaction": evidence.RedactionState = (AssociationEvidenceReferenceRedactionState)value; break;
            case "freshness": evidence.FreshnessState = (AssociationEvidenceReferenceFreshnessState)value; break;
        }

        FakeChatBotClient client = new() { EvidenceOverride = evidence };
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync("association-001", TestContext.Current.CancellationToken);

        review.Evidence.Single().State.ShouldBe(expected);
        review.Candidates.Single().Evidence.Single().State.ShouldBe(expected);
        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(review, "choose-candidate", review.Candidates.Single().ProjectId, null, TestContext.Current.CancellationToken));
        failure.Message.ShouldBe(label == "freshness" && value == (int)AssociationEvidenceReferenceFreshnessState.Expired
            ? "evidence-expired"
            : "stale-evidence");
        client.SubmitCount.ShouldBe(0);
    }

    [Fact]
    public async Task ServiceShouldHonorServerRedactionStateEvenWhenEvidenceTextHasNoRestrictionKeyword()
    {
        FakeChatBotClient client = new() { ReturnStructurallyRedactedEvidence = true };
        AssociationReviewModel review = await new AssociationReviewService(client, AssociationReviewTestText.Create())
            .GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        AssociationEvidenceModel evidence = review.Candidates.Single().Evidence.Single();
        evidence.State.ShouldBe(ChatBotEvidenceState.Redacted);
    }

    /// <summary>
    /// The prior project is an assertion written into the audit trail. When the server supplies none, the
    /// correction must fail closed rather than nominate an arbitrary non-target candidate.
    /// </summary>
    [Fact]
    public async Task ServiceShouldRefuseToInventThePriorProjectWhenTheServerSuppliesNone()
    {
        FakeChatBotClient client = new() { OmitPriorProjectId = true };
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitCorrectionAsync(review, "01ARZ3NDEKTSV4RRFFQ69G5FBC", null, TestContext.Current.CancellationToken));

        failure.Message.ShouldBe("correction-source-required");
        client.SubmitCount.ShouldBe(0);
    }

    /// <summary>
    /// The fingerprint binds the decision to the evidence it was made on, so a candidate whose evidence is
    /// restricted must not borrow another candidate's fingerprint.
    /// </summary>
    [Fact]
    public async Task ServiceShouldFailClosedRatherThanSignADecisionWithUnusableEvidence()
    {
        FakeChatBotClient client = new() { ReturnRestrictedEvidence = true };
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(review, "choose-candidate", review.Candidates.Single().ProjectId, null, TestContext.Current.CancellationToken));

        failure.Message.ShouldBe("stale-evidence");
        client.SubmitCount.ShouldBe(0);
    }

    /// <summary>A multi-line note is evidence; normalization must not reflow it onto one line.</summary>
    [Fact]
    public async Task ServiceShouldPreserveTheReviewersLineBreaksInADecisionNote()
    {
        FakeChatBotClient client = new();
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        await service.SubmitDecisionAsync(
            review,
            "choose-candidate",
            review.Candidates.Single().ProjectId,
            "First   line\nSecond line",
            TestContext.Current.CancellationToken);

        client.SubmittedCommand.ShouldBeOfType<Hexalith.ChatBot.Contracts.Commands.AssociateEmailToProject>()
            .DecisionNote.ShouldBe("First line\nSecond line");
    }

    [Theory]
    [InlineData("SECRET")]
    [InlineData("Bearer\ncredential")]
    [InlineData("raw-body")]
    [InlineData("provider  payload")]
    [InlineData("sender@example.org")]
    [InlineData("/home/reviewer")]
    [InlineData(@"C:\data")]
    [InlineData("hidden\u0001character")]
    public async Task InvalidDecisionNotesNeverReachSubmission(string note)
    {
        FakeChatBotClient client = new();
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        var token = TestContext.Current.CancellationToken;
        var review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", token);
        var failure = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(review, "choose-candidate", review.Candidates.Single().ProjectId, note, token));
        failure.Message.ShouldBe("association-review-note-invalid");
        client.SubmitCount.ShouldBe(0);
    }

    [Fact]
    public async Task ServiceShouldRejectANoteBeyondTheDocumentedCap()
    {
        FakeChatBotClient client = new();
        AssociationReviewService service = new(client, AssociationReviewTestText.Create());
        AssociationReviewModel review = await service.GetAssociationReviewAsync("01ARZ3NDEKTSV4RRFFQ69G5FAZ", TestContext.Current.CancellationToken);

        InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(() =>
            service.SubmitDecisionAsync(
                review,
                "choose-candidate",
                review.Candidates.Single().ProjectId,
                new string('x', AssociationReviewService.MaximumNoteLength + 1),
                TestContext.Current.CancellationToken));

        failure.Message.ShouldBe("association-review-note-too-long");
    }

    private sealed class FakeChatBotClient : IChatBotClient
    {
        public string? LastAssociationId { get; private set; }

        public int RoutingReadCount { get; private set; }

        public int SubmitCount { get; private set; }

        public List<IChatBotCommand> Submissions { get; } = [];

        public IChatBotCommand? SubmittedCommand => Submissions.LastOrDefault();

        public ChatBotSurfaceOrigin SubmittedOrigin { get; private set; }

        public Action<AssociationRoutingStatus>? ConfigureAssociationRead { get; init; }

        public bool ReturnEmptyCandidates { get; init; }

        public bool TimeoutAfterAcceptance { get; init; }

        public bool ReturnRestrictedEvidence { get; init; }

        public AssociationEvidenceReference? EvidenceOverride { get; init; }

        public bool ReturnStructurallyRedactedEvidence { get; init; }

        public bool ReturnCorrectedAssociation { get; set; }

        public bool OmitPriorProjectId { get; init; }

        public Task<CommandSubmissionResponse> SubmitWithCommandIdAsync(
            IChatBotCommand command, string commandId, string? correlationId = null, string? taskId = null,
            ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api, CancellationToken cancellationToken = default)
            => SubmitAsync(command, correlationId, taskId, origin, cancellationToken);

        public Task<CommandSubmissionResponse> SubmitAsync(
            IChatBotCommand command,
            string? correlationId = null,
            string? taskId = null,
            ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
            CancellationToken cancellationToken = default)
        {
            SubmitCount++;
            Submissions.Add(command);
            SubmittedOrigin = origin;
            ReturnCorrectedAssociation = true;
            return Task.FromResult(new CommandSubmissionResponse
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAC",
                CorrelationId = correlationId ?? "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                LifecycleState = LifecycleState.Proposed,
                AcceptedAt = new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero),
            });
        }

        public Task<OperationStatus> GetOperationStatusAsync(
            string operationId,
            string? correlationId = null,
            string? taskId = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<OperationAuditHistory> GetOperationAuditHistoryAsync(
            string operationId,
            string? correlationId = null,
            string? taskId = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(
            string associationId,
            string? correlationId = null,
            string? taskId = null,
            string? intakeId = null,
            CancellationToken cancellationToken = default)
        {
            LastAssociationId = associationId;
            RoutingReadCount++;
            if (TimeoutAfterAcceptance && SubmitCount > 0)
            {
                throw new TaskCanceledException("refresh timeout", new TimeoutException());
            }

            var status = CreateStatus(associationId, ReturnEmptyCandidates, ReturnRestrictedEvidence, ReturnStructurallyRedactedEvidence,
                ReturnCorrectedAssociation, OmitPriorProjectId, EvidenceOverride);
            ConfigureAssociationRead?.Invoke(status);
            return Task.FromResult(status);
        }

        public Task<ProjectConversationResponse> GetProjectConversationAsync(
            string projectId,
            string? cursor = null,
            int pageSize = 25,
            string? correlationId = null,
            string? taskId = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        private static AssociationRoutingStatus CreateStatus(string associationId, bool empty, bool restrictedEvidence, bool structurallyRedacted, bool corrected,
            bool omitPrior, AssociationEvidenceReference? evidenceOverride)
        {
            AssociationEvidenceReference evidence = evidenceOverride ?? new()
            {
                EvidenceReference = "evidence-ref-1",
                EvidenceFingerprint = "fingerprint-1",
                EvidenceKind = "subject-signal",
                VisibilityState = structurallyRedacted ? AssociationEvidenceReferenceVisibilityState.Redacted : null,
                RedactionState = structurallyRedacted || restrictedEvidence ? AssociationEvidenceReferenceRedactionState.Redacted : null,
            };

            return new AssociationRoutingStatus
            {
                AssociationId = associationId,
                IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FBA",
                SourceMailboxId = "mailbox-metadata",
                SourceConversationId = "conversation-metadata",
                LifecycleState = corrected ? LifecycleState.Corrected : LifecycleState.NeedsReview,
                Outcome = AssociationScoringOutcome.CandidatesGenerated,
                ThresholdBand = AssociationThresholdBand.Ambiguous,
                ConfidenceScore = 0.64,
                ReasonCodes = empty ? [AssociationReasonCode.NoAuthorizedCandidate] : [AssociationReasonCode.MultipleAuthorizedCandidates],
                Candidates = empty
                    ? []
                    :
                    [
                        new AssociationCandidate
                        {
                            ProjectId = "01ARZ3NDEKTSV4RRFFQ69G5FBB",
                            DisplayName = "Authorized candidate",
                            ConfidenceScore = 0.64,
                            Rank = 1,
                            ReasonCodes = [AssociationReasonCode.ExplicitProjectIdentifierMatched],
                            EvidenceRefs = [evidence],
                            ConfidenceInputs = [],
                            RequiredEvidenceComplete = true,
                        },
                    ],
                Exclusions = [],
                ThresholdPolicyVersion = "association-thresholds.m0.default.v1",
                EvidenceRefs = [evidence],
                KernelVersion = "association-deterministic.kernel.m0.v1",
                DetectedAt = new DateTimeOffset(2026, 5, 31, 9, 0, 0, TimeSpan.Zero),
                SourceProvenance = AssociationRoutingStatusSourceProvenance.M365MailboxIntake,
                RedactionState = AssociationRoutingStatusRedactionState.Metadata_only,
                RetentionClass = AssociationRoutingStatusRetentionClass.Collaboration_input,
                SchemaVersion = "chatbot.association-routing-status.v1",
                SourceVersion = 1,
                CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                DisabledActionReasonCodes = empty ? ["candidate-required"] : [],
                NextActionReasonCodes = [ChatBotMessageCode.Association_ambiguous_routed],
                CorrectedProjectId = corrected ? "01ARZ3NDEKTSV4RRFFQ69G5FBC" : null,
                PredecessorAssociationId = corrected ? associationId : null,
                PriorProjectId = omitPrior ? null : "01ARZ3NDEKTSV4RRFFQ69G5FB9",
                DownstreamImpactStatus = corrected ? "preview-only" : null,
            };
        }
    }
}
