using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Server.Adapters.Parties;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Association.Participants;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Governance.Mailbox;
using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Gateway.Stages;

/// <summary>Derives all resolution evidence from the authorized immutable capture and current owners.</summary>
internal sealed class ParticipantResolutionOrchestrator(
    IParticipantDirectory directory, MailboxAssociationSourceReader sourceReader,
    ChatBotRequestAuthorizer authorizer, ISystemClock clock) : IParticipantResolutionOrchestrator
{
    /// <inheritdoc />
    public async ValueTask<ResolveMailboxMessageParticipants> ResolveAsync(
        ResolveMailboxMessageParticipants command, ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(context);

        if (command.SourceParticipants is not { Count: 0 } || command.ResolvedParticipants is not { Count: 0 } ||
            command.UnresolvedParticipants is not { Count: 0 } || command.Observation is not null ||
            !ParticipantResolutionMetadata.ValidWorkflow(command.ResolutionId) || command.ExpectedRevision < 0 ||
            (command.ExpectedRevision == 0 ? command.SourceParticipantId is not null || command.ParticipantWorkflowId is not null :
                !ParticipantResolutionMetadata.ValidWorkflow(command.ParticipantWorkflowId) || !ParticipantResolutionMetadata.Safe(command.SourceParticipantId)))
        {
            throw InvalidSource();
        }

        ChatBotAuthorityPrincipal principal = RequireIntakeScope(context, command.IntakeId, nameof(ResolveMailboxMessageParticipants));
        var (source, fingerprint) = await ReadSourceAsync(principal, command.IntakeId, command.SourceMailboxId, cancellationToken).ConfigureAwait(false);
        List<(MailboxParticipantSourceReference Reference, string Address)> slots = Slots(source, principal, fingerprint);
        if (command.SourceParticipantId is not null)
        {
            slots.RemoveAll(slot => slot.Reference.SourceParticipantId != command.SourceParticipantId);
            if (slots.Count != 1) { throw InvalidSource(); }
        }

        ChatBotOwnerAuthorityEvidence? policy = await authorizer
            .ReadParticipantPolicyAsync(principal, nameof(ResolveMailboxMessageParticipants), source.IntakeId,
                "participant-resolution-policy", cancellationToken).ConfigureAwait(false);
        List<(ParticipantDirectoryLookup Lookup, string? CanonicalAddress, ParticipantEmailBindingProof? Proof,
            ParticipantResolutionBlockedReason Failure)> observations = [];
        foreach (var (slot, address) in slots)
        {
            var lookup = BindLookup(context, source.IntakeId, slot, address);
            var (binding, failure) = await ResolveBindingAsync(principal, lookup, policy, cancellationToken).ConfigureAwait(false);
            _ = PartiesParticipantDirectory.TryCanonicalizeEmailEvidence(address, out string? canonicalAddress);
            observations.Add((lookup, canonicalAddress, binding, failure));
        }

        if (!authorizer.IsCurrent(principal)) { throw new ChatBotAuthorityLapsedException(); }
        DateTimeOffset decidedAt = clock.UtcNow;
        var conflictingAddresses = observations.Where(static item => item.CanonicalAddress is not null)
            .GroupBy(static item => item.CanonicalAddress!, StringComparer.OrdinalIgnoreCase)
            .Where(static group => group.Select(static item => item.Proof is { } proof
                ? (proof.PartyId, proof.ParticipantType, proof.OwnerVersion) : ((string, MailboxPartyResolutionState, string)?)null)
                .Distinct().Skip(1).Any())
            .Select(static group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<ResolvedMailboxParticipantReference> resolved = [];
        List<UnresolvedMailboxParticipantEvidence> unresolved = [];
        foreach (var (lookup, canonicalAddress, proof, failure) in observations)
        {
            if (proof is not null && IsFreshAt(proof, decidedAt) && !conflictingAddresses.Contains(canonicalAddress!))
            {
                resolved.Add(new(lookup.SourceParticipantId, proof.PartyId, proof.TenantId, lookup.EvidenceReference,
                    lookup.EvidenceFingerprint, ParticipantResolutionStatus.Resolved, proof.ParticipantType, proof.OwnerVersion, proof.EvidenceReference));
            }
            else
            {
                unresolved.Add(ParticipantDirectoryResolution.FromUnresolved(
                    lookup, proof is null ? failure : ParticipantResolutionBlockedReason.DirectoryDegraded).Unresolved!);
            }
        }

        return command with
        {
            SourceMailboxId = SafeMailbox(source.MailboxId),
            SourceParticipants = slots.Select(static slot => slot.Reference).ToArray(),
            ResolvedParticipants = resolved,
            UnresolvedParticipants = unresolved,
            ResolutionKernelVersion = ParticipantResolutionMetadata.Kernel,
            Observation = Observe(context, policy?.Version, fingerprint, decidedAt),
        };
    }

    /// <inheritdoc />
    public async ValueTask<ResumeParticipantResolutionReview> ResumeAsync(
        ResumeParticipantResolutionReview command, ChatBotGatewayContext context, CancellationToken cancellationToken)
    {
        if (command.Observation is not null || command.FreshEvidenceRef is not null ||
            !ParticipantResolutionMetadata.ValidWorkflow(command.ResolutionId) || !ParticipantResolutionMetadata.ValidWorkflow(command.ParticipantWorkflowId) ||
            !ParticipantResolutionMetadata.ValidWorkflow(command.SuccessorWorkflowId) || !ParticipantResolutionMetadata.Safe(command.SourceParticipantId) || command.ExpectedRevision <= 0)
        {
            throw InvalidSource();
        }

        ChatBotAuthorityPrincipal principal = RequireIntakeScope(context, command.IntakeId, nameof(ResumeParticipantResolutionReview));
        var (source, fingerprint) = await ReadSourceAsync(principal, command.IntakeId, command.SourceMailboxId, cancellationToken).ConfigureAwait(false);
        var slots = Slots(source, principal, fingerprint);
        int slotIndex = slots.FindIndex(slot => slot.Reference.SourceParticipantId == command.SourceParticipantId);
        if (slotIndex < 0) { throw InvalidSource(); }

        ChatBotOwnerAuthorityEvidence? policy = await authorizer
            .ReadParticipantPolicyAsync(principal, nameof(ResumeParticipantResolutionReview), source.IntakeId,
                "participant-resolution-policy", cancellationToken).ConfigureAwait(false);
        var (slot, address) = slots[slotIndex];
        var (binding, _) = await ResolveBindingAsync(principal, BindLookup(context, source.IntakeId, slot, address),
            policy, cancellationToken).ConfigureAwait(false);
        if (!authorizer.IsCurrent(principal)) { throw new ChatBotAuthorityLapsedException(); }
        DateTimeOffset decidedAt = clock.UtcNow;
        if (binding is null || policy is null || !IsFreshAt(binding, decidedAt)) { throw InvalidSource(); }

        return command with
        {
            SourceMailboxId = SafeMailbox(source.MailboxId),
            Observation = Observe(context, policy.Version, fingerprint, decidedAt),
            FreshEvidenceRef = binding.EvidenceReference,
        };
    }

    private ChatBotAuthorityPrincipal RequireIntakeScope(ChatBotGatewayContext context, string intakeId, string operation)
    {
        if (context.Actor.Principal is not ChatBotAuthorityPrincipal principal || !authorizer.IsCurrent(principal) ||
            principal.Context.TenantId != context.TenantBinding.TenantId ||
            !principal.ReceiptScope.Any(request => request.Owner == "ChatBot" && request.ResourceId == intakeId &&
                request.Operation == operation && request.RequireCurrent))
        {
            throw new ChatBotAuthorityLapsedException();
        }

        return principal;
    }

    private async Task<(MailboxSourceRecord Record, string Fingerprint)> ReadSourceAsync(
        ChatBotAuthorityPrincipal principal, string intakeId, string mailboxId, CancellationToken cancellationToken)
    {
        (MailboxSourceRecord Record, string Fingerprint, long Sequence)? capture;
        try
        {
            capture = await sourceReader.ReadSourceRecordAsync(principal.Context.TenantId!, intakeId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            throw InvalidSource();
        }

        if (!authorizer.IsCurrent(principal)) { throw new ChatBotAuthorityLapsedException(); }
        if (capture is not { } exact || exact.Record.IntakeId != intakeId || SafeMailbox(exact.Record.MailboxId) != mailboxId ||
            exact.Record.Sender is null || exact.Record.Recipients is not { Count: <= 100 } ||
            exact.Record.AttachmentReferences is null ||
            !new MailboxSourceDataClassContractEvaluator().Evaluate(exact.Record.DataClassContract,
                exact.Record.AttachmentReferences.Count > 0, exact.Record.Authenticity is not null).IsApproved ||
            !new MailboxIntakeConsentEvaluator().Evaluate(exact.Record.ConsentBasis, exact.Record.ExternalSender,
                exact.Record.ContentProvenance, exact.Record.AttachmentReferences.Count > 0).IsSatisfied)
        {
            throw InvalidSource();
        }

        return (exact.Record, exact.Fingerprint);
    }

    private async ValueTask<(ParticipantEmailBindingProof? Binding, ParticipantResolutionBlockedReason Failure)> ResolveBindingAsync(
        ChatBotAuthorityPrincipal principal, ParticipantDirectoryLookup lookup, ChatBotOwnerAuthorityEvidence? policy, CancellationToken cancellationToken)
    {
        if (!authorizer.IsCurrent(principal)) { throw new ChatBotAuthorityLapsedException(); }
        if (policy is null) { return (null, ParticipantResolutionBlockedReason.DirectoryDegraded); }
        if (!PartiesParticipantDirectory.TryCanonicalizeEmailEvidence(lookup.AddressEvidence, out _))
        {
            return (null, ParticipantResolutionBlockedReason.InvalidEvidence);
        }

        DateTimeOffset started = clock.UtcNow;
        ParticipantDirectoryResolution? response;
        try
        {
            response = await directory.ResolveEmailEvidenceAsync(lookup, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return (null, ParticipantResolutionBlockedReason.DirectoryUnavailable);
        }

        DateTimeOffset now = clock.UtcNow;
        if (!authorizer.IsCurrent(principal)) { throw new ChatBotAuthorityLapsedException(); }
        if (response is { Status: ParticipantResolutionStatus.Resolved, Resolved: null, Unresolved: null, BindingProof: { } proof } &&
            proof.TenantId == lookup.TenantId && proof.SourceParticipantId == lookup.SourceParticipantId &&
            proof.RequestFingerprint == lookup.RequestFingerprint && proof.Unique && proof.Eligible &&
            ParticipantResolutionMetadata.PartyMatchesTenant(proof.PartyId, lookup.TenantId) &&
            ParticipantResolutionMetadata.Safe(proof.EvidenceReference) && ParticipantResolutionMetadata.Safe(proof.OwnerVersion) &&
            proof.ParticipantType is MailboxPartyResolutionState.ResolvedInternal or MailboxPartyResolutionState.ResolvedExternal &&
            proof.ObservedAt.Offset == TimeSpan.Zero && proof.ExpiresAt.Offset == TimeSpan.Zero &&
            proof.ObservedAt >= started && IsFreshAt(proof, now))
        {
            return (proof, default);
        }

        return response is { Status: ParticipantResolutionStatus.Unresolved, Resolved: null, BindingProof: null, Unresolved: { } denied } &&
            denied.SourceParticipantId == lookup.SourceParticipantId && denied.EvidenceReference == lookup.EvidenceReference &&
            denied.EvidenceFingerprint == lookup.EvidenceFingerprint && Enum.IsDefined(denied.Reason)
            ? (null, denied.Reason) : (null, ParticipantResolutionBlockedReason.DirectoryDegraded);
    }

    private static List<(MailboxParticipantSourceReference Reference, string Address)> Slots(
        MailboxSourceRecord source, ChatBotAuthorityPrincipal principal, string captureFingerprint)
    {
        List<(MailboxParticipantSourceReference, string)> result = [];
        Add("sender", 0, source.Sender.Address);
        for (int index = 0; index < source.Recipients.Count; index++)
        {
            // A malformed recipient still has an immutable slot. It will be contained as invalid evidence.
            Add("recipient", index, source.Recipients[index]?.Address);
        }

        return result;

        void Add(string role, int ordinal, string? address)
        {
            string id = ProjectConversationStableId.Hash(JsonSerializer.Serialize(new object?[] { principal.Context.TenantId, source.IntakeId, role, ordinal }));
            string evidence = ProjectConversationStableId.Hash(JsonSerializer.Serialize(new[] { captureFingerprint, id }));
            result.Add((new(id, role, $"mailbox-slot:{id}", evidence), address ?? string.Empty));
        }
    }

    private static ParticipantDirectoryLookup BindLookup(ChatBotGatewayContext context, string intakeId,
        MailboxParticipantSourceReference slot, string address)
        => new(context.TenantBinding.TenantId, slot.SourceParticipantId, address, slot.EvidenceReference, slot.EvidenceFingerprint,
            ProjectConversationStableId.Hash(JsonSerializer.Serialize(new[]
            {
                context.TenantBinding.TenantId, intakeId, slot.SourceParticipantId, slot.EvidenceFingerprint,
                context.Actor.ActorId, context.Submission.Request.CommandType, context.Submission.Request.CommandId,
                context.Submission.CorrelationId,
            })));

    private static bool IsFreshAt(ParticipantEmailBindingProof proof, DateTimeOffset now)
        => proof.ObservedAt <= now && proof.ObservedAt > now.AddSeconds(-60) && proof.ExpiresAt > now;

    private static ParticipantResolutionObservation Observe(
        ChatBotGatewayContext context, string? policy, string fingerprint, DateTimeOffset decidedAt)
        => new(context.Actor.ActorId, decidedAt.ToUniversalTime(), policy ?? "unavailable", fingerprint,
            MailboxAssociationContextFold.SafeCorrelation(context.Submission.CorrelationId));

    internal static string SafeMailbox(string value) => ParticipantResolutionMetadata.Safe(value) ? value : $"mailbox:{ProjectConversationStableId.Hash(value)}";

    private static CommandDispatchValidationException InvalidSource() => new("Participant source or current evidence is unavailable.");
}
