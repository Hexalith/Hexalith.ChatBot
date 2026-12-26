using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;

namespace Hexalith.ChatBot.Server.Gateway.Idempotency;

internal static class CoarseIdempotencyComposer
{
    public static CoarseIdempotencyRecord ComposeCommandExecutionRecord(
        ChatBotGatewayContext context,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(context);
        var correction = IsAssociationCorrection(context)
            ? (CorrectEmailProjectAssociation)Association.AssociationDecisionInput.Parse(
                nameof(CorrectEmailProjectAssociation), context.Submission.Request.Command).Command
            : null;
        CoarseIdempotencyRecord record = correction is not null
            ? ComposeAssociationCorrectionRecord(context, correction, now)
            : ComposeCore(context, now);
        string bodyHash = HashCommandInput(correction ?? context.Submission.Request.Command);
        string identityKey = HashParts(context.TenantBinding.TenantId, "command-identity", context.Submission.Request.CommandId);
        string fingerprint = HashParts(
            context.TenantBinding.TenantId,
            AuditMetadata.SafeCommandName(context.Submission.Request.CommandType),
            context.Actor.ActorId,
            bodyHash);
        return record with { IdentityKeyHash = identityKey, CallerFingerprint = fingerprint };
    }

    /// <summary>Resolves the operation class the reservation would use, from the command type alone.</summary>
    public static CoarseIdempotencyOperationClass OperationClassFor(ChatBotGatewayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return IsMailboxIntake(context) ? CoarseIdempotencyOperationClass.MessageIntake
            : IsParticipantResolution(context) ? CoarseIdempotencyOperationClass.ParticipantResolution
            : IsAssociationScoring(context) ? CoarseIdempotencyOperationClass.AssociationScoring
            : IsAssociationThresholdPolicy(context) ? CoarseIdempotencyOperationClass.AssociationThresholdPolicy
            : IsAssociationCorrection(context) ? CoarseIdempotencyOperationClass.Correction
            : IsAssociationDecision(context) ? CoarseIdempotencyOperationClass.AssociationDecision
            : IsRetry(context) ? CoarseIdempotencyOperationClass.Retry
            : IsLowRiskAiAssistance(context) ? CoarseIdempotencyOperationClass.LowRiskAiAssistance
            : IsApprovalDecision(context) || IsOutboundApprovalDecision(context) ? CoarseIdempotencyOperationClass.ApprovalDecision
            : IsApprovedAiActionExecution(context) ? CoarseIdempotencyOperationClass.ApprovedAiActionExecution
            : IsOutboundDraftCreation(context) ? CoarseIdempotencyOperationClass.OutboundDraftCreation
            : IsOutboundSend(context) ? CoarseIdempotencyOperationClass.OutboundSend
            : CoarseIdempotencyOperationClass.CommandExecution;
    }

