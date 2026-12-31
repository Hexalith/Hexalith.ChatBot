using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Queries;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Projections;

/// <summary>Checks workflow history at the conversation query boundary.</summary>
public sealed class ConversationWorkflowTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ApprovalHistoryIncludesEarlierPagesAndUsesOutcomeTime()
    {
        ProjectConversationItemView request = Approval(ApprovalStatus.Pending, 1);
        ProjectConversationItemView decision = Approval(ApprovalStatus.Approved, 2);
        ProjectConversationItemView outcome = Approval(ApprovalStatus.Executed, 3) with
        {
            ApprovalDecidedAtUtc = decision.OccurredAt,
            ApprovalOutcomeAtUtc = Time.AddMinutes(3),
        };
        var history = Read(outcome, [outcome, decision, request]).Items.Single().ReviewHistory.ShouldNotBeNull();
        history.Select(x => x.DecisionCode).ShouldBe(["pending", "approved", "executed"]);
        history.Select(x => x.ReviewedAtUtc).ShouldBe([request.OccurredAt, decision.OccurredAt, Time.AddMinutes(3)]);
    }

    [Theory]
    [InlineData("redacted")]
    [InlineData("unauthorized")]
    [InlineData("audit_only")]
    [InlineData("unavailable")]
    public void RestrictedWorkflowDoesNotAppearInPayloadOrStreamCoverage(string posture)
    {
        var hidden = Approval(ApprovalStatus.Pending, 1) with
        {
            RedactionState = posture, ApprovalRequesterId = "private-requester",
            ApprovalEvidenceReferences = ["private-evidence"], SourceConversationId = "private-stream",
        };
        var response = Read(hidden, [hidden]);
        response.Items.ShouldBeEmpty();
        System.Text.Json.JsonSerializer.Serialize(response).ShouldNotContain("private-");
    }

    [Theory]
    [InlineData(ApprovalStatus.Pending, "pending", false)]
    [InlineData(ApprovalStatus.Approved, "approved", false)]
    [InlineData(ApprovalStatus.Rejected, "rejected", true)]
    [InlineData(ApprovalStatus.RevisionRequested, "revision-requested", false)]
    [InlineData(ApprovalStatus.Cancelled, "cancelled", true)]
    [InlineData(ApprovalStatus.Expired, "expired", true)]
    [InlineData(ApprovalStatus.Invalidated, "invalidated", true)]
    [InlineData(ApprovalStatus.Executed, "executed", true)]
    public void ApprovalHasIndependentStateAndAuthority(ApprovalStatus status, string state, bool terminal)
    {
        var row = Approval(status, 2) with { ApprovalAuthorityResult = "authorized", ApprovalAuditOperationId = "audit-private" };
        var item = Read(row, [row]).Items.Single();
        item.ApprovalRequesterId.ShouldBe("requester-a");
        item.ApprovalAuthorityResult.ShouldBe("authorized");
        item.ApprovalAuditOperationId.ShouldBeNull();
        var entry = item.ReviewHistory.ShouldNotBeNull().Single();
        entry.ActorLabel.ShouldBe("reviewer-a");
        entry.State.ShouldBe(state);
        entry.IsTerminal.ShouldBe(terminal);
        entry.ReviewedResourceId.ShouldBe("approval-a");
        item.StatusSummary.ShouldNotBeNull().Facets.Single(facet => facet.Domain == "approval").SourceState.ShouldBe(state);
    }

    [Theory]
    [InlineData("pending", "pending")]
    [InlineData("partial", "partial")]
    [InlineData("stale", "stale")]
    [InlineData("waiting", "waiting")]
    [InlineData("blocked", "blocked")]
    [InlineData("retryable", "retryable")]
    [InlineData("terminal", "terminal")]
    [InlineData("accepted", "accepted-projection-pending")]
    public void CommandProgressKeepsIdentityWithoutInferringCompletion(string reported, string expected)
    {
        var row = ProjectConversationItemView.FromAiOutcomeEvent(new("tenant-a", "project-a", AiOutcomeKind.ExecutionStarted,
            AiOutcomeStatus.Executing, Time, 3, "correlation-a", "assistant-a", "ai", OperationId: "operation-a",
            ExecutionStatus: reported, SafeNextAction: "wait-for-projection"));
        var item = Read(row, [row]).Items.Single();
        var facet = item.StatusSummary.ShouldNotBeNull().Facets.Single(x => x.Domain == "command");
        facet.SourceState.ShouldBe(expected);
        facet.OperationId.ShouldBe("operation-a");
        facet.CorrelationId.ShouldBe("correlation-a");
        facet.SafeNextAction.ShouldBe("wait-for-projection");
        item.ReviewHistory.ShouldNotBeNull().Single().ReviewedResourceKind.ShouldBe("ai-outcome");
    }

    [Fact]
    public void RetryAndExhaustionKeepCatalogAndLineageWithoutDiagnosticCauses()
    {
        var retry = ProjectConversationItemView.FromFailureStateEvent(new("tenant-a", "project-a", FailureStateKind.RetryQueued,
            FailureStatus.Retryable, ChatBotMessageCodes.RetryQueued, Time, 5, "correlation-a", "operation-a",
            FailureReasonCode: "internal_diagnostic", DependencyName: "private-backend", Retryable: true, RetryCount: 1,
            MaxRetryCount: 3, RetryOperationId: "retry-b", EscalationTargetRole: "operations"));
        var exhausted = retry with
        {
            ItemId = "failure-b", SourceVersion = 6, OccurredAt = Time.AddMinutes(2),
            FailureStateKind = FailureStateKind.RetryExhausted, MessageCatalogCode = ChatBotMessageCodes.RetryExhausted,
            RetryCount = 3, SupersedesWorkflowInstanceId = "workflow-a",
        };
        var item = Read(exhausted, [exhausted, retry, retry with { ProjectId = "other", OperationId = "foreign" }]).Items.Single();
        item.FailureStatus.ShouldBe(FailureStatus.Terminal);
        item.Retryable.ShouldBe(false);
        item.SafeNextAction.ShouldBe("escalate");
        item.ResponsibleOwnerRole.ShouldBe("operations");
        item.MaxRetryCount.ShouldBe(3);
        item.RetryCount.ShouldBe(3);
        var history = item.ReviewHistory.ShouldNotBeNull();
        history.Select(x => x.ReasonCode).ShouldBe(["retry_queued", "retry_exhausted"]);
        history.First().SuccessorId.ShouldBe("retry-b");
        history.Last().PredecessorId.ShouldBe("workflow-a");
        history.Last().IsTerminal.ShouldBe(true);
        history.Last().CorrelationId.ShouldBe("correlation-a");
        var json = System.Text.Json.JsonSerializer.Serialize(item);
        json.ShouldNotContain("internal_diagnostic");
        json.ShouldNotContain("private-backend");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplacingTaskStatePreservesPermittedHistoryInBothStores(bool durable)
    {
        IProjectConversationProjectionStore store = durable
            ? new ReadModelProjectConversationProjectionStore(new Gateway.Status.AtomicOperationStatusReadModelStore())
            : new InMemoryProjectConversationProjectionStore();
        var token = TestContext.Current.CancellationToken;
        var email = ProjectConversationProjectionTests.Item("email-a", 1, Time) with { SourceProviderMessageId = "graph-message-001" };
        await store.UpsertAsync(email, token);
        await store.UpsertAsync(email with { ItemId = "decision-a", Kind = ProjectConversationItemKind.SystemDecision, DecidedAtUtc = Time }, token);
        var captured = ProjectConversationProjectionTests.TaskIntentRecord(2) with { AuditOperationId = "private-audit" };
        var decision = captured with { SourceVersion = 3, State = TaskIntentState.Converted, ReviewerActorId = "reviewer-a",
            DecidedAtUtc = Time.AddMinutes(2), ConvertedProposalId = "proposal-a", TransitionId = "transition-a" };
        await store.UpsertTaskIntentAsync(captured, token);
        await store.UpsertTaskIntentAsync(decision, token);
        await store.UpsertTaskIntentAsync(decision, token);
        var page = await store.ReadPageAsync(email.TenantId, email.ProjectId, null, 25, token);
        var result = Read(page.Items.Single(x => x.ItemId == email.ItemId), page.Items.ToArray()).Items.Single();
        var history = result.ReviewHistory.ShouldNotBeNull().Where(entry => entry.ReviewedResourceKind == "task-intent").ToArray();
        history.Select(entry => entry.State).ShouldBe(["captured", "converted"]);
        history.Last().ActorLabel.ShouldBe("reviewer-a");
        history.Last().SuccessorId.ShouldBe("proposal-a");
        System.Text.Json.JsonSerializer.Serialize(result).ShouldNotContain("private-audit");
    }

    [Fact]
    public void SameVersionTaskAdvancementPreservesCapture()
    {
        var captured = ProjectConversationProjectionTests.TaskIntentRecord(2);
        var row = ProjectConversationProjectionTests.Item("email", 1, Time).WithTaskIntent(captured)
            .WithTaskIntent(captured with { State = TaskIntentState.Converted, DecidedAtUtc = Time });
        Read(row, [row]).Items.Single().ReviewHistory!.Count(x => x.ReviewedResourceKind == "task-intent").ShouldBe(2);
    }

    [Fact]
    public void AttachmentStorageFailureIsNotPendingScan()
    {
        var row = ProjectConversationProjectionTests.Item("attachment", 1, Time) with
        {
            Kind = ProjectConversationItemKind.Attachment, AttachmentRedactionState = "metadata_only",
            AttachmentScanStatus = ProjectConversationAttachmentStatus.Pending,
            AttachmentStorageStatus = ProjectConversationAttachmentStatus.Failed, ProjectedAtUtc = Time.AddMinutes(2),
        };
        var entry = Read(row, [row]).Items.Single().ReviewHistory!.Single();
        entry.State.ShouldBe("failed");
        entry.ReviewedAtUtc.ShouldBe(row.ProjectedAtUtc.Value);
        entry.IsTerminal.ShouldBe(true);
    }

    [Theory]
    [InlineData(ApprovalStatus.Pending)]
    [InlineData(ApprovalStatus.Rejected)]
    public void UnexecutedApprovalCannotExposeOutcomeOrAuditReference(ApprovalStatus status)
    {
        var row = Approval(status, 3) with
        {
            ApprovalCommandOutcomeStatus = "accepted-projection-pending", ApprovalProjectedOutcomeItemId = "private-result",
            ApprovalAuditOperationId = "private-audit", ApprovalAuditStatus = "reconciling",
        };
        var item = Read(row, [row]).Items.Single();
        item.ApprovalCommandOutcomeStatus.ShouldBeNull();
        System.Text.Json.JsonSerializer.Serialize(item).ShouldNotContain("private-");
    }

    [Fact]
    public void ApprovalEvidenceRetainsItsFreshnessPairs()
    {
        var row = Approval(ApprovalStatus.Pending, 1) with
        {
            ApprovalEvidenceReferences = ["ref-a", "ref-a"],
            ApprovalEvidenceFreshnessStates = [ApprovalEvidenceFreshness.Fresh, ApprovalEvidenceFreshness.Fresh],
        };
        Read(row, [row]).Items.Single().ApprovalEvidenceReferences.ShouldBe(row.ApprovalEvidenceReferences);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task PrivateRequestCannotEnrichPublicDecision(bool durable, bool requestFirst)
    {
        IProjectConversationProjectionStore store = durable
            ? new ReadModelProjectConversationProjectionStore(new Gateway.Status.AtomicOperationStatusReadModelStore())
            : new InMemoryProjectConversationProjectionStore();
        var token = TestContext.Current.CancellationToken;
        ApprovalEventView request = new("tenant-a", "project-a", "approval-a", ApprovalEventKind.Request, ApprovalStatus.Pending,
            Time, 1, "corr", RequesterId: "private-person", EvidenceReferences: ["private-proof"], RedactionState: "audit_only");
        ApprovalEventView decision = new("tenant-a", "project-a", "approval-a", ApprovalEventKind.Decision, ApprovalStatus.Approved,
            Time.AddMinutes(1), 2, "corr");
        await store.UpsertApprovalEventAsync(requestFirst ? request : decision, token);
        await store.UpsertApprovalEventAsync(requestFirst ? decision : request, token);
        var page = await store.ReadPageAsync("tenant-a", "project-a", null, 25, token);
        var result = Read(page.Items.Single(x => x.ApprovalStatus == ApprovalStatus.Approved), page.Items.ToArray());
        result.Items.Count.ShouldBe(1);
        System.Text.Json.JsonSerializer.Serialize(result).ShouldNotContain("private-");
    }

    private static ProjectConversationItemView Approval(ApprovalStatus status, long version)
        => ProjectConversationItemView.FromApprovalEvent(new("tenant-a", "project-a", "approval-a",
            version switch { 1 => ApprovalEventKind.Request, 2 => ApprovalEventKind.Decision, _ => ApprovalEventKind.Outcome },
            status, Time.AddMinutes(version), version, "correlation-a", RequesterId: "requester-a",
            DecisionActorId: version == 2 ? "reviewer-a" : null, SafeNextAction: "check-status"));

    private static ProjectConversationResponse Read(ProjectConversationItemView row, ProjectConversationItemView[] all)
        => ChatBotReadQueryResultMapper.BuildProjectConversationResponse(row.ProjectId, row.TenantId,
            new([row], null, false, 1, row, all), null, "request-a", null);
}
