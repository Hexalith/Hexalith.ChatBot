using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Workers.Mailbox;

/// <summary>
/// Safe, metadata-only recovery descriptor emitted by <see cref="GraphMailboxIntakeWorker"/> on intake outcomes.
/// Contains zero message plaintext, zero participant email addresses (<c>@</c>), and zero credentials or provider tokens.
/// </summary>
/// <param name="MailboxId">Controlled mailbox identifier or <c>redacted</c> when unresolved or unsafe.</param>
/// <param name="ProviderMessageId">Opaque provider message identifier or <c>redacted</c> when unsafe.</param>
/// <param name="ProviderEventId">Optional safe provider event identifier.</param>
/// <param name="ReasonCode">Bounded safe reason code.</param>
/// <param name="IntakeState">Declared <see cref="MailboxIntakeOutcomeState"/>.</param>
public sealed record MailboxIntakeRecoveryMetadata(
    string MailboxId,
    string ProviderMessageId,
    string? ProviderEventId,
    string ReasonCode,
    MailboxIntakeOutcomeState IntakeState)
{
    private const string RedactedToken = "redacted";

    /// <summary>Creates a sanitized <see cref="MailboxIntakeRecoveryMetadata"/> enforcing zero <c>@</c> or control characters.</summary>
    /// <param name="mailboxId">Candidate mailbox identifier.</param>
    /// <param name="providerMessageId">Candidate provider message identifier.</param>
    /// <param name="providerEventId">Optional candidate provider event identifier.</param>
    /// <param name="reasonCode">Candidate reason code.</param>
    /// <param name="intakeState">Declared intake outcome state.</param>
    /// <returns>The sanitized <see cref="MailboxIntakeRecoveryMetadata"/>.</returns>
    public static MailboxIntakeRecoveryMetadata CreateSafe(
        string? mailboxId,
        string? providerMessageId,
        string? providerEventId,
        string? reasonCode,
        MailboxIntakeOutcomeState intakeState)
        => new(
            SanitizeIdentifier(mailboxId) ?? RedactedToken,
            SanitizeIdentifier(providerMessageId) ?? RedactedToken,
            SanitizeOptionalIdentifier(providerEventId),
            MailboxIntakeOutcomeClassifier.IsSafeReasonToken(reasonCode) ? reasonCode! : "malformed_intake_reason",
            Enum.IsDefined(intakeState) ? intakeState : MailboxIntakeOutcomeState.Terminal);

    private static string? SanitizeIdentifier(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.Length > 512 ||
            trimmed.Contains('@', StringComparison.Ordinal) ||
            trimmed.Any(static character => char.IsControl(character) || char.IsWhiteSpace(character)))
        {
            return null;
        }

        return trimmed;
    }

    private static string? SanitizeOptionalIdentifier(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return SanitizeIdentifier(value) ?? RedactedToken;
    }
}
