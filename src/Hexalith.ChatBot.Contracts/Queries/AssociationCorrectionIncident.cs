namespace Hexalith.ChatBot.Contracts.Queries;

/// <summary>Durable delay evidence for a correction, including the escalation in effect at that time.</summary>
/// <param name="IncidentId">Opaque incident reference.</param>
/// <param name="Severity">Incident severity code.</param>
/// <param name="Revision">Revision that recorded the delay.</param>
/// <param name="DelayedAtUtc">Time the overdue correction was escalated.</param>
/// <param name="ResponsibleOwnerRole">Role handling the incident.</param>
/// <param name="SafeNextAction">Permitted follow-up code.</param>
public sealed record AssociationCorrectionIncident(
    string IncidentId,
    string Severity,
    long Revision,
    DateTimeOffset DelayedAtUtc,
    string ResponsibleOwnerRole,
    string SafeNextAction);
