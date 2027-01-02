namespace Hexalith.ChatBot.Server.Governance.AiMediation;

/// <summary>
/// Read-time provider for authorized AI summary content and field-level visibility decisions.
/// Defaults to fail-closed metadata-only when live summary retrieval is not active.
/// </summary>
internal interface IAiSummaryContentSource
{
    /// <summary>Reads authorized summary text and field-level redaction decisions for an AI conversation item.</summary>
    /// <param name="request">Authorized summary content request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The summary content and field-visibility result.</returns>
    ValueTask<AiSummaryContentResult> ReadAsync(
        AiSummaryContentRequest request,
        CancellationToken cancellationToken = default);
}
