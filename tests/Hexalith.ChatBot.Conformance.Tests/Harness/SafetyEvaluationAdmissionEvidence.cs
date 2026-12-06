using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;

namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Fixture-only operation proof to reach classification without ever supplying A9a qualification.</summary>
internal sealed class SafetyEvaluationAdmissionEvidence(bool allowsProfile = true) : IChatBotAdmissionEvidenceSource
{
    /// <summary>Counts profile evidence requests that reach this source.</summary>
    internal int OperationChecks { get; private set; }

    /// <inheritdoc />
    public ChatBotClassifierRuntimeIdentity? RuntimeIdentity => null;

    /// <inheritdoc />
    public ValueTask<ChatBotClassifierQualification?> ReadQualificationAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult<ChatBotClassifierQualification?>(null);

    /// <inheritdoc />
    public ValueTask<ChatBotProfileAdmissionEvidence?> ReadProfileEvidenceAsync(ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OperationChecks++;
        if (!allowsProfile)
        {
            return ValueTask.FromResult<ChatBotProfileAdmissionEvidence?>(null);
        }

        DateTimeOffset now = FixedConformanceClock.FixedUtcNow;
        return ValueTask.FromResult<ChatBotProfileAdmissionEvidence?>(new(context.TenantBinding.TenantId,
            context.Actor.ActorId, context.Submission.Request.CommandType, context.Submission.Request.CommandId,
            context.AdmissionProfile!.Value, 8, "fixture-only-concurrency", new Dictionary<string, string>(),
            now.AddSeconds(-1), now.AddMinutes(1)));
    }
}
