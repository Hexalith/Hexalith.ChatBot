using System.Text.Json;

using Hexalith.ChatBot.Client.Generated;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Tests.Gateway;
using Hexalith.ChatBot.Server.Tests.Gateway.Status;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Lifecycle;

public sealed class OperationStatusWorkflowStatusSinkTests
{
    /// <summary>A bounded workflow cause preserves progress at the HTTP receipt boundary.</summary>
    [Theory]
    [InlineData(CorrectionPropagationWorkflowFailureCodes.Unconfirmed, CorrectionPropagationWorkflowStatuses.Retrying,
        ChatBotMessageCodes.AssociationCorrectionStoreUnavailable)]
    [InlineData(CorrectionPropagationWorkflowFailureCodes.SloExceeded, CorrectionPropagationWorkflowStatuses.Delayed,
        ChatBotMessageCodes.AssociationCorrectionPropagationDelayed)]
    public async Task ManifestReceiptPreservesWorkflowProgress(string cause, string status, string expected)
    {
        var harness = new Workflows.CorrectionPropagationHarness();
        var request = harness.Request with { OperationAcceptedAtUtc = harness.UtcNow, OperationClass = "correction" };
        var store = new ReadModelOperationStatusStore(new AtomicOperationStatusReadModelStore());
        var sink = new OperationStatusWorkflowStatusSink(store, harness);
        var token = TestContext.Current.CancellationToken;
        await sink.ReportAsync(request, status, 2, cause, token);
        var stored = (await store.TryGetAsync(request.TenantId, request.OperationId, token)).ShouldNotBeNull();
        var wire = OperationStatusHttpResults.ToJsonElement(stored, harness.UtcNow);
        wire.GetProperty("reasonCode").GetString().ShouldBe(expected);
        wire.GetProperty("failureReasonCode").GetString().ShouldBe(expected);
        wire.GetProperty("workflowLastFailureCode").GetString().ShouldBe(expected);
        wire.GetProperty("workflowStatus").GetString().ShouldBe(status);
        wire.GetProperty("workflowRetryCount").GetInt32().ShouldBe(2);
        wire.GetProperty("workflowInstanceId").GetString().ShouldBe(request.WorkflowInstanceId);
    }

