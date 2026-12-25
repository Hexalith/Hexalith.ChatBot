using System.Text.Json;

using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>Submits trusted workflow commands with an envelope-bound admission marker.</summary>
internal sealed class EventStoreCorrectionPropagationCommandWriter(
    IEventStoreGatewayClient eventStore,
    IChatBotAdmissionMarker admissionMarker,
    IServiceScopeFactory? scopes = null,
    int commitPollAttempts = 8,
    TimeSpan? commitPollDelay = null) : ICorrectionPropagationCommandWriter
{
    /// <inheritdoc/>
    public int CommitPollAttempts => Math.Max(1, commitPollAttempts);

    /// <inheritdoc/>
    public TimeSpan CommitPollDelay => commitPollDelay ?? TimeSpan.FromMilliseconds(250);

    /// <inheritdoc/>
    public async ValueTask<GovernedOperationState?> ReadAsync(CorrectionPropagationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using IServiceScope scope = scopes?.CreateScope() ?? throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
        return await scope.ServiceProvider.GetRequiredService<MailboxAssociationSourceReader>()
            .ReadDecisionStateAsync(request.TenantId, request.AssociationId, expected: null, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask SubmitAsync<TCommand>(
        CorrectionPropagationRequest request,
        string commandType,
        TCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandType);
        ArgumentNullException.ThrowIfNull(command);

        _ = request.RequireManifest();
        if (commandType != typeof(TCommand).Name ||
            command is not (StartMailboxAssociationCorrectionPropagation or DelayMailboxAssociationCorrectionPropagation or
                AcknowledgeMailboxAssociationCorrectionStoreInvalidated { Outcome: "failed", ImpactProof.ActorId: CorrectionImpactManifest.Coordinator }))
        {
            throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
        }

        // Retransmission reuses a bounded ID. A new failure at a new head must not collide with a past attempt.
        var attempt = command as AcknowledgeMailboxAssociationCorrectionStoreInvalidated;
        string messageId = AssociationRoutingAudit.Digest(new
        {
            request.TenantId, request.AssociationId, request.CorrectionId, request.SourceVersion,
            request.OperationId, request.WorkflowInstanceId, commandType, StoreKey = attempt?.StoreKey,
            Revision = attempt?.ImpactProof?.ExpectedRevision, Evidence = attempt?.ImpactProof?.EvidenceDigest,
        });
        const string actorId = CorrectionImpactManifest.Coordinator;
        JsonElement payload = JsonSerializer.SerializeToElement(command);
        SubmitCommandRequest submit = new(
            MessageId: messageId,
            Tenant: request.TenantId,
            Domain: ChatBotEventStore.DomainName,
            AggregateId: request.AssociationId,
            CommandType: commandType,
            Payload: payload,
            CorrelationId: request.CorrelationId,
            IdempotencyKey: messageId,
            Extensions: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["surfaceOrigin"] = "workflow",
                ["actorType"] = "system",
                ["actorId"] = actorId,
                [DataProtectionChatBotAdmissionMarker.ExtensionKey] = admissionMarker.Create(messageId, request.TenantId,
                    request.AssociationId, commandType, payload, request.CorrelationId, actorId, "workflow", null),
                ["workflowInstanceId"] = request.WorkflowInstanceId,
            });

        try
        {
            var receipt = await eventStore.SubmitCommandAsync(submit, cancellationToken).ConfigureAwait(false);
            if (receipt.MessageId != messageId || receipt.CorrelationId != request.CorrelationId)
            {
                throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
            }
        }
        catch (EventStoreGatewayException exception) when (exception.StatusCode == 409)
        {
            // Activities verify committed stream evidence after submission, including duplicate delivery.
        }
    }
}
