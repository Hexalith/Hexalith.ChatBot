using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Exercises the real operation validator with a controlled owner head and synthetic atomic participation.</summary>
/// <param name="readRevision">Current revision of the synthetic event stream.</param>
internal sealed class SyntheticAssociationAdmissionValidator(Func<long> readRevision) : IChatBotAdmissionEvidenceValidator
{
    /// <summary>Original admitted input for the simulated owner's terminal receipt.</summary>
    internal ChatBotGatewayContext? Admitted { get; private set; }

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
        source.ProfileEvidence = new(context.TenantBinding.TenantId, context.Actor.ActorId, context.Submission.Request.CommandType,
            context.Submission.Request.CommandId, ChatBotAdmissionProfile.Workflow, readRevision(), "synthetic-guard",
            new Dictionary<string, string>(), source.UtcNow, source.UtcNow.AddMinutes(1));
        return await new ChatBotAdmissionEvidenceValidator(source, source).ValidateOperationAsync(context, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<string?> ValidateClassificationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        => ValueTask.FromResult<string?>(null);

    /// <inheritdoc />
    public ValueTask<string?> ValidateProfileAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        => ValueTask.FromResult<string?>(null);

    /// <inheritdoc />
    public ValueTask<string?> ValidateAtomicParticipationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
        => ValueTask.FromResult<string?>(null);
}
