using Hexalith.ChatBot.Client;
using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Workers.Mailbox;

using Shouldly;

using MailboxSourceControlState = Hexalith.ChatBot.Contracts.Enums.MailboxSourceControlState;

namespace Hexalith.ChatBot.Workers.Tests.Mailbox;

public sealed class MailboxSourceActivationWorkerTests
{
    [Theory]
    [InlineData(MailboxSourceActivationState.Blocked, "a6_gate_unaccepted", "a6_gate_unaccepted")]
    [InlineData(MailboxSourceActivationState.Blocked, "a13_gate_unaccepted", "a13_gate_unaccepted")]
    [InlineData(MailboxSourceActivationState.Degraded, "mailbox_membership_degraded", "mailbox_membership_degraded")]
    [InlineData(MailboxSourceActivationState.Inactive, "mailbox_source_inactive", "mailbox_source_inactive")]
    [InlineData(MailboxSourceActivationState.Blocked, "unsafe@contoso.test", "mailbox_source_activation_blocked")]
    public async Task WorkerBlocksGraphFetchAndPersistsZeroEmailRecordsWhenSourceIsNotActive(
        MailboxSourceActivationState projectedState,
        string projectedReason,
        string expectedReason)
    {
        CountingGraphSource source = new();
        RecordingChatBotClient client = new();
        ProjectionBackedMailboxConfigurationProvider provider = new(
            new MultiMailboxConfigurationProvider(),
            new StaticMailboxSourceControlProjection(MailboxSourceControlState.Active),
            new StaticMailboxSourceRateLimitProjection(),
            new StaticMailboxSourceActivationProjection(projectedState, projectedReason));
        GraphMailboxIntakeWorker worker = new("tenant-alpha", provider, source, client);

        MailboxIntakeWorkerResult result = await worker.ProcessAsync(
            new GraphMailboxNotification("controlled-mailbox-001", "graph-message-001", "opaque-delta"),
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            TestContext.Current.CancellationToken);

        result.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Recoverable);
        result.ReasonCode.ShouldBe(expectedReason);
        source.FetchCount.ShouldBe(0);
        client.Submissions.Count.ShouldBe(0);
    }

    [Fact]
    public async Task DegradedOrBlockedSourceRemainsIsolatedFromActiveSiblingMailboxAndSiblingTenant()
    {
        StaticMailboxSourceActivationProjection projection = new(
            new Dictionary<(string TenantId, string MailboxId), (MailboxSourceActivationState State, string? ReasonCode)>
            {
                [("tenant-alpha", "controlled-mailbox-001")] = (MailboxSourceActivationState.Degraded, "mailbox_provider_permission_degraded"),
                [("tenant-alpha", "controlled-mailbox-002")] = (MailboxSourceActivationState.Active, "mailbox_source_active"),
                [("tenant-beta", "controlled-mailbox-001")] = (MailboxSourceActivationState.Active, "mailbox_source_active"),
            });
        ProjectionBackedMailboxConfigurationProvider provider = new(
            new MultiMailboxConfigurationProvider(),
            new StaticMailboxSourceControlProjection(MailboxSourceControlState.Active),
            new StaticMailboxSourceRateLimitProjection(),
            projection);

        CountingGraphSource source = new();
        RecordingChatBotClient client = new();
        GraphMailboxIntakeWorker alphaWorker = new("tenant-alpha", provider, source, client);
        GraphMailboxIntakeWorker betaWorker = new("tenant-beta", provider, source, client);

        // Affected source in tenant-alpha skips Graph fetch.
        MailboxIntakeWorkerResult degraded = await alphaWorker.ProcessAsync(
            new GraphMailboxNotification("controlled-mailbox-001", "msg-1", null),
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            TestContext.Current.CancellationToken);
        degraded.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Recoverable);
        degraded.ReasonCode.ShouldBe("mailbox_provider_permission_degraded");
        source.FetchCount.ShouldBe(0);
        client.Submissions.Count.ShouldBe(0);

        // Sibling mailbox in tenant-alpha remains active and processes normally.
        MailboxIntakeWorkerResult siblingMailbox = await alphaWorker.ProcessAsync(
            new GraphMailboxNotification("controlled-mailbox-002", "msg-2", null),
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            TestContext.Current.CancellationToken);
        siblingMailbox.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Submitted);
        source.FetchCount.ShouldBe(1);
        client.Submissions.Count.ShouldBe(1);

        // Sibling tenant with the same mailbox ID remains active and processes normally.
        MailboxIntakeWorkerResult siblingTenant = await betaWorker.ProcessAsync(
            new GraphMailboxNotification("controlled-mailbox-001", "msg-3", null),
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            TestContext.Current.CancellationToken);
        siblingTenant.Kind.ShouldBe(MailboxIntakeWorkerResultKind.Submitted);
        source.FetchCount.ShouldBe(2);
        client.Submissions.Count.ShouldBe(2);
    }

    private sealed class MultiMailboxConfigurationProvider : IMailboxConfigurationProvider
    {
        public ValueTask<ControlledMailboxPattern?> ResolvePatternAsync(
            string tenantId,
            string notificationMailboxId,
            CancellationToken cancellationToken)
            => ValueTask.FromResult<ControlledMailboxPattern?>(new ControlledMailboxPattern(notificationMailboxId, "graph-message-v1"));
    }

    private sealed class CountingGraphSource : IGraphMailboxMessageSource
    {
        public int FetchCount { get; private set; }

        public ValueTask<GraphMailboxFetchResult> FetchMessageAsync(
            GraphMailboxNotification notification,
            CancellationToken cancellationToken)
        {
            FetchCount++;
            GraphMailboxMessage message = new(
                notification.MailboxId,
                notification.ProviderMessageId,
                $"<{notification.ProviderMessageId}@example.test>",
                "graph-conversation-001",
                null,
                new GraphMailboxParticipant("sender@example.test", "Sender"),
                null,
                [],
                [new GraphMailboxRecipient("to", "recipient@example.test", "Recipient")],
                new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero),
                null,
                null,
                "UTC",
                [],
                []);
            return ValueTask.FromResult(GraphMailboxFetchResult.Found(message));
        }
    }

    private sealed class RecordingChatBotClient : IChatBotClient
    {
        public List<(IChatBotCommand Command, ChatBotSurfaceOrigin Origin)> Submissions { get; } = [];

        public Task<CommandSubmissionResponse> SubmitAsync(
            IChatBotCommand command,
            string? correlationId = null,
            string? taskId = null,
            ChatBotSurfaceOrigin origin = ChatBotSurfaceOrigin.Api,
            CancellationToken cancellationToken = default)
        {
            Submissions.Add((command, origin));
            return Task.FromResult(new CommandSubmissionResponse
            {
                CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                CorrelationId = correlationId ?? "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            });
        }

        public Task<OperationStatus> GetOperationStatusAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<OperationAuditHistory> GetOperationAuditHistoryAsync(string operationId, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AssociationRoutingStatus> GetAssociationRoutingStatusAsync(string associationId, string? correlationId = null, string? taskId = null, string? intakeId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProjectConversationResponse> GetProjectConversationAsync(string projectId, string? cursor = null, int pageSize = 25, string? correlationId = null, string? taskId = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
