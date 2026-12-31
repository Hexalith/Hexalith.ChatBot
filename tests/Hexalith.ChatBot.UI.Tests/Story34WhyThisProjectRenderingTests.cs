using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

using Hexalith.ChatBot.UI.Components.Governed;
using Hexalith.ChatBot.UI.Design;
using Hexalith.ChatBot.UI.Localization;
using Hexalith.ChatBot.UI.State.AssociationReview;
using Hexalith.ChatBot.UI.State.ProjectConversation;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

using Shouldly;

namespace Hexalith.ChatBot.UI.Tests;

/// <summary>
/// Story 3.4 UI rendering and off-surface parity tests covering AC1–AC5 in EN and FR.
/// </summary>
public sealed class Story34WhyThisProjectRenderingTests
{
    private const string AssociationId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string PredecessorId = "01ARZ3NDEKTSV4RRFFQ69G5FA1";
    private const string SuccessorId = "01ARZ3NDEKTSV4RRFFQ69G5FA2";
    private const string IntakeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 6, 20, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("en-US", "Authoritative source evidence", "Explanatory derived decision and policy", "Active T_high threshold", "No conflicting deterministic evidence", "no AI inference participated")]
    [InlineData("fr-FR", "Preuves sources faisant autorité", "Explication dérivée de la décision et de la politique", "Seuil actif T_high", "Aucune preuve déterministe contradictoire", "aucune inférence IA n’a participé")]
    public async Task AutomaticAssociationShouldSeparateAuthoritativeEvidenceFromDerivedExplanationAndHideUnparticipatedLearnedSignals(
        string cultureName,
        string expectedAuthoritativeHeading,
        string expectedDerivedHeading,
        string expectedTHighLabel,
        string expectedConflictFree,
        string expectedNoAiPhrase)
    {
        AssociationLearnedSignalModel unparticipated = new(
            "learned-dataset.m1.v1",
            "corr-unparticipated",
            AssociationId,
            "policy-m0-v1",
            "thread-correction",
            "feat-1",
            0.20,
            0.0,
            "eval-run-1",
            "metadata_only",
            "correction-learned-signal-disabled");

        ProjectAssociationWhyPanelModel model = BaseModel() with
        {
            CandidateVisibilityRule = "current-project-only",
            ActiveHighThreshold = 0.90,
            RequiredEvidenceClasses = ["explicit-project-identifier"],
            EvidenceConflictFree = true,
            ExplanationAiInferenceUsed = false,
            CorrectionInfluenceParticipated = false,
            LearnedSignalEvaluations = [unparticipated],
        };

        string html = await RenderInCultureAsync(model, cultureName);

        html.ShouldContain("data-chatbot-why-evidence-channel=\"authoritative\"");
        html.ShouldContain("data-chatbot-why-explanation-channel=\"derived\"");
        html.ShouldContain("data-chatbot-why-auto-deterministic=\"true\"");
        html.ShouldContain("data-chatbot-why-ai-inference=\"false\"");
        html.ShouldContain("data-chatbot-why-correction-influence=\"false\"");
        html.ShouldContain(expectedAuthoritativeHeading);
        html.ShouldContain(expectedDerivedHeading);
        html.ShouldContain(expectedTHighLabel);
        html.ShouldContain(expectedConflictFree);
        html.ShouldContain(expectedNoAiPhrase);
        html.ShouldContain("current-project-only");
        html.ShouldContain("association-thresholds.m0.default.v1");
        html.ShouldContain("association-deterministic.kernel.m0.v3");
        html.ShouldNotContain("data-chatbot-learned-signals=\"metadata-only\"");
        html.ShouldNotContain("corr-unparticipated");
    }

    [Fact]
    public async Task EvidenceReferencesShouldShowSingleFreshnessIndicatorTimestampAndExpiredDecisionEffect()
    {
        ProjectAssociationWhyPanelModel model = BaseModel() with
        {
            DisabledActionReasonCodes = ["evidence-expired"],
            Evidence =
            [
                new("explicit", "explicit-project-identifier", "PRJ-ALPHA", "fp-fresh", "explicit:alpha", "available", "metadata_only", "fresh", 0.92)
                {
                    ObservedAtUtc = BaseTimeUtc,
                },
                new("routing", "mailbox-routing-rule", "RULE-01", "fp-stale", "rule:01", "available", "metadata_only", "stale", 0.65)
                {
                    ObservedAtUtc = BaseTimeUtc.AddMinutes(-10),
                },
                new("thread", "conversation-thread-identifier", "THREAD-09", "fp-exp", "thread:09", "available", "metadata_only", "expired", 0.55)
                {
                    ObservedAtUtc = BaseTimeUtc.AddMinutes(-45),
                    ExpiresAtUtc = BaseTimeUtc.AddMinutes(-15),
                },
            ],
        };

        string html = await RenderInCultureAsync(model, "en-US", includeRetry: true);

        // Exactly one freshness indicator per evidence reference (3 references -> 3 freshness indicators).
        Regex.Matches(html, "data-chatbot-evidence-freshness=\"(fresh|stale|expired)\"").Count.ShouldBe(3);
        html.ShouldContain("data-chatbot-evidence-freshness=\"fresh\"");
        html.ShouldContain("data-chatbot-evidence-freshness=\"stale\"");
        html.ShouldContain("data-chatbot-evidence-freshness=\"expired\"");
        html.ShouldContain("data-chatbot-why-evidence-expired=\"true\"");
        html.ShouldContain("evidence-expired");
        html.ShouldContain("data-chatbot-why-expired-refresh=\"true\"");
        html.ShouldContain("Open association review");
        html.ShouldContain($"/association-review/{AssociationId}");
        html.ShouldContain("<time");
    }

    [Fact]
    public async Task CorrectedAssociationShouldRenderOriginalDecisionPredecessorSuccessorLinksPropagationAndAiContextBlock()
    {
        ProjectAssociationWhyPanelModel model = BaseModel() with
        {
            LifecycleState = "CorrectionDelayed",
            Outcome = "candidates-generated",
            DecisionKind = "associate",
            CorrectionKind = "project-reassignment",
            CorrectionActorId = "reviewer-lead",
            CorrectionActorType = "human",
            CorrectedAt = BaseTimeUtc.AddMinutes(-5),
            PredecessorAssociationId = PredecessorId,
            SupersededByAssociationId = SuccessorId,
            SupersedingCorrectionId = "corr-42",
            PropagationStatus = "delayed",
            DownstreamImpactStatus = "pending",
            IsCorrectedContextStale = true,
            AiContextBlocked = true,
            RequiredStoreKeys = ["association-routing", "ai-context-readiness", "folder-record"],
            CompletedStoreKeys = ["association-routing"],
            FailedStoreKeys = ["folder-record"],
            PropagationProgressNumerator = 1,
            PropagationProgressDenominator = 3,
            PermittedRationaleSummary = "Confirmed project reassignment by project owner.",
            OriginalDecisionSummary = new ProjectAssociationOriginalDecisionModel(
                "auto-associated",
                "auto",
                0.94,
                "association-thresholds.m0.default.v1",
                "association-deterministic.kernel.m0.v3",
                BaseTimeUtc.AddMinutes(-20),
                "metadata_only",
                ["explicit-project-identifier-matched"],
                "associate",
                "system-scorer",
                "system"),
        };

        string html = await RenderInCultureAsync(model, "en-US");

        html.ShouldContain("data-chatbot-why-original-decision=\"immutable\"");
        html.ShouldContain("Preserved original decision");
        html.ShouldContain("data-chatbot-why-permitted-rationale=\"true\"");
        html.ShouldContain("Confirmed project reassignment by project owner.");
        html.ShouldContain($"data-chatbot-correction-link=\"association:{PredecessorId}\"");
        html.ShouldContain($"data-chatbot-correction-link=\"association:{SuccessorId}\"");
        html.ShouldContain("data-chatbot-why-ai-context-blocked=\"true\"");
        html.ShouldContain("AI context remains blocked");
        html.ShouldContain("project-reassignment");
        html.ShouldContain("reviewer-lead");
        html.ShouldContain("1/3: association-routing");
        html.ShouldContain("ai-context-readiness, folder-record");
        html.ShouldContain("folder-record");
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public async Task RedactedEvidenceAndUnsafeTokensShouldBeSuppressedAcrossDomAriaAndAllFiveOffSurfaceContracts(string cultureName)
    {
        const string secretDisplay = "SECRET-CLIENT-MATTER-999";
        const string secretRef = "secret:hidden-project-xyz";
        const string secretFingerprint = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";
        const string unsafeEmailActor = "leaked.actor@contoso.com";

        ProjectAssociationWhyEvidenceModel redactedEvidence = new(
            "explicit",
            "explicit-project-identifier",
            secretDisplay,
            secretFingerprint,
            secretRef,
            "redacted",
            "redacted",
            "fresh",
            0.88)
        {
            ObservedAtUtc = BaseTimeUtc,
        };

        ProjectAssociationWhyPanelModel model = BaseModel() with
        {
            DecisionActorId = unsafeEmailActor,
            PermittedRationaleSummary = "Contact secret@contoso.com for details",
            DecisionNoteRedactionState = "redacted",
            Evidence = [redactedEvidence],
        };

        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            string html = await RenderInCultureAsync(model, cultureName);
            html.ShouldNotContain(secretDisplay);
            html.ShouldNotContain(secretRef);
            html.ShouldNotContain(secretFingerprint);
            html.ShouldNotContain(unsafeEmailActor);
            html.ShouldNotContain("secret@contoso.com");
            html.ShouldContain("data-chatbot-off-surface-kind=\"EvidenceCopy\"");
            html.ShouldContain("data-chatbot-why-rationale-redacted=\"true\"");

            using ServiceProvider provider = BuildUiServices(cultureName);
            ChatBotUiTextLocalizer uiText = provider.GetRequiredService<ChatBotUiTextLocalizer>();
            ChatBotCultureFormatter formatter = provider.GetRequiredService<ChatBotCultureFormatter>();
            ChatBotWhyProjectOffSurfaceProjection projection = ChatBotWhyProjectOffSurfaceProjection.Create(model, uiText, formatter);
            string[] forbidden = [secretDisplay, secretRef, secretFingerprint, unsafeEmailActor, "secret@contoso.com"];

            foreach (ChatBotOffSurfaceAffordanceKind kind in Enum.GetValues<ChatBotOffSurfaceAffordanceKind>())
            {
                ChatBotOffSurfaceAffordanceContract panelContract = projection.BuildPanelContract(kind, uiText, forbidden);
                panelContract.IsSafeForOffSurfaceUse.ShouldBeTrue($"Panel {kind} must stay safe in {cultureName}");

                ChatBotOffSurfaceAffordanceContract evidenceContract = projection.BuildEvidenceContract(redactedEvidence, uiText, formatter, kind, forbidden);
                evidenceContract.IsSafeForOffSurfaceUse.ShouldBeTrue($"Evidence {kind} must stay safe in {cultureName}");
                evidenceContract.RedactionState.ShouldBe(ChatBotOffSurfaceRedactionState.Redacted);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static ProjectAssociationWhyPanelModel BaseModel()
        => new(
            "project-alpha",
            AssociationId,
            IntakeId,
            "mailbox-001",
            "conv-001",
            "thread-001",
            "Associated",
            "auto-associated",
            "auto",
            0.94,
            "association-thresholds.m0.default.v1",
            "association-deterministic.kernel.m0.v3",
            BaseTimeUtc,
            "system-scorer",
            "system",
            "m365-mailbox-intake",
            "metadata_only",
            "chatbot.association-routing-status.v1",
            1,
            CorrelationId,
            ["explicit-project-identifier-matched", "required-evidence-present"],
            [
                new ProjectAssociationWhyEvidenceModel(
                    "explicit",
                    "explicit-project-identifier",
                    "PRJ-ALPHA",
                    new string('a', 64),
                    "explicit:project-alpha",
                    "available",
                    "metadata_only",
                    "fresh",
                    0.94)
                {
                    ObservedAtUtc = BaseTimeUtc,
                },
            ],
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
            "none");

    private static ServiceProvider BuildUiServices(string cultureName)
    {
        CultureInfo target = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = target;
        CultureInfo.CurrentUICulture = target;

        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddFluentUIComponents();
        _ = services.AddSingleton<IJSRuntime>(new NoOpJsRuntime());
        _ = services.AddSingleton<ChatBotCultureFormatter>();
        _ = services.AddSingleton<ChatBotUiTextLocalizer>();
        return services.BuildServiceProvider();
    }

    private static async Task<string> RenderInCultureAsync(
        ProjectAssociationWhyPanelModel model,
        string cultureName,
        bool includeRetry = false)
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            ServiceProvider provider = BuildUiServices(cultureName);
            await using (provider.ConfigureAwait(false))
            {
                HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
                await using (renderer.ConfigureAwait(false))
                {
                    Dictionary<string, object?> parameters = new()
                    {
                        [nameof(ChatBotWhyProjectPanel.Panel)] = model,
                    };
                    if (includeRetry)
                    {
                        parameters[nameof(ChatBotWhyProjectPanel.OnRetry)] = EventCallback.Factory.Create(new object(), static () => { });
                    }

                    string raw = await renderer.Dispatcher.InvokeAsync(async () =>
                    {
                        HtmlRootComponent output = await renderer.RenderComponentAsync<ChatBotWhyProjectPanel>(
                            ParameterView.FromDictionary(parameters)).ConfigureAwait(false);
                        return output.ToHtmlString();
                    }).ConfigureAwait(false);
                    return WebUtility.HtmlDecode(raw);
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private sealed class NoOpJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);
    }
}
