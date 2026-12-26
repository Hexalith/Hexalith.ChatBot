using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Exercises the real operation validator with a controlled owner head and synthetic atomic participation.</summary>
/// <param name="readRevision">Current revision of the synthetic event stream.</param>
internal sealed class SyntheticAssociationAdmissionValidator(Func<long> readRevision) : IChatBotAdmissionEvidenceValidator
{
    /// <summary>Original admitted input for the simulated owner's terminal receipt.</summary>
    internal ChatBotGatewayContext? Admitted { get; private set; }

    internal IReadOnlyDictionary<string, string> DecisionProof { get; init; } = new Dictionary<string, string>();
    /// <summary>Overrides the proof for stale-revision refusal tests.</summary>
    internal string? AuthorizedSlot { get; init; }
    internal bool RefuseFinalAudit { get; init; }
    internal bool RefuseFinalProfile { get; init; }
    internal bool FinalAuditChecked { get; private set; }
    internal Hexalith.ChatBot.Server.Audit.ISystemClock? Clock { get; init; }

    /// <summary>Simulates a stalled owner on the first automatic commit check.</summary>
    internal bool DelayAutomaticRefresh { get; init; }

    /// <inheritdoc />
    public async ValueTask<string?> ValidateOperationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        if (DelayAutomaticRefresh && context.ScoringPreparation?.VerifyOwnerAsync is not null)
        {
            await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
        }

        Admitted = context;
        var source = new SyntheticAdmissionEvidenceSource();
        if (Clock is not null) { source.UtcNow = Clock.UtcNow; }
        long revision = readRevision();
        source.ProfileEvidence = new(context.TenantBinding.TenantId, context.Actor.ActorId, context.Submission.Request.CommandType,
            context.Submission.Request.CommandId, context.AdmissionProfile ?? ChatBotAdmissionProfile.Workflow, revision, "synthetic-guard",
            DecisionProof, source.UtcNow, source.UtcNow.AddMinutes(1),
            AuthorizedDecisionSlotId: Hexalith.ChatBot.Server.Association.AssociationDecisionInput.Supports(context.Submission.Request.CommandType)
                ? AuthorizedSlot ?? Hexalith.ChatBot.Contracts.Identities.AssociationDecisionSlot.ForRound(
                    Hexalith.ChatBot.Server.Association.AssociationDecisionInput.Parse(context.Submission.Request.CommandType,
                        context.Submission.Request.Command).AssociationId, revision) : null);
        return await new ChatBotAdmissionEvidenceValidator(source, source).ValidateOperationAsync(context, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<string?> ValidateClassificationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        => ValueTask.FromResult<string?>(null);

    /// <inheritdoc />
    public ValueTask<string?> ValidateProfileAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        => ValueTask.FromResult<string?>(RefuseFinalProfile && context.AdmissionEnvelope is not null
            ? ChatBotMessageCodes.CanonicalExecutionUnavailable : null);

    /// <inheritdoc />
    public ValueTask<string?> ValidateAtomicParticipationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        FinalAuditChecked = context.AdmissionEnvelope?.SourceEvidenceRefs.Any(reference =>
            reference.StartsWith("decision-envelope:", StringComparison.Ordinal)) == true;
        return ValueTask.FromResult<string?>(FinalAuditChecked && RefuseFinalAudit ? ChatBotMessageCodes.AuditUnavailable : null);
    }
}
