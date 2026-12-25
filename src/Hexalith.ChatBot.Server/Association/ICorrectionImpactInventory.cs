using Hexalith.ChatBot.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>
/// Owner-approved enumeration of effects and their sole authenticated responders.
/// No default adapter exists. A partial read, missing authority or unverified absence must return null.
/// </summary>
internal interface ICorrectionImpactInventory
{
    /// <summary>Reads the complete, versioned inventory for this tenant and predecessor revision.</summary>
    ValueTask<CorrectionImpactManifest?> ReadAsync(string tenantId, CorrectEmailProjectAssociation correction,
        string operationId, string correlationId, DateTimeOffset startedAtUtc, CancellationToken cancellationToken);
}
