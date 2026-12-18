using System.Security.Cryptography;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;

namespace Hexalith.ChatBot.Server.Audit;

/// <summary>Builds a redacted attempt from validated metadata. The live durable binding remains unavailable (A6/A13).</summary>
internal sealed class ChatBotAttemptRecorder(
    ISystemClock clock, IChatBotAttemptSink? sink = null, TimeSpan? acknowledgementTimeout = null)
{
    /// <summary>Explicit marker for unavailable facts.</summary>
    internal const string Unavailable = "unavailable";

    private static readonly TimeSpan DefaultAcknowledgementTimeout = TimeSpan.FromMilliseconds(500);

    private static readonly HashSet<string> CatalogReasons = ChatBotMessageCatalog.Entries.Select(static entry => entry.Code)
        .Concat(typeof(ChatBotAuthorizationReasonCodes).GetFields().Where(static field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(static field => (string)field.GetRawConstantValue()!))
        .Concat([ChatBotRefusalReasonCodes.PolicySnapshotUnavailable, ChatBotRefusalReasonCodes.ApprovalStateInvalid,
            LifecycleTransitionReasonCodes.InvalidTransition, "idempotency_conflict_association_decision", "queue_summary_read", "missing_project_authorization",
            "risk_not_low_risk", "missing_context_package", "low_risk_policy_false", "policy_surface_mismatch", "insufficient-authority"])
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>Attempts to record evidence without permitting a dependency failure to change a safe refusal.</summary>
    internal async ValueTask<bool> RecordAsync(
        ChatBotAttemptKind kind, ChatBotRequestContext? actor, string operation, string reason, string? correlationId,
        CancellationToken cancellationToken, string? trustedScope = null, string? trustedPolicy = null,
        IReadOnlyList<string>? trustedEvidence = null, ChatBotOperationId? boundOperationId = null,
        string? authorizedDecisionSlotId = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (sink is null) { return false; }
        string[] evidence = (trustedEvidence ?? []).Select(SafeMetadata).Distinct(StringComparer.Ordinal).ToArray();
        string tenantId = SafeMetadata(actor?.TenantId);
        string operationId = tenantId != Unavailable && boundOperationId is { Value: not null } identity ? identity.Value : Unavailable;
        ChatBotAttemptRecord attempt = new(clock.UtcNow.ToUniversalTime(), tenantId, SafeMetadata(trustedScope),
            SafeMetadata(actor?.SubjectId), actor?.ActorClass is "human" or "service" or "ai" ? actor.ActorClass : Unavailable,
            SafeMetadata(operation), operationId, DecisionSlotReference(actor, tenantId, operationId, authorizedDecisionSlotId),
            kind, CatalogReasons.Contains(reason) ? reason : Unavailable,
            ChatBotCorrelationId.TryParse(correlationId, out ChatBotCorrelationId correlation) ? correlation.Value : Unavailable,
            SafeMetadata(trustedPolicy), evidence.Length == 0 ? [Unavailable] : evidence,
            actor is null ? Unavailable : ChatBotSurfaceOrigins.ToWireValue(actor.Origin),
            "metadata_only", kind == ChatBotAttemptKind.RestrictedReadRequested ? "read_requested" : "denied");
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(acknowledgementTimeout ?? DefaultAcknowledgementTimeout);
        CancellationToken sinkToken = deadline.Token;
        // A sink might ignore cancellation or block even before it supplies an awaitable. Bound the caller's
        // wait independently, and never retry an uncertain acknowledgement on the protected read path.
        Task<bool> pending = Task.Run(async () => await sink.RecordAsync(attempt, sinkToken).ConfigureAwait(false), sinkToken);
        try
        {
            bool recorded = await pending.WaitAsync(sinkToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return recorded && !sinkToken.IsCancellationRequested;
        }
        catch (Exception)
        {
            _ = pending.ContinueWith(static failed => _ = failed.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    private static string DecisionSlotReference(ChatBotRequestContext? actor, string tenantId, string operationId, string? authorizedSlot)
    {
        if (actor?.ActorClass != "human" || operationId == Unavailable || SafeMetadata(authorizedSlot) == Unavailable)
        {
            return Unavailable;
        }

        // A tenant-scoped opaque reference preserves category and equality without exporting the owner slot value.
        byte[] identity = JsonSerializer.SerializeToUtf8Bytes(new[] { "chatbot-attempt-slot-v1", tenantId, authorizedSlot });
        return "decision-slot:" + Convert.ToHexStringLower(SHA256.HashData(identity));
    }

    private static string SafeMetadata(string? value)
        => value is not null && !value.Contains('@', StringComparison.Ordinal)
            ? AuditMetadata.SafeOptionalToken(value) ?? Unavailable
            : Unavailable;
}
