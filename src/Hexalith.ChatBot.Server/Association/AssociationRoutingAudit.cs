using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.EventStore.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>Immutable routing facts carried inside the admitted payload and its single disposition event.</summary>
/// <param name="OperationId">Lifetime scoring identity.</param>
/// <param name="DeliveryId">This submission's identity.</param>
/// <param name="TenantId">Trusted tenant.</param>
/// <param name="ActorId">Authorized subject.</param>
/// <param name="ActorType">Bound actor class.</param>
/// <param name="Origin">Bound adapter.</param>
/// <param name="CorrelationId">Original correlation.</param>
/// <param name="ExpectedRevision">Required association stream head.</param>
/// <param name="CaptureVersion">Verified source revision, zero when generation timed out before capture.</param>
/// <param name="CaptureDigest">Immutable capture binding.</param>
/// <param name="PolicyDigest">Effective thresholds, approved rules, bindings and required evidence.</param>
/// <param name="RequiredEvidence">Required signal classes at decision time.</param>
/// <param name="ScoreDigest">Binding to the server's normalized scoring result.</param>
/// <param name="Reason">Bounded routing reason.</param>
/// <param name="Pending">Whether candidate generation still requires completion.</param>
/// <param name="OwnerConversationAmbiguous">Ambiguity reported by the conversation owner before candidate comparison.</param>
public sealed record AssociationRoutingAudit(
    string OperationId, string DeliveryId, string TenantId, string ActorId, string ActorType, string Origin,
    string CorrelationId, long ExpectedRevision, long CaptureVersion, string? CaptureDigest, string? PolicyDigest,
    IReadOnlyList<AssociationSignalClass> RequiredEvidence, string ScoreDigest, string Reason, bool Pending,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? OwnerConversationAmbiguous = null)
{
    /// <summary>Lifecycle transition recorded by the owner when this disposition is committed.</summary>
    public string? StateTransition { get; init; }

    /// <summary>Digest of the complete refreshed scope, for checking verified terminal receipts.</summary>
    public string? ScoringScopeDigest { get; init; }

    private static bool CurrentProof(ChatBotGatewayContext context, ChatBotProfileAdmissionEvidence? proof, DateTimeOffset now)
        => proof is { CurrentRevision: >= 0 } && proof.Profile == context.AdmissionProfile &&
            proof.TenantId == context.TenantBinding.TenantId && proof.ActorId == context.Actor.ActorId &&
            proof.CommandType == context.Submission.Request.CommandType && proof.OperationId == context.Submission.Request.CommandId &&
            proof.ObservedAt <= now && now < proof.ExpiresAt;

    /// <summary>Only the current owner's exact, independently bound round may enter an attempt record.</summary>
    internal static string? VerifiedDecisionSlot(ChatBotGatewayContext context, AssociationDecisionInput input,
        ChatBotProfileAdmissionEvidence? proof, DateTimeOffset now)
        => CurrentProof(context, proof, now) && proof!.AuthorizedDecisionSlotId == input.Slot &&
            input.Revision is >= 0 && input.Slot == AssociationDecisionSlot.ForRound(input.AssociationId, input.Revision.Value)
            ? input.Slot : null;

    /// <summary>Separates the submitted revision from current, operation-bound owner evidence.</summary>
    internal static string[] AttemptEvidence(ChatBotGatewayContext context, long expected, ChatBotProfileAdmissionEvidence? proof,
        DateTimeOffset now, bool pendingVerified = false)
    {
        bool verified = CurrentProof(context, proof, now);
        string state = !verified ? "unavailable" : proof!.CurrentRevision == 0 ? "Received" :
            pendingVerified ? "NeedsReview" : proof.StageReferences.GetValueOrDefault("association-state") switch
            {
                "NeedsReview" or "Associated" or "Rejected" or "Deferred" or "Failed" or "Skipped" or
                "Corrected" or "Correcting" or "CorrectionDelayed" or "Correction-delayed" =>
                    proof.StageReferences["association-state"],
                _ => "unavailable",
            };
        return [$"expected-revision:{expected}", verified ? $"revision:{proof!.CurrentRevision}" : "revision:unavailable", $"state:{state}"];
    }

    /// <summary>Deadline expiry is operation metadata on NeedsReview.</summary>
    internal const string PendingReason = "association-scoring-pending";

    /// <summary>Hashes normalized server facts for consistency, never as an authorization credential.</summary>
    internal static string Digest<T>(T facts)
        => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(facts)));

    /// <summary>Includes approved rule bindings, which are internal policy metadata.</summary>
    internal static string PolicyFingerprint(EffectiveAssociationPolicy policy)
        => Digest(PolicyFacts(policy));

    /// <summary>Exact policy facts checked when restoring thresholds from an earlier scoring event.</summary>
    internal static object PolicyFacts(EffectiveAssociationPolicy policy)
        => policy.CorrectionEvidenceEnabled
            ? new { policy.Thresholds, policy.Rules, policy.RuleBindings, policy.RequiredEvidence, policy.CorrectionEvidenceEnabled }
            : new { policy.Thresholds, policy.Rules, policy.RuleBindings, policy.RequiredEvidence };

    /// <summary>Derives a bounded reason when a specialized scorer route is absent.</summary>
    internal static string ReasonFor(AssociationScoringResult result)
        => result.RoutingReason ?? (result.Outcome == AssociationScoringOutcome.AutoAssociated
            ? "automatic-association" : result.Outcome == AssociationScoringOutcome.CandidatesGenerated
                ? "association-review-required" : "association-failed-closed");

    /// <summary>Adds server-only facts before the gateway protects the complete payload.</summary>
    internal JsonElement Bind(ScoreMailboxMessageAssociation command)
    {
        JsonObject payload = JsonSerializer.SerializeToNode(command)!.AsObject();
        payload["RoutingAudit"] = JsonSerializer.SerializeToNode(this with { StateTransition = Transition(command) });
        return JsonSerializer.SerializeToElement(payload);
    }

    private static string Transition(ScoreMailboxMessageAssociation command)
        => (command.PendingOperationId is null ? "Received" : "NeedsReview") + "->" +
            (command.Result!.Outcome == AssociationScoringOutcome.AutoAssociated ? "Associated" : "NeedsReview");

    /// <summary>Checks the admitted result at the pure reduction boundary. Admission remains responsible for trust.</summary>
    internal static AssociationRoutingAudit? Read(ScoreMailboxMessageAssociation command, CommandEnvelope envelope)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(envelope.Payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("RoutingAudit", out JsonElement binding) ||
                binding.Deserialize<AssociationRoutingAudit>() is not { } audit ||
                envelope.AggregateId != command.AssociationId || envelope.Domain != ChatBotEventStore.DomainName ||
                envelope.CommandType != nameof(ScoreMailboxMessageAssociation) ||
                audit.DeliveryId != envelope.MessageId || audit.ActorId != envelope.UserId ||
                audit.ActorType != envelope.Extensions?.GetValueOrDefault("actorType") ||
                audit.Origin != envelope.Extensions?.GetValueOrDefault("surfaceOrigin") ||
                audit.Origin is not ("worker" or "mailbox" or "api" or "ui") ||
                audit.ActorType is not ("service" or "human" or "system") ||
                audit.TenantId != envelope.TenantId || audit.CorrelationId != envelope.CorrelationId ||
                !AuditMetadata.IsSafeStableIdentifier(audit.ActorId) ||
                !ChatBotOperationId.TryParse(audit.OperationId, out _) || !ChatBotOperationId.TryParse(audit.DeliveryId, out _) ||
                audit.OperationId != (command.PendingOperationId ?? envelope.MessageId) ||
                audit.ExpectedRevision != (command.ExpectedRevision ?? 0) || audit.StateTransition != Transition(command) ||
                audit.Pending != (command.Result!.RoutingReason == PendingReason) || audit.Reason != ReasonFor(command.Result) ||
                audit.RequiredEvidence is null || audit.RequiredEvidence.Any(signal => !Enum.IsDefined(signal)) ||
                audit.ScoreDigest != Digest(command) || audit.ScoreDigest != Digest(document.RootElement.Deserialize<ScoreMailboxMessageAssociation>()) ||
                (command.ScoringKernelVersion != DeterministicAssociationScorer.CurrentKernelVersion &&
                    (command.ScoringKernelVersion != CorrectionLearnedSignalScorer.CurrentM1KernelVersion ||
                        command.Result.Outcome == AssociationScoringOutcome.AutoAssociated)) ||
                command.Result.RedactionState != DeterministicAssociationScorer.MetadataOnlyRedactionState ||
                command.Result.RetentionClass != DeterministicAssociationScorer.CollaborationRetentionClass ||
                command.Result.SchemaVersion != DeterministicAssociationScorer.ResultSchemaVersion ||
                !Enum.IsDefined(command.Result.Outcome) || !Enum.IsDefined(command.Result.ThresholdBand) ||
                command.Result.ReasonCodes.Any(reason => !Enum.IsDefined(reason)) ||
                (audit.Pending && command.Result.Outcome != AssociationScoringOutcome.FailedClosed) ||
                (!audit.Pending && (audit.CaptureVersion <= 0 || !IsDigest(audit.CaptureDigest))) ||
                (command.Result.Outcome != AssociationScoringOutcome.FailedClosed && !IsDigest(audit.PolicyDigest)))
            {
                return null;
            }

            return audit;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Matches a delayed delivery to the original immutable review without consulting a projection.</summary>
    internal bool Completes(AssociationRoutingAudit previous)
        => !Pending && previous.Pending && DeliveryId != previous.DeliveryId &&
            OperationId == previous.OperationId && CorrelationId == previous.CorrelationId && TenantId == previous.TenantId &&
            ExpectedRevision == previous.ExpectedRevision + 1 &&
            (previous.CaptureVersion == 0 || (previous.CaptureVersion == CaptureVersion && previous.CaptureDigest == CaptureDigest)) &&
            (previous.PolicyDigest is null || previous.PolicyDigest == PolicyDigest);

    private static bool IsDigest(string? digest) => digest is { Length: 64 } && digest.All(char.IsAsciiHexDigit);
}
