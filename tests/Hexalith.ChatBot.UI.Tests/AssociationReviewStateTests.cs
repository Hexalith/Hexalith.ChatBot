using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.State.AssociationReview;

using Shouldly;

namespace Hexalith.ChatBot.UI.Tests;

/// <summary>Executes the association reducers and model gates directly.</summary>
public sealed class AssociationReviewStateTests
{
    /// <summary>A pending conflict or stale round cannot be resubmitted from the same or older projection.</summary>
    [Theory]
    [InlineData("association_stale_evidence", false, "choose-candidate")]
    [InlineData("association_stale_evidence", false, "defer")]
    [InlineData("idempotency_conflict_association_decision", true, "choose-candidate")]
    [InlineData("idempotency_conflict_association_decision", true, "defer")]
    public void RefusedRoundRequiresANewerAuthorizedStatus(string reason, bool conflict, string action)
    {
        AssociationReviewState original = Loaded() with
        {
            PendingDecisionCode = action,
            SelectedCandidateId = "project-a",
            Review = Review("NeedsReview", Candidate("project-a")) with { SourceVersion = 2 },
        };
        AssociationReviewState failed = AssociationReviewReducers.ReduceSubmitFailed(
            original, new AssociationDecisionSubmitFailedAction(reason));
        failed.Review.ShouldBeNull();
        failed.PendingDecisionCode.ShouldBeNull();
        failed.SelectedCandidate.ShouldBeNull();
        failed.SelectedCandidateId.ShouldBeNull();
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
        AssociationReviewState advanced = AssociationReviewReducers.ReduceLoaded(
            refreshing, new(Review("NeedsReview", Candidate("project-a"), Candidate("project-b")) with { SourceVersion = 3 }));
        advanced.SelectedCandidateId.ShouldBeNull();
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

    [Theory]
    [InlineData("association-review-note-invalid")]
    [InlineData("association-review-note-too-long")]
    public void InvalidNoteRetainsTheDecisionAndEnablesCorrection(string code)
    {
        var original = Loaded() with { PendingDecisionCode = "defer", DecisionNote = "draft" };
        var invalid = AssociationReviewReducers.ReduceDecisionRejected(
            AssociationReviewReducers.ReduceSubmitStarted(original), new(code));
        invalid.PendingDecisionCode.ShouldBe("defer");
        invalid.DecisionNote.ShouldBe("draft");
        invalid.ValidationErrorCode.ShouldBe(code);
        invalid.FailureActivation.ShouldBe(original.FailureActivation + 1);
        invalid.IsSubmitting.ShouldBeFalse();
        var corrected = AssociationReviewReducers.ReduceDecisionNote(invalid, new("revised"));
        corrected.ValidationErrorCode.ShouldBeNull();
        corrected.PendingDecisionCode.ShouldBe("defer");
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
        delayed.Review.ShouldBeNull();
        delayed.LastAcceptedOperation.ShouldNotBeNull().CommandId.ShouldBe("command");

        AssociationReviewState next = AssociationReviewReducers.ReduceLoaded(
            original, new AssociationReviewLoadedAction(Review("NeedsReview") with { SourceVersion = 3 }));
        next.Review!.DecisionSlotId.ShouldNotBe(original.Review.DecisionSlotId);
        next.DecisionNote.ShouldBeEmpty();
        next.PendingDecisionCode.ShouldBeNull();
    }

    [Fact]
    public void AcceptedRoundStaysHiddenAcrossFailedAndLaggingRefreshes()
    {
        AssociationReviewState original = Loaded() with { PendingDecisionCode = "defer", DecisionNote = "draft", SelectedCandidateId = "project-a" };
        var submitted = original.Review!;
        var pending = AssociationReviewReducers.ReduceSubmitted(original, new(new AssociationDecisionSubmitResult(
            "command", "correlation", null, "Proposed", submitted)));
        pending.SelectedCandidateId.ShouldBeNull();
        pending.DecisionNote.ShouldBeEmpty();
        var loading = AssociationReviewReducers.ReduceLoad(pending, new("association-A"));
        var failed = AssociationReviewReducers.ReduceFailed(loading, new("timeout"));
        failed.Review.ShouldBeNull();
        failed.LastAcceptedOperation.ShouldNotBeNull().CommandId.ShouldBe("command");
        var next = Review("Deferred") with { SourceVersion = 2 };
        foreach (var lagging in new[]
        {
            submitted, next with { IntakeId = "foreign" }, next with { AssociationId = "foreign" },
            next with { ScoringPending = true }, next with { DisabledActionReasonCodes = ["not-authorized"] },
        })
        {
            loading = AssociationReviewReducers.ReduceLoad(failed, new("association-A"));
            failed = AssociationReviewReducers.ReduceLoaded(loading, new(lagging));
            failed.Review.ShouldBeNull();
            failed.LastAcceptedOperation.ShouldBe(pending.LastAcceptedOperation);
            AssociationReviewReducers.ReduceDecisionRequested(failed, new("defer")).ShouldBeSameAs(failed);
            AssociationReviewReducers.ReduceSubmitStarted(failed).ShouldBeSameAs(failed);
        }

        var other = AssociationReviewReducers.ReduceLoad(failed, new("association-B"));
        other.LastAcceptedOperation.ShouldBeNull();
        other.AwaitingProjection.ShouldBeNull();
        AssociationReviewReducers.ReduceLoaded(other, new(next) { OriginatingLoad = loading.CurrentLoad }).ShouldBeSameAs(other);

        var advanced = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(failed, new("association-A")), new(next));
        advanced.Review.ShouldBe(next);
        advanced.AwaitingProjection.ShouldBeNull();
        advanced.LastAcceptedOperation.ShouldBe(pending.LastAcceptedOperation);
    }

