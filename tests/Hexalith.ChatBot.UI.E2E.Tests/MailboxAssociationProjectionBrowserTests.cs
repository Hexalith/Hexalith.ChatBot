using System.Net;
using System.Threading.Channels;

using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.UI.State.ProjectConversation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

using Shouldly;

using Generated = Hexalith.ChatBot.Client.Generated;
using Commands = Hexalith.ChatBot.Contracts.Commands;
using LifecycleState = Hexalith.ChatBot.Client.Generated.LifecycleState;
using GatewayContextAction = Hexalith.ChatBot.Client.Generated.MailboxAssociationContextNextAction;
using GatewayContextState = Hexalith.ChatBot.Client.Generated.MailboxAssociationContextState;

namespace Hexalith.ChatBot.UI.E2E.Tests;

/// <summary>Uses the interactive Chromium DOM to verify typed association refresh on advisory invalidation.</summary>
public sealed class MailboxAssociationProjectionBrowserTests
{
    private const string RouteId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
    private const string SubmitSelector = "[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button";
    private const string NoteSelector = "fluent-textarea[id$='association-decision-note'] textarea";

    private static async Task<IPage> OpenReviewAsync(IBrowserContext context, string baseUri, string language = "en")
    {
        await context.AddCookiesAsync([new Microsoft.Playwright.Cookie { Name = ".AspNetCore.Culture", Value = $"c={language}|uic={language}", Url = baseUri }])
            .ConfigureAwait(true);
        var page = await context.NewPageAsync().ConfigureAwait(true);
        page.SetDefaultTimeout(10_000);
        _ = await page.GotoAsync($"{baseUri}/association-review/{RouteId}").ConfigureAwait(true);
        await Assertions.Expect(page.Locator(".fluent-layout").First).ToHaveCSSAsync("display", "grid").ConfigureAwait(true);
        return page;
    }

