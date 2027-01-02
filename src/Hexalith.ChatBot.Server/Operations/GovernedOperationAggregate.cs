using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Association;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Association.Participants;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Governance.AiActor;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Governance.CommandCapability;
using Hexalith.ChatBot.Server.Governance.Conversations;
using Hexalith.ChatBot.Server.Governance.Mailbox;
using Hexalith.ChatBot.Server.Governance.Outbound;
using Hexalith.ChatBot.Server.Governance.Policy;
using Hexalith.ChatBot.Server.Governance.ServiceClient;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Client.Aggregates;
using Hexalith.EventStore.Client.Attributes;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;
using System.Globalization;
using System.Text.Json;

namespace Hexalith.ChatBot.Server.Operations;

/// <summary>
/// Event-sourced aggregate (Pattern A) for the Story 1.9 walking-skeleton governed note. The base
/// <see cref="EventStoreAggregate{TState}"/> is itself the <c>IDomainProcessor</c>: it reflection-discovers
/// the typed <see cref="Handle(RecordGovernedNote, GovernedOperationState?)"/> and the state's <c>Apply</c>
/// method. <see cref="Handle"/> is pure — no I/O, DAPR, authorization, or sibling calls — and never throws for
/// a business-rule violation (it returns a structured rejection so the idempotency cache is honored).
/// </summary>
[EventStoreDomain(ChatBotEventStore.DomainName)]
public sealed class GovernedOperationAggregate : EventStoreAggregate<GovernedOperationState>
{
    /// <summary>Applies only a new causal workflow observation for the exact owning stream.</summary>
    public static DomainResult Handle(RecordWorkflowReviewTransition command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        if (command.Family is not (OperationalQueueFamily.FailedAttachment or OperationalQueueFamily.FailedIngestion) ||
            !IsSafeGrantToken(command.SubjectId) || !IsSafeGrantToken(command.ProjectId) || !IsSafeGrantToken(command.Reason) ||
            command.Generation < 1 || command.Attempt < 0 || command.Stage == 0 ||
            command.Target is { } target && (!IsSafeGrantToken(target.AssociationId) || !IsSafeGrantToken(target.IntakeId) ||
                !IsSafeGrantToken(target.Phase) || command.Family == OperationalQueueFamily.FailedAttachment && target.Phase != command.SubjectId) ||
            envelope.UserId != Lifecycle.Workflows.WorkflowReviewCommandWriter.Actor || envelope.AggregateId != command.StreamId(envelope.TenantId))
        {
            return DomainResult.Rejection([new WorkflowRetryInvalidRejection(null, "invalid_workflow_review_transition")]);
        }

        if (state?.WorkflowReviewTransition is { } previous &&
            (command.Generation < previous.Generation || (command.Generation == previous.Generation &&
                (previous.State == "recovered" || previous.State is ("exhausted" or "nonretryable") && command.State != "recovered" || (command.Attempt, command.Stage).CompareTo((previous.Attempt, previous.Stage)) <= 0))))
        {
            return DomainResult.NoOp();
        }
        return DomainResult.Success([new WorkflowReviewTransitionRecorded(command)]);
    }

    /// <summary>Persists one bounded, exact owner grant after the admission stage has verified its issuer.</summary>
    public static DomainResult Handle(GrantChatBotAuthority command, GovernedOperationState? state, CommandEnvelope envelope)
        => HandleGrantAt(command, state, envelope, new SystemClock());

    /// <summary>
    /// Persists one bounded, exact owner grant evaluated against an explicit <see cref="ISystemClock"/>, enforcing
    /// expected revision, 90-day <see cref="ServiceClientClass.MailboxIngestion"/> TTL, two-owner separation of duty,
    /// strictly monotonic rotation generation, and atomic supersession without fallback.
    /// </summary>
    internal static DomainResult HandleGrantAt(
        GrantChatBotAuthority command,
        GovernedOperationState? state,
        CommandEnvelope envelope,
        ISystemClock clock)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(clock);

        DateTimeOffset now = clock.UtcNow;
        bool isMailboxIngestion = command.ServiceGrant?.ClientClass == ServiceClientClass.MailboxIngestion;
        TimeSpan maxLifetime = isMailboxIngestion
            ? MailboxIngestionClientPermissions.MaxGrantLifetime
            : TimeSpan.FromDays(30);

