using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.State.AssociationReview;

using Shouldly;

namespace Hexalith.ChatBot.UI.Tests;

/// <summary>Executes the association reducers and model gates directly.</summary>
public sealed class AssociationReviewStateTests
{
    /// <summary>A pending conflict or stale round cannot be resubmitted from the same or older projection.</summary>
    [Theory]
    [InlineData("association_stale_evidence", false)]
    [InlineData("idempotency_conflict_association_decision", true)]
    public void RefusedRoundRequiresANewerAuthorizedStatus(string reason, bool conflict)
    {
        AssociationReviewState original = Loaded() with
        {
            PendingDecisionCode = "choose-candidate",
            SelectedCandidateId = "project-a",
            Review = Review("NeedsReview", Candidate("project-a")) with { SourceVersion = 2 },
        };
        AssociationReviewState failed = AssociationReviewReducers.ReduceSubmitFailed(
            original, new AssociationDecisionSubmitFailedAction(reason));
        failed.Review.ShouldBeNull();
        failed.PendingDecisionCode.ShouldBeNull();
        failed.SelectedCandidate.ShouldBeNull();
        failed.LastAcceptedOperation.ShouldBeNull();
        AssociationReviewReducers.ReduceDecisionRequested(failed, new("choose-candidate")).ShouldBeSameAs(failed);
        AssociationReviewReducers.ReduceSubmitStarted(failed).ShouldBeSameAs(failed);
        AssociationReviewState refreshing = AssociationReviewReducers.ReduceLoad(failed, new("association-A"));
        foreach (AssociationReviewModel invalid in new[]
        {
            Review("Rejected") with { SourceVersion = 2 },
            Review("NeedsReview"),
            Review("Associated") with { IntakeId = "foreign", SourceVersion = 3 },
            Review("Associated") with { AssociationId = "foreign", SourceVersion = 3 },
            Review("NeedsReview") with { ScoringPending = true, SourceVersion = 3 },
        })
        {
            AssociationReviewState blocked = AssociationReviewReducers.ReduceLoaded(refreshing, new(invalid));
            blocked.Review.ShouldBeNull();
            blocked.RefreshedAfterConflict.ShouldBeFalse();
            blocked.ErrorCode.ShouldBe(reason);
            refreshing = AssociationReviewReducers.ReduceLoad(blocked, new("association-A"));
        }

        var current = Review("NeedsReview", Candidate("project-a")) with
        {
            SourceVersion = 2,
            MailboxAssociationContext = new() { State = Client.Generated.MailboxAssociationContextState.Current },
        };
        foreach (var unavailable in new[]
        {
            current with { MailboxAssociationContext = null },
            current with { IntakeId = "foreign" },
            current with { ScoringPending = true },
            current with { DisabledActionReasonCodes = ["not-authorized"] },
        })
        {
            AssociationReviewReducers.ReduceLoaded(refreshing, new(unavailable)).Review.ShouldBeNull();
        }

        AssociationReviewState reread = AssociationReviewReducers.ReduceLoaded(refreshing, new(current));
        AssociationReviewReducers.ReduceDecisionRequested(reread, new("choose-candidate")).ShouldBeSameAs(reread);
        if (conflict)
        {
            reread.Review.ShouldBeNull();
            AssociationReviewReducers.ReduceDecisionRequested(reread, new("reject-all")).ShouldBeSameAs(reread);
        }
        else
        {
            var review = reread.Review.ShouldNotBeNull();
            review.AllowsDecision("choose-candidate").ShouldBeFalse();
            review.AllowsDecision("defer").ShouldBeFalse();
            review.AllowsDecision("reject-all").ShouldBeTrue();
            AssociationReviewReducers.ReduceDecisionRequested(reread, new("defer")).ShouldBeSameAs(reread);
            var rejecting = AssociationReviewReducers.ReduceDecisionRequested(reread, new("reject-all"));
            rejecting.PendingDecisionCode.ShouldBe("reject-all");
            AssociationReviewReducers.ReduceSubmitStarted(rejecting).IsSubmitting.ShouldBeTrue();
        }

        refreshing = AssociationReviewReducers.ReduceLoad(reread, new("association-A"));
        AssociationReviewState resolved = AssociationReviewReducers.ReduceLoaded(
            refreshing, new(Review("Rejected") with { SourceVersion = 3 }));
        resolved.Review!.LifecycleState.ShouldBe("Rejected");
        resolved.RefreshedAfterConflict.ShouldBe(conflict);
        resolved.LastAcceptedOperation.ShouldBeNull();
        resolved.ErrorCode.ShouldBeNull();

        AssociationReviewState other = AssociationReviewReducers.ReduceLoad(failed, new("association-B"));
        other.RefusedDecision.ShouldBeNull();
    }

