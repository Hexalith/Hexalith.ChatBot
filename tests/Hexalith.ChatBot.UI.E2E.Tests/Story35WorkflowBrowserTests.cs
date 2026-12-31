using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

using Hexalith.ChatBot.Client.Generated;

using Microsoft.Playwright;

using Shouldly;

namespace Hexalith.ChatBot.UI.E2E.Tests;

/// <summary>Exercises the conversation route, Fluent shell and independently supplied workflow families.</summary>
public sealed class Story35WorkflowBrowserTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);

    private static readonly string[] CommandStates =
        ["pending", "partial", "stale", "waiting", "blocked", "retryable", "terminal", "accepted-projection-pending"];

    [Theory]
    [InlineData(ProjectConversationItemKind.EmailDerived)]
    [InlineData(ProjectConversationItemKind.Participant)]
    [InlineData(ProjectConversationItemKind.Attachment)]
    [InlineData(ProjectConversationItemKind.SystemDecision)]
    [InlineData(ProjectConversationItemKind.ApprovalEvent)]
    [InlineData(ProjectConversationItemKind.FailureState)]
    [InlineData(ProjectConversationItemKind.AiOutcome)]
    public Task RemovingEachConcernOnlyRemovesItsOwnRenderedEvidence(ProjectConversationItemKind removed)
        => RenderAsync(removed, async page =>
        {
            Dictionary<ProjectConversationItemKind, string> expected = new()
            {
                [ProjectConversationItemKind.EmailDerived] = "Quarterly delivery",
                [ProjectConversationItemKind.Participant] = "resolution-alpha",
                [ProjectConversationItemKind.Attachment] = "report.pdf",
                [ProjectConversationItemKind.SystemDecision] = "slot-alpha",
                [ProjectConversationItemKind.ApprovalEvent] = "requester-alpha",
                [ProjectConversationItemKind.FailureState] = "retry_queued",
                [ProjectConversationItemKind.AiOutcome] = "proposal-alpha",
            };

            await Assertions.Expect(Article(page, removed)).ToHaveCountAsync(0).ConfigureAwait(true);
            foreach (var (kind, token) in expected.Where(pair => pair.Key != removed))
            {
                await Assertions.Expect(Article(page, kind).First).ToContainTextAsync(token).ConfigureAwait(true);
            }
        });

    [Fact]
    public Task DecisionShowsAuthorityAndOrderedHistory()
        => RenderAsync(null, async page =>
        {
            var decision = Article(page, ProjectConversationItemKind.SystemDecision);
            foreach (var token in new[] { "reviewer-alpha", "associate", "2026-12-31 10:00:00Z", "previous-a", "next-a", "Authorized placement", "association-alpha" })
            {
                await Assertions.Expect(decision).ToContainTextAsync(token).ConfigureAwait(true);
            }

            var history = decision.Locator(".chatbot-conversation-review-history__entry");
            await Assertions.Expect(history).ToHaveCountAsync(2).ConfigureAwait(true);
            await Assertions.Expect(history.First).ToContainTextAsync("slot-alpha").ConfigureAwait(true);
            await Assertions.Expect(history.Last).ToContainTextAsync("Authorized placement").ConfigureAwait(true);
        });

    [Fact]
    public Task ApprovalSeparatesReviewFromExecution()
        => RenderAsync(null, async page =>
        {
            foreach (var (status, label) in new Dictionary<ApprovalStatus, string>
            {
                [ApprovalStatus.Pending] = "Pending", [ApprovalStatus.Approved] = "Approved",
                [ApprovalStatus.Rejected] = "Rejected", [ApprovalStatus.RevisionRequested] = "Revision requested",
                [ApprovalStatus.Cancelled] = "Cancelled", [ApprovalStatus.Expired] = "Expired",
                [ApprovalStatus.Invalidated] = "Invalidated", [ApprovalStatus.Executed] = "Executed",
            })
            {
                var approval = page.Locator($"article[data-chatbot-conversation-item-id='approval-{status}']");
                await Assertions.Expect(approval.Locator(".chatbot-approval-conversation-item__status")).ToHaveTextAsync(label).ConfigureAwait(true);
            }

            await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='approval-Executed']")).ToContainTextAsync("outcome-alpha").ConfigureAwait(true);
            await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='approval-Rejected']")).ToContainTextAsync("reviewer-beta").ConfigureAwait(true);
            await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='approval-Pending'] .chatbot-approval-conversation-item__actions")).ToBeVisibleAsync().ConfigureAwait(true);
            await Assertions.Expect(page.Locator("article[data-chatbot-conversation-item-id='past-request'] .chatbot-approval-conversation-item__actions")).ToHaveCountAsync(0).ConfigureAwait(true);
        });

    [Fact]
    public Task FailureShowsSafeRetryLimitsAndOwnership()
        => RenderAsync(null, async page =>
        {
            var failure = page.Locator("article[data-chatbot-conversation-item-id='failure-a']");
            foreach (var token in new[] { "Retryable", "Retry eligible", "1 of 3", "operations", "retry-later", "correlation-alpha", "Terminal state" })
            {
                await Assertions.Expect(failure).ToContainTextAsync(token).ConfigureAwait(true);
            }

            (await page.Locator("article[data-chatbot-conversation-item-id='at-limit']").InnerTextAsync().ConfigureAwait(true)).ShouldNotContain("Retry later");
        });

    [Fact]
    public Task CommandProgressHasIdentityAndAccessibleActions()
        => RenderAsync(null, async page =>
        {
            foreach (string state in CommandStates)
            {
                var command = page.Locator($"article[data-chatbot-conversation-item-id='progress-{state}'] [data-chatbot-status-domain='command']");
                await Assertions.Expect(command).ToContainTextAsync($"op-{state}").ConfigureAwait(true);
                await Assertions.Expect(command).ToContainTextAsync("wait-for-projection").ConfigureAwait(true);
                await Assertions.Expect(command.GetByText(state, new() { Exact = true }).First).ToBeVisibleAsync().ConfigureAwait(true);
            }

            (await page.ContentAsync().ConfigureAwait(true)).ShouldNotContain("private-canary");
            (await page.Locator("body").InnerTextAsync().ConfigureAwait(true)).ShouldNotContain("Done");
            var axe = await page.RunAxe(new AxeRunOptions
            {
                RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"] },
            }).ConfigureAwait(true);
            axe.Violations.ShouldBeEmpty(string.Join(", ", axe.Violations.Select(v => v.Id + " " + v.Help)));
        });

    private static ILocator Article(IPage page, ProjectConversationItemKind kind)
        => page.Locator($".chatbot-conversation-stream article[data-chatbot-conversation-item-kind='{kind}']");

    private static async Task RenderAsync(ProjectConversationItemKind? omitted, Func<IPage, Task> verify)
    {
        RealRenderFixture fixture = new(() => new FakeChatBotClient
        {
            ProjectConversationRead = (project, _, size, _) => Task.FromResult(Response(project, size, omitted)),
        });
        await using var lifetime = fixture.ConfigureAwait(true);
        await fixture.InitializeAsync().ConfigureAwait(true);
        fixture.BrowserAvailable.ShouldBeTrue(RealRenderFixture.NoBrowserSkipReason);
        var context = await fixture.NewContextAsync().ConfigureAwait(true);
        await using var session = context.ConfigureAwait(true);
        var page = await context.NewPageAsync().ConfigureAwait(true);
        List<string> errors = [];
        page.PageError += (_, error) => errors.Add(error);
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                errors.Add($"{message.Location} {message.Text}");
            }
        };
        await page.GotoAsync(new Uri(new Uri(fixture.BaseUri), "/projects/project-alpha/conversation").ToString(),
                new() { WaitUntil = WaitUntilState.NetworkIdle }).ConfigureAwait(true);
        await Assertions.Expect(page.Locator(".chatbot-conversation-stream article").First).ToBeVisibleAsync().ConfigureAwait(true);
        (await page.Locator(".fluent-layout").First.EvaluateAsync<string>("el => getComputedStyle(el).display").ConfigureAwait(true)).ShouldBe("grid");
        await verify(page).ConfigureAwait(true);
        errors.ShouldBeEmpty();
    }

    private static ProjectConversationResponse Response(string project, int size, ProjectConversationItemKind? omitted)
    {
        List<ProjectConversationItem> rows = [];
        ProjectConversationItem Row(ProjectConversationItemKind kind, string id, ProjectConversationActorKind actor)
        {
            ProjectConversationItem item = new()
            {
                ItemId = id, Kind = kind, ActorKind = actor, ActorLabel = "Project contributor", ProjectId = project,
                AssociationId = "association-alpha", SourceMailboxId = "mailbox-a", SourceConversationId = "conversation-a",
                OccurredAt = Time, LifecycleState = LifecycleState.Associated, ThresholdBand = AssociationThresholdBand.Auto,
                CorrelationId = "correlation-alpha", SourceVersion = rows.Count + 1,
                SourceProvenance = ProjectConversationItemSourceProvenance.M365MailboxIntake,
                RedactionState = ProjectConversationItemRedactionState.Metadata_only,
                RetentionClass = ProjectConversationItemRetentionClass.Collaboration_input,
                SchemaVersion = ProjectConversationItemSchemaVersion.Chatbot_projectConversationItem_v1,
            };
            rows.Add(item);
            return item;
        }

        var email = Row(ProjectConversationItemKind.EmailDerived, "email-a", ProjectConversationActorKind.Mailbox);
        email.SourceContentState = EmailSourceContentState.Available;
        email.EmailSubjectContext = "Quarterly delivery";
        var participant = Row(ProjectConversationItemKind.Participant, "participant-a", ProjectConversationActorKind.InternalParticipant);
        participant.ParticipantResolutionId = "resolution-alpha";
        participant.ParticipantStatus = ParticipantResolutionStatus.Resolved;
        participant.ParticipantDisplayState = ParticipantDisplayState.Available;
        participant.PartyId = "party-alpha";
        var attachment = Row(ProjectConversationItemKind.Attachment, "attachment-a", ProjectConversationActorKind.MailboxAttachment);
        attachment.AttachmentRedactionState = ProjectConversationItemAttachmentRedactionState.Metadata_only;
        attachment.AttachmentDisplayName = "report.pdf";
        var decision = Row(ProjectConversationItemKind.SystemDecision, "decision-a", ProjectConversationActorKind.SystemDecision);
        decision.DecisionKind = AssociationDecisionKind.Associate;
        decision.DecisionActorId = "reviewer-alpha";
        decision.DecidedAtUtc = Time;
        decision.ReviewHistory =
        [
            new() { ReviewedResourceKind = "association", ReviewedResourceId = "association-alpha", ActionCode = "review-note",
                ReviewedAtUtc = Time.AddMinutes(1), ReasonCode = "annotation_recorded", Rationale = "Authorized placement",
                RedactionState = ProjectConversationReviewHistoryEntryRedactionState.Metadata_only },
            new() { ReviewedResourceKind = "association", ReviewedResourceId = "association-alpha", ActionCode = "association-decision",
                ReviewedAtUtc = Time, ReasonCode = "confirmed", DecisionSlotId = "slot-alpha", State = "Associated",
                PredecessorId = "previous-a", SuccessorId = "next-a", ActorLabel = "reviewer-alpha",
                RedactionState = ProjectConversationReviewHistoryEntryRedactionState.Metadata_only },
        ];
        foreach (var status in Enum.GetValues<ApprovalStatus>())
        {
            var approval = Row(ProjectConversationItemKind.ApprovalEvent, $"approval-{status}", ProjectConversationActorKind.ApprovalSystem);
            approval.ApprovalStatus = status;
            approval.ApprovalId = approval.ItemId;
            approval.ApprovalRequesterId = "requester-alpha";
            approval.ApprovalEvidenceReferences = ["proof-a"];
            approval.ApprovalEvidenceFreshnessStates = [ApprovalEvidenceFreshness.Fresh];
            approval.ApprovalDecisionActorId = status == ApprovalStatus.Pending ? null : "reviewer-beta";
            approval.ApprovalEventKind = status switch
            {
                ApprovalStatus.Pending => ApprovalEventKind.Request,
                ApprovalStatus.Executed => ApprovalEventKind.Outcome,
                _ => ApprovalEventKind.Decision,
            };
            approval.ApprovalProjectedOutcomeItemId = status == ApprovalStatus.Executed ? "outcome-alpha" : null;
        }

        var failure = Row(ProjectConversationItemKind.FailureState, "failure-a", ProjectConversationActorKind.SystemStatus);
        failure.FailureStateKind = FailureStateKind.RetryQueued;
        failure.FailureStatus = FailureStatus.Retryable;
        failure.MessageCatalogCode = ChatBotMessageCode.Retry_queued;
        failure.OperationId = "operation-alpha";
        failure.Retryable = true;
        failure.RetryCount = 1;
        failure.MaxRetryCount = 3;
        failure.ResponsibleOwnerRole = "operations";
        failure.SafeNextAction = failure.ClientAction = "retry-later";
        var ai = Row(ProjectConversationItemKind.AiOutcome, "ai-a", ProjectConversationActorKind.AiActor);
        ai.AiProposalId = "proposal-alpha";
        ai.AiOutcomeKind = AiOutcomeKind.Proposal;
        ai.AiOutcomeStatus = AiOutcomeStatus.Proposed;
        var past = Row(ProjectConversationItemKind.ApprovalEvent, "past-request", ProjectConversationActorKind.ApprovalSystem);
        past.ApprovalStatus = ApprovalStatus.Pending;
        past.ApprovalId = "approval-Rejected";
        past.ApprovalEventKind = ApprovalEventKind.Request;
        past.ApprovalRequesterId = "requester-alpha";
        past.ReviewHistory = [new() { ReviewedResourceKind = "approval", ReviewedResourceId = past.ApprovalId,
            ActionCode = "decision", State = "rejected", ReviewedAtUtc = Time.AddMinutes(1), ReasonCode = "rejected",
            RedactionState = ProjectConversationReviewHistoryEntryRedactionState.Metadata_only }];
        var limit = Row(ProjectConversationItemKind.FailureState, "at-limit", ProjectConversationActorKind.SystemStatus);
        limit.FailureStateKind = FailureStateKind.RetryQueued;
        limit.FailureStatus = FailureStatus.Retryable;
        limit.MessageCatalogCode = ChatBotMessageCode.Retry_queued;
        limit.Retryable = false;
        limit.SafeNextAction = limit.ClientAction = "none";
        limit.RetryCount = limit.MaxRetryCount = 3;
        foreach (string state in CommandStates)
        {
            var progress = Row(ProjectConversationItemKind.AiOutcome, $"progress-{state}", ProjectConversationActorKind.AiActor);
            progress.AiProposalId = "proposal-alpha";
            progress.AiOutcomeStatus = AiOutcomeStatus.Executing;
            progress.StatusSummary = new()
            {
                Facets = [new() { Domain = ProjectConversationItemStatusFacetDomain.Command, Health = ChatBotHealthStatus.Degraded,
                    SourceState = state, MessageCode = "status_command_available", OperationId = $"op-{state}", SafeNextAction = "wait-for-projection" }],
            };
        }

        var hidden = Row(ProjectConversationItemKind.ApprovalEvent, "private-canary", ProjectConversationActorKind.ApprovalSystem);
        hidden.ApprovalRequesterId = "private-canary";
        hidden.RedactionState = ProjectConversationItemRedactionState.Audit_only;
        return new()
        {
            ProjectId = project, ProjectDisplayName = "Project Alpha", TenantContext = "tenant-alpha",
            Status = ProjectConversationReadStatus.Current, ConversationState = LifecycleState.Associated,
            CorrelationId = "correlation-alpha", SafeNextAction = "none",
            Page = new() { PageSize = size }, Items = rows.Where(item => item.Kind != omitted).ToList(),
        };
    }
}
