using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;

namespace Hexalith.ChatBot.Server.Tests.Association;

/// <summary>Explicit test-only owner inventories for each affected family and supported scope.</summary>
internal sealed class TestCorrectionImpactInventory(bool includesVector = false, bool includeEffects = true) : ICorrectionImpactInventory
{
    /// <summary>Records a fixture outcome using the same audit writer and binding as the trusted path.</summary>
    internal static CorrectionImpactProof Record(CorrectionImpactManifest manifest, CorrectionImpactItem item,
        long revision, string actor, AcknowledgeMailboxAssociationCorrectionStoreInvalidated ack,
        string? evidence = null, DateTimeOffset? observed = null)
    {
        CorrectionImpactProof proof = new(item.ItemId, manifest.OperationId, revision, item.SourceVersion,
            ack.Outcome == "success" ? item.SourceVersion + 1 : item.SourceVersion,
            actor, evidence ?? AssociationRoutingAudit.Digest(new { revision, item.ItemId, ack.Outcome }), string.Empty)
        {
            ObservedAtUtc = observed ?? ack.CompletedAtUtc,
        };
        Hexalith.ChatBot.Server.Gateway.Stages.InMemoryAuditWriter writer = new();
        return proof.RecordAsync(writer, manifest, ack, CancellationToken.None).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("The fixture failed to record its correction outcome.");
    }

    /// <inheritdoc />
    public ValueTask<CorrectionImpactManifest?> ReadAsync(string tenantId, CorrectEmailProjectAssociation correction,
        string operationId, string correlationId, DateTimeOffset startedAtUtc, CancellationToken cancellationToken)
        => ValueTask.FromResult<CorrectionImpactManifest?>(For(tenantId, correction, operationId, correlationId, startedAtUtc,
            includesVector, includeEffects));

    /// <summary>Creates explicit evidence for the supplied caller and version.</summary>
    internal static CorrectionImpactManifest For(string tenantId, CorrectEmailProjectAssociation correction,
        string operationId, string correlationId, DateTimeOffset startedAtUtc, bool includesVector = false, bool includeEffects = true)
        => Manifest(tenantId, correction.AssociationId, correction.IntakeId, DaprCorrectionPropagationCoordinator.CorrectionIdFor(
            correction.AssociationId, correction.SourceVersion + 1), correction.PriorProjectId, correction.TargetProjectId,
            operationId, correlationId, correction.SourceVersion + 1, startedAtUtc, includesVector, includeEffects);

    /// <summary>Builds a complete fixture with distinct owner actors and independent resource revisions.</summary>
    internal static CorrectionImpactManifest Manifest(string tenantId, string associationId, string intakeId, string correctionId,
        string priorProjectId, string correctedProjectId, string operationId, string correlationId, long sourceVersion,
        DateTimeOffset startedAtUtc, bool includesVector = false, bool includeEffects = true)
    {
        List<CorrectionImpactCoverage> coverage = [];
        List<CorrectionImpactItem> items = [];
        foreach (var store in new[] { "association-routing", "evidence-snapshot", "operation-status", "ai-context-readiness",
            "candidate-ranking", "ai-proposals", "operational-queue" })
        {
            Include(store, "ChatBot", "rebuild", sourceVersion - 1);
        }
        if (includesVector)
        {
            Include("vector-reindex", "Memories", "rebuild", sourceVersion - 1);
            Include("embedding-store", "Memories", "rebuild", sourceVersion - 1);
            Include("prompt-context-cache", "ChatBot", "rebuild", sourceVersion - 1);
        }

        int count = includeEffects ? 1 : 0;
        Include("conversation-record", "Conversations", "repair", 17, count);
        Include("conversation-index", "Conversations", "rebuild", 21, count);
        Include("folder-record", "Folders", "repair", 33, count * 2);
        Include("folder-index", "Folders", "rebuild", 42, count);
        Include("approved-action", "ChatBot", "repair", 8, count, true);
        Include("executed-action", "ChatBot", "disposition", 9, count, true);
        Include("appended-message", "Conversations", "repair", 20, count, true);
        Include("converted-intent", "Projects", "repair", 37, count, true);
        Include("sent-mail", "Mailbox", "disposition", 48, count, true);
        Include("external-effect", "External", "disposition", 54, count, true);
        Include("tool-effect", "Tools", "disposition", 62, count, true);
        Include("file-disclosure", "Folders", "disposition", 73, count, true);

        CorrectionImpactManifest manifest = new(tenantId, associationId, intakeId, correctionId, priorProjectId,
            correctedProjectId, operationId, correlationId, sourceVersion, startedAtUtc, startedAtUtc.AddMinutes(includesVector ? 60 : 10),
            includesVector, items, coverage, string.Empty, CorrectionImpactManifest.Schema);
        return manifest with { InventoryDigest = manifest.Digest() };

        void Include(string kind, string owner, string outcome, long version, int size = 1, bool effect = false)
        {
            coverage.Add(new(kind, size, AssociationRoutingAudit.Digest(new { tenantId, correctionId, kind, owner, size })));
            for (int index = 0; index < size; index++)
            {
                string resource = $"{kind}-{index}";
                CorrectionImpactItem item = new(string.Empty, kind, owner, resource, version,
                    effect ? AssociationRoutingAudit.Digest(resource) : null, outcome, $"owner-{owner}");
                items.Add(item with { ItemId = item.Identity(tenantId, correctionId) });
            }
        }
    }
}