    /// <summary>Invalid input retains the active form and targets only fields used by that decision.</summary>
    [Fact]
    public void InvalidFormPreservesDraftAndIdentifiesEachAffectedField()
    {
        AssociationReviewState original = Loaded() with { PendingDecisionCode = "defer", DecisionNote = "draft" };
        AssociationReviewState invalid = AssociationReviewReducers.ReduceDecisionRejected(
            AssociationReviewReducers.ReduceSubmitStarted(original), new("decision-input-required"));
        invalid.PendingDecisionCode.ShouldBe("defer");
        invalid.DecisionNote.ShouldBe("draft");
        invalid.IsSubmitting.ShouldBeFalse();
        AssociationDecisionInputs fields = new(new string('a', 200), "assigned", "2020-01-01 11:00");
        fields.InvalidFields("defer").ShouldBe(["revisit"]);
        fields.InvalidFields("reject-all").ShouldBeEmpty();
        (fields with { Reason = new string('b', 201) }).InvalidFields("reject-all").ShouldBe(["reason"]);
        (fields with { OwnerId = "unsafe id" }).InvalidFields("defer").ShouldBe(["owner", "revisit"]);
        foreach (var marker in new[] { "policy-exception", "SECRET", "passWord", "note.TXT", "private.json", "data.Xml" })
        {
            var blocked = fields with { Reason = marker, RevisitUtc = "2099-01-01 11:00" };
            blocked.InvalidFields("defer").ShouldBe(["reason"]);
            blocked.IsComplete("reject-all").ShouldBeFalse();
            (blocked with { Reason = "waiting", OwnerId = marker }).InvalidFields("defer").ShouldBe(["owner"]);
            (blocked with { Reference = marker }).InvalidFields("annotate").ShouldBe(["reference"]);
        }
        fields.InvalidFields("skip").ShouldBe(["reason", "reference"]);
        fields.InvalidFields("annotate").ShouldBe(["reference"]);
        (fields with { RevisitUtc = "2099-01-01 11:00" }).IsComplete("defer").ShouldBeTrue();
    }

    [Fact]
    public void SuccessfulTerminalOutcomesAreNotFailures()
    {
        Review("Associated").IsTerminalSuccess.ShouldBeTrue();
        Review("Associated").IsTerminalFailure.ShouldBeFalse();
        Review("Corrected").IsTerminalSuccess.ShouldBeTrue();
        Review("Rejected").IsTerminalFailure.ShouldBeTrue();
        Review("Failed").IsTerminalFailure.ShouldBeTrue();
        Review("Skipped").IsTerminalFailure.ShouldBeTrue();
    }

    /// <summary>The server determines when the assigned reviewer may resume a deferred item.</summary>
    [Fact]
    public void DeferredItemRequiresAuthorizedResumeBeforeAnotherDecision()
    {
        AssociationReviewModel review = Review("Deferred");
        review.IsDeferred.ShouldBeTrue();
        review.IsTerminal.ShouldBeFalse();
        review.AllowsDecision("resume").ShouldBeFalse();
        review = review with { CanResume = true };
        review.AllowsDecision("resume").ShouldBeTrue();
        review.AllowsDecision("choose-candidate").ShouldBeFalse();
        review.AllowsDecision("reject-all").ShouldBeFalse();
        review.AllowsDecision("defer").ShouldBeFalse();
    }

    /// <summary>A refresh must never carry an open confirmation or the old slot to another review revision.</summary>
    [Fact]
    public void RefreshKeepsTheSlotOnlyWithinTheSameReviewRevision()
    {
        AssociationReviewState original = Loaded() with { DecisionNote = "draft", PendingDecisionCode = "defer" };
        AssociationReviewState refreshed = AssociationReviewReducers.ReduceLoaded(
            original, new AssociationReviewLoadedAction(Review("NeedsReview")));
        refreshed.Review!.DecisionSlotId.ShouldBe(original.Review!.DecisionSlotId);
        refreshed.DecisionNote.ShouldBe("draft");
        refreshed.PendingDecisionCode.ShouldBeNull();

        AssociationReviewState delayed = AssociationReviewReducers.ReduceSubmitted(
            original, new AssociationDecisionSubmittedAction(new AssociationDecisionSubmitResult(
                "command", "correlation", null, "Deferred", Review("NeedsReview"))));
        delayed.Review!.DecisionSlotId.ShouldBe(original.Review.DecisionSlotId);

        AssociationReviewState next = AssociationReviewReducers.ReduceLoaded(
            original, new AssociationReviewLoadedAction(Review("NeedsReview") with { SourceVersion = 3 }));
        next.Review!.DecisionSlotId.ShouldNotBe(original.Review.DecisionSlotId);
        next.DecisionNote.ShouldBeEmpty();
        next.PendingDecisionCode.ShouldBeNull();
    }

