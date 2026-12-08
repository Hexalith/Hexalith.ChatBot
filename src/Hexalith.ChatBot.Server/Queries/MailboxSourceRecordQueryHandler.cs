using System.Security.Cryptography;
using System.Text;

using Hexalith.ChatBot.Contracts.Identities;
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
/// returning intact, metadata-only provenance for an immutable captured mailbox source record under
/// retention, redaction, and legal-hold policy (R10).
/// </summary>
internal sealed class MailboxSourceRecordQueryHandler(
    ChatBotRequestContextResolver requestContextResolver,
    ChatBotRequestAuthorizer requestAuthorizer,
    IProjectConversationProjectionStore projectionStore,
    ChatBotAttemptRecorder? attempts = null)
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
            !string.Equals(parsedIntakeId.Value, request.IntakeId, StringComparison.Ordinal))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        ProjectConversationSourceEmailView? source = await projectionStore
            .ReadSourceEmailAsync(query.TenantId, parsedIntakeId.Value, cancellationToken)
            .ConfigureAwait(false);
        RequireCurrentAuthority(principal);

        if (source is null ||
            !string.Equals(source.TenantId, query.TenantId, StringComparison.Ordinal) ||
            !string.Equals(source.IntakeId, parsedIntakeId.Value, StringComparison.Ordinal))
        {
            return QueryResult.Failure(ChatBotAuthorizationReasonCodes.SafeNotFound);
        }

        bool legalHoldActive = source.DataClassContract?.LegalHoldActive == true;
        string? legalHoldRef = legalHoldActive ? source.DataClassContract?.LegalHoldRef : null;
        bool isTombstoned = !legalHoldActive &&
            (string.Equals(source.RedactionState, "tombstoned", StringComparison.Ordinal) ||
             string.Equals(source.RedactionState, "redacted", StringComparison.Ordinal));

        MailboxSourceRecordResponse response = new(
            IntakeId: source.IntakeId,
            MailboxId: SanitizeRequiredToken(source.SourceMailboxId, "redacted"),
            ProviderMessageId: SanitizeRequiredToken(source.SourceProviderMessageId, "redacted"),
            ProviderEventId: SanitizeOptionalToken(source.ProviderEventId),
            InternetMessageIdDigestSha256: isTombstoned ? null : Sha256Prefixed(source.InternetMessageId),
            ConversationId: SanitizeRequiredToken(source.SourceConversationId, "redacted"),
            ThreadId: SanitizeOptionalToken(source.SourceThreadId),
            CapturedAtUtc: (source.CapturedAtUtc ?? source.SourceReceivedAtUtc).ToUniversalTime(),
            ReceivedAtUtc: source.SourceReceivedAtUtc.ToUniversalTime(),
            SentAtUtc: source.SourceSentAtUtc?.ToUniversalTime(),
            CreatedAtUtc: source.SourceCreatedAtUtc?.ToUniversalTime(),
            SourceTimezone: isTombstoned ? null : SanitizeOptionalToken(source.SourceTimezone),
            SourceContext: SanitizeRequiredToken(source.SourceContext, "m365-mailbox-intake"),
            SourceProvenance: source.SourceProvenance,
            DerivationKernelVersion: source.DerivationKernelVersion ?? "mailbox-intake.kernel.v1",
            RedactionState: legalHoldActive ? "legal_hold_preserved" : source.RedactionState,
            RetentionClass: source.RetentionClass,
            LegalHoldActive: legalHoldActive,
            LegalHoldRef: legalHoldRef,
            IsTombstoned: isTombstoned,
            SurvivingMetadataPolicyRef: source.DataClassContract?.SurvivingMetadataPolicyRef,
            IntakeOutcomeState: source.IntakeOutcomeState,
            RecipientCount: source.RecipientCount,
            AttachmentCount: source.AttachmentCount,
            SchemaVersion: ResponseSchemaVersion,
            SourceVersion: source.SourceVersion,
            ContentProvenance: isTombstoned ? null : source.ContentProvenance,
            Authenticity: isTombstoned ? null : source.Authenticity,
            DelegatedSenderState: source.DelegatedSender?.State,
            DelegateDigestSha256: isTombstoned ? null : Sha256Prefixed(source.DelegatedSender?.Delegate?.Address),
            PrincipalForDigestSha256: isTombstoned ? null : Sha256Prefixed(source.DelegatedSender?.PrincipalFor?.Address),
            ExternalSender: source.ExternalSender?.ExternalSender,
            PartyResolutionState: source.ExternalSender?.PartyResolutionState,
            ConsentBasis: source.ConsentBasis,
            DataClassContract: source.DataClassContract);

        return Payload(response, ResponseSchemaVersion);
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
