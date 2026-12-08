using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Shared structural validator for <see cref="CaptureMailboxMessageIntake"/> used by both
/// <see cref="Gateway.ChatBotCommandAdmissionPipeline"/> (before idempotency reservation) and
/// <see cref="Operations.GovernedOperationAggregate"/> so malformed commands fail closed deterministically.
/// </summary>
internal static class MailboxIntakeStructuralValidator
{
    /// <summary>Validates that a mailbox intake command is structurally complete and free of unsafe control/PII tokens.</summary>
    /// <param name="command">The command to validate.</param>
    /// <returns><see langword="true"/> when structurally valid; otherwise <see langword="false"/>.</returns>
    public static bool IsStructurallyValid(CaptureMailboxMessageIntake? command)
    {
        if (command is null ||
            !MailboxMessageIntakeId.TryParse(command.IntakeId, out MailboxMessageIntakeId parsedId) ||
            !string.Equals(parsedId.Value, command.IntakeId, StringComparison.Ordinal) ||
            command.Source is null ||
            command.Recipients is null ||
            command.Attachments is null ||
            command.Source.Sender is null ||
            string.IsNullOrWhiteSpace(command.Source.ProviderMessageId) ||
            string.IsNullOrWhiteSpace(command.Source.MailboxId) ||
            string.IsNullOrWhiteSpace(command.Source.InternetMessageId) ||
            string.IsNullOrWhiteSpace(command.Source.ConversationId) ||
            string.IsNullOrWhiteSpace(command.Source.SourceContext) ||
            string.IsNullOrWhiteSpace(command.Source.Sender.Address) ||
            command.Source.SourceSchemaVersion <= 0 ||
            command.Recipients.Count == 0 ||
            command.Recipients.Any(static recipient => recipient is null || string.IsNullOrWhiteSpace(recipient.Address) || string.IsNullOrWhiteSpace(recipient.Kind)) ||
            command.Attachments.Any(static attachment => attachment is null || string.IsNullOrWhiteSpace(attachment.ProviderAttachmentId)) ||
            !IsValidOptionalProviderEventId(command.Source.ProviderEventId) ||
            !IsValidContentProvenance(command.Source.ContentProvenance) ||
            !IsValidAuthenticity(command.Authenticity) ||
            !IsValidDelegatedSender(command.Source.DelegatedSender) ||
            !IsValidExternalSender(command.Source.ExternalSender))
        {
            return false;
        }

        return true;
    }

    /// <summary>Determines whether a MIME media-type essence token (<c>type/subtype</c>) is safe and non-<c>@</c>.</summary>
    /// <param name="value">The candidate media type.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool IsSafeMediaTypeEssence(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length is < 3 or > 160)
        {
            return false;
        }

        int slashIndex = value.IndexOf('/', StringComparison.Ordinal);
        if (slashIndex <= 0 || slashIndex == value.Length - 1 || value.IndexOf('/', slashIndex + 1) >= 0)
        {
            return false;
        }

        if (value.Contains('@', StringComparison.Ordinal) ||
            value.Contains(';', StringComparison.Ordinal))
        {
            return false;
        }

