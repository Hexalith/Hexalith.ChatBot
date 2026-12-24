using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Runs the isolated association approval fold against explicit owner and audit fixtures.</summary>
/// <param name="tenantId">The exact tenant of the controlled history.</param>
/// <param name="authority">The current ChatBot, Tenants and Projects authority source.</param>
/// <param name="ruleScopes">The capture-backed mailbox scope source.</param>
/// <param name="calibration">The trusted calibration source.</param>
/// <param name="audit">The audit participant for controlled activation.</param>
/// <param name="clock">The clock used for approval and evidence windows.</param>
internal sealed class AssociationPolicyChangeWorkflow(
    string tenantId,
    IChatBotOwnerAuthorityProvider authority,
    IAssociationPolicyRuleScopeSource ruleScopes,
    IAssociationCalibrationSource calibration,
    IAssociationPolicyAuditAuthority audit,
    ISystemClock clock)
{
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaximumLifetime = TimeSpan.FromMinutes(10);
    private const string Conflict = "tenant_policy_stale_source";
    private const string InvalidChange = "invalid_tenant_policy_change";
    private const string InvalidApproval = "tenant_policy_approval_scope_invalid";
    private const string Unauthorized = "threshold_policy_unauthorized";
    private const string Unavailable = "policy-snapshot-unavailable";
    private const string InvalidEvaluation = "association_calibration_unavailable";
    private static readonly string DefaultId = AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion;
    private readonly AssociationPolicyScopeVerifier _scopeVerifier = new(ruleScopes, authority, clock);
    private TenantPolicySnapshotHistory _history = new();

    /// <summary>Gets the append-only controlled history at its current checkpoint.</summary>
    internal TenantPolicySnapshotHistory History => Volatile.Read(ref _history);

    /// <summary>Freezes a proposal over the exact current revision. Null denotes acceptance.</summary>
    internal async ValueTask<string?> SubmitAsync(SubmitTenantPolicyChange command, ChatBotRequestContext actor, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        DateTimeOffset started = clock.UtcNow;
        DateTimeOffset expiry = command.ExpiresAtUtc ?? started + DefaultLifetime;
        TenantPolicySnapshotHistory before = History;
        ImmutableTenantPolicySnapshot? active = before.Snapshots.LastOrDefault();
        if (!IsHumanActor(actor, command.RequesterRef))
        {
            return Unauthorized;
        }

        if (!IsCurrent(active, command.SourceVersion, command.SourcePolicySnapshotId))
        {
            return Conflict;
        }

        string expectedSchema = active?.SchemaVersion ?? TenantPolicySchemaVersions.M0;
        bool validSchema = command.SchemaVersion == expectedSchema ||
            (expectedSchema == TenantPolicySchemaVersions.M0 &&
             command.SchemaVersion == TenantPolicySchemaVersions.M1Preview &&
             command.ChangedKnobIds?.Contains(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, StringComparer.Ordinal) == true) ||
            (expectedSchema == TenantPolicySchemaVersions.M1Preview &&
             command.SchemaVersion == TenantPolicySchemaVersions.M0);
        if (started.Offset != TimeSpan.Zero || expiry.Offset != TimeSpan.Zero || expiry <= started || expiry - started > MaximumLifetime ||
            !validSchema ||
            !Safe(command.PolicyChangeId, command.ProposedPolicySnapshotId, command.ReasonCode, command.CorrelationId) ||
            command.PolicyChangeId is TenantPolicySnapshotHistory.AssociationStreamId || command.ProposedPolicySnapshotId == DefaultId ||
            command.PolicyChangeId == command.ProposedPolicySnapshotId || command.ProposedPolicySnapshotId == TenantPolicySnapshotHistory.AssociationStreamId ||
            command.EvaluationRunReference is not null && !Safe(command.EvaluationRunReference) ||
            command.ChangedKnobIds is not { Count: > 0 and <= 5 } ||
            command.ChangedKnobIds.Any(static id => !TenantPolicySchema.IsAssociationKnob(id)) ||
            !TenantPolicySchema.Validate(command.ChangeSet).IsValid ||
            !SameKnobs(command.ChangedKnobIds, command.ChangeSet.Values.Select(static value => value.KnobId)) ||
            !AreChangedKnobsAllowedForSchema(expectedSchema, command.SchemaVersion, command.ChangeSet) ||
            before.Snapshots.Any(snapshot => snapshot.SnapshotId == command.ProposedPolicySnapshotId) ||
            before.Proposals.Any(proposal => proposal.Command.PolicyChangeId == command.PolicyChangeId ||
                proposal.Command.ProposedPolicySnapshotId == command.ProposedPolicySnapshotId))
        {
            return InvalidChange;
        }

        TenantPolicyChangeSet currentValues = active?.Values ?? new(TenantPolicySchema.DefaultM0Values);
        AssociationPolicyProposal? proposal = await FreezeAsync(command, actor, before, currentValues, started, expiry, token).ConfigureAwait(false);
        if (proposal is null)
        {
            return InvalidChange;
        }

        token.ThrowIfCancellationRequested();
        return TryCommit(before, before.AddProposal(proposal)) ? null : Conflict;
    }

    /// <summary>Approves and activates a new version with its audit in one controlled compare-and-append.</summary>
    internal async ValueTask<string?> ApproveAsync(ApproveTenantPolicyChange command, ChatBotRequestContext actor, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        DateTimeOffset started = clock.UtcNow;
        TenantPolicySnapshotHistory before = History;
        AssociationPolicyProposal? pending = before.Proposals.SingleOrDefault(proposal => proposal.Command.PolicyChangeId == command.PolicyChangeId);
        if (!IsHumanActor(actor, command.ApproverRef) || command.ApproverRef == command.RequesterRef)
        {
            return Unauthorized;
        }

        if (pending is null || !MatchesApproval(command, pending, started))
        {
            return InvalidApproval;
        }

        ImmutableTenantPolicySnapshot? active = before.Snapshots.LastOrDefault();
        if (!IsCurrent(active, command.SourceVersion, pending.Command.SourcePolicySnapshotId))
        {
            return Conflict;
        }

        try
        {
            return await ActivateAsync(command, actor, before, active, pending, started, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsOwnerUnavailable(exception))
        {
            token.ThrowIfCancellationRequested();
            return Unavailable;
        }
    }

    private async ValueTask<AssociationPolicyProposal?> FreezeAsync(SubmitTenantPolicyChange command, ChatBotRequestContext actor,
        TenantPolicySnapshotHistory before, TenantPolicyChangeSet current, DateTimeOffset started, DateTimeOffset expiry, CancellationToken token)
    {
        TenantPolicyChangeSet changes = new(Array.AsReadOnly(command.ChangeSet.Values.Select(Normalize).ToArray()));
        if (!TenantPolicySchema.ValidateMerged(changes, current).IsValid ||
            AssociationPolicyValues.Fingerprint(current) != command.OldValueFingerprint)
        {
            return null;
        }

        string[] changed = [.. command.ChangedKnobIds.Order(StringComparer.Ordinal)];
        TenantPolicyChangeSet merged = new(Array.AsReadOnly(current.Values
            .Where(value => !changed.Contains(value.KnobId, StringComparer.Ordinal)).Concat(changes.Values).ToArray()));
        EffectiveAssociationPolicy currentPolicy = AssociationPolicyValues.Read(current, command.SourcePolicySnapshotId, null);
        EffectiveAssociationPolicy effective = AssociationPolicyValues.Read(merged, command.ProposedPolicySnapshotId, command.EvaluationRunReference);
        if (command.SchemaVersion == TenantPolicySchemaVersions.M0)
        {
            if (effective.CorrectionEvidenceEnabled)
            {
                return null;
            }

            merged = new(Array.AsReadOnly(merged.Values
                .Where(static value => value.KnobId != TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled)
                .ToArray()));
        }

        string fingerprint = AssociationPolicyValues.Fingerprint(merged);
        if (fingerprint != command.NewValueFingerprint || fingerprint == command.OldValueFingerprint ||
            command.RollbackPolicySnapshotId is { } rollbackSource &&
                !before.MatchesAssociationRollback(rollbackSource, command.SchemaVersion, fingerprint))
        {
            return null;
        }

        bool needsEvaluation = AssociationPolicyValues.RequiresCalibration(currentPolicy, effective);
        if (needsEvaluation && command.EvaluationRunReference is null)
        {
            return null;
        }

        try
        {
            ChatBotOwnerAuthorityRequest request = AdminRequest(actor.SubjectId, actor.Origin, nameof(SubmitTenantPolicyChange));
            ChatBotOwnerAuthorityRequest tenantRequest = TenantRequest(request);
            ChatBotOwnerAuthorityEvidence? grant = await authority.GetAuthorityAsync(request, token).ConfigureAwait(false);
            ChatBotOwnerAuthorityEvidence? tenantGrant = await authority.GetAuthorityAsync(tenantRequest, token).ConfigureAwait(false);
            if (grant is null || tenantGrant is null ||
                !ChatBotRequestAuthorizer.IsValidEvidence(grant, request, started, clock.UtcNow) ||
                !ChatBotRequestAuthorizer.IsValidEvidence(tenantGrant, tenantRequest, started, clock.UtcNow))
            {
                return null;
            }

            var scope = await _scopeVerifier.VerifyAsync(tenantId, effective.Rules, [request], token).ConfigureAwait(false);
            DateTimeOffset now = clock.UtcNow;
            return scope is { } verified && verified.ExpiresAtUtc > now && now < expiry &&
                ChatBotRequestAuthorizer.IsValidEvidence(grant, request, started, now) &&
                ChatBotRequestAuthorizer.IsValidEvidence(tenantGrant, tenantRequest, started, now)
                ? new(command with { ChangeSet = changes, ChangedKnobIds = Array.AsReadOnly(changed) },
                    merged, grant, tenantGrant, actor.Origin, verified.Fingerprint, expiry, needsEvaluation)
                : null;
        }
        catch (Exception exception) when (IsOwnerUnavailable(exception))
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private async ValueTask<string?> ActivateAsync(ApproveTenantPolicyChange command, ChatBotRequestContext actor,
        TenantPolicySnapshotHistory before, ImmutableTenantPolicySnapshot? active, AssociationPolicyProposal pending,
        DateTimeOffset started, CancellationToken token)
    {
        ChatBotOwnerAuthorityRequest initiator = AdminRequest(pending.Command.RequesterRef, pending.InitiatorOrigin, nameof(SubmitTenantPolicyChange));
        ChatBotOwnerAuthorityRequest approver = AdminRequest(actor.SubjectId, actor.Origin, nameof(ApproveTenantPolicyChange));
        ChatBotOwnerAuthorityRequest initiatorTenant = TenantRequest(initiator);
        ChatBotOwnerAuthorityRequest approverTenant = TenantRequest(approver);
        ChatBotOwnerAuthorityEvidence? currentInitiator = await authority.GetAuthorityAsync(initiator, token).ConfigureAwait(false);
        ChatBotOwnerAuthorityEvidence? currentApprover = await authority.GetAuthorityAsync(approver, token).ConfigureAwait(false);
        ChatBotOwnerAuthorityEvidence? currentInitiatorTenant = await authority.GetAuthorityAsync(initiatorTenant, token).ConfigureAwait(false);
        ChatBotOwnerAuthorityEvidence? currentApproverTenant = await authority.GetAuthorityAsync(approverTenant, token).ConfigureAwait(false);
        DateTimeOffset checkedAt = clock.UtcNow;
        if (currentInitiator is null || currentApprover is null || currentInitiatorTenant is null || currentApproverTenant is null ||
            !SameGrant(currentInitiator, pending.InitiatorGrant) || !SameGrant(currentInitiatorTenant, pending.InitiatorTenantGrant) ||
            !ChatBotRequestAuthorizer.IsValidEvidence(currentInitiator, initiator, started, checkedAt) ||
            !ChatBotRequestAuthorizer.IsValidEvidence(currentApprover, approver, started, checkedAt) ||
            !ChatBotRequestAuthorizer.IsValidEvidence(currentInitiatorTenant, initiatorTenant, started, checkedAt) ||
            !ChatBotRequestAuthorizer.IsValidEvidence(currentApproverTenant, approverTenant, started, checkedAt))
        {
            return Unauthorized;
        }

        EffectiveAssociationPolicy effective = AssociationPolicyValues.Read(pending.EffectiveValues,
            command.ActivatedPolicySnapshotId, pending.Command.EvaluationRunReference);
        var scope = await _scopeVerifier.VerifyAsync(tenantId, effective.Rules, [initiator, approver], token).ConfigureAwait(false);
        if (scope is not { } exactScope || exactScope.Fingerprint != pending.RuleScopeFingerprint)
        {
            return InvalidApproval;
        }

        string expectedScorerVersion = AssociationPolicyValues.ExpectedScorerVersion(effective);
        string? runReference = pending.Command.EvaluationRunReference;
        AssociationCalibrationRun? run = runReference is null ? null : await calibration.ResolveAsync(tenantId, runReference, token).ConfigureAwait(false);
        if ((pending.RequiresCalibration || runReference is not null) && !ValidRun(run, pending, expectedScorerVersion, clock.UtcNow))
        {
            return InvalidEvaluation;
        }

        var intent = new AssociationPolicyApprovalIntent(tenantId, command.PolicyChangeId, command.SourceVersion,
            pending.Command.SourcePolicySnapshotId, command.ActivatedPolicySnapshotId, pending.Command.RollbackPolicySnapshotId,
            pending.Command.NewValueFingerprint, command.SchemaVersion, expectedScorerVersion,
            initiator.PrincipalId, approver.PrincipalId, GrantReference(currentInitiator), GrantReference(currentApprover),
            exactScope.Fingerprint, runReference, command.ReasonCode, command.Justification!, pending.ExpiresAtUtc, command.CorrelationId,
            GrantReference(currentInitiatorTenant), GrantReference(currentApproverTenant), ChatBotSurfaceOrigins.ToWireValue(actor.Origin),
            active?.AssociationAudit?.RecordHash ?? WormAuditChainHasher.GenesisPredecessorHash, exactScope.ApprovedBindings);
        DateTimeOffset auditStarted = clock.UtcNow;
        AssociationPolicyAuditEvidence? evidence = await audit.PrepareAsync(intent, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        DateTimeOffset now = clock.UtcNow;
        if (evidence is null || evidence.Intent != intent || !Safe(evidence.AuditReference) ||
            evidence.ObservedAtUtc.Offset != TimeSpan.Zero || evidence.ExpiresAtUtc.Offset != TimeSpan.Zero ||
            evidence.ObservedAtUtc < auditStarted || evidence.ObservedAtUtc > now || evidence.ExpiresAtUtc <= now ||
            now >= pending.ExpiresAtUtc || exactScope.ExpiresAtUtc <= now ||
            !ChatBotRequestAuthorizer.IsValidEvidence(currentInitiator, initiator, started, now) ||
            !ChatBotRequestAuthorizer.IsValidEvidence(currentApprover, approver, started, now) ||
            !ChatBotRequestAuthorizer.IsValidEvidence(currentInitiatorTenant, initiatorTenant, started, now) ||
            !ChatBotRequestAuthorizer.IsValidEvidence(currentApproverTenant, approverTenant, started, now) ||
            evidence.Envelope?.Timestamp != evidence.ObservedAtUtc ||
            !new AssociationPolicyActivationAudit(intent, evidence.AuditReference, evidence.Envelope).MatchesEnvelope())
        {
            return Unavailable;
        }

        if (runReference is not null && !ValidRun(run, pending, expectedScorerVersion, now))
        {
            return InvalidEvaluation;
        }

        const string Synthetic = "synthetic-unaccepted";
        var snapshot = new ImmutableTenantPolicySnapshot(tenantId, command.ActivatedPolicySnapshotId,
            command.SourceVersion + 1, command.SchemaVersion, now, actor.SubjectId, evidence.AuditReference,
            active?.RedactionReference ?? Synthetic, active?.RetentionReference ?? Synthetic, active?.HoldReference ?? Synthetic,
            active?.ExportDeleteReference ?? Synthetic, active?.BackupReference ?? Synthetic, active?.EncryptionReference ?? Synthetic,
            pending.EffectiveValues, pending.Command.SourcePolicySnapshotId, pending.Command.RollbackPolicySnapshotId,
            new AssociationPolicyActivationAudit(intent, evidence.AuditReference,
                AssociationPolicyActivationAudit.ExpectedEnvelope(intent, evidence.AuditReference, evidence.ObservedAtUtc)));
        return before.TryAppend(snapshot, out TenantPolicySnapshotHistory after, out bool replay) && !replay && TryCommit(before, after)
            ? null : Conflict;
    }

    private bool ValidRun(AssociationCalibrationRun? run, AssociationPolicyProposal pending, string scorerVersion, DateTimeOffset now)
        => pending.Command.EvaluationRunReference is { } reference &&
            AssociationCalibrationValidator.IsValid(run, tenantId, reference, pending.Command.NewValueFingerprint,
                pending.Command.SchemaVersion, scorerVersion, now);

    private static bool AreChangedKnobsAllowedForSchema(string activeSchema, string targetSchema, TenantPolicyChangeSet changeSet)
    {
        if (targetSchema != TenantPolicySchemaVersions.M0)
        {
            return true;
        }

        foreach (TenantPolicyValue value in changeSet.Values)
        {
            if (!TenantPolicySchema.TryGetDefinition(value.KnobId, out TenantPolicyKnobDefinition definition))
            {
                return false;
            }

            if (definition.SchemaVersion == TenantPolicySchemaVersions.M0)
            {
                continue;
            }

            if (activeSchema == TenantPolicySchemaVersions.M1Preview &&
                value.KnobId == TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled &&
                value.BoolValue == false)
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private bool TryCommit(TenantPolicySnapshotHistory before, TenantPolicySnapshotHistory after)
        => ReferenceEquals(Interlocked.CompareExchange(ref _history, after, before), before);

    private bool IsHumanActor(ChatBotRequestContext actor, string actorRef)
        => actor.ActorClass == "human" && actor.TenantId == tenantId && actor.SubjectId == actorRef && Safe(tenantId, actorRef) &&
            actor.Principal.Identities.Any(static identity => identity.IsAuthenticated);

    private ChatBotOwnerAuthorityRequest AdminRequest(string actorId, ChatBotSurfaceOrigin origin, string operation)
        => new("ChatBot", actorId, tenantId, TenantPolicySnapshotHistory.AssociationStreamId, operation, "admin:policy", "human", origin, true);

    private ChatBotOwnerAuthorityRequest TenantRequest(ChatBotOwnerAuthorityRequest request)
        => request with { Owner = "Tenants", ResourceId = tenantId, Authority = "TenantOwner" };

    private static bool SameGrant(ChatBotOwnerAuthorityEvidence current, ChatBotOwnerAuthorityEvidence pending)
        => (current.EvidenceId, current.Version) == (pending.EvidenceId, pending.Version);

    private static string GrantReference(ChatBotOwnerAuthorityEvidence evidence)
        => $"{evidence.Request.Owner}:{evidence.EvidenceId}:{evidence.Version}";

    private static bool IsCurrent(ImmutableTenantPolicySnapshot? active, long expected, string source)
        => expected != long.MaxValue && expected == (active?.PolicyVersion ?? 0) && source == (active?.SnapshotId ?? DefaultId);

    private static bool MatchesApproval(ApproveTenantPolicyChange command, AssociationPolicyProposal pending, DateTimeOffset now)
        => command.SourceVersion == pending.Command.SourceVersion && command.RequesterRef == pending.Command.RequesterRef &&
            command.PendingPolicySnapshotId == pending.Command.ProposedPolicySnapshotId && command.ActivatedPolicySnapshotId == command.PendingPolicySnapshotId &&
            command.PolicyFingerprint == pending.Command.NewValueFingerprint && command.SchemaVersion == pending.Command.SchemaVersion &&
            command.ExpiresAtUtc is { Offset: var offset } && offset == TimeSpan.Zero &&
            command.ExpiresAtUtc == pending.ExpiresAtUtc && now < pending.ExpiresAtUtc &&
            command.RollbackPolicySnapshotId == pending.Command.RollbackPolicySnapshotId &&
            command.EvaluationRunReference == pending.Command.EvaluationRunReference &&
            SameKnobs(command.ChangedKnobIds, pending.Command.ChangedKnobIds) && Safe(command.ReasonCode, command.CorrelationId) &&
            command.Justification is { Length: > 0 and <= 1024 } justification && !string.IsNullOrWhiteSpace(justification) &&
            !justification.Any(char.IsControl);

    private static bool SameKnobs(IReadOnlyList<string>? declared, IEnumerable<string> actual)
        => declared is not null && declared.Order(StringComparer.Ordinal).SequenceEqual(actual.Order(StringComparer.Ordinal), StringComparer.Ordinal);

    private static bool Safe(params string?[] values) => values.All(TenantPolicySchema.IsSafePolicyToken);

    private static TenantPolicyValue Normalize(TenantPolicyValue value) => value.KnobId switch
    {
        TenantPolicyKnobIds.MailboxRoutingRules => value with
        {
            StringListValue = null,
            AssociationRulesValue = Array.AsReadOnly((value.AssociationRulesValue ?? [])
                .OrderBy(static rule => rule.RoutingRuleId, StringComparer.Ordinal).ToArray()),
        },
        TenantPolicyKnobIds.AssociationRequiredEvidence => value with
        {
            RequiredAssociationEvidenceValue = Array.AsReadOnly(value.RequiredAssociationEvidenceValue!.Order().ToArray()),
        },
        _ => value,
    };

    private static bool IsOwnerUnavailable(Exception exception)
        => exception is IOException or HttpRequestException or Dapr.DaprException or Grpc.Core.RpcException;
}
