using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

using Hexalith.ChatBot.UI.Components.Governed;
using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.Services;
using Hexalith.ChatBot.UI.State.AssociationReview;
using Hexalith.ChatBot.UI.State.ProjectConversation;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

using Shouldly;

namespace Hexalith.ChatBot.UI.Tests;

public sealed class AssociationReviewRenderingTests
{
    private static AssociationReviewModel Review => new(
        "association", "intake", "mailbox", "conversation", null, "NeedsReview", "ambiguous",
        "within", 0.6, [], [], [], [], [], "policy.v1", "kernel.v1", DateTimeOffset.UnixEpoch,
        "m365-mailbox-intake", "metadata_only", "collaboration_input", "schema.v1", 1, "correlation");

    [Theory]
    [InlineData(null)]
    [InlineData("candidate-required")]
    [InlineData("association-review-note-invalid")]
    [InlineData("association-review-note-too-long")]
    [InlineData("correction-target-required")]
    public async Task RepeatedActionPanelsShouldKeepLabelsAndDescriptionsLocalAndStable(string? validation)
    {
        string html = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = Review,
            [nameof(ChatBotAssociationReviewActions.CanCorrect)] = validation != "association-review-note-invalid",
            [nameof(ChatBotAssociationReviewActions.ValidationErrorCode)] = validation,
            [nameof(ChatBotAssociationReviewActions.CandidateGroupId)] = "association-candidate-radio-0",
        });
        string[] panels = Regex.Split(html, "(?=<section class=\"chatbot-association-actions\")")
            .Where(part => part.StartsWith("<section", StringComparison.Ordinal)).ToArray();
        panels.Length.ShouldBe(2);
        AssertUniqueIds(html);
        foreach (string panel in panels)
        {
            AssertReferencesResolve(panel);
            panel.ShouldContain("class=\"chatbot-governed-action__reason\"");
            Regex.Matches(panel, "class=\"chatbot-association-action-wrap\"").Count.ShouldBe(3);
            panel.ShouldNotContain("association-action-mark-needs-review");
            bool showingCorrection = validation != "association-review-note-invalid";
            Regex.Matches(panel, "<(?:fluent-)?label[^>]*for=\"([^\"]+)\"").Count.ShouldBe(showingCorrection ? 2 : 1);
            string[] suffixes = showingCorrection
                ? ["association-decision-note", "association-correction-rationale"]
                : ["association-decision-note"];
            foreach (string suffix in suffixes)
            {
                string field = Regex.Match(panel, $"<fluent-textarea[^>]*id=\"[^\"]*{suffix}\"[^>]*>").Value;
                field.ShouldNotBeEmpty();
                string description = Regex.Match(field, "aria-describedby=\"([^\"]+)\"").Groups[1].Value;
                description.ShouldNotBeEmpty();
                bool invalid = suffix == "association-decision-note"
                    ? validation == "association-review-note-invalid"
                    : validation == "association-review-note-too-long";
                field.ShouldContain($"aria-invalid=\"{invalid.ToString().ToLowerInvariant()}\"");
                description.Contains("association-review-validation", StringComparison.Ordinal).ShouldBe(invalid);
            }
        }
    }

    /// <summary>Only the received disposition, deferred resume (disabled-with-reason when ineligible), and valid envelope annotation have controls outside review.</summary>
    [Theory]
    [InlineData("Received", null, "skip", false)]
    [InlineData("Rejected", "01ARZ3NDEKTSV4RRFFQ69G5FAW", "annotate", false)]
    [InlineData("Rejected", "invalid", null, false)]
    [InlineData("Deferred", null, "resume", true)]
    public async Task OnlyTheApplicableActionIsExposed(string lifecycle, string? envelope, string? expected, bool expectDisabled)
    {
        string html = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = Review with
            {
                LifecycleState = lifecycle,
                DecisionEnvelopeId = envelope,
                DecisionEvidenceFingerprint = "capture",
            },
        });
        Regex.Matches(html, "class=\"chatbot-association-action-wrap\"").Count.ShouldBe(expected is null ? 0 : 2);
        if (expected is not null)
        {
            html.ShouldContain($"association-action-{expected}");
            if (expectDisabled)
            {
                html.ShouldContain("aria-disabled=\"true\"");
                html.ShouldContain("class=\"chatbot-governed-action__reason\"");
                html.ShouldContain("data-chatbot-deferred-escalation=\"true\"");
            }
        }
    }

    /// <summary>An annotation target does not bypass access, policy or audit restrictions.</summary>
    [Theory]
    [InlineData("not-authorized")]
    [InlineData("policy-blocked")]
    [InlineData("audit-unavailable")]
    public async Task TerminalAnnotationStaysDisabledOnDenial(string denial)
    {
        var review = Review with
        {
            LifecycleState = "Rejected",
            DecisionEnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            DisabledActionReasonCodes = ["terminal-state", "already-decided", denial],
        };
        AssociationReviewActionPolicy.DisabledReason(review, "annotate", false, null).ShouldBe(denial);
        string html = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = review,
        });
        Regex.Matches(html, "association-action-annotate\"[^>]*>\\s*<fluent-button[^>]*aria-disabled=\"true\"").Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RepeatedComparisonsShouldIsolateHeadingEmptyStateAndEvidenceIds(bool showHeading)
    {
        string empty = await RenderPairAsync<ChatBotAssociationEvidenceComparison>(new()
        {
            [nameof(ChatBotAssociationEvidenceComparison.ShowHeading)] = showHeading,
        });
        AssertUniqueIds(empty);
        AssertReferencesResolve(empty);
        Regex.Matches(empty, "<h2 ").Count.ShouldBe(showHeading ? 2 : 0);
        if (!showHeading)
        {
            Regex.Matches(empty, "<section[^>]*aria-label=\"").Count.ShouldBe(2);
        }

        AssociationCandidateModel candidate = RestrictedCandidate();
        string comparison = await RenderPairAsync<ChatBotAssociationEvidenceComparison>(new()
        {
            [nameof(ChatBotAssociationEvidenceComparison.Candidate)] = candidate,
            [nameof(ChatBotAssociationEvidenceComparison.ShowHeading)] = showHeading,
        });
        Regex.Matches(comparison, "<h2 ").Count.ShouldBe(showHeading ? 2 : 0);
        if (!showHeading)
        {
            Regex.Matches(comparison, "<section[^>]*aria-label=\"").Count.ShouldBe(2);
        }
        string rows = await RenderPairAsync<ChatBotAssociationCandidateRow>(new()
        {
            [nameof(ChatBotAssociationCandidateRow.Candidate)] = candidate,
        });
        foreach (string html in new[] { comparison, rows })
        {
            AssertUniqueIds(html);
            AssertReferencesResolve(html);
            html.ShouldNotContain("PRIVATE_REFERENCE");
            html.ShouldNotContain("PRIVATE_KIND");
            html.ShouldNotContain("PRIVATE_FINGERPRINT");
            Regex.Matches(html, "id=\"chatbot-evidence-[^\"]+-reason\"").Count.ShouldBe(4);
        }

        // Opaque values remain encoded <code>; confidence display remains ordinary Fluent text.
        comparison.ShouldContain("<code class=\"chatbot-code\">project-&lt;safe&gt;</code>");
        WebUtility.HtmlDecode(comparison).ShouldContain("Visible <candidate>");
        comparison.ShouldNotContain("<candidate>");
        string confidence = .5.ToString("P0", System.Globalization.CultureInfo.CurrentCulture);
        WebUtility.HtmlDecode(comparison).ShouldContain(confidence);
        CodeValues(comparison).ShouldNotContain(confidence);
        Regex.Matches(rows, "class=\"[^\"]*\\bchatbot-association-candidate\\b[^\"]*\"").Count.ShouldBe(2);
        Regex.Matches(rows, "class=\"chatbot-association-candidate__evidence\"").Count.ShouldBe(2);
        Regex.Matches(comparison, "class=\"chatbot-association-comparison__panel\"").Count.ShouldBe(2);
    }

    private static AssociationCandidateModel RestrictedCandidate()
    {
        AssociationEvidenceModel restricted = new("PRIVATE_REFERENCE", "PRIVATE_FINGERPRINT", "PRIVATE_KIND", ChatBotEvidenceState.Redacted, "Restricted evidence");
        return new("project-<safe>", "Visible <candidate>", .5, 1, ["safe-reason"], [restricted, restricted], false);
    }

    [Theory]
    [InlineData(ChatBotEvidenceState.Available)]
    [InlineData(ChatBotEvidenceState.Redacted)]
    [InlineData(ChatBotEvidenceState.Unauthorized)]
    [InlineData(ChatBotEvidenceState.Unavailable)]
    public async Task SharedEvidenceDisplayShouldExposeOnlyAvailableMetadata(ChatBotEvidenceState state)
    {
        AssociationCandidateModel candidate = RestrictedCandidate() with
        {
            Evidence = [new("REFERENCE<sentinel>", "FINGERPRINT_SENTINEL", "KIND<sentinel>", state, "Unavailable")],
        };
        EventCallback<(AssociationCandidateModel Candidate, AssociationEvidenceModel Evidence, string ChipId)> open =
            EventCallback.Factory.Create<(AssociationCandidateModel, AssociationEvidenceModel, string)>(this, static _ => { });
        string comparison = await RenderPairAsync<ChatBotAssociationEvidenceComparison>(new()
        {
            [nameof(ChatBotAssociationEvidenceComparison.Candidate)] = candidate,
            [nameof(ChatBotAssociationEvidenceComparison.OnEvidenceSelected)] = open,
        });
        string row = await RenderPairAsync<ChatBotAssociationCandidateRow>(new()
        {
            [nameof(ChatBotAssociationCandidateRow.Candidate)] = candidate,
            [nameof(ChatBotAssociationCandidateRow.OnEvidenceSelected)] = open,
        });
        foreach (string html in new[] { comparison, row })
        {
            html.Contains("REFERENCE&lt;sentinel&gt;", StringComparison.Ordinal).ShouldBe(state == ChatBotEvidenceState.Available);
            html.Contains("KIND&lt;sentinel&gt;", StringComparison.Ordinal).ShouldBe(state == ChatBotEvidenceState.Available);
            html.ShouldNotContain("FINGERPRINT_SENTINEL");
            Regex.Matches(html, "aria-expanded=\"false\"").Count.ShouldBe(state == ChatBotEvidenceState.Available ? 2 : 0);
            html.ShouldNotContain("<sentinel>");
            if (state != ChatBotEvidenceState.Available)
            {
                WebUtility.HtmlDecode(html).ShouldContain(AssociationReviewTestText.Create()[ChatBotUiTextKey.AssociationReviewEvidenceRestricted]);
            }
        }
    }

    [Theory]
    [InlineData(null, null, true, "correction-source-required")]
    [InlineData("project-a", null, true, "correction-target-unchanged")]
    [InlineData("project-b", "project-a", true, "correction-target-unchanged")]
    [InlineData("project-b", null, false, null)]
    [InlineData("project-a", "project-b", false, null)]
    public async Task CorrectionActionGatesOnAuthoritativeSourceAndDistinctSelectedCandidate(
        string? priorProjectId,
        string? correctedProjectId,
        bool expectDisabled,
        string? validationCode)
    {
        var candidate = new AssociationCandidateModel(
            "project-a", "Project A", 0.9, 1, ["matched"],
            [new("ref-1", "fp-1", "rule", ChatBotEvidenceState.Available, string.Empty)], true);
        string html = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = Review with
            {
                LifecycleState = "Associated",
                CurrentProjectId = correctedProjectId ?? priorProjectId,
                CorrectionTargetProjectIds = [candidate.ProjectId],
                PriorProjectId = priorProjectId,
                CorrectedProjectId = correctedProjectId,
                Candidates = [candidate],
            },
            [nameof(ChatBotAssociationReviewActions.SelectedCandidate)] = candidate,
            [nameof(ChatBotAssociationReviewActions.CanCorrect)] = true,
            [nameof(ChatBotAssociationReviewActions.SelectedCorrectionTargetId)] = candidate.ProjectId,
            [nameof(ChatBotAssociationReviewActions.PriorProjectId)] = priorProjectId,
            [nameof(ChatBotAssociationReviewActions.CorrectedProjectId)] = correctedProjectId,
            [nameof(ChatBotAssociationReviewActions.ValidationErrorCode)] = validationCode,
        });
        int disabledCount = Regex.Matches(html, "association-correction-submit\"[^>]*>\\s*<fluent-button[^>]*aria-disabled=\"true\"").Count;
        disabledCount.ShouldBe(expectDisabled ? 2 : 0);
        if (validationCode is not null)
        {
            html.ShouldContain("data-chatbot-validation-summary=\"true\"");
            string rationaleField = Regex.Match(html, "<fluent-textarea[^>]*id=\"[^\"]*association-correction-rationale\"[^>]*>").Value;
            // Source and target validation errors must not falsely blame the rationale textarea.
            rationaleField.ShouldContain("aria-invalid=\"false\"");
        }
    }

    [Fact]
    public async Task IneligibleViewerWithPredecessorAssociationIdDoesNotSeeSpuriousCorrectionStatusPanel()
    {
        var candidate = new AssociationCandidateModel(
            "project-a", "Project A", 0.9, 1, ["matched"],
            [new("ref-1", "fp-1", "rule", ChatBotEvidenceState.Available, string.Empty)], true);
        string html = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = Review with
            {
                LifecycleState = "Associated",
                PriorProjectId = "project-a",
                PredecessorAssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                Candidates = [candidate],
            },
            [nameof(ChatBotAssociationReviewActions.SelectedCandidate)] = candidate,
            [nameof(ChatBotAssociationReviewActions.CanCorrect)] = false,
            [nameof(ChatBotAssociationReviewActions.PredecessorAssociationId)] = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
        });

        html.ShouldNotContain("association-correction-status");
        WebUtility.HtmlDecode(html).ShouldNotContain(
            AssociationReviewTestText.Create()[ChatBotUiTextKey.AssociationReviewCorrectionStatusProjectionPending]);
    }

    [Fact]
    public async Task CorrectionDisplayTextShouldStayEncodedAndOutsideCodeElements()
    {
        const string owner = "Owner <reviewer>";
        string html = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = Review,
            [nameof(ChatBotAssociationReviewActions.CanCorrect)] = true,
            [nameof(ChatBotAssociationReviewActions.ResponsibleOwnerRole)] = owner,
        });
        html.ShouldContain("Owner &lt;reviewer&gt;");
        html.ShouldNotContain("<reviewer>");
        CodeValues(html).ShouldNotContain(owner);
    }

    [Fact]
    public async Task RevealingCorrectionAndValidationShouldPreserveSurvivingIdsAndLocalReferences()
    {
        await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = Review,
        }, new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = Review,
            [nameof(ChatBotAssociationReviewActions.CanCorrect)] = true,
            [nameof(ChatBotAssociationReviewActions.ValidationErrorCode)] = "correction-target-required",
        }, (before, after) =>
        {
            AssertSurvivingIds(before, after, "association-actions-title", "association-decision-note", "association-decision-note-counter");
            foreach (string panel in Regex.Split(after, "(?=<section class=\"chatbot-association-actions\")")
                .Where(part => part.StartsWith("<section", StringComparison.Ordinal)))
            {
                AssertReferencesResolve(panel);
            }
        });
    }

    [Fact]
    public async Task CandidateAndEvidenceChangesShouldPreserveInstanceIdentity()
    {
        AssociationCandidateModel candidate = RestrictedCandidate();
        await RenderPairAsync<ChatBotAssociationEvidenceComparison>(new(), new()
        {
            [nameof(ChatBotAssociationEvidenceComparison.Candidate)] = candidate,
        }, (before, after) => AssertSurvivingIds(before, after, "association-comparison-title"));

        await RenderPairAsync<ChatBotAssociationCandidateRow>(new()
        {
            [nameof(ChatBotAssociationCandidateRow.Candidate)] = candidate,
        }, new()
        {
            [nameof(ChatBotAssociationCandidateRow.Candidate)] = candidate with { ProjectId = "next-project", Evidence = [candidate.Evidence[0]] },
        }, (before, after) =>
        {
            AssertSurvivingIds(before, after, "evidence-0-reason");
            AssertReferencesResolve(after);
            after.ShouldNotContain("evidence-1-reason");
        });
    }

    [Fact]
    public async Task CandidateRowExposesSafeProjectIdConsequenceAriaDescribedByAndDeduplicatesSharedFreshness()
    {
        DateTimeOffset observed = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        AssociationEvidenceModel shared = new("mailbox:shared-ref", "fp-shared", "subject", ChatBotEvidenceState.Available, string.Empty)
        {
            FreshnessState = "fresh",
            ObservedAtUtc = observed,
            IsRestricted = false,
        };
        AssociationEvidenceModel unique = new("mailbox:unique-ref", "fp-unique", "thread", ChatBotEvidenceState.Available, string.Empty)
        {
            FreshnessState = "stale",
            ObservedAtUtc = observed,
            IsRestricted = false,
        };
        AssociationCandidateModel candidate = new(
            "project-alpha-01",
            "Project Alpha",
            0.84,
            1,
            ["explicit-project-identifier-matched"],
            [shared, shared, unique],
            true);

        string html = await RenderPairAsync<ChatBotAssociationCandidateRow>(new()
        {
            [nameof(ChatBotAssociationCandidateRow.Candidate)] = candidate,
            [nameof(ChatBotAssociationCandidateRow.ThresholdBand)] = "ambiguous",
            [nameof(ChatBotAssociationCandidateRow.FreshnessIndicatorKeys)] = new HashSet<(string, string)> { (unique.Reference, unique.Fingerprint) },
        });

        AssertUniqueIds(html);
        AssertReferencesResolve(html);
        html.ShouldContain("<code class=\"chatbot-code\">project-alpha-01</code>");
        html.ShouldContain("Selecting this project prepares it for confirmation without committing an association.");
        Regex.Matches(html, "role=\"radio\"[^>]*aria-describedby=\"[^\"]+-body [^\"]+-evidence\"").Count.ShouldBe(2);
        // Only unique-ref is in FreshnessIndicatorKeys, so exactly 1 freshness badge renders per rendered instance (2 total for pair).
        Regex.Matches(html, "data-chatbot-evidence-freshness=").Count.ShouldBe(2);
        html.ShouldNotContain("data-chatbot-evidence-freshness=\"fresh\"");
        html.ShouldContain("data-chatbot-evidence-freshness=\"stale\"");
    }

    [Fact]
    public async Task ValidationFixButtonRendersOutsideStatusBannerInsideValidationSummaryWrapper()
    {
        string html = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = Review,
            [nameof(ChatBotAssociationReviewActions.CanCorrect)] = false,
            [nameof(ChatBotAssociationReviewActions.ValidationErrorCode)] = "association-review-note-invalid",
        });

        AssertUniqueIds(html);
        AssertReferencesResolve(html);
        // The fix button is a sibling AFTER the closing </fluent-message-bar> tag inside the validation summary wrapper.
        Regex.Matches(html, "</fluent-message-bar>\\s*<fluent-button[^>]*id=\"[^\"]+-association-fix-validation\"").Count.ShouldBe(2);
    }

    [Fact]
    public async Task CandidateRequiredWithoutRenderedCandidateTargetOmitsFixButton()
    {
        string html = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = Review,
            [nameof(ChatBotAssociationReviewActions.CandidateGroupId)] = null,
            [nameof(ChatBotAssociationReviewActions.ValidationErrorCode)] = "candidate-required",
        });

        AssertUniqueIds(html);
        AssertReferencesResolve(html);
        html.ShouldContain("data-chatbot-validation-summary=\"true\"");
        html.ShouldNotContain("association-fix-validation");
    }

    [Fact]
    public async Task CorrectingLifecycleRendersPredecessorSuccessorAiBlockWithoutClaimingCompletion()
    {
        AssociationReviewModel correctingReview = Review with
        {
            LifecycleState = "Correcting",
            PriorProjectId = "project-alpha-01",
            CorrectedProjectId = "project-beta-02",
            PredecessorAssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            SupersedesAssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            SupersedingCorrectionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV:correction:3",
            DownstreamImpactStatus = "correcting",
            PropagationStatus = "correcting",
            IsCorrectedContextStale = true,
            SafeNextAction = "wait-for-propagation",
        };

        string html = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = correctingReview,
            [nameof(ChatBotAssociationReviewActions.CanCorrect)] = false,
            [nameof(ChatBotAssociationReviewActions.PriorProjectId)] = correctingReview.PriorProjectId,
            [nameof(ChatBotAssociationReviewActions.CorrectedProjectId)] = correctingReview.CorrectedProjectId,
            [nameof(ChatBotAssociationReviewActions.DownstreamImpactStatus)] = correctingReview.DownstreamImpactStatus,
            [nameof(ChatBotAssociationReviewActions.PropagationStatus)] = correctingReview.PropagationStatus,
            [nameof(ChatBotAssociationReviewActions.IsCorrectedContextStale)] = true,
            [nameof(ChatBotAssociationReviewActions.SafeNextAction)] = correctingReview.SafeNextAction,
        });

        AssertUniqueIds(html);
        AssertReferencesResolve(html);
        html.ShouldContain("01ARZ3NDEKTSV4RRFFQ69G5FAV:correction:3");
        html.ShouldContain("01ARZ3NDEKTSV4RRFFQ69G5FAV");
        html.ShouldContain("project-alpha-01");
        html.ShouldContain("project-beta-02");
        html.ShouldNotContain("association-correction-submit");
        html.ShouldNotContain("Correction complete");
    }

    [Fact]
    public async Task CorrectionValidationErrorsAreFieldScopedBetweenTargetAndRationale()
    {
        AssociationReviewModel associatedReview = Review with
        {
            LifecycleState = "Associated",
            PriorProjectId = "project-alpha-01",
        };

        string targetInvalidHtml = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = associatedReview,
            [nameof(ChatBotAssociationReviewActions.CanCorrect)] = true,
            [nameof(ChatBotAssociationReviewActions.ValidationErrorCode)] = "correction-target-unchanged",
        });
        targetInvalidHtml.ShouldContain("data-chatbot-validation-summary=\"true\"");
        targetInvalidHtml.ShouldContain("aria-invalid=\"false\"");

        string rationaleInvalidHtml = await RenderPairAsync<ChatBotAssociationReviewActions>(new()
        {
            [nameof(ChatBotAssociationReviewActions.Review)] = associatedReview,
            [nameof(ChatBotAssociationReviewActions.CanCorrect)] = true,
            [nameof(ChatBotAssociationReviewActions.ValidationErrorCode)] = "association-review-note-invalid",
        });
        rationaleInvalidHtml.ShouldContain("data-chatbot-validation-summary=\"true\"");
        rationaleInvalidHtml.ShouldContain("aria-invalid=\"true\"");
    }

    [Theory]
    [InlineData("en-US", "Correction-derived learned signals", "Learned dataset version", "Calibration run", "Learned signal outcome")]
    [InlineData("fr-FR", "Signaux appris issus des corrections", "Version du jeu appris", "Exécution de calibration", "Résultat du signal appris")]
    public async Task WhyProjectPanelAndComparisonRenderCompactM1LearnedSignalMetadataInEnAndFr(
        string cultureName,
        string expectedTitle,
        string expectedDatasetLabel,
        string expectedCalibrationLabel,
        string expectedReasonLabel)
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo target = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = target;
            CultureInfo.CurrentUICulture = target;

            AssociationLearnedSignalModel learned = new(
                "association-learned.dataset.m1.v1",
                "01ARZ3NDEKTSV4RRFFQ69G5FAV:correction:3",
                "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                "policy-m1-v1",
                "conversation-thread-correction",
                "bounded-m1-candidate",
                0.20,
                0.15,
                "eval-run-m1-2026-06",
                "metadata_only",
                "correction-learned-signal-applied");

            AssociationLearnedSignalModel small = learned with
            {
                SourceCorrectionId = "01ARZ3NDEKTSV4RRFFQ69G5FAV:correction:4",
                AppliedContribution = 0.0004,
            };
            ProjectAssociationWhyPanelModel whyModel = new(
                "project-002",
                "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                "mailbox-001",
                "conv-001",
                "thread-001",
                "NeedsReview",
                "candidates-generated",
                "ambiguous",
                0.79,
                "policy-m1-v1",
                "association-learned.kernel.m1.v1",
                new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero),
                "system-scorer",
                "system",
                "m365-mailbox-intake",
                "metadata_only",
                "chatbot.association-routing-status.v1",
                1,
                "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                ["correction-learned-signal-applied"],
                [new("thread", "correction", "thread-01", "fp-01", "ref-01", "available", "metadata_only", "fresh", 0.000456)],
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                false,
                null,
                null,
                false,
                "review")
            {
                LearnedSignalEvaluations = [learned, small],
            };

            string whyHtml = WebUtility.HtmlDecode(await RenderSingleAsync<ChatBotWhyProjectPanel>(new()
            {
                [nameof(ChatBotWhyProjectPanel.Panel)] = whyModel,
            }));

            whyHtml.ShouldContain("data-chatbot-learned-signals=\"metadata-only\"");
            whyHtml.ShouldContain("data-chatbot-learned-signal-reason=\"correction-learned-signal-applied\"");
            whyHtml.ShouldContain(expectedTitle);
            whyHtml.ShouldContain(expectedDatasetLabel);
            whyHtml.ShouldContain(expectedCalibrationLabel);
            whyHtml.ShouldContain(expectedReasonLabel);
            whyHtml.ShouldContain("association-learned.dataset.m1.v1");
            whyHtml.ShouldContain("01ARZ3NDEKTSV4RRFFQ69G5FAV:correction:3");
            whyHtml.ShouldContain("eval-run-m1-2026-06");
            whyHtml.ShouldContain("0.15");
            whyHtml.ShouldContain("0.0004<");
            whyHtml.ShouldContain("0.000456<");

            AssociationCandidateModel candidate = new(
                "project-002",
                "Project Beta",
                0.79,
                1,
                ["correction-learned-signal-applied"],
                [],
                false)
            {
                LearnedSignals = [learned, small],
            };

            string comparisonHtml = WebUtility.HtmlDecode(await RenderSingleAsync<ChatBotAssociationEvidenceComparison>(new()
            {
                [nameof(ChatBotAssociationEvidenceComparison.Candidate)] = candidate,
                [nameof(ChatBotAssociationEvidenceComparison.ThresholdBand)] = "ambiguous",
            }));

            comparisonHtml.ShouldContain("data-chatbot-candidate-learned-provenance=\"metadata-only\"");
            comparisonHtml.ShouldContain(expectedTitle);
            comparisonHtml.ShouldContain(expectedDatasetLabel);
            comparisonHtml.ShouldContain(expectedCalibrationLabel);
            comparisonHtml.ShouldContain("association-learned.dataset.m1.v1");
            comparisonHtml.ShouldContain("01ARZ3NDEKTSV4RRFFQ69G5FAV:correction:3");
            comparisonHtml.ShouldContain("eval-run-m1-2026-06");
            comparisonHtml.ShouldContain("0.0004<");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static async Task<string> RenderSingleAsync<T>(Dictionary<string, object?> parameters)
        where T : IComponent
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, AssociationRenderJsRuntime>();
        services.AddSingleton<ChatBotUiTextLocalizer>();
        services.AddSingleton<ChatBotCultureFormatter>();
        services.AddSingleton<ChatBotAnnouncementDeduplicationState>();
        ServiceProvider provider = services.BuildServiceProvider();
        await using var providerLifetime = provider.ConfigureAwait(false);
        using HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(parameters)).ConfigureAwait(true);
            return root.ToHtmlString();
        }).ConfigureAwait(true);
    }

    private static async Task<string> RenderPairAsync<T>(Dictionary<string, object?> parameters,
        Dictionary<string, object?>? updated = null, Action<string, string>? assertTransition = null)
        where T : IComponent
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, AssociationRenderJsRuntime>();
        services.AddSingleton<ChatBotUiTextLocalizer>();
        services.AddSingleton<ChatBotCultureFormatter>();
        services.AddSingleton<ChatBotAnnouncementDeduplicationState>();
        ServiceProvider provider = services.BuildServiceProvider();
        await using var providerLifetime = provider.ConfigureAwait(false);
        using HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        List<IComponent> instances = [];
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<FluentStack>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(FluentStack.ChildContent)] = (RenderFragment)(builder =>
                {
                    for (int index = 0; index < 2; index++)
                    {
                        builder.OpenComponent<T>(0);
                        foreach ((string name, object? value) in parameters)
                        {
                            builder.AddAttribute(1, name, value);
                        }
                        builder.AddComponentReferenceCapture(2, instance => instances.Add((IComponent)instance));
                        builder.CloseComponent();
                    }
                }),
            })).ConfigureAwait(true);
            string before = root.ToHtmlString();
            foreach (IComponent instance in instances)
            {
                await instance.SetParametersAsync(ParameterView.Empty).ConfigureAwait(true);
            }

            string after = root.ToHtmlString();
            Ids(after).ShouldBe(Ids(before), "component IDs must survive rerenders");
            if (updated is not null)
            {
                foreach (IComponent instance in instances)
                {
                    await instance.SetParametersAsync(ParameterView.FromDictionary(updated)).ConfigureAwait(true);
                }

                after = root.ToHtmlString();
                AssertUniqueIds(after);
                assertTransition?.Invoke(before, after);
            }

            return after;
        }).ConfigureAwait(true);
    }

    private static string[] Ids(string html)
        => Regex.Matches(html, "(?<![\\w-])id=\"([^\"]+)\"").Select(match => match.Groups[1].Value).ToArray();

    private static string[] CodeValues(string html)
        => Regex.Matches(html, "<code[^>]*>(.*?)</code>").Select(match => WebUtility.HtmlDecode(match.Groups[1].Value)).ToArray();

    private static void AssertSurvivingIds(string before, string after, params string[] suffixes)
    {
        foreach (string suffix in suffixes)
        {
            string[] original = Ids(before).Where(id => id.EndsWith(suffix, StringComparison.Ordinal)).ToArray();
            original.Length.ShouldBe(2);
            Ids(after).Where(id => id.EndsWith(suffix, StringComparison.Ordinal)).ShouldBe(original);
        }
    }

    private static void AssertUniqueIds(string html)
    {
        string[] ids = Ids(html);
        ids.ShouldNotBeEmpty();
        ids.Distinct(StringComparer.Ordinal).Count().ShouldBe(ids.Length);
    }

    private static void AssertReferencesResolve(string html)
    {
        string[] ids = Ids(html);
        foreach (Match attribute in Regex.Matches(html, "(?:aria-labelledby|aria-describedby|for)=\"([^\"]+)\""))
        {
            foreach (string reference in attribute.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                ids.Count(id => id == reference).ShouldBe(1, $"{reference} must resolve once within this component");
            }
        }
    }
}