    [Fact]
    public void CorrectionLifecycleGateMatchesTheEffectExactly()
    {
        AssociationReviewModelExtensions.CanCorrect("Associated").ShouldBeTrue();
        AssociationReviewModelExtensions.CanCorrect("Corrected").ShouldBeTrue();
        AssociationReviewModelExtensions.CanCorrect("Correcting").ShouldBeFalse();
        AssociationReviewModelExtensions.CanCorrect("Correction-delayed").ShouldBeFalse();
        AssociationReviewModelExtensions.CanCorrect("NeedsReview").ShouldBeFalse();
    }

    [Fact]
    public void LoadingADifferentAssociationClearsTheOneBeingLeft()
    {
        AssociationReviewState state = Loaded() with
        {
            SelectedCandidateId = "project-a",
            DecisionNote = "note written for association A",
        };

        AssociationReviewState next = AssociationReviewReducers.ReduceLoad(
            state,
            new LoadAssociationReviewAction("association-B"));

        next.Review.ShouldBeNull();
        next.SelectedCandidateId.ShouldBeNull();
        next.DecisionNote.ShouldBeEmpty();
        next.IsLoading.ShouldBeTrue();
    }

    [Fact]
    public void ReloadingTheSameAssociationKeepsTheReviewersWorkInProgress()
    {
        AssociationReviewState state = Loaded() with { DecisionNote = "still typing" };

        AssociationReviewState next = AssociationReviewReducers.ReduceLoad(
            state,
            new LoadAssociationReviewAction("association-A"));

        next.DecisionNote.ShouldBe("still typing");
        next.Review.ShouldNotBeNull();
    }

    [Fact]
    public void ASingleIncompleteCandidateIsNotAutoSelected()
    {
        AssociationReviewState next = AssociationReviewReducers.ReduceLoaded(
            Empty(),
            new AssociationReviewLoadedAction(Review("NeedsReview", Candidate("project-a", complete: false))));

        next.SelectedCandidateId.ShouldBeNull();
    }

    [Fact]
    public void ASingleDecidableCandidateIsAutoSelected()
    {
        AssociationReviewState next = AssociationReviewReducers.ReduceLoaded(
            Empty(),
            new AssociationReviewLoadedAction(Review("NeedsReview", Candidate("project-a"))));

        next.SelectedCandidateId.ShouldBe("project-a");
    }

    [Fact]
    public void ASelectionThatDisappearedFromTheRefreshIsDropped()
    {
        AssociationReviewState state = Empty() with { SelectedCandidateId = "project-gone" };

        AssociationReviewState next = AssociationReviewReducers.ReduceLoaded(
            state,
            new AssociationReviewLoadedAction(Review("NeedsReview", Candidate("project-a"), Candidate("project-b"))));

        next.SelectedCandidateId.ShouldBeNull();
    }

    [Fact]
    public void RequestingADecisionOpensConfirmationWithoutStartingASubmission()
    {
        AssociationReviewState next = AssociationReviewReducers.ReduceDecisionRequested(
            Loaded(),
            new RequestAssociationDecisionAction("reject-all"));

        next.PendingDecisionCode.ShouldBe("reject-all");
        next.HasPendingDecision.ShouldBeTrue();
        next.IsSubmitting.ShouldBeFalse();
    }

    [Fact]
    public void CancellingADecisionLeavesNothingPending()
        => AssociationReviewReducers
            .ReduceDecisionCancelled(Loaded() with { PendingDecisionCode = "defer" })
            .PendingDecisionCode.ShouldBeNull();

    [Fact]
    public void RecordingADecisionClearsTheNoteAndKeepsTheOperationIdentity()
    {
        AssociationReviewState state = Loaded() with
        {
            DecisionNote = "note for the decision just recorded",
            PendingDecisionCode = "defer",
            IsSubmitting = true,
        };

        AssociationReviewState next = AssociationReviewReducers.ReduceSubmitted(
            state,
            new AssociationDecisionSubmittedAction(new AssociationDecisionSubmitResult(
                "command-1",
                "correlation-1",
                "task-1",
                "Deferred",
                Review("Deferred", Candidate("project-a")))));

        next.DecisionNote.ShouldBeEmpty();
        next.PendingDecisionCode.ShouldBeNull();
        next.IsSubmitting.ShouldBeFalse();
        next.LastAcceptedOperation.ShouldNotBeNull().CommandId.ShouldBe("command-1");
        next.LastAcceptedOperation.TaskId.ShouldBe("task-1");
    }

