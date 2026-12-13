namespace Hexalith.ChatBot.Contracts.Commands;

/// <summary>Metadata-only facts supplied by the governed resolution stage, not by the command caller.</summary>
/// <param name="ActorId">Bound actor that requested the transition.</param>
/// <param name="ObservedAt">UTC observation time.</param>
/// <param name="PolicySnapshot">Current owner-proven tenant policy version, or unavailable for contained review.</param>
/// <param name="CaptureFingerprint">Opaque fingerprint of the exact committed source event.</param>
/// <param name="CorrelationId">Safe request correlation.</param>
public sealed record ParticipantResolutionObservation(
    string ActorId, DateTimeOffset ObservedAt, string PolicySnapshot, string CaptureFingerprint, string CorrelationId);
