using Hexalith.ChatBot.Client.Generated;

namespace Hexalith.ChatBot.Server.Gateway.Idempotency;

internal sealed record CoarseIdempotencyDecision(
    CoarseIdempotencyDecisionKind Kind,
    CoarseIdempotencyMetadata Metadata,
    CommandSubmissionResponse? PriorOutcome,
    string? OriginalCommandId = null,
    string? OriginalDigest = null,
    string? OriginalRequester = null,
    string? ResourceProjectId = null,
    bool? IsHumanUi = null,
    bool IdentityCollision = false,
    string? IntakeId = null)
{
    public static CoarseIdempotencyDecision Proceed(CoarseIdempotencyMetadata metadata)
        => new(CoarseIdempotencyDecisionKind.Proceed, metadata, null);

    public static CoarseIdempotencyDecision ReplayPriorOutcome(
        CoarseIdempotencyMetadata metadata,
        CommandSubmissionResponse priorOutcome)
        => new(CoarseIdempotencyDecisionKind.ReplayPriorOutcome, metadata, priorOutcome);

    public static CoarseIdempotencyDecision Conflict(CoarseIdempotencyMetadata metadata,
        CoarseIdempotencyRecord? original = null, bool identityCollision = false)
        => original is null || original.CoarseKeyHash != metadata.CoarseKeyHash || original.OperationClass != metadata.OperationClass
            ? new(CoarseIdempotencyDecisionKind.Conflict, metadata, null)
            : new(CoarseIdempotencyDecisionKind.Conflict, metadata, null, original.CommandId,
                original.CanonicalEquivalenceHash, original.RequesterId, original.ResourceProjectId, original.IsHumanUi, identityCollision, original.IntakeId);

    public static CoarseIdempotencyDecision RecoveryPending(CoarseIdempotencyMetadata metadata)
        => new(CoarseIdempotencyDecisionKind.RecoveryPending, metadata, null);
}
