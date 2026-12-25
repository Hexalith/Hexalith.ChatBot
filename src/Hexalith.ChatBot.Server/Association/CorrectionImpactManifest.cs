using System.Text.Json.Serialization;

using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>Frozen evidence for the entire correction, carried by its first committed event.</summary>
/// <param name="TenantId">Trusted tenant partition.</param>
/// <param name="AssociationId">Association workflow.</param>
/// <param name="IntakeId">Capture referenced by the predecessor.</param>
/// <param name="CorrectionId">Immutable correction generation.</param>
/// <param name="PriorProjectId">Source project.</param>
/// <param name="CorrectedProjectId">Destination project.</param>
/// <param name="OperationId">Original correction envelope.</param>
/// <param name="CorrelationId">Original correlation.</param>
/// <param name="SourceVersion">Correction generation, one past the consumed revision.</param>
/// <param name="StartedAtUtc">Start of the propagation deadline.</param>
/// <param name="EstimatedCompletionAtUtc">Deadline for the frozen scope.</param>
/// <param name="IncludesVector">Whether the inventory includes M2 derivatives.</param>
/// <param name="Items">All obligations, initially outstanding.</param>
/// <param name="Coverage">Owner evidence for every family, including zero counts.</param>
/// <param name="InventoryDigest">Digest of the entire scoped inventory.</param>
/// <param name="SchemaVersion">Version of these membership and outcome rules.</param>
public sealed record CorrectionImpactManifest(
    string TenantId, string AssociationId, string IntakeId, string CorrectionId, string PriorProjectId,
    string CorrectedProjectId, string OperationId, string CorrelationId, long SourceVersion,
    DateTimeOffset StartedAtUtc, DateTimeOffset EstimatedCompletionAtUtc, bool IncludesVector,
    IReadOnlyList<CorrectionImpactItem> Items, IReadOnlyList<CorrectionImpactCoverage> Coverage,
    string InventoryDigest, string SchemaVersion)
{
    /// <summary>Version of the frozen membership contract.</summary>
    internal const string Schema = "chatbot.correction-impact.v1";

    /// <summary>Identity of the coordinator, never a successful owner responder.</summary>
    internal const string Coordinator = "correction-propagation-workflow";

    private static readonly string[] BaseStores =
    [
        .. CorrectionPropagationStoreKeys.RequiredM0, "candidate-ranking", "ai-proposals", "operational-queue",
    ];

    private static readonly string[] VectorStores =
    [
        CorrectionPropagationStoreKeys.VectorReindex, "embedding-store", "prompt-context-cache",
    ];

    private static readonly string[] OwnerFamilies =
    [
        "conversation-record", "conversation-index", "folder-record", "folder-index", "approved-action",
        "executed-action", "appended-message", "converted-intent", "sent-mail", "external-effect",
        "tool-effect", "file-disclosure",
    ];

    /// <summary>Every workflow obligation, including individual records and irreversible effects.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> StoreKeys => Items.Select(static item => item.StoreKey).ToArray();

    /// <summary>One incident per tenant and correction, independent of delivery retries.</summary>
    [JsonIgnore]
    public string IncidentId => IncidentIdFor(TenantId, CorrectionId, OperationId);

    /// <summary>Derives the same scoped incident locator for a worker recovering after a breach.</summary>
    internal static string IncidentIdFor(string tenant, string correction, string operation)
        => AssociationRoutingAudit.Digest(new { TenantId = tenant, CorrectionId = correction, OperationId = operation, Severity = "P2" });

    /// <summary>Deterministic workflow for the immutable generation.</summary>
    [JsonIgnore]
    internal string WorkflowInstanceId => DaprCorrectionPropagationCoordinator.WorkflowInstanceIdFor(
        TenantId, AssociationId, CorrectionId, SourceVersion);

    /// <summary>Computes a stable inventory fingerprint including the authority evidence.</summary>
    internal string Digest() => AssociationRoutingAudit.Digest(this with { InventoryDigest = string.Empty });

    /// <summary>Detaches the frozen membership from the inventory reader's collections.</summary>
    internal CorrectionImpactManifest Snapshot()
        => this with { Items = Array.AsReadOnly(Items.ToArray()), Coverage = Array.AsReadOnly(Coverage.ToArray()) };

    /// <summary>Verifies intrinsic identity, exact family coverage, per-owner authority and scope.</summary>
    internal bool IsValid()
    {
        if (SchemaVersion != Schema || SourceVersion <= 1 ||
            !Safe(TenantId) || !Safe(PriorProjectId) || !Safe(CorrectedProjectId) || PriorProjectId == CorrectedProjectId ||
            !AssociationWorkflowId.TryParse(AssociationId, out var association) || association.Value != AssociationId ||
            !MailboxMessageIntakeId.TryParse(IntakeId, out var intake) || intake.Value != IntakeId || IntakeId == AssociationId ||
            !ChatBotOperationId.TryParse(OperationId, out var operation) || operation.Value != OperationId ||
            !ChatBotCorrelationId.TryParse(CorrelationId, out var correlation) || correlation.Value != CorrelationId ||
            CorrectionId != DaprCorrectionPropagationCoordinator.CorrectionIdFor(AssociationId, SourceVersion) ||
            StartedAtUtc == default || StartedAtUtc.Offset != TimeSpan.Zero || EstimatedCompletionAtUtc.Offset != TimeSpan.Zero ||
            EstimatedCompletionAtUtc - StartedAtUtc != CorrectionPropagationSlo.TargetFor(
                IncludesVector ? CorrectionPropagationScope.M2 : CorrectionPropagationScope.M0M1) ||
            Items is not { Count: > 0 } || Coverage is null || InventoryDigest != Digest())
        {
            return false;
        }

        HashSet<string> required = [.. BaseStores, .. OwnerFamilies];
        if (IncludesVector) { required.UnionWith(VectorStores); }
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        HashSet<(string Kind, string Owner, string ResourceId)> resources = [];
        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (CorrectionImpactItem item in Items)
        {
            if (item is null || !required.Contains(item.Kind) || !Safe(item.ResourceId) || !Safe(item.ActorId) ||
                item.ActorId == Coordinator || item.SourceVersion <= 0 ||
                item.ItemId != item.Identity(TenantId, CorrectionId) || !keys.Add(item.StoreKey) ||
                !resources.Add((item.Kind, item.Owner, item.ResourceId)) || !ValidMapping(item))
            {
                return false;
            }
            counts[item.Kind] = counts.GetValueOrDefault(item.Kind) + 1;
        }

        foreach (CorrectionImpactCoverage family in Coverage)
        {
            if (family is null || !required.Remove(family.Kind) || !AssociationDecisionAudit.Digest(family.AuthorityDigest) ||
                family.Count != counts.GetValueOrDefault(family.Kind) ||
                (!OwnerFamilies.Contains(family.Kind, StringComparer.Ordinal) && family.Count != 1))
            {
                return false;
            }
        }
        return required.Count == 0;
    }

    /// <summary>Validates an inventory against its protected correction event.</summary>
    internal bool Matches(MailboxEmailAssociationCorrected correction)
        => correction.CorrectionId is not null && correction.DecisionAudit is { } audit &&
            audit.ActorId == correction.ActorId && audit.ActorType == correction.ActorType && audit.Origin == correction.SurfaceOrigin &&
            audit.CheckedAt == correction.CorrectedAt && correction.PredecessorAssociationId == AssociationId &&
            correction.SupersedesAssociationId == AssociationId && Matches(correction.TenantId, correction.AssociationId, correction.IntakeId,
            correction.CorrectionId, correction.PriorProjectId, correction.CorrectedProjectId, correction.SourceVersion,
            correction.CorrelationId, correction.DecisionAudit);

    /// <summary>Validates the commit evidence and both project endpoints.</summary>
    internal bool Matches(string tenantId, string associationId, string intakeId, string correctionId, string priorProjectId,
        string correctedProjectId, long sourceVersion, string correlationId, AssociationDecisionAudit? decisionAudit)
        => decisionAudit is { ActorType: "human", Origin: "ui" } && decisionAudit.ImpactManifestDigest == InventoryDigest &&
            AssociationDecisionAudit.Digest(decisionAudit.AuthorityDigest) && AssociationDecisionAudit.Digest(decisionAudit.SourceDigest) &&
            decisionAudit.EnvelopeId == OperationId && decisionAudit.CorrelationId == CorrelationId &&
            decisionAudit.ExpectedRevision == SourceVersion - 1 && decisionAudit.CheckedAt >= StartedAtUtc &&
            decisionAudit.CheckedAt < EstimatedCompletionAtUtc && AssociationDecisionAudit.Digest(decisionAudit.EnvelopeDigest) &&
            TenantId == tenantId && AssociationId == associationId && IntakeId == intakeId && CorrectionId == correctionId &&
            PriorProjectId == priorProjectId && CorrectedProjectId == correctedProjectId &&
            SourceVersion == sourceVersion && CorrelationId == correlationId && IsValid();

    /// <summary>Validates a scheduled workflow against the committed inventory.</summary>
    internal bool Matches(CorrectionPropagationRequest request)
    {
        if (request.ExpectedRevision is { } expectedRevision && expectedRevision != SourceVersion - 1)
        {
            return false;
        }

        try
        {
            _ = request.ResolveRetryProfile();
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        return request.ImpactManifest is { } requested && requested.InventoryDigest == InventoryDigest &&
            request.TenantId == TenantId && request.AssociationId == AssociationId && request.IntakeId == IntakeId &&
            request.CorrectionId == CorrectionId && request.PriorProjectId == PriorProjectId &&
            request.CorrectedProjectId == CorrectedProjectId && request.SourceVersion == SourceVersion &&
            request.OperationId == OperationId && request.CorrelationId == CorrelationId &&
            request.WorkflowInstanceId == WorkflowInstanceId && request.StartedAtUtc == StartedAtUtc &&
            request.EstimatedCompletionAtUtc == EstimatedCompletionAtUtc && IsValid() && requested.IsValid();
    }

    /// <summary>Checks an owner receipt against its immutable obligation and expected stream head.</summary>
    internal bool Accepts(MailboxAssociationCorrectionStoreInvalidated ack, long expectedRevision)
        => ack.TenantId == TenantId && ack.IntakeId == IntakeId && ack.AssociationId == AssociationId &&
            ack.CorrectionId == CorrectionId && ack.WorkflowInstanceId == WorkflowInstanceId && ack.SourceVersion == SourceVersion &&
            ack.PriorProjectId == PriorProjectId && ack.CorrectedProjectId == CorrectedProjectId &&
            ack.CorrelationId == CorrelationId && ack.StartedAtUtc >= StartedAtUtc && ack.CompletedAtUtc >= ack.StartedAtUtc &&
            ack.RedactionState == "metadata_only" && ack.RetentionClass == "collaboration_input" &&
            ack.SchemaVersion == DaprCorrectionPropagationCoordinator.SchemaVersion &&
            Items.FirstOrDefault(item => item.StoreKey == ack.StoreKey) is { } member && ack.ImpactProof is { } proof &&
            proof.Matches(member.ItemId, OperationId, expectedRevision, member.SourceVersion, SourceVersion,
                member.RequiredOutcome, ack.Outcome, ack.FailureReasonCode, AssociationRoutingAudit.Digest(member.ActorId), member.Kind,
                TenantId, AssociationId, CorrelationId, InventoryDigest, ack.StartedAtUtc, ack.CompletedAtUtc);

    private bool ValidMapping(CorrectionImpactItem item)
    {
        if (BaseStores.Contains(item.Kind, StringComparer.Ordinal) || VectorStores.Contains(item.Kind, StringComparer.Ordinal))
        {
            return item.RequiredOutcome == "rebuild" && item.SourceVersion == SourceVersion - 1 && item.EffectDigest is null &&
                (item.Owner == "ChatBot" || item.Owner == "Memories" && VectorStores.Contains(item.Kind, StringComparer.Ordinal));
        }

        if (item.Kind is "conversation-record" or "conversation-index" or "folder-record" or "folder-index")
        {
            return item.Owner == (item.Kind.StartsWith("folder-", StringComparison.Ordinal) ? "Folders" : "Conversations") &&
                item.RequiredOutcome == (item.Kind.EndsWith("-index", StringComparison.Ordinal) ? "rebuild" : "repair") &&
                item.EffectDigest is null;
        }

        return item.Owner is "ChatBot" or "Conversations" or "Folders" or "Projects" or "Mailbox" or "Tools" or "External" &&
            (item.Kind != "appended-message" || item.Owner == "Conversations") &&
            (item.Kind != "file-disclosure" || item.Owner == "Folders") &&
            AssociationDecisionAudit.Digest(item.EffectDigest) &&
            (item.RequiredOutcome == "disposition" ||
             item.RequiredOutcome == "repair" && item.Kind is "approved-action" or "appended-message" or "converted-intent");
    }

    private static bool Safe(string value)
        => AuditMetadata.IsSafeStableIdentifier(value) && !value.Contains('@');
}
