using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Operations;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal sealed record CorrectionPropagationRequest(
    string TenantId,
    string ActorId,
    string AssociationId,
    string IntakeId,
    string CorrectionId,
    string WorkflowInstanceId,
    string PriorProjectId,
    string CorrectedProjectId,
    long SourceVersion,
    string CorrelationId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset EstimatedCompletionAtUtc,
    string CorrectedCaseId = "",
    string OperationId = "",
    DateTimeOffset? OperationAcceptedAtUtc = null,
    string? OperationClass = null)
{
    /// <summary>Gets the impact manifest frozen by the correction aggregate, absent on historical requests.</summary>
    public CorrectionImpactManifest? ImpactManifest { get; init; }

    /// <summary>Expected aggregate revision consumed when the correction was admitted.</summary>
    public long? ExpectedRevision { get; init; }

    /// <summary>Metadata-only authority digest/reference verifying the initiating correction actor.</summary>
    public string? AuthorityReference { get; init; }

    /// <summary>Policy snapshot version governing this correction propagation.</summary>
    public string? PolicySnapshotVersion { get; init; }

    /// <summary>Declared Retry Profile version (approved Retry Profile v1 or stricter <c>retry-profile.v1.*</c>).</summary>
    public string? RetryProfileVersion { get; init; }

    /// <summary>Optional stricter automatic-retry ceiling carried deterministically in workflow input for replay.</summary>
    public int? MaxAutomaticRetries { get; init; }

    /// <summary>Optional initial exponential backoff duration carried deterministically for replay.</summary>
    public TimeSpan? InitialBackoff { get; init; }

    /// <summary>Optional stricter maximum backoff cap carried deterministically for replay.</summary>
    public TimeSpan? MaxBackoff { get; init; }

    /// <summary>Optional bounded activity lease duration carried deterministically for replay.</summary>
    public TimeSpan? ActivityLeaseDuration { get; init; }

    /// <summary>Optional extra non-retryable reason codes carried deterministically for replay.</summary>
    public IReadOnlyList<string>? AdditionalTerminalReasons { get; init; }

    /// <summary>Resolves and validates the Retry Profile carried by this workflow request.</summary>
    internal CorrectionPropagationRetryProfile ResolveRetryProfile()
        => CorrectionPropagationRetryProfile.CreateValidated(
            RetryProfileVersion,
            MaxAutomaticRetries,
            InitialBackoff,
            MaxBackoff,
            ActivityLeaseDuration,
            AdditionalTerminalReasons);

    /// <summary>Rejects tampered, stale and cross-tenant activity inputs before any owner work.</summary>
    internal CorrectionImpactManifest RequireManifest()
        => ImpactManifest is { } manifest && manifest.Matches(this)
            ? manifest : throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);

    /// <summary>Requires a native stream witness for this exact generation and its frozen scope.</summary>
    internal async ValueTask<GovernedOperationState> ReadCurrentAsync(ICorrectionPropagationCommandWriter writer, bool requireStart = true)
    {
        _ = RequireManifest();
        GovernedOperationState? state = await writer.ReadAsync(this, CancellationToken.None).ConfigureAwait(false);
        if (state?.CorrectionImpactManifest is not { } frozen || !frozen.Matches(this) ||
            state.LastAppliedSourceVersion < SourceVersion || state.CorrectionPropagationCorrectionId != CorrectionId ||
            state.CorrectionPropagationSourceVersion != SourceVersion ||
            (state.CorrectionPropagationWorkflowInstanceId is not null && state.CorrectionPropagationWorkflowInstanceId != WorkflowInstanceId) ||
            (requireStart && (state.CorrectionPropagationStartedAtUtc != StartedAtUtc ||
                state.CorrectionPropagationWorkflowInstanceId != WorkflowInstanceId ||
                !state.CorrectionPropagationRequiredStores.SetEquals(frozen.StoreKeys))))
        {
            throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
        }
        return state;
    }

    /// <summary>Waits across bounded asynchronous EventStore commit-visibility polls for the submitted transition.</summary>
    internal async ValueTask<GovernedOperationState> WaitForCommitAsync(
        ICorrectionPropagationCommandWriter writer,
        Func<GovernedOperationState, bool> isCommitted,
        bool requireStart = true)
    {
        int attempts = Math.Max(1, writer.CommitPollAttempts);
        TimeSpan delay = writer.CommitPollDelay;
        GovernedOperationState? latest = null;
        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                latest = await ReadCurrentAsync(writer, requireStart).ConfigureAwait(false);
                if (isCommitted(latest))
                {
                    return latest;
                }
            }
            catch (InvalidOperationException) when (attempt < attempts)
            {
                latest = null;
            }

            if (attempt < attempts && delay > TimeSpan.Zero)
            {
                await Task.Delay(delay).ConfigureAwait(false);
            }
        }

        return latest ?? throw new InvalidOperationException(CorrectionPropagationWorkflowFailureCodes.Unconfirmed);
    }
}
