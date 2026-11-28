using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;

namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>
/// Synthetic evidence validator that accepts every stage, including atomic participation for canonical requests, unless
/// a stage failure is scripted. It proves the gateway's own backstops rather than a validator refusal.
/// </summary>
/// <param name="profileFailure">The reason returned by the profile stage, when scripted.</param>
internal sealed class AcceptingTrackingAdmissionEvidenceValidator(string? profileFailure = null) : IChatBotAdmissionEvidenceValidator
{
    /// <summary>Gets the number of operation validations attempted.</summary>
    public int OperationCalls { get; private set; }

    /// <summary>Gets the number of classification validations attempted.</summary>
    public int ClassificationCalls { get; private set; }

    /// <summary>Gets the number of profile validations attempted.</summary>
    public int ProfileCalls { get; private set; }

    /// <summary>Gets the number of atomic participation validations attempted.</summary>
    public int AtomicCalls { get; private set; }

    /// <inheritdoc />
    public ValueTask<string?> ValidateOperationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        OperationCalls++;
        return ValueTask.FromResult<string?>(null);
    }

    /// <inheritdoc />
    public ValueTask<string?> ValidateClassificationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        ClassificationCalls++;
        return ValueTask.FromResult<string?>(null);
    }

    /// <inheritdoc />
    public ValueTask<string?> ValidateProfileAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        ProfileCalls++;
        return ValueTask.FromResult(profileFailure);
    }

    /// <inheritdoc />
    public ValueTask<string?> ValidateAtomicParticipationAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        AtomicCalls++;
        return ValueTask.FromResult<string?>(null);
    }
}
