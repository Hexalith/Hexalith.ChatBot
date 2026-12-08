using System.Diagnostics;

using Hexalith.EventStore.DomainService;

namespace Hexalith.ChatBot.Server.Projections;

/// <summary>Records only bounded status, reason, version and safe correlation. Exceptions never cross this boundary.</summary>
internal sealed partial class MailboxAssociationProjectionDiagnostics(
    ILogger<MailboxAssociationProjectionDiagnostics> logger, EventStoreDomainDiagnostics? diagnostics = null)
{
    private const string FailureMessage =
        "Mailbox association context state {State}, reason {Reason}, source version {SourceVersion}, schema {SchemaVersion}, derivation {DerivationVersion}, correlation {CorrelationId}.";

    /// <summary>Starts a span on the EventStore domain source.</summary>
    public Activity? Start(string operation, string? correlationId)
    {
        Activity? activity = diagnostics?.ActivitySource.StartActivity(operation);
        _ = activity?.SetTag("chatbot.correlation_id", MailboxAssociationContextFold.SafeCorrelation(correlationId))
            .SetTag("chatbot.mailbox_association.schema_version", MailboxAssociationContextView.CurrentSchema)
            .SetTag("chatbot.mailbox_association.derivation_version", MailboxAssociationContextView.CurrentDerivation);
        return activity;
    }

    /// <summary>Records a fixed-class failure without event payload, arbitrary identifiers or exception data.</summary>
    public void Failure(Activity? activity, string state, string reason, long? sourceVersion, string? correlationId)
    {
        _ = activity?.SetTag("chatbot.mailbox_association.state", state)
            .SetTag("chatbot.mailbox_association.reason", reason)
            .SetTag("chatbot.mailbox_association.source_version", sourceVersion);
        LogFailure(logger, state, reason, sourceVersion, MailboxAssociationContextView.CurrentSchema,
            MailboxAssociationContextView.CurrentDerivation, MailboxAssociationContextFold.SafeCorrelation(correlationId));
    }

    [LoggerMessage(EventId = 110323, Level = LogLevel.Warning, Message = FailureMessage)]
    private static partial void LogFailure(ILogger logger, string state, string reason, long? sourceVersion,
        string schemaVersion, string derivationVersion, string correlationId);
}
