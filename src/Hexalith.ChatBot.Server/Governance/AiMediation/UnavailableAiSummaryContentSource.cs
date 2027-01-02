namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Default fail-closed summary content source used while A5 live AI summary generation is blocked.
/// Returns no raw summary prose and honors viewer model-detail and generated-field authority flags.
/// </summary>
internal sealed class UnavailableAiSummaryContentSource : IAiSummaryContentSource
{
    /// <summary>Shared singleton instance.</summary>
    public static UnavailableAiSummaryContentSource Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<AiSummaryContentResult> ReadAsync(
        AiSummaryContentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        return ValueTask.FromResult(new AiSummaryContentResult(
            Available: false,
            SummaryText: null,
            SummaryLanguage: null,
            DependentSourceIds: null,
            SuppressedSourceIds: null,
            MissingSourceIds: null,
            AllowModelDetail: request.HasModelDetailAuthority,
            AllowGeneratedContent: request.HasGeneratedFieldAuthority,
            CompletionStateOverride: null,
            InvocationOriginOverride: null,
            RedactionState: request.HasGeneratedFieldAuthority ? "metadata_only" : "redacted"));
    }
}