        if (!IsSafeGrantToken(envelope.TenantId) || !IsSafeGrantToken(command.AuthorityKey) ||
            !IsSafeGrantToken(command.GrantId) || !IsSafeGrantToken(command.PrincipalId) ||
            !IsSafeGrantToken(command.ResourceId) || !IsSafeGrantToken(command.Operation) ||
            !IsSafeGrantToken(command.Authority) || command.ActorClass is not ("human" or "service" or "ai") ||
            !Enum.IsDefined(command.Origin) || command.ExpiresAt.Offset != TimeSpan.Zero ||
            command.ExpiresAt <= now || command.ExpiresAt > now.Add(maxLifetime) ||
            command.ExpectedRevision is < 0 ||
            (command.PolicySnapshotId is not null && !IsSafeGrantToken(command.PolicySnapshotId)) ||
            (command.CorrelationId is not null && !IsSafeGrantToken(command.CorrelationId)) ||
            (command.ReasonCode is not null && !IsSafeGrantToken(command.ReasonCode)) ||
            command.AuthorityKey != envelope.AggregateId ||
            command.AuthorityKey != ChatBotAuthorityGrantKey.For(envelope.TenantId, command.PrincipalId,
                command.ResourceId, command.Operation, command.Authority, command.ActorClass, command.Origin) ||
            !HasValidGrantSeparationOfDuty(command, envelope) ||
            !ValidServiceGrant(command, envelope.TenantId))
        {
            return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "invalid_authority_grant")]);
        }

        long currentRevision = state?.LastAppliedSourceVersion ?? 0;
        if (command.ExpectedRevision is { } expectedRevision && expectedRevision != currentRevision)
        {
            return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "authority_revision_mismatch")]);
        }

        if (state?.AuthorityGrantIds.Contains(command.GrantId) == true)
        {
            return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "authority_issuance_reused")]);
        }

        bool isActiveGrant = state?.CurrentAuthorityGrant is { } active && !state.AuthorityGrantRevoked && active.ExpiresAt > now;
        int highestGeneration = state?.AuthorityRotationGeneration ?? 0;
        int? declaredGeneration = command.ServiceGrant?.RotationGeneration;
        string? predecessorGrantId = command.ServiceGrant?.PredecessorGrantId;

        if (isMailboxIngestion || declaredGeneration is not null || predecessorGrantId is not null)
        {
            int effectiveGeneration = declaredGeneration ?? 1;
            if (effectiveGeneration < 1 || effectiveGeneration <= highestGeneration)
            {
                return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "authority_rotation_invalid")]);
            }

            if (predecessorGrantId is not null)
            {
                if (state?.CurrentAuthorityGrant is not { } previous ||
                    !string.Equals(previous.GrantId, predecessorGrantId, StringComparison.Ordinal) ||
                    string.Equals(predecessorGrantId, command.GrantId, StringComparison.Ordinal))
                {
                    return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "authority_rotation_invalid")]);
                }

                int previousGeneration = previous.ServiceGrant?.RotationGeneration ?? (previous.ServiceGrant?.ClientClass == ServiceClientClass.MailboxIngestion ? 1 : 0);
                if (effectiveGeneration != previousGeneration + 1)
                {
                    return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "authority_rotation_invalid")]);
                }
            }
            else if (isActiveGrant)
            {
                return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "authority_grant_active")]);
            }

            ChatBotAuthorityGranted rotatedEvent = new(command.GrantId, envelope.TenantId,
                command.PrincipalId, command.ResourceId, command.Operation, command.Authority, command.ActorClass,
                command.Origin, command.ExpiresAt, command.ServiceGrant);

            if (isActiveGrant)
            {
                return DomainResult.Success([
                    new ChatBotAuthorityRevoked(state!.CurrentAuthorityGrant!.GrantId),
                    rotatedEvent,
                ]);
            }

            return DomainResult.Success([rotatedEvent]);
        }

        if (isActiveGrant)
        {
            return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "authority_grant_active")]);
        }

        return DomainResult.Success([new ChatBotAuthorityGranted(command.GrantId, envelope.TenantId,
            command.PrincipalId, command.ResourceId, command.Operation, command.Authority, command.ActorClass,
            command.Origin, command.ExpiresAt, command.ServiceGrant)]);
    }

    /// <summary>Revokes only the current exact issuance; a later re-grant cannot be revoked by an old request.</summary>
    public static DomainResult Handle(RevokeChatBotAuthority command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        if (!IsSafeGrantToken(command.AuthorityKey) || !IsSafeGrantToken(command.GrantId) ||
            command.ExpectedRevision is < 0 ||
            (command.PolicySnapshotId is not null && !IsSafeGrantToken(command.PolicySnapshotId)) ||
            (command.CorrelationId is not null && !IsSafeGrantToken(command.CorrelationId)) ||
            (command.ReasonCode is not null && !IsSafeGrantToken(command.ReasonCode)) ||
            (command.PrincipalId is not null && !IsSafeGrantToken(command.PrincipalId)) ||
            (command.MailboxPatternRef is not null && !IsSafeGrantToken(command.MailboxPatternRef)) ||
            (command.GrantedPermissions is not null && !command.GrantedPermissions.All(IsSafeGrantToken)) ||
            (command.ExpiresAt is { } expiresAt && expiresAt.Offset != TimeSpan.Zero) ||
            !HasValidRevokeSeparationOfDuty(command, envelope) ||
            command.AuthorityKey != envelope.AggregateId || state?.CurrentAuthorityGrant is not { } current ||
            current.TenantId != envelope.TenantId || current.GrantId != command.GrantId ||
            !MatchesRevokeAuditMetadata(command, current))
        {
            return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "authority_grant_mismatch")]);
        }

        long currentRevision = state.LastAppliedSourceVersion;
        if (command.ExpectedRevision is { } expectedRevision && expectedRevision != currentRevision)
        {
            return DomainResult.Rejection([new ChatBotAuthorityChangeRejected(command.AuthorityKey, "authority_revision_mismatch")]);
        }

        return state.AuthorityGrantRevoked
            ? DomainResult.NoOp()
            : DomainResult.Success([new ChatBotAuthorityRevoked(command.GrantId)]);
    }

    private static bool IsSafeGrantToken(string? value)
        => AuditMetadata.IsSafeStableIdentifier(value) && !value!.Contains('@', StringComparison.Ordinal) && value != "*";

    private static bool HasValidGrantSeparationOfDuty(GrantChatBotAuthority command, CommandEnvelope envelope)
    {
        bool requiresTwoOwners = command.Authority.StartsWith("admin:", StringComparison.Ordinal) ||
            command.ServiceGrant?.ClientClass == ServiceClientClass.MailboxIngestion ||
            command.InitiatorPrincipalId is not null ||
            command.ApproverPrincipalId is not null ||
            command.ServiceGrant?.InitiatorActorId is not null ||
            command.ServiceGrant?.ApproverActorId is not null;

        if (!requiresTwoOwners)
        {
            return true;
        }

        string initiator = command.InitiatorPrincipalId ?? command.ServiceGrant?.InitiatorActorId ?? envelope.UserId;
        string? approver = command.ApproverPrincipalId ?? command.ServiceGrant?.ApproverActorId;
        if (!IsSafeGrantToken(initiator) || !IsSafeGrantToken(approver) ||
            string.Equals(initiator, approver, StringComparison.Ordinal) ||
            (!string.Equals(envelope.UserId, initiator, StringComparison.Ordinal) &&
             !string.Equals(envelope.UserId, approver, StringComparison.Ordinal)))
        {
            return false;
        }

        if (command.ServiceGrant?.InitiatorActorId is not null &&
            !string.Equals(command.ServiceGrant.InitiatorActorId, initiator, StringComparison.Ordinal))
        {
            return false;
        }

        if (command.ServiceGrant?.ApproverActorId is not null &&
            !string.Equals(command.ServiceGrant.ApproverActorId, approver, StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    private static bool HasValidRevokeSeparationOfDuty(RevokeChatBotAuthority command, CommandEnvelope envelope)
    {
        if (command.InitiatorPrincipalId is null && command.ApproverPrincipalId is null)
        {
            return true;
        }

        string initiator = command.InitiatorPrincipalId ?? envelope.UserId;
        string? approver = command.ApproverPrincipalId;
        return IsSafeGrantToken(initiator) &&
            IsSafeGrantToken(approver) &&
            !string.Equals(initiator, approver, StringComparison.Ordinal) &&
            (string.Equals(envelope.UserId, initiator, StringComparison.Ordinal) ||
             string.Equals(envelope.UserId, approver, StringComparison.Ordinal));
    }

    private static bool MatchesRevokeAuditMetadata(RevokeChatBotAuthority command, ChatBotAuthorityGranted current)
    {
        if (command.PrincipalId is not null &&
            !string.Equals(command.PrincipalId, current.PrincipalId, StringComparison.Ordinal))
        {
            return false;
        }

        if (command.MailboxPatternRef is not null &&
            !string.Equals(command.MailboxPatternRef, current.ServiceGrant?.MailboxPatternRef, StringComparison.Ordinal))
        {
            return false;
        }

        if (command.ExpiresAt is { } declaredExpiry && declaredExpiry != current.ExpiresAt)
        {
            return false;
        }

        if (command.GrantedPermissions is not null &&
            !SameOrdinalPermissionSet(command.GrantedPermissions, current.ServiceGrant?.GrantedPermissions))
        {
            return false;
        }

        return true;
    }

    private static bool SameOrdinalPermissionSet(IReadOnlyList<string> supplied, IReadOnlyList<string>? currentPermissions)
    {
        if (currentPermissions is null || supplied.Count != currentPermissions.Count)
        {
            return false;
        }

        HashSet<string> suppliedSet = new(supplied, StringComparer.Ordinal);
        HashSet<string> currentSet = new(currentPermissions, StringComparer.Ordinal);
        return suppliedSet.Count == supplied.Count &&
            currentSet.Count == currentPermissions.Count &&
            suppliedSet.SetEquals(currentSet);
    }

    private static bool ValidServiceGrant(GrantChatBotAuthority command, string tenantId)
    {
        if (command.ActorClass == "human") { return command.ServiceGrant is null && command.Authority != "service-grant"; }
        if (command.Authority != "service-grant") { return command.ServiceGrant is null; }
        ServiceClientGrant? grant = command.ServiceGrant;
        if (grant is null || grant.GrantId != command.GrantId || grant.TenantId != tenantId ||
            grant.ServiceClientId != command.ResourceId || grant.SurfaceOrigin != command.Origin ||
            grant.ExpiresAt != command.ExpiresAt || grant.IsRevoked ||
            grant.Scopes is not { Count: > 0 } || !grant.Scopes.All(IsSafeGrantToken) ||
            grant.AllowedCommandNames is null || !grant.AllowedCommandNames.All(IsSafeGrantToken) ||
            grant.AllowedQueryNames is null || !grant.AllowedQueryNames.All(IsSafeGrantToken) ||
            !(grant.AllowedCommandNames.Contains(command.Operation, StringComparer.Ordinal) ||
              grant.AllowedQueryNames.Contains(command.Operation, StringComparer.Ordinal)) ||
            (grant.MailboxPatternRef is not null && !IsSafeGrantToken(grant.MailboxPatternRef)) ||
            (grant.GrantedPermissions is not null && !grant.GrantedPermissions.All(IsSafeGrantToken)) ||
            grant.RotationGeneration is < 1 ||
            (grant.PredecessorGrantId is not null && (!IsSafeGrantToken(grant.PredecessorGrantId) || grant.PredecessorGrantId == command.GrantId)) ||
            (grant.KeyFingerprint is not null && !IsSafeGrantToken(grant.KeyFingerprint)) ||
            (grant.InitiatorActorId is not null && !IsSafeGrantToken(grant.InitiatorActorId)) ||
            (grant.ApproverActorId is not null && !IsSafeGrantToken(grant.ApproverActorId)) ||
            (grant.PolicySnapshotId is not null && !IsSafeGrantToken(grant.PolicySnapshotId)))
        {
            return false;
        }

        if (grant.ClientClass == ServiceClientClass.MailboxIngestion)
        {
            return string.Equals(command.ActorClass, "service", StringComparison.Ordinal) &&
                command.Origin == ChatBotSurfaceOrigin.Mailbox &&
                grant.SurfaceOrigin == ChatBotSurfaceOrigin.Mailbox &&
                string.Equals(command.Operation, nameof(CaptureMailboxMessageIntake), StringComparison.Ordinal) &&
                grant.AllowedCommandNames.Count == 1 &&
                string.Equals(grant.AllowedCommandNames[0], nameof(CaptureMailboxMessageIntake), StringComparison.Ordinal) &&
                grant.AllowedQueryNames.Count == 0 &&
                grant.DelegatedUserId is null &&
                IsSafeGrantToken(grant.MailboxPatternRef) &&
                MailboxIngestionClientPermissions.IsExactRequiredSet(grant.GrantedPermissions) &&
                (command.PolicySnapshotId is null || grant.PolicySnapshotId is null ||
                 string.Equals(command.PolicySnapshotId, grant.PolicySnapshotId, StringComparison.Ordinal));
        }

        return true;
    }

    /// <summary>
    /// Records a governed note. Fine-grained (aggregate-altitude) idempotency: recording a second note
    /// against an already-recorded aggregate yields a structured rejection rather than a duplicate event,
    /// so a repeated submission resolves to exactly one durable effect.
    /// </summary>
    /// <param name="command">The governed note command.</param>
    /// <param name="state">The replayed aggregate state, or <see langword="null"/> for a new aggregate.</param>
    /// <returns>A success result carrying the recorded-note event, or a structured rejection.</returns>
    public static DomainResult Handle(RecordGovernedNote command, GovernedOperationState? state)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (state is { IsRecorded: true })
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new GovernedNoteAlreadyRecordedRejection(command.NoteId),
            });
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new GovernedNoteRecorded(command.NoteId),
        });
    }

    /// <summary>Refuses unsupported policy persistence without emitting a success event or changing state.</summary>
    public static DomainResult Handle(SubmitEscalationPolicyChange command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        return RejectTenantPolicyChange(command.EscalationPolicyChangeId, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable,
            command.SourceVersion, command.CorrelationId);
    }

    /// <summary>Refuses unsupported policy persistence without emitting a success event or changing state.</summary>
    public static DomainResult Handle(SubmitMailboxConfigurationChange command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        return RejectTenantPolicyChange(command.ConfigurationChangeId, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable,
            command.SourceVersion, command.CorrelationId);
    }

    /// <summary>Refuses unsupported policy persistence without emitting a success event or changing state.</summary>
    public static DomainResult Handle(SubmitRetentionConfigurationChange command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        return RejectTenantPolicyChange(command.RetentionChangeId, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable,
            command.SourceVersion, command.CorrelationId);
    }

    /// <summary>Refuses unsupported policy persistence without emitting a success event or changing state.</summary>
    public static DomainResult Handle(SubmitDataClassInventoryChange command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        return RejectTenantPolicyChange(command.InventoryChangeId, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable,
            command.SourceVersion, command.CorrelationId);
    }

    public static DomainResult Handle(SubmitTenantPolicyChange command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (IsAssociationPolicyChange(command, envelope.AggregateId))
        {
            return RejectTenantPolicyChange(command.PolicyChangeId, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable,
                command.SourceVersion, command.CorrelationId);
        }

        if (!IsValidTenantPolicyChange(command) ||
            (envelope.AggregateId == ReviewQueueDisclosurePolicy.StreamId || command.PolicyChangeId == ReviewQueueDisclosurePolicy.StreamId ||
                command.ChangedKnobIds.Contains(TenantPolicyKnobIds.ReviewQueueMinimum, StringComparer.Ordinal)) &&
            (command.ChangedKnobIds is not [TenantPolicyKnobIds.ReviewQueueMinimum] || command.PolicyChangeId != ReviewQueueDisclosurePolicy.StreamId ||
                envelope.AggregateId != ReviewQueueDisclosurePolicy.StreamId))
        {
            return RejectTenantPolicyChange(command.PolicyChangeId, "invalid_tenant_policy_change", command.SourceVersion, command.CorrelationId);
        }

        if (command.PolicyChangeId == ReviewQueueDisclosurePolicy.StreamId && state?.TenantPolicySnapshots.Values
            .Where(v => v.PolicyChangeId == command.PolicyChangeId).MaxBy(v => v.SourceVersion) is { } active &&
            (command.SourcePolicySnapshotId != active.ActivatedPolicySnapshotId || command.SourceVersion != active.SourceVersion))
        { return RejectTenantPolicyChange(command.PolicyChangeId, "tenant_policy_stale_source", command.SourceVersion, command.CorrelationId); }

        if (state?.TenantPolicyPendingApprovals.ContainsKey(command.PolicyChangeId) == true ||
            state?.TenantPolicySnapshots.ContainsKey(command.ProposedPolicySnapshotId) == true)
        {
            return DomainResult.NoOp();
        }

        bool requiresApproval = command.ChangedKnobIds.Any(TenantPolicySchema.IsSensitive);
        long nextVersion = command.SourceVersion + 1;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (requiresApproval)
        {
            return DomainResult.Success(new IEventPayload[]
            {
                new TenantPolicyChangePendingApproval(
                    command.PolicyChangeId,
                    envelope.TenantId,
                    command.SourcePolicySnapshotId,
                    command.ProposedPolicySnapshotId,
                    command.ChangedKnobIds,
                    command.ChangeSet,
                    envelope.UserId,
                    command.RequesterRef,
                    command.ReasonCode,
                    command.OldValueFingerprint,
                    command.NewValueFingerprint,
                    now,
                    nextVersion,
                    command.CorrelationId),
            });
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new TenantPolicySnapshotActivated(
                command.PolicyChangeId,
                envelope.TenantId,
                command.SourcePolicySnapshotId,
                command.ProposedPolicySnapshotId,
                command.ChangedKnobIds,
                command.ChangeSet,
                TenantPolicyApprovalStatus.NotRequired,
                command.RequesterRef,
                null,
                command.ReasonCode,
                now,
                nextVersion,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveTenantPolicyChange command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (IsAssociationPolicyApproval(command, state, envelope.AggregateId))
        {
            return RejectTenantPolicyChange(command.PolicyChangeId, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable,
                command.SourceVersion, command.CorrelationId);
        }

        if (!IsValidTenantPolicyApproval(command))
        {
            return RejectTenantPolicyChange(command.PolicyChangeId, "invalid_tenant_policy_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.TenantPolicyPendingApprovals.TryGetValue(command.PolicyChangeId, out TenantPolicyChangePendingApproval? pending))
        {
            return RejectTenantPolicyChange(command.PolicyChangeId, "tenant_policy_change_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.ProposedPolicySnapshotId, command.PendingPolicySnapshotId, StringComparison.Ordinal) ||
            !EquivalentMetadata(pending.ChangedKnobIds, command.ChangedKnobIds) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectTenantPolicyChange(command.PolicyChangeId, "tenant_policy_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new TenantPolicySnapshotActivated(
                command.PolicyChangeId,
                envelope.TenantId,
                pending.SourcePolicySnapshotId,
                command.ActivatedPolicySnapshotId,
                command.ChangedKnobIds,
                pending.ChangeSet,
                TenantPolicyApprovalStatus.Approved,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitNotificationRoutingChange command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidNotificationRoutingChange(command))
        {
            return RejectNotificationRoutingChange(
                command.RoutingChangeId,
                "invalid_notification_routing_change",
                command.SourceVersion,
                command.CorrelationId);
        }

        if (state?.NotificationRoutingSnapshots.ContainsKey(command.ProposedRoutingSnapshotId) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new NotificationRoutingSnapshotActivated(
                command.RoutingChangeId,
                envelope.TenantId,
                command.SourceRoutingSnapshotId,
                command.ProposedRoutingSnapshotId,
                command.ChangeSet,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.OldRoutingFingerprint,
                command.NewRoutingFingerprint,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitMailboxSourceDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidMailboxSourceDisable(command))
        {
            return RejectMailboxSourceDisable(command.DisableChangeId, "invalid_mailbox_source_disable", command.SourceVersion, command.CorrelationId);
        }

        if (state?.MailboxSourceDisablePendingApprovals.ContainsKey(command.DisableChangeId) == true ||
            state?.DisabledMailboxSources.ContainsKey(command.MailboxSourceRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new MailboxSourceDisablePendingApproval(
                command.DisableChangeId,
                envelope.TenantId,
                command.MailboxSourceRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                MailboxSourceControlState.Active,
                MailboxSourceControlState.Disabled,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveMailboxSourceDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidMailboxSourceDisableApproval(command))
        {
            return RejectMailboxSourceDisable(command.DisableChangeId, "invalid_mailbox_source_disable_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.MailboxSourceDisablePendingApprovals.TryGetValue(command.DisableChangeId, out MailboxSourceDisablePendingApproval? pending))
        {
            return RejectMailboxSourceDisable(command.DisableChangeId, "mailbox_source_disable_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.MailboxSourceRef, command.MailboxSourceRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectMailboxSourceDisable(command.DisableChangeId, "mailbox_source_disable_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new MailboxSourceDisabled(
                command.DisableChangeId,
                envelope.TenantId,
                pending.MailboxSourceRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                MailboxSourceControlState.Active,
                MailboxSourceControlState.Disabled,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitServiceClientDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidServiceClientDisable(command))
        {
            return RejectServiceClientDisable(command.DisableChangeId, "invalid_service_client_disable", command.SourceVersion, command.CorrelationId);
        }

        if (state?.ServiceClientDisablePendingApprovals.ContainsKey(command.DisableChangeId) == true ||
            state?.DisabledServiceClients.ContainsKey(command.ServiceClientRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new ServiceClientDisablePendingApproval(
                command.DisableChangeId,
                envelope.TenantId,
                command.ServiceClientRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                ServiceClientControlState.Active,
                ServiceClientControlState.Disabled,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveServiceClientDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidServiceClientDisableApproval(command))
        {
            return RejectServiceClientDisable(command.DisableChangeId, "invalid_service_client_disable_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.ServiceClientDisablePendingApprovals.TryGetValue(command.DisableChangeId, out ServiceClientDisablePendingApproval? pending))
        {
            return RejectServiceClientDisable(command.DisableChangeId, "service_client_disable_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.ServiceClientRef, command.ServiceClientRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectServiceClientDisable(command.DisableChangeId, "service_client_disable_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new ServiceClientDisabled(
                command.DisableChangeId,
                envelope.TenantId,
                pending.ServiceClientRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                ServiceClientControlState.Active,
                ServiceClientControlState.Disabled,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitAiActorDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidAiActorDisable(command))
        {
            return RejectAiActorDisable(command.DisableChangeId, "invalid_ai_actor_disable", command.SourceVersion, command.CorrelationId);
        }

        if (state?.AiActorDisablePendingApprovals.ContainsKey(command.DisableChangeId) == true ||
            state?.DisabledAiActors.ContainsKey(command.AiActorRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new AiActorDisablePendingApproval(
                command.DisableChangeId,
                envelope.TenantId,
                command.AiActorRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                AiActorControlState.Active,
                AiActorControlState.Disabled,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveAiActorDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidAiActorDisableApproval(command))
        {
            return RejectAiActorDisable(command.DisableChangeId, "invalid_ai_actor_disable_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.AiActorDisablePendingApprovals.TryGetValue(command.DisableChangeId, out AiActorDisablePendingApproval? pending))
        {
            return RejectAiActorDisable(command.DisableChangeId, "ai_actor_disable_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.AiActorRef, command.AiActorRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectAiActorDisable(command.DisableChangeId, "ai_actor_disable_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new AiActorDisabled(
                command.DisableChangeId,
                envelope.TenantId,
                pending.AiActorRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                AiActorControlState.Active,
                AiActorControlState.Disabled,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitCommandCapabilityDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidCommandCapabilityDisable(command))
        {
            return RejectCommandCapabilityDisable(command.DisableChangeId, "invalid_command_capability_disable", command.SourceVersion, command.CorrelationId);
        }

        if (state?.CommandCapabilityDisablePendingApprovals.ContainsKey(command.DisableChangeId) == true ||
            state?.DisabledCommandCapabilities.ContainsKey(command.CommandCapabilityRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new CommandCapabilityDisablePendingApproval(
                command.DisableChangeId,
                envelope.TenantId,
                command.CommandCapabilityRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                CommandCapabilityControlState.Active,
                CommandCapabilityControlState.Disabled,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveCommandCapabilityDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidCommandCapabilityDisableApproval(command))
        {
            return RejectCommandCapabilityDisable(command.DisableChangeId, "invalid_command_capability_disable_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.CommandCapabilityDisablePendingApprovals.TryGetValue(command.DisableChangeId, out CommandCapabilityDisablePendingApproval? pending))
        {
            return RejectCommandCapabilityDisable(command.DisableChangeId, "command_capability_disable_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.CommandCapabilityRef, command.CommandCapabilityRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectCommandCapabilityDisable(command.DisableChangeId, "command_capability_disable_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new CommandCapabilityDisabled(
                command.DisableChangeId,
                envelope.TenantId,
                pending.CommandCapabilityRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                CommandCapabilityControlState.Active,
                CommandCapabilityControlState.Disabled,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitOutboundChannelDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidOutboundChannelDisable(command))
        {
            return RejectOutboundChannelDisable(command.DisableChangeId, "invalid_outbound_channel_disable", command.SourceVersion, command.CorrelationId);
        }

        if (state?.OutboundChannelDisablePendingApprovals.ContainsKey(command.DisableChangeId) == true ||
            state?.DisabledOutboundChannels.ContainsKey(command.OutboundChannelRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new OutboundChannelDisablePendingApproval(
                command.DisableChangeId,
                envelope.TenantId,
                command.OutboundChannelRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                OutboundChannelControlState.Active,
                OutboundChannelControlState.Disabled,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveOutboundChannelDisable command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidOutboundChannelDisableApproval(command))
        {
            return RejectOutboundChannelDisable(command.DisableChangeId, "invalid_outbound_channel_disable_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.OutboundChannelDisablePendingApprovals.TryGetValue(command.DisableChangeId, out OutboundChannelDisablePendingApproval? pending))
        {
            return RejectOutboundChannelDisable(command.DisableChangeId, "outbound_channel_disable_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.OutboundChannelRef, command.OutboundChannelRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectOutboundChannelDisable(command.DisableChangeId, "outbound_channel_disable_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new OutboundChannelDisabled(
                command.DisableChangeId,
                envelope.TenantId,
                pending.OutboundChannelRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                OutboundChannelControlState.Active,
                OutboundChannelControlState.Disabled,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitOutboundChannelQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidOutboundChannelQuarantine(command))
        {
            return RejectOutboundChannelQuarantine(command.QuarantineChangeId, "invalid_outbound_channel_quarantine", command.SourceVersion, command.CorrelationId);
        }

        if (state?.OutboundChannelQuarantinePendingApprovals.ContainsKey(command.QuarantineChangeId) == true ||
            state?.QuarantinedOutboundChannels.ContainsKey(command.OutboundChannelRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new OutboundChannelQuarantinePendingApproval(
                command.QuarantineChangeId,
                envelope.TenantId,
                command.OutboundChannelRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                OutboundChannelControlState.Active,
                OutboundChannelControlState.Quarantined,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveOutboundChannelQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidOutboundChannelQuarantineApproval(command))
        {
            return RejectOutboundChannelQuarantine(command.QuarantineChangeId, "invalid_outbound_channel_quarantine_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.OutboundChannelQuarantinePendingApprovals.TryGetValue(command.QuarantineChangeId, out OutboundChannelQuarantinePendingApproval? pending))
        {
            return RejectOutboundChannelQuarantine(command.QuarantineChangeId, "outbound_channel_quarantine_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.OutboundChannelRef, command.OutboundChannelRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectOutboundChannelQuarantine(command.QuarantineChangeId, "outbound_channel_quarantine_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new OutboundChannelQuarantined(
                command.QuarantineChangeId,
                envelope.TenantId,
                pending.OutboundChannelRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                OutboundChannelControlState.Active,
                OutboundChannelControlState.Quarantined,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitCommandCapabilityQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidCommandCapabilityQuarantine(command))
        {
            return RejectCommandCapabilityQuarantine(command.QuarantineChangeId, "invalid_command_capability_quarantine", command.SourceVersion, command.CorrelationId);
        }

        if (state?.CommandCapabilityQuarantinePendingApprovals.ContainsKey(command.QuarantineChangeId) == true ||
            state?.QuarantinedCommandCapabilities.ContainsKey(command.CommandCapabilityRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new CommandCapabilityQuarantinePendingApproval(
                command.QuarantineChangeId,
                envelope.TenantId,
                command.CommandCapabilityRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                CommandCapabilityControlState.Active,
                CommandCapabilityControlState.Quarantined,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveCommandCapabilityQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidCommandCapabilityQuarantineApproval(command))
        {
            return RejectCommandCapabilityQuarantine(command.QuarantineChangeId, "invalid_command_capability_quarantine_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.CommandCapabilityQuarantinePendingApprovals.TryGetValue(command.QuarantineChangeId, out CommandCapabilityQuarantinePendingApproval? pending))
        {
            return RejectCommandCapabilityQuarantine(command.QuarantineChangeId, "command_capability_quarantine_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.CommandCapabilityRef, command.CommandCapabilityRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectCommandCapabilityQuarantine(command.QuarantineChangeId, "command_capability_quarantine_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new CommandCapabilityQuarantined(
                command.QuarantineChangeId,
                envelope.TenantId,
                pending.CommandCapabilityRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                CommandCapabilityControlState.Active,
                CommandCapabilityControlState.Quarantined,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitAiActorQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidAiActorQuarantine(command))
        {
            return RejectAiActorQuarantine(command.QuarantineChangeId, "invalid_ai_actor_quarantine", command.SourceVersion, command.CorrelationId);
        }

        if (state?.AiActorQuarantinePendingApprovals.ContainsKey(command.QuarantineChangeId) == true ||
            state?.QuarantinedAiActors.ContainsKey(command.AiActorRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new AiActorQuarantinePendingApproval(
                command.QuarantineChangeId,
                envelope.TenantId,
                command.AiActorRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                AiActorControlState.Active,
                AiActorControlState.Quarantined,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveAiActorQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidAiActorQuarantineApproval(command))
        {
            return RejectAiActorQuarantine(command.QuarantineChangeId, "invalid_ai_actor_quarantine_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.AiActorQuarantinePendingApprovals.TryGetValue(command.QuarantineChangeId, out AiActorQuarantinePendingApproval? pending))
        {
            return RejectAiActorQuarantine(command.QuarantineChangeId, "ai_actor_quarantine_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.AiActorRef, command.AiActorRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectAiActorQuarantine(command.QuarantineChangeId, "ai_actor_quarantine_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new AiActorQuarantined(
                command.QuarantineChangeId,
                envelope.TenantId,
                pending.AiActorRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                AiActorControlState.Active,
                AiActorControlState.Quarantined,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitServiceClientQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidServiceClientQuarantine(command))
        {
            return RejectServiceClientQuarantine(command.QuarantineChangeId, "invalid_service_client_quarantine", command.SourceVersion, command.CorrelationId);
        }

        if (state?.ServiceClientQuarantinePendingApprovals.ContainsKey(command.QuarantineChangeId) == true ||
            state?.QuarantinedServiceClients.ContainsKey(command.ServiceClientRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new ServiceClientQuarantinePendingApproval(
                command.QuarantineChangeId,
                envelope.TenantId,
                command.ServiceClientRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                ServiceClientControlState.Active,
                ServiceClientControlState.Quarantined,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveServiceClientQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidServiceClientQuarantineApproval(command))
        {
            return RejectServiceClientQuarantine(command.QuarantineChangeId, "invalid_service_client_quarantine_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.ServiceClientQuarantinePendingApprovals.TryGetValue(command.QuarantineChangeId, out ServiceClientQuarantinePendingApproval? pending))
        {
            return RejectServiceClientQuarantine(command.QuarantineChangeId, "service_client_quarantine_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.ServiceClientRef, command.ServiceClientRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectServiceClientQuarantine(command.QuarantineChangeId, "service_client_quarantine_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new ServiceClientQuarantined(
                command.QuarantineChangeId,
                envelope.TenantId,
                pending.ServiceClientRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                ServiceClientControlState.Active,
                ServiceClientControlState.Quarantined,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitMailboxSourceQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidMailboxSourceQuarantine(command))
        {
            return RejectMailboxSourceQuarantine(command.QuarantineChangeId, "invalid_mailbox_source_quarantine", command.SourceVersion, command.CorrelationId);
        }

        if (state?.MailboxSourceQuarantinePendingApprovals.ContainsKey(command.QuarantineChangeId) == true ||
            state?.QuarantinedMailboxSources.ContainsKey(command.MailboxSourceRef) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new MailboxSourceQuarantinePendingApproval(
                command.QuarantineChangeId,
                envelope.TenantId,
                command.MailboxSourceRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                MailboxSourceControlState.Active,
                MailboxSourceControlState.Quarantined,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ApproveMailboxSourceQuarantine command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidMailboxSourceQuarantineApproval(command))
        {
            return RejectMailboxSourceQuarantine(command.QuarantineChangeId, "invalid_mailbox_source_quarantine_approval", command.SourceVersion, command.CorrelationId);
        }

        if (state is null ||
            !state.MailboxSourceQuarantinePendingApprovals.TryGetValue(command.QuarantineChangeId, out MailboxSourceQuarantinePendingApproval? pending))
        {
            return RejectMailboxSourceQuarantine(command.QuarantineChangeId, "mailbox_source_quarantine_unavailable", command.SourceVersion, command.CorrelationId);
        }

        if (pending.SourceVersion != command.SourceVersion ||
            !string.Equals(pending.MailboxSourceRef, command.MailboxSourceRef, StringComparison.Ordinal) ||
            !string.Equals(pending.ReasonCode, command.ReasonCode, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterRef, command.ApproverRef, StringComparison.Ordinal) ||
            string.Equals(pending.RequesterActorId, envelope.UserId, StringComparison.Ordinal))
        {
            return RejectMailboxSourceQuarantine(command.QuarantineChangeId, "mailbox_source_quarantine_approval_scope_invalid", pending.SourceVersion, command.CorrelationId);
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new MailboxSourceQuarantined(
                command.QuarantineChangeId,
                envelope.TenantId,
                pending.MailboxSourceRef,
                pending.RequesterRef,
                command.ApproverRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                MailboxSourceControlState.Active,
                MailboxSourceControlState.Quarantined,
                DateTimeOffset.UtcNow,
                pending.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitMailboxSourceRateLimit command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidMailboxSourceRateLimit(command))
        {
            return RejectMailboxSourceRateLimit(command.RateLimitChangeId, "invalid_mailbox_source_rate_limit", command.SourceVersion, command.CorrelationId);
        }

        // Defense-in-depth: the gateway already bounds the budget, but reject out-of-bounds here too — never raise the cap.
        if (!new MailboxRateLimitBounds(command.NewBudget).IsWithinBounds)
        {
            return RejectMailboxSourceRateLimit(command.RateLimitChangeId, "mailbox_source_rate_limit_out_of_bounds", command.SourceVersion, command.CorrelationId);
        }

        // Idempotency: a re-submit that yields the identical budget for the source is a NoOp (single durable effect).
        if (state?.MailboxSourceRateLimits.TryGetValue(command.MailboxSourceRef, out MailboxSourceRateLimitConfigured? existing) == true &&
            existing.NewBudget == command.NewBudget &&
            existing.Window == command.Window)
        {
            return DomainResult.NoOp();
        }

        // Single-actor direct activation (mirror the non-sensitive tenant-policy knob path) — no pending-approval event.
        return DomainResult.Success(new IEventPayload[]
        {
            new MailboxSourceRateLimitConfigured(
                command.RateLimitChangeId,
                envelope.TenantId,
                command.MailboxSourceRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                command.OldBudget,
                command.NewBudget,
                command.Window,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitServiceClientRateLimit command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidServiceClientRateLimit(command))
        {
            return RejectServiceClientRateLimit(command.RateLimitChangeId, "invalid_service_client_rate_limit", command.SourceVersion, command.CorrelationId);
        }

        // Defense-in-depth: the gateway already bounds the budget, but reject out-of-bounds here too — never raise the cap.
        if (!new ServiceClientRateLimitBounds(command.NewBudget).IsWithinBounds)
        {
            return RejectServiceClientRateLimit(command.RateLimitChangeId, "service_client_rate_limit_out_of_bounds", command.SourceVersion, command.CorrelationId);
        }

        // Idempotency: a re-submit that yields the identical budget for the client is a NoOp (single durable effect).
        if (state?.ServiceClientRateLimits.TryGetValue(command.ServiceClientRef, out ServiceClientRateLimitConfigured? existing) == true &&
            existing.NewBudget == command.NewBudget &&
            existing.Window == command.Window)
        {
            return DomainResult.NoOp();
        }

        // Single-actor direct activation (mirror the non-sensitive tenant-policy knob path) — no pending-approval event.
        return DomainResult.Success(new IEventPayload[]
        {
            new ServiceClientRateLimitConfigured(
                command.RateLimitChangeId,
                envelope.TenantId,
                command.ServiceClientRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                command.OldBudget,
                command.NewBudget,
                command.Window,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitAiActorRateLimit command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidAiActorRateLimit(command))
        {
            return RejectAiActorRateLimit(command.RateLimitChangeId, "invalid_ai_actor_rate_limit", command.SourceVersion, command.CorrelationId);
        }

        // Defense-in-depth: the gateway already bounds the budget, but reject out-of-bounds here too — never raise the cap.
        if (!new AiActorRateLimitBounds(command.NewBudget).IsWithinBounds)
        {
            return RejectAiActorRateLimit(command.RateLimitChangeId, "ai_actor_rate_limit_out_of_bounds", command.SourceVersion, command.CorrelationId);
        }

        // Idempotency: a re-submit that yields the identical budget for the AI actor is a NoOp (single durable effect).
        if (state?.AiActorRateLimits.TryGetValue(command.AiActorRef, out AiActorRateLimitConfigured? existing) == true &&
            existing.NewBudget == command.NewBudget &&
            existing.Window == command.Window)
        {
            return DomainResult.NoOp();
        }

        // Single-actor direct activation (mirror the service-client rate-limit path) — no pending-approval event.
        return DomainResult.Success(new IEventPayload[]
        {
            new AiActorRateLimitConfigured(
                command.RateLimitChangeId,
                envelope.TenantId,
                command.AiActorRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                command.OldBudget,
                command.NewBudget,
                command.Window,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitCommandCapabilityRateLimit command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidCommandCapabilityRateLimit(command))
        {
            return RejectCommandCapabilityRateLimit(command.RateLimitChangeId, "invalid_command_capability_rate_limit", command.SourceVersion, command.CorrelationId);
        }

        // Defense-in-depth: the gateway already bounds the budget, but reject out-of-bounds here too — never raise the cap.
        if (!new CommandCapabilityRateLimitBounds(command.NewBudget).IsWithinBounds)
        {
            return RejectCommandCapabilityRateLimit(command.RateLimitChangeId, "command_capability_rate_limit_out_of_bounds", command.SourceVersion, command.CorrelationId);
        }

        // Idempotency: a re-submit that yields the identical budget for the command type is a NoOp (single durable effect).
        if (state?.CommandCapabilityRateLimits.TryGetValue(command.CommandCapabilityRef, out CommandCapabilityRateLimitConfigured? existing) == true &&
            existing.NewBudget == command.NewBudget &&
            existing.Window == command.Window)
        {
            return DomainResult.NoOp();
        }

        // Single-actor direct activation (mirror the AI-actor rate-limit path) — no pending-approval event.
        return DomainResult.Success(new IEventPayload[]
        {
            new CommandCapabilityRateLimitConfigured(
                command.RateLimitChangeId,
                envelope.TenantId,
                command.CommandCapabilityRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                command.OldBudget,
                command.NewBudget,
                command.Window,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(SubmitOutboundChannelRateLimit command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidOutboundChannelRateLimit(command))
        {
            return RejectOutboundChannelRateLimit(command.RateLimitChangeId, "invalid_outbound_channel_rate_limit", command.SourceVersion, command.CorrelationId);
        }

        // Defense-in-depth: the gateway already bounds the budget, but reject out-of-bounds here too — never raise the cap.
        if (!new OutboundChannelRateLimitBounds(command.NewBudget).IsWithinBounds)
        {
            return RejectOutboundChannelRateLimit(command.RateLimitChangeId, "outbound_channel_rate_limit_out_of_bounds", command.SourceVersion, command.CorrelationId);
        }

        // Idempotency: a re-submit that yields the identical budget for the channel is a NoOp (single durable effect).
        if (state?.OutboundChannelRateLimits.TryGetValue(command.OutboundChannelRef, out OutboundChannelRateLimitConfigured? existing) == true &&
            existing.NewBudget == command.NewBudget &&
            existing.Window == command.Window)
        {
            return DomainResult.NoOp();
        }

        // Single-actor direct activation (mirror the command-capability rate-limit path) — no pending-approval event.
        return DomainResult.Success(new IEventPayload[]
        {
            new OutboundChannelRateLimitConfigured(
                command.RateLimitChangeId,
                envelope.TenantId,
                command.OutboundChannelRef,
                envelope.UserId,
                command.RequesterRef,
                command.ReasonCode,
                command.PolicySnapshotId,
                command.OldBudget,
                command.NewBudget,
                command.Window,
                DateTimeOffset.UtcNow,
                command.SourceVersion + 1,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(CreateOutboundDraft command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidOutboundDraft(command))
        {
            return RejectOutboundDraft(command, ChatBotDisabledActionReasons.PolicyBlocked);
        }

        if (state?.OutboundDrafts.TryGetValue(command.DraftId, out OutboundDraftCreated? existing) == true)
        {
            return IsEquivalentOutboundDraft(command, existing)
                ? DomainResult.NoOp()
                : RejectOutboundDraft(command, "idempotency_conflict_outbound_draft_creation");
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new OutboundDraftCreated(
                command.DraftId,
                command.ProjectId,
                command.RequesterId,
                command.SourceActorId,
                command.SourceConversationId,
                command.SourceMessageId,
                command.SourceConversationItemId,
                command.RecipientRefs,
                command.ContextRefs,
                command.PolicySnapshotId,
                command.CorrelationId,
                SenderAuthorityClass.DraftOnly,
                command.GovernedContent,
                DateTimeOffset.UtcNow,
                command.RedactionState,
                command.RetentionClass),
        });
    }

    public static DomainResult Handle(RequestOutboundSendApproval command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidOutboundApprovalRequest(command))
        {
            return RejectOutboundApprovalRequest(command, ChatBotDisabledActionReasons.PolicyBlocked);
        }

        if (state is null ||
            !state.OutboundDrafts.TryGetValue(command.DraftId, out OutboundDraftCreated? draft) ||
            !string.Equals(draft.ProjectId, command.ProjectId, StringComparison.Ordinal) ||
            !string.Equals(draft.RequesterId, command.RequesterId, StringComparison.Ordinal))
        {
            return RejectOutboundApprovalRequest(command, "outbound_draft_unavailable");
        }

        if (state.OutboundApprovalRequests.TryGetValue(command.ApprovalId, out OutboundApprovalRequested? existing))
        {
            return IsEquivalentOutboundApprovalRequest(command, existing)
                ? DomainResult.NoOp()
                : RejectOutboundApprovalRequest(command, "idempotency_conflict_outbound_approval_request");
        }

        long sourceVersion = command.ExpectedDraftSourceVersion + 1;
        return DomainResult.Success(new IEventPayload[]
        {
            new OutboundApprovalRequested(
                command.ApprovalId,
                command.DraftId,
                command.ProjectId,
                command.RequesterId,
                ActorType(envelope, "human"),
                command.SourceConversationId,
                command.SourceMessageId,
                command.SourceConversationItemId,
                command.RecipientRefs,
                command.ContextRefs,
                command.PolicySnapshotId,
                command.PolicySnapshotVisibility,
                command.CommandName,
                command.CommandAllowlistVersion,
                command.ContentSnapshot,
                command.SenderAuthorityClass,
                command.EvidenceFreshness,
                command.ExpectedPostStateRedactionState,
                command.ExpectedDraftSourceVersion,
                sourceVersion,
                DateTimeOffset.UtcNow,
                command.CorrelationId,
                command.RedactionState,
                command.RetentionClass,
                AuthorityResult: command.AuthorityResult),
        });
    }

    public static DomainResult Handle(DecideOutboundApproval command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidOutboundApprovalDecision(command))
        {
            return RejectOutboundApprovalDecision(command, "invalid_outbound_approval_decision_payload", null);
        }

        if (state is null ||
            !state.OutboundApprovalRequests.TryGetValue(command.ApprovalId, out OutboundApprovalRequested? request) ||
            !string.Equals(request.DraftId, command.DraftId, StringComparison.Ordinal) ||
            !string.Equals(request.ProjectId, command.ProjectId, StringComparison.Ordinal))
        {
            return RejectOutboundApprovalDecision(command, "outbound_approval_request_unavailable", command.ExpectedApprovalSourceVersion);
        }

        if (request.SourceVersion != command.ExpectedApprovalSourceVersion)
        {
            return RejectOutboundApprovalDecision(command, "outbound_approval_source_version_mismatch", request.SourceVersion);
        }

        if (state.OutboundApprovalDecisions.TryGetValue(command.ApprovalId, out OutboundApprovalDecisionRecorded? existing))
        {
            return existing.DecisionKind == command.Decision && string.Equals(existing.DecisionActorId, envelope.UserId, StringComparison.Ordinal)
                ? DomainResult.NoOp()
                : RejectOutboundApprovalDecision(command, "outbound_approval_already_decided", request.SourceVersion);
        }

        if (command.Decision is ApprovalDecisionKind.Approve &&
            request.EvidenceFreshness is ApprovalEvidenceFreshness.Expired)
        {
            return RejectOutboundApprovalDecision(command, ChatBotRefusalReasonCodes.EvidenceExpired, request.SourceVersion);
        }

        OutboundApprovalContentSnapshot contentSnapshot = command.Decision is ApprovalDecisionKind.Approve
            ? request.ContentSnapshot with
            {
                ApprovedContent = command.ApprovedContent ?? request.ContentSnapshot.ProposedContent,
                ApprovedContentRedactionState = "governed_content",
            }
            : request.ContentSnapshot;
        long decisionSourceVersion = request.SourceVersion + 1;
        string safeNextAction = command.Decision switch
        {
            ApprovalDecisionKind.Approve => "send-approved-outbound-draft",
            ApprovalDecisionKind.RequestRevision => "revise-outbound-draft",
            _ => "none",
        };

        return DomainResult.Success(new IEventPayload[]
        {
            new OutboundApprovalDecisionRecorded(
                command.ApprovalId,
                command.DraftId,
                command.ProjectId,
                command.Decision,
                envelope.UserId,
                ActorType(envelope, "human"),
                DateTimeOffset.UtcNow,
                command.ExpectedApprovalSourceVersion,
                "authorized",
                null,
                command.DecisionRationaleRedactionState,
                $"audit:{command.DecisionId}",
                "available",
                request.PolicySnapshotId,
                safeNextAction,
                contentSnapshot,
                decisionSourceVersion,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ExecuteApprovedOutboundDraft command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidOutboundSend(command))
        {
            return RejectOutboundSend(command, "invalid_outbound_send_payload", null, null);
        }

        string sendKey = OutboundSendKey(envelope.TenantId, command.DraftId, command.SendActorId);
        if (state?.OutboundSends.ContainsKey(sendKey) == true)
        {
            return RejectOutboundSend(
                command,
                "idempotency_conflict_outbound_send",
                command.ExpectedApprovalSourceVersion,
                command.ExpectedDraftSourceVersion);
        }

        if (state is null ||
            !state.OutboundDrafts.ContainsKey(command.DraftId) ||
            !state.OutboundApprovalRequests.TryGetValue(command.ApprovalId, out OutboundApprovalRequested? request) ||
            !state.OutboundApprovalDecisions.TryGetValue(command.ApprovalId, out OutboundApprovalDecisionRecorded? decision))
        {
            return RejectOutboundSend(command, ChatBotRefusalReasonCodes.ApprovalStateInvalid, command.ExpectedApprovalSourceVersion, command.ExpectedDraftSourceVersion);
        }

        string? approvalRejection = ValidateOutboundSendApproval(command, request, decision);
        if (approvalRejection is not null)
        {
            return RejectOutboundSend(command, approvalRejection, decision.SourceVersion, request.ExpectedDraftSourceVersion);
        }

        if (command.AuthorityResult is null ||
            command.AuthorityResult.DenialReason is not null ||
            !string.Equals(command.AuthorityResult.ApprovalRef, $"approval:{command.ApprovalId}", StringComparison.Ordinal) ||
            command.EvidenceFreshness is ApprovalEvidenceFreshness.Expired)
        {
            return RejectOutboundSend(command, command.AuthorityResult?.DenialReason ?? ChatBotDisabledActionReasons.PolicyBlocked, decision.SourceVersion, request.ExpectedDraftSourceVersion);
        }

        if (!string.Equals(command.AdapterMode, "approved", StringComparison.Ordinal))
        {
            return RejectOutboundSend(command, "adapter_not_approved_mode", decision.SourceVersion, request.ExpectedDraftSourceVersion);
        }

        // Story 7.24: a Disabled outbound channel short-circuits the dispatcher before the adapter call and marks the
        // send "blocked". Map that to the finite outbound_channel_disabled reason — distinct from
        // outbound_adapter_unavailable (the adapter-not-configured/unreachable case below) — reusing the same
        // RejectOutboundSend fail-closed rejected-send path so no external message is dispatched.
        if (string.Equals(command.AdapterStatus, "blocked", StringComparison.Ordinal))
        {
            return RejectOutboundSend(command, "outbound_channel_disabled", decision.SourceVersion, request.ExpectedDraftSourceVersion);
        }

        // Story 7.25: a Quarantined outbound channel short-circuits the dispatcher before the adapter call and marks the
        // send "quarantined" (a distinct non-"sent" token beside the disable "blocked" token). Map that to the finite
        // outbound_channel_quarantined reason — distinct from outbound_channel_disabled (same control family, different
        // control state) and outbound_adapter_unavailable (the adapter-not-configured/unreachable case below) — reusing
        // the same RejectOutboundSend fail-closed rejected-send path so no external message is dispatched.
        if (string.Equals(command.AdapterStatus, "quarantined", StringComparison.Ordinal))
        {
            return RejectOutboundSend(command, "outbound_channel_quarantined", decision.SourceVersion, request.ExpectedDraftSourceVersion);
        }

        // Story 7.26: a rate-limited outbound channel at budget short-circuits the dispatcher before the adapter call
        // and marks the send "rate-limited" (a distinct non-"sent" token beside the disable "blocked" / quarantine
        // "quarantined" tokens). Map that to the finite outbound_channel_rate_limited reason — distinct from
        // outbound_channel_disabled / outbound_channel_quarantined (terminal control states) and
        // outbound_adapter_unavailable (the adapter-not-configured/unreachable case below) — reusing the same
        // RejectOutboundSend fail-closed rejected-send path so no external message is dispatched while over budget.
        if (string.Equals(command.AdapterStatus, "rate-limited", StringComparison.Ordinal))
        {
            return RejectOutboundSend(command, "outbound_channel_rate_limited", decision.SourceVersion, request.ExpectedDraftSourceVersion);
        }

        if (!string.Equals(command.AdapterStatus, "sent", StringComparison.Ordinal))
        {
            return RejectOutboundSend(command, "outbound_adapter_unavailable", decision.SourceVersion, request.ExpectedDraftSourceVersion);
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        return DomainResult.Success(new IEventPayload[]
        {
            new OutboundSendStarted(
                command.SendId,
                sendKey,
                command.ApprovalId,
                command.DraftId,
                command.ProjectId,
                command.RequesterId,
                command.SendActorId,
                command.SenderAuthorityClass,
                command.AuthorityResult,
                command.AdapterMode,
                command.AdapterRef,
                command.ExpectedApprovalSourceVersion,
                command.ExpectedDraftSourceVersion,
                now,
                command.CorrelationId,
                command.RedactionState,
                command.RetentionClass),
            new OutboundSendSucceeded(
                command.SendId,
                sendKey,
                command.ApprovalId,
                command.DraftId,
                command.ProjectId,
                command.AdapterRef,
                now,
                $"audit:{command.SendId}",
                "available",
                command.CorrelationId,
                command.RedactionState,
                command.RetentionClass),
            new OutboundApprovalOutcomeRecorded(
                command.ApprovalId,
                command.DraftId,
                command.ProjectId,
                ApprovalStatus.Executed,
                "sent",
                now,
                $"audit:{command.SendId}",
                "available",
                null,
                null,
                command.ExpectedApprovalSourceVersion + 1,
                command.CorrelationId,
                command.RedactionState,
                command.RetentionClass),
        });
    }

    /// <summary>Captures a governed, write-once mailbox source record stamped with server UTC.</summary>
    public static DomainResult Handle(CaptureMailboxMessageIntake command, GovernedOperationState? state, CommandEnvelope envelope)
        => HandleCaptureMailboxMessageIntakeAt(command, state, envelope, new SystemClock());

    /// <summary>
    /// Captures a governed, write-once mailbox source record evaluated against an explicit <see cref="ISystemClock"/>,
    /// enforcing structural integrity, non-permissive authenticity policy, approved A6 data-class contract, and
    /// required consent/lawful-basis metadata without inferring any Project association.
    /// </summary>
    internal static DomainResult HandleCaptureMailboxMessageIntakeAt(
        CaptureMailboxMessageIntake command,
        GovernedOperationState? state,
        CommandEnvelope envelope,
        ISystemClock clock)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(clock);

        if (!MailboxMessageIntakeId.TryParse(command.IntakeId, out MailboxMessageIntakeId parsedId) ||
            !string.Equals(parsedId.Value, command.IntakeId, StringComparison.Ordinal) ||
            !string.Equals(parsedId.Value, envelope.AggregateId, StringComparison.Ordinal))
        {
            return Invalid(command.IntakeId, "invalid_intake_id");
        }

        if (state is { IsMailboxIntakeCaptured: true })
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new MailboxMessageIntakeAlreadyCapturedRejection(command.IntakeId),
            });
        }

        if (!Governance.Mailbox.MailboxIntakeStructuralValidator.IsStructurallyValid(command))
        {
            return Invalid(command.IntakeId, "missing_source_identity");
        }

        Governance.Mailbox.MailboxAuthenticityEvaluator authenticityEvaluator = new();
        Governance.Mailbox.MailboxAuthenticityDecision authenticityDecision = authenticityEvaluator.Evaluate(command);
        if (authenticityDecision.IsInvalidPolicy)
        {
            return Invalid(command.IntakeId, authenticityDecision.ReasonCode);
        }

        Governance.Mailbox.MailboxSourceDataClassContractEvaluator dataClassEvaluator = new();
        Governance.Mailbox.MailboxSourceDataClassContractDecision dataClassDecision = dataClassEvaluator.Evaluate(command);
        if (!dataClassDecision.IsApproved)
        {
            return Invalid(command.IntakeId, dataClassDecision.ReasonCode);
        }

        Governance.Mailbox.MailboxIntakeConsentEvaluator consentEvaluator = new();
        Governance.Mailbox.MailboxIntakeConsentDecision consentDecision = consentEvaluator.Evaluate(command);
        if (!consentDecision.IsSatisfied)
        {
            return Invalid(command.IntakeId, consentDecision.ReasonCode);
        }

        DateTimeOffset capturedAtUtc = clock.UtcNow.ToUniversalTime();

        return DomainResult.Success(new IEventPayload[]
        {
            new MailboxMessageIntakeCaptured(
                command.IntakeId,
                command.Source.ProviderMessageId,
                command.Source.InternetMessageId,
                command.Source.ConversationId,
                command.Source.ThreadId,
                command.Source.MailboxId,
                command.Source.Sender,
                command.Recipients,
                command.Source.ReceivedAt.ToUniversalTime(),
                command.Source.SentAt?.ToUniversalTime(),
                command.Source.CreatedAt?.ToUniversalTime(),
                command.Attachments,
                command.Source.SourceTimezone,
                command.Source.SourceContext,
                "m365-mailbox-intake",
                "mailbox-intake.kernel.v1",
                "metadata_only",
                dataClassDecision.EffectiveRetentionClassId!,
                command.Source.SourceSchemaVersion,
                command.Authenticity,
                command.Source.DelegatedSender,
                command.Source.ExternalSender,
                capturedAtUtc,
                command.Source.ProviderEventId,
                command.Source.ContentProvenance,
                command.ConsentBasis,
                command.DataClassContract,
                authenticityDecision.OutcomeState,
                authenticityDecision.ReviewReasonCodes,
                authenticityDecision.VerdictProvenance),
        });
    }

    /// <summary>Records a linked immutable mailbox intake retry attempt converging on the existing source identity.</summary>
    public static DomainResult Handle(RetryMailboxIntake command, GovernedOperationState? state, CommandEnvelope envelope)
        => HandleRetryMailboxIntakeAt(command, state, envelope, new SystemClock());

    /// <summary>
    /// Validates <see cref="RetryMailboxIntake"/> against Retry Profile v1, expected revision, ceiling,
    /// and source-identity convergence without creating a second source record or reporting uncommitted capture complete.
    /// </summary>
    internal static DomainResult HandleRetryMailboxIntakeAt(
        RetryMailboxIntake command,
        GovernedOperationState? state,
        CommandEnvelope envelope,
        ISystemClock clock)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(clock);

        if (!MailboxMessageIntakeId.TryParse(command.RetryIntakeId, out MailboxMessageIntakeId parsedRetryId) ||
            !string.Equals(parsedRetryId.Value, command.RetryIntakeId, StringComparison.Ordinal) ||
            !MailboxMessageIntakeId.TryParse(command.SourceIntakeId, out MailboxMessageIntakeId parsedSourceId) ||
            !string.Equals(parsedSourceId.Value, command.SourceIntakeId, StringComparison.Ordinal) ||
            string.Equals(command.RetryIntakeId, command.SourceIntakeId, StringComparison.Ordinal) ||
            !string.Equals(parsedSourceId.Value, envelope.AggregateId, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(command.MailboxId) ||
            string.IsNullOrWhiteSpace(command.ProviderMessageId) ||
            command.ExpectedRevision < 0)
        {
            return DomainResult.Rejection([new MailboxIntakeRetryInvalidRejection(command.RetryIntakeId, command.SourceIntakeId, "invalid_intake_retry_payload")]);
        }

        if (!string.Equals(command.RetryProfileVersion, Contracts.Recovery.RetryProfileCatalog.VersionV1, StringComparison.Ordinal))
        {
            return DomainResult.Rejection([new MailboxIntakeRetryInvalidRejection(command.RetryIntakeId, command.SourceIntakeId, "unapproved_retry_profile")]);
        }

        Contracts.Recovery.RetryProfileSpecification profile =
            Contracts.Recovery.RetryProfileCatalog.GetBaseline(Contracts.Enums.RecoveryOperationFamily.MailboxIntake);
        if (!profile.RetryableReasonCodes.Contains(command.FailureReasonCode))
        {
            return DomainResult.Rejection([new MailboxIntakeRetryInvalidRejection(command.RetryIntakeId, command.SourceIntakeId, "non_retryable_intake_failure")]);
        }

        if (state?.MailboxIntakeRetryIds.Contains(command.RetryIntakeId) == true)
        {
            return DomainResult.Rejection([new MailboxIntakeRetryInvalidRejection(command.RetryIntakeId, command.SourceIntakeId, "duplicate_intake_retry_attempt")]);
        }

        long currentRevision = state?.MailboxIntakeRevision ?? 0;
        if (command.ExpectedRevision != currentRevision)
        {
            return DomainResult.Rejection([new MailboxIntakeRetryInvalidRejection(command.RetryIntakeId, command.SourceIntakeId, "stale_intake_revision")]);
        }

        if (state is { IsMailboxIntakeCaptured: true })
        {
            return DomainResult.Rejection([new MailboxIntakeRetryInvalidRejection(command.RetryIntakeId, command.SourceIntakeId, "intake_already_captured")]);
        }

        if (state is { MailboxIntakeRetryCount: > 0 } &&
            (!string.Equals(state.MailboxIntakeRetryMailboxId, command.MailboxId, StringComparison.Ordinal) ||
             !string.Equals(state.MailboxIntakeRetryProviderMessageId, command.ProviderMessageId, StringComparison.Ordinal)))
        {
            return DomainResult.Rejection([new MailboxIntakeRetryInvalidRejection(command.RetryIntakeId, command.SourceIntakeId, "intake_source_identity_mismatch")]);
        }

        int priorRetries = state?.MailboxIntakeRetryCount ?? 0;
        if (priorRetries >= profile.MaxAutomaticRetries)
        {
            return DomainResult.Rejection([new MailboxIntakeRetryInvalidRejection(command.RetryIntakeId, command.SourceIntakeId, ChatBotMessageCodes.RetryExhausted)]);
        }

        DateTimeOffset nowUtc = clock.UtcNow.ToUniversalTime();
        int attemptNumber = priorRetries + 1;
        TimeSpan delay = Contracts.Recovery.RetryProfileCatalog.ComputeFullJitterBackoff(
            profile,
            envelope.TenantId,
            command.SourceIntakeId,
            attemptNumber);

        return DomainResult.Success(new IEventPayload[]
        {
            new MailboxIntakeRetryStarted(
                command.RetryIntakeId,
                command.SourceIntakeId,
                command.MailboxId,
                command.ProviderMessageId,
                command.FailureReasonCode,
                command.ExpectedRevision,
                attemptNumber,
                profile.MaxAutomaticRetries,
                profile.Version,
                nowUtc.Add(delay),
                profile.OwnerRole,
                nowUtc,
                envelope.CorrelationId),
        });
    }

    public static DomainResult Handle(RequestFailedWorkflowRetry command, GovernedOperationState? state)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!ChatBotIdentity.IsValidUlid(command.RetryId) ||
            !ChatBotIdentity.IsValidUlid(command.FailedEventId) ||
            string.IsNullOrWhiteSpace(command.FailedOperationClass) ||
            string.IsNullOrWhiteSpace(command.FailureReasonCode) ||
            command.ExpectedFailedSourceVersion <= 0)
        {
            return InvalidRetry(command.RetryId, "invalid_workflow_retry_payload");
        }

        if (state?.WorkflowRetryIds.Contains(command.RetryId) == true)
        {
            return InvalidRetry(command.RetryId, "workflow_retry_already_recorded");
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new WorkflowRetryRequested(
                command.RetryId,
                command.FailedEventId,
                command.FailedOperationClass,
                command.FailureReasonCode,
                command.ExpectedFailedSourceVersion,
                command.Rationale),
        });
    }

    public static DomainResult Handle(RecordProjectConversationMessage command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsSafeMetadataToken(envelope.TenantId) ||
            !IsSafeMetadataToken(command.ProjectId) ||
            !IsSafeMetadataToken(command.MessageId) ||
            !IsSafeMetadataToken(command.TextFingerprint) ||
            command.TextLength <= 0 ||
            command.TextLength > 8000 ||
            !IsSafeMetadataToken(command.Locale) ||
            command.ExpectedSourceVersion < 0 ||
            command.ExpectedSourceVersion == long.MaxValue ||
            !IsSafeMetadataToken(command.CorrelationId) ||
            !IsMetadataOnly(command.RedactionState, command.RetentionClass) ||
            !IsSafeMetadataToken(command.SchemaVersion))
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.MessageId, "invalid_project_conversation_message_payload"),
            });
        }

        if (state?.ProjectConversationMessageIds.Contains(command.MessageId) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new ProjectConversationMessageAppended(
                envelope.TenantId,
                command.ProjectId,
                command.MessageId,
                SafeRejectionToken(envelope.UserId),
                command.TextFingerprint,
                command.TextLength,
                command.Locale,
                DateTimeOffset.UtcNow,
                command.CorrelationId,
                command.RedactionState,
                command.RetentionClass,
                command.SchemaVersion,
                command.ExpectedSourceVersion + 1,
                "wait-for-projection"),
        });
    }

    public static DomainResult Handle(CancelAiResponseGeneration command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsSafeMetadataToken(envelope.TenantId) ||
            !IsSafeMetadataToken(command.ProjectId) ||
            !IsSafeMetadataToken(command.ConversationId) ||
            !IsSafeMetadataToken(command.ResponseId) ||
            !IsSafeMetadataToken(command.GenerationId) ||
            command.ExpectedSourceVersion <= 0 ||
            command.ExpectedSourceVersion == long.MaxValue ||
            !IsSafeMetadataToken(command.CorrelationId) ||
            !IsSafeMetadataToken(command.CancellationId) ||
            !IsMetadataOnly(command.RedactionState, "collaboration_input") ||
            !IsSafeMetadataToken(command.SchemaVersion))
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.CancellationId, "invalid_ai_response_cancellation_payload"),
            });
        }

        if (state?.AiResponseCancellationIds.Contains(command.CancellationId) == true)
        {
            return DomainResult.NoOp();
        }

        // AC3 requires cancellation to validate response/generation identity, active state and expected version BEFORE
        // mutation, and AC4 requires invalid targets to fail closed. Previously the handler checked only that each id
        // was a well-formed token, so a cancellation naming a response and generation that never existed was accepted
        // and projected as a governed "stopped" AI outcome.
        ActiveAiResponseGeneration? generation = state?.FindActiveAiResponseGeneration(command.ResponseId, command.GenerationId);
        if (generation is null)
        {
            // Unknown identity, or a generation that already reached a terminal outcome: nothing to stop.
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.CancellationId, "ai_response_generation_not_active"),
            });
        }

        if (!string.Equals(generation.ProjectId, command.ProjectId, StringComparison.Ordinal))
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.CancellationId, "ai_response_cancellation_project_mismatch"),
            });
        }

        if ((!string.Equals(generation.TenantId, "unavailable", StringComparison.Ordinal) &&
                !string.Equals(generation.TenantId, envelope.TenantId, StringComparison.Ordinal)) ||
            !string.Equals(generation.ConversationId, command.ConversationId, StringComparison.Ordinal))
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.CancellationId, "ai_response_cancellation_identity_mismatch"),
            });
        }

        if (!string.Equals(generation.Status, "active", StringComparison.Ordinal))
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.CancellationId, "ai_response_generation_not_active"),
            });
        }

        if (command.ExpectedSourceVersion != generation.StartedSourceVersion)
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.CancellationId, "ai_response_cancellation_stale_version"),
            });
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new AiResponseGenerationCancellationRequested(
                envelope.TenantId,
                command.ProjectId,
                command.ConversationId,
                command.ResponseId,
                command.GenerationId,
                SafeRejectionToken(envelope.UserId),
                command.ExpectedSourceVersion,
                command.CorrelationId,
                command.CancellationId,
                DateTimeOffset.UtcNow,
                command.RedactionState,
                command.SchemaVersion,
                command.ExpectedSourceVersion + 1,
                "wait-for-executor"),
        });
    }

    public static DomainResult Handle(CompleteAiResponseGenerationCancellation command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        ActiveAiResponseGeneration? generation = state?.FindActiveAiResponseGeneration(command.ResponseId, command.GenerationId);
        if (generation is null)
        {
            return DomainResult.NoOp();
        }

        if (!IsSafeMetadataToken(command.ProjectId) ||
            !IsSafeMetadataToken(command.ConversationId) ||
            !IsSafeMetadataToken(command.ResponseId) ||
            !IsSafeMetadataToken(command.GenerationId) ||
            !IsSafeMetadataToken(command.CancellationId) ||
            !IsSafeMetadataToken(command.CorrelationId) ||
            !IsSafeMetadataToken(command.CompletionId) ||
            !IsSafeMetadataToken(command.SchemaVersion) ||
            !IsSafeOptionalMetadataToken(command.FailureReasonCode) ||
            !string.Equals(generation.Status, "cancelling", StringComparison.Ordinal) ||
            !string.Equals(generation.TenantId, envelope.TenantId, StringComparison.Ordinal) ||
            !string.Equals(generation.ProjectId, command.ProjectId, StringComparison.Ordinal) ||
            !string.Equals(generation.ConversationId, command.ConversationId, StringComparison.Ordinal) ||
            !string.Equals(generation.CancellationId, command.CancellationId, StringComparison.Ordinal))
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.CompletionId, "invalid_ai_response_cancellation_completion"),
            });
        }

        IEventPayload outcome = command.Confirmed
            ? new AiResponseGenerationCancellationConfirmed(
                envelope.TenantId,
                command.ProjectId,
                command.ConversationId,
                command.ResponseId,
                command.GenerationId,
                command.CancellationId,
                command.CorrelationId,
                DateTimeOffset.UtcNow,
                "metadata_only",
                command.SchemaVersion,
                "none")
            : new AiResponseGenerationCancellationFailed(
                envelope.TenantId,
                command.ProjectId,
                command.ConversationId,
                command.ResponseId,
                command.GenerationId,
                command.CancellationId,
                command.CorrelationId,
                DateTimeOffset.UtcNow,
                command.FailureReasonCode ?? "cancellation_not_confirmed",
                "metadata_only",
                command.SchemaVersion,
                "retry-stop");
        return DomainResult.Success(new[] { outcome });
    }

    public static DomainResult Handle(CaptureTaskIntent command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (string.IsNullOrWhiteSpace(envelope.TenantId) ||
            string.IsNullOrWhiteSpace(command.ProjectId) ||
            string.IsNullOrWhiteSpace(command.SourceMessageId) ||
            string.IsNullOrWhiteSpace(command.RequesterPartyId) ||
            string.IsNullOrWhiteSpace(command.DetectedIntentSummary) ||
            command.DetectedIntentSummary.Length > DeterministicTaskIntentKernel.SummaryMaxLength ||
            command.SourceEvidenceOffsets is not { Count: > 0 } ||
            command.SourceEvidenceOffsets.Any(static evidence => string.IsNullOrWhiteSpace(evidence.EvidenceReference)) ||
            string.IsNullOrWhiteSpace(command.KernelVersion) ||
            double.IsNaN(command.ConfidenceScore) ||
            double.IsInfinity(command.ConfidenceScore) ||
            command.ConfidenceScore is < 0 or > 1 ||
            command.DetectedAt == default ||
            string.IsNullOrWhiteSpace(command.RedactionState) ||
            string.IsNullOrWhiteSpace(command.RetentionClass) ||
            command.SourceVersion <= 0 ||
            string.IsNullOrWhiteSpace(command.CorrelationId) ||
            string.IsNullOrWhiteSpace(command.SchemaVersion))
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.SourceMessageId, "invalid_task_intent_payload"),
            });
        }

        if (!command.CorrectedContextReady)
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.SourceMessageId, TaskIntentReasonCodes.StaleCorrectedContext),
            });
        }

        string taskIntentId = TaskIntentIdempotency.ComposeKey(
            envelope.TenantId,
            command.ProjectId,
            command.SourceMessageId,
            command.RequesterPartyId,
            command.KernelVersion,
            command.DetectedActionKind,
            command.SourceEvidenceOffsets);
        if (state?.TaskIntentIds.Contains(taskIntentId) == true)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new TaskIntentCaptured(new(
                taskIntentId,
                envelope.TenantId,
                command.ProjectId,
                command.SourceMessageId,
                command.RequesterPartyId,
                command.DetectedIntentSummary,
                command.DetectedActionKind,
                command.SourceEvidenceOffsets,
                command.KernelVersion,
                command.ConfidenceScore,
                command.DetectedAt.ToUniversalTime(),
                TaskIntentState.Captured,
                command.SchemaVersion,
                TaskIntentReasonCodes.Captured,
                "authorized-project-conversation",
                command.RedactionState,
                command.RetentionClass,
                command.SourceVersion,
                command.CorrelationId,
                command.PolicySnapshotId,
                ConversionReadinessBlocked: false,
                SafeNextAction: "review-task-intent")),
        });
    }

    public static DomainResult Handle(ProposeAIAction command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidTransitionIdentity(command.ProjectId, command.TaskIntentId, command.SourceMessageId, command.TransitionId, command.CorrelationId) ||
            string.IsNullOrWhiteSpace(command.RequesterId) ||
            string.IsNullOrWhiteSpace(command.IntendedCommandName) ||
            string.IsNullOrWhiteSpace(command.ActionKind) ||
            string.IsNullOrWhiteSpace(command.SchemaVersion) ||
            string.IsNullOrWhiteSpace(command.RedactionState) ||
            string.IsNullOrWhiteSpace(command.RetentionClass) ||
            command.ExpectedSourceVersion < 0 ||
            command.ExpectedSourceVersion == long.MaxValue ||
            command.EvidenceReferences is not { Count: > 0 } ||
            !AllSafeMetadataTokens(command.EvidenceReferences) ||
            command.AffectedResourceReferences is null ||
            !AllSafeMetadataTokens(command.AffectedResourceReferences) ||
            command.RecipientReferences is null ||
            !AllSafeMetadataTokens(command.RecipientReferences) ||
            !IsSafeOptionalMetadataToken(command.PolicySnapshotId) ||
            !IsSafeOptionalMetadataToken(command.SourceConversationItemId) ||
            !IsSafeOptionalMetadataMap(command.ProposalInputMetadata) ||
            !IsSafeClassification(command.RiskClassification, command))
        {
            return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, TaskIntentReasonCodes.InvalidMetadata, null, command.CorrelationId);
        }

        if (state?.TaskIntentTransitionIds.TryGetValue(command.TransitionId, out string? existingTaskIntentId) == true)
        {
            return string.Equals(existingTaskIntentId, command.TaskIntentId, StringComparison.Ordinal)
                ? DomainResult.NoOp()
                : RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, TaskIntentReasonCodes.IdempotencyConflict, command.ExpectedSourceVersion, command.CorrelationId);
        }

        // Version zero is a real observed baseline, but only for a project whose shared conversation aggregate has no
        // prior conversation/proposal state. Once anything is present, zero is stale and must fail closed.
        if (command.ExpectedSourceVersion == 0 &&
            state is not null &&
            (state.ProjectConversationMessageIds.Count > 0 ||
                state.TaskIntentIds.Count > 0 ||
                state.AiActionProposals.Count > 0 ||
                state.LowRiskAiExecutionIds.Count > 0))
        {
            return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, "stale_project_conversation_version", 0, command.CorrelationId);
        }

        List<IEventPayload> events = [];
        TaskIntentRecord? existingRecord = null;
        if (state is not null)
        {
            state.TaskIntents.TryGetValue(command.TaskIntentId, out existingRecord);
        }

        TaskIntentRecord record;
        if (existingRecord is null)
        {
            if (!TryCreateComposerOriginTaskIntent(command, envelope, out record))
            {
                return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, TaskIntentReasonCodes.MissingCapturedIntent, command.ExpectedSourceVersion, command.CorrelationId);
            }

            events.Add(new TaskIntentCaptured(record));
        }
        else
        {
            record = existingRecord;
        }

        string? rejection = ValidateCapturedRecord(envelope.TenantId, command.ProjectId, command.SourceMessageId, command.ExpectedSourceVersion, record);
        if (rejection is not null)
        {
            return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, rejection, record.SourceVersion, command.CorrelationId);
        }

        if (!string.Equals(command.RequesterId, record.RequesterPartyId, StringComparison.Ordinal))
        {
            return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, TaskIntentReasonCodes.InvalidMetadata, record.SourceVersion, command.CorrelationId);
        }

        DateTimeOffset decidedAt = DateTimeOffset.UtcNow;
        string proposalId = $"ai-proposal:{command.TaskIntentId}:{command.TransitionId}";
        string auditOperationId = $"audit:{command.TransitionId}";
        TaskIntentRecord transitioned = record with
        {
            State = TaskIntentState.Converted,
            ReasonCode = TaskIntentReasonCodes.Converted,
            SafeNextAction = "review-ai-action",
            ConvertedProposalId = proposalId,
            ReviewerActorId = envelope.UserId,
            DecidedAtUtc = decidedAt,
            AuditOperationId = auditOperationId,
            TransitionId = command.TransitionId,
            PolicySnapshotId = command.PolicySnapshotId ?? record.PolicySnapshotId,
            CorrelationId = command.CorrelationId,
        };
        AiActionProposalRecord proposal = new(
            proposalId,
            command.TaskIntentId,
            command.SourceMessageId,
            command.SourceConversationItemId,
            command.RequesterId,
            envelope.UserId,
            command.EvidenceReferences,
            command.IntendedCommandName,
            command.ActionKind,
            command.AffectedResourceReferences,
            command.RecipientReferences,
            command.PolicySnapshotId ?? record.PolicySnapshotId,
            command.ExpectedSourceVersion,
            command.CorrelationId,
            command.RedactionState,
            command.RetentionClass,
            command.SchemaVersion,
            "review-ai-action",
            command.ProposalInputMetadata,
            command.RiskClassification!.RiskClass,
            command.RiskClassification.RiskActionClasses,
            command.RiskClassification.ClassifierVersion,
            command.RiskClassification.InputTuple,
            command.RiskClassification.ReasonCode,
            command.RiskClassification.CommandAllowlistVersion,
            command.RiskClassification.CommandDefaultRisk,
            command.RiskClassification.RequesterAuthorityClass,
            command.RiskClassification.ProducedAtUtc,
            command.RiskClassification.IndeterminateReason,
            record.CorrectionLineageId,
            MetadataValue(command.ProposalInputMetadata, "associationId"),
            MetadataLong(command.ProposalInputMetadata, "evidenceSnapshotSourceVersion"),
            MetadataValue(command.ProposalInputMetadata, "contextPackageId"),
            MetadataValue(command.ProposalInputMetadata, "contextPackageVersion"));

        events.Add(new TaskIntentConvertedToAiActionProposal(transitioned, proposal, envelope.UserId, decidedAt, auditOperationId));
        if (RequiresApproval(proposal))
        {
            events.Add(ApprovalRequestedFromProposal(proposal, command.TaskIntentId, ActorType(envelope, "human"), decidedAt));
        }

        return DomainResult.Success(events);
    }

    public static DomainResult Handle(MarkAiActionProposalInvalidatedByCorrection command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsSafeMetadataToken(command.ProjectId) ||
            !IsSafeMetadataToken(command.ProposalId) ||
            !IsSafeOptionalMetadataToken(command.ApprovalId) ||
            !IsSafeMetadataToken(command.TaskIntentId) ||
            !IsSafeMetadataToken(command.SourceMessageId) ||
            !IsSafeOptionalMetadataToken(command.SourceConversationItemId) ||
            !IsSafeMetadataToken(command.RequesterId) ||
            !AssociationWorkflowId.TryParse(command.AssociationId, out _) ||
            !IsSafeMetadataToken(command.CorrectionId) ||
            !IsSafeMetadataToken(command.CorrectedEvidenceState) ||
            command.EvidenceSnapshotSourceVersion <= 0 ||
            !IsSafeMetadataToken(command.CorrelationId) ||
            !IsMetadataOnly(command.RedactionState, command.RetentionClass) ||
            !IsSafeMetadataToken(command.SchemaVersion))
        {
            return RejectProposalInvalidation(command, TaskIntentReasonCodes.InvalidMetadata, null);
        }

        if (state is null ||
            !state.AiActionProposals.TryGetValue(command.ProposalId, out AiActionProposalRecord? proposal) ||
            !string.Equals(proposal.TaskIntentId, command.TaskIntentId, StringComparison.Ordinal) ||
            !string.Equals(proposal.SourceMessageId, command.SourceMessageId, StringComparison.Ordinal) ||
            !string.Equals(proposal.SourceConversationItemId, command.SourceConversationItemId, StringComparison.Ordinal) ||
            !string.Equals(proposal.RequesterId, command.RequesterId, StringComparison.Ordinal) ||
            !string.Equals(ProjectIdFromResources(proposal.AffectedResourceReferences), command.ProjectId, StringComparison.Ordinal) ||
            !string.Equals(proposal.AssociationId, command.AssociationId, StringComparison.Ordinal) ||
            proposal.EvidenceSnapshotSourceVersion is null ||
            proposal.EvidenceSnapshotSourceVersion > command.EvidenceSnapshotSourceVersion)
        {
            return RejectProposalInvalidation(command, "proposal_unavailable", command.EvidenceSnapshotSourceVersion);
        }

        string? approvalId = command.ApprovalId ?? state.ApprovalRequests.Values
            .FirstOrDefault(request => string.Equals(request.ProposalId, command.ProposalId, StringComparison.Ordinal))
            ?.ApprovalId;
        if (!string.IsNullOrWhiteSpace(command.ApprovalId) &&
            (!state.ApprovalRequests.TryGetValue(command.ApprovalId, out AiActionApprovalRequested? approval) ||
                !string.Equals(approval.ProposalId, command.ProposalId, StringComparison.Ordinal)))
        {
            return RejectProposalInvalidation(command, "approval_request_unavailable", command.EvidenceSnapshotSourceVersion);
        }

        AiActionProposalInvalidatedByCorrection invalidated = new(
            command.ProposalId,
            approvalId,
            command.TaskIntentId,
            command.SourceMessageId,
            command.SourceConversationItemId,
            command.RequesterId,
            command.ProjectId,
            command.AssociationId,
            command.CorrectionId,
            command.CorrectedEvidenceState,
            command.EvidenceSnapshotSourceVersion,
            command.CorrelationId,
            command.RedactionState,
            command.RetentionClass,
            command.SchemaVersion);

        if (state.InvalidatedAiActionProposals.TryGetValue(command.ProposalId, out AiActionProposalInvalidatedByCorrection? existing))
        {
            return EquivalentInvalidation(existing, invalidated)
                ? DomainResult.NoOp()
                : RejectProposalInvalidation(command, ChatBotRefusalReasonCodes.CorrectedContextInvalidated, existing.EvidenceSnapshotSourceVersion);
        }

        return DomainResult.Success(new IEventPayload[] { invalidated });
    }

    public static DomainResult Handle(ExecuteLowRiskAIAssistance command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidTransitionIdentity(command.ProjectId, command.TaskIntentId, command.SourceMessageId, command.TransitionId, command.CorrelationId) ||
            string.IsNullOrWhiteSpace(command.ProposalId) ||
            string.IsNullOrWhiteSpace(command.RequesterId) ||
            string.IsNullOrWhiteSpace(command.ContextPackageId) ||
            string.IsNullOrWhiteSpace(command.ContextPackageVersion) ||
            string.IsNullOrWhiteSpace(command.ContextPackageRedactionState) ||
            string.IsNullOrWhiteSpace(command.RetentionClass) ||
            string.IsNullOrWhiteSpace(command.ProviderReuseSetting) ||
            string.IsNullOrWhiteSpace(command.ExecutionId) ||
            string.IsNullOrWhiteSpace(command.SchemaVersion) ||
            string.IsNullOrWhiteSpace(command.RedactionState) ||
            command.ExpectedProposalSourceVersion <= 0 ||
            command.ExpectedProposalSourceVersion == long.MaxValue ||
            command.SourceEvidenceReferences is not { Count: > 0 } ||
            !AllSafeMetadataTokens(command.SourceEvidenceReferences) ||
            command.AuthorizedContextReferences is null ||
            !AllSafeMetadataTokens(command.AuthorizedContextReferences) ||
            command.ExcludedContextReasons is null ||
            !AllSafeMetadataTokens(command.ExcludedContextReasons) ||
            !IsSafeOptionalMetadataToken(command.PolicySnapshotId) ||
            !IsSafeOptionalMetadataToken(command.SourceConversationItemId) ||
            !IsSafeExecutionClassification(command.RiskClassification) ||
            !IsSafeLowRiskAdmissionRecord(command.ExecutionRecord, command))
        {
            return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, TaskIntentReasonCodes.InvalidMetadata, null, command.CorrelationId);
        }

        if (state?.LowRiskAiExecutionIds.Contains(command.ExecutionId) == true)
        {
            return DomainResult.NoOp();
        }

        if (state?.InvalidatedAiActionProposals.ContainsKey(command.ProposalId) == true)
        {
            return RejectTransition(
                command.TaskIntentId,
                command.ProjectId,
                command.TransitionId,
                ChatBotRefusalReasonCodes.CorrectedContextInvalidated,
                command.ExpectedProposalSourceVersion,
                command.CorrelationId);
        }

        LowRiskAiAssistanceExecutionRecord? record = command.ExecutionRecord;
        if (record is not null)
        {
            AiActionApprovalRequested approval = ApprovalRequestedFromLowRiskRoute(command, envelope, record);
            return DomainResult.Success(new IEventPayload[]
            {
                new LowRiskAiAssistanceRoutedToApproval(
                    record,
                    command.ProjectId,
                    command.RequesterId,
                    command.SourceMessageId,
                    command.SourceConversationItemId,
                    command.AuthorizedContextReferences,
                    command.ExcludedContextReasons),
                approval,
            });
        }

        LowRiskAiAssistanceExecutionStarted started = new(
            command.ExecutionId,
            command.ProposalId,
            command.ProjectId,
            command.TaskIntentId,
            command.SourceMessageId,
            command.RequesterId,
            AssistanceKindToken(command.AssistanceKind),
            command.ContextPackageId,
            command.ContextPackageVersion,
            command.PolicySnapshotId ?? "unavailable",
            command.RiskClassification!.ReasonCode,
            command.ExpectedProposalSourceVersion,
            command.CorrelationId,
            DateTimeOffset.UtcNow,
            command.RedactionState,
            command.RetentionClass,
            command.SchemaVersion,
            envelope.TenantId,
            command.ProjectId,
            command.ContextPackageRedactionState,
            command.ProviderReuseSetting,
            command.SourceEvidenceReferences,
            command.AuthorizedContextReferences,
            command.ExcludedContextReasons,
            command.SourceConversationItemId,
            $"audit:{command.ExecutionId}",
            command with { ExecutionRecord = null });

        return DomainResult.Success(new IEventPayload[] { started });
    }

    public static DomainResult Handle(CompleteLowRiskAiAssistance command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(command.Execution);
        ArgumentNullException.ThrowIfNull(command.Record);

        ExecuteLowRiskAIAssistance execution = command.Execution;
        ActiveAiResponseGeneration? generation = state?.FindActiveAiResponseGeneration(execution.ProposalId, execution.ExecutionId);
        if (generation is null)
        {
            // A retry after any terminal winner is idempotent. It must never recreate a terminal row.
            return DomainResult.NoOp();
        }

        if (!IsSafeMetadataToken(command.ConversationId) ||
            !IsSafeMetadataToken(command.CompletionId) ||
            !IsSafeMetadataToken(command.SchemaVersion) ||
            !IsSafeExecutionRecord(command.Record, execution) ||
            !string.Equals(generation.TenantId, envelope.TenantId, StringComparison.Ordinal) ||
            !string.Equals(generation.ProjectId, execution.ProjectId, StringComparison.Ordinal) ||
            !string.Equals(generation.ConversationId, command.ConversationId, StringComparison.Ordinal) ||
            execution.ExpectedProposalSourceVersion <= 0 ||
            execution.ExpectedProposalSourceVersion == long.MaxValue ||
            !string.Equals(generation.CorrelationId, execution.CorrelationId, StringComparison.Ordinal) ||
            !string.Equals(generation.CorrelationId, command.Record.CorrelationId, StringComparison.Ordinal))
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.CompletionId, "invalid_low_risk_ai_completion"),
            });
        }

        if (state!.InvalidatedAiActionProposals.ContainsKey(execution.ProposalId) &&
            !IsCorrectionFailure(command.Record) &&
            !IsUntrustedInstructionFailure(command.Record))
        {
            return DomainResult.Rejection(new IRejectionEvent[]
            {
                new TaskIntentCaptureRejected(command.CompletionId, ChatBotRefusalReasonCodes.CorrectedContextInvalidated),
            });
        }

        if (string.Equals(command.Record.Outcome, "pending-approval", StringComparison.Ordinal))
        {
            AiActionApprovalRequested approval = ApprovalRequestedFromLowRiskRoute(execution, envelope, command.Record);
            return DomainResult.Success(new IEventPayload[]
            {
                new LowRiskAiAssistanceRoutedToApproval(
                    command.Record,
                    execution.ProjectId,
                    execution.RequesterId,
                    execution.SourceMessageId,
                    execution.SourceConversationItemId,
                    execution.AuthorizedContextReferences,
                    execution.ExcludedContextReasons),
                approval,
            });
        }

        IEventPayload completed = string.Equals(command.Record.Outcome, "success", StringComparison.Ordinal)
            ? new LowRiskAiAssistanceExecutionSucceeded(
                command.Record,
                execution.ProjectId,
                execution.RequesterId,
                execution.SourceMessageId,
                execution.SourceConversationItemId,
                execution.AuthorizedContextReferences,
                execution.ExcludedContextReasons)
            : new LowRiskAiAssistanceExecutionFailed(
                command.Record,
                execution.ProjectId,
                execution.RequesterId,
                execution.SourceMessageId,
                execution.SourceConversationItemId,
                execution.AuthorizedContextReferences,
                execution.ExcludedContextReasons);
        return DomainResult.Success(new[] { completed });
    }

    public static DomainResult Handle(DecideAiActionApproval command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (string.IsNullOrWhiteSpace(command.ProjectId) ||
            !IsSafeMetadataToken(command.ApprovalId) ||
            !IsSafeMetadataToken(command.ProposalId) ||
            !IsSafeMetadataToken(command.SourceMessageId) ||
            command.ExpectedApprovalSourceVersion <= 0 ||
            !IsSafeMetadataToken(command.CorrelationId) ||
            !IsSafeMetadataToken(command.DecisionId) ||
            !IsSafeMetadataToken(command.RationaleRedactionState) ||
            !IsSafeMetadataToken(command.SchemaVersion))
        {
            return RejectApprovalDecision(command.ApprovalId, command.ProposalId, "invalid_approval_decision_payload", null, command.CorrelationId);
        }

        if (state is null ||
            !state.ApprovalRequests.TryGetValue(command.ApprovalId, out AiActionApprovalRequested? request) ||
            !string.Equals(request.ProjectId, command.ProjectId, StringComparison.Ordinal) ||
            !string.Equals(request.ProposalId, command.ProposalId, StringComparison.Ordinal) ||
            !string.Equals(request.SourceMessageId, command.SourceMessageId, StringComparison.Ordinal))
        {
            return RejectApprovalDecision(command.ApprovalId, command.ProposalId, "approval_request_unavailable", command.ExpectedApprovalSourceVersion, command.CorrelationId);
        }

        if (request.SourceVersion != command.ExpectedApprovalSourceVersion)
        {
            return RejectApprovalDecision(command.ApprovalId, command.ProposalId, "approval_source_version_mismatch", request.SourceVersion, command.CorrelationId);
        }

        if (state.ApprovalDecisions.TryGetValue(command.ApprovalId, out AiActionApprovalDecisionRecorded? existing))
        {
            return existing.DecisionKind == command.Decision && string.Equals(existing.DecisionActorId, envelope.UserId, StringComparison.Ordinal)
                ? DomainResult.NoOp()
                : RejectApprovalDecision(command.ApprovalId, command.ProposalId, "approval_already_decided", request.SourceVersion, command.CorrelationId);
        }

        if (command.Decision is ApprovalDecisionKind.Approve &&
            state.InvalidatedAiActionProposals.ContainsKey(command.ProposalId))
        {
            return RejectApprovalDecision(
                command.ApprovalId,
                command.ProposalId,
                ChatBotRefusalReasonCodes.CorrectedContextInvalidated,
                request.SourceVersion,
                command.CorrelationId);
        }

        string? disabledReason = ApprovalDisabledReason(command.Decision, request);
        if (disabledReason is not null)
        {
            return RejectApprovalDecision(command.ApprovalId, command.ProposalId, disabledReason, request.SourceVersion, command.CorrelationId);
        }

        long decisionSourceVersion = request.SourceVersion + 1;
        string safeNextAction = command.Decision switch
        {
            ApprovalDecisionKind.Approve => "execute-approved-ai-action",
            ApprovalDecisionKind.RequestRevision => "revise-ai-action",
            _ => "none",
        };

        return DomainResult.Success(new IEventPayload[]
        {
            new AiActionApprovalDecisionRecorded(
                command.ApprovalId,
                command.ProjectId,
                command.ProposalId,
                command.SourceMessageId,
                command.Decision,
                envelope.UserId,
                ActorType(envelope, "human"),
                DateTimeOffset.UtcNow,
                command.ExpectedApprovalSourceVersion,
                "authorized",
                null,
                command.RationaleRedactionState,
                $"audit:{command.DecisionId}",
                "available",
                request.PolicySnapshotId,
                safeNextAction,
                decisionSourceVersion,
                command.CorrelationId),
        });
    }

    public static DomainResult Handle(ExecuteApprovedAIAction command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        ApprovedAiActionCommandAllowlist allowlist = new();
        if (!IsValidApprovedExecutionPayload(command) ||
            !allowlist.IsAllowed(command.CommandName, command.CommandAllowlistVersion))
        {
            return RejectApprovedAiExecution(command, ChatBotRefusalReasonCodes.CommandNotAllowlisted, null);
        }

        if (state?.ApprovedAiExecutions.TryGetValue(command.ExecutionId, out ApprovedAiActionExecutionStarted? existingExecution) == true)
        {
            return IsEquivalentApprovedExecution(command, existingExecution)
                ? DomainResult.NoOp()
                : RejectApprovedAiExecution(command, ChatBotRefusalReasonCodes.ApprovalStateInvalid, command.ExpectedApprovalSourceVersion);
        }

        if (!command.CorrectedContextReady || state?.InvalidatedAiActionProposals.ContainsKey(command.ProposalId) == true)
        {
            return RejectApprovedAiExecution(command, ChatBotRefusalReasonCodes.CorrectedContextInvalidated, command.ExpectedApprovalSourceVersion);
        }

        if (state is null ||
            !state.ApprovalRequests.TryGetValue(command.ApprovalId, out AiActionApprovalRequested? request) ||
            !state.ApprovalDecisions.TryGetValue(command.ApprovalId, out AiActionApprovalDecisionRecorded? decision))
        {
            return RejectApprovedAiExecution(command, ChatBotRefusalReasonCodes.ApprovalStateInvalid, command.ExpectedApprovalSourceVersion);
        }

        if (string.IsNullOrWhiteSpace(command.PolicySnapshotId) &&
            string.IsNullOrWhiteSpace(request.PolicySnapshotId))
        {
            return RejectApprovedAiExecution(command, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable, command.ExpectedApprovalSourceVersion);
        }

        string? approvalRejection = ValidateApprovedExecutionApproval(command, request, decision);
        if (approvalRejection is not null)
        {
            return RejectApprovedAiExecution(command, approvalRejection, decision.SourceVersion);
        }

        ApprovedAiActionExecutionRecord record = command.ExecutionRecord!;
        ApprovedAiActionExecutionStarted started = new(
            command.ExecutionId,
            command.ProposalId,
            command.ApprovalId,
            command.ProjectId,
            command.TaskIntentId,
            command.SourceMessageId,
            command.SourceConversationItemId,
            command.RequesterId,
            command.CommandName,
            command.CommandAllowlistVersion,
            command.ExpectedApprovalSourceVersion,
            command.ExpectedProposalSourceVersion,
            command.PolicySnapshotId ?? request.PolicySnapshotId,
            command.CorrelationId,
            DateTimeOffset.UtcNow,
            command.RedactionState,
            command.RetentionClass);

        IEventPayload completed = string.Equals(record.Outcome, "success", StringComparison.Ordinal)
            ? new ApprovedAiActionExecutionSucceeded(
                record,
                command.ProjectId,
                command.RequesterId,
                command.SourceMessageId,
                command.SourceConversationItemId)
            : new ApprovedAiActionExecutionFailed(
                record,
                command.ProjectId,
                command.RequesterId,
                command.SourceMessageId,
                command.SourceConversationItemId);

        return DomainResult.Success(new[]
        {
            started,
            completed,
        });
    }

    public static DomainResult Handle(MarkTaskIntentDisposition command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!IsValidTransitionIdentity(command.ProjectId, command.TaskIntentId, command.SourceMessageId, command.TransitionId, command.CorrelationId) ||
            command.ExpectedSourceVersion <= 0 ||
            command.EvidenceReferences is not { Count: > 0 } ||
            !AllSafeMetadataTokens(command.EvidenceReferences) ||
            !IsSafeOptionalMetadataToken(command.PolicySnapshotId) ||
            !IsSafeOptionalMetadataToken(command.PredecessorTaskIntentId) ||
            !IsSafeOptionalMetadataToken(command.ReasonCode) ||
            !TryDispositionState(command.Disposition, out TaskIntentState dispositionState))
        {
            return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, TaskIntentReasonCodes.InvalidMetadata, null, command.CorrelationId);
        }

        if (state?.TaskIntentTransitionIds.TryGetValue(command.TransitionId, out string? existingTaskIntentId) == true)
        {
            return string.Equals(existingTaskIntentId, command.TaskIntentId, StringComparison.Ordinal)
                ? DomainResult.NoOp()
                : RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, TaskIntentReasonCodes.IdempotencyConflict, command.ExpectedSourceVersion, command.CorrelationId);
        }

        if (state is null || !state.TaskIntents.TryGetValue(command.TaskIntentId, out TaskIntentRecord? record))
        {
            return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, TaskIntentReasonCodes.MissingCapturedIntent, command.ExpectedSourceVersion, command.CorrelationId);
        }

        string? rejection = ValidateCapturedRecord(envelope.TenantId, command.ProjectId, command.SourceMessageId, command.ExpectedSourceVersion, record);
        if (rejection is not null)
        {
            return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, rejection, record.SourceVersion, command.CorrelationId);
        }

        if (dispositionState is TaskIntentState.Duplicate && !IsValidDuplicatePredecessor(command, state, record.TenantId))
        {
            return RejectTransition(command.TaskIntentId, command.ProjectId, command.TransitionId, TaskIntentReasonCodes.DuplicatePredecessorInvalid, record.SourceVersion, command.CorrelationId);
        }

        DateTimeOffset decidedAt = DateTimeOffset.UtcNow;
        string auditOperationId = $"audit:{command.TransitionId}";
        string reasonCode = string.IsNullOrWhiteSpace(command.ReasonCode)
            ? TaskIntentReasonCodes.DispositionMarked
            : command.ReasonCode;
        TaskIntentRecord transitioned = record with
        {
            State = dispositionState,
            ReasonCode = reasonCode,
            SafeNextAction = "none",
            DuplicatePredecessorTaskIntentId = dispositionState is TaskIntentState.Duplicate ? command.PredecessorTaskIntentId : null,
            ReviewerActorId = envelope.UserId,
            DecidedAtUtc = decidedAt,
            AuditOperationId = auditOperationId,
            TransitionId = command.TransitionId,
            PolicySnapshotId = command.PolicySnapshotId ?? record.PolicySnapshotId,
            CorrelationId = command.CorrelationId,
        };

        return DomainResult.Success(new IEventPayload[]
        {
            new TaskIntentDispositionMarked(transitioned, command.Disposition, envelope.UserId, decidedAt, command.PredecessorTaskIntentId, auditOperationId),
        });
    }

    /// <summary>Appends one exact outcome per captured slot, or resolves an existing unresolved slot.</summary>
    public static DomainResult Handle(ResolveMailboxMessageParticipants command, GovernedOperationState? state, CommandEnvelope? envelope = null)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!ValidResolutionEnvelope(command.ResolutionId, command.IntakeId, command.ExpectedRevision, state, envelope) ||
            envelope is null || !ValidParticipantObservation(command.Observation, envelope) ||
            !ParticipantResolutionMetadata.Safe(command.SourceMailboxId) ||
            command.ResolutionKernelVersion != ParticipantResolutionMetadata.Kernel ||
            command.SourceParticipants is not { Count: > 0 and <= 101 } ||
            command.ResolvedParticipants is null || command.UnresolvedParticipants is null ||
            command.ResolvedParticipants.Count + command.UnresolvedParticipants.Count != command.SourceParticipants.Count)
        {
            return DomainResult.NoOp();
        }

        string workflow = command.ParticipantWorkflowId ?? command.ResolutionId;
        if (command.ExpectedRevision == 0)
        {
            if (command.SourceParticipantId is not null || command.ParticipantWorkflowId is not null ||
                command.SourceParticipants.Count(static slot => slot?.Role == "sender") != 1)
            {
                return DomainResult.NoOp();
            }
        }
        else if (command.SourceParticipantId is null || command.ParticipantWorkflowId is null ||
                 command.SourceParticipants.Count != 1 || command.ResolvedParticipants.Count != 1 ||
                 state?.FindParticipantSlot(workflow, command.SourceParticipantId) is not { Status: ParticipantResolutionStatus.Unresolved } previous ||
                 previous.ResolutionId != command.ResolutionId || previous.IntakeId != command.IntakeId ||
                 previous.SourceMailboxId != command.SourceMailboxId || previous.Observation is null ||
                 command.Observation!.CaptureFingerprint != previous.Observation.CaptureFingerprint ||
                 command.Observation.ObservedAt < previous.Observation.ObservedAt ||
                 command.SourceParticipants[0] is not { } target || target.SourceParticipantId != command.SourceParticipantId ||
                 target.EvidenceReference != previous.EvidenceReference || target.EvidenceFingerprint != previous.EvidenceFingerprint)
        {
            return DomainResult.NoOp();
        }

        Dictionary<string, MailboxParticipantSourceReference> remaining = new(StringComparer.Ordinal);
        foreach (MailboxParticipantSourceReference source in command.SourceParticipants)
        {
            if (source is null || !ValidParticipantSlot(source) || !remaining.TryAdd(source.SourceParticipantId, source))
            {
                return DomainResult.NoOp();
            }
        }

        List<IEventPayload> events = [];
        foreach (ResolvedMailboxParticipantReference resolved in command.ResolvedParticipants)
        {
            if (resolved is null || !ParticipantResolutionMetadata.Safe(resolved.SourceParticipantId) ||
                !remaining.Remove(resolved.SourceParticipantId, out MailboxParticipantSourceReference? slot) ||
                resolved.EvidenceReference != slot.EvidenceReference || resolved.EvidenceFingerprint != slot.EvidenceFingerprint ||
                resolved.Status != ParticipantResolutionStatus.Resolved || resolved.PartyTenantId != envelope.TenantId ||
                !ParticipantResolutionMetadata.PartyMatchesTenant(resolved.PartyId, envelope.TenantId) ||
                !ParticipantResolutionMetadata.Safe(resolved.PartyOwnerVersion) ||
                !ParticipantResolutionMetadata.Safe(resolved.PartyEvidenceRef) ||
                resolved.ParticipantType is not (MailboxPartyResolutionState.ResolvedInternal or MailboxPartyResolutionState.ResolvedExternal) ||
                command.Observation!.PolicySnapshot == "unavailable")
            {
                return DomainResult.NoOp();
            }

            string origin = SurfaceOrigin(envelope, "mailbox");
            events.Add(new MailboxParticipantResolved(command.ResolutionId, command.IntakeId, resolved.SourceParticipantId,
                resolved.PartyId, resolved.PartyTenantId, slot.EvidenceReference, slot.EvidenceFingerprint,
                command.SourceMailboxId, "m365-mailbox-intake", command.ResolutionKernelVersion, "metadata_only",
                "collaboration_input", checked(command.ExpectedRevision + events.Count + 1), "chatbot.participant-resolution-event.v2",
                workflow, command.Observation, resolved.ParticipantType, resolved.PartyOwnerVersion, resolved.PartyEvidenceRef,
                slot.Role, origin));
        }

        foreach (UnresolvedMailboxParticipantEvidence unresolved in command.UnresolvedParticipants)
        {
            if (unresolved is null || !ParticipantResolutionMetadata.Safe(unresolved.SourceParticipantId) ||
                !remaining.Remove(unresolved.SourceParticipantId, out MailboxParticipantSourceReference? slot) ||
                unresolved.EvidenceReference != slot.EvidenceReference || unresolved.EvidenceFingerprint != slot.EvidenceFingerprint ||
                !Enum.IsDefined(unresolved.Reason))
            {
                return DomainResult.NoOp();
            }

            string origin = SurfaceOrigin(envelope, "mailbox");
            events.Add(new MailboxParticipantUnresolved(command.ResolutionId, command.IntakeId, slot.SourceParticipantId,
                slot.EvidenceReference, slot.EvidenceFingerprint, unresolved.Reason,
                ParticipantResolutionMetadata.UnresolvedReviewActions, command.SourceMailboxId, "m365-mailbox-intake",
                command.ResolutionKernelVersion, "metadata_only", "collaboration_input",
                checked(command.ExpectedRevision + events.Count + 1), "chatbot.participant-resolution-event.v2",
                workflow, command.Observation, slot.Role, origin));
        }

        return remaining.Count == 0 ? DomainResult.Success(events) : DomainResult.NoOp();
    }

    /// <summary>Applies exactly the two terminal or quarantine dispositions from the participant matrix.</summary>
    public static DomainResult Handle(MarkParticipantResolutionDisposition command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        if (!ValidResolutionEnvelope(command.ResolutionId, command.IntakeId, command.ExpectedRevision, state, envelope) ||
            command.Disposition is not (ParticipantResolutionStatus.Rejected or ParticipantResolutionStatus.Quarantined) ||
            !Enum.IsDefined(command.Reason) || !ParticipantResolutionMetadata.ValidWorkflow(command.ParticipantWorkflowId) ||
            !ParticipantResolutionMetadata.Safe(command.SourceParticipantId) ||
            state?.FindParticipantSlot(command.ParticipantWorkflowId, command.SourceParticipantId) is not { Status: ParticipantResolutionStatus.Unresolved } previous ||
            previous.ResolutionId != command.ResolutionId || previous.IntakeId != command.IntakeId)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success([new ParticipantResolutionDispositioned(command.ResolutionId, command.IntakeId, previous.SourceMailboxId,
            previous.SourceParticipantId, previous.WorkflowId, command.Disposition, command.Reason, previous.EvidenceReference,
            previous.EvidenceFingerprint, envelope.UserId, MailboxAssociationContextFold.SafeCorrelation(envelope.CorrelationId),
            previous.SourceRole, SurfaceOrigin(envelope, "ui"))]);
    }

    /// <summary>Creates one new unresolved attempt from a quarantined predecessor with fresh owner evidence.</summary>
    public static DomainResult Handle(ResumeParticipantResolutionReview command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        if (!ValidResolutionEnvelope(command.ResolutionId, command.IntakeId, command.ExpectedRevision, state, envelope) ||
            !ParticipantResolutionMetadata.ValidWorkflow(command.ParticipantWorkflowId) ||
            !ParticipantResolutionMetadata.ValidWorkflow(command.SuccessorWorkflowId) ||
            !ParticipantResolutionMetadata.Safe(command.SourceParticipantId) ||
            state?.FindParticipantSlot(command.ParticipantWorkflowId, command.SourceParticipantId) is not { Status: ParticipantResolutionStatus.Quarantined } previous ||
            previous.ResolutionId != command.ResolutionId || previous.IntakeId != command.IntakeId || previous.SourceMailboxId != command.SourceMailboxId ||
            state.HasParticipantSuccessor(previous.WorkflowId, previous.SourceParticipantId) || state.HasParticipantWorkflow(command.SuccessorWorkflowId) ||
            previous.Observation is null || !ValidParticipantObservation(command.Observation, envelope) ||
            command.Observation!.PolicySnapshot == "unavailable" ||
            command.Observation.CaptureFingerprint != previous.Observation.CaptureFingerprint ||
            command.Observation.ObservedAt < previous.Observation.ObservedAt ||
            !ParticipantResolutionMetadata.Safe(command.FreshEvidenceRef) || command.FreshEvidenceRef == previous.FreshEvidenceRef)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success([new ParticipantResolutionResumed(command.ResolutionId, command.IntakeId, previous.SourceMailboxId,
            previous.SourceParticipantId, previous.WorkflowId, command.SuccessorWorkflowId, previous.EvidenceReference,
            previous.EvidenceFingerprint, command.Observation, command.FreshEvidenceRef!,
            SourceRole: previous.SourceRole, SurfaceOrigin: SurfaceOrigin(envelope, "ui"))]);
    }

    private static bool ValidResolutionEnvelope(string resolutionId, string intakeId, long revision, GovernedOperationState? state, CommandEnvelope? envelope)
        => envelope is not null && envelope.Domain == ChatBotEventStore.DomainName && envelope.AggregateId == resolutionId &&
            envelope.TenantId != "system" && ParticipantResolutionMetadata.Safe(envelope.UserId) &&
            ParticipantResolutionMetadata.ValidWorkflow(resolutionId) && MailboxMessageIntakeId.TryParse(intakeId, out var intake) &&
            intake.Value == intakeId && revision >= 0 && revision < long.MaxValue - 101 && revision == (state?.LastAppliedSourceVersion ?? 0);

    private static bool ValidParticipantObservation(ParticipantResolutionObservation? fact, CommandEnvelope envelope)
        => fact is not null && fact.ActorId == envelope.UserId && fact.ObservedAt != default && fact.ObservedAt.Offset == TimeSpan.Zero &&
            ParticipantResolutionMetadata.Safe(fact.PolicySnapshot) && ParticipantResolutionMetadata.Safe(fact.CaptureFingerprint) &&
            fact.CorrelationId == MailboxAssociationContextFold.SafeCorrelation(envelope.CorrelationId);

    private static bool ValidParticipantSlot(MailboxParticipantSourceReference slot)
        => slot is { Role: "sender" or "recipient", AddressEvidence: null, DisplayNameEvidence: null, SourceParticipantId.Length: 64,
            EvidenceFingerprint.Length: 64 } && slot.SourceParticipantId.All(char.IsAsciiHexDigit) &&
            slot.EvidenceFingerprint.All(char.IsAsciiHexDigit) && slot.EvidenceReference == $"mailbox-slot:{slot.SourceParticipantId}";

    public static DomainResult Handle(ScoreMailboxMessageAssociation command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!AssociationWorkflowId.TryParse(command.AssociationId, out _) ||
            !MailboxMessageIntakeId.TryParse(command.IntakeId, out _))
        {
            return InvalidAssociation(command.AssociationId, "invalid_association_identity");
        }

        if (command.PendingOperationId is null && state?.AssociationIds.Contains(command.AssociationId) == true)
        {
            return InvalidAssociation(command.AssociationId, "association_scoring_already_recorded");
        }

        if (command.DeterministicSignals is null ||
            command.Candidates is null ||
            command.Exclusions is null ||
            command.Result is null ||
            command.ThresholdPolicy is null ||
            !CorrectionLearnedSignalScorer.ValidEvaluations(command.Result.LearnedSignalEvaluations, command.Candidates, envelope.TenantId, command.ThresholdPolicy) ||
            (command.DeterministicSignals.Count == 0 &&
                command.Result.Outcome != AssociationScoringOutcome.FailedClosed &&
                !IsLearnedOnlyM1CandidatesGenerated(command)) ||
            string.IsNullOrWhiteSpace(command.SourceMailboxId) ||
            string.IsNullOrWhiteSpace(command.SourceConversationId) ||
            string.IsNullOrWhiteSpace(command.ScoringKernelVersion) ||
            !AssociationThresholdPolicyValidator.IsValid(command.ThresholdPolicy) ||
            !IsValidScore(command.Result.ConfidenceScore) ||
            !IsValidAuthenticity(command.Authenticity) ||
            !IsConsistentAssociationResult(command, envelope))
        {
            return InvalidAssociation(command.AssociationId, "invalid_association_scoring_payload");
        }

        if (command.Candidates.Any(candidate =>
            candidate is null || !AssociationScoringInput.IsTenantProject(candidate.ProjectId, envelope.TenantId) ||
            !IsValidScore(candidate.ConfidenceScore) ||
            candidate.Rank <= 0 ||
            candidate.ReasonCodes is null ||
            candidate.EvidenceRefs is null ||
            candidate.ConfidenceInputs is null))
        {
            return InvalidAssociation(command.AssociationId, "invalid_association_candidate");
        }

        if (IsAutoAssociatedButInvalid(command, command.Result))
        {
            return InvalidAssociation(command.AssociationId, "invalid_auto_association_scoring_payload");
        }

        if (command.Result.Outcome == AssociationScoringOutcome.FailedClosed && command.Candidates.Count != 0)
        {
            return InvalidAssociation(command.AssociationId, "invalid_fail_closed_association_scoring_payload");
        }

        if (RoutesToReview(command.Result) && !IsValidReviewTransition())
        {
            return InvalidAssociation(command.AssociationId, "invalid_association_lifecycle_transition");
        }

        AssociationRoutingAudit? audit = AssociationRoutingAudit.Read(command, envelope);
        if (audit is null || command.IntakeId == command.AssociationId ||
            command.Exclusions.Any(exclusion => exclusion is null ||
                !AssociationScoringInput.IsTenantProject(exclusion.ProjectId, envelope.TenantId) ||
                exclusion.State is AssociationExclusionState.Unauthorized or AssociationExclusionState.TenantMismatch) ||
            command.Result.Outcome == AssociationScoringOutcome.AutoAssociated && !MatchesVerifiedScore(command, audit))
        {
            return InvalidAssociation(command.AssociationId, "invalid_association_scoring_payload");
        }

        long current = state?.LastAppliedSourceVersion ?? 0;
        if (audit.ExpectedRevision != current || current == long.MaxValue)
        {
            return InvalidAssociation(command.AssociationId, "stale_evidence");
        }

        if (command.PendingOperationId is null
            ? !((current == 0 && state?.AssociationLifecycleState is null or LifecycleState.Received) ||
                (current == 1 && state is { IsReprocessedReceived: true, AssociationLifecycleState: LifecycleState.Received }))
            : state?.PendingAssociation is not { } pending || !audit.Completes(pending) ||
                state.AssociationLifecycleState != LifecycleState.NeedsReview || state.AssociationDecisionIds.Count != 0 ||
                state.AssociationDecisionSource is not { } prior || prior.SourceVersion != current ||
                prior.AssociationId != command.AssociationId || prior.TenantId != envelope.TenantId || prior.IntakeId != command.IntakeId ||
                prior.CorrelationId != envelope.CorrelationId ||
                pending.CaptureVersion > 0 && (prior.SourceMailboxId != command.SourceMailboxId ||
                    prior.SourceConversationId != command.SourceConversationId || prior.SourceThreadId != command.SourceThreadId))
        {
            return InvalidAssociation(command.AssociationId, "invalid_association_lifecycle_transition");
        }

        string tenantId = envelope.TenantId;
        AssociationScoringResult result = command.Result;
        return result.Outcome switch
        {
            AssociationScoringOutcome.AutoAssociated when IsValidAutoAssociation(command, result) =>
                DomainResult.Success(new IEventPayload[]
                {
                    new MailboxEmailAssociatedToProject(
                        command.AssociationId,
                        command.IntakeId,
                        tenantId,
                        command.Candidates[0].ProjectId,
                        command.Candidates[0].DisplayName,
                        command.SourceMailboxId,
                        command.SourceConversationId,
                        command.SourceThreadId,
                        command.Candidates[0].EvidenceRefs,
                        command.Candidates[0].ConfidenceInputs,
                        result.ConfidenceScore,
                        result.ThresholdBand,
                        result.ReasonCodes,
                        command.ThresholdPolicy.PolicyVersion,
                        result.KernelVersion,
                        result.DetectedAt.ToUniversalTime(),
                        result.RedactionState,
                        result.RetentionClass,
                        current + 1,
                        result.SchemaVersion,
                        envelope.CorrelationId,
                        envelope.UserId,
                        ActorType(envelope, "system"),
                        "associate",
                        SurfaceOrigin(envelope, "worker"),
                        result.DetectedAt.ToUniversalTime(),
                        result.ExternalSender,
                        result.StrictnessPolicy,
                        result.RoutingReason,
                        audit,
                        command.Exclusions)
                    {
                        LearnedSignalEvaluations = result.LearnedSignalEvaluations,
                        ActiveHighThreshold = command.ThresholdPolicy.THigh,
                    },
                }),
            AssociationScoringOutcome.FailedClosed =>
                DomainResult.Success(new IEventPayload[]
                {
                    new MailboxAssociationScoringFailedClosed(
                        command.AssociationId,
                        command.IntakeId,
                        tenantId,
                        command.SourceMailboxId,
                        command.SourceConversationId,
                        command.SourceThreadId,
                        command.Exclusions,
                        LifecycleState.NeedsReview,
                        result.ConfidenceScore,
                        result.ThresholdBand,
                        result.ReasonCodes,
                        command.ThresholdPolicy.PolicyVersion,
                        result.KernelVersion,
                        result.DetectedAt.ToUniversalTime(),
                        result.RedactionState,
                        result.RetentionClass,
                        current + 1,
                        result.SchemaVersion,
                        envelope.CorrelationId,
                        result.ExternalSender,
                        result.StrictnessPolicy,
                        result.RoutingReason,
                        audit)
                    {
                        LearnedSignalEvaluations = result.LearnedSignalEvaluations,
                    },
                }),
            _ =>
                DomainResult.Success(new IEventPayload[]
                {
                    new MailboxAssociationCandidatesGenerated(
                        command.AssociationId,
                        command.IntakeId,
                        tenantId,
                        command.SourceMailboxId,
                        command.SourceConversationId,
                        command.SourceThreadId,
                        command.Candidates,
                        command.Exclusions,
                        LifecycleState.NeedsReview,
                        result.ConfidenceScore,
                        result.ThresholdBand,
                        result.Outcome,
                        result.ReasonCodes,
                        command.ThresholdPolicy.PolicyVersion,
                        result.KernelVersion,
                        result.DetectedAt.ToUniversalTime(),
                        result.RedactionState,
                        result.RetentionClass,
                        current + 1,
                        result.SchemaVersion,
                        envelope.CorrelationId,
                        result.ExternalSender,
                        result.StrictnessPolicy,
                        result.RoutingReason,
                        audit,
                        command.ThresholdPolicy)
                    {
                        LearnedSignalEvaluations = result.LearnedSignalEvaluations,
                    },
                }),
        };
    }

    public static DomainResult Handle(SetAssociationConfidenceThresholds command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        return InvalidThreshold(command.PolicyId, ChatBotRefusalReasonCodes.PolicySnapshotUnavailable);
    }

    /// <summary>Validates AssociateEmailToProject against the canonical association fold.</summary>
    public static DomainResult Handle(AssociateEmailToProject command, GovernedOperationState? state, CommandEnvelope envelope)
        => Decide(AssociationDecisionInput.From(command), state, envelope);

    /// <summary>Validates RejectEmailProjectAssociation against the canonical association fold.</summary>
    public static DomainResult Handle(RejectEmailProjectAssociation command, GovernedOperationState? state, CommandEnvelope envelope)
        => Decide(AssociationDecisionInput.From(command), state, envelope);

    /// <summary>Validates DeferEmailProjectAssociation against the canonical association fold.</summary>
    public static DomainResult Handle(DeferEmailProjectAssociation command, GovernedOperationState? state, CommandEnvelope envelope)
        => Decide(AssociationDecisionInput.From(command), state, envelope);

    /// <summary>Validates MarkEmailAssociationNeedsReview against the canonical association fold.</summary>
    public static DomainResult Handle(MarkEmailAssociationNeedsReview command, GovernedOperationState? state, CommandEnvelope envelope)
        => Decide(AssociationDecisionInput.From(command), state, envelope);

    /// <summary>Validates MarkEmailAssociationFailed against the canonical association fold.</summary>
    public static DomainResult Handle(MarkEmailAssociationFailed command, GovernedOperationState? state, CommandEnvelope envelope)
        => Decide(AssociationDecisionInput.From(command), state, envelope);

    /// <summary>Validates ReprocessEmailAssociation on the declared new successor stream without reopening the closed predecessor.</summary>
    public static DomainResult Handle(ReprocessEmailAssociation command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (state?.AssociationLifecycleState is not null)
        {
            return InvalidAssociationDecision(command.SuccessorAssociationId, "association_already_reprocessed");
        }

        AssociationReprocessProof? proof = AssociationReprocessProof.Read(command, envelope);
        if (proof is null)
        {
            return InvalidAssociationDecision(command.SuccessorAssociationId, "stale_evidence");
        }

        return DomainResult.Success(new IEventPayload[]
        {
            new MailboxEmailAssociationReprocessed(
                command.SuccessorAssociationId,
                command.PredecessorAssociationId,
                command.PredecessorAssociationId,
                proof.PredecessorLifecycleState,
                proof.PredecessorRevision,
                proof.PredecessorDecisionEnvelopeId,
                proof.PredecessorDecisionSlotId,
                command.IntakeId,
                envelope.TenantId,
                envelope.UserId,
                proof.ActorType,
                proof.SourceMailboxId,
                proof.SourceConversationId,
                proof.SourceThreadId,
                proof.Reason,
                proof.ThresholdPolicyVersion,
                proof.DerivationKernelVersion,
                proof.DetectedAt,
                proof.CheckedAt,
                AssociationCandidateView.MailboxSourceProvenance,
                DeterministicAssociationScorer.MetadataOnlyRedactionState,
                DeterministicAssociationScorer.CollaborationRetentionClass,
                SourceVersion: 1,
                command.SchemaVersion,
                envelope.CorrelationId,
                proof.Origin,
                proof.SupersedesWorkflowLink,
                proof.SupersededByWorkflowLink,
                proof.CaptureDigest,
                proof.CaptureVersion,
                proof.PolicyDigest,
                proof),
        });
    }

    /// <summary>Validates ResumeEmailAssociationReview against the canonical association fold.</summary>
    public static DomainResult Handle(ResumeEmailAssociationReview command, GovernedOperationState? state, CommandEnvelope envelope)
        => Decide(AssociationDecisionInput.From(command), state, envelope);

    /// <summary>Validates SkipEmailAssociation against the canonical association fold.</summary>
    public static DomainResult Handle(SkipEmailAssociation command, GovernedOperationState? state, CommandEnvelope envelope)
        => Decide(AssociationDecisionInput.From(command), state, envelope);

    /// <summary>Validates AddWorkflowResolutionAnnotation against the canonical association fold.</summary>
    public static DomainResult Handle(AddWorkflowResolutionAnnotation command, GovernedOperationState? state, CommandEnvelope envelope)
        => Decide(AssociationDecisionInput.From(command), state, envelope);

    private static DomainResult Decide(AssociationDecisionInput input, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (!TrySanitizeDecisionNote(input.Note, out string? rationale))
        {
            return InvalidAssociationDecision(input.AssociationId, "invalid_decision_note");
        }

        AssociationDecisionAudit? audit = AssociationDecisionAudit.Read(input, state, envelope, out var source, out _, out var rescoredSnapshot);
        if (audit is not null && state is not null && (state.AssociationDecisionIds.Contains(audit.DecisionSlotId) ||
            state.DecisionHistory.ContainsKey(audit.EnvelopeId) || state.Annotations.Any(note => note.DecisionAudit.EnvelopeId == audit.EnvelopeId)))
        {
            return InvalidAssociationDecision(input.AssociationId, "association_already_decided");
        }

        if (audit is null || source is null || !MatchesDecision(input, state, source, envelope.TenantId, envelope.UserId, audit.CheckedAt) ||
            rescoredSnapshot is not null && rescoredSnapshot.Candidates.Any(c => !ValidCandidate(c, envelope.TenantId)))
        {
            return InvalidAssociationDecision(input.AssociationId, "stale_evidence");
        }

        long revision = audit.ExpectedRevision + 1;
        string actorType = ActorType(envelope);
        string origin = SurfaceOrigin(envelope);
        MailboxAssociationAnnotated Annotation(string target, long version)
            => new(input.AssociationId, input.IntakeId, envelope.TenantId, target, audit.NoteReference!, rationale,
                envelope.UserId, audit.CheckedAt, envelope.CorrelationId, source.RetentionClass, source.RedactionState, version, audit);
        if (input.Command is AddWorkflowResolutionAnnotation annotation)
        {
            return DomainResult.Success([Annotation(annotation.EnvelopeId, revision)]);
        }

        AssociationCandidate? selected = input.Command is AssociateEmailToProject confirm
            ? source.Candidates.Single(c => c.ProjectId == confirm.ProjectId) : null;
        // A rejection dismisses the original candidates without refreshing their directory signals.
        string freshness = input.Command is RejectEmailProjectAssociation ? "unavailable" : "fresh";
        AssociationCandidate[] snapshot = [.. (selected is null ? source.Candidates : [selected]).Select(candidate => candidate with
        {
            EvidenceRefs = [.. candidate.ConfidenceInputs.Select(item =>
            {
                string signal = DeterministicAssociationScorer.SignalClassWireToken(item.SignalClass);
                return new AssociationEvidenceReference(item.EvidenceReference, item.EvidenceFingerprint, signal,
                    signal, candidate.EvidenceRefs.Single(reference => reference.EvidenceReference == item.EvidenceReference)
                        .MatchedValueDisplayToken ?? item.EvidenceFingerprint, "available", source.RedactionState, freshness, item.Weight)
                {
                    RetentionClass = source.RetentionClass,
                };
            })],
        })];
        IReadOnlyList<AssociationCandidate> candidates = selected is not null ? [snapshot.Single() with { Rank = 1 }] :
            input.Command is ResumeEmailAssociationReview or RejectEmailProjectAssociation or DeferEmailProjectAssociation ? snapshot : [];
        IReadOnlyList<AssociationEvidenceReference> evidence = [.. snapshot.SelectMany(candidate => candidate.EvidenceRefs)];
        IEventPayload disposition = input.Command switch
        {
            AssociateEmailToProject => new MailboxEmailAssociationConfirmed(
                input.AssociationId, input.IntakeId, envelope.TenantId, envelope.UserId, actorType,
                source.SourceMailboxId, source.SourceConversationId, source.SourceThreadId, input.Kind!.Value,
                selected!.ProjectId, selected.DisplayName, [selected.ProjectId], evidence, selected.ConfidenceInputs,
                selected.ConfidenceScore, DeterministicAssociationScorer.BandFor(selected.ConfidenceScore, source.Thresholds!), selected.ReasonCodes,
                source.ThresholdPolicyVersion, source.DerivationKernelVersion, source.DetectedAt, audit.CheckedAt,
                AssociationCandidateView.MailboxSourceProvenance, source.RedactionState, source.RetentionClass,
                revision, input.Schema, envelope.CorrelationId, origin, null, source.RedactionState,
                source.ThresholdPolicyVersion, audit, candidates),
            RejectEmailProjectAssociation => new MailboxEmailAssociationRejected(
                input.AssociationId, input.IntakeId, envelope.TenantId, envelope.UserId, actorType,
                source.SourceMailboxId, source.SourceConversationId, source.SourceThreadId, input.Kind!.Value,
                [], evidence, source.ConfidenceScore, source.ThresholdBand, source.ReasonCodes,
                source.ThresholdPolicyVersion, source.DerivationKernelVersion, source.DetectedAt, audit.CheckedAt,
                AssociationCandidateView.MailboxSourceProvenance, source.RedactionState, source.RetentionClass,
                revision, input.Schema, envelope.CorrelationId, origin, null, source.RedactionState,
                source.ThresholdPolicyVersion, audit, candidates),
            DeferEmailProjectAssociation => new MailboxEmailAssociationDeferred(
                input.AssociationId, input.IntakeId, envelope.TenantId, envelope.UserId, actorType,
                source.SourceMailboxId, source.SourceConversationId, source.SourceThreadId, input.Kind!.Value,
                [], evidence, source.ConfidenceScore, source.ThresholdBand, source.ReasonCodes,
                source.ThresholdPolicyVersion, source.DerivationKernelVersion, source.DetectedAt, audit.CheckedAt,
                AssociationCandidateView.MailboxSourceProvenance, source.RedactionState, source.RetentionClass,
                revision, input.Schema, envelope.CorrelationId, origin, null, source.RedactionState,
                source.ThresholdPolicyVersion, audit, candidates),
            MarkEmailAssociationNeedsReview => new MailboxEmailAssociationMarkedNeedsReview(
                input.AssociationId, input.IntakeId, envelope.TenantId, envelope.UserId, actorType,
                source.SourceMailboxId, source.SourceConversationId, source.SourceThreadId, input.Kind!.Value,
                [], evidence, source.ConfidenceScore, source.ThresholdBand, source.ReasonCodes,
                source.ThresholdPolicyVersion, source.DerivationKernelVersion, source.DetectedAt, audit.CheckedAt,
                AssociationCandidateView.MailboxSourceProvenance, source.RedactionState, source.RetentionClass,
                revision, input.Schema, envelope.CorrelationId, origin, null, source.RedactionState,
                source.ThresholdPolicyVersion, audit, candidates),
            ResumeEmailAssociationReview => rescoredSnapshot is not null
                ? BuildRescoredResumeEvent(input, source, rescoredSnapshot, envelope, actorType, origin, revision, audit)
                : new MailboxEmailAssociationResumed(
                    input.AssociationId, input.IntakeId, envelope.TenantId, envelope.UserId, actorType,
                    source.SourceMailboxId, source.SourceConversationId, source.SourceThreadId, input.Kind!.Value,
                    [], evidence, source.ConfidenceScore, source.ThresholdBand, source.ReasonCodes,
                    source.ThresholdPolicyVersion, source.DerivationKernelVersion, source.DetectedAt, audit.CheckedAt,
                    AssociationCandidateView.MailboxSourceProvenance, source.RedactionState, source.RetentionClass,
                    revision, input.Schema, envelope.CorrelationId, origin, null, source.RedactionState,
                    source.ThresholdPolicyVersion, audit, candidates),
            MarkEmailAssociationFailed failed => new MailboxEmailAssociationFailed(
                input.AssociationId, input.IntakeId, envelope.TenantId, envelope.UserId, actorType,
                source.SourceMailboxId, source.SourceConversationId, source.SourceThreadId,
                failed.FailureReasonCode, failed.AttemptCount, failed.RetryProfileVersion,
                Contracts.Recovery.RetryProfileCatalog.GetBaseline(Contracts.Enums.RecoveryOperationFamily.AssociationEvaluation).OwnerRole,
                nameof(ReprocessEmailAssociation),
                source.ReasonCodes, source.ThresholdPolicyVersion, source.DerivationKernelVersion,
                source.DetectedAt, audit.CheckedAt, AssociationCandidateView.MailboxSourceProvenance,
                source.RedactionState, source.RetentionClass, revision, input.Schema,
                envelope.CorrelationId, origin, source.ThresholdPolicyVersion, audit),
            SkipEmailAssociation => new MailboxEmailAssociationSkipped(
                input.AssociationId, input.IntakeId, envelope.TenantId, envelope.UserId, actorType,
                source.SourceMailboxId, source.SourceConversationId, source.SourceThreadId, input.Kind!.Value,
                [], evidence, source.ConfidenceScore, source.ThresholdBand, source.ReasonCodes,
                source.ThresholdPolicyVersion, source.DerivationKernelVersion, source.DetectedAt, audit.CheckedAt,
                AssociationCandidateView.MailboxSourceProvenance, source.RedactionState, source.RetentionClass,
                revision, input.Schema, envelope.CorrelationId, origin, null, source.RedactionState,
                source.ThresholdPolicyVersion, audit, candidates, audit.SuccessorAssociationId),
            _ => throw new InvalidOperationException(),
        };
        return DomainResult.Success(rationale is null ? [disposition] : [disposition, Annotation(audit.EnvelopeId, revision + 1)]);
    }

    private static MailboxEmailAssociationResumed BuildRescoredResumeEvent(
        AssociationDecisionInput input,
        AssociationDecisionSourceSnapshot source,
        AssociationRescoredSnapshot rescored,
        CommandEnvelope envelope,
        string actorType,
        string origin,
        long revision,
        AssociationDecisionAudit audit)
    {
        AssociationCandidate[] normalizedCandidates = [.. rescored.Candidates.Select(candidate => candidate with
        {
            EvidenceRefs = [.. candidate.ConfidenceInputs.Select(item =>
            {
                string signal = DeterministicAssociationScorer.SignalClassWireToken(item.SignalClass);
                AssociationEvidenceReference? existing = candidate.EvidenceRefs
                    .FirstOrDefault(reference => string.Equals(reference.EvidenceReference, item.EvidenceReference, StringComparison.Ordinal));
                return new AssociationEvidenceReference(
                    item.EvidenceReference,
                    item.EvidenceFingerprint,
                    signal,
                    signal,
                    existing?.MatchedValueDisplayToken ?? item.EvidenceFingerprint,
                    "available",
                    source.RedactionState,
                    "fresh",
                    item.Weight)
                {
                    RetentionClass = source.RetentionClass,
                };
            })],
        })];
        IReadOnlyList<AssociationEvidenceReference> evidence = [.. normalizedCandidates.SelectMany(static c => c.EvidenceRefs)];
        return new MailboxEmailAssociationResumed(
            input.AssociationId,
            input.IntakeId,
            envelope.TenantId,
            envelope.UserId,
            actorType,
            source.SourceMailboxId,
            source.SourceConversationId,
            source.SourceThreadId,
            input.Kind!.Value,
            [],
            evidence,
            rescored.ConfidenceScore,
            rescored.ThresholdBand,
            rescored.ReasonCodes,
            rescored.ThresholdPolicyVersion,
            rescored.DerivationKernelVersion,
            source.DetectedAt,
            audit.CheckedAt,
            AssociationCandidateView.MailboxSourceProvenance,
            source.RedactionState,
            source.RetentionClass,
            revision,
            input.Schema,
            envelope.CorrelationId,
            origin,
            null,
            source.RedactionState,
            rescored.ThresholdPolicyVersion,
            audit,
            normalizedCandidates,
            RescoredOnResume: true,
            Exclusions: rescored.Exclusions,
            RescoredPolicyDigest: rescored.PolicyDigest,
            RescoredThresholds: rescored.Thresholds,
            RescoredRequiredEvidence: rescored.RequiredEvidence);
    }

    /// <summary>Pure revision, state, capture, and evidence checks shared by dispatch and owner reduction.</summary>
    internal static bool MatchesDecision(AssociationDecisionInput input, GovernedOperationState? state,
        AssociationDecisionSourceSnapshot source, string tenant, string actor, DateTimeOffset now)
    {
        if (!input.Valid(now) || !TrySanitizeDecisionNote(input.Note, out _) ||
            (state?.LastAppliedSourceVersion ?? 0) != input.Revision ||
            input.Slot != AssociationDecisionSlot.ForRound(input.AssociationId, input.Revision!.Value) ||
            state?.AssociationDecisionIds.Contains(input.Slot!) == true || state?.PendingAssociation is not null ||
            source.AssociationId != input.AssociationId || source.IntakeId != input.IntakeId ||
            source.TenantId != tenant || source.RedactionState != DeterministicAssociationScorer.MetadataOnlyRedactionState ||
            source.RetentionClass != DeterministicAssociationScorer.CollaborationRetentionClass ||
            source.DerivationKernelVersion is not (DeterministicAssociationScorer.CurrentKernelVersion or CorrectionLearnedSignalScorer.CurrentM1KernelVersion) ||
            string.IsNullOrWhiteSpace(source.ThresholdPolicyVersion) || source.DetectedAt > now ||
            source.CaptureDigest is null || source.PolicyDigest is null || source.CaptureVersion <= 0 ||
            source.Candidates is null || source.Exclusions is null || source.ReasonCodes is null ||
            source.Candidates.Any(c => c is null || !ValidCandidate(c, tenant)) ||
            source.Candidates.Select(c => c.ProjectId).Distinct(StringComparer.Ordinal).Count() != source.Candidates.Count)
        {
            return false;
        }

        if (input.Initial)
        {
            bool validInitialState = input.Revision == 0 && state?.AssociationLifecycleState is null
                || input.Revision == 1 && state is { IsReprocessedReceived: true, AssociationLifecycleState: LifecycleState.Received };
            return validInitialState && source.LifecycleState == LifecycleState.Received && source.Candidates.Count == 0 &&
                source.Exclusions.Count == 0 && input.Version == source.CaptureVersion && input.Fingerprint == source.CaptureDigest;
        }

        if (input.Command is AddWorkflowResolutionAnnotation annotation)
        {
            return state?.DecisionHistory.ContainsKey(annotation.EnvelopeId) == true;
        }

        if (input.Command is AssociateEmailToProject confirm)
        {
            return state?.AssociationLifecycleState == LifecycleState.NeedsReview &&
                source.Thresholds?.PolicyVersion == source.ThresholdPolicyVersion &&
                source.Candidates.SingleOrDefault(c => c.ProjectId == confirm.ProjectId) is { RequiredEvidenceComplete: true } selected &&
                source.RequiredEvidence is not null &&
                source.RequiredEvidence.All(required => selected.ConfidenceInputs.Any(item => item.SignalClass == required)) &&
                EvidenceFingerprintMatches(selected.EvidenceRefs, confirm.CandidateEvidenceFingerprint);
        }

        if (input.Command is CorrectEmailProjectAssociation corr)
        {
            if (state?.AssociationLifecycleState is not (LifecycleState.Associated or LifecycleState.Corrected) ||
                string.IsNullOrWhiteSpace(state.CurrentAssociationProjectId) ||
                actor.Contains('@') || corr.PredecessorAssociationId != input.AssociationId ||
                !AssociationScoringInput.IsTenantProject(corr.PriorProjectId, tenant) ||
                !AssociationScoringInput.IsTenantProject(corr.TargetProjectId, tenant) ||
                !string.Equals(state.CurrentAssociationProjectId, corr.PriorProjectId, StringComparison.Ordinal) ||
                string.Equals(state.CurrentAssociationProjectId, corr.TargetProjectId, StringComparison.Ordinal))
            {
                return false;
            }

            AssociationDecisionSourceSnapshot endpoints = source with
            {
                Candidates = [.. source.Candidates.Where(candidate =>
                    candidate.ProjectId == corr.PriorProjectId || candidate.ProjectId == corr.TargetProjectId)],
                Exclusions = [],
            };
            bool matchesCorrection = state.AssociationLifecycleState == LifecycleState.Corrected &&
                state.CurrentCorrectionFingerprint == corr.CandidateEvidenceFingerprint;
            return matchesCorrection ||
                corr.CandidateEvidenceFingerprint == source.CaptureDigest ||
                EvidenceFingerprintMatches(AllEvidenceRefs(endpoints), corr.CandidateEvidenceFingerprint);
        }

        if (input.Fingerprint != source.CaptureDigest && !EvidenceFingerprintMatches(AllEvidenceRefs(source), input.Fingerprint!))
        {
            return false;
        }

        return input.Command is ResumeEmailAssociationReview
            ? state?.AssociationLifecycleState == LifecycleState.Deferred && state.LastDecision is { } deferred &&
                deferred.OwnerId == actor && deferred.RevisitAt <= now
            : state?.AssociationLifecycleState == LifecycleState.NeedsReview;
    }

    private static bool ValidCandidate(AssociationCandidate candidate, string tenant)
        => AssociationScoringInput.IsTenantProject(candidate.ProjectId, tenant) &&
            candidate.ConfidenceScore is >= 0 and <= 1 && candidate.ReasonCodes is { Count: > 0 } &&
            candidate.EvidenceRefs is { Count: > 0 } && candidate.ConfidenceInputs is { Count: > 0 } &&
            candidate.EvidenceRefs.Count == candidate.ConfidenceInputs.Count &&
            candidate.EvidenceRefs.Select(item => item?.EvidenceReference).Distinct(StringComparer.Ordinal).Count() == candidate.EvidenceRefs.Count &&
            candidate.EvidenceRefs.Select(item => item?.EvidenceFingerprint).Distinct(StringComparer.Ordinal).Count() == candidate.EvidenceRefs.Count &&
            candidate.EvidenceRefs.All(reference => reference is not null &&
                AuditMetadata.IsSafeStableIdentifier(reference.EvidenceReference) && !reference.EvidenceReference.Contains('@') &&
                AuditMetadata.IsSafeStableIdentifier(reference.EvidenceFingerprint) && !reference.EvidenceFingerprint.Contains('@') &&
                reference.VisibilityState is null or "available" &&
                reference.RetentionClass is null or DeterministicAssociationScorer.CollaborationRetentionClass &&
                (reference.MatchedValueDisplayToken is null || AuditMetadata.IsSafeStableIdentifier(reference.MatchedValueDisplayToken) &&
                    !reference.MatchedValueDisplayToken.Contains('@')) &&
                reference.FreshnessState is null or "fresh" && reference.RedactionState is null or "metadata_only" &&
                candidate.ConfidenceInputs.Count(item => item is not null && item.Weight is >= 0 and <= 1 &&
                    Enum.IsDefined(item.SignalClass) && item.EvidenceReference == reference.EvidenceReference &&
                    item.EvidenceFingerprint == reference.EvidenceFingerprint && candidate.ReasonCodes.Contains(item.ReasonCode)) == 1) &&
            candidate.ConfidenceScore == Math.Round(Math.Min(1, candidate.ConfidenceInputs.Sum(item => item.Weight)), 6, MidpointRounding.AwayFromZero);

    public static DomainResult Handle(CorrectEmailProjectAssociation command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (!AssociationWorkflowId.TryParse(command.AssociationId, out _) ||
            !MailboxMessageIntakeId.TryParse(command.IntakeId, out _) ||
            !AssociationWorkflowId.TryParse(command.PredecessorAssociationId, out _) ||
            string.Equals(command.PredecessorAssociationId, command.IntakeId, StringComparison.Ordinal) ||
            command.CorrectionKind != AssociationCorrectionKind.ProjectReassignment ||
            string.IsNullOrWhiteSpace(command.PriorProjectId) ||
            string.IsNullOrWhiteSpace(command.TargetProjectId) ||
            string.IsNullOrWhiteSpace(command.CandidateEvidenceFingerprint) ||
            command.SourceVersion <= 0 ||
            command.ExpectedRevision is not { } expectedRevision ||
            expectedRevision != command.SourceVersion ||
            string.IsNullOrWhiteSpace(command.DecisionSlotId) ||
            command.DecisionSlotId != AssociationDecisionSlot.ForRound(command.AssociationId, expectedRevision) ||
            string.IsNullOrWhiteSpace(command.SchemaVersion))
        {
            return InvalidAssociationCorrection(command.AssociationId, "invalid_association_correction_payload");
        }

        if (command.PredecessorAssociationId != command.AssociationId)
        {
            return InvalidAssociationCorrection(command.AssociationId, "invalid_association_correction_payload");
        }

        string actorType = ActorType(envelope);
        string origin = SurfaceOrigin(envelope);
        if (!AssociationDecisionInput.Permitted(nameof(CorrectEmailProjectAssociation), actorType, origin))
        {
            return InvalidAssociationCorrection(command.AssociationId, "association_correction_unauthorized");
        }

        AssociationDecisionSourceSnapshot? source = state?.AssociationDecisionSource;
        if (source is null ||
            !string.Equals(source.AssociationId, command.AssociationId, StringComparison.Ordinal) ||
            !string.Equals(source.IntakeId, command.IntakeId, StringComparison.Ordinal))
        {
            return InvalidAssociationCorrection(command.AssociationId, "missing_association_evidence");
        }

        if (state!.AssociationLifecycleState is not (LifecycleState.Associated or LifecycleState.Corrected))
        {
            return InvalidAssociationCorrection(command.AssociationId, "invalid_association_lifecycle_transition");
        }

        // A new human correction consumes the stream head, including notes and propagation events.
        // A scheduled propagation start below remains bound to the original correction.
        long currentSourceVersion = state.LastAppliedSourceVersion;
        if (currentSourceVersion != command.SourceVersion)
        {
            return InvalidAssociationCorrection(command.AssociationId, "stale_evidence");
        }

        if (state.AssociationDecisionIds.Contains(command.DecisionSlotId) ||
            state.DecisionHistory.ContainsKey(envelope.MessageId) ||
            state.Annotations.Any(note => note.DecisionAudit.EnvelopeId == envelope.MessageId))
        {
            return InvalidAssociationCorrection(command.AssociationId, "association_already_corrected");
        }

        if (string.IsNullOrWhiteSpace(state.CurrentAssociationProjectId) ||
            !string.Equals(state.CurrentAssociationProjectId, command.PriorProjectId, StringComparison.Ordinal) ||
            string.Equals(state.CurrentAssociationProjectId, command.TargetProjectId, StringComparison.Ordinal))
        {
            return InvalidAssociationCorrection(command.AssociationId, "association_already_corrected");
        }

        if (!TrySanitizeDecisionNote(command.CorrectionRationale, out string? sanitizedRationale))
        {
            return InvalidAssociationCorrection(command.AssociationId, "invalid_correction_rationale");
        }

        AssociationDecisionInput decisionInput = AssociationDecisionInput.From(command);
        AssociationDecisionAudit? boundAudit = AssociationDecisionAudit.Read(
            decisionInput,
            state,
            envelope,
            out AssociationDecisionSourceSnapshot? verifiedSource, out CorrectionImpactManifest? impactManifest);
        if (boundAudit is null || verifiedSource is null || impactManifest is null ||
            impactManifest.StartedAtUtc < verifiedSource.DetectedAt || impactManifest.StartedAtUtc > boundAudit.CheckedAt ||
            boundAudit.CheckedAt >= impactManifest.EstimatedCompletionAtUtc ||
            !MatchesDecision(decisionInput, state, verifiedSource, envelope.TenantId, envelope.UserId, boundAudit.CheckedAt))
        {
            return InvalidAssociationCorrection(command.AssociationId, "stale_evidence");
        }

        source = verifiedSource;

        // The scoring snapshot is immutable, but a confirmed review no longer grants
        // access to every original candidate. Only the two correction endpoints apply.
        AssociationCandidate? target = source.Candidates.FirstOrDefault(candidate => candidate.ProjectId == command.TargetProjectId);
        long nextSourceVersion = currentSourceVersion + 1;
        string correctionId = DaprCorrectionPropagationCoordinator.CorrectionIdFor(command.AssociationId, nextSourceVersion);
        DateTimeOffset correctedAt = boundAudit.CheckedAt;
        AssociationDecisionAudit decisionAudit = boundAudit;

        AssociationEvidenceReference correctionEvidence = new(
            "association:correction",
            command.CandidateEvidenceFingerprint,
            "association-correction",
            MatchedValueDisplayToken: "association-correction",
            VisibilityState: "available",
            RedactionState: source.RedactionState,
            FreshnessState: "fresh")
        {
            RetentionClass = source.RetentionClass,
        };

        return DomainResult.Success(new IEventPayload[]
        {
            new MailboxEmailAssociationCorrected(
                command.AssociationId,
                command.IntakeId,
                envelope.TenantId,
                envelope.UserId,
                actorType,
                source.SourceMailboxId,
                source.SourceConversationId,
                source.SourceThreadId,
                command.CorrectionKind,
                state.CurrentAssociationProjectId,
                command.TargetProjectId,
                target?.DisplayName,
                command.PredecessorAssociationId,
                command.PredecessorAssociationId,
                [command.PriorProjectId, command.TargetProjectId],
                [correctionEvidence, .. target?.EvidenceRefs ?? []],
                target?.ConfidenceInputs ?? [],
                target?.ConfidenceScore ?? 0,
                target is not null && source.Thresholds is not null
                    ? DeterministicAssociationScorer.BandFor(target.ConfidenceScore, source.Thresholds)
                    : AssociationThresholdBand.FailClosed,
                target?.ReasonCodes ?? [AssociationReasonCode.MissingRequiredEvidence],
                source.ThresholdPolicyVersion,
                source.DerivationKernelVersion,
                source.DetectedAt,
                correctedAt,
                AssociationCandidateView.MailboxSourceProvenance,
                source.RedactionState,
                source.RetentionClass,
                nextSourceVersion,
                command.SchemaVersion,
                envelope.CorrelationId,
                origin,
                sanitizedRationale,
                "metadata_only",
                boundAudit.CorrectionPolicyVersion ?? source.ThresholdPolicyVersion,
                CorrectionPropagationStatuses.Pending)
            {
                ImpactManifest = impactManifest,
                CorrectionEvidenceEnabled = boundAudit.CorrectionEvidenceEnabled,
                CorrectionId = correctionId,
                DecisionAudit = decisionAudit,
                Candidates = target is null ? [] : [target with { Rank = 1 }],
            },
        });
    }

    /// <summary>Binds the workflow to the correction without choosing or replacing any obligation.</summary>
    public static DomainResult Handle(StartMailboxAssociationCorrectionPropagation command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (state?.CorrectionImpactManifest is not { } frozen || state.AssociationDecisionSource is not { } source ||
            !MatchesPropagation(frozen, envelope, nameof(StartMailboxAssociationCorrectionPropagation), command.AssociationId,
                command.CorrectionId, command.WorkflowInstanceId, command.SourceVersion, command.SchemaVersion) ||
            !IsCorrectionWorkflow(frozen, envelope) || command.IntakeId != frozen.IntakeId ||
            state.AssociationLifecycleState is not (LifecycleState.Correcting or LifecycleState.CorrectionDelayed) ||
            command.PriorProjectId != frozen.PriorProjectId || command.CorrectedProjectId != frozen.CorrectedProjectId ||
            command.StartedAtUtc != frozen.StartedAtUtc || command.EstimatedCompletionAtUtc != frozen.EstimatedCompletionAtUtc ||
            command.ResponsibleOwnerRole != DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole ||
            command.NextSafeAction != DaprCorrectionPropagationCoordinator.PendingNextSafeAction ||
            command.RequiredStoreKeys is null || !frozen.StoreKeys.SequenceEqual(command.RequiredStoreKeys, StringComparer.Ordinal))
        {
            return InvalidAssociationCorrection(command.AssociationId, "invalid_correction_propagation_start");
        }

        if (state.CorrectionPropagationWorkflowInstanceId is not null)
        {
            return DomainResult.NoOp();
        }

        return DomainResult.Success([new MailboxAssociationCorrectionPropagationStarted(
            frozen.AssociationId, frozen.IntakeId, frozen.TenantId, source.SourceMailboxId, source.SourceConversationId,
            source.SourceThreadId, frozen.CorrectionId, frozen.WorkflowInstanceId, frozen.PriorProjectId,
            frozen.CorrectedProjectId, frozen.StoreKeys, frozen.StartedAtUtc, frozen.EstimatedCompletionAtUtc,
            command.ResponsibleOwnerRole, command.NextSafeAction, source.RedactionState, source.RetentionClass,
            frozen.SourceVersion, command.SchemaVersion, frozen.CorrelationId)]);
    }

    /// <summary>Records one authenticated attempt and closes the correction in the same commit as the last receipt.</summary>
    public static DomainResult Handle(AcknowledgeMailboxAssociationCorrectionStoreInvalidated command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        const string invalid = "invalid_correction_store_acknowledgement";
        if (state?.CorrectionImpactManifest is not { } frozen || state.AssociationDecisionSource is not { } source ||
            !MatchesPropagation(frozen, envelope, nameof(AcknowledgeMailboxAssociationCorrectionStoreInvalidated),
                command.AssociationId, command.CorrectionId, command.WorkflowInstanceId, command.SourceVersion, command.SchemaVersion) ||
            state.CorrectionPropagationWorkflowInstanceId != frozen.WorkflowInstanceId ||
            command.ImpactProof is not { } proof || proof.ActorId != envelope.UserId ||
            (proof.ActorId == CorrectionImpactManifest.Coordinator
                ? !IsCorrectionWorkflow(frozen, envelope)
                : ActorType(envelope) != "service" || SurfaceOrigin(envelope) != "worker"))
        {
            return InvalidAssociationCorrection(command.AssociationId, invalid);
        }

        MailboxAssociationCorrectionStoreInvalidated attempt = new(
            command.AssociationId, frozen.IntakeId, frozen.TenantId, source.SourceMailboxId, source.SourceConversationId,
            source.SourceThreadId, command.CorrectionId, command.StoreKey, command.WorkflowInstanceId, command.SourceVersion,
            command.PriorProjectId, command.CorrectedProjectId, command.StartedAtUtc.ToUniversalTime(),
            command.CompletedAtUtc.ToUniversalTime(), command.Outcome, command.FailureReasonCode, command.RedactionState,
            command.RetentionClass, command.SchemaVersion, envelope.CorrelationId) { ImpactProof = proof };

        if (state.CorrectionAttempts.Contains(attempt))
        {
            return DomainResult.NoOp();
        }

        if (!frozen.Accepts(attempt, state.LastAppliedSourceVersion) || !state.CanRecordAttempt(attempt))
        {
            return InvalidAssociationCorrection(command.AssociationId, invalid);
        }

        if (command.Outcome == "failed" || frozen.Items.Any(item =>
            item.StoreKey != command.StoreKey &&
            (!state.CorrectionPropagationStores.TryGetValue(item.StoreKey, out var receipt) ||
             !receipt.IsSuccessful || receipt.ImpactProof?.ItemId != item.ItemId)))
        {
            return DomainResult.Success([attempt]);
        }

        // Owner deliveries can arrive out of order. Completion cannot precede any acknowledged result.
        DateTimeOffset completedAt = state.CorrectionAttempts.Select(static ack => ack.ImpactProof!.ObservedAtUtc)
            .Append(proof.ObservedAtUtc).Max();
        if (state.CorrectionIncident is { } incident && completedAt < incident.DelayedAtUtc)
        {
            completedAt = incident.DelayedAtUtc;
        }
        return DomainResult.Success([attempt, new MailboxAssociationCorrectionPropagationCompleted(
            frozen.AssociationId, frozen.IntakeId, frozen.TenantId, source.SourceMailboxId, source.SourceConversationId,
            source.SourceThreadId, frozen.CorrectionId, frozen.WorkflowInstanceId, frozen.SourceVersion, frozen.PriorProjectId,
            frozen.CorrectedProjectId, frozen.StoreKeys.Order(StringComparer.Ordinal).ToArray(), completedAt,
            CorrectionPropagationStatuses.Complete, source.RedactionState, source.RetentionClass, command.SchemaVersion,
            frozen.CorrelationId)]);
    }

    /// <summary>Legacy events still replay, but a coordinator may never assert completion.</summary>
    public static DomainResult Handle(CompleteMailboxAssociationCorrectionPropagation command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);
        return InvalidAssociationCorrection(command.AssociationId, "incomplete_correction_propagation");
    }

    /// <summary>Records a single audited P2 incident, even when workflow startup itself stalled.</summary>
    public static DomainResult Handle(DelayMailboxAssociationCorrectionPropagation command, GovernedOperationState? state, CommandEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(envelope);

        if (state?.CorrectionImpactManifest is not { } frozen || state.AssociationDecisionSource is not { } source ||
            !MatchesPropagation(frozen, envelope, nameof(DelayMailboxAssociationCorrectionPropagation), command.AssociationId,
                command.CorrectionId, command.WorkflowInstanceId, command.SourceVersion, command.SchemaVersion) ||
            !IsCorrectionWorkflow(frozen, envelope) || command.DelayedAtUtc.Offset != TimeSpan.Zero ||
            !AssociationDecisionAudit.Digest(command.AuditDigest) ||
            command.AuditDigest != CorrectionImpactProof.DelayAuditDigest(
                frozen.TenantId, frozen.AssociationId, frozen.CorrectionId, frozen.IncidentId,
                command.ReasonCode, frozen.CorrelationId, command.DelayedAtUtc) ||
            !CorrectionPropagationSlo.IsBreached(frozen.EstimatedCompletionAtUtc, command.DelayedAtUtc) ||
            command.ResponsibleOwnerRole != DaprCorrectionPropagationCoordinator.ResponsibleOwnerRole ||
            command.NextSafeAction != DaprCorrectionPropagationCoordinator.DelayedNextSafeAction ||
            !CorrectionImpactProof.ValidReason(command.ReasonCode) ||
            state.AssociationLifecycleState is not (LifecycleState.Correcting or LifecycleState.CorrectionDelayed) ||
            state.CorrectionPropagationRequiredStoreCount == state.CorrectionPropagationCompletedStoreCount)
        {
            return InvalidAssociationCorrection(command.AssociationId, "invalid_correction_propagation_delay");
        }

        if (state.CorrectionIncident is not null)
        {
            return DomainResult.NoOp();
        }
        return DomainResult.Success([new MailboxAssociationCorrectionPropagationDelayed(
            frozen.AssociationId, frozen.IntakeId, frozen.TenantId, source.SourceMailboxId, source.SourceConversationId,
            source.SourceThreadId, frozen.CorrectionId, frozen.WorkflowInstanceId, frozen.SourceVersion, frozen.PriorProjectId,
            frozen.CorrectedProjectId, command.DelayedAtUtc.ToUniversalTime(), command.ResponsibleOwnerRole,
            command.NextSafeAction, command.ReasonCode, source.RedactionState, source.RetentionClass, command.SchemaVersion,
            frozen.CorrelationId) { IncidentId = frozen.IncidentId, Severity = "P2", AuditDigest = command.AuditDigest }]);
    }

    // The domain service authenticates the admission marker. Bind that identity to the frozen owner
    // and scope again here, never to an actor or tenant selected by a workflow request.
    private static bool MatchesPropagation(CorrectionImpactManifest frozen, CommandEnvelope envelope, string commandType,
        string associationId, string correctionId, string workflowId, long sourceVersion, string schemaVersion)
        => envelope.Domain == ChatBotEventStore.DomainName && envelope.CommandType == commandType &&
            envelope.Extensions?.GetValueOrDefault("actorId") == envelope.UserId &&
            envelope.TenantId == frozen.TenantId && envelope.AggregateId == frozen.AssociationId &&
            envelope.CorrelationId == frozen.CorrelationId && associationId == frozen.AssociationId &&
            correctionId == frozen.CorrectionId && workflowId == frozen.WorkflowInstanceId && sourceVersion == frozen.SourceVersion &&
            schemaVersion == DaprCorrectionPropagationCoordinator.SchemaVersion;

    private static bool IsCorrectionWorkflow(CorrectionImpactManifest frozen, CommandEnvelope envelope)
        => envelope.UserId == CorrectionImpactManifest.Coordinator &&
            ActorType(envelope) == "system" && SurfaceOrigin(envelope) == "workflow" &&
            envelope.Extensions?.GetValueOrDefault("workflowInstanceId") == frozen.WorkflowInstanceId;

    private static DomainResult Invalid(string? intakeId, string reasonCode)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new MailboxMessageIntakeInvalidRejection(intakeId, reasonCode),
        });

    private static DomainResult InvalidAssociation(string? associationId, string reasonCode)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new MailboxAssociationInvalidRejection(associationId, reasonCode),
        });

    private static DomainResult InvalidAssociationDecision(string? associationId, string reasonCode)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new MailboxAssociationDecisionInvalidRejection(associationId, reasonCode),
        });

    private static DomainResult InvalidAssociationCorrection(string? associationId, string reasonCode)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new MailboxAssociationCorrectionInvalidRejection(associationId, reasonCode),
        });

    private static DomainResult InvalidThreshold(string? policyId, string reasonCode)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new AssociationThresholdPolicyInvalidRejection(policyId, reasonCode),
        });

    private static DomainResult InvalidRetry(string? retryId, string reasonCode)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new WorkflowRetryInvalidRejection(retryId, reasonCode),
        });

    private static DomainResult RejectOutboundDraft(CreateOutboundDraft command, string reasonCode)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new OutboundDraftCreationRejected(
                SafeRejectionToken(command.DraftId),
                SafeRejectionToken(command.ProjectId),
                SafeRejectionToken(command.RequesterId),
                SafeRejectionToken(reasonCode),
                SafeRejectionToken(command.CorrelationId),
                SafeOptionalRejectionToken(command.PolicySnapshotId),
                SafeRejectionToken(command.RedactionState),
                SafeRejectionToken(command.RetentionClass)),
        });

    private static bool IsValidOutboundDraft(CreateOutboundDraft command)
        => IsSafeMetadataToken(command.DraftId) &&
            IsSafeMetadataToken(command.ProjectId) &&
            IsSafeMetadataToken(command.RequesterId) &&
            IsSafeMetadataToken(command.SourceActorId) &&
            IsSafeOptionalMetadataToken(command.SourceConversationId) &&
            IsSafeOptionalMetadataToken(command.SourceMessageId) &&
            IsSafeOptionalMetadataToken(command.SourceConversationItemId) &&
            command.RecipientRefs is { Count: > 0 } &&
            AllSafeMetadataTokens(command.RecipientRefs) &&
            command.ContextRefs is not null &&
            AllSafeMetadataTokens(command.ContextRefs) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.CorrelationId) &&
            command.SenderAuthorityClass is SenderAuthorityClass.DraftOnly &&
            !command.HasM365SendPosture &&
            IsValidOutboundDraftContent(command.GovernedContent) &&
            IsMetadataOnly(command.RedactionState, command.RetentionClass) &&
            IsSafeMetadataToken(command.SchemaVersion);

    private static bool IsValidOutboundDraftContent(OutboundDraftContent? content)
        => content is not null &&
            !string.IsNullOrWhiteSpace(content.Subject) &&
            content.Subject.Length <= 512 &&
            !string.IsNullOrWhiteSpace(content.ContentText) &&
            content.ContentText.Length <= 20000 &&
            content.ContentFormat is "text/plain" or "text/markdown" &&
            string.Equals(content.ContentRedactionState, "governed_content", StringComparison.Ordinal);

    private static bool IsEquivalentOutboundDraft(CreateOutboundDraft command, OutboundDraftCreated existing)
        => string.Equals(command.ProjectId, existing.ProjectId, StringComparison.Ordinal) &&
            string.Equals(command.RequesterId, existing.RequesterId, StringComparison.Ordinal) &&
            string.Equals(command.SourceActorId, existing.SourceActorId, StringComparison.Ordinal) &&
            string.Equals(command.SourceConversationId, existing.SourceConversationId, StringComparison.Ordinal) &&
            string.Equals(command.SourceMessageId, existing.SourceMessageId, StringComparison.Ordinal) &&
            string.Equals(command.SourceConversationItemId, existing.SourceConversationItemId, StringComparison.Ordinal) &&
            SameRefs(command.RecipientRefs, existing.RecipientRefs) &&
            SameRefs(command.ContextRefs, existing.ContextRefs) &&
            string.Equals(command.PolicySnapshotId, existing.PolicySnapshotId, StringComparison.Ordinal) &&
            command.SenderAuthorityClass == existing.SenderAuthorityClass &&
            string.Equals(command.GovernedContent.Subject, existing.GovernedContent.Subject, StringComparison.Ordinal) &&
            string.Equals(command.GovernedContent.ContentText, existing.GovernedContent.ContentText, StringComparison.Ordinal) &&
            string.Equals(command.GovernedContent.ContentFormat, existing.GovernedContent.ContentFormat, StringComparison.Ordinal) &&
            string.Equals(command.RedactionState, existing.RedactionState, StringComparison.Ordinal) &&
            string.Equals(command.RetentionClass, existing.RetentionClass, StringComparison.Ordinal);

    private static DomainResult RejectOutboundApprovalRequest(RequestOutboundSendApproval command, string reasonCode)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new OutboundApprovalRequestRejected(
                SafeRejectionToken(command.ApprovalId),
                SafeRejectionToken(command.DraftId),
                SafeRejectionToken(command.ProjectId),
                SafeRejectionToken(reasonCode),
                SafeRejectionToken(command.CorrelationId)),
        });

    private static DomainResult RejectOutboundApprovalDecision(DecideOutboundApproval command, string reasonCode, long? sourceVersion)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new OutboundApprovalDecisionRejected(
                SafeRejectionToken(command.ApprovalId),
                SafeRejectionToken(command.DraftId),
                SafeRejectionToken(reasonCode),
                sourceVersion,
                SafeRejectionToken(command.CorrelationId)),
        });

    private static DomainResult RejectOutboundSend(
        ExecuteApprovedOutboundDraft command,
        string reasonCode,
        long? expectedApprovalSourceVersion,
        long? expectedDraftSourceVersion)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new OutboundSendRejected(
                SafeRejectionToken(command.SendId),
                SafeRejectionToken(command.ApprovalId),
                SafeRejectionToken(command.DraftId),
                SafeRejectionToken(command.ProjectId),
                SafeRejectionToken(command.RequesterId),
                SafeRejectionToken(command.SendActorId),
                SafeRejectionToken(reasonCode),
                SafeRejectionToken(command.CorrelationId),
                expectedApprovalSourceVersion,
                expectedDraftSourceVersion,
                SafeRejectionToken(command.RedactionState),
                SafeRejectionToken(command.RetentionClass)),
        });

    private static bool IsValidOutboundApprovalRequest(RequestOutboundSendApproval command)
        => IsSafeMetadataToken(command.ApprovalId) &&
            IsSafeMetadataToken(command.DraftId) &&
            IsSafeMetadataToken(command.ProjectId) &&
            IsSafeMetadataToken(command.RequesterId) &&
            IsSafeOptionalMetadataToken(command.SourceConversationId) &&
            IsSafeOptionalMetadataToken(command.SourceMessageId) &&
            IsSafeOptionalMetadataToken(command.SourceConversationItemId) &&
            command.RecipientRefs is { Count: > 0 } &&
            AllSafeMetadataTokens(command.RecipientRefs) &&
            command.ContextRefs is not null &&
            AllSafeMetadataTokens(command.ContextRefs) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.PolicySnapshotVisibility) &&
            IsSafeMetadataToken(command.CommandName) &&
            IsSafeMetadataToken(command.CommandAllowlistVersion) &&
            IsValidOutboundApprovalContentSnapshot(command.ContentSnapshot) &&
            command.SenderAuthorityClass is not SenderAuthorityClass.DraftOnly &&
            IsSafeMetadataToken(command.ExpectedPostStateRedactionState) &&
            command.ExpectedDraftSourceVersion > 0 &&
            IsSafeMetadataToken(command.CorrelationId) &&
            IsMetadataOnly(command.RedactionState, command.RetentionClass) &&
            IsSafeMetadataToken(command.SchemaVersion) &&
            (command.AuthorityResult is null || IsValidAuthorityResult(command.AuthorityResult));

    private static bool IsValidOutboundApprovalContentSnapshot(OutboundApprovalContentSnapshot? snapshot)
        => snapshot is not null &&
            IsValidOutboundDraftContent(snapshot.ProposedContent) &&
            (snapshot.ApprovedContent is null || IsValidOutboundDraftContent(snapshot.ApprovedContent)) &&
            string.Equals(snapshot.ProposedContentRedactionState, "governed_content", StringComparison.Ordinal) &&
            (snapshot.ApprovedContentRedactionState is null || string.Equals(snapshot.ApprovedContentRedactionState, "governed_content", StringComparison.Ordinal)) &&
            string.Equals(snapshot.PublicRedactionState, "metadata_only", StringComparison.Ordinal) &&
            IsSafeMetadataToken(snapshot.SchemaVersion);

    private static bool IsEquivalentOutboundApprovalRequest(RequestOutboundSendApproval command, OutboundApprovalRequested existing)
        => string.Equals(command.DraftId, existing.DraftId, StringComparison.Ordinal) &&
            string.Equals(command.ProjectId, existing.ProjectId, StringComparison.Ordinal) &&
            string.Equals(command.RequesterId, existing.RequesterId, StringComparison.Ordinal) &&
            string.Equals(command.SourceConversationId, existing.SourceConversationId, StringComparison.Ordinal) &&
            string.Equals(command.SourceMessageId, existing.SourceMessageId, StringComparison.Ordinal) &&
            string.Equals(command.SourceConversationItemId, existing.SourceConversationItemId, StringComparison.Ordinal) &&
            SameRefs(command.RecipientRefs, existing.RecipientRefs) &&
            SameRefs(command.ContextRefs, existing.ContextRefs) &&
            string.Equals(command.PolicySnapshotId, existing.PolicySnapshotId, StringComparison.Ordinal) &&
            string.Equals(command.CommandName, existing.CommandName, StringComparison.Ordinal) &&
            string.Equals(command.CommandAllowlistVersion, existing.CommandAllowlistVersion, StringComparison.Ordinal) &&
            command.SenderAuthorityClass == existing.SenderAuthorityClass &&
            command.EvidenceFreshness == existing.EvidenceFreshness &&
            command.ExpectedDraftSourceVersion == existing.ExpectedDraftSourceVersion;

    private static bool IsValidOutboundApprovalDecision(DecideOutboundApproval command)
        => IsSafeMetadataToken(command.ApprovalId) &&
            IsSafeMetadataToken(command.DraftId) &&
            IsSafeMetadataToken(command.ProjectId) &&
            IsSafeMetadataToken(command.DecisionId) &&
            command.ExpectedApprovalSourceVersion > 0 &&
            IsSafeMetadataToken(command.CorrelationId) &&
            (command.ApprovedContent is null || IsValidOutboundDraftContent(command.ApprovedContent)) &&
            IsSafeMetadataToken(command.DecisionRationaleRedactionState) &&
            IsSafeMetadataToken(command.SchemaVersion);

    private static bool IsValidOutboundSend(ExecuteApprovedOutboundDraft command)
        => IsSafeMetadataToken(command.SendId) &&
            IsSafeMetadataToken(command.ApprovalId) &&
            IsSafeMetadataToken(command.DraftId) &&
            IsSafeMetadataToken(command.ProjectId) &&
            IsSafeMetadataToken(command.RequesterId) &&
            IsSafeMetadataToken(command.SendActorId) &&
            IsSafeOptionalMetadataToken(command.SourceConversationId) &&
            IsSafeOptionalMetadataToken(command.SourceMessageId) &&
            IsSafeOptionalMetadataToken(command.SourceConversationItemId) &&
            command.RecipientRefs is { Count: > 0 } &&
            AllSafeMetadataTokens(command.RecipientRefs) &&
            command.ContextRefs is not null &&
            AllSafeMetadataTokens(command.ContextRefs) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.CommandName) &&
            IsSafeMetadataToken(command.CommandAllowlistVersion) &&
            command.SenderAuthorityClass is not SenderAuthorityClass.DraftOnly &&
            command.ExpectedApprovalSourceVersion > 0 &&
            command.ExpectedDraftSourceVersion > 0 &&
            IsSafeMetadataToken(command.CorrelationId) &&
            IsSafeMetadataToken(command.AdapterMode) &&
            IsSafeMetadataToken(command.AdapterStatus) &&
            IsSafeMetadataToken(command.AdapterRef) &&
            (command.AuthorityResult is null || IsValidAuthorityResult(command.AuthorityResult)) &&
            IsMetadataOnly(command.RedactionState, command.RetentionClass) &&
            IsSafeMetadataToken(command.SchemaVersion);

    private static bool IsValidAuthorityResult(SenderAuthorityClassificationResult result)
        => IsSafeMetadataToken(result.RequesterRef) &&
            IsSafeOptionalMetadataToken(result.MailboxRef) &&
            IsSafeOptionalMetadataToken(result.ServiceClientRef) &&
            IsSafeOptionalMetadataToken(result.PrincipalForRef) &&
            IsSafeOptionalMetadataToken(result.ApprovalRef) &&
            IsSafeMetadataToken(result.PolicySnapshotRef) &&
            IsSafeMetadataToken(result.EvidenceFreshness) &&
            result.AuditEvidenceRefs is { Count: > 0 } &&
            result.AuditEvidenceRefs.All(IsSafeAuthorityEvidenceRef) &&
            IsSafeOptionalMetadataToken(result.DenialReason);

    private static bool IsSafeAuthorityEvidenceRef(string value)
        => IsSafeMetadataToken(value) ||
            value.StartsWith("sender-authority:", StringComparison.Ordinal) &&
            SenderAuthorityClasses.AllWireValues.Any(authority => string.Equals(value, $"sender-authority:{authority}", StringComparison.Ordinal));

    private static string? ValidateOutboundSendApproval(
        ExecuteApprovedOutboundDraft command,
        OutboundApprovalRequested request,
        OutboundApprovalDecisionRecorded decision)
    {
        if (decision.DecisionKind is not ApprovalDecisionKind.Approve ||
            request.EvidenceFreshness is not ApprovalEvidenceFreshness.Fresh ||
            command.EvidenceFreshness is not ApprovalEvidenceFreshness.Fresh)
        {
            return ChatBotRefusalReasonCodes.ApprovalStateInvalid;
        }

        if (decision.SourceVersion != command.ExpectedApprovalSourceVersion ||
            request.ExpectedDraftSourceVersion != command.ExpectedDraftSourceVersion)
        {
            return "outbound_send_source_version_mismatch";
        }

        if (!string.Equals(request.DraftId, command.DraftId, StringComparison.Ordinal) ||
            !string.Equals(request.ProjectId, command.ProjectId, StringComparison.Ordinal) ||
            !string.Equals(request.RequesterId, command.RequesterId, StringComparison.Ordinal) ||
            !string.Equals(request.SourceConversationId, command.SourceConversationId, StringComparison.Ordinal) ||
            !string.Equals(request.SourceMessageId, command.SourceMessageId, StringComparison.Ordinal) ||
            !string.Equals(request.SourceConversationItemId, command.SourceConversationItemId, StringComparison.Ordinal) ||
            !string.Equals(request.PolicySnapshotId, command.PolicySnapshotId, StringComparison.Ordinal) ||
            !string.Equals(request.CommandName, command.CommandName, StringComparison.Ordinal) ||
            !string.Equals(request.CommandAllowlistVersion, command.CommandAllowlistVersion, StringComparison.Ordinal) ||
            request.SenderAuthorityClass != command.SenderAuthorityClass ||
            !SameRefs(request.RecipientRefs, command.RecipientRefs) ||
            !SameRefs(request.ContextRefs, command.ContextRefs))
        {
            return ChatBotRefusalReasonCodes.ApprovalStateInvalid;
        }

        return null;
    }

    private static string OutboundSendKey(string tenantId, string draftId, string sendActorId)
        => $"{tenantId}:{draftId}:{sendActorId}";

    private static bool SameRefs(IReadOnlyList<string> left, IReadOnlyList<string> right)
        => left.Order(StringComparer.Ordinal).SequenceEqual(right.Order(StringComparer.Ordinal), StringComparer.Ordinal);

    private static bool IsValidScore(double score)
        => double.IsFinite(score) && score >= 0.0 && score <= 1.0;

    private static bool IsMetadataOnly(string redactionState, string retentionClass)
        => string.Equals(redactionState, "metadata_only", StringComparison.Ordinal) &&
            string.Equals(retentionClass, "collaboration_input", StringComparison.Ordinal);

    private static bool RoutesToReview(AssociationScoringResult result)
        => result.Outcome is AssociationScoringOutcome.CandidatesGenerated or AssociationScoringOutcome.FailedClosed;

    private static bool IsValidReviewTransition()
        => LifecycleTransitionValidator
            .Validate(new LifecycleTransitionDefinition(LifecycleStates.Received, LifecycleStates.NeedsReview))
            .IsValid;

    private static bool IsLearnedOnlyM1CandidatesGenerated(ScoreMailboxMessageAssociation command)
        => command.Result is { Outcome: AssociationScoringOutcome.CandidatesGenerated } &&
            command.ScoringKernelVersion == CorrectionLearnedSignalScorer.CurrentM1KernelVersion &&
            command.Candidates is { Count: > 0 } &&
            command.Candidates.All(static candidate => candidate is not null &&
                !candidate.RequiredEvidenceComplete &&
                candidate.ConfidenceInputs is { Count: > 0 } &&
                candidate.ConfidenceInputs.All(static input =>
                    input.SignalClass == AssociationSignalClass.Correction &&
                    input.LearnedProvenance is not null));

    private static bool IsAutoAssociatedButInvalid(
        ScoreMailboxMessageAssociation command,
        AssociationScoringResult result)
        => result.Outcome == AssociationScoringOutcome.AutoAssociated && !IsValidAutoAssociation(command, result);

    private static bool IsValidAutoAssociation(
        ScoreMailboxMessageAssociation command,
        AssociationScoringResult result)
    {
        if (command.ThresholdPolicy is null ||
            command.ScoringKernelVersion != DeterministicAssociationScorer.CurrentKernelVersion ||
            result.Outcome != AssociationScoringOutcome.AutoAssociated ||
            result.ThresholdBand != AssociationThresholdBand.Auto ||
            command.Candidates is not { Count: 1 })
        {
            return false;
        }

        AssociationCandidate candidate = command.Candidates[0];
        return candidate.RequiredEvidenceComplete &&
            !candidate.ConfidenceInputs.Any(static item => item.SignalClass == AssociationSignalClass.Correction) &&
            IsValidScore(candidate.ConfidenceScore) &&
            candidate.ConfidenceScore >= command.ThresholdPolicy.THigh &&
            result.ConfidenceScore >= command.ThresholdPolicy.THigh &&
            Math.Abs(result.ConfidenceScore - candidate.ConfidenceScore) <= 0.000001 &&
            result.ReasonCodes.Contains(AssociationReasonCode.RequiredEvidencePresent);
    }

    private static bool MatchesVerifiedScore(ScoreMailboxMessageAssociation command, AssociationRoutingAudit audit)
    {
        AssociationCandidate candidate = command.Candidates![0];
        AssociationScoringResult result = command.Result!;
        if (command.DeterministicSignals.Any(signal => signal is null || !AssociationScoringInput.IsM0Signal(signal) ||
                !AssociationScoringInput.IsWellFormed(signal) || signal.ProjectId != candidate.ProjectId ||
                signal.RequiredForAutoAssociation != audit.RequiredEvidence.Contains(signal.SignalClass)) ||
            result.ReasonCodes.Contains(AssociationReasonCode.ConflictingDeterministicEvidence) ||
            command.StrictnessPolicy?.Strictness == MailboxAuthenticityStrictness.Permissive)
        {
            return false;
        }

        // Only the winner's signals survive normalization. Other archived nominations are
        // disclosable metadata bound by the score digest, not evidence for the winner.
        if (command.Exclusions!.Any(exclusion => exclusion.ProjectId == candidate.ProjectId ||
            exclusion.State != AssociationExclusionState.Archived || exclusion.ReasonCode != AssociationReasonCode.NoAuthorizedCandidate ||
            !AuditMetadata.IsSafeStableIdentifier(exclusion.EvidenceReference) ||
            !AuditMetadata.IsSafeStableIdentifier(exclusion.EvidenceFingerprint)))
        {
            return false;
        }

        // Recompute the decision, including threshold, required classes, confidence inputs, evidence and strictness.
        AssociationScoringComputation verified = DeterministicAssociationScorer.Score(new(
            command.AssociationId, command.IntakeId, command.SourceMailboxId, command.SourceConversationId,
            command.SourceThreadId, command.DeterministicSignals,
            [new(candidate.ProjectId, candidate.DisplayName, command.DeterministicSignals)], [],
            command.ThresholdPolicy!, result.DetectedAt, result.CorrelationId, command.ExternalSender,
            command.StrictnessPolicy?.PolicyVersion == "policy-unavailable" ? null : command.StrictnessPolicy,
            command.Authenticity, RequiredEvidence: audit.RequiredEvidence));
        return verified.Result.Outcome == AssociationScoringOutcome.AutoAssociated &&
            AssociationRoutingAudit.Digest(verified) == AssociationRoutingAudit.Digest(new AssociationScoringComputation(
                result with { LearnedSignalEvaluations = null }, command.Candidates, [], command.DeterministicSignals));
    }

    private static bool IsConsistentAssociationResult(ScoreMailboxMessageAssociation command, CommandEnvelope envelope)
    {
        AssociationScoringResult result = command.Result!;
        return string.Equals(result.IntakeId, command.IntakeId, StringComparison.Ordinal) &&
            string.Equals(result.SourceMailboxId, command.SourceMailboxId, StringComparison.Ordinal) &&
            string.Equals(result.SourceConversationId, command.SourceConversationId, StringComparison.Ordinal) &&
            string.Equals(result.SourceThreadId, command.SourceThreadId, StringComparison.Ordinal) &&
            string.Equals(result.CorrelationId, envelope.CorrelationId, StringComparison.Ordinal) &&
            string.Equals(result.KernelVersion, command.ScoringKernelVersion, StringComparison.Ordinal) &&
            result.ReasonCodes is { Count: > 0 } &&
            !string.IsNullOrWhiteSpace(result.RedactionState) &&
            !string.IsNullOrWhiteSpace(result.RetentionClass) &&
            !string.IsNullOrWhiteSpace(result.SchemaVersion) &&
            result.DetectedAt != default &&
            IsValidExternalSender(result.ExternalSender) &&
            IsSafeOptionalMetadataToken(result.RoutingReason) &&
            (result.StrictnessPolicy is null ||
                IsSafeMetadataToken(result.StrictnessPolicy.PolicyVersion) &&
                IsSafeMetadataToken(result.StrictnessPolicy.ReasonCode));
    }

    private static IReadOnlyList<AssociationEvidenceReference> AllEvidenceRefs(AssociationDecisionSourceSnapshot source)
        => source.Candidates
            .SelectMany(static candidate => candidate.EvidenceRefs)
            .Concat(source.Exclusions.Select(static exclusion => new AssociationEvidenceReference(
                exclusion.EvidenceReference,
                exclusion.EvidenceFingerprint,
                "association-exclusion")))
            .GroupBy(static evidence => evidence.EvidenceFingerprint, StringComparer.Ordinal)
            .Select(static group => group.First())
            .ToArray();

    private static bool EvidenceFingerprintMatches(
        IReadOnlyList<AssociationEvidenceReference> evidenceRefs,
        string fingerprint)
        => evidenceRefs.Any(evidence => string.Equals(evidence.EvidenceFingerprint, fingerprint, StringComparison.Ordinal));

    /// <summary>Validates protected rationale before admission and event creation.</summary>
    internal static bool TrySanitizeDecisionNote(string? note, out string? sanitized)
        => AssociationNotePolicy.TryNormalize(note, out sanitized);

    private static string ActorType(CommandEnvelope envelope, string fallback = "human")
        => envelope.Extensions is not null &&
            envelope.Extensions.TryGetValue("actorType", out string? actorType) &&
            !string.IsNullOrWhiteSpace(actorType)
                ? actorType
                : fallback;

    private static string SurfaceOrigin(CommandEnvelope envelope, string fallback = "api")
        => envelope.Extensions is not null &&
            envelope.Extensions.TryGetValue("surfaceOrigin", out string? origin) &&
            !string.IsNullOrWhiteSpace(origin)
                ? origin
                : fallback;

    private static bool RequiresApproval(AiActionProposalRecord proposal)
        => proposal.RiskClass is AiActionRiskClass.ApprovalRequired ||
            proposal.RiskActionClasses is { Count: > 0 };

    private static AiActionApprovalRequested ApprovalRequestedFromProposal(
        AiActionProposalRecord proposal,
        string taskIntentId,
        string requesterActorType,
        DateTimeOffset requestedAt)
    {
        string approvalId = ApprovalIdFor(proposal.ProposalId);
        return new AiActionApprovalRequested(
            approvalId,
            ProjectIdFromResources(proposal.AffectedResourceReferences),
            proposal.ProposalId,
            taskIntentId,
            proposal.SourceMessageId,
            proposal.SourceConversationItemId,
            proposal.RequesterId,
            requesterActorType,
            requestedAt.ToUniversalTime(),
            proposal.IntendedCommandName,
            proposal.CommandAllowlistVersion ?? "unavailable",
            proposal.RiskClass ?? AiActionRiskClass.ApprovalRequired,
            (proposal.RiskActionClasses ?? []).Select(AiRiskActionClassToken).ToArray(),
            RiskInputTupleRef(proposal.RiskInputTuple),
            proposal.PolicySnapshotId ?? "unavailable",
            "authorized",
            proposal.EvidenceReferences,
            EvidenceFreshnessFor(proposal.EvidenceReferences, proposal.ProposalInputMetadata),
            proposal.AffectedResourceReferences,
            proposal.RecipientReferences,
            proposal.RequesterAuthorityClass ?? "undeclared",
            "metadata_only",
            proposal.RedactionState,
            proposal.SourceVersion + 1,
            proposal.CorrelationId,
            proposal.RedactionState,
            proposal.RetentionClass);
    }

    private static AiActionApprovalRequested ApprovalRequestedFromLowRiskRoute(
        ExecuteLowRiskAIAssistance command,
        CommandEnvelope envelope,
        LowRiskAiAssistanceExecutionRecord record)
    {
        AiActionRiskClassificationRecord classification = command.RiskClassification!;
        return new AiActionApprovalRequested(
            ApprovalIdFor(command.ProposalId),
            command.ProjectId,
            command.ProposalId,
            command.TaskIntentId,
            command.SourceMessageId,
            command.SourceConversationItemId,
            command.RequesterId,
            ActorType(envelope, "human"),
            record.GeneratedAtUtc.ToUniversalTime(),
            AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName,
            classification.CommandAllowlistVersion,
            classification.RiskClass,
            classification.RiskActionClasses.Select(AiRiskActionClassToken).ToArray(),
            RiskInputTupleRef(classification.InputTuple),
            record.PolicySnapshotId,
            "authorized",
            command.SourceEvidenceReferences,
            Enumerable.Repeat(ApprovalEvidenceFreshness.Fresh, command.SourceEvidenceReferences.Count).ToArray(),
            command.AuthorizedContextReferences,
            [],
            classification.RequesterAuthorityClass,
            "metadata_only",
            record.GeneratedSummaryRedactionState,
            command.ExpectedProposalSourceVersion + 1,
            command.CorrelationId,
            command.RedactionState,
            command.RetentionClass);
    }

    private static string ApprovalIdFor(string proposalId)
        => $"approval:{proposalId}";

    private static string ProjectIdFromResources(IReadOnlyList<string> affectedResources)
    {
        string? project = affectedResources.FirstOrDefault(static value => value.StartsWith("project:", StringComparison.Ordinal));
        return string.IsNullOrWhiteSpace(project) ? "unavailable" : project["project:".Length..];
    }

    private static IReadOnlyList<ApprovalEvidenceFreshness> EvidenceFreshnessFor(
        IReadOnlyList<string> evidenceReferences,
        IReadOnlyDictionary<string, string>? metadata)
        => evidenceReferences
            .Select(reference => EvidenceFreshnessFor(reference, metadata))
            .ToArray();

    private static ApprovalEvidenceFreshness EvidenceFreshnessFor(
        string evidenceReference,
        IReadOnlyDictionary<string, string>? metadata)
    {
        if (metadata is null ||
            !metadata.TryGetValue($"evidence:{evidenceReference}:freshness", out string? value))
        {
            return ApprovalEvidenceFreshness.Expired;
        }

        return value switch
        {
            "fresh" => ApprovalEvidenceFreshness.Fresh,
            "stale" => ApprovalEvidenceFreshness.Stale,
            "expired" => ApprovalEvidenceFreshness.Expired,
            _ => ApprovalEvidenceFreshness.Expired,
        };
    }

    private static string? ApprovalDisabledReason(ApprovalDecisionKind decision, AiActionApprovalRequested request)
        => decision is ApprovalDecisionKind.Approve &&
            (request.EvidenceFreshnessStates.Count != request.EvidenceReferences.Count ||
                request.EvidenceFreshnessStates.Any(static state => state is ApprovalEvidenceFreshness.Expired))
                ? "evidence-expired"
                : null;

    /// <summary>Pure owner scope/revision/freshness validation reused by pre-effect admission.</summary>
    internal static string? ValidateApprovedExecutionApproval(
        ExecuteApprovedAIAction command,
        AiActionApprovalRequested request,
        AiActionApprovalDecisionRecorded decision)
    {
        if (!string.Equals(request.ProjectId, command.ProjectId, StringComparison.Ordinal) ||
            !string.Equals(request.ProposalId, command.ProposalId, StringComparison.Ordinal) ||
            !string.Equals(request.TaskIntentId, command.TaskIntentId, StringComparison.Ordinal) ||
            !string.Equals(request.SourceMessageId, command.SourceMessageId, StringComparison.Ordinal) ||
            !string.Equals(request.SourceConversationItemId, command.SourceConversationItemId, StringComparison.Ordinal) ||
            !string.Equals(request.RequesterId, command.RequesterId, StringComparison.Ordinal))
        {
            return ChatBotRefusalReasonCodes.ApprovedCommandScopeExceeded;
        }

        if (!string.Equals(request.CommandName, command.CommandName, StringComparison.Ordinal))
        {
            return ChatBotRefusalReasonCodes.ApprovedCommandScopeExceeded;
        }

        if (!string.Equals(request.CommandAllowlistVersion, command.CommandAllowlistVersion, StringComparison.Ordinal))
        {
            return ChatBotRefusalReasonCodes.CommandNotAllowlisted;
        }

        if (request.SourceVersion != command.ExpectedProposalSourceVersion ||
            decision.ExpectedApprovalSourceVersion != request.SourceVersion)
        {
            return ChatBotRefusalReasonCodes.ApprovalStateInvalid;
        }

        if (decision.SourceVersion != command.ExpectedApprovalSourceVersion)
        {
            return ChatBotRefusalReasonCodes.ApprovalStateInvalid;
        }

        if (!string.Equals(decision.ProjectId, command.ProjectId, StringComparison.Ordinal) ||
            !string.Equals(decision.ProposalId, command.ProposalId, StringComparison.Ordinal) ||
            !string.Equals(decision.SourceMessageId, command.SourceMessageId, StringComparison.Ordinal))
        {
            return ChatBotRefusalReasonCodes.ApprovalStateInvalid;
        }

        if (decision.DecisionKind is not ApprovalDecisionKind.Approve)
        {
            return ChatBotRefusalReasonCodes.ApprovalStateInvalid;
        }

        if (request.EvidenceFreshnessStates.Count != request.EvidenceReferences.Count ||
            request.EvidenceFreshnessStates.Any(static state => state is not ApprovalEvidenceFreshness.Fresh))
        {
            return ChatBotRefusalReasonCodes.EvidenceExpired;
        }

        if (!EquivalentMetadata(command.SourceEvidenceReferences, request.EvidenceReferences) ||
            !EquivalentMetadata(command.AffectedResourceReferences, request.AffectedResourceReferences) ||
            !EquivalentMetadata(command.RecipientReferences, request.RecipientReferences))
        {
            return ChatBotRefusalReasonCodes.ApprovedCommandScopeExceeded;
        }

        return null;
    }

    private static bool EquivalentMetadata(IReadOnlyList<string> left, IReadOnlyList<string> right)
        => left.Order(StringComparer.Ordinal).SequenceEqual(right.Order(StringComparer.Ordinal), StringComparer.Ordinal);

    private static bool IsEquivalentApprovedExecution(
        ExecuteApprovedAIAction command,
        ApprovedAiActionExecutionStarted existing)
        => string.Equals(existing.ProjectId, command.ProjectId, StringComparison.Ordinal) &&
            string.Equals(existing.ProposalId, command.ProposalId, StringComparison.Ordinal) &&
            string.Equals(existing.ApprovalId, command.ApprovalId, StringComparison.Ordinal) &&
            string.Equals(existing.TaskIntentId, command.TaskIntentId, StringComparison.Ordinal) &&
            string.Equals(existing.SourceMessageId, command.SourceMessageId, StringComparison.Ordinal) &&
            string.Equals(existing.RequesterId, command.RequesterId, StringComparison.Ordinal) &&
            string.Equals(existing.CommandName, command.CommandName, StringComparison.Ordinal) &&
            string.Equals(existing.CommandAllowlistVersion, command.CommandAllowlistVersion, StringComparison.Ordinal) &&
            existing.ExpectedApprovalSourceVersion == command.ExpectedApprovalSourceVersion &&
            existing.ExpectedProposalSourceVersion == command.ExpectedProposalSourceVersion;

    private static bool EquivalentInvalidation(
        AiActionProposalInvalidatedByCorrection existing,
        AiActionProposalInvalidatedByCorrection incoming)
        => string.Equals(existing.ProposalId, incoming.ProposalId, StringComparison.Ordinal) &&
            string.Equals(existing.ApprovalId, incoming.ApprovalId, StringComparison.Ordinal) &&
            string.Equals(existing.TaskIntentId, incoming.TaskIntentId, StringComparison.Ordinal) &&
            string.Equals(existing.SourceMessageId, incoming.SourceMessageId, StringComparison.Ordinal) &&
            string.Equals(existing.SourceConversationItemId, incoming.SourceConversationItemId, StringComparison.Ordinal) &&
            string.Equals(existing.RequesterId, incoming.RequesterId, StringComparison.Ordinal) &&
            string.Equals(existing.ProjectId, incoming.ProjectId, StringComparison.Ordinal) &&
            string.Equals(existing.AssociationId, incoming.AssociationId, StringComparison.Ordinal) &&
            string.Equals(existing.CorrectionId, incoming.CorrectionId, StringComparison.Ordinal) &&
            string.Equals(existing.CorrectedEvidenceState, incoming.CorrectedEvidenceState, StringComparison.Ordinal) &&
            existing.EvidenceSnapshotSourceVersion == incoming.EvidenceSnapshotSourceVersion &&
            string.Equals(existing.CorrelationId, incoming.CorrelationId, StringComparison.Ordinal) &&
            string.Equals(existing.RedactionState, incoming.RedactionState, StringComparison.Ordinal) &&
            string.Equals(existing.RetentionClass, incoming.RetentionClass, StringComparison.Ordinal);

    private static DomainResult RejectApprovalDecision(
        string approvalId,
        string proposalId,
        string reasonCode,
        long? expectedSourceVersion,
        string correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new AiActionApprovalDecisionRejected(approvalId, proposalId, reasonCode, expectedSourceVersion, correlationId),
        });

    private static DomainResult RejectProposalInvalidation(
        MarkAiActionProposalInvalidatedByCorrection command,
        string reasonCode,
        long? evidenceSnapshotSourceVersion)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new AiActionProposalInvalidationRejected(
                SafeRejectionToken(command.ProposalId),
                SafeOptionalRejectionToken(command.ApprovalId),
                reasonCode,
                evidenceSnapshotSourceVersion,
                SafeRejectionToken(command.CorrelationId)),
        });

    private static DomainResult RejectApprovedAiExecution(
        ExecuteApprovedAIAction command,
        string reasonCode,
        long? expectedApprovalSourceVersion)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new ApprovedAiActionExecutionRejected(
                SafeRejectionToken(command.ExecutionId),
                SafeRejectionToken(command.ProposalId),
                SafeRejectionToken(command.ApprovalId),
                SafeRejectionToken(command.ProjectId),
                SafeRejectionToken(command.TaskIntentId),
                SafeRejectionToken(command.SourceMessageId),
                SafeOptionalRejectionToken(command.SourceConversationItemId),
                SafeRejectionToken(command.RequesterId),
                SafeRejectionToken(command.CommandName),
                SafeRejectionToken(command.CommandAllowlistVersion),
                reasonCode,
                expectedApprovalSourceVersion,
                SafeRejectionToken(command.CorrelationId),
                SafeOptionalRejectionToken(command.PolicySnapshotId),
                SafeRejectionToken(command.RedactionState),
                SafeRejectionToken(command.RetentionClass)),
        });

    /// <summary>Builds the persisted approval binding for the classified command, effect, requester authority and policy class.</summary>
    internal static string RiskInputTupleRef(AiActionRiskInputTuple? tuple)
        => tuple is null
            ? "tuple:unavailable"
            : $"tuple:{tuple.IntendedCommandName}:{tuple.EffectSurface}:{tuple.RequesterAuthorityClass}:{tuple.TenantPolicyClassification}";

    /// <summary>Maps each persisted approval effect to its closed wire token.</summary>
    internal static string AiRiskActionClassToken(AiActionRiskActionClass value)
        => value switch
        {
            AiActionRiskActionClass.ModifiesState => "modifies-state",
            AiActionRiskActionClass.ExposesFiles => "exposes-files",
            AiActionRiskActionClass.SendsExternal => "sends-external",
            AiActionRiskActionClass.CreatesTasks => "creates-tasks",
            AiActionRiskActionClass.InvokesTools => "invokes-tools",
            AiActionRiskActionClass.ActsOnBehalf => "acts-on-behalf",
            _ => "unknown",
        };

    private static bool IsValidTransitionIdentity(string projectId, string taskIntentId, string sourceMessageId, string transitionId, string correlationId)
        => IsSafeMetadataToken(projectId) &&
            IsSafeMetadataToken(taskIntentId) &&
            IsSafeMetadataToken(sourceMessageId) &&
            IsSafeMetadataToken(transitionId) &&
            IsSafeMetadataToken(correlationId);

    private static bool IsAssociationPolicyChange(SubmitTenantPolicyChange command, string aggregateId)
        => aggregateId == TenantPolicySnapshotHistory.AssociationStreamId ||
            command.PolicyChangeId == TenantPolicySnapshotHistory.AssociationStreamId ||
            command.ChangedKnobIds?.Any(TenantPolicySchema.IsAssociationKnob) == true ||
            command.ChangeSet?.Values?.Any(value => TenantPolicySchema.IsAssociationKnob(value?.KnobId)) == true ||
            command.RollbackPolicySnapshotId is not null || command.EvaluationRunReference is not null || command.ExpiresAtUtc is not null;

    private static bool IsAssociationPolicyApproval(ApproveTenantPolicyChange command, GovernedOperationState? state, string aggregateId)
        => aggregateId == TenantPolicySnapshotHistory.AssociationStreamId ||
            command.PolicyChangeId == TenantPolicySnapshotHistory.AssociationStreamId ||
            command.ChangedKnobIds?.Any(TenantPolicySchema.IsAssociationKnob) == true ||
            command.PolicyChangeId is not null && state?.TenantPolicyPendingApprovals.TryGetValue(command.PolicyChangeId, out var prior) == true &&
                prior.ChangedKnobIds.Any(TenantPolicySchema.IsAssociationKnob) ||
            command.PolicyFingerprint is not null || command.ExpiresAtUtc is not null || command.RollbackPolicySnapshotId is not null ||
            command.EvaluationRunReference is not null || command.Justification is not null;

    private static bool IsValidTenantPolicyChange(SubmitTenantPolicyChange command)
        => IsSafeMetadataToken(command.PolicyChangeId) &&
            IsSafeMetadataToken(command.SourcePolicySnapshotId) &&
            IsSafeMetadataToken(command.ProposedPolicySnapshotId) &&
            command.SourceVersion >= 0 &&
            command.ChangedKnobIds is { Count: > 0 } &&
            command.ChangedKnobIds.All(static knob => TenantPolicySchema.TryGetDefinition(knob, out _)) &&
            command.ChangeSet?.Values is { Count: > 0 } &&
            command.ChangedKnobIds.ToHashSet(StringComparer.Ordinal).SetEquals(command.ChangeSet.Values.Select(static value => value.KnobId)) &&
            TenantPolicySchema.Validate(command.ChangeSet).IsValid &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            TenantPolicySchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId) &&
            IsSafeMetadataToken(command.OldValueFingerprint) &&
            IsSafeMetadataToken(command.NewValueFingerprint);

    private static bool IsValidTenantPolicyApproval(ApproveTenantPolicyChange command)
        => IsSafeMetadataToken(command.PolicyChangeId) &&
            IsSafeMetadataToken(command.PendingPolicySnapshotId) &&
            IsSafeMetadataToken(command.ActivatedPolicySnapshotId) &&
            command.SourceVersion >= 0 &&
            command.ChangedKnobIds is { Count: > 0 } &&
            command.ChangedKnobIds.All(static knob => TenantPolicySchema.TryGetDefinition(knob, out _)) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            TenantPolicySchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidNotificationRoutingChange(SubmitNotificationRoutingChange command)
        => IsSafeMetadataToken(command.RoutingChangeId) &&
            IsSafeMetadataToken(command.SourceRoutingSnapshotId) &&
            IsSafeMetadataToken(command.ProposedRoutingSnapshotId) &&
            command.SourceVersion >= 0 &&
            command.ChangeSet is not null &&
            NotificationRoutingSchema.Validate(command.ChangeSet).IsValid &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            NotificationRoutingSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId) &&
            NotificationRoutingSchema.IsSafeFingerprint(command.OldRoutingFingerprint) &&
            NotificationRoutingSchema.IsSafeFingerprint(command.NewRoutingFingerprint);

    private static bool IsValidMailboxSourceDisable(SubmitMailboxSourceDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.MailboxSourceRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == MailboxSourceControlState.Active &&
            command.NewState == MailboxSourceControlState.Disabled &&
            MailboxSourceControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidMailboxSourceDisableApproval(ApproveMailboxSourceDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.MailboxSourceRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == MailboxSourceControlState.Active &&
            command.NewState == MailboxSourceControlState.Disabled &&
            MailboxSourceControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidServiceClientDisable(SubmitServiceClientDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.ServiceClientRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == ServiceClientControlState.Active &&
            command.NewState == ServiceClientControlState.Disabled &&
            ServiceClientControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidServiceClientDisableApproval(ApproveServiceClientDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.ServiceClientRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == ServiceClientControlState.Active &&
            command.NewState == ServiceClientControlState.Disabled &&
            ServiceClientControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidAiActorDisable(SubmitAiActorDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.AiActorRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == AiActorControlState.Active &&
            command.NewState == AiActorControlState.Disabled &&
            AiActorControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidAiActorDisableApproval(ApproveAiActorDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.AiActorRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == AiActorControlState.Active &&
            command.NewState == AiActorControlState.Disabled &&
            AiActorControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidCommandCapabilityDisable(SubmitCommandCapabilityDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.CommandCapabilityRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == CommandCapabilityControlState.Active &&
            command.NewState == CommandCapabilityControlState.Disabled &&
            CommandCapabilityControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidCommandCapabilityDisableApproval(ApproveCommandCapabilityDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.CommandCapabilityRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == CommandCapabilityControlState.Active &&
            command.NewState == CommandCapabilityControlState.Disabled &&
            CommandCapabilityControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidOutboundChannelDisable(SubmitOutboundChannelDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.OutboundChannelRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == OutboundChannelControlState.Active &&
            command.NewState == OutboundChannelControlState.Disabled &&
            OutboundChannelControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidOutboundChannelDisableApproval(ApproveOutboundChannelDisable command)
        => IsSafeMetadataToken(command.DisableChangeId) &&
            IsSafeMetadataToken(command.OutboundChannelRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == OutboundChannelControlState.Active &&
            command.NewState == OutboundChannelControlState.Disabled &&
            OutboundChannelControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidOutboundChannelQuarantine(SubmitOutboundChannelQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.OutboundChannelRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == OutboundChannelControlState.Active &&
            command.NewState == OutboundChannelControlState.Quarantined &&
            OutboundChannelControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidOutboundChannelQuarantineApproval(ApproveOutboundChannelQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.OutboundChannelRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == OutboundChannelControlState.Active &&
            command.NewState == OutboundChannelControlState.Quarantined &&
            OutboundChannelControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidCommandCapabilityQuarantine(SubmitCommandCapabilityQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.CommandCapabilityRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == CommandCapabilityControlState.Active &&
            command.NewState == CommandCapabilityControlState.Quarantined &&
            CommandCapabilityControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidCommandCapabilityQuarantineApproval(ApproveCommandCapabilityQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.CommandCapabilityRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == CommandCapabilityControlState.Active &&
            command.NewState == CommandCapabilityControlState.Quarantined &&
            CommandCapabilityControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidAiActorQuarantine(SubmitAiActorQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.AiActorRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == AiActorControlState.Active &&
            command.NewState == AiActorControlState.Quarantined &&
            AiActorControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidAiActorQuarantineApproval(ApproveAiActorQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.AiActorRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == AiActorControlState.Active &&
            command.NewState == AiActorControlState.Quarantined &&
            AiActorControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidServiceClientQuarantine(SubmitServiceClientQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.ServiceClientRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == ServiceClientControlState.Active &&
            command.NewState == ServiceClientControlState.Quarantined &&
            ServiceClientControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidServiceClientQuarantineApproval(ApproveServiceClientQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.ServiceClientRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == ServiceClientControlState.Active &&
            command.NewState == ServiceClientControlState.Quarantined &&
            ServiceClientControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidMailboxSourceQuarantine(SubmitMailboxSourceQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.MailboxSourceRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldState == MailboxSourceControlState.Active &&
            command.NewState == MailboxSourceControlState.Quarantined &&
            MailboxSourceControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidMailboxSourceQuarantineApproval(ApproveMailboxSourceQuarantine command)
        => IsSafeMetadataToken(command.QuarantineChangeId) &&
            IsSafeMetadataToken(command.MailboxSourceRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            IsSafeMetadataToken(command.ApproverRef) &&
            !string.Equals(command.RequesterRef, command.ApproverRef, StringComparison.Ordinal) &&
            command.SourceVersion >= 0 &&
            command.OldState == MailboxSourceControlState.Active &&
            command.NewState == MailboxSourceControlState.Quarantined &&
            MailboxSourceControlSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidMailboxSourceRateLimit(SubmitMailboxSourceRateLimit command)
        => IsSafeMetadataToken(command.RateLimitChangeId) &&
            IsSafeMetadataToken(command.MailboxSourceRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldBudget >= MailboxRateLimitBounds.Minimum &&
            command.NewBudget >= MailboxRateLimitBounds.Minimum &&
            Enum.IsDefined(command.Window) &&
            MailboxSourceRateLimitSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidServiceClientRateLimit(SubmitServiceClientRateLimit command)
        => IsSafeMetadataToken(command.RateLimitChangeId) &&
            IsSafeMetadataToken(command.ServiceClientRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldBudget >= ServiceClientRateLimitBounds.Minimum &&
            command.NewBudget >= ServiceClientRateLimitBounds.Minimum &&
            Enum.IsDefined(command.Window) &&
            ServiceClientRateLimitSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidAiActorRateLimit(SubmitAiActorRateLimit command)
        => IsSafeMetadataToken(command.RateLimitChangeId) &&
            IsSafeMetadataToken(command.AiActorRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldBudget >= AiActorRateLimitBounds.Minimum &&
            command.NewBudget >= AiActorRateLimitBounds.Minimum &&
            Enum.IsDefined(command.Window) &&
            AiActorRateLimitSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidCommandCapabilityRateLimit(SubmitCommandCapabilityRateLimit command)
        => IsSafeMetadataToken(command.RateLimitChangeId) &&
            IsSafeMetadataToken(command.CommandCapabilityRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldBudget >= CommandCapabilityRateLimitBounds.Minimum &&
            command.NewBudget >= CommandCapabilityRateLimitBounds.Minimum &&
            Enum.IsDefined(command.Window) &&
            CommandCapabilityRateLimitSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static bool IsValidOutboundChannelRateLimit(SubmitOutboundChannelRateLimit command)
        => IsSafeMetadataToken(command.RateLimitChangeId) &&
            IsSafeMetadataToken(command.OutboundChannelRef) &&
            IsSafeMetadataToken(command.ReasonCode) &&
            IsSafeMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.RequesterRef) &&
            command.SourceVersion >= 0 &&
            command.OldBudget >= OutboundChannelRateLimitBounds.Minimum &&
            command.NewBudget >= OutboundChannelRateLimitBounds.Minimum &&
            Enum.IsDefined(command.Window) &&
            OutboundChannelRateLimitSchemaVersions.IsKnown(command.SchemaVersion) &&
            IsSafeMetadataToken(command.CorrelationId);

    private static string? ValidateCapturedRecord(string tenantId, string projectId, string sourceMessageId, long expectedSourceVersion, TaskIntentRecord record)
    {
        if (!string.Equals(record.TenantId, tenantId, StringComparison.Ordinal) ||
            !string.Equals(record.ProjectId, projectId, StringComparison.Ordinal) ||
            !string.Equals(record.SourceMessageId, sourceMessageId, StringComparison.Ordinal))
        {
            return TaskIntentReasonCodes.MissingCapturedIntent;
        }

        if (record.SourceVersion != expectedSourceVersion)
        {
            return TaskIntentReasonCodes.SourceVersionMismatch;
        }

        if (record.State is TaskIntentState.Converted)
        {
            return TaskIntentReasonCodes.AlreadyConverted;
        }

        if (record.State is TaskIntentState.NotActionable or TaskIntentState.Duplicate or TaskIntentState.AlreadyHandled or TaskIntentState.OutOfScope)
        {
            return TaskIntentReasonCodes.TerminalState;
        }

        if (record.State is not TaskIntentState.Captured)
        {
            return TaskIntentReasonCodes.UnsupportedTransition;
        }

        if (record.ConversionReadinessBlocked)
        {
            return TaskIntentReasonCodes.StaleCorrectedContext;
        }

        return null;
    }

    private static bool IsValidDuplicatePredecessor(MarkTaskIntentDisposition command, GovernedOperationState state, string tenantId)
        => !string.IsNullOrWhiteSpace(command.PredecessorTaskIntentId) &&
            !string.Equals(command.PredecessorTaskIntentId, command.TaskIntentId, StringComparison.Ordinal) &&
            state.TaskIntents.TryGetValue(command.PredecessorTaskIntentId, out TaskIntentRecord? predecessor) &&
            string.Equals(predecessor.TenantId, tenantId, StringComparison.Ordinal) &&
            string.Equals(predecessor.ProjectId, command.ProjectId, StringComparison.Ordinal);

    private static bool TryDispositionState(string value, out TaskIntentState state)
    {
        state = value switch
        {
            "not-actionable" => TaskIntentState.NotActionable,
            "duplicate" => TaskIntentState.Duplicate,
            "already-handled" => TaskIntentState.AlreadyHandled,
            "out-of-scope" => TaskIntentState.OutOfScope,
            _ => default,
        };
        return state is TaskIntentState.NotActionable or TaskIntentState.Duplicate or TaskIntentState.AlreadyHandled or TaskIntentState.OutOfScope;
    }

    private static DomainResult RejectTransition(string taskIntentId, string projectId, string transitionId, string reasonCode, long? sourceVersion, string correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new TaskIntentTransitionRejected(taskIntentId, projectId, transitionId, reasonCode, sourceVersion, correlationId),
        });

    private static DomainResult RejectTenantPolicyChange(string? policyChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new TenantPolicyChangeRejected(
                SafeRejectionToken(policyChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectMailboxSourceDisable(string? disableChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new MailboxSourceDisableRejected(
                SafeRejectionToken(disableChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectServiceClientDisable(string? disableChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new ServiceClientDisableRejected(
                SafeRejectionToken(disableChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectAiActorDisable(string? disableChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new AiActorDisableRejected(
                SafeRejectionToken(disableChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectCommandCapabilityDisable(string? disableChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new CommandCapabilityDisableRejected(
                SafeRejectionToken(disableChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectOutboundChannelDisable(string? disableChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new OutboundChannelDisableRejected(
                SafeRejectionToken(disableChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectOutboundChannelQuarantine(string? quarantineChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new OutboundChannelQuarantineRejected(
                SafeRejectionToken(quarantineChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectCommandCapabilityQuarantine(string? quarantineChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new CommandCapabilityQuarantineRejected(
                SafeRejectionToken(quarantineChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectAiActorQuarantine(string? quarantineChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new AiActorQuarantineRejected(
                SafeRejectionToken(quarantineChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectServiceClientQuarantine(string? quarantineChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new ServiceClientQuarantineRejected(
                SafeRejectionToken(quarantineChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectMailboxSourceQuarantine(string? quarantineChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new MailboxSourceQuarantineRejected(
                SafeRejectionToken(quarantineChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectMailboxSourceRateLimit(string? rateLimitChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new MailboxSourceRateLimitRejected(
                SafeRejectionToken(rateLimitChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectServiceClientRateLimit(string? rateLimitChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new ServiceClientRateLimitRejected(
                SafeRejectionToken(rateLimitChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectAiActorRateLimit(string? rateLimitChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new AiActorRateLimitRejected(
                SafeRejectionToken(rateLimitChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectCommandCapabilityRateLimit(string? rateLimitChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new CommandCapabilityRateLimitRejected(
                SafeRejectionToken(rateLimitChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectOutboundChannelRateLimit(string? rateLimitChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new OutboundChannelRateLimitRejected(
                SafeRejectionToken(rateLimitChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static DomainResult RejectNotificationRoutingChange(string? routingChangeId, string reasonCode, long? sourceVersion, string? correlationId)
        => DomainResult.Rejection(new IRejectionEvent[]
        {
            new NotificationRoutingChangeRejected(
                SafeRejectionToken(routingChangeId),
                reasonCode,
                sourceVersion,
                SafeRejectionToken(correlationId)),
        });

    private static bool IsSafeMetadataToken(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 280 &&
            value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    private static bool IsSafeOptionalMetadataToken(string? value)
        => value is null || IsSafeMetadataToken(value);

    private static string SafeRejectionToken(string? value)
        => IsSafeMetadataToken(value) ? value! : "unavailable";

    private static string? SafeOptionalRejectionToken(string? value)
        => IsSafeOptionalMetadataToken(value) ? value : null;

    private static bool AllSafeMetadataTokens(IReadOnlyList<string> values)
        => values.All(static value => IsSafeMetadataToken(value));

    private static bool IsValidAuthenticity(MailboxAuthenticityMetadata? authenticity)
        => authenticity is null ||
            authenticity.AuthenticationResults is not null &&
            authenticity.HeaderInspection is not null &&
            IsSafeOptionalMetadataToken(authenticity.AuthenticationResults.CompositeAuthenticationReason) &&
            IsValidSelectedHeaders(authenticity.AuthenticationResults.AuthenticationResultsHeaders, "Authentication-Results") &&
            IsValidSelectedHeaders(authenticity.HeaderInspection.AuthenticationResultsHeaders, "Authentication-Results") &&
            IsValidSelectedHeaders(authenticity.HeaderInspection.ReceivedHeaders, "Received") &&
            authenticity.HeaderInspection.Discrepancies is not null &&
            authenticity.HeaderInspection.Discrepancies.Count <= 32 &&
            authenticity.HeaderInspection.Discrepancies.Distinct().Count() == authenticity.HeaderInspection.Discrepancies.Count &&
            (authenticity.StrictnessPolicy is null ||
                IsSafeMetadataToken(authenticity.StrictnessPolicy.PolicyVersion) &&
                IsSafeMetadataToken(authenticity.StrictnessPolicy.ReasonCode));

    private static bool IsValidDelegatedSender(MailboxDelegatedSenderSnapshot? delegatedSender)
        => delegatedSender is null ||
            delegatedSender.EvidenceRefs is not null &&
            delegatedSender.Discrepancies is not null &&
            Enum.IsDefined(delegatedSender.State) &&
            delegatedSender.EvidenceRefs.Count > 0 &&
            delegatedSender.EvidenceRefs.Count <= 32 &&
            delegatedSender.Discrepancies.Count <= 32 &&
            delegatedSender.EvidenceRefs.Distinct(StringComparer.Ordinal).Count() == delegatedSender.EvidenceRefs.Count &&
            delegatedSender.Discrepancies.Distinct().Count() == delegatedSender.Discrepancies.Count &&
            delegatedSender.EvidenceRefs.All(IsSafeMetadataToken) &&
            IsSafeParticipant(delegatedSender.Delegate) &&
            IsSafeParticipant(delegatedSender.PrincipalFor) &&
            IsConsistentDelegatedSenderState(delegatedSender);

    private static bool IsValidExternalSender(MailboxExternalSenderPosture? externalSender)
        => externalSender is null ||
            externalSender.EvidenceRefs is not null &&
            Enum.IsDefined(externalSender.PartyResolutionState) &&
            externalSender.EvidenceRefs.Count > 0 &&
            externalSender.EvidenceRefs.Count <= 32 &&
            externalSender.EvidenceRefs.Distinct(StringComparer.Ordinal).Count() == externalSender.EvidenceRefs.Count &&
            externalSender.EvidenceRefs.All(IsSafeMetadataToken) &&
            IsSafeOptionalMetadataToken(externalSender.ResolvedPartyRef) &&
            IsConsistentExternalSenderState(externalSender);

    private static bool IsConsistentDelegatedSenderState(MailboxDelegatedSenderSnapshot delegatedSender)
        => delegatedSender.State switch
        {
            MailboxDelegatedSenderState.Delegated or MailboxDelegatedSenderState.Ambiguous =>
                delegatedSender.Delegate is not null &&
                delegatedSender.PrincipalFor is not null &&
                !string.Equals(delegatedSender.Delegate.Address, delegatedSender.PrincipalFor.Address, StringComparison.OrdinalIgnoreCase),
            MailboxDelegatedSenderState.NotDelegated or MailboxDelegatedSenderState.NotSupplied =>
                delegatedSender.Delegate is null &&
                delegatedSender.PrincipalFor is null,
            _ => false,
        };

    private static bool IsConsistentExternalSenderState(MailboxExternalSenderPosture externalSender)
        => externalSender.ExternalSender
            ? externalSender.PartyResolutionState is
                MailboxPartyResolutionState.ResolvedExternal or
                MailboxPartyResolutionState.Unresolved or
                MailboxPartyResolutionState.Ambiguous or
                MailboxPartyResolutionState.Unavailable
            : externalSender.PartyResolutionState == MailboxPartyResolutionState.ResolvedInternal &&
                !string.IsNullOrWhiteSpace(externalSender.ResolvedPartyRef);

    private static bool IsSafeParticipant(MailboxParticipantIdentity? participant)
        => participant is null ||
            IsSafeMailboxAddress(participant.Address) &&
            IsSafeOptionalDisplayName(participant.DisplayName);

    private static bool IsSafeMailboxAddress(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 320 &&
            value.All(static character =>
                char.IsAsciiLetterOrDigit(character) ||
                character is '@' or '.' or '-' or '_' or '+');

    private static bool IsSafeOptionalDisplayName(string? value)
        => value is null ||
            value.Length <= 320 &&
            value.All(static character => !char.IsControl(character));

    private static bool IsValidSelectedHeaders(IReadOnlyList<MailboxSelectedHeaderSnapshot>? headers, string expectedName)
        => headers is not null &&
            headers.Count <= 64 &&
            headers.Select(static (header, index) => (header, index))
                .All(item => item.header is not null &&
                    item.header.Ordinal == item.index &&
                    string.Equals(item.header.Name, expectedName, StringComparison.Ordinal));

    private static bool IsSafeOptionalMetadataMap(IReadOnlyDictionary<string, string>? values)
        => values is null ||
            values.Count <= 32 &&
            values.All(static item => IsSafeMetadataToken(item.Key) && IsSafeMetadataToken(item.Value));

    private static string? MetadataValue(IReadOnlyDictionary<string, string>? values, string key)
        => values is not null &&
            values.TryGetValue(key, out string? value) &&
            IsSafeMetadataToken(value)
                ? value
                : null;

    private static long? MetadataLong(IReadOnlyDictionary<string, string>? values, string key)
        => values is not null &&
            values.TryGetValue(key, out string? value) &&
            long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long parsed) &&
            parsed > 0
                ? parsed
                : null;

    private static bool IsSafeClassification(AiActionRiskClassificationRecord? classification, ProposeAIAction command)
        => IsSafeClassificationMetadata(classification) &&
            string.Equals(classification!.InputTuple.IntendedCommandName, command.IntendedCommandName, StringComparison.Ordinal);

    /// <summary>Validates the persisted classifier result's bounded metadata contract without granting execution authority.</summary>
    internal static bool IsSafeClassificationMetadata(AiActionRiskClassificationRecord? classification)
        => classification is not null &&
            !classification.Rejected &&
            classification.RiskClass is AiActionRiskClass.LowRisk or AiActionRiskClass.ApprovalRequired &&
            classification.RiskActionClasses is not null &&
            classification.RiskActionClasses.Count <= 16 &&
            classification.RiskActionClasses.All(IsKnownAiActionRiskActionClass) &&
            IsSafeMetadataToken(classification.ClassifierVersion) &&
            classification.InputTuple is not null &&
            IsSafeMetadataToken(classification.InputTuple.IntendedCommandName) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.EffectSurface) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.TenantPolicyClassification) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.RequesterAuthorityClass) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.PolicySnapshotId) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.CommandAllowlistVersion) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.AllowlistMetadataState) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.ProjectAuthorizationState) &&
            IsSafeMetadataToken(classification.InputTuple.CorrelationId) &&
            IsSafeOptionalMetadataToken(classification.PolicySnapshotId) &&
            IsSafeMetadataToken(classification.CommandAllowlistVersion) &&
            IsSafeMetadataToken(classification.RequesterAuthorityClass) &&
            IsSafeMetadataToken(classification.ReasonCode) &&
            IsSafeMetadataToken(classification.RedactionState) &&
            IsSafeMetadataToken(classification.RetentionClass) &&
            IsSafeMetadataToken(classification.SchemaVersion) &&
            IsSafeMetadataToken(classification.CorrelationId) &&
            IsSafeOptionalMetadataToken(classification.IndeterminateReason) &&
            classification.ProducedAtUtc != default;

    private static bool TryCreateComposerOriginTaskIntent(ProposeAIAction command, CommandEnvelope envelope, out TaskIntentRecord record)
    {
        record = null!;

        string? composerOrigin = MetadataValue(command.ProposalInputMetadata, "composerOrigin");
        string? textFingerprint = MetadataValue(command.ProposalInputMetadata, "textFingerprint");
        string? textLength = MetadataValue(command.ProposalInputMetadata, "textLength");
        if (!string.Equals(composerOrigin, "ui", StringComparison.Ordinal) ||
            !string.Equals(command.IntendedCommandName, "Project.AppendConversationMessage", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(textFingerprint) ||
            string.IsNullOrWhiteSpace(textLength) ||
            !command.EvidenceReferences.Contains($"composer:{textFingerprint}", StringComparer.Ordinal))
        {
            return false;
        }

        record = new TaskIntentRecord(
            command.TaskIntentId,
            envelope.TenantId,
            command.ProjectId,
            command.SourceMessageId,
            command.RequesterId,
            "composer-ask-ai-request",
            ProjectConversationDetectedActionKind.RequestAction,
            command.EvidenceReferences
                .Select(static reference => new TaskIntentSourceEvidenceOffset(reference, null, null, "composer"))
                .ToArray(),
            "ui-composer.m0.v1",
            1,
            DateTimeOffset.UtcNow,
            TaskIntentState.Captured,
            command.SchemaVersion,
            TaskIntentReasonCodes.Captured,
            "ui-composer",
            command.RedactionState,
            command.RetentionClass,
            command.ExpectedSourceVersion,
            command.CorrelationId,
            command.PolicySnapshotId,
            ConversionReadinessBlocked: false,
            SafeNextAction: "review-ai-action");
        return true;
    }

    private static bool IsSafeExecutionClassification(AiActionRiskClassificationRecord? classification)
        => classification is not null &&
            !classification.Rejected &&
            classification.RiskClass is AiActionRiskClass.LowRisk &&
            classification.RiskActionClasses is not null &&
            classification.RiskActionClasses.Count == 0 &&
            IsSafeMetadataToken(classification.ClassifierVersion) &&
            classification.InputTuple is not null &&
            string.Equals(classification.InputTuple.IntendedCommandName, AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName, StringComparison.Ordinal) &&
            string.Equals(classification.InputTuple.EffectSurface, "read-only", StringComparison.Ordinal) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.TenantPolicyClassification) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.RequesterAuthorityClass) &&
            IsSafeOptionalMetadataToken(classification.InputTuple.PolicySnapshotId) &&
            IsSafeMetadataToken(classification.InputTuple.CorrelationId) &&
            IsSafeMetadataToken(classification.CommandAllowlistVersion) &&
            IsSafeMetadataToken(classification.RequesterAuthorityClass) &&
            IsSafeMetadataToken(classification.ReasonCode) &&
            IsSafeMetadataToken(classification.RedactionState) &&
            IsSafeMetadataToken(classification.RetentionClass) &&
            IsSafeMetadataToken(classification.SchemaVersion) &&
            IsSafeMetadataToken(classification.CorrelationId) &&
            classification.ProducedAtUtc != default;

    private static bool IsSafeExecutionRecord(LowRiskAiAssistanceExecutionRecord? record, ExecuteLowRiskAIAssistance command)
        => record is not null &&
            string.Equals(record.ExecutionId, command.ExecutionId, StringComparison.Ordinal) &&
            string.Equals(record.ProposalId, command.ProposalId, StringComparison.Ordinal) &&
            record.Outcome is "success" or "failed" or "pending-approval" &&
            IsSafeMetadataToken(record.ProviderName) &&
            IsSafeMetadataToken(record.ModelVersion) &&
            record.GeneratedAtUtc != default &&
            record.SourceEvidenceIds is not null &&
            AllSafeMetadataTokens(record.SourceEvidenceIds) &&
            string.Equals(record.ContextPackageId, command.ContextPackageId, StringComparison.Ordinal) &&
            string.Equals(record.ContextPackageVersion, command.ContextPackageVersion, StringComparison.Ordinal) &&
            IsSafeMetadataToken(record.ContextRedactionState) &&
            IsSafeMetadataToken(record.PolicySnapshotId) &&
            IsSafeMetadataToken(record.PolicyReasonCode) &&
            IsSafeMetadataToken(record.AuditOperationId) &&
            IsSafeMetadataToken(record.AuditStatus) &&
            IsSafeMetadataToken(record.CorrelationId) &&
            IsSafeMetadataToken(record.GeneratedSummaryRedactionState) &&
            IsSafeMetadataToken(record.GeneratedContentVisibility) &&
            IsValidExecutionNextAction(record) &&
            IsSafeOptionalMetadataToken(record.FailureCode) &&
            IsSafeOptionalMetadataToken(record.Retryability) &&
            IsSafeMetadataToken(record.RedactionState) &&
            IsSafeMetadataToken(record.RetentionClass) &&
            IsSafeMetadataToken(record.SchemaVersion);

    private static bool IsSafeLowRiskAdmissionRecord(
        LowRiskAiAssistanceExecutionRecord? record,
        ExecuteLowRiskAIAssistance command)
        // A null record is the admitted execution path. The only terminal-looking record allowed on the public
        // command is the server-generated proposal-gate result; success/failure can enter only through the internal
        // persisted-event completion command.
        => record is null ||
            (string.Equals(record.Outcome, "pending-approval", StringComparison.Ordinal) &&
                IsSafeExecutionRecord(record, command));

    private static bool IsValidApprovedExecutionPayload(ExecuteApprovedAIAction command)
        => IsSafeMetadataToken(command.ProjectId) &&
            IsSafeMetadataToken(command.ProposalId) &&
            IsSafeMetadataToken(command.ApprovalId) &&
            IsSafeMetadataToken(command.TaskIntentId) &&
            IsSafeMetadataToken(command.SourceMessageId) &&
            IsSafeMetadataToken(command.RequesterId) &&
            IsSafeMetadataToken(command.CommandName) &&
            IsSafeMetadataToken(command.CommandAllowlistVersion) &&
            command.ExpectedApprovalSourceVersion > 0 &&
            command.ExpectedProposalSourceVersion > 0 &&
            IsSafeMetadataToken(command.CorrelationId) &&
            IsSafeMetadataToken(command.ExecutionId) &&
            IsSafeMetadataToken(command.TransitionId) &&
            command.SourceEvidenceReferences is { Count: > 0 } &&
            AllSafeMetadataTokens(command.SourceEvidenceReferences) &&
            command.AffectedResourceReferences is not null &&
            AllSafeMetadataTokens(command.AffectedResourceReferences) &&
            command.RecipientReferences is not null &&
            AllSafeMetadataTokens(command.RecipientReferences) &&
            IsSafeOptionalMetadataToken(command.SourceConversationItemId) &&
            IsSafeOptionalMetadataToken(command.PolicySnapshotId) &&
            IsSafeMetadataToken(command.ActionSummaryRedactionState) &&
            IsSafeMetadataToken(command.RedactionState) &&
            IsSafeMetadataToken(command.RetentionClass) &&
            IsSafeMetadataToken(command.SchemaVersion) &&
            IsSafeApprovedExecutionRecord(command.ExecutionRecord, command);

    private static bool IsSafeApprovedExecutionRecord(ApprovedAiActionExecutionRecord? record, ExecuteApprovedAIAction command)
        => record is not null &&
            string.Equals(record.ExecutionId, command.ExecutionId, StringComparison.Ordinal) &&
            string.Equals(record.ProposalId, command.ProposalId, StringComparison.Ordinal) &&
            string.Equals(record.ApprovalId, command.ApprovalId, StringComparison.Ordinal) &&
            string.Equals(record.CommandName, command.CommandName, StringComparison.Ordinal) &&
            string.Equals(record.CommandAllowlistVersion, command.CommandAllowlistVersion, StringComparison.Ordinal) &&
            record.Outcome is "success" or "failed" &&
            record.ExecutedAtUtc != default &&
            IsSafeMetadataToken(record.AuditOperationId) &&
            IsSafeMetadataToken(record.AuditStatus) &&
            IsSafeMetadataToken(record.CorrelationId) &&
            IsSafeMetadataToken(record.GeneratedContentVisibility) &&
            IsValidApprovedExecutionNextAction(record) &&
            IsSafeOptionalMetadataToken(record.FailureCode) &&
            IsSafeOptionalMetadataToken(record.Retryability) &&
            IsSafeMetadataToken(record.RedactionState) &&
            IsSafeMetadataToken(record.RetentionClass) &&
            IsSafeMetadataToken(record.SchemaVersion);

    private static bool IsValidApprovedExecutionNextAction(ApprovedAiActionExecutionRecord record)
        => record.Outcome switch
        {
            "success" => string.Equals(record.SafeNextAction, "none", StringComparison.Ordinal),
            "failed" => record.SafeNextAction is "review-ai-action" or "retry-later",
            _ => false,
        };

    private static bool IsCorrectionFailure(LowRiskAiAssistanceExecutionRecord record)
        => record is
        {
            Outcome: "failed",
            ProviderName: "blocked-by-correction",
            ModelVersion: "none",
            PolicyReasonCode: ChatBotRefusalReasonCodes.CorrectedContextInvalidated,
            FailureCode: ChatBotRefusalReasonCodes.CorrectedContextInvalidated,
            GeneratedContentVisibility: "blocked",
            Retryability: "retry-after-correction",
            SafeNextAction: "wait-for-propagation",
        };

    private static bool IsUntrustedInstructionFailure(LowRiskAiAssistanceExecutionRecord record)
        => record is
        {
            Outcome: "failed",
            ProviderName: "blocked-by-untrusted-instruction",
            ModelVersion: "none",
            PolicyReasonCode: ChatBotRefusalReasonCodes.UntrustedInstructionDetected,
            FailureCode: ChatBotRefusalReasonCodes.UntrustedInstructionDetected,
            GeneratedContentVisibility: "blocked",
            Retryability: "new-linked-request-required",
            SafeNextAction: ChatBotMessageNextActions.CorrectRequest,
        };

    private static bool IsValidExecutionNextAction(LowRiskAiAssistanceExecutionRecord record)
        => record.Outcome switch
        {
            "success" => string.Equals(record.SafeNextAction, "none", StringComparison.Ordinal),
            "failed" when IsCorrectionFailure(record) || IsUntrustedInstructionFailure(record) => true,
            "failed" or "pending-approval" => string.Equals(record.SafeNextAction, "review-ai-action", StringComparison.Ordinal),
            _ => false,
        };

    private static string AssistanceKindToken(LowRiskAiAssistanceKind kind)
        => kind switch
        {
            LowRiskAiAssistanceKind.SummarizeVisibleContext => "summarize-visible-context",
            LowRiskAiAssistanceKind.ExplainVisibleEvidence => "explain-visible-evidence",
            _ => "unknown",
        };

    private static bool IsKnownAiActionRiskActionClass(AiActionRiskActionClass value)
        => value is AiActionRiskActionClass.ModifiesState
            or AiActionRiskActionClass.ExposesFiles
            or AiActionRiskActionClass.SendsExternal
            or AiActionRiskActionClass.CreatesTasks
            or AiActionRiskActionClass.InvokesTools
            or AiActionRiskActionClass.ActsOnBehalf;
}