    [Theory]
    [InlineData("association_correction_case_resolution_unavailable", "association_correction_case_resolution_unavailable")]
    [InlineData("association_correction_store_unavailable", "association_correction_store_unavailable")]
    [InlineData("m0_store_invalidation_failed", "m0_store_invalidation_failed")]
    [InlineData("vector_reindex_failed", "vector_reindex_failed")]
    [InlineData("memories_correction_invalid_status", "memories_correction_invalid_status")]
    [InlineData("memories_correction_timed_out", "memories_correction_timed_out")]
    [InlineData("external-private-failure", "generic_denial")]
    public void StatusWireShouldPreserveKnownWorkflowCausesAndBoundUnknownExternalCause(string cause, string expected)
    {
        DateTimeOffset now = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            LifecycleState = LifecycleState.Correcting,
            AcceptedAt = now,
        };
        OperationStatusRecord record = OperationStatusRecord.Accepted("tenant-alpha", accepted, false, now) with
        {
            ReasonCode = cause,
            FailureReasonCode = cause,
            WorkflowLastFailureCode = cause,
        };

        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, now);

        wire.GetProperty("reasonCode").GetString().ShouldBe(expected);
        wire.GetProperty("failureReasonCode").GetString().ShouldBe(expected);
        if (expected == ChatBotMessageCodes.GenericDenial)
        {
            wire.TryGetProperty("workflowLastFailureCode", out _).ShouldBeFalse();
        }
        else
        {
            wire.GetProperty("workflowLastFailureCode").GetString().ShouldBe(expected);
        }
        wire.GetRawText().ShouldNotContain("external-private-failure", Case.Sensitive);
    }

    [Fact]
    public void UnknownStoredActionShouldResolveToTerminalDismissWithoutRawToken()
    {
        DateTimeOffset now = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            LifecycleState = LifecycleState.Correcting,
            AcceptedAt = now,
        };
        OperationStatusRecord record = OperationStatusRecord.Accepted("tenant-alpha", accepted, false, now) with
        {
            ReasonCode = "private_unknown_code",
            SafeNextActions = ["retry-later", "private-unsafe-action"],
            DuplicateSafetyNote = "restricted private owner detail",
            NextRetryAt = now.AddSeconds(-1),
            MaxAttempts = 5,
        };

        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, now);

        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
        wire.GetProperty("completionStatus").GetString().ShouldBe(OperationStatusRecord.Failed);
        wire.GetProperty("lifecycleState").GetString().ShouldBe("Failed");
        wire.GetProperty("maxAttempts").GetInt32().ShouldBe(1);
        wire.GetProperty("retryCount").GetInt32().ShouldBe(0);
        wire.GetProperty("workflowRetryCount").GetInt32().ShouldBe(0);
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe("dismiss");
        wire.GetRawText().ShouldNotContain("private-unsafe-action");
        wire.GetRawText().ShouldNotContain("restricted private owner detail");
    }

    [Fact]
    public void UnknownSecondaryReasonShouldTurnSuccessfulStoredStatusIntoTerminalDenial()
    {
        DateTimeOffset now = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            LifecycleState = LifecycleState.Corrected,
            AcceptedAt = now,
        };
        OperationStatusRecord record = OperationStatusRecord.Accepted("tenant-alpha", accepted, false, now) with
        {
            ReasonCode = ChatBotMessageCodes.CommandAccepted,
            FailureReasonCode = "private-unknown-reason",
            CompletionStatus = OperationStatusRecord.Completed,
            SafeNextActions = ["retry-later"],
            NextRetryAt = now.AddSeconds(-1),
            MaxAttempts = 5,
        };

        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, now);

        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
        wire.GetProperty("failureReasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
        wire.GetProperty("completionStatus").GetString().ShouldBe(OperationStatusRecord.Failed);
        wire.GetProperty("lifecycleState").GetString().ShouldBe("Failed");
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe("dismiss");
        wire.GetRawText().ShouldNotContain("private-unknown-reason");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitGenericDenialShouldSuppressSuccessfulStateAndOperationCounts(bool secondary)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        OperationStatusRecord record = OperationStatusRecord.Accepted("tenant-alpha", new CommandSubmissionResponse
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            LifecycleState = LifecycleState.Corrected,
            AcceptedAt = now,
        }, false, now) with
        {
            ReasonCode = secondary ? ChatBotMessageCodes.CommandAccepted : ChatBotMessageCodes.GenericDenial,
            FailureReasonCode = secondary ? ChatBotMessageCodes.GenericDenial : null,
            CompletionStatus = OperationStatusRecord.Completed,
            RetryCount = 2,
            MaxAttempts = 5,
            WorkflowRetryCount = 3,
            DuplicateAttemptCount = 4,
            SafeNextActions = ["retry-later"],
            NextRetryAt = now.AddSeconds(-1),
        };
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, now);
        wire.GetProperty("completionStatus").GetString().ShouldBe("failed");
        wire.GetProperty("lifecycleState").GetString().ShouldBe("Failed");
        wire.GetProperty("safeNextActions")[0].GetString().ShouldBe("dismiss");
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("maxAttempts").GetInt32().ShouldBe(1);
        foreach (string field in new[] { "retryCount", "workflowRetryCount", "duplicateAttemptCount" })
        {
            wire.GetProperty(field).GetInt32().ShouldBe(0);
        }
    }

    [Theory]
    [InlineData(ChatBotMessageCodes.CommandAccepted)]
    [InlineData(ChatBotMessageCodes.AssociationCorrectionPropagationPending)]
    [InlineData(ChatBotMessageCodes.RetryQueued)]
    public void WaitingOutcomeShouldNotInventRetryPermission(string code)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        OperationStatusRecord record = OperationStatusRecord.Accepted("tenant", new CommandSubmissionResponse
        {
            CommandId = "command", OperationId = "operation", CorrelationId = "correlation", AcceptedAt = now,
        }, false, now) with
        {
            ReasonCode = code,
            SafeNextActions = [ChatBotMessageNextActions.None],
            NextRetryAt = now.AddSeconds(-1),
            MaxAttempts = 5,
        };
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, now);
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("safeNextActions").EnumerateArray().ShouldNotContain(action => action.GetString() == "retry-later");
    }

    /// <summary>Each optional reason guard independently denies malformed stored metadata.</summary>
    /// <param name="field">The optional reason field to invalidate.</param>
    [Theory]
    [InlineData("terminal")]
    [InlineData("failure")]
    [InlineData("terminal-code")]
    [InlineData("workflow")]
    public void EachUnknownOptionalReasonShouldIndependentlyDenyOutcome(string field)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        OperationStatusRecord record = RetryableRecord(now);
        const string unknown = "private-optional-reason";
        record = field switch
        {
            "terminal" => record with { TerminalReason = unknown },
            "failure" => record with { FailureReasonCode = unknown },
            "terminal-code" => record with { TerminalReasonCode = unknown },
            _ => record with { WorkflowLastFailureCode = unknown },
        };
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, now);
        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
        wire.GetProperty("completionStatus").GetString().ShouldBe("failed");
        wire.GetProperty("lifecycleState").GetString().ShouldBe("Failed");
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("safeNextActions").EnumerateArray().ShouldHaveSingleItem().GetString().ShouldBe("dismiss");
        wire.GetRawText().ShouldNotContain(unknown);
    }

    /// <summary>The primary lifecycle guard denies an otherwise valid retryable stored status.</summary>
    [Fact]
    public void UndefinedPrimaryLifecycleShouldIndependentlyDenyOutcome()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        OperationStatusRecord record = RetryableRecord(now);
        JsonElement valid = OperationStatusHttpResults.ToJsonElement(record, now);
        valid.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.AuditUnavailable);
        valid.GetProperty("retryEligible").GetBoolean().ShouldBeTrue();

        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record with { LifecycleState = (LifecycleState)999999 }, now);
        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
        wire.GetProperty("completionStatus").GetString().ShouldBe("failed");
        wire.GetProperty("lifecycleState").GetString().ShouldBe("Failed");
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("safeNextActions").EnumerateArray().ShouldHaveSingleItem().GetString().ShouldBe("dismiss");
        wire.GetRawText().ShouldNotContain("999999");
    }

    /// <summary>Malformed nested reasons and lifecycle values deny the whole status.</summary>
    /// <param name="field">The nested field to invalidate.</param>
    [Theory]
    [InlineData("reason")]
    [InlineData("lifecycle")]
    [InlineData("generic")]
    public void NestedOnlyMalformedOutcomeShouldDenyWholeStatus(string field)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        CommandSubmissionResponse previous = new()
        {
            CommandId = "previous-command", OperationId = "previous-operation", CorrelationId = "previous-correlation",
            ReasonCode = field == "reason" ? (ChatBotMessageCode)999999 : field == "generic" ? ChatBotMessageCode.Generic_denial : ChatBotMessageCode.Command_accepted,
            LifecycleState = field == "lifecycle" ? (LifecycleState)999999 : LifecycleState.Proposed,
            RetryEligible = true,
            AcceptedAt = now,
        };
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(RetryableRecord(now) with { PriorOutcome = previous }, now);
        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.GenericDenial);
        wire.GetProperty("completionStatus").GetString().ShouldBe("failed");
        wire.GetProperty("lifecycleState").GetString().ShouldBe("Failed");
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        wire.GetProperty("safeNextActions").EnumerateArray().ShouldHaveSingleItem().GetString().ShouldBe("dismiss");
        wire.TryGetProperty("priorOutcome", out _).ShouldBeFalse();
        wire.GetRawText().ShouldNotContain("999999");
    }

    /// <summary>Nested retry permission cannot exceed the catalog action permission.</summary>
    /// <param name="reason">The nested catalog reason.</param>
    /// <param name="permitted">Whether that reason permits retry.</param>
    [Theory]
    [InlineData(ChatBotMessageCode.Command_accepted, false)]
    [InlineData(ChatBotMessageCode.Authentication_denied, false)]
    [InlineData(ChatBotMessageCode.Audit_unavailable, true)]
    public void NestedRetryEligibilityShouldIntersectCatalogPermission(ChatBotMessageCode reason, bool permitted)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        CommandSubmissionResponse previous = new()
        {
            CommandId = "previous-command", OperationId = "previous-operation", CorrelationId = "previous-correlation",
            ReasonCode = reason, LifecycleState = LifecycleState.Proposed, RetryEligible = true, AcceptedAt = now,
        };
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(RetryableRecord(now) with { PriorOutcome = previous }, now);
        wire.GetProperty("priorOutcome").GetProperty("retryEligible").GetBoolean().ShouldBe(permitted);
        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.AuditUnavailable);
    }

    /// <summary>Historical prior-outcome serialization falls back past blank operation and task identities to command identity.</summary>
    /// <param name="operationId">The stored prior operation identity.</param>
    /// <param name="taskId">The stored prior task identity.</param>
    /// <param name="expected">The expected serialized prior operation identity.</param>
    [Theory]
    [InlineData("accepted-operation", "historical-task", "accepted-operation")]
    [InlineData(null, "historical-task", "historical-task")]
    [InlineData("", "historical-task", "historical-task")]
    [InlineData(" ", null, "previous-command")]
    [InlineData(null, "", "previous-command")]
    [InlineData(null, " ", "previous-command")]
    [InlineData(" ", " ", "previous-command")]
    public void PriorOutcomeWireShouldSkipBlankTaskIdWhenResolvingHistoricalOperationId(string? operationId, string? taskId, string expected)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        CommandSubmissionResponse previous = new()
        {
            CommandId = "previous-command",
            OperationId = operationId!,
            CorrelationId = "previous-correlation",
            TaskId = taskId,
            ReasonCode = ChatBotMessageCode.Command_accepted,
            LifecycleState = LifecycleState.Proposed,
            AcceptedAt = now,
        };
        OperationStatusRecord record = RetryableRecord(now) with { PriorOutcome = previous };
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, now);
        wire.GetProperty("operationId").GetString().ShouldBe(record.OperationId);
        JsonElement priorOutcome = wire.GetProperty("priorOutcome");
        priorOutcome.GetProperty("operationId").GetString().ShouldBe(expected);
        bool hasTask = priorOutcome.TryGetProperty("taskId", out JsonElement wireTask);
        hasTask.ShouldBe(!string.IsNullOrWhiteSpace(taskId));
        if (hasTask)
        {
            wireTask.GetString().ShouldBe(taskId);
        }
    }

    /// <summary>Historical receipt resolution skips blank operation and task identities before falling back to command identity.</summary>
    /// <param name="operationId">The stored receipt operation identity.</param>
    /// <param name="taskId">The stored receipt task identity.</param>
    /// <param name="expected">The expected resolved operation identity.</param>
    [Theory]
    [InlineData("accepted-operation", "historical-task", "accepted-operation")]
    [InlineData(null, "historical-task", "historical-task")]
    [InlineData("", "historical-task", "historical-task")]
    [InlineData(" ", null, "01ARZ3NDEKTSV4RRFFQ69G5FAY")]
    [InlineData(null, "", "01ARZ3NDEKTSV4RRFFQ69G5FAY")]
    [InlineData(null, " ", "01ARZ3NDEKTSV4RRFFQ69G5FAY")]
    [InlineData(" ", " ", "01ARZ3NDEKTSV4RRFFQ69G5FAY")]
    public void OperationIdForAndAcceptedShouldSkipBlankTaskIdWhenResolvingHistoricalOperationId(
        string? operationId,
        string? taskId,
        string expected)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        CommandSubmissionResponse response = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            OperationId = operationId!,
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            TaskId = taskId,
            ReasonCode = ChatBotMessageCode.Command_accepted,
            LifecycleState = LifecycleState.Proposed,
            AcceptedAt = now,
        };

        OperationStatusRecord.OperationIdFor(response).ShouldBe(expected);
        OperationStatusRecord.Accepted("tenant", response, auditReconciliationRequired: false, now).OperationId.ShouldBe(expected);
    }

    private static OperationStatusRecord RetryableRecord(DateTimeOffset now)
        => OperationStatusRecord.Accepted("tenant", new CommandSubmissionResponse
        {
            CommandId = "command", OperationId = "operation", CorrelationId = "correlation", AcceptedAt = now,
            LifecycleState = LifecycleState.Proposed,
        }, false, now) with
        {
            ReasonCode = ChatBotMessageCodes.AuditUnavailable,
            SafeNextActions = [ChatBotMessageNextActions.RetryLater],
            NextRetryAt = now.AddSeconds(-1),
            MaxAttempts = 5,
        };

    [Theory]
    [InlineData(new string[] { "none" }, false)]
    [InlineData(new string[] { "retry-later", "private-unsafe-action", "escalate" }, true)]
    public void KnownCodeShouldOnlyExposeStoredActionsAllowedByCatalog(string[] storedActions, bool retryAllowed)
    {
        DateTimeOffset now = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            LifecycleState = LifecycleState.Correcting,
            AcceptedAt = now,
        };
        OperationStatusRecord record = OperationStatusRecord.Accepted("tenant-alpha", accepted, false, now) with
        {
            ReasonCode = ChatBotMessageCodes.AuditUnavailable,
            SafeNextActions = storedActions,
            NextRetryAt = now.AddSeconds(-1),
            MaxAttempts = 5,
        };

        JsonElement wire = OperationStatusHttpResults.ToJsonElement(record, now);

        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.AuditUnavailable);
        wire.GetProperty("retryEligible").GetBoolean().ShouldBe(retryAllowed);
        string[] actions = wire.GetProperty("safeNextActions").EnumerateArray()
            .Select(action => action.GetString()!).ToArray();
        actions.ShouldBe(retryAllowed ? ["retry-later"] : []);
        wire.GetRawText().ShouldNotContain("private-unsafe-action");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryActivityShouldPublishDueTimeAndEligibilityUntilAttemptLimit(bool sdk)
    {
        DateTimeOffset now = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        FixedClock clock = new(now);
        IOperationStatusStore store = sdk ? new ReadModelOperationStatusStore(new AtomicOperationStatusReadModelStore()) : new InMemoryOperationStatusStore();
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            LifecycleState = LifecycleState.Correcting,
            AcceptedAt = now,
            RetryEligible = false,
        };
        await store.UpsertAsync(OperationStatusRecord.Accepted("tenant-alpha", accepted, false, now),
            TestContext.Current.CancellationToken);
        CorrectionPropagationRequest request = new(
            "tenant-alpha", "actor-alpha", "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY", "correction-1", "wf-1", "project-001", "project-002", 3,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW", now, now.AddMinutes(10),
            OperationId: accepted.OperationId);
        OperationStatusWorkflowStatusSink sink = new(store, clock);
        CorrectionPropagationRetryStatusActivity activity = new(sink);

        _ = await activity.RunAsync(null!, new CorrectionPropagationRetryStatusInput(
            request, 1, CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable,
            RetryDueAt: now.AddSeconds(30)));

        OperationStatusRecord retry = (await store.TryGetAsync("tenant-alpha", accepted.OperationId,
            TestContext.Current.CancellationToken))!;
        retry.NextRetryAt.ShouldBe(now.AddSeconds(30));
        retry.RetryCount.ShouldBe(1);
        retry.MaxAttempts.ShouldBe(5);
        accepted.RetryEligible.ShouldBeFalse();
        OperationStatusHttpResults.ToJsonElement(retry, now).GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        OperationStatusHttpResults.ToJsonElement(retry, now.AddSeconds(30)).GetProperty("retryEligible").GetBoolean().ShouldBeTrue();
        OperationStatusHttpResults.ToJsonElement(retry with { RetryCount = 5 }, now.AddSeconds(30))
            .GetProperty("retryEligible").GetBoolean().ShouldBeFalse();

        _ = await activity.RunAsync(null!, new CorrectionPropagationRetryStatusInput(
            request, 5, CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable,
            CorrectionPropagationWorkflowStatuses.Failed));
        OperationStatusRecord failed = (await store.TryGetAsync("tenant-alpha", accepted.OperationId,
            TestContext.Current.CancellationToken))!;
        failed.RetryCount.ShouldBe(5);
        failed.NextRetryAt.ShouldBeNull();
        JsonElement failedWire = OperationStatusHttpResults.ToJsonElement(failed, now.AddSeconds(30));
        failedWire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        failedWire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationFailed);
        failedWire.GetProperty("failureReasonCode").GetString().ShouldBe(CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable);
        failedWire.GetProperty("workflowLastFailureCode").GetString().ShouldBe(CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable);
        failedWire.GetProperty("terminalReasonCode").GetString().ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationFailed);
        failedWire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe("escalate");

        await sink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Started, 0,
            CorrectionPropagationWorkflowFailureCodes.None, TestContext.Current.CancellationToken);
        OperationStatusRecord recovered = (await store.TryGetAsync("tenant-alpha", accepted.OperationId,
            TestContext.Current.CancellationToken))!;
        recovered.ReasonCode.ShouldBe("association_correction_propagation_pending");
        recovered.CompletionStatus.ShouldBe(OperationStatusRecord.AcceptedProjectionPending);
        recovered.WorkflowLastFailureCode.ShouldBeNull();
        recovered.FailureReasonCode.ShouldBeNull();
        recovered.TerminalReasonCode.ShouldBeNull();
        recovered.SafeNextActions.Single().ShouldBe("retry-later");

        await sink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Completed, 0,
            CorrectionPropagationWorkflowFailureCodes.None, TestContext.Current.CancellationToken);
        OperationStatusRecord completed = (await store.TryGetAsync("tenant-alpha", accepted.OperationId,
            TestContext.Current.CancellationToken))!;
        completed.ReasonCode.ShouldBe("association_correction_propagation_complete");
        completed.CompletionStatus.ShouldBe(OperationStatusRecord.Completed);
        completed.SafeNextActions.Single().ShouldBe("none");
    }

    [Theory]
    [InlineData(false, CorrectionPropagationWorkflowStatuses.Started)]
    [InlineData(false, CorrectionPropagationWorkflowStatuses.Retrying)]
    [InlineData(false, CorrectionPropagationWorkflowStatuses.Delayed)]
    [InlineData(false, CorrectionPropagationWorkflowStatuses.Failed)]
    [InlineData(true, CorrectionPropagationWorkflowStatuses.Started)]
    [InlineData(true, CorrectionPropagationWorkflowStatuses.Retrying)]
    [InlineData(true, CorrectionPropagationWorkflowStatuses.Delayed)]
    [InlineData(true, CorrectionPropagationWorkflowStatuses.Failed)]
    public async Task OlderWorkflowReportLosingAtomicWriteShouldPreserveCompletedProgressAndDisableRetry(bool sdk, string olderStatus)
    {
        using RacingOperationStatusStore store = new(sdk) { SecondWriterWins = true };
        DateTimeOffset now = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        OperationStatusWorkflowStatusSink olderSink = new(store, new FixedClock(now));
        OperationStatusWorkflowStatusSink completionSink = new(store, new FixedClock(now.AddSeconds(1)));
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY", CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX", LifecycleState = LifecycleState.Correcting, AcceptedAt = now,
        };
        await store.UpsertAsync(OperationStatusRecord.Accepted("tenant-alpha", accepted, false, now), TestContext.Current.CancellationToken);
        CorrectionPropagationRequest request = new("tenant-alpha", "actor", "association", "intake", "correction", "workflow",
            "prior-project", "corrected-project", 1, accepted.CorrelationId, now, now.AddMinutes(1), OperationId: accepted.OperationId);
        await olderSink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Retrying, 1,
            CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, TestContext.Current.CancellationToken, retryDueAt: now);
        OperationStatusRecord pending = (await store.TryGetAsync(request.TenantId, request.OperationId, TestContext.Current.CancellationToken))!;
        OperationStatusHttpResults.ToJsonElement(pending, now).GetProperty("retryEligible").GetBoolean().ShouldBeTrue();
        await RaceWorkflowReportsAsync(store,
            token => olderSink.ReportAsync(request, olderStatus, 3,
                CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, token, retryDueAt: now.AddSeconds(30)),
            token => completionSink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Completed, 0,
                CorrectionPropagationWorkflowFailureCodes.None, token));
        OperationStatusRecord completed = (await store.TryGetAsync(request.TenantId, request.OperationId, TestContext.Current.CancellationToken))!;
        completed.WorkflowInstanceId.ShouldBe(request.WorkflowInstanceId);
        completed.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        completed.WorkflowRetryCount.ShouldBe(0);
        completed.CompletionStatus.ShouldBe(OperationStatusRecord.Completed);
        completed.ReasonCode.ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationComplete);
        completed.SafeNextActions.ShouldBe([ChatBotMessageNextActions.None]);
        completed.NextRetryAt.ShouldBeNull();
        completed.FailureReasonCode.ShouldBeNull();
        completed.WorkflowLastFailureCode.ShouldBeNull();
        completed.LastUpdatedAt.ShouldBe(now.AddSeconds(1));
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(completed, now.AddMinutes(1));
        wire.GetProperty("workflowStatus").GetString().ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
        wire.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationComplete);
        wire.GetProperty("safeNextActions").EnumerateArray().Single().GetString().ShouldBe(ChatBotMessageNextActions.None);
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        store.CallbackCount.ShouldBe(3);
        if (sdk)
        {
            store.ConditionalConflicts.ShouldBe(1);
        }
    }

    [Theory]
    [InlineData(false, CorrectionPropagationWorkflowStatuses.Retrying)]
    [InlineData(false, CorrectionPropagationWorkflowStatuses.Delayed)]
    [InlineData(true, CorrectionPropagationWorkflowStatuses.Retrying)]
    [InlineData(true, CorrectionPropagationWorkflowStatuses.Delayed)]
    public async Task OlderRetryingOrDelayedReportLosingAtomicWriteShouldPreserveFailedWorkflow(bool sdk, string olderStatus)
    {
        using RacingOperationStatusStore store = new(sdk) { SecondWriterWins = true };
        DateTimeOffset now = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        OperationStatusWorkflowStatusSink olderSink = new(store, new FixedClock(now));
        OperationStatusWorkflowStatusSink failureSink = new(store, new FixedClock(now.AddSeconds(1)));
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY", CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX", LifecycleState = LifecycleState.Correcting, AcceptedAt = now,
        };
        await store.UpsertAsync(OperationStatusRecord.Accepted("tenant-alpha", accepted, false, now), TestContext.Current.CancellationToken);
        CorrectionPropagationRequest request = new("tenant-alpha", "actor", "association", "intake", "correction", "workflow",
            "prior-project", "corrected-project", 1, accepted.CorrelationId, now, now.AddMinutes(1), OperationId: accepted.OperationId);
        await olderSink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Retrying, 1,
            CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, TestContext.Current.CancellationToken, retryDueAt: now);
        await RaceWorkflowReportsAsync(store,
            token => olderSink.ReportAsync(request, olderStatus, olderStatus == CorrectionPropagationWorkflowStatuses.Retrying ? 4 : 0,
                CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, token, retryDueAt: now.AddSeconds(30)),
            token => failureSink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Failed, 5,
                CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, token));
        OperationStatusRecord failed = (await store.TryGetAsync(request.TenantId, request.OperationId, TestContext.Current.CancellationToken))!;
        failed.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Failed);
        failed.WorkflowRetryCount.ShouldBe(5);
        failed.RetryCount.ShouldBe(5);
        failed.CompletionStatus.ShouldBe(OperationStatusRecord.Failed);
        failed.ReasonCode.ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationFailed);
        failed.TerminalReasonCode.ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationFailed);
        failed.TerminalReason.ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationFailed);
        failed.FailureReasonCode.ShouldBe(CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable);
        failed.SafeNextActions.ShouldBe([ChatBotMessageCatalog.Resolve(ChatBotMessageCodes.AssociationCorrectionPropagationFailed).NextAction]);
        failed.NextRetryAt.ShouldBeNull();
        failed.LastUpdatedAt.ShouldBe(now.AddSeconds(1));
        JsonElement wire = OperationStatusHttpResults.ToJsonElement(failed, now.AddMinutes(1));
        wire.GetProperty("terminalReasonCode").GetString().ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationFailed);
        wire.GetProperty("terminalReason").GetString().ShouldBe(ChatBotMessageCodes.AssociationCorrectionPropagationFailed);
        wire.GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        store.CallbackCount.ShouldBe(3);
        if (sdk)
        {
            store.ConditionalConflicts.ShouldBe(1);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LowerRetryingReportLosingAtomicWriteShouldNotRewindRetryProgress(bool sdk)
    {
        using RacingOperationStatusStore store = new(sdk) { SecondWriterWins = true };
        DateTimeOffset now = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        OperationStatusWorkflowStatusSink olderSink = new(store, new FixedClock(now));
        OperationStatusWorkflowStatusSink newerSink = new(store, new FixedClock(now.AddSeconds(1)));
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY", CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX", LifecycleState = LifecycleState.Correcting, AcceptedAt = now,
        };
        await store.UpsertAsync(OperationStatusRecord.Accepted("tenant-alpha", accepted, false, now), TestContext.Current.CancellationToken);
        CorrectionPropagationRequest request = new("tenant-alpha", "actor", "association", "intake", "correction", "workflow",
            "prior-project", "corrected-project", 1, accepted.CorrelationId, now, now.AddMinutes(1), OperationId: accepted.OperationId);
        await olderSink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Retrying, 1,
            CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, TestContext.Current.CancellationToken, retryDueAt: now);
        await RaceWorkflowReportsAsync(store,
            token => olderSink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Retrying, 1,
                CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, token, retryDueAt: now.AddSeconds(30)),
            token => newerSink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Retrying, 3,
                CorrectionPropagationWorkflowFailureCodes.CaseResolutionUnavailable, token, retryDueAt: now.AddSeconds(90)));
        OperationStatusRecord retrying = (await store.TryGetAsync(request.TenantId, request.OperationId, TestContext.Current.CancellationToken))!;
        retrying.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Retrying);
        retrying.WorkflowRetryCount.ShouldBe(3);
        retrying.RetryCount.ShouldBe(3);
        retrying.NextRetryAt.ShouldBe(now.AddSeconds(90));
        retrying.LastUpdatedAt.ShouldBe(now.AddSeconds(1));
        OperationStatusHttpResults.ToJsonElement(retrying, now.AddSeconds(30)).GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        OperationStatusHttpResults.ToJsonElement(retrying, now.AddSeconds(90)).GetProperty("retryEligible").GetBoolean().ShouldBeTrue();
        store.CallbackCount.ShouldBe(3);
        if (sdk)
        {
            store.ConditionalConflicts.ShouldBe(1);
        }
    }

    private static async Task RaceWorkflowReportsAsync(RacingOperationStatusStore store,
        Func<CancellationToken, ValueTask> olderReport, Func<CancellationToken, ValueTask> newerReport)
    {
        using CancellationTokenSource race = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        CancellationToken token = race.Token;
        store.Arm();
        Task older = Task.Run(() => olderReport(token).AsTask(), token);

        async Task ReportNewerAsync()
        {
            try
            {
                Task first = await Task.WhenAny(older, store.FirstSnapshotRead).WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
                if (first == older)
                {
                    await older.ConfigureAwait(false);
                    throw new InvalidOperationException("The older workflow report completed without entering the status update.");
                }

                await newerReport(token).ConfigureAwait(false);
            }
            catch
            {
                await race.CancelAsync().ConfigureAwait(false);
                throw;
            }
        }

        await Task.WhenAll(ReportNewerAsync(), older).ConfigureAwait(false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EqualCountRetryingReportShouldAdvanceRetryDueTime(bool sdk)
    {
        IOperationStatusStore store = sdk ? new ReadModelOperationStatusStore(new AtomicOperationStatusReadModelStore()) : new InMemoryOperationStatusStore();
        DateTimeOffset now = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        OperationStatusWorkflowStatusSink firstPollSink = new(store, new FixedClock(now));
        OperationStatusWorkflowStatusSink secondPollSink = new(store, new FixedClock(now.AddSeconds(30)));
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY", CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            OperationId = "01ARZ3NDEKTSV4RRFFQ69G5FAX", LifecycleState = LifecycleState.Correcting, AcceptedAt = now,
        };
        await store.UpsertAsync(OperationStatusRecord.Accepted("tenant-alpha", accepted, false, now), TestContext.Current.CancellationToken);
        CorrectionPropagationRequest request = new("tenant-alpha", "actor", "association", "intake", "correction", "workflow",
            "prior-project", "corrected-project", 1, accepted.CorrelationId, now, now.AddMinutes(1), OperationId: accepted.OperationId);

        // Pending-store polls always report Retrying(0); when the Started publication between two polls is lost,
        // the next poll must still replace the earlier due time.
        await firstPollSink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Retrying, 0,
            CorrectionPropagationWorkflowFailureCodes.None, TestContext.Current.CancellationToken, retryDueAt: now.AddSeconds(30));
        await secondPollSink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Retrying, 0,
            CorrectionPropagationWorkflowFailureCodes.None, TestContext.Current.CancellationToken, retryDueAt: now.AddSeconds(60));

        OperationStatusRecord retrying = (await store.TryGetAsync(request.TenantId, request.OperationId, TestContext.Current.CancellationToken))!;
        retrying.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Retrying);
        retrying.WorkflowRetryCount.ShouldBe(0);
        retrying.RetryCount.ShouldBe(0);
        retrying.NextRetryAt.ShouldBe(now.AddSeconds(60));
        retrying.LastUpdatedAt.ShouldBe(now.AddSeconds(30));
        OperationStatusHttpResults.ToJsonElement(retrying, now.AddSeconds(30)).GetProperty("retryEligible").GetBoolean().ShouldBeFalse();
        OperationStatusHttpResults.ToJsonElement(retrying, now.AddSeconds(60)).GetProperty("retryEligible").GetBoolean().ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkflowReportForAbsentOperationShouldRemainAbsent(bool sdk)
    {
        IOperationStatusStore store = sdk ? new ReadModelOperationStatusStore(new AtomicOperationStatusReadModelStore()) : new InMemoryOperationStatusStore();
        FixedClock clock = new(new DateTimeOffset(2026, 8, 9, 10, 0, 0, TimeSpan.Zero));
        OperationStatusWorkflowStatusSink sink = new(store, clock);
        CorrectionPropagationRequest request = new("tenant-alpha", "actor", "association", "intake", "correction", "workflow",
            "prior-project", "corrected-project", 1, "01ARZ3NDEKTSV4RRFFQ69G5FAW", clock.UtcNow, clock.UtcNow.AddMinutes(1),
            OperationId: "01ARZ3NDEKTSV4RRFFQ69G5FAX");
        await sink.ReportAsync(request, CorrectionPropagationWorkflowStatuses.Completed, 0, null, TestContext.Current.CancellationToken);
        (await store.TryGetAsync(request.TenantId, request.OperationId, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Theory]
    [InlineData(null, "01ARZ3NDEKTSV4RRFFQ69G5FAX", false)]
    [InlineData("", "01ARZ3NDEKTSV4RRFFQ69G5FAX", false)]
    [InlineData(" ", "01ARZ3NDEKTSV4RRFFQ69G5FAX", false)]
    [InlineData(null, "01ARZ3NDEKTSV4RRFFQ69G5FAX", true)]
    [InlineData("", "01ARZ3NDEKTSV4RRFFQ69G5FAX", true)]
    [InlineData(" ", "01ARZ3NDEKTSV4RRFFQ69G5FAX", true)]
    [InlineData("tenant-alpha", null, false)]
    [InlineData("tenant-alpha", "", false)]
    [InlineData("tenant-alpha", " ", false)]
    [InlineData("tenant-alpha", null, true)]
    [InlineData("tenant-alpha", "", true)]
    [InlineData("tenant-alpha", " ", true)]
    public async Task WorkflowReportWithoutTenantShouldBeIgnoredWithoutAStoreKeyFailure(string? tenantId, string? operationId, bool sdk)
    {
        int writeAttempts = 0;
        AtomicOperationStatusReadModelStore? backing = sdk ? new AtomicOperationStatusReadModelStore() : null;
        IOperationStatusStore store = backing is not null
            ? new ReadModelOperationStatusStore(backing)
            : new FaultingGatewayOperationStatusStore(() => writeAttempts++);
        FixedClock clock = new(new DateTimeOffset(2026, 8, 9, 10, 0, 0, TimeSpan.Zero));
        CorrectionPropagationRequest request = new(tenantId!, "actor", "association", "intake", "correction", "workflow",
            "prior-project", "corrected-project", 1, "01ARZ3NDEKTSV4RRFFQ69G5FAW", clock.UtcNow, clock.UtcNow.AddMinutes(1),
            OperationId: operationId!, OperationAcceptedAtUtc: clock.UtcNow, OperationClass: "correction");

        await Should.NotThrowAsync(() => new OperationStatusWorkflowStatusSink(store, clock)
            .ReportAsync(request, CorrectionPropagationWorkflowStatuses.Started, 0, null, TestContext.Current.CancellationToken).AsTask());
        if (backing is not null)
        {
            backing.ConditionalSaveCalls.ShouldBe(0);
        }
        else
        {
            writeAttempts.ShouldBe(0);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReceiptBoundReportShouldNotRecordAnUpdateBeforeThePreparedAcceptanceOnClockSkew(bool sdk)
    {
        IOperationStatusStore store = sdk ? new ReadModelOperationStatusStore(new AtomicOperationStatusReadModelStore()) : new InMemoryOperationStatusStore();
        DateTimeOffset acceptedAt = new(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);
        FixedClock skewed = new(acceptedAt.AddSeconds(-5));
        CorrectionPropagationRequest request = new("tenant-alpha", "actor", "association", "intake", "correction", "workflow",
            "prior-project", "corrected-project", 1, "01ARZ3NDEKTSV4RRFFQ69G5FAW", skewed.UtcNow, skewed.UtcNow.AddMinutes(1),
            OperationId: "01ARZ3NDEKTSV4RRFFQ69G5FAX", OperationAcceptedAtUtc: acceptedAt, OperationClass: "correction");

        await new OperationStatusWorkflowStatusSink(store, skewed)
            .ReportAsync(request, CorrectionPropagationWorkflowStatuses.Started, 0, null, TestContext.Current.CancellationToken);

        OperationStatusRecord initialized = (await store.TryGetAsync(request.TenantId, request.OperationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        initialized.AcceptedAt.ShouldBe(acceptedAt);
        initialized.LastUpdatedAt.ShouldBe(acceptedAt);
        initialized.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Started);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReportAsyncShouldWriteWorkflowFieldsOntoExistingOperationStatus(bool sdk)
    {
        IOperationStatusStore store = sdk ? new ReadModelOperationStatusStore(new AtomicOperationStatusReadModelStore()) : new InMemoryOperationStatusStore();
        FixedClock clock = new(new DateTimeOffset(2026, 8, 9, 10, 0, 0, TimeSpan.Zero));
        OperationStatusWorkflowStatusSink sink = new(store, clock);
        CommandSubmissionResponse accepted = new()
        {
            CommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            LifecycleState = LifecycleState.Correcting,
            AcceptedAt = clock.UtcNow,
        };
        await store.UpsertAsync(
            OperationStatusRecord.Accepted("tenant-alpha", accepted, auditReconciliationRequired: false, clock.UtcNow),
            TestContext.Current.CancellationToken);

        CorrectionPropagationRequest request = new(
            "tenant-alpha",
            "actor-alpha",
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "01ARZ3NDEKTSV4RRFFQ69G5FAY",
            "correction-1",
            "wf-1",
            "project-001",
            "project-002",
            3,
            "01ARZ3NDEKTSV4RRFFQ69G5FAW",
            clock.UtcNow,
            clock.UtcNow.AddMinutes(10),
            OperationId: "01ARZ3NDEKTSV4RRFFQ69G5FAX");

        await sink.ReportAsync(
            request,
            CorrectionPropagationWorkflowStatuses.Started,
            workflowRetryCount: 0,
            CorrectionPropagationWorkflowFailureCodes.None,
            TestContext.Current.CancellationToken);

        OperationStatusRecord? updated = await store.TryGetAsync(
            "tenant-alpha",
            "01ARZ3NDEKTSV4RRFFQ69G5FAX",
            TestContext.Current.CancellationToken);
        updated.ShouldNotBeNull();
        updated.WorkflowInstanceId.ShouldBe("wf-1");
        updated.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Started);
        updated.WorkflowRetryCount.ShouldBe(0);
        updated.WorkflowLastFailureCode.ShouldBeNull();
    }

    /// <summary>
    /// A receipt-bound workflow report must never touch a canonical fold or a legacy record whose receipt identity
    /// differs in any of the four bound fields; the matching control row still applies.
    /// </summary>
    /// <param name="mismatch">The seeded record mismatch scenario or matching control case.</param>
    /// <param name="sdk">Whether to run against the SDK read-model status store instead of the in-memory store.</param>
    [Theory]
    [InlineData("canonical", false)]
    [InlineData("canonical", true)]
    [InlineData("canonical-unbound", false)]
    [InlineData("canonical-unbound", true)]
    [InlineData("command", false)]
    [InlineData("command", true)]
    [InlineData("correlation", false)]
    [InlineData("correlation", true)]
    [InlineData("accepted-at", false)]
    [InlineData("accepted-at", true)]
    [InlineData("operation-class", false)]
    [InlineData("operation-class", true)]
    [InlineData("matching", false)]
    [InlineData("matching", true)]
    public async Task ReceiptBoundReportShouldSkipCanonicalRecordsAndEveryReceiptIdentityMismatch(string mismatch, bool sdk)
    {
        ArgumentNullException.ThrowIfNull(mismatch);
        AtomicOperationStatusReadModelStore? backing = sdk ? new() : null;
        IOperationStatusStore store = backing is null ? new InMemoryOperationStatusStore() : new ReadModelOperationStatusStore(backing);
        const string operationId = Hexalith.ChatBot.Server.Tests.Operations.CommandOperationContractTests.OperationId;
        const string correlationId = Hexalith.ChatBot.Server.Tests.Operations.CommandOperationContractTests.CorrelationId;
        DateTimeOffset acceptedAt = Hexalith.ChatBot.Server.Tests.Operations.CommandOperationContractTests.CreatedAt;
        FixedClock clock = new(acceptedAt.AddMinutes(5));
        OperationStatusRecord seeded = mismatch.StartsWith("canonical", StringComparison.Ordinal)
            ? OperationStatusRecord.FromCanonical(Hexalith.ChatBot.Server.Tests.Operations.CommandOperationContractTests.Advance(
                Hexalith.ChatBot.Server.Tests.Operations.CommandOperationContractTests.Advance(
                    Hexalith.ChatBot.Server.Tests.Operations.CommandOperationContractTests.Received(),
                    Hexalith.ChatBot.Contracts.Enums.CommandExecutionState.Admitted),
                Hexalith.ChatBot.Contracts.Enums.CommandExecutionState.Committed, 1))
            : OperationStatusRecord.Accepted("tenant-alpha", new CommandSubmissionResponse
            {
                CommandId = mismatch == "command" ? "01ARZ3NDEKTSV4RRFFQ69G5FAY" : operationId,
                OperationId = operationId,
                CorrelationId = correlationId,
                LifecycleState = LifecycleState.Proposed,
                AcceptedAt = acceptedAt,
            }, auditReconciliationRequired: false, acceptedAt);
        await store.UpsertAsync(seeded, TestContext.Current.CancellationToken);
        backing?.ConditionalSaveCalls.ShouldBe(1);
        OperationStatusRecord before = (await store.TryGetAsync("tenant-alpha", operationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        string retained = JsonSerializer.Serialize(before);
        CorrectionPropagationRequest request = new("tenant-alpha", "actor-alpha", "association", "intake", "correction", "wf-1",
            "prior-project", "corrected-project", 1,
            mismatch == "correlation" ? "01ARZ3NDEKTSV4RRFFQ69G5FAZ" : correlationId,
            clock.UtcNow, clock.UtcNow.AddMinutes(1), OperationId: operationId,
            OperationAcceptedAtUtc: mismatch == "canonical-unbound" ? null : mismatch == "accepted-at" ? before.AcceptedAt.AddSeconds(1) : before.AcceptedAt,
            OperationClass: mismatch == "canonical-unbound" ? null : mismatch == "operation-class" ? "message-intake" : before.OperationClass);

        await new OperationStatusWorkflowStatusSink(store, clock).ReportAsync(request, CorrectionPropagationWorkflowStatuses.Completed, 2, null,
            TestContext.Current.CancellationToken);

        OperationStatusRecord after = (await store.TryGetAsync("tenant-alpha", operationId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        if (mismatch == "matching")
        {
            backing?.ConditionalSaveCalls.ShouldBe(2);
            after.WorkflowStatus.ShouldBe(CorrectionPropagationWorkflowStatuses.Completed);
            after.WorkflowRetryCount.ShouldBe(2);
            after.CompletionStatus.ShouldBe(OperationStatusRecord.Completed);
        }
        else
        {
            backing?.ConditionalSaveCalls.ShouldBe(1);
            JsonSerializer.Serialize(after).ShouldBe(retained);
            after.WorkflowStatus.ShouldBeNull();
        }
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : ISystemClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