    private static CoarseIdempotencyRecord ComposeCore(
        ChatBotGatewayContext context,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (IsMailboxIntake(context))
        {
            return ComposeMessageIntakeRecord(context, now);
        }

        if (IsParticipantResolution(context))
        {
            return ComposeParticipantResolutionRecordForAny(context, now);
        }

        if (IsAssociationScoring(context))
        {
            return ComposeAssociationScoringRecord(context, now);
        }

        if (IsAssociationThresholdPolicy(context))
        {
            return ComposeAssociationThresholdPolicyRecord(context, now);
        }

        if (IsAssociationDecision(context))
        {
            return ComposeAssociationDecisionRecord(context, now);
        }

        if (IsRetry(context))
        {
            return ComposeRetryRecord(context, now);
        }

        if (IsLowRiskAiAssistance(context))
        {
            return ComposeLowRiskAiAssistanceRecord(context, now);
        }

        if (IsApprovalDecision(context))
        {
            return ComposeApprovalDecisionRecord(context, now);
        }

        if (IsOutboundApprovalDecision(context))
        {
            return ComposeOutboundApprovalDecisionRecord(context, now);
        }

        if (IsApprovedAiActionExecution(context))
        {
            return ComposeApprovedAiActionExecutionRecord(context, now);
        }

        if (IsOutboundDraftCreation(context))
        {
            return ComposeOutboundDraftCreationRecord(context, now);
        }

        if (IsOutboundSend(context))
        {
            return ComposeOutboundSendRecord(context, now);
        }

        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.CommandExecution;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string commandInputHash = HashCommandInput(context.Submission.Request.Command);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            operation.Code,
            context.Submission.Request.CommandId);
        string legacyKeyHash = HashParts(
            context.TenantBinding.TenantId,
            operation.Code,
            commandName,
            commandInputHash,
            context.Actor.ActorId);
        DateTimeOffset expiresAt = operation.ReplayWindow is { } replayWindow
            ? now.Add(replayWindow)
            : DateTimeOffset.MaxValue;

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            HashParts(commandName, commandInputHash, context.Actor.ActorId),
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            expiresAt,
            PriorOutcome: null,
            LegacyKeyHash: legacyKeyHash);
    }

    private static CoarseIdempotencyRecord ComposeMessageIntakeRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        CaptureMailboxMessageIntake command = ReadMailboxIntake(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.MessageIntake;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        MailboxMessageSourceIdentity? source = command.Source;
        string tenantId = NormalizeNfc(context.TenantBinding.TenantId);
        string mailboxId = NormalizeNfc(source?.MailboxId);
        string providerMessageId = NormalizeNfc(source?.ProviderMessageId);

        string coarseKeyHash = HashParts(tenantId, mailboxId, providerMessageId);

        object canonicalPayload = new
        {
            tenantId,
            source = source is null
                ? null
                : new
                {
                    providerMessageId,
                    internetMessageId = NormalizeNfc(source.InternetMessageId),
                    conversationId = NormalizeNfc(source.ConversationId),
                    threadId = NormalizeOptionalNfc(source.ThreadId),
                    mailboxId,
                    sender = source.Sender is null
                        ? null
                        : new
                        {
                            address = NormalizeNfc(source.Sender.Address),
                            displayName = NormalizeOptionalNfc(source.Sender.DisplayName),
                        },
                    receivedAtUtc = source.ReceivedAt.ToUniversalTime(),
                    sentAtUtc = source.SentAt?.ToUniversalTime(),
                    createdAtUtc = source.CreatedAt?.ToUniversalTime(),
                    sourceTimezone = NormalizeOptionalNfc(source.SourceTimezone),
                    sourceContext = NormalizeNfc(source.SourceContext),
                    sourceSchemaVersion = source.SourceSchemaVersion,
                    delegatedSender = source.DelegatedSender,
                    externalSender = source.ExternalSender,
                    contentProvenance = source.ContentProvenance,
                },
            recipients = (command.Recipients ?? [])
                .Select(static recipient => recipient is null
                    ? null
                    : new
                    {
                        address = NormalizeNfc(recipient.Address),
                        displayName = NormalizeOptionalNfc(recipient.DisplayName),
                        kind = NormalizeNfc(recipient.Kind),
                    })
                .ToArray(),
            attachments = (command.Attachments ?? [])
                .Select(static attachment => attachment is null
                    ? null
                    : new
                    {
                        providerAttachmentId = NormalizeNfc(attachment.ProviderAttachmentId),
                        name = NormalizeOptionalNfc(attachment.Name),
                        contentType = NormalizeOptionalNfc(attachment.ContentType),
                        sizeInBytes = attachment.SizeInBytes,
                    })
                .ToArray(),
            authenticity = command.Authenticity,
            consentBasis = command.ConsentBasis,
            dataClassContract = command.DataClassContract,
        };

        string equivalenceHash = HashCommandInput(canonicalPayload);
        DateTimeOffset expiresAt = operation.ReplayWindow is { } replayWindow
            ? now.Add(replayWindow)
            : DateTimeOffset.MaxValue;

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            expiresAt,
            PriorOutcome: null);
    }

    private static string NormalizeNfc(string? value)
        => (value ?? string.Empty).Normalize(NormalizationForm.FormC);

    private static string? NormalizeOptionalNfc(string? value)
        => value?.Normalize(NormalizationForm.FormC);

    private static bool IsMailboxIntake(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(CaptureMailboxMessageIntake), StringComparison.Ordinal);

    private static CoarseIdempotencyRecord ComposeParticipantResolutionRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        ResolveMailboxMessageParticipants command = ReadParticipantResolution(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.ParticipantResolution;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string coarseKeyHash = command.ExpectedRevision == 0
            ? HashParts(context.TenantBinding.TenantId, command.IntakeId ?? string.Empty, "initial")
            : HashParts(context.TenantBinding.TenantId, command.IntakeId ?? string.Empty, command.ResolutionId ?? string.Empty,
                command.ParticipantWorkflowId ?? string.Empty, command.SourceParticipantId ?? string.Empty,
                command.ExpectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string payloadFingerprint = HashParts(coarseKeyHash, command.ResolutionId ?? string.Empty, command.SourceMailboxId ?? string.Empty);

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            payloadFingerprint,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            DateTimeOffset.MaxValue,
            PriorOutcome: null);
    }

    private static bool IsParticipantResolution(ChatBotGatewayContext context)
        => context.Submission.Request.CommandType is nameof(ResolveMailboxMessageParticipants)
            or nameof(MarkParticipantResolutionDisposition)
            or nameof(ResumeParticipantResolutionReview);

    private static CoarseIdempotencyRecord ComposeParticipantResolutionRecordForAny(ChatBotGatewayContext context, DateTimeOffset now)
    {
        if (string.Equals(context.Submission.Request.CommandType, nameof(ResolveMailboxMessageParticipants), StringComparison.Ordinal))
        {
            return ComposeParticipantResolutionRecord(context, now);
        }

        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.ParticipantResolution;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        JsonElement element = context.Submission.Request.Command is JsonElement json
            ? json
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);
        string resolutionId = TryReadProperty(element, "resolutionId");
        string workflowId = TryReadProperty(element, "participantWorkflowId");
        string sourceParticipantId = TryReadProperty(element, "sourceParticipantId");
        string expectedRevision = TryReadProperty(element, "expectedRevision");
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            commandName,
            resolutionId,
            workflowId,
            sourceParticipantId,
            expectedRevision);
        string equivalenceHash = HashParts(
            coarseKeyHash,
            CoarseIdempotencyCanonicalizer.HashCanonicalJson(element));

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            DateTimeOffset.MaxValue,
            PriorOutcome: null);
    }

    private static CoarseIdempotencyRecord ComposeAssociationScoringRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        ScoreMailboxMessageAssociation command = ReadAssociationScoring(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.AssociationScoring;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string legacySignalFingerprint = string.Join(
            ',',
            (command.DeterministicSignals ?? Array.Empty<AssociationDeterministicSignal>())
                .Select(static signal => (signal?.EvidenceFingerprint ?? string.Empty).Normalize(NormalizationForm.FormC))
                .Order(StringComparer.Ordinal));
        string legacyKeyHash = HashParts(
            context.TenantBinding.TenantId,
            command.IntakeId ?? string.Empty,
            AssociationKernelVersionOrDefault(command.ScoringKernelVersion),
            legacySignalFingerprint);

        string canonicalSignalFingerprint = string.Join(
            ',',
            (command.DeterministicSignals ?? Array.Empty<AssociationDeterministicSignal>())
                .Where(static signal => signal is not null)
                .Select(static signal => signal.SignalClass == Contracts.Enums.AssociationSignalClass.ConversationThreadIdentifier
                    ? $"thread|{(signal.ProjectId ?? string.Empty).Normalize(NormalizationForm.FormC)}"
                    : $"{signal.SignalClass}|{(signal.ProjectId ?? string.Empty).Normalize(NormalizationForm.FormC)}|{(signal.EvidenceReference ?? string.Empty).Normalize(NormalizationForm.FormC)}")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal));
        string canonicalKernel = CanonicalAssociationKernelVersion(command.ScoringKernelVersion);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            command.IntakeId ?? string.Empty,
            canonicalKernel,
            canonicalSignalFingerprint);
        if (command.PendingOperationId is not null)
        {
            // Preserve historical keys. Completion has its own delivery identity under the original operation.
            string revisionText = command.ExpectedRevision?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            legacyKeyHash = HashParts(legacyKeyHash, command.AssociationId, command.PendingOperationId, revisionText);
            coarseKeyHash = HashParts(coarseKeyHash, command.AssociationId, command.PendingOperationId, revisionText);
        }
        else if (command.ExpectedRevision is > 0)
        {
            // Initial scoring of a reprocessed successor stream (revision 1) must not collide with its closed predecessor's key.
            string revisionText = command.ExpectedRevision.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            coarseKeyHash = HashParts(coarseKeyHash, command.AssociationId, "reprocessed", revisionText);
            legacyKeyHash = coarseKeyHash;
        }

        string equivalenceHash = HashParts(
            coarseKeyHash,
            command.SourceMailboxId ?? string.Empty,
            command.SourceConversationId ?? string.Empty,
            command.SourceThreadId ?? string.Empty);

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            DateTimeOffset.MaxValue,
            PriorOutcome: null,
            LegacyKeyHash: string.Equals(legacyKeyHash, coarseKeyHash, StringComparison.Ordinal) ? null : legacyKeyHash);
    }

    private static bool IsAssociationScoring(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(ScoreMailboxMessageAssociation), StringComparison.Ordinal);

    private static CoarseIdempotencyRecord ComposeAssociationThresholdPolicyRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        SetAssociationConfidenceThresholds command = ReadAssociationThresholdPolicy(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.AssociationThresholdPolicy;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            command.PolicyId ?? string.Empty,
            command.PolicyVersion ?? string.Empty);

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            coarseKeyHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            DateTimeOffset.MaxValue,
            PriorOutcome: null);
    }

    private static bool IsAssociationThresholdPolicy(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(SetAssociationConfidenceThresholds), StringComparison.Ordinal);

    private static CoarseIdempotencyRecord ComposeAssociationDecisionRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        var command = Association.AssociationDecisionInput.Parse(context.Submission.Request.CommandType, context.Submission.Request.Command);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.AssociationDecision;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        // All reviewers and mutually exclusive dispositions contend for the same owner revision.
        string coarseKeyHash = HashParts(context.TenantBinding.TenantId, command.AssociationId,
            "decision",
            (command.Revision ?? throw new JsonException("An expected decision revision is required.")).ToString(System.Globalization.CultureInfo.InvariantCulture));
        // Preserve the typed serializer's property order for existing NFC receipts. Normalize
        // string values before JSON escaping, just as caller and committed receipt identity do.
        string digest = CoarseIdempotencyCanonicalizer.HashCanonicalJson(
            JsonSerializer.SerializeToElement((object)command.Command), preserveTypedEncoding: true);
        string equivalenceHash = HashParts(coarseKeyHash, commandName, context.Actor.ActorId,
            context.Submission.Origin.ToString(), digest);
        DateTimeOffset expiresAt = operation.ReplayWindow is { } replayWindow
            ? now.Add(replayWindow)
            : DateTimeOffset.MaxValue;

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            expiresAt,
            PriorOutcome: null,
            IntakeId: command.IntakeId,
            ResourceProjectId: (command.Command as AssociateEmailToProject)?.ProjectId,
            IsHumanUi: context.Actor.RequestContext is { ActorClass: "human", Origin: Contracts.Enums.ChatBotSurfaceOrigin.Ui },
            AssociationId: command.AssociationId);
    }

    private static bool IsAssociationDecision(ChatBotGatewayContext context)
        => Association.AssociationDecisionInput.Supports(context.Submission.Request.CommandType);

    private static CoarseIdempotencyRecord ComposeAssociationCorrectionRecord(
        ChatBotGatewayContext context, CorrectEmailProjectAssociation command, DateTimeOffset now)
    {
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.Correction;
        string commandName = nameof(CorrectEmailProjectAssociation);
        string revision = command.SourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string coarseKeyHash = HashParts(context.TenantBinding.TenantId, command.AssociationId, "decision", revision);
        string digest = CoarseIdempotencyCanonicalizer.HashCanonicalJson(
            JsonSerializer.SerializeToElement(command), preserveTypedEncoding: true);
        string equivalenceHash = HashParts(coarseKeyHash, commandName, context.Actor.ActorId,
            context.Submission.Origin.ToString(), digest);

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            DateTimeOffset.MaxValue,
            PriorOutcome: null,
            ResourceProjectId: command.TargetProjectId,
            IsHumanUi: context.Actor.RequestContext is { ActorClass: "human", Origin: Contracts.Enums.ChatBotSurfaceOrigin.Ui },
            IntakeId: command.IntakeId,
            VerifiedDecisionProjects: [command.PriorProjectId, command.TargetProjectId],
            AssociationId: command.AssociationId);
    }

    private static bool IsAssociationCorrection(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(CorrectEmailProjectAssociation), StringComparison.Ordinal);

    private static CoarseIdempotencyRecord ComposeRetryRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.Retry;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);

        if (string.Equals(context.Submission.Request.CommandType, nameof(RetryMailboxIntake), StringComparison.Ordinal))
        {
            RetryMailboxIntake intakeRetry = ReadTyped<RetryMailboxIntake>(context, "The mailbox intake retry command payload could not be read.");
            string intakeCoarse = HashParts(
                context.TenantBinding.TenantId,
                nameof(RetryMailboxIntake),
                intakeRetry.SourceIntakeId ?? string.Empty,
                intakeRetry.ExpectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture));
            string intakeEquivalence = HashParts(
                intakeCoarse,
                intakeRetry.MailboxId ?? string.Empty,
                intakeRetry.ProviderMessageId ?? string.Empty,
                intakeRetry.FailureReasonCode ?? string.Empty,
                intakeRetry.RetryProfileVersion ?? string.Empty,
                intakeRetry.SchemaVersion ?? string.Empty);
            return new CoarseIdempotencyRecord(
                context.TenantBinding.TenantId,
                operation.Code,
                intakeCoarse,
                intakeEquivalence,
                context.Submission.CorrelationId,
                context.Submission.TaskId,
                context.Submission.Request.CommandId,
                commandName,
                context.Actor.ActorId,
                now,
                DateTimeOffset.MaxValue,
                PriorOutcome: null,
                IntakeId: intakeRetry.SourceIntakeId);
        }

        if (string.Equals(context.Submission.Request.CommandType, nameof(ReprocessEmailAssociation), StringComparison.Ordinal))
        {
            ReprocessEmailAssociation reprocess = ReadTyped<ReprocessEmailAssociation>(context, "The association reprocess command payload could not be read.");
            string reprocessCoarse = HashParts(
                context.TenantBinding.TenantId,
                nameof(ReprocessEmailAssociation),
                reprocess.PredecessorAssociationId ?? string.Empty,
                reprocess.ExpectedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture),
                reprocess.PredecessorDecisionEnvelopeId ?? string.Empty);
            string reprocessEquivalence = HashParts(
                reprocessCoarse,
                reprocess.SuccessorAssociationId ?? string.Empty,
                reprocess.IntakeId ?? string.Empty,
                reprocess.CandidateEvidenceFingerprint ?? string.Empty,
                reprocess.SourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
                reprocess.DecisionSlotId ?? string.Empty,
                reprocess.Reason ?? string.Empty,
                reprocess.SchemaVersion ?? string.Empty);
            return new CoarseIdempotencyRecord(
                context.TenantBinding.TenantId,
                operation.Code,
                reprocessCoarse,
                reprocessEquivalence,
                context.Submission.CorrelationId,
                context.Submission.TaskId,
                context.Submission.Request.CommandId,
                commandName,
                context.Actor.ActorId,
                now,
                DateTimeOffset.MaxValue,
                PriorOutcome: null,
                IntakeId: reprocess.IntakeId,
                AssociationId: reprocess.SuccessorAssociationId);
        }

        RequestFailedWorkflowRetry command = ReadRetry(context);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            command.FailedEventId,
            context.Actor.ActorId);
        string equivalenceHash = HashParts(
            context.TenantBinding.TenantId,
            command.FailedEventId,
            context.Actor.ActorId,
            command.FailedOperationClass,
            command.FailureReasonCode,
            command.ExpectedFailedSourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            DateTimeOffset.MaxValue,
            PriorOutcome: null);
    }

    private static bool IsRetry(ChatBotGatewayContext context)
        => context.Submission.Request.CommandType is nameof(RequestFailedWorkflowRetry)
            or nameof(RetryMailboxIntake)
            or nameof(ReprocessEmailAssociation);

    private static CoarseIdempotencyRecord ComposeLowRiskAiAssistanceRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        ExecuteLowRiskAIAssistance command = ReadLowRiskAiAssistance(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.LowRiskAiAssistance;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            command.ProposalId,
            command.ContextPackageId,
            command.ContextPackageVersion);
        string equivalenceHash = HashParts(
            context.TenantBinding.TenantId,
            command.ProjectId,
            command.ProposalId,
            command.TaskIntentId,
            command.SourceMessageId,
            command.RequesterId,
            command.AssistanceKind.ToString(),
            command.ContextPackageId,
            command.ContextPackageVersion,
            command.ExpectedProposalSourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        DateTimeOffset expiresAt = operation.ReplayWindow is { } replayWindow
            ? now.Add(replayWindow)
            : DateTimeOffset.MaxValue;

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            expiresAt,
            PriorOutcome: null);
    }

    private static bool IsLowRiskAiAssistance(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(ExecuteLowRiskAIAssistance), StringComparison.Ordinal);

    private static CoarseIdempotencyRecord ComposeApprovalDecisionRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        DecideAiActionApproval command = ReadApprovalDecision(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.ApprovalDecision;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            command.ApprovalId,
            context.Actor.ActorId,
            command.Decision.ToString());
        string equivalenceHash = HashParts(
            context.TenantBinding.TenantId,
            command.ApprovalId,
            context.Actor.ActorId,
            command.Decision.ToString(),
            command.ProposalId,
            command.SourceMessageId,
            command.ExpectedApprovalSourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            command.RationaleRedactionState,
            command.SchemaVersion);
        DateTimeOffset expiresAt = operation.ReplayWindow is { } replayWindow
            ? now.Add(replayWindow)
            : DateTimeOffset.MaxValue;

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            expiresAt,
            PriorOutcome: null);
    }

    private static bool IsApprovalDecision(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(DecideAiActionApproval), StringComparison.Ordinal);

    private static CoarseIdempotencyRecord ComposeOutboundApprovalDecisionRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        DecideOutboundApproval command = ReadOutboundApprovalDecision(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.ApprovalDecision;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            command.ApprovalId,
            context.Actor.ActorId,
            command.Decision.ToString());
        string equivalenceHash = HashParts(
            context.TenantBinding.TenantId,
            command.ApprovalId,
            context.Actor.ActorId,
            command.Decision.ToString(),
            command.DraftId,
            command.ProjectId,
            command.ExpectedApprovalSourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            command.DecisionRationaleRedactionState,
            command.SchemaVersion);
        DateTimeOffset expiresAt = operation.ReplayWindow is { } replayWindow
            ? now.Add(replayWindow)
            : DateTimeOffset.MaxValue;

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            expiresAt,
            PriorOutcome: null);
    }

    private static bool IsOutboundApprovalDecision(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(DecideOutboundApproval), StringComparison.Ordinal);

    private static CoarseIdempotencyRecord ComposeApprovedAiActionExecutionRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        ExecuteApprovedAIAction command = ReadApprovedAiActionExecution(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.ApprovedAiActionExecution;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string commandInputHash = HashCommandInput(context.Submission.Request.Command);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            command.CommandName,
            commandInputHash,
            command.RequesterId);
        DateTimeOffset expiresAt = operation.ReplayWindow is { } replayWindow
            ? now.Add(replayWindow)
            : DateTimeOffset.MaxValue;

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            commandInputHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            expiresAt,
            PriorOutcome: null);
    }

    private static bool IsApprovedAiActionExecution(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(ExecuteApprovedAIAction), StringComparison.Ordinal);

    private static CoarseIdempotencyRecord ComposeOutboundDraftCreationRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        CreateOutboundDraft command = ReadOutboundDraftCreation(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.OutboundDraftCreation;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string equivalenceHash = HashParts(
            context.TenantBinding.TenantId,
            command.ProjectId,
            command.RequesterId,
            command.DraftId,
            command.SourceActorId,
            command.SourceConversationId ?? string.Empty,
            command.SourceMessageId ?? string.Empty,
            command.SourceConversationItemId ?? string.Empty,
            string.Join(',', command.RecipientRefs.Order(StringComparer.Ordinal)),
            string.Join(',', command.ContextRefs.Order(StringComparer.Ordinal)),
            command.PolicySnapshotId,
            command.SenderAuthorityClass.ToString(),
            command.HasM365SendPosture.ToString(System.Globalization.CultureInfo.InvariantCulture),
            command.GovernedContent.Subject,
            command.GovernedContent.ContentText,
            command.GovernedContent.ContentFormat,
            command.RedactionState,
            command.RetentionClass,
            command.SchemaVersion);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            operation.Code,
            command.ProjectId,
            command.RequesterId,
            command.DraftId);

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            DateTimeOffset.MaxValue,
            PriorOutcome: null);
    }

    private static bool IsOutboundDraftCreation(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(CreateOutboundDraft), StringComparison.Ordinal);

    private static CoarseIdempotencyRecord ComposeOutboundSendRecord(ChatBotGatewayContext context, DateTimeOffset now)
    {
        ExecuteApprovedOutboundDraft command = ReadOutboundSend(context);
        CoarseIdempotencyOperationClass operation = CoarseIdempotencyOperationClass.OutboundSend;
        string commandName = AuditMetadata.SafeCommandName(context.Submission.Request.CommandType);
        string coarseKeyHash = HashParts(
            context.TenantBinding.TenantId,
            command.DraftId,
            command.SendActorId);
        string equivalenceHash = HashParts(
            context.TenantBinding.TenantId,
            command.DraftId,
            command.SendActorId,
            command.ApprovalId,
            command.ProjectId,
            command.RequesterId,
            command.ExpectedApprovalSourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            command.ExpectedDraftSourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            command.AdapterMode);

        return new CoarseIdempotencyRecord(
            context.TenantBinding.TenantId,
            operation.Code,
            coarseKeyHash,
            equivalenceHash,
            context.Submission.CorrelationId,
            context.Submission.TaskId,
            context.Submission.Request.CommandId,
            commandName,
            context.Actor.ActorId,
            now,
            DateTimeOffset.MaxValue,
            PriorOutcome: null);
    }

    private static bool IsOutboundSend(ChatBotGatewayContext context)
        => string.Equals(context.Submission.Request.CommandType, nameof(ExecuteApprovedOutboundDraft), StringComparison.Ordinal);

    private static CaptureMailboxMessageIntake ReadMailboxIntake(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is CaptureMailboxMessageIntake typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<CaptureMailboxMessageIntake>(JsonOptions)
            ?? throw new InvalidOperationException("The mailbox-intake command payload could not be read.");
    }

    private static ResolveMailboxMessageParticipants ReadParticipantResolution(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is ResolveMailboxMessageParticipants typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<ResolveMailboxMessageParticipants>(JsonOptions)
            ?? throw new InvalidOperationException("The participant-resolution command payload could not be read.");
    }

    private static ScoreMailboxMessageAssociation ReadAssociationScoring(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is ScoreMailboxMessageAssociation typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<ScoreMailboxMessageAssociation>(JsonOptions)
            ?? throw new InvalidOperationException("The association-scoring command payload could not be read.");
    }

    private static SetAssociationConfidenceThresholds ReadAssociationThresholdPolicy(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is SetAssociationConfidenceThresholds typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<SetAssociationConfidenceThresholds>(JsonOptions)
            ?? throw new InvalidOperationException("The association-threshold command payload could not be read.");
    }

    private static RequestFailedWorkflowRetry ReadRetry(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is RequestFailedWorkflowRetry typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<RequestFailedWorkflowRetry>(JsonOptions)
            ?? throw new InvalidOperationException("The retry command payload could not be read.");
    }

    private static ExecuteLowRiskAIAssistance ReadLowRiskAiAssistance(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is ExecuteLowRiskAIAssistance typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<ExecuteLowRiskAIAssistance>(JsonOptions)
            ?? throw new InvalidOperationException("The low-risk AI assistance execution command payload could not be read.");
    }

    private static DecideAiActionApproval ReadApprovalDecision(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is DecideAiActionApproval typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<DecideAiActionApproval>(JsonOptions)
            ?? throw new InvalidOperationException("The AI action approval decision command payload could not be read.");
    }

    private static ExecuteApprovedAIAction ReadApprovedAiActionExecution(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is ExecuteApprovedAIAction typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<ExecuteApprovedAIAction>(JsonOptions)
            ?? throw new InvalidOperationException("The approved AI action execution command payload could not be read.");
    }

    private static DecideOutboundApproval ReadOutboundApprovalDecision(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is DecideOutboundApproval typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<DecideOutboundApproval>(JsonOptions)
            ?? throw new InvalidOperationException("The outbound approval decision command payload could not be read.");
    }

    private static CreateOutboundDraft ReadOutboundDraftCreation(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is CreateOutboundDraft typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<CreateOutboundDraft>(JsonOptions)
            ?? throw new InvalidOperationException("The outbound draft creation command payload could not be read.");
    }

    private static ExecuteApprovedOutboundDraft ReadOutboundSend(ChatBotGatewayContext context)
    {
        if (context.Submission.Request.Command is ExecuteApprovedOutboundDraft typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<ExecuteApprovedOutboundDraft>(JsonOptions)
            ?? throw new InvalidOperationException("The outbound send command payload could not be read.");
    }

    private static string HashCommandInput(object? command)
    {
        using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(command, JsonOptions));
        return CoarseIdempotencyCanonicalizer.HashCanonicalJson(document.RootElement);
    }

    private static string AssociationKernelVersionOrDefault(string? kernelVersion)
        => string.IsNullOrWhiteSpace(kernelVersion)
            ? DeterministicAssociationScorer.LegacyKernelVersion
            : kernelVersion;

    private static string CanonicalAssociationKernelVersion(string? kernelVersion)
        => string.IsNullOrWhiteSpace(kernelVersion)
            || string.Equals(kernelVersion, DeterministicAssociationScorer.LegacyKernelVersion, StringComparison.Ordinal)
            || string.Equals(kernelVersion, DeterministicAssociationScorer.PreviousKernelVersion, StringComparison.Ordinal)
            || string.Equals(kernelVersion, DeterministicAssociationScorer.CurrentKernelVersion, StringComparison.Ordinal)
            ? "association-deterministic.kernel.m0.canonical"
            : kernelVersion;

    private static T ReadTyped<T>(ChatBotGatewayContext context, string errorMessage)
    {
        if (context.Submission.Request.Command is T typed)
        {
            return typed;
        }

        JsonElement element = context.Submission.Request.Command is JsonElement jsonElement
            ? jsonElement
            : JsonSerializer.SerializeToElement(context.Submission.Request.Command, JsonOptions);

        return element.Deserialize<T>(JsonOptions)
            ?? throw new InvalidOperationException(errorMessage);
    }

    private static string TryReadProperty(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString() ?? string.Empty
                    : property.Value.ToString();
            }
        }

        return string.Empty;
    }

    private static string HashParts(params string[] parts)
    {
        string value = string.Join('\u001f', parts.Select(static part => part.Normalize(NormalizationForm.FormC)));
        return CoarseIdempotencyCanonicalizer.HashUtf8(value);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}
