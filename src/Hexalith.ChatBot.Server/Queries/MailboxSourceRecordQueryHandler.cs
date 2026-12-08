using System.Security.Cryptography;
using System.Text;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Association.Intake;
using Hexalith.ChatBot.Server.Governance.Mailbox;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.EventStore.Contracts.Queries;

namespace Hexalith.ChatBot.Server.Queries;

/// <summary>
/// Authorized, tenant-isolated read-only <see cref="Hexalith.EventStore.DomainService.IDomainQueryHandler"/>
/// returning only the independently permitted email-only review summary of an immutable capture.
/// </summary>
internal sealed class MailboxSourceRecordQueryHandler(
    ChatBotRequestContextResolver requestContextResolver,
    ChatBotRequestAuthorizer requestAuthorizer,
    ChatBotAttemptRecorder? attempts = null,
    MailboxAssociationSourceReader? mailboxSource = null)
    : ChatBotReadQueryHandler<MailboxSourceRecordQuery>(requestContextResolver, requestAuthorizer, attempts)
{
    private const string ResponseSchemaVersion = "chatbot.mailbox-source-record.v1";

    /// <summary>Declares this actual protected query handler and its existing output.</summary>
    public static Hexalith.EventStore.Contracts.Routing.RouteContractDeclaration CatalogDeclaration { get; } =
        Hexalith.ChatBot.Server.Routing.ChatBotCatalogDeclarations.Query(
            ChatBotReadQueryTypes.MailboxSourceRecord,
            typeof(MailboxSourceRecordQueryHandler));

    /// <inheritdoc />
    public override string QueryType => ChatBotReadQueryTypes.MailboxSourceRecord;

    /// <inheritdoc />
    protected override async Task<QueryResult> ExecuteAsync(
        QueryEnvelope query,
        MailboxSourceRecordQuery request,
        ChatBotAuthorityPrincipal principal,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!MailboxMessageIntakeId.TryParse(request.IntakeId, out MailboxMessageIntakeId parsedIntakeId) ||
            parsedIntakeId.Value != request.IntakeId || query.AggregateId != parsedIntakeId.Value)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        (MailboxSourceRecord Record, string Fingerprint, long Sequence)? capture;
        try
        {
            capture = mailboxSource is null ? null : await mailboxSource.ReadSourceRecordAsync(
                query.TenantId, request.IntakeId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            capture = null;
        }

        RequireCurrentAuthority(principal);
        if (capture is not { } exact)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        // A capture proves which evidence was retained. It cannot verify a Party binding or
        // open a richer internal read. The pinned Parties contract has no such proof.
        return await ReadExternalReviewAsync(principal, exact.Record, exact.Sequence, cancellationToken).ConfigureAwait(false);
    }

    private async Task<QueryResult> ReadExternalReviewAsync(ChatBotAuthorityPrincipal principal,
        MailboxSourceRecord exact, long sourceVersion, CancellationToken cancellationToken)
    {
        if (principal.Context.IsMachine ||
            exact.ExternalSender is not { ExternalSender: true, ResolvedPartyRef: null } posture)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        ChatBotOwnerAuthorityEvidence? permission = await RequestAuthorizer.ReadParticipantPolicyAsync(principal, QueryType,
            exact.IntakeId, "email-only-participation", cancellationToken).ConfigureAwait(false);
        RequireCurrentAuthority(principal);
        if (permission is null ||
            posture.PartyResolutionState is not (MailboxPartyResolutionState.Unresolved or MailboxPartyResolutionState.Ambiguous or MailboxPartyResolutionState.Unavailable) ||
            exact.ConsentBasis is not { RecordStatus: ConsentRecordStatuses.Active } basis || basis.PolicyVersion != permission.Version ||
            basis.RetentionClass != exact.DataClassContract?.RetentionClassId ||
            exact.AttachmentReferences is null || exact.Recipients is null ||
            !new MailboxSourceDataClassContractEvaluator().Evaluate(exact.DataClassContract,
                exact.AttachmentReferences.Count > 0, exact.Authenticity is not null).IsApproved ||
            !new MailboxIntakeConsentEvaluator().Evaluate(basis, posture, exact.ContentProvenance, exact.AttachmentReferences.Count > 0).IsSatisfied)
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        // Do not surface provider IDs, recipient identities, content, or any interpreted Party/Project
        // fields in the email-only posture, even when supplied by a source projection.
        return Payload(new MailboxSourceRecordResponse(
            IntakeId: exact.IntakeId, MailboxId: SanitizeRequiredToken(exact.MailboxId, "redacted"), ProviderMessageId: "redacted",
            ProviderEventId: null, InternetMessageIdDigestSha256: null, ConversationId: "redacted", ThreadId: null,
            CapturedAtUtc: exact.CapturedAtUtc, ReceivedAtUtc: exact.ReceivedAtUtc, SentAtUtc: null, CreatedAtUtc: null, SourceTimezone: null,
            SourceContext: "m365-mailbox-intake", SourceProvenance: "m365-mailbox-intake", DerivationKernelVersion: exact.DerivationKernelVersion,
            RedactionState: "metadata_only", RetentionClass: basis.RetentionClass, LegalHoldActive: exact.DataClassContract!.LegalHoldActive,
            LegalHoldRef: null, IsTombstoned: false, SurvivingMetadataPolicyRef: null, IntakeOutcomeState: exact.IntakeOutcomeState,
            RecipientCount: 0, AttachmentCount: 0, SchemaVersion: ResponseSchemaVersion, SourceVersion: sourceVersion,
            ExternalSender: true, PartyResolutionState: MailboxPartyResolutionState.Unresolved), ResponseSchemaVersion);
    }

    private static string SanitizeRequiredToken(string? value, string fallback)
        => SanitizeOptionalToken(value) ?? fallback;

    private static string? SanitizeOptionalToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.Contains('@', StringComparison.Ordinal) || trimmed.Any(char.IsControl)
            ? Sha256Prefixed(trimmed)
            : trimmed;
    }

    private static string? Sha256Prefixed(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim().ToLowerInvariant()));
        return $"sha256:{Convert.ToHexString(hash).ToLowerInvariant()}";
    }
}