    /// <summary>A capture version is not a decision revision on a Received item.</summary>
    [Fact]
    public void SkipRemainsConsumedUntilProjected()
    {
        var received = Review("Received") with { SourceVersion = 12 };
        var state = Loaded() with { Review = received, PendingDecisionCode = "skip" };
        state = AssociationReviewReducers.ReduceSubmitted(state,
            new(new AssociationDecisionSubmitResult("command", "correlation", null, "Proposed", received)));
        state.AwaitingProjection.ShouldNotBeNull().Revision.ShouldBe(0);
        state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, new(received.AssociationId)), new(received));
        state.Review.ShouldBeNull();
        state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, new(received.AssociationId)), new(Review("Skipped")));
        state.AwaitingProjection.ShouldBeNull();
        state.Review.ShouldNotBeNull().LifecycleState.ShouldBe("Skipped");
    }

    /// <summary>Pending competition requires a new read, even when the current snapshot was authorized.</summary>
    [Fact]
    public void PendingCompetitionRequiresFreshAuthorityBeforeRetry()
    {
        var review = Review("NeedsReview", Candidate("project-a"), Candidate("project-b")) with
        {
            MailboxAssociationContext = new() { State = Client.Generated.MailboxAssociationContextState.Current },
        };
        var current = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(Empty(), new(review.AssociationId)), new(review));
        current = AssociationReviewReducers.ReduceSelected(current, new("project-b"));
        current = AssociationReviewReducers.ReduceSubmitStarted(AssociationReviewReducers.ReduceDecisionRequested(current, new("choose-candidate")));
        current = AssociationReviewReducers.ReduceSubmitFailed(current, new("canonical_execution_unavailable") { OriginatingLoad = current.CurrentLoad });
        current.Review.ShouldBeNull();
        current.SelectedCandidateId.ShouldBeNull();
        AssociationReviewReducers.ReduceLoaded(current, new(review)).Review.ShouldBeNull();
        var loading = AssociationReviewReducers.ReduceLoad(current, new(review.AssociationId));
        AssociationReviewReducers.ReduceLoaded(loading, new(review with { IntakeId = "other" })).Review.ShouldBeNull();
        var retry = AssociationReviewReducers.ReduceLoaded(loading, new(review) { OriginatingLoad = loading.CurrentLoad });
        retry.RefusedDecision.ShouldBeNull();
        retry.SelectedCandidateId.ShouldBeNull();
        retry.Review.ShouldBeSameAs(review);
        AssociationReviewReducers.ReduceDecisionRequested(retry, new("defer")).PendingDecisionCode.ShouldBe("defer");
    }

    /// <summary>A released reservation can be retried after a fresh read without losing a stale restriction.</summary>
    [Theory]
    [InlineData("canonical_execution_unavailable", true, true)]
    [InlineData("canonical_execution_unavailable", true, false)]
    [InlineData("canonical_execution_unavailable", false, true)]
    [InlineData("canonical_execution_unavailable", false, false)]
    [InlineData("authorization_denied", true, true)]
    [InlineData("audit_unavailable", true, false)]
    public void LateRefusalRequiresFreshMatchingRead(string code, bool rejectOnly, bool returned)
    {
        var first = Review("NeedsReview", Candidate("project-a")) with
        {
            MailboxAssociationContext = new() { State = Client.Generated.MailboxAssociationContextState.Current },
            SourceVersion = 2,
        };
        var state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(Empty(), new(first.AssociationId)), new(first));
        if (rejectOnly)
        {
            state = AssociationReviewReducers.ReduceSubmitFailed(state with { PendingDecisionCode = "defer" }, new("association_stale_evidence"));
            state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, new(first.AssociationId)), new(first));
            state.Review.ShouldNotBeNull().RejectOnly.ShouldBeTrue();
        }

        var load = state.CurrentLoad;
        state = AssociationReviewReducers.ReduceSubmitStarted(AssociationReviewReducers.ReduceDecisionRequested(state, new("reject-all")));
        state = AssociationReviewReducers.ReduceLoad(state, new("association-B"));
        if (returned)
        {
            state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, new(first.AssociationId)), new(first));
        }

        state = AssociationReviewReducers.ReduceSubmitFailed(state, new(code) { OriginatingLoad = load });
        state.Review.ShouldBeNull();
        state = AssociationReviewReducers.ReduceLoad(state, new(first.AssociationId));
        foreach (var invalid in new[]
        {
            first with { AssociationId = "other" }, first with { IntakeId = "other" }, first with { SourceVersion = 1 },
            first with { MailboxAssociationContext = null }, first with { DisabledActionReasonCodes = ["not-authorized"] },
        })
        {
            AssociationReviewReducers.ReduceLoaded(state, new(invalid)).Review.ShouldBeNull();
        }

        state = AssociationReviewReducers.ReduceLoaded(state, new(first));
        state.Review.ShouldNotBeNull().RejectOnly.ShouldBe(rejectOnly);
        state.Review.AllowsDecision("reject-all").ShouldBeTrue();
        state.Review.AllowsDecision("choose-candidate").ShouldBe(!rejectOnly);
        AssociationReviewReducers.ReduceDecisionRequested(state, new("reject-all")).PendingDecisionCode.ShouldBe("reject-all");
    }

    [Fact]
    public void EmptyRouteCannotExposeOrDiscardAnEarlierRound()
    {
        var state = AssociationReviewReducers.ReduceSubmitFailed(Loaded(), new("association_stale_evidence"));
        foreach (var route in new[] { null, string.Empty, " " })
        {
            state = AssociationReviewReducers.ReduceLoad(state, new(route!));
            state.CurrentRound.ShouldBeNull();
            state.Review.ShouldBeNull();
        }
        AssociationReviewReducers.ReduceLoad(state, new("association-A")).RefusedDecision.ShouldNotBeNull();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ReturningToAnInFlightRoundKeepsOnlyTheGuard(bool stale, bool respondWhileAway)
    {
        var first = Review("NeedsReview", Candidate("project-a")) with
        {
            MailboxAssociationContext = new() { State = Client.Generated.MailboxAssociationContextState.Current },
        };
        var load = new LoadAssociationReviewAction(first.AssociationId);
        var state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(Empty(), load), new(first));
        state = AssociationReviewReducers.ReduceSubmitStarted(AssociationReviewReducers.ReduceDecisionRequested(state, new("choose-candidate")));
        var second = Review("NeedsReview", Candidate("project-b")) with { AssociationId = "association-B" };
        state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, new("association-B")), new(second));
        AssociationReviewState Respond(AssociationReviewState current)
            => stale ? AssociationReviewReducers.ReduceSubmitFailed(current, new("association_stale_evidence") { OriginatingLoad = load })
                : AssociationReviewReducers.ReduceSubmitted(current, new(new AssociationDecisionSubmitResult(
                    "receipt-a", "correlation-a", null, "Proposed", first)) { OriginatingLoad = load });

        if (respondWhileAway)
        {
            state = Respond(state);
            state.Review.ShouldBeSameAs(second);
            state.ErrorCode.ShouldBeNull();
            state.LastAcceptedOperation.ShouldBeNull();
        }
        else
        {
            state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, new("association-A")), new(first));
            state.Review.ShouldBeNull();
            state = Respond(state);
            state.Review.ShouldBeNull();
        }
        state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, new("association-A")), new(first));
        state.LastAcceptedOperation.ShouldBeNull();
        if (stale) { state.Review.ShouldNotBeNull().RejectOnly.ShouldBeTrue(); }
        else { state.Review.ShouldBeNull(); }
        state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, new("association-A")),
            new(first with { SourceVersion = 2 }));
        state.CurrentRound.ShouldBeNull();
        state.Review.ShouldNotBeNull().RejectOnly.ShouldBeFalse();
    }

    [Fact]
    public void NavigationPreservesIndependentRoundGuardsAndDiscardsPrivateReviewData()
    {
        static AssociationReviewState Navigate(AssociationReviewState state, AssociationReviewModel review)
        {
            var load = new LoadAssociationReviewAction(review.AssociationId);
            var loading = AssociationReviewReducers.ReduceLoad(state, load);
            loading.Review.ShouldBeNull();
            loading.LastAcceptedOperation.ShouldBeNull();
            loading.SelectedCandidateId.ShouldBeNull();
            loading.PendingDecisionCode.ShouldBeNull();
            loading.DecisionNote.ShouldBeEmpty();
            loading.CorrectionRationale.ShouldBeEmpty();
            return AssociationReviewReducers.ReduceLoaded(loading, new(review) { OriginatingLoad = load });
        }

        var first = Review("NeedsReview", Candidate("project-a"));
        var second = Review("NeedsReview", Candidate("project-b")) with { AssociationId = "association-B", IntakeId = "intake-b" };
        var state = Navigate(Empty(), first);
        state = AssociationReviewReducers.ReduceSubmitted(state, new(new AssociationDecisionSubmitResult(
            "receipt-a", "correlation-a", null, "Proposed", first)) { OriginatingLoad = state.CurrentLoad });
        state.LastAcceptedOperation.ShouldNotBeNull();
        state = Navigate(state, second);
        state.Review.ShouldBe(second);
        state = AssociationReviewReducers.ReduceSubmitFailed(
            state with { PendingDecisionCode = "defer", DecisionNote = "draft-b", CorrectionRationale = "rationale-b" },
            new("idempotency_conflict_association_decision") { OriginatingLoad = state.CurrentLoad });
        state = Navigate(state, first);
        state.Review.ShouldBeNull();
        state.AwaitingProjection.ShouldNotBeNull();
        state = Navigate(state, second with { SourceVersion = 2, DisabledActionReasonCodes = ["not-authorized"] });
        state.Review.ShouldBeNull();
        state.RefusedDecision.ShouldNotBeNull();
        state = Navigate(state, first with { SourceVersion = 2, LifecycleState = "Deferred" });
        state.Review.ShouldNotBeNull().LifecycleState.ShouldBe("Deferred");
        state.AwaitingProjection.ShouldBeNull();
        state = Navigate(state, second);
        state.Review.ShouldBeNull();
        var loaded = AssociationReviewReducers.ReduceLoad(state, new("association-B"));
        state = AssociationReviewReducers.ReduceLoaded(loaded, new(second with { SourceVersion = 2, LifecycleState = "Rejected" }));
        state.RefreshedAfterConflict.ShouldBeTrue();
        state.RefusedDecision.ShouldBeNull();
        state.OtherRounds.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("choose-candidate")]
    [InlineData("defer")]
    public void InFlightDecisionRemainsDismissibleAfterStaleResponseAndNavigation(string decision)
    {
        var first = Review("NeedsReview", Candidate("project-a"), Candidate("project-b")) with
        {
            MailboxAssociationContext = new() { State = Client.Generated.MailboxAssociationContextState.Current },
        };
        var state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(Empty(), new("association-A")), new(first));
        state = AssociationReviewReducers.ReduceSelected(state, new("project-a"));
        state = AssociationReviewReducers.ReduceSubmitStarted(AssociationReviewReducers.ReduceDecisionRequested(state, new(decision)));
        state.IsSubmitting.ShouldBeTrue();
        AssociationReviewReducers.ReduceSelected(state, new("project-b")).ShouldBeSameAs(state);
        AssociationReviewReducers.ReduceDecisionCancelled(state).ShouldBeSameAs(state);
        state = AssociationReviewReducers.ReduceSubmitFailed(state,
            new("association_stale_evidence") { OriginatingLoad = state.CurrentLoad });
        var other = AssociationReviewReducers.ReduceLoad(state, new("association-B"));
        other = AssociationReviewReducers.ReduceLoaded(other, new(first with { AssociationId = "association-B" }));
        state = AssociationReviewReducers.ReduceLoad(other, new("association-A"));
        state = AssociationReviewReducers.ReduceLoaded(state, new(first) { OriginatingLoad = state.CurrentLoad });
        state.Review.ShouldNotBeNull().RejectOnly.ShouldBeTrue();
        state.Review.AllowsDecision("reject-all").ShouldBeTrue();
        state.Review.AllowsDecision(decision).ShouldBeFalse();
        state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, new("association-A")),
            new(first with { SourceVersion = 2 }));
        state.RefusedDecision.ShouldBeNull();
        state.Review.ShouldNotBeNull().AllowsDecision(decision).ShouldBeTrue();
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
            AssociationReviewReducers.ReduceCorrectionSubmitStarted(decisionFailed, new()),
            new AssociationCorrectionSubmitFailedAction(Failure));
        correctionFailed.FailureActivation.ShouldBe(4);

        AssociationReviewReducers.ReduceLoaded(correctionFailed, new AssociationReviewLoadedAction(Review("NeedsReview", Candidate("project-a"))))
            .FailureActivation.ShouldBe(4);
    }

    /// <summary>A failure from a load the reviewer already navigated away from is not a new attempt.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void StaleResumeRecoversOnFreshEligibleDeferredReloadIncludingOffRoute(bool offRoute, bool respondWhileAway)
    {
        var deferred = Review("Deferred") with
        {
            SourceVersion = 2,
            CanResume = true,
            DecisionEvidenceFingerprint = "capture-2",
            MailboxAssociationContext = new() { State = Client.Generated.MailboxAssociationContextState.Current },
        };
        var initialLoad = new LoadAssociationReviewAction(deferred.AssociationId);
        var state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(Empty(), initialLoad), new(deferred) { OriginatingLoad = initialLoad });
        state = AssociationReviewReducers.ReduceSubmitStarted(AssociationReviewReducers.ReduceDecisionRequested(state, new("resume")));

        if (offRoute)
        {
            var otherLoad = new LoadAssociationReviewAction("association-B");
            state = AssociationReviewReducers.ReduceLoaded(
                AssociationReviewReducers.ReduceLoad(state, otherLoad),
                new(Review("NeedsReview", Candidate("project-b")) with { AssociationId = "association-B" }) { OriginatingLoad = otherLoad });
            if (respondWhileAway)
            {
                state = AssociationReviewReducers.ReduceSubmitFailed(state, new("association_stale_evidence") { OriginatingLoad = initialLoad });
                state.Review!.AssociationId.ShouldBe("association-B");
            }

            var returnLoad = new LoadAssociationReviewAction(deferred.AssociationId);
            if (respondWhileAway)
            {
                // Returning to A restores the stale-resume refusal guard; reloading an ineligible snapshot keeps it blocked.
                state = AssociationReviewReducers.ReduceLoad(state, returnLoad);
                state.RefusedDecision.ShouldNotBeNull().Code.ShouldBe("association_stale_evidence");
            }
            else
            {
                state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(state, returnLoad), new(deferred) { OriginatingLoad = returnLoad });
                state = AssociationReviewReducers.ReduceSubmitFailed(state, new("association_stale_evidence") { OriginatingLoad = initialLoad });
            }
        }
        else
        {
            state = AssociationReviewReducers.ReduceSubmitFailed(state, new("association_stale_evidence") { OriginatingLoad = initialLoad });
        }

        state.RefusedDecision.ShouldNotBeNull().Code.ShouldBe("association_stale_evidence");
        state.Review.ShouldBeNull();

        // Reloads where resume is ineligible (CanResume == false, stale-evidence, not-authorized, or wrong lifecycle) stay blocked.
        foreach (var ineligible in new[]
        {
            deferred with { CanResume = false },
            deferred with { DisabledActionReasonCodes = ["stale-evidence"] },
            deferred with { DisabledActionReasonCodes = ["not-authorized"] },
            deferred with { LifecycleState = "NeedsReview" },
        })
        {
            var reloadBlocked = AssociationReviewReducers.ReduceLoad(state, new(deferred.AssociationId));
            var afterBlocked = AssociationReviewReducers.ReduceLoaded(reloadBlocked, new(ineligible) { OriginatingLoad = reloadBlocked.CurrentLoad });
            afterBlocked.Review.ShouldBeNull();
            afterBlocked.RefusedDecision.ShouldNotBeNull();
        }

        // Fresh authorized reload of the exact same Deferred round with CanResume == true and resume enabled recovers cleanly.
        var reload = AssociationReviewReducers.ReduceLoad(state, new(deferred.AssociationId));
        var recovered = AssociationReviewReducers.ReduceLoaded(reload, new(deferred) { OriginatingLoad = reload.CurrentLoad });
        recovered.RefusedDecision.ShouldBeNull();
        recovered.ErrorCode.ShouldBeNull();
        recovered.Review.ShouldBeSameAs(deferred);
        recovered.Review!.RejectOnly.ShouldBeFalse();
        AssociationReviewReducers.ReduceDecisionRequested(recovered, new("resume")).PendingDecisionCode.ShouldBe("resume");

        // Established conflict on resume stays blocked until the revision advances.
        var conflictState = AssociationReviewReducers.ReduceSubmitFailed(
            AssociationReviewReducers.ReduceSubmitStarted(AssociationReviewReducers.ReduceDecisionRequested(recovered, new("resume"))),
            new("idempotency_conflict_association_decision") { OriginatingLoad = recovered.CurrentLoad });
        var reloadConflict = AssociationReviewReducers.ReduceLoad(conflictState, new(deferred.AssociationId));
        AssociationReviewReducers.ReduceLoaded(reloadConflict, new(deferred) { OriginatingLoad = reloadConflict.CurrentLoad }).Review.ShouldBeNull();
    }

    [Fact]
    public void PendingCompetitionPreservesDecisionNoteOnlyForSameRoundReload()
    {
        var review = Review("NeedsReview", Candidate("project-a")) with
        {
            MailboxAssociationContext = new() { State = Client.Generated.MailboxAssociationContextState.Current },
        };
        var state = AssociationReviewReducers.ReduceLoaded(AssociationReviewReducers.ReduceLoad(Empty(), new(review.AssociationId)), new(review));
        state = AssociationReviewReducers.ReduceDecisionNote(state, new("Keep this note across pending retry"));
        state = AssociationReviewReducers.ReduceSubmitStarted(AssociationReviewReducers.ReduceDecisionRequested(state, new("defer")));
        state = AssociationReviewReducers.ReduceSubmitFailed(state, new("canonical_execution_unavailable") { OriginatingLoad = state.CurrentLoad });
        state.Review.ShouldBeNull();
        state.DecisionNote.ShouldBe("Keep this note across pending retry");

        // Same-route, same-round authorized reload preserves DecisionNote.
        var sameReload = AssociationReviewReducers.ReduceLoad(state, new(review.AssociationId));
        var recovered = AssociationReviewReducers.ReduceLoaded(sameReload, new(review) { OriginatingLoad = sameReload.CurrentLoad });
        recovered.Review.ShouldBeSameAs(review);
        recovered.DecisionNote.ShouldBe("Keep this note across pending retry");

        // Differing round (advanced revision) clears DecisionNote.
        var advancedReload = AssociationReviewReducers.ReduceLoad(state, new(review.AssociationId));
        var advanced = AssociationReviewReducers.ReduceLoaded(advancedReload, new(review with { SourceVersion = 2 }) { OriginatingLoad = advancedReload.CurrentLoad });
        advanced.DecisionNote.ShouldBeEmpty();

        // Route change clears DecisionNote.
        AssociationReviewReducers.ReduceLoad(state, new("association-B")).DecisionNote.ShouldBeEmpty();

        // Established conflict clears DecisionNote on reload.
        var conflictState = AssociationReviewReducers.ReduceSubmitFailed(
            AssociationReviewReducers.ReduceSubmitStarted(AssociationReviewReducers.ReduceDecisionRequested(recovered, new("defer"))),
            new("idempotency_conflict_association_decision") { OriginatingLoad = recovered.CurrentLoad });
        var conflictReload = AssociationReviewReducers.ReduceLoad(conflictState, new(review.AssociationId));
        AssociationReviewReducers.ReduceLoaded(conflictReload, new(review with { SourceVersion = 2 }) { OriginatingLoad = conflictReload.CurrentLoad })
            .DecisionNote.ShouldBeEmpty();
    }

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