    [Fact]
    public void AFailedReadIsScopedAsALoadFailureNotASubmission()
        => AssociationReviewReducers
            .ReduceFailed(Loaded(), new AssociationReviewFailedAction("authorization_denied"))
            .ErrorScope.ShouldBe(AssociationReviewErrorScope.Load);

    [Fact]
    public void AFailedSubmitIsScopedAsASubmission()
        => AssociationReviewReducers
            .ReduceSubmitFailed(Loaded(), new AssociationDecisionSubmitFailedAction("conflict"))
            .ErrorScope.ShouldBe(AssociationReviewErrorScope.Submit);

    /// <summary>
    /// A retry that fails with the code already on screen is a new attempt: every recorded failure advances the
    /// activation, and neither the retry itself nor a later success rewinds it.
    /// </summary>
    [Fact]
    public void EachRecordedFailureAdvancesTheFailureActivation()
    {
        const string Failure = "timeout";
        AssociationReviewState first = AssociationReviewReducers.ReduceFailed(
            AssociationReviewReducers.ReduceLoad(Loaded(), new LoadAssociationReviewAction("association-A")),
            new AssociationReviewFailedAction(Failure));
        first.FailureActivation.ShouldBe(1);

        AssociationReviewState retrying = AssociationReviewReducers.ReduceLoad(first, new LoadAssociationReviewAction("association-A"));
        retrying.ErrorCode.ShouldBeNull();
        retrying.FailureActivation.ShouldBe(1);

        AssociationReviewState repeated = AssociationReviewReducers.ReduceFailed(retrying, new AssociationReviewFailedAction(Failure));
        repeated.ErrorCode.ShouldBe(first.ErrorCode);
        repeated.FailureActivation.ShouldBe(2);

        AssociationReviewState decisionFailed = AssociationReviewReducers.ReduceSubmitFailed(
            AssociationReviewReducers.ReduceSubmitStarted(repeated),
            new AssociationDecisionSubmitFailedAction(Failure));
        decisionFailed.FailureActivation.ShouldBe(3);

        AssociationReviewState correctionFailed = AssociationReviewReducers.ReduceCorrectionFailed(
            AssociationReviewReducers.ReduceCorrectionSubmitStarted(decisionFailed),
            new AssociationCorrectionSubmitFailedAction(Failure));
        correctionFailed.FailureActivation.ShouldBe(4);

        AssociationReviewReducers.ReduceLoaded(correctionFailed, new AssociationReviewLoadedAction(Review("NeedsReview", Candidate("project-a"))))
            .FailureActivation.ShouldBe(4);
    }

    /// <summary>A failure from a load the reviewer already navigated away from is not a new attempt.</summary>
    [Fact]
    public void AStaleLoadFailureDoesNotAdvanceTheFailureActivation()
    {
        LoadAssociationReviewAction left = new("association-A");
        AssociationReviewState current = AssociationReviewReducers.ReduceLoad(
            AssociationReviewReducers.ReduceLoad(Empty(), left),
            new LoadAssociationReviewAction("association-B"));

        AssociationReviewReducers.ReduceFailed(current, new AssociationReviewFailedAction("timeout") { OriginatingLoad = left })
            .FailureActivation.ShouldBe(0);
    }

    private static AssociationReviewState Empty()
        => new(false, false, null, null, string.Empty, string.Empty, null, null);

    private static AssociationReviewState Loaded()
        => Empty() with { Review = Review("NeedsReview", Candidate("project-a")) };

    private static AssociationCandidateModel Candidate(string projectId, bool complete = true)
        => new(projectId, projectId, 0.6, 1, [], [Evidence()], complete);

    private static AssociationEvidenceModel Evidence()
        => new("reference", "fingerprint", "kind", ChatBotEvidenceState.Available, string.Empty);

    private static AssociationReviewModel Review(string lifecycleState, params AssociationCandidateModel[] candidates)
        => new(
            "association-A",
            "intake",
            "mailbox",
            "conversation",
            null,
            lifecycleState,
            "ambiguous",
            "within",
            0.6,
            [],
            candidates,
            [Evidence()],
            [],
            [],
            "policy.v1",
            "kernel.v1",
            DateTimeOffset.UnixEpoch,
            "m365-mailbox-intake",
            "metadata-only",
            "collaboration-input",
            "schema.v1",
            1,
            "correlation");
}