        return value.All(static character =>
            char.IsAsciiLetterOrDigit(character) || character is '/' or '-' or '.' or '+' or '_');
    }

    private static bool IsValidOptionalProviderEventId(string? providerEventId)
        => providerEventId is null ||
            (!string.IsNullOrWhiteSpace(providerEventId) &&
             providerEventId.Length <= 512 &&
             !providerEventId.Contains('@', StringComparison.Ordinal) &&
             providerEventId.All(static character => !char.IsControl(character) && !char.IsWhiteSpace(character)));

    private static bool IsValidContentProvenance(MailboxContentProvenance? provenance)
    {
        if (provenance is null)
        {
            return true;
        }

        if (MailboxSourceActivationEvaluator.SanitizeNoAtToken(provenance.ProvenanceVersion) is null)
        {
            return false;
        }

        if (provenance.SubjectPresent)
        {
            if (!IsSafeSha256Digest(provenance.SubjectDigestSha256))
            {
                return false;
            }
        }
        else if (provenance.SubjectDigestSha256 is not null)
        {
            return false;
        }

        if (provenance.ContentPresent)
        {
            if (!IsSafeSha256Digest(provenance.ContentDigestSha256))
            {
                return false;
            }

            if (provenance.ContentMediaType is not null && !IsSafeMediaTypeEssence(provenance.ContentMediaType))
            {
                return false;
            }
        }
        else if (provenance.ContentDigestSha256 is not null || provenance.ContentMediaType is not null)
        {
            return false;
        }

        if (provenance.ContentByteLength is < 0)
        {
            return false;
        }

        return true;
    }

    private static bool IsSafeSha256Digest(string? value)
        => ComplianceAdministrationSchema.IsSafeFingerprint(value) &&
            !value!.Contains('@', StringComparison.Ordinal);

    private static bool IsValidAuthenticity(MailboxAuthenticityMetadata? authenticity)
        => authenticity is null ||
            (authenticity.AuthenticationResults is not null &&
             authenticity.HeaderInspection is not null &&
             IsSafeOptionalToken(authenticity.AuthenticationResults.CompositeAuthenticationReason) &&
             IsValidSelectedHeaders(authenticity.AuthenticationResults.AuthenticationResultsHeaders, "Authentication-Results") &&
             IsValidSelectedHeaders(authenticity.HeaderInspection.AuthenticationResultsHeaders, "Authentication-Results") &&
             IsValidSelectedHeaders(authenticity.HeaderInspection.ReceivedHeaders, "Received") &&
             authenticity.HeaderInspection.Discrepancies is not null &&
             authenticity.HeaderInspection.Discrepancies.Count <= 32 &&
             authenticity.HeaderInspection.Discrepancies.Distinct().Count() == authenticity.HeaderInspection.Discrepancies.Count &&
             (authenticity.StrictnessPolicy is null ||
              (IsSafeToken(authenticity.StrictnessPolicy.PolicyVersion) &&
               IsSafeToken(authenticity.StrictnessPolicy.ReasonCode))));

    private static bool IsValidDelegatedSender(MailboxDelegatedSenderSnapshot? delegatedSender)
        => delegatedSender is null ||
            (delegatedSender.EvidenceRefs is not null &&
             delegatedSender.Discrepancies is not null &&
             Enum.IsDefined(delegatedSender.State) &&
             delegatedSender.EvidenceRefs.Count > 0 &&
             delegatedSender.EvidenceRefs.Count <= 32 &&
             delegatedSender.Discrepancies.Count <= 32 &&
             delegatedSender.EvidenceRefs.Distinct(StringComparer.Ordinal).Count() == delegatedSender.EvidenceRefs.Count &&
             delegatedSender.Discrepancies.Distinct().Count() == delegatedSender.Discrepancies.Count &&
             delegatedSender.EvidenceRefs.All(IsSafeToken) &&
             IsSafeParticipant(delegatedSender.Delegate) &&
             IsSafeParticipant(delegatedSender.PrincipalFor) &&
             IsConsistentDelegatedSenderState(delegatedSender));

    private static bool IsValidExternalSender(MailboxExternalSenderPosture? externalSender)
        => externalSender is null ||
            (externalSender.EvidenceRefs is not null &&
             Enum.IsDefined(externalSender.PartyResolutionState) &&
             externalSender.EvidenceRefs.Count > 0 &&
             externalSender.EvidenceRefs.Count <= 32 &&
             externalSender.EvidenceRefs.Distinct(StringComparer.Ordinal).Count() == externalSender.EvidenceRefs.Count &&
             externalSender.EvidenceRefs.All(IsSafeToken) &&
             IsSafeOptionalToken(externalSender.ResolvedPartyRef) &&
             IsConsistentExternalSenderState(externalSender));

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
            (IsSafeMailboxAddress(participant.Address) &&
             IsSafeOptionalDisplayName(participant.DisplayName));

    private static bool IsSafeMailboxAddress(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 320 &&
            value.All(static character =>
                char.IsAsciiLetterOrDigit(character) ||
                character is '@' or '.' or '-' or '_' or '+');

    private static bool IsSafeOptionalDisplayName(string? value)
        => value is null ||
            (value.Length <= 320 &&
             value.All(static character => !char.IsControl(character)));

    private static bool IsValidSelectedHeaders(IReadOnlyList<MailboxSelectedHeaderSnapshot>? headers, string expectedName)
        => headers is not null &&
            headers.Count <= 64 &&
            headers.Select(static (header, index) => (header, index))
                .All(item => item.header is not null &&
                    item.header.Ordinal == item.index &&
                    string.Equals(item.header.Name, expectedName, StringComparison.Ordinal));

    private static bool IsSafeToken(string? value)
        => MailboxSourceActivationEvaluator.SanitizeNoAtToken(value) is not null;

    private static bool IsSafeOptionalToken(string? value)
        => value is null || IsSafeToken(value);
}
