using Hexalith.ChatBot.Client.Generated;

namespace Hexalith.ChatBot.Server.Gateway.Idempotency;

internal sealed record CoarseIdempotencyDecision(
    CoarseIdempotencyDecisionKind Kind,
    CoarseIdempotencyMetadata Metadata,
    CommandSubmissionResponse? PriorOutcome,
    string? OriginalCommandId = null,
    string? OriginalDigest = null)
{
    public static CoarseIdempotencyDecision Proceed(CoarseIdempotencyMetadata metadata)
        => new(CoarseIdempotencyDecisionKind.Proceed, metadata, null);

    public static CoarseIdempotencyDecision ReplayPriorOutcome(
        CoarseIdempotencyMetadata metadata,
        CommandSubmissionResponse priorOutcome)
        => new(CoarseIdempotencyDecisionKind.ReplayPriorOutcome, metadata, priorOutcome);

    public static CoarseIdempotencyDecision Conflict(CoarseIdempotencyMetadata metadata, string? originalId = null, string? digest = null)
        => new(CoarseIdempotencyDecisionKind.Conflict, metadata, null, originalId, digest);

    public static CoarseIdempotencyDecision RecoveryPending(CoarseIdempotencyMetadata metadata)
        => new(CoarseIdempotencyDecisionKind.RecoveryPending, metadata, null);
}