    /// <summary>Cancellation preserves the draft. Only the protected reference is sent on confirmation.</summary>
    [Theory]
    [InlineData(false, "en", "Discard draft and submit reference", "Cancel to keep your draft")]
    [InlineData(false, "fr", "Supprimer le brouillon et envoyer la référence", "Annulez pour conserver votre brouillon")]
    [InlineData(true, "en", "Record decision", "")]
    public async Task AnnotationConfirmsDiscardOfAnUnsentDecisionNote(bool terminal, string language, string label, string warning)
    {
        const string envelope = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        Channel<Commands.IChatBotCommand> submissions = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                status.SourceVersion = 4;
                status.DecisionEnvelopeId = envelope;
                if (terminal)
                {
                    status.LifecycleState = LifecycleState.Rejected;
                    status.Candidates.Clear();
                    status.DisabledActionReasonCodes = ["terminal-state", "already-decided"];
                }
            },
            SubmissionObserved = (command, _, _) => submissions.Writer.TryWrite(command),
        });
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue();
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        var page = await OpenReviewAsync(context, fixture.BaseUri, language).ConfigureAwait(true);
        var action = page.Locator("[data-chatbot-stable-id$='association-action-annotate'] fluent-button");
        var note = page.Locator(NoteSelector);
        var submit = page.Locator(SubmitSelector);
        if (!terminal)
        {
            await note.FillAsync("Unsent draft").ConfigureAwait(true);
            await action.ClickAsync().ConfigureAwait(true);
            await Assertions.Expect(page.Locator("#association-discard-warning")).ToContainTextAsync(warning).ConfigureAwait(true);
            await page.Locator("[data-chatbot-stable-id='association-review-confirm-cancel'] fluent-button").ClickAsync().ConfigureAwait(true);
            await Assertions.Expect(note).ToHaveValueAsync("Unsent draft").ConfigureAwait(true);
            await Assertions.Expect(submit).ToHaveCountAsync(0).ConfigureAwait(true);
            submissions.Reader.TryPeek(out _).ShouldBeFalse();
        }

        await action.ClickAsync().ConfigureAwait(true);
        await page.Locator("#association-decision-reference input").FillAsync("note-ref").ConfigureAwait(true);
        await Assertions.Expect(submit).ToHaveAttributeAsync("aria-label", label).ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-accepted")).ToBeVisibleAsync().ConfigureAwait(true);
        submissions.Reader.TryRead(out var submitted).ShouldBeTrue();
        var annotation = submitted.ShouldBeOfType<Commands.AddWorkflowResolutionAnnotation>();
        annotation.AssociationId.ShouldBe(RouteId);
        annotation.EnvelopeId.ShouldBe(envelope);
        annotation.NoteReference.ShouldBe("note-ref");
        annotation.ExpectedRevision.ShouldBe(4);
        annotation.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(RouteId, 4));
        submissions.Reader.TryPeek(out _).ShouldBeFalse();
        (await page.ContentAsync().ConfigureAwait(true)).ShouldNotContain("Unsent draft");
    }

    /// <summary>Reopening the same action retains its fields only while the same round is active.</summary>
    [Fact]
    public async Task DeferralFieldsSurviveTransientFailureOnlyOnTheOriginalRound()
    {
        long revision = 1;
        TaskCompletionSource<Generated.CommandSubmissionResponse> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            PendingSubmission = pending.Task,
            ConfigureAssociationRead = status =>
            {
                status.SourceVersion = Volatile.Read(ref revision);
                status.MailboxAssociationContext = new()
                {
                    State = GatewayContextState.Current,
                    SourceVersion = status.SourceVersion,
                    CorrelationId = status.CorrelationId,
                    NextSafeAction = GatewayContextAction.None,
                };
            },
        });
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue();
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        var page = await OpenReviewAsync(context, fixture.BaseUri).ConfigureAwait(true);
        var defer = page.Locator("[data-chatbot-stable-id$='association-action-defer'] fluent-button");
        var fields = new[]
        {
            (page.Locator("#association-decision-owner input"), "reviewer"),
            (page.Locator("#association-decision-reason input"), "clarify"),
            (page.Locator("#association-decision-revisit input"), "2099-12-24 13:15"),
            (page.Locator(NoteSelector), "Draft"),
        };
        await defer.ClickAsync().ConfigureAwait(true);
        foreach (var (field, value) in fields) { await field.FillAsync(value).ConfigureAwait(true); }
        await page.Locator(SubmitSelector).ClickAsync().ConfigureAwait(true);
        foreach (var (field, _) in fields) { await Assertions.Expect(field).ToBeDisabledAsync().ConfigureAwait(true); }
        pending.SetException(new HttpRequestException("Temporary failure"));
        await Assertions.Expect(page.Locator("#association-review-failed")).ToBeVisibleAsync().ConfigureAwait(true);
        // F4: uncertain transport failure locks the active round until Refresh confirms the round is still open.
        await Assertions.Expect(defer).ToHaveCountAsync(0).ConfigureAwait(true);
        await page.Locator("#association-refresh").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-failed")).ToHaveCountAsync(0).ConfigureAwait(true);
        await defer.ClickAsync().ConfigureAwait(true);
        foreach (var (field, value) in fields) { await Assertions.Expect(field).ToHaveValueAsync(value).ConfigureAwait(true); }
        await page.Locator(SubmitSelector).ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-failed")).ToBeVisibleAsync().ConfigureAwait(true);
        Volatile.Write(ref revision, 2);
        await page.Locator("#association-refresh").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-failed")).ToHaveCountAsync(0).ConfigureAwait(true);
        await defer.ClickAsync().ConfigureAwait(true);
        foreach (var (field, _) in fields) { await Assertions.Expect(field).ToHaveValueAsync(string.Empty).ConfigureAwait(true); }
    }

    /// <summary>The confirmation and both deliveries refer to the displayed second Project.</summary>
    [Fact]
    public async Task SecondCandidateUsesItsOwnIdentityAndEvidenceOnRetry()
    {
        const string project = "01ARZ3NDEKTSV4RRFFQ69G5FBC";
        Channel<Commands.IChatBotCommand> submissions = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        int attempts = 0;
        RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                status.DecisionEvidenceFingerprint = "source";
                status.MailboxAssociationContext = new()
                {
                    State = GatewayContextState.Current,
                    SourceVersion = status.SourceVersion,
                    CorrelationId = status.CorrelationId,
                    NextSafeAction = GatewayContextAction.None,
                };
                status.Candidates.Add(new Generated.AssociationCandidate
                {
                    ProjectId = project,
                    DisplayName = "Second project",
                    Rank = 2,
                    RequiredEvidenceComplete = true,
                    EvidenceRefs = [new() { EvidenceReference = "second", EvidenceFingerprint = "fingerprint-2", EvidenceKind = "thread" }],
                });
            },
            SubmissionObserved = (command, _, _) =>
            {
                _ = submissions.Writer.TryWrite(command);
                if (Interlocked.Increment(ref attempts) == 1) { throw new HttpRequestException("Temporary failure"); }
            },
        });
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue();
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        var page = await OpenReviewAsync(context, fixture.BaseUri).ConfigureAwait(true);
        var second = page.Locator($"[data-chatbot-association-candidate='{project}']");
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            if (attempt == 2)
            {
                await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate']")).ToHaveCountAsync(0).ConfigureAwait(true);
                await page.Locator("#association-refresh").ClickAsync().ConfigureAwait(true);
                await Assertions.Expect(second).ToBeVisibleAsync().ConfigureAwait(true);
            }

            await second.ClickAsync().ConfigureAwait(true);
            await Assertions.Expect(second).ToHaveAttributeAsync("aria-checked", "true").ConfigureAwait(true);
            await page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button").ClickAsync().ConfigureAwait(true);
            var confirmation = page.Locator("#association-review-confirm");
            await Assertions.Expect(confirmation).ToContainTextAsync("Second project").ConfigureAwait(true);
            await Assertions.Expect(confirmation).ToContainTextAsync(project).ConfigureAwait(true);
            await page.Locator(SubmitSelector).ClickAsync().ConfigureAwait(true);
            await Assertions.Expect(page.Locator(attempt == 1 ? "#association-review-failed" : "#association-review-accepted"))
                .ToBeVisibleAsync().ConfigureAwait(true);
            submissions.Reader.TryRead(out var submission).ShouldBeTrue();
            var command = submission.ShouldBeOfType<Commands.AssociateEmailToProject>();
            command.ProjectId.ShouldBe(project);
            command.CandidateEvidenceFingerprint.ShouldBe("fingerprint-2");
            command.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(RouteId, 1));
        }
        submissions.Reader.TryPeek(out _).ShouldBeFalse();
    }

    /// <summary>Exercises the real confirmation form and re-reads on either side of a review round.</summary>
    [Fact]
    public async Task HumanReviewShouldDeferThenResumeOnANewRevisionWithoutOfferingWorkerActions()
    {
        const string associationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        Channel<Commands.IChatBotCommand> submissions = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        int revision = 1;
        RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                status.SourceVersion = Volatile.Read(ref revision);
                status.LifecycleState = status.SourceVersion == 3 ? LifecycleState.Deferred : LifecycleState.NeedsReview;
                status.CanResume = status.SourceVersion == 3;
                status.DecisionEvidenceFingerprint = $"capture-{status.SourceVersion}";
            },
            SubmissionObserved = (command, _, _) =>
            {
                _ = Interlocked.Add(ref revision, command is Commands.DeferEmailProjectAssociation { DecisionNote: not null } ? 2 : 1);
                _ = submissions.Writer.TryWrite(command);
            },
        });
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue();
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        IPage page = await context.NewPageAsync().ConfigureAwait(true);
        page.SetDefaultTimeout(10_000);
        _ = await page.GotoAsync($"{fixture.BaseUri}/association-review/{associationId}").ConfigureAwait(true);
        ILocator Action(string code) => page.Locator($"[data-chatbot-stable-id$='association-action-{code}'] fluent-button");
        ILocator submit = page.Locator("[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button");
        await Assertions.Expect(Action("defer")).ToBeVisibleAsync().ConfigureAwait(true);
        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display").ConfigureAwait(true))
            .ShouldBe("grid");
        await Assertions.Expect(Action("mark-needs-review")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("skip")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("resume")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("annotate")).ToHaveCountAsync(0).ConfigureAwait(true);

        await Action("defer").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(submit).ToHaveAttributeAsync("aria-disabled", "true").ConfigureAwait(true);
        await page.Locator("#association-decision-reason input").FillAsync("needs-information").ConfigureAwait(true);
        await page.Locator("#association-decision-owner input").FillAsync("reviewer").ConfigureAwait(true);
        await Assertions.Expect(submit).ToHaveAttributeAsync("aria-disabled", "true").ConfigureAwait(true);
        ILocator revisit = page.Locator("#association-decision-revisit input");
        await revisit.FillAsync("2019-12-24 13:15").ConfigureAwait(true);
        await submit.PressAsync("Enter").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-input-errors")).ToBeFocusedAsync().ConfigureAwait(true);
        // Fluent v5 exposes validation attributes on the host. Check the shadow input's accessible description as well.
        ILocator field = page.Locator("fluent-text-input[aria-describedby='association-decision-revisit-error association-input-help']");
        await Assertions.Expect(field).ToHaveAttributeAsync("aria-invalid", "true").ConfigureAwait(true);
        await Assertions.Expect(revisit).ToHaveAttributeAsync("aria-invalid", "true").ConfigureAwait(true);
        await Assertions.Expect(revisit).ToHaveAccessibleDescriptionAsync(new System.Text.RegularExpressions.Regex("Enter a future UTC")).ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-revisit-error")).ToContainTextAsync("future UTC").ConfigureAwait(true);
        submissions.Reader.TryPeek(out _).ShouldBeFalse();
        await page.Locator("#association-fix-revisit").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(revisit).ToBeFocusedAsync().ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-reason input")).ToHaveValueAsync("needs-information").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-owner input")).ToHaveValueAsync("reviewer").ConfigureAwait(true);
        await revisit.FillAsync("2099-12-24 13:15").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-input-errors")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-revisit-error")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(page.Locator("fluent-text-input[aria-invalid='true']")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(field).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(revisit).Not.ToHaveAttributeAsync("aria-invalid", "true").ConfigureAwait(true);
        await Assertions.Expect(revisit).ToHaveAccessibleDescriptionAsync(string.Empty).ConfigureAwait(true);
        await page.Locator("#association-decision-reason input").FillAsync("policy-exception").ConfigureAwait(true);
        await Assertions.Expect(submit).ToHaveAttributeAsync("aria-disabled", "true").ConfigureAwait(true);
        await submit.PressAsync("Enter").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-reason-error")).ToContainTextAsync("reserved terms").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-owner input")).ToHaveValueAsync("reviewer").ConfigureAwait(true);
        await Assertions.Expect(revisit).ToHaveValueAsync("2099-12-24 13:15").ConfigureAwait(true);
        submissions.Reader.TryPeek(out _).ShouldBeFalse();
        await page.Locator("#association-decision-reason input").FillAsync("needs-information").ConfigureAwait(true);
        ILocator note = page.Locator("fluent-textarea[id$='association-decision-note'] textarea");
        await note.FillAsync("provider  payload").ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(page.Locator("[data-chatbot-validation-summary]")).ToBeFocusedAsync().ConfigureAwait(true);
        await Assertions.Expect(note).ToHaveAttributeAsync("aria-invalid", "true").ConfigureAwait(true);
        await Assertions.Expect(note).ToHaveAccessibleDescriptionAsync(new System.Text.RegularExpressions.Regex("Remove sensitive details")).ConfigureAwait(true);
        await page.Locator("fluent-button[id$='association-fix-validation']").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(note).ToBeFocusedAsync().ConfigureAwait(true);
        await Assertions.Expect(note).ToHaveValueAsync("provider  payload").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-reason input")).ToHaveValueAsync("needs-information").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-owner input")).ToHaveValueAsync("reviewer").ConfigureAwait(true);
        await Assertions.Expect(revisit).ToHaveValueAsync("2099-12-24 13:15").ConfigureAwait(true);
        submissions.Reader.TryPeek(out _).ShouldBeFalse();
        await note.FillAsync("Awaiting clarification").ConfigureAwait(true);
        await Assertions.Expect(note).Not.ToHaveAttributeAsync("aria-invalid", "true").ConfigureAwait(true);
        await Assertions.Expect(note).Not.ToHaveAccessibleDescriptionAsync(new System.Text.RegularExpressions.Regex("Remove sensitive details")).ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(Action("resume")).ToBeVisibleAsync().ConfigureAwait(true);
        await Assertions.Expect(Action("choose-candidate")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("reject-all")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(Action("defer")).ToHaveCountAsync(0).ConfigureAwait(true);
        submissions.Reader.TryRead(out Commands.IChatBotCommand? first).ShouldBeTrue();
        var deferred = first.ShouldBeOfType<Commands.DeferEmailProjectAssociation>();
        deferred.OwnerId.ShouldBe("reviewer");
        deferred.DecisionNote.ShouldBe("Awaiting clarification");
        deferred.Reason.ShouldBe("needs-information");
        deferred.RevisitAt.ShouldBe(new DateTimeOffset(2099, 12, 24, 13, 15, 0, TimeSpan.Zero));
        deferred.ExpectedRevision.ShouldBe(1);
        deferred.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(associationId, 1));
        deferred.CandidateEvidenceFingerprint.ShouldBe("capture-1");

        await Action("resume").ClickAsync().ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(Action("choose-candidate")).ToBeVisibleAsync().ConfigureAwait(true);
        submissions.Reader.TryRead(out Commands.IChatBotCommand? second).ShouldBeTrue();
        var resumed = second.ShouldBeOfType<Commands.ResumeEmailAssociationReview>();
        resumed.ExpectedRevision.ShouldBe(3);
        resumed.CandidateEvidenceFingerprint.ShouldBe("capture-3");
        resumed.DecisionSlotId.ShouldBe(AssociationDecisionSlot.ForRound(associationId, 3));
        submissions.Reader.TryPeek(out _).ShouldBeFalse();
    }

    /// <summary>Checks an in-flight decision and a same-circuit round trip through another association.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReviewRoundSurvivesNavigationWithoutDraftOrReceipt(bool stale)
    {
        const string first = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        const string second = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        int revision = 1;
        TaskCompletionSource<Generated.CommandSubmissionResponse> submission = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            PendingSubmission = submission.Task,
            ConfigureAssociationRead = status =>
            {
                status.SourceVersion = Volatile.Read(ref revision);
                status.Candidates.Single().DisplayName = status.AssociationId == first ? "First candidate" : "Second candidate";
                status.MailboxAssociationContext = new()
                {
                    State = GatewayContextState.Current, SourceVersion = status.SourceVersion,
                    CorrelationId = status.CorrelationId, NextSafeAction = GatewayContextAction.None,
                };
            },
        });
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue();
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        IPage page = await context.NewPageAsync().ConfigureAwait(true);
        page.SetDefaultTimeout(10_000);
        _ = await page.GotoAsync($"{fixture.BaseUri}/association-review/{first}").ConfigureAwait(true);
        ILocator radio = page.Locator("[data-chatbot-association-candidate]");
        ILocator choose = page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button");
        ILocator reject = page.Locator("[data-chatbot-stable-id$='association-action-reject-all'] fluent-button");
        ILocator note = page.Locator("fluent-textarea[id$='association-decision-note'] textarea");
        ILocator cancel = page.Locator("[data-chatbot-stable-id='association-review-confirm-cancel'] fluent-button");
        await Assertions.Expect(radio).ToContainTextAsync("First candidate").ConfigureAwait(true);
        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display").ConfigureAwait(true))
            .ShouldBe("grid");
        await note.FillAsync("Only on the first review").ConfigureAwait(true);
        await choose.ClickAsync().ConfigureAwait(true);
        await page.Locator("[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(cancel).ToHaveAttributeAsync("aria-disabled", "true").ConfigureAwait(true);
        await Assertions.Expect(radio).ToBeDisabledAsync().ConfigureAwait(true);
        await cancel.PressAsync("Enter").ConfigureAwait(true);
        await Assertions.Expect(cancel).ToBeVisibleAsync().ConfigureAwait(true);
        await Assertions.Expect(note).ToBeDisabledAsync().ConfigureAwait(true);
        await page.EvaluateAsync("path => Blazor.navigateTo(path, false)", $"/association-review/{second}").ConfigureAwait(true);
        await Assertions.Expect(radio).ToContainTextAsync("Second candidate").ConfigureAwait(true);
        await Assertions.Expect(note).ToHaveValueAsync(string.Empty).ConfigureAwait(true);
        await note.FillAsync("Only on the second review").ConfigureAwait(true);
        submission.Task.IsCompleted.ShouldBeFalse();
        if (stale)
        {
            submission.SetException(new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                "stale", 409, "stale", new Dictionary<string, IEnumerable<string>>(),
                new Generated.ProblemDetails { Code = "association_stale_evidence", Category = Generated.ProblemDetailsCategory.Conflict }, null));
        }
        else
        {
            submission.SetResult(new Generated.CommandSubmissionResponse
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FCM", CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                LifecycleState = LifecycleState.Proposed, AcceptedAt = DateTimeOffset.UtcNow,
            });
        }
        await choose.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(cancel).ToBeVisibleAsync().ConfigureAwait(true);
        await Assertions.Expect(note).ToHaveValueAsync("Only on the second review").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-accepted")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-failed")).ToHaveCountAsync(0).ConfigureAwait(true);
        await page.EvaluateAsync("path => Blazor.navigateTo(path, false)", $"/association-review/{first}").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-refresh")).ToBeVisibleAsync().ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-accepted")).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(choose).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(reject).ToHaveCountAsync(stale ? 1 : 0).ConfigureAwait(true);
        if (stale) { await Assertions.Expect(note).ToHaveValueAsync(string.Empty).ConfigureAwait(true); }
        Volatile.Write(ref revision, 2);
        await page.Locator("#association-refresh").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(choose).ToBeVisibleAsync().ConfigureAwait(true);
        await Assertions.Expect(note).ToHaveValueAsync(string.Empty).ConfigureAwait(true);
    }

    /// <summary>A refused round cannot be retried from an unchanged projection or reveal another actor's receipt.</summary>
    [Theory]
    [InlineData("association_stale_evidence", false, false)]
    [InlineData("idempotency_conflict_association_decision", true, false)]
    [InlineData("idempotency_conflict_association_decision", true, true)]
    public async Task RefusedRoundShouldWaitForAuthorizedStatus(string reason, bool conflict, bool alreadyProjected)
    {
        const string associationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        const string foreignReceipt = "private-receipt";
        int revision = 1;
        TaskCompletionSource reread = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int readsAfterSubmit = 0;
        int submissions = 0;
        Channel<Commands.IChatBotCommand> commands = Channel.CreateUnbounded<Commands.IChatBotCommand>();
        RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                if (Volatile.Read(ref submissions) > 0)
                {
                    _ = Interlocked.Increment(ref readsAfterSubmit);
                    _ = reread.TrySetResult();
                }

                status.SourceVersion = Volatile.Read(ref revision);
                status.MailboxAssociationContext = new()
                {
                    State = GatewayContextState.Current,
                    SourceVersion = status.SourceVersion,
                    CorrelationId = status.CorrelationId,
                    NextSafeAction = GatewayContextAction.None,
                };
                if (status.SourceVersion > 1)
                {
                    status.LifecycleState = conflict ? LifecycleState.Associated : LifecycleState.Rejected;
                    if (conflict) { status.Candidates.Single().DisplayName = "Recorded project"; }
                    else { status.Candidates.Clear(); }
                    status.DecisionEnvelopeId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
                }
            },
            SubmissionObserved = (command, _, _) =>
            {
                _ = Interlocked.Increment(ref submissions);
                _ = commands.Writer.TryWrite(command);
                if (command is Commands.RejectEmailProjectAssociation)
                {
                    Volatile.Write(ref revision, 2);
                    return;
                }
                if (alreadyProjected)
                {
                    Volatile.Write(ref revision, 2);
                }

                throw new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                    foreignReceipt, 409, foreignReceipt, new Dictionary<string, IEnumerable<string>>(),
                    new Generated.ProblemDetails
                    {
                        Code = reason, Category = Generated.ProblemDetailsCategory.Conflict,
                        Title = foreignReceipt, Detail = foreignReceipt, Message = foreignReceipt,
                        CorrelationId = foreignReceipt, TaskId = foreignReceipt, Instance = foreignReceipt,
                    }, null);
            },
        });
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue();
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        IPage page = await context.NewPageAsync().ConfigureAwait(true);
        page.SetDefaultTimeout(10_000);
        _ = await page.GotoAsync($"{fixture.BaseUri}/association-review/{associationId}").ConfigureAwait(true);
        ILocator choose = page.Locator("[data-chatbot-stable-id$='association-action-choose-candidate'] fluent-button");
        ILocator submit = page.Locator("[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button");
        await Assertions.Expect(choose).ToBeVisibleAsync().ConfigureAwait(true);
        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display").ConfigureAwait(true))
            .ShouldBe("grid");
        await choose.ClickAsync().ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);
        if (!alreadyProjected)
        {
            ILocator refresh = page.Locator("#association-refresh");
            await Assertions.Expect(refresh).ToBeVisibleAsync().ConfigureAwait(true);
            if (!conflict)
            {
                await refresh.ClickAsync().ConfigureAwait(true);
            }

            await reread.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
            await Assertions.Expect(page.Locator(conflict ? "#association-review-conflict" : "#association-review-failed"))
                .ToBeVisibleAsync().ConfigureAwait(true);
            Volatile.Read(ref readsAfterSubmit).ShouldBe(1);
            await Assertions.Expect(choose).ToHaveCountAsync(0).ConfigureAwait(true);
            await Assertions.Expect(submit).ToHaveCountAsync(0).ConfigureAwait(true);
            await Assertions.Expect(page.Locator("#association-review-refreshed")).ToHaveCountAsync(0).ConfigureAwait(true);
            await VerifyNoForeignReceiptAsync().ConfigureAwait(true);

            ILocator reject = page.Locator("[data-chatbot-stable-id$='association-action-reject-all'] fluent-button");
            await Assertions.Expect(reject).ToHaveCountAsync(conflict ? 0 : 1).ConfigureAwait(true);
            await Assertions.Expect(page.Locator("[data-chatbot-stable-id$='association-action-defer']")).ToHaveCountAsync(0).ConfigureAwait(true);
            if (!conflict)
            {
                await reject.ClickAsync().ConfigureAwait(true);
                await Assertions.Expect(submit).ToHaveAttributeAsync("aria-disabled", "true").ConfigureAwait(true);
                await page.Locator("#association-decision-reason input").FillAsync("no-match").ConfigureAwait(true);
                await Assertions.Expect(submit).Not.ToHaveAttributeAsync("aria-disabled", "true").ConfigureAwait(true);
                await page.Locator("fluent-textarea[id$='association-decision-note'] textarea").FillAsync("No matching project").ConfigureAwait(true);
                await submit.ClickAsync().ConfigureAwait(true);
                await Assertions.Expect(page.Locator("#association-review-status")).ToContainTextAsync("Rejected").ConfigureAwait(true);
                await Assertions.Expect(page.Locator("[data-chatbot-association-candidate]")).ToHaveCountAsync(0).ConfigureAwait(true);
                commands.Reader.TryRead(out var attempt).ShouldBeTrue();
                var refused = attempt.ShouldBeOfType<Commands.AssociateEmailToProject>();
                commands.Reader.TryRead(out var accepted).ShouldBeTrue();
                var rejection = accepted.ShouldBeOfType<Commands.RejectEmailProjectAssociation>();
                rejection.DecisionNote.ShouldBe("No matching project");
                rejection.Reason.ShouldBe("no-match");
                rejection.DecisionSlotId.ShouldBe(refused.DecisionSlotId);
                commands.Reader.TryPeek(out _).ShouldBeFalse();
                await VerifyNoForeignReceiptAsync().ConfigureAwait(true);
                return;
            }

            Volatile.Write(ref revision, 2);
            await refresh.ClickAsync().ConfigureAwait(true);
        }

        await Assertions.Expect(page.Locator(".chatbot-association-candidate-list")).ToContainTextAsync("Recorded project").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-refreshed")).ToHaveCountAsync(conflict ? 1 : 0).ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-status")).ToContainTextAsync("Associated").ConfigureAwait(true);
        if (conflict)
        {
            await Assertions.Expect(page.Locator("[aria-describedby='association-review-status']")).ToBeFocusedAsync().ConfigureAwait(true);
        }

        await Assertions.Expect(page.Locator("#association-review-accepted")).ToHaveCountAsync(0).ConfigureAwait(true);
        await VerifyNoForeignReceiptAsync().ConfigureAwait(true);
        Volatile.Read(ref readsAfterSubmit).ShouldBe(alreadyProjected ? 1 : 2);
        Volatile.Read(ref submissions).ShouldBe(1);

        async Task VerifyNoForeignReceiptAsync()
        {
            (await page.ContentAsync().ConfigureAwait(true)).ShouldNotContain(foreignReceipt);
            (await page.Locator("body").AriaSnapshotAsync().ConfigureAwait(true)).ShouldNotContain(foreignReceipt);
            foreach (var control in await page.Locator("[aria-describedby]").AllAsync().ConfigureAwait(true))
            {
                await Assertions.Expect(control).Not.ToHaveAccessibleDescriptionAsync(
                    new System.Text.RegularExpressions.Regex(foreignReceipt)).ConfigureAwait(true);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssociationViewsShouldUseTheTypedReadOnSignalAndReconnect(bool showWhyPanel)
    {
        const string poison = "do not render this pushed payload";
        const string associationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        const string tenant = MailboxAssociationProjectionTestHub.Tenant;
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        int sourceVersion = 1;
        Channel<HubCallerContext> joins = Channel.CreateUnbounded<HubCallerContext>();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        _ = builder.Logging.SetMinimumLevel(LogLevel.Warning);
        _ = builder.Services.AddSingleton(joins);
        _ = builder.Services.AddSignalR();
        WebApplication hubHost = builder.Build();
        await using var hubHostLifetime = hubHost.ConfigureAwait(true);
        _ = hubHost.MapHub<MailboxAssociationProjectionTestHub>(MailboxAssociationProjectionChange.HubPath);
        await hubHost.StartAsync(cancellationToken).ConfigureAwait(true);
        IHubContext<MailboxAssociationProjectionTestHub> hub = hubHost.Services.GetRequiredService<IHubContext<MailboxAssociationProjectionTestHub>>();

        LiveChatBotUiHost host = new(
            createClient: () => new FakeChatBotClient
            {
                ConfigureAssociationRead = status =>
                {
                    int version = Volatile.Read(ref sourceVersion);
                    if (version == 4)
                    {
                        throw new InvalidOperationException(poison);
                    }

                    status.Candidates.Single().DisplayName = $"Typed candidate version {version}";
                    status.KernelVersion = $"typed-kernel-v{version}";
                    status.MailboxAssociationContext = new()
                    {
                        State = version == 2 ? GatewayContextState.Stale : GatewayContextState.Current,
                        SourceVersion = version,
                        CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                        NextSafeAction = version == 2 ? GatewayContextAction.RetryStatus : GatewayContextAction.None,
                    };
                },
                ConfigurePendingApproval = item =>
                {
                    item.AssociationId = associationId;
                    item.ProjectId = "project-alpha";
                },
            },
            configureServices: services => services.AddSingleton(new ChatBotHubEndpoint(
                new Uri(hubHost.Urls.Single()), static () => Task.FromResult<string?>("fixture-token"))));
        await using var hostLifetime = host.ConfigureAwait(true);
        _ = host.Server;
        using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(true);
        string? chrome = RealRenderFixture.ResolveChromeExecutable();
        IBrowser browser = await playwright.Chromium.LaunchAsync(new()
        {
            Headless = true,
            ExecutablePath = string.IsNullOrWhiteSpace(chrome) ? null : chrome,
            Args = ["--no-sandbox", "--disable-dev-shm-usage"],
        }).ConfigureAwait(true);
        await using var browserLifetime = browser.ConfigureAwait(true);
        IPage page = await browser.NewPageAsync().ConfigureAwait(true);
        string route = showWhyPanel ? "/projects/project-alpha/conversation" : $"/association-review/{associationId}";
        _ = await page.GotoAsync(host.BaseUri + route).ConfigureAwait(true);
        HubCallerContext firstJoin = await joins.Reader.ReadAsync(cancellationToken).AsTask()
            .WaitAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(true);
        if (showWhyPanel)
        {
            await page.Locator(".chatbot-approval-conversation-item fluent-button[data-chatbot-approval-evidence-freshness]").ClickAsync().ConfigureAwait(true);
        }

        ILocator view = page.Locator(showWhyPanel ? ".chatbot-why-project-panel" : ".chatbot-association-candidate-list");
        ILocator contextStatus = page.Locator(showWhyPanel ? "#why-project-mailbox-context" : "#association-review-mailbox-context");
        string typedVersionPrefix = showWhyPanel ? "typed-kernel-v" : "Typed candidate version ";
        await Assertions.Expect(view).ToContainTextAsync(typedVersionPrefix + "1").ConfigureAwait(true);
        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display").ConfigureAwait(true))
            .ShouldBe("grid");

        Volatile.Write(ref sourceVersion, 2);
        await hub.Clients.Group(tenant).SendAsync(
            MailboxAssociationProjectionChange.DetailMethod, MailboxAssociationProjectionChange.ProjectionType, tenant, null,
            new Dictionary<string, string> { ["sourceVersion"] = "999", ["displayName"] = poison },
            cancellationToken).ConfigureAwait(true);
        await Assertions.Expect(contextStatus).ToContainTextAsync("Mailbox association context is out of date.").ConfigureAwait(true);
        await Assertions.Expect(contextStatus).ToContainTextAsync("Check status again").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync(typedVersionPrefix + "2").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync(poison).ConfigureAwait(true);

        Volatile.Write(ref sourceVersion, 3);
        firstJoin.Abort();
        HubCallerContext secondJoin = await joins.Reader.ReadAsync(cancellationToken).AsTask()
            .WaitAsync(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(true);
        secondJoin.ConnectionId.ShouldNotBe(firstJoin.ConnectionId);
        await Assertions.Expect(view).ToContainTextAsync(typedVersionPrefix + "3").ConfigureAwait(true);

        Volatile.Write(ref sourceVersion, 4);
        await hub.Clients.Group(tenant).SendAsync(
            MailboxAssociationProjectionChange.DetailMethod, MailboxAssociationProjectionChange.ProjectionType, tenant, null,
            new Dictionary<string, string> { ["sourceVersion"] = "4" },
            cancellationToken).ConfigureAwait(true);
        ILocator readFailure = page.Locator(showWhyPanel ? "#why-project-unavailable" : "#association-review-failed");
        await Assertions.Expect(readFailure).ToBeVisibleAsync().ConfigureAwait(true);
        await Assertions.Expect(view).ToHaveCountAsync(0).ConfigureAwait(true);
        await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync(poison).ConfigureAwait(true);
    }

    /// <summary>Verifies Q56, Q57, and Q58 end-to-end in real Kestrel + Chromium with grid layout.</summary>
    [Fact]
    public async Task PendingCompetitionPreservesDraftStaleResumeRecoversAndCorrectionRequiresDistinctDestination()
    {
        const string firstRoute = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
        const string secondRoute = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
        string lifecycle = "NeedsReview";
        int version = 1;
        string? priorProject = null;
        string? correctedProject = null;
        bool canResume = false;
        int deferAttempts = 0;
        int resumeAttempts = 0;

        RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ConfigureAssociationRead = status =>
            {
                status.SourceVersion = version;
                status.LifecycleState = Enum.Parse<Generated.LifecycleState>(lifecycle);
                status.CanResume = canResume;
                status.CurrentProjectId = priorProject;
                status.CorrectionTargetProjectIds = lifecycle == "Associated" ? ["project-alpha", "project-beta"] : null;
                status.PriorProjectId = priorProject;
                status.CorrectedProjectId = correctedProject;
                status.DecisionEvidenceFingerprint = $"capture-{version}";
                status.Candidates = lifecycle == "Deferred" ? [] : [new Generated.AssociationCandidate
                {
                    ProjectId = "project-alpha",
                    DisplayName = "Project Alpha",
                    ConfidenceScore = 0.85,
                    Rank = 1,
                    ReasonCodes = [Generated.AssociationReasonCode.MailboxRoutingRuleMatched],
                    EvidenceRefs = [new Generated.AssociationEvidenceReference
                    {
                        EvidenceReference = "rule-alpha",
                        EvidenceFingerprint = "fp-alpha",
                        EvidenceKind = "rule",
                        VisibilityState = Generated.AssociationEvidenceReferenceVisibilityState.Available,
                        RedactionState = Generated.AssociationEvidenceReferenceRedactionState.Metadata_only,
                        FreshnessState = Generated.AssociationEvidenceReferenceFreshnessState.Fresh,
                    }],
                    ConfidenceInputs = [],
                    RequiredEvidenceComplete = true,
                }];
                status.MailboxAssociationContext = new()
                {
                    State = GatewayContextState.Current,
                    SourceVersion = version,
                    CorrelationId = status.CorrelationId,
                    NextSafeAction = GatewayContextAction.None,
                };
            },
            SubmissionObserved = (command, _, _) =>
            {
                if (command is Commands.DeferEmailProjectAssociation && ++deferAttempts == 1)
                {
                    throw new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                        "Pending competition", 503, null, new Dictionary<string, IEnumerable<string>>(),
                        new Generated.ProblemDetails { Code = "canonical_execution_unavailable", Status = 503 }, null);
                }

                if (command is Commands.DeferEmailProjectAssociation)
                {
                    lifecycle = "Deferred";
                    canResume = true;
                    version = 2;
                    return;
                }

                if (command is Commands.ResumeEmailAssociationReview && ++resumeAttempts == 1)
                {
                    throw new Generated.HexalithChatBotApiException<Generated.ProblemDetails>(
                        "Transient stale evidence", 409, null, new Dictionary<string, IEnumerable<string>>(),
                        new Generated.ProblemDetails { Code = "association_stale_evidence", Status = 409 }, null);
                }

                if (command is Commands.ResumeEmailAssociationReview)
                {
                    lifecycle = "Associated";
                    priorProject = "project-alpha";
                    correctedProject = null;
                    canResume = false;
                    version = 3;
                    return;
                }

                throw new InvalidOperationException("Unexpected command.");
            },
        });

        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue();
        IBrowserContext context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var contextLifetime = context.ConfigureAwait(true);
        IPage page = await context.NewPageAsync().ConfigureAwait(true);
        page.SetDefaultTimeout(10_000);
        _ = await page.GotoAsync($"{fixture.BaseUri}/association-review/{firstRoute}").ConfigureAwait(true);

        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display").ConfigureAwait(true))
            .ShouldBe("grid");

        ILocator Action(string code) => page.Locator($"[data-chatbot-stable-id$='association-action-{code}'] fluent-button");
        ILocator submit = page.Locator("[data-chatbot-stable-id='association-review-confirm-submit'] fluent-button");
        ILocator note = page.Locator("fluent-textarea[id$='association-decision-note'] textarea");

        // Q57: Fill note + deferral supplementary inputs, hit pending competition (503), refresh same round, verify draft survived!
        await note.FillAsync("Pending competition rationale").ConfigureAwait(true);
        await Action("defer").ClickAsync().ConfigureAwait(true);
        await page.Locator("#association-decision-reason input").FillAsync("needs-owner").ConfigureAwait(true);
        await page.Locator("#association-decision-owner input").FillAsync("reviewer").ConfigureAwait(true);
        await page.Locator("#association-decision-revisit input").FillAsync("2099-12-24 13:15").ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);

        await Assertions.Expect(page.Locator("#association-review-failed")).ToBeVisibleAsync().ConfigureAwait(true);
        await page.Locator("#association-refresh").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(note).ToHaveValueAsync("Pending competition rationale").ConfigureAwait(true);
        await Action("defer").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-reason input")).ToHaveValueAsync("needs-owner").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-owner input")).ToHaveValueAsync("reviewer").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-decision-revisit input")).ToHaveValueAsync("2099-12-24 13:15").ConfigureAwait(true);

        // Retry defer succeeds and transitions to Deferred.
        await submit.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(Action("resume")).ToBeVisibleAsync().ConfigureAwait(true);

        // Q56: Stale-evidence refusal on resume recovers on fresh authorized reload of the same Deferred round.
        await Action("resume").ClickAsync().ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-failed")).ToBeVisibleAsync().ConfigureAwait(true);
        await page.Locator("#association-refresh").ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(Action("resume")).ToBeVisibleAsync().ConfigureAwait(true);
        await Action("resume").ClickAsync().ConfigureAwait(true);
        await submit.ClickAsync().ConfigureAwait(true);

        // Q58: The only scored candidate is the current project. Even when returned as a target,
        // it must be excluded and an authorized, distinct destination must be explicitly selected.
        ILocator correctionSubmit = page.Locator("[data-chatbot-stable-id$='association-correction-submit'] fluent-button");
        await Assertions.Expect(correctionSubmit).ToBeVisibleAsync().ConfigureAwait(true);
        await Assertions.Expect(correctionSubmit).ToHaveAttributeAsync("aria-disabled", "true").ConfigureAwait(true);

        ILocator destination = page.Locator("[id$='correction-targets'] [role='radio']");
        await Assertions.Expect(destination).ToHaveCountAsync(1).ConfigureAwait(true);
        await Assertions.Expect(destination).ToHaveTextAsync("project-beta").ConfigureAwait(true);
        await Assertions.Expect(destination).ToHaveAttributeAsync("aria-checked", "false").ConfigureAwait(true);
        await Assertions.Expect(page.Locator(".chatbot-association-correction")).ToContainTextAsync(
            "Select an authorized target project before submitting a correction.").ConfigureAwait(true);
        await destination.ClickAsync().ConfigureAwait(true);
        await Assertions.Expect(destination).ToHaveAttributeAsync("aria-checked", "true").ConfigureAwait(true);

        // Route change clears state cleanly.
        _ = await page.GotoAsync($"{fixture.BaseUri}/association-review/{secondRoute}").ConfigureAwait(true);
        await Assertions.Expect(page.Locator("#association-review-status")).ToBeVisibleAsync().ConfigureAwait(true);
    }
}
