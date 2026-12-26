using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Association;

/// <summary>One normalized view of the closed association decision command set.</summary>
/// <param name="Command">Normalized typed request.</param>
/// <param name="AssociationId">Association workflow identifier.</param>
/// <param name="IntakeId">Original email capture identifier.</param>
/// <param name="Slot">Stable slot for this revision.</param>
/// <param name="Revision">Expected stream position.</param>
/// <param name="Version">Submitted evidence version.</param>
/// <param name="Schema">Submitted command schema.</param>
/// <param name="Fingerprint">Nominated evidence or capture digest.</param>
/// <param name="Kind">Disposition when this command makes a decision.</param>
/// <param name="Note">Optional rationale submitted with a disposition.</param>
internal sealed record AssociationDecisionInput(
    IChatBotCommand Command, string AssociationId, string IntakeId, string? Slot, long? Revision,
    long Version, string Schema, string? Fingerprint, AssociationDecisionKind? Kind, string? Note = null)
{
    /// <summary>Distinguishes initial dispositions from review decisions.</summary>
    internal bool Initial => Command is MarkEmailAssociationNeedsReview or MarkEmailAssociationFailed or SkipEmailAssociation;

    /// <summary>Gets the exact decision transition target.</summary>
    internal LifecycleState? Target => Command switch
    {
        AssociateEmailToProject => LifecycleState.Associated,
        RejectEmailProjectAssociation => LifecycleState.Rejected,
        DeferEmailProjectAssociation => LifecycleState.Deferred,
        ResumeEmailAssociationReview or MarkEmailAssociationNeedsReview => LifecycleState.NeedsReview,
        MarkEmailAssociationFailed => LifecycleState.Failed,
        SkipEmailAssociation => LifecycleState.Skipped,
        CorrectEmailProjectAssociation => LifecycleState.Correcting,
        _ => null,
    };

    /// <summary>Gets the bounded decision reason.</summary>
    internal string Reason => Command switch
    {
        RejectEmailProjectAssociation c => c.Reason ?? "",
        DeferEmailProjectAssociation c => c.Reason ?? "",
        SkipEmailAssociation c => c.Reason,
        MarkEmailAssociationFailed c => c.FailureReasonCode,
        CorrectEmailProjectAssociation => "project-reassignment",
        _ => Command.GetType().Name,
    };

    /// <summary>Identifies commands competing for a decision slot, including annotations and corrections on their own slots.</summary>
    internal static bool Supports(string? operation)
        => operation is nameof(AssociateEmailToProject) or nameof(RejectEmailProjectAssociation) or nameof(DeferEmailProjectAssociation)
            or nameof(MarkEmailAssociationNeedsReview) or nameof(MarkEmailAssociationFailed) or nameof(ResumeEmailAssociationReview) or nameof(SkipEmailAssociation)
            or nameof(AddWorkflowResolutionAnnotation) or nameof(CorrectEmailProjectAssociation);

    /// <summary>Confines human decisions to the confidential UI and worker dispositions to workers.</summary>
    internal static bool Permitted(string operation, string actor, string origin)
        => Supports(operation) && actor == "human" && origin == "ui" && operation is not (nameof(MarkEmailAssociationNeedsReview) or nameof(MarkEmailAssociationFailed)) ||
            actor is "service" or "system" && origin == "worker" &&
                operation is nameof(MarkEmailAssociationNeedsReview) or nameof(MarkEmailAssociationFailed) or nameof(SkipEmailAssociation);

    /// <summary>Deserializes only a closed contract, dropping any caller-supplied server proof.</summary>
    internal static AssociationDecisionInput Parse(string operation, object payload)
    {
        JsonElement element = payload is JsonElement json ? json : JsonSerializer.SerializeToElement(payload);
        Type type = typeof(IChatBotCommand).Assembly.GetType($"Hexalith.ChatBot.Contracts.Commands.{operation}", true)!;
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("An association decision object is required.");
        }

        HashSet<string> fields = new(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!fields.Add(property.Name))
            {
                throw new JsonException("Ambiguous decision field.");
            }
        }

        if (!fields.Contains("expectedRevision"))
        {
            throw new JsonException("An expected decision revision is required.");
        }

        var input = From((IChatBotCommand)element.Deserialize(type, JsonSerializerOptions.Web)!);
        if (input.RequiresKind && !fields.Contains("decisionKind") ||
            input.Command is CorrectEmailProjectAssociation && !fields.Contains("correctionKind"))
        {
            throw new JsonException("A decision kind is required.");
        }

        if (input.Command is CorrectEmailProjectAssociation correction &&
            AssociationNotePolicy.TryNormalize(correction.CorrectionRationale, out var normalized))
        {
            return From(correction with { CorrectionRationale = normalized });
        }

        return input;
    }

    /// <summary>Whether the contract requires an explicit decision kind on the wire.</summary>
    internal bool RequiresKind => Command is AssociateEmailToProject or RejectEmailProjectAssociation
        or DeferEmailProjectAssociation or MarkEmailAssociationNeedsReview;

    /// <summary>Extracts the round, subject, and original evidence nomination.</summary>
    internal static AssociationDecisionInput From(IChatBotCommand command) => command switch
    {
        null => throw new ArgumentNullException(nameof(command)),
        AssociateEmailToProject c => new(c, c.AssociationId, c.IntakeId, c.DecisionSlotId, c.ExpectedRevision,
            c.SourceVersion, c.SchemaVersion, c.CandidateEvidenceFingerprint, c.DecisionKind, c.DecisionNote),
        RejectEmailProjectAssociation c => new(c, c.AssociationId, c.IntakeId, c.DecisionSlotId, c.ExpectedRevision,
            c.SourceVersion, c.SchemaVersion, c.CandidateEvidenceFingerprint, c.DecisionKind, c.DecisionNote),
        DeferEmailProjectAssociation c => new(c, c.AssociationId, c.IntakeId, c.DecisionSlotId, c.ExpectedRevision,
            c.SourceVersion, c.SchemaVersion, c.CandidateEvidenceFingerprint, c.DecisionKind, c.DecisionNote),
        MarkEmailAssociationNeedsReview c => new(c, c.AssociationId, c.IntakeId, c.DecisionSlotId, c.ExpectedRevision,
            c.SourceVersion, c.SchemaVersion, c.CandidateEvidenceFingerprint, c.DecisionKind, c.DecisionNote),
        MarkEmailAssociationFailed c => new(c, c.AssociationId, c.IntakeId, c.DecisionSlotId, c.ExpectedRevision,
            c.SourceVersion, c.SchemaVersion, c.CandidateEvidenceFingerprint, null),
        ResumeEmailAssociationReview c => new(c, c.AssociationId, c.IntakeId, c.DecisionSlotId, c.ExpectedRevision,
            c.SourceVersion, c.SchemaVersion, c.CandidateEvidenceFingerprint, AssociationDecisionKind.Resume),
        SkipEmailAssociation c => new(c, c.AssociationId, c.IntakeId, c.DecisionSlotId, c.ExpectedRevision,
            c.SourceVersion, c.SchemaVersion, c.CandidateEvidenceFingerprint, AssociationDecisionKind.Skip),
        AddWorkflowResolutionAnnotation c => new(c, c.AssociationId, c.IntakeId, c.DecisionSlotId, c.ExpectedRevision,
            c.ExpectedRevision, c.SchemaVersion, null, null),
        CorrectEmailProjectAssociation c => new(c, c.AssociationId, c.IntakeId, c.DecisionSlotId, c.ExpectedRevision,
            c.SourceVersion, c.SchemaVersion, c.CandidateEvidenceFingerprint, null, c.CorrectionRationale),
        _ => throw new JsonException(),
    };

    /// <summary>Rejects time-independent contract violations before receipt lookup, reservation, or dispatch.</summary>
    internal bool ValidContract()
        => AssociationWorkflowId.TryParse(AssociationId, out var association) && association.Value == AssociationId &&
            MailboxMessageIntakeId.TryParse(IntakeId, out var intake) && intake.Value == IntakeId && IntakeId != AssociationId &&
            ChatBotOperationId.TryParse(Slot, out var slot) && slot.Value == Slot && Revision is >= 0 and < long.MaxValue &&
            Slot == AssociationDecisionSlot.ForRound(AssociationId, Revision.Value) &&
            (Revision < long.MaxValue - 1 || string.IsNullOrWhiteSpace(Note)) &&
            Version > 0 && (Initial ? Revision is 0 or 1 : Revision == Version) &&
            (Command is CorrectEmailProjectAssociation
                ? Schema == "chatbot.association-correction-command.v1"
                : Schema == "chatbot.association-decision-command.v1") &&
            Safe(Reason) &&
            (Command is AddWorkflowResolutionAnnotation || Safe(Fingerprint)) &&
            Operations.GovernedOperationAggregate.TrySanitizeDecisionNote(Note, out _) && Command switch
            {
                AssociateEmailToProject c => Kind == AssociationDecisionKind.Associate && Safe(c.ProjectId),
                RejectEmailProjectAssociation => Kind == AssociationDecisionKind.Reject,
                DeferEmailProjectAssociation c => Kind == AssociationDecisionKind.Defer && Safe(c.OwnerId) &&
                    c.RevisitAt is { } revisit && revisit.Offset == TimeSpan.Zero,
                MarkEmailAssociationNeedsReview => Kind == AssociationDecisionKind.NeedsReview && Note is null,
                MarkEmailAssociationFailed c => c.AttemptCount >= 1 &&
                    Contracts.Messages.ChatBotMessageCatalog.IsKnown(c.FailureReasonCode) &&
                    c.FailureReasonCode != Contracts.Messages.ChatBotMessageCodes.GenericDenial &&
                    c.RetryProfileVersion == Contracts.Recovery.RetryProfileCatalog.VersionV1,
                ResumeEmailAssociationReview => true,
                SkipEmailAssociation c => c.Reason is "duplicate" or "declared-exclusion" && Safe(c.EvidenceReference),
                AddWorkflowResolutionAnnotation c => ChatBotOperationId.TryParse(c.EnvelopeId, out var envelope) && envelope.Value == c.EnvelopeId && Safe(c.NoteReference),
                CorrectEmailProjectAssociation c => c.CorrectionKind == AssociationCorrectionKind.ProjectReassignment &&
                    AssociationWorkflowId.TryParse(c.PredecessorAssociationId, out var predecessor) && predecessor.Value == c.PredecessorAssociationId &&
                    c.PredecessorAssociationId == c.AssociationId && c.CandidateEvidenceFingerprint.Length <= 128 &&
                    c.PriorProjectId is { Length: <= 256 } && c.TargetProjectId is { Length: <= 256 } &&
                    Safe(c.PriorProjectId) && Safe(c.TargetProjectId) &&
                    !string.Equals(c.PriorProjectId, c.TargetProjectId, StringComparison.Ordinal),
                _ => false,
            };

    /// <summary>Rejects missing, contradictory or unsafe decision fields before side effects.</summary>
    internal bool Valid(DateTimeOffset now)
        => ValidContract() && (Command is not DeferEmailProjectAssociation defer || defer.RevisitAt > now);

    private static bool Safe(string? value)
        => AuditMetadata.IsSafeStableIdentifier(value) && value != "*" && !value!.Contains('@');
}
