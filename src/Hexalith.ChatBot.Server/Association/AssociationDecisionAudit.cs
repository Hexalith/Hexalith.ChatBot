using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Operations;
using Hexalith.EventStore.Contracts.Commands;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>Decision facts protected by admission, copied into the same event as its consequence.</summary>
/// <param name="EnvelopeId">Owner delivery ID identifying the canonical decision envelope.</param>
/// <param name="ActorId">Bound actor.</param>
/// <param name="ActorType">Bound actor class.</param>
/// <param name="Origin">Bound confidential or worker adapter.</param>
/// <param name="CorrelationId">Original correlation.</param>
/// <param name="EnvelopeDigest">Digest of the exact participating audit envelope.</param>
/// <param name="DecisionSlotId">Stable identity of this decision.</param>
/// <param name="ExpectedRevision">Association head this decision consumes.</param>
/// <param name="InputDigest">Digest of the normalized request.</param>
/// <param name="SourceDigest">Original scoring snapshot and immutable capture binding.</param>
/// <param name="AuthorityDigest">Digest of the exact refreshed owner requests.</param>
/// <param name="CaptureDigest">Original intake digest.</param>
/// <param name="CaptureVersion">Original intake sequence.</param>
/// <param name="PolicyDigest">Effective policy binding.</param>
/// <param name="CheckedAt">Server time of the final authorization check.</param>
/// <param name="ExpiresAt">Expiry of the owner proof.</param>
/// <param name="Reason">Bounded disposition.</param>
/// <param name="NextAction">Permitted follow-up.</param>
/// <param name="OwnerId">Assigned reviewer for a deferral.</param>
/// <param name="RevisitAt">Earliest permitted resume time.</param>
/// <param name="NoteReference">Optional protected rationale link.</param>
/// <param name="SkipProof">Owner proof reference for an exclusion or duplicate.</param>
/// <param name="SuccessorAssociationId">Reserved successor workflow for a terminal skip.</param>
public sealed record AssociationDecisionAudit(
    string EnvelopeId, string ActorId, string ActorType, string Origin, string CorrelationId,
    string EnvelopeDigest, string DecisionSlotId, long ExpectedRevision,
    string InputDigest, string SourceDigest, string AuthorityDigest, string CaptureDigest, long CaptureVersion,
    string PolicyDigest, DateTimeOffset CheckedAt, DateTimeOffset ExpiresAt, string Reason, string NextAction,
    string? OwnerId, DateTimeOffset? RevisitAt, string? NoteReference, string? SkipProof, string? SuccessorAssociationId = null)
{
    /// <summary>Whether the effective tenant policy allowed correction evidence at commit.</summary>
    public bool CorrectionEvidenceEnabled { get; init; }

    /// <summary>Digest of the protected, independently inventoried impact of this correction.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ImpactManifestDigest { get; init; }

    /// <summary>Current correction policy, independent of the immutable source's scoring policy.</summary>
    public string? CorrectionPolicyVersion { get; init; }

    /// <summary>Digest of a server-verified rescored snapshot attached during Story 2.8 F5 resume after candidate drift.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RescoredSnapshotDigest { get; init; }

    /// <summary>Creates a binding over the normalized request, current source and participating audit envelope.</summary>
    internal static AssociationDecisionAudit Create(AssociationDecisionInput input, AssociationDecisionSourceSnapshot source,
        string delivery, string actor, string actorType, string origin, string correlation,
        string envelopeDigest, string authorityDigest, DateTimeOffset now, DateTimeOffset expires,
        EffectiveAssociationPolicy? correctionPolicy = null)
        => new(delivery, actor, actorType, origin, correlation, envelopeDigest, input.Slot!, input.Revision!.Value, AssociationRoutingAudit.Digest((object)input.Command),
            AssociationRoutingAudit.Digest(source), authorityDigest, source.CaptureDigest!, source.CaptureVersion,
            correctionPolicy is null ? source.PolicyDigest! : AssociationRoutingAudit.PolicyFingerprint(correctionPolicy), now, expires, input.Reason, input.Command switch
            {
                DeferEmailProjectAssociation => "resume-review",
                ResumeEmailAssociationReview or MarkEmailAssociationNeedsReview => "review",
                MarkEmailAssociationFailed => "linked-successor",
                SkipEmailAssociation => "linked-successor",
                RejectEmailProjectAssociation => "retain-source",
                AssociateEmailToProject => "view-project",
                CorrectEmailProjectAssociation => "wait-for-propagation",
                _ => "view-history",
            }, (input.Command as DeferEmailProjectAssociation)?.OwnerId,
            (input.Command as DeferEmailProjectAssociation)?.RevisitAt,
            input.Command is AddWorkflowResolutionAnnotation annotation ? annotation.NoteReference :
                string.IsNullOrWhiteSpace(input.Note) ? null :
                input.Command is CorrectEmailProjectAssociation ? $"correction-rationale:{delivery}" : $"annotation:{delivery}",
            (input.Command as SkipEmailAssociation)?.EvidenceReference,
            input.Command is SkipEmailAssociation ? Successor(source, delivery) : null)
        {
            CorrectionEvidenceEnabled = correctionPolicy?.CorrectionEvidenceEnabled == true,
            CorrectionPolicyVersion = correctionPolicy?.Thresholds.PolicyVersion,
        };

    private static string Successor(AssociationDecisionSourceSnapshot source, string delivery)
    {
        byte[] bytes = Convert.FromHexString(AssociationRoutingAudit.Digest(new
        {
            Kind = "skip-successor", source.TenantId, source.AssociationId, source.IntakeId, delivery,
        }));
        return ByteAether.Ulid.Ulid.New(bytes.AsSpan(0, 16)).ToString();
    }

    /// <summary>Adds server-only fields to the protected payload. Initial dispositions establish the source.</summary>
    internal JsonElement Bind(AssociationDecisionInput input, AssociationDecisionSourceSnapshot source, EffectiveAssociationPolicy? restoredPolicy = null,
        EffectiveAssociationPolicy? correctionPolicy = null, CorrectionImpactManifest? impactManifest = null,
        AssociationRescoredSnapshot? rescoredSnapshot = null)
    {
        JsonObject payload = JsonSerializer.SerializeToNode((object)input.Command)!.AsObject();
        payload["DecisionAudit"] = JsonSerializer.SerializeToNode(this with
        {
            ImpactManifestDigest = impactManifest?.InventoryDigest,
            RescoredSnapshotDigest = rescoredSnapshot is null ? null : AssociationRoutingAudit.Digest(rescoredSnapshot),
        });
        if (impactManifest is not null)
        {
            payload["ImpactManifest"] = JsonSerializer.SerializeToNode(impactManifest);
        }
        if (rescoredSnapshot is not null)
        {
            payload["RescoredSnapshot"] = JsonSerializer.SerializeToNode(rescoredSnapshot);
        }
        if (restoredPolicy is not null)
        {
            payload["RestoredPolicy"] = JsonSerializer.SerializeToNode(AssociationRoutingAudit.PolicyFacts(restoredPolicy));
        }
        if (correctionPolicy is not null)
        {
            payload["CorrectionPolicy"] = JsonSerializer.SerializeToNode(AssociationRoutingAudit.PolicyFacts(correctionPolicy));
        }
        if (input.Initial) { payload["ReceivedSource"] = JsonSerializer.SerializeToNode(source); }
        return JsonSerializer.SerializeToElement(payload);
    }

    /// <summary>Verifies envelope identity, expiry and immutable source at the owner boundary.</summary>
    internal static AssociationDecisionAudit? Read(AssociationDecisionInput input, GovernedOperationState? state,
        CommandEnvelope envelope, out AssociationDecisionSourceSnapshot? source, out CorrectionImpactManifest? impactManifest)
        => Read(input, state, envelope, out source, out impactManifest, out _);

    /// <summary>Verifies envelope identity, expiry, immutable source, and optional F5 rescored snapshot at the owner boundary.</summary>
    internal static AssociationDecisionAudit? Read(AssociationDecisionInput input, GovernedOperationState? state,
        CommandEnvelope envelope, out AssociationDecisionSourceSnapshot? source, out CorrectionImpactManifest? impactManifest,
        out AssociationRescoredSnapshot? rescoredSnapshot)
    {
        impactManifest = null;
        rescoredSnapshot = null;
        source = state?.AssociationDecisionSource;
        try
        {
            using JsonDocument document = JsonDocument.Parse(envelope.Payload);
            var root = document.RootElement;
            if (input.Initial && root.TryGetProperty("ReceivedSource", out var initial))
            {
                source = initial.Deserialize<AssociationDecisionSourceSnapshot>();
            }

            if (source is { Thresholds: null, PolicyDigest: not null } && root.TryGetProperty("RestoredPolicy", out var policy) &&
                AssociationRoutingAudit.Digest(policy) == source.PolicyDigest && policy.TryGetProperty("Thresholds", out var thresholds))
            {
                source = source with { Thresholds = thresholds.Deserialize<AssociationThresholdPolicySnapshot>() };
            }

            string? rescoredDigest = null;
            if (input.Command is ResumeEmailAssociationReview && root.TryGetProperty("RescoredSnapshot", out var rescoredElement))
            {
                if (rescoredElement.Deserialize<AssociationRescoredSnapshot>() is not { } parsedRescore ||
                    parsedRescore.Candidates is null || parsedRescore.Exclusions is null ||
                    parsedRescore.ReasonCodes is not { Count: > 0 } ||
                    string.IsNullOrWhiteSpace(parsedRescore.ThresholdPolicyVersion) ||
                    !Digest(parsedRescore.PolicyDigest) ||
                    parsedRescore.Thresholds is null)
                {
                    return null;
                }

                rescoredSnapshot = parsedRescore;
                rescoredDigest = AssociationRoutingAudit.Digest(parsedRescore);
            }

            string? correctionPolicyVersion = null;
            bool correctionEvidenceEnabled = false;
            string? correctionPolicyDigest = null;
            if (input.Command is CorrectEmailProjectAssociation correction)
            {
                if (!root.TryGetProperty("CorrectionKind", out _) ||
                    !root.TryGetProperty("ImpactManifest", out var inventory) ||
                    inventory.Deserialize<CorrectionImpactManifest>() is not { } frozen ||
                    frozen.TenantId != envelope.TenantId || frozen.AssociationId != correction.AssociationId ||
                    frozen.IntakeId != correction.IntakeId || frozen.SourceVersion != correction.SourceVersion + 1 ||
                    frozen.OperationId != envelope.MessageId || frozen.CorrelationId != envelope.CorrelationId ||
                    frozen.PriorProjectId != correction.PriorProjectId || frozen.CorrectedProjectId != correction.TargetProjectId ||
                    !frozen.IsValid())
                {
                    return null;
                }
                impactManifest = frozen.Snapshot();
                if (root.TryGetProperty("CorrectionPolicy", out var current))
                {
                    if (!current.TryGetProperty("Thresholds", out var facts) ||
                        facts.Deserialize<AssociationThresholdPolicySnapshot>() is not { } currentThresholds ||
                        string.IsNullOrWhiteSpace(currentThresholds.PolicyVersion))
                    {
                        return null;
                    }

                    correctionPolicyVersion = currentThresholds.PolicyVersion;
                    correctionPolicyDigest = AssociationRoutingAudit.Digest(current);
                    correctionEvidenceEnabled = current.TryGetProperty("CorrectionEvidenceEnabled", out var enabled) && enabled.GetBoolean();
                }
            }

            if (source is null || input.RequiresKind && !root.TryGetProperty("DecisionKind", out _) ||
                !root.TryGetProperty("DecisionAudit", out var proof) ||
                proof.Deserialize<AssociationDecisionAudit>() is not { } audit ||
                !ChatBotOperationId.TryParse(envelope.MessageId, out var message) || message.Value != envelope.MessageId ||
                !ChatBotCorrelationId.TryParse(envelope.CorrelationId, out var correlation) || correlation.Value != envelope.CorrelationId ||
                !AuditMetadata.IsSafeStableIdentifier(envelope.TenantId) ||
                !AuditMetadata.IsSafeStableIdentifier(envelope.UserId) || envelope.CommandType != input.Command.GetType().Name ||
                envelope.Domain != ChatBotEventStore.DomainName || envelope.AggregateId != input.AssociationId ||
                !AssociationDecisionInput.Permitted(envelope.CommandType, envelope.Extensions?.GetValueOrDefault("actorType") ?? "",
                    envelope.Extensions?.GetValueOrDefault("surfaceOrigin") ?? "") ||
                !DateTimeOffset.TryParseExact(envelope.Extensions?.GetValueOrDefault("decidedAt"), "O",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var decided) ||
                decided < audit.CheckedAt || decided >= audit.ExpiresAt || source.DetectedAt > audit.CheckedAt ||
                audit.SuccessorAssociationId == input.AssociationId || audit.SuccessorAssociationId == input.IntakeId ||
                !input.Valid(audit.CheckedAt) || !Digest(audit.EnvelopeDigest) || !Digest(audit.AuthorityDigest) ||
                !Digest(audit.PolicyDigest) || !Digest(audit.CaptureDigest) || audit.CaptureVersion <= 0 ||
                audit.InputDigest != AssociationRoutingAudit.Digest(root.Deserialize(input.Command.GetType())) ||
                audit != Create(input, source, envelope.MessageId, envelope.UserId, envelope.Extensions!["actorType"],
                    envelope.Extensions["surfaceOrigin"], envelope.CorrelationId, audit.EnvelopeDigest, audit.AuthorityDigest,
                    audit.CheckedAt, audit.ExpiresAt) with
                    {
                        ImpactManifestDigest = impactManifest?.InventoryDigest,
                        RescoredSnapshotDigest = rescoredDigest,
                        PolicyDigest = correctionPolicyDigest ?? source.PolicyDigest!,
                        CorrectionPolicyVersion = correctionPolicyVersion,
                        CorrectionEvidenceEnabled = correctionEvidenceEnabled,
                    })
            {
                return null;
            }

            return audit;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Checks the shape of an immutable evidence digest.</summary>
    internal static bool Digest(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);
}
