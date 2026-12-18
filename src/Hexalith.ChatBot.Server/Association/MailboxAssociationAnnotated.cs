using Hexalith.EventStore.Contracts.Events;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>Non-authoritative human rationale, never a replacement decision or source.</summary>
/// <param name="AssociationId">Association workflow.</param>
/// <param name="IntakeId">Original email.</param>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="EnvelopeId">Committed decision being annotated.</param>
/// <param name="NoteReference">Protected note reference.</param>
/// <param name="Rationale">Optional normalized text, never copied to a projection.</param>
/// <param name="ActorId">Authenticated author.</param>
/// <param name="AnnotatedAt">Server time.</param>
/// <param name="CorrelationId">Request correlation.</param>
/// <param name="RetentionClass">Source retention policy.</param>
/// <param name="RedactionState">Source redaction policy.</param>
/// <param name="SourceVersion">Resulting stream revision.</param>
/// <param name="DecisionAudit">Admission proof for the annotation.</param>
public sealed record MailboxAssociationAnnotated(
    string AssociationId, string IntakeId, string TenantId, string EnvelopeId, string NoteReference,
    string? Rationale, string ActorId, DateTimeOffset AnnotatedAt, string CorrelationId,
    string RetentionClass, string RedactionState, long SourceVersion, AssociationDecisionAudit DecisionAudit) : IEventPayload;
