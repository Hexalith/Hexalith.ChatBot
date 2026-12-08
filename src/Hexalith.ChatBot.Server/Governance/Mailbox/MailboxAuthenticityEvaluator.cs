using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Pure fail-closed evaluator for inbound mailbox authenticity verdicts, header discrepancies,
/// delegated-send posture, external-sender posture, and <c>strict|paranoid</c> strictness policy (AD-8/R1/R2).
/// Never claims independent cryptographic re-verification; preserves <c>provider-supplied-unverified</c>.
/// </summary>
internal sealed class MailboxAuthenticityEvaluator
{
    /// <summary>Passthrough provenance marker confirming provider verdicts are retained without re-verification.</summary>
    public const string ProviderSuppliedUnverifiedProvenance = "provider-supplied-unverified";

    private readonly MailboxAuthenticityStrictness _defaultStrictness;

    /// <summary>Initializes a new instance using the default <see cref="MailboxAuthenticityStrictness.Strict"/> posture.</summary>
    public MailboxAuthenticityEvaluator()
        : this(MailboxAuthenticityStrictness.Strict)
    {
    }

    /// <summary>Initializes a new instance with an explicit default strictness posture (<c>Strict</c> or <c>Paranoid</c>).</summary>
    /// <param name="defaultStrictness">The default strictness used when a command omits an explicit policy snapshot.</param>
    public MailboxAuthenticityEvaluator(MailboxAuthenticityStrictness defaultStrictness)
        => _defaultStrictness = defaultStrictness is MailboxAuthenticityStrictness.Strict or MailboxAuthenticityStrictness.Paranoid
            ? defaultStrictness
            : MailboxAuthenticityStrictness.Strict;

    /// <summary>Evaluates authenticity metadata and sender posture for a capture command.</summary>
    /// <param name="command">The mailbox intake command.</param>
    /// <returns>The deterministic <see cref="MailboxAuthenticityDecision"/>.</returns>
    public MailboxAuthenticityDecision Evaluate(CaptureMailboxMessageIntake command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Evaluate(command.Authenticity, command.Source?.DelegatedSender, command.Source?.ExternalSender);
    }

    /// <summary>Evaluates authenticity metadata, delegated-send posture, and external-sender posture.</summary>
    /// <param name="authenticity">Optional authenticity metadata snapshot.</param>
    /// <param name="delegatedSender">Optional delegated sender snapshot.</param>
    /// <param name="externalSender">Optional external sender posture.</param>
    /// <returns>The deterministic <see cref="MailboxAuthenticityDecision"/>.</returns>
    public MailboxAuthenticityDecision Evaluate(
        MailboxAuthenticityMetadata? authenticity,
        MailboxDelegatedSenderSnapshot? delegatedSender,
        MailboxExternalSenderPosture? externalSender)
    {
        bool isExternal = externalSender?.ExternalSender ?? true;
        MailboxDelegatedSenderState? delegatedState = delegatedSender?.State;

        MailboxAuthenticityStrictness strictness = _defaultStrictness;
        if (authenticity?.StrictnessPolicy is { } policy)
        {
            if (!Enum.IsDefined(policy.Strictness) || policy.Strictness == MailboxAuthenticityStrictness.Permissive)
            {
                return new MailboxAuthenticityDecision(
                    MailboxIntakeOutcomeState.Terminal,
                    ChatBotMessageCodes.AuthenticityStrictnessInvalid,
                    IsInvalidPolicy: true,
                    HasAnomaly: true,
                    MailboxAuthenticityStrictness.Strict,
                    ProviderSuppliedUnverifiedProvenance,
                    ["authenticity-strictness-invalid"],
                    isExternal,
                    delegatedState);
            }

            strictness = policy.Strictness;
        }

        List<string> reasons = [];

        if (authenticity is not null)
        {
            if (authenticity.AuthenticationResults is { } results)
            {
                InspectVerdict(reasons, "spf", results.Spf);
                InspectVerdict(reasons, "dkim", results.Dkim);
                InspectVerdict(reasons, "dmarc", results.Dmarc);
                InspectVerdict(reasons, "compauth", results.CompositeAuthentication);

                if (results.Spf == MailboxAuthenticationVerdictKind.NotSupplied &&
                    results.Dkim == MailboxAuthenticationVerdictKind.NotSupplied &&
                    results.Dmarc == MailboxAuthenticationVerdictKind.NotSupplied &&
                    results.CompositeAuthentication == MailboxAuthenticationVerdictKind.NotSupplied)
                {
                    reasons.Add("authentication-results-not-supplied");
                }
            }
            else
            {
                reasons.Add("authentication-results-missing");
            }

            if (authenticity.HeaderInspection is { } headers)
            {
                InspectHeaderState(reasons, "from", headers.From);
                InspectHeaderState(reasons, "reply-to", headers.ReplyTo);
                InspectHeaderState(reasons, "sender", headers.Sender);
                InspectHeaderState(reasons, "x-original-sender", headers.XOriginalSender);

                if (headers.Discrepancies is not null)
                {
                    foreach (MailboxHeaderDiscrepancyKind discrepancy in headers.Discrepancies)
                    {
                        reasons.Add($"header-discrepancy:{DiscrepancyToken(discrepancy)}");
                    }
                }
            }
            else
            {
                reasons.Add("header-inspection-missing");
            }
        }

        if (delegatedSender is not null)
        {
            if (!Enum.IsDefined(delegatedSender.State) || delegatedSender.State == MailboxDelegatedSenderState.Ambiguous)
            {
                reasons.Add("delegated-sender-ambiguous");
            }

            if (delegatedSender.Discrepancies is not null)
            {
                foreach (MailboxHeaderDiscrepancyKind discrepancy in delegatedSender.Discrepancies)
                {
                    reasons.Add($"delegated-discrepancy:{DiscrepancyToken(discrepancy)}");
                }
            }
        }

        string[] distinctReasons = reasons.Distinct(StringComparer.Ordinal).ToArray();
        if (distinctReasons.Length > 0)
        {
            return strictness == MailboxAuthenticityStrictness.Paranoid
                ? new MailboxAuthenticityDecision(
                    MailboxIntakeOutcomeState.Terminal,
                    "authenticity_blocked",
                    IsInvalidPolicy: false,
                    HasAnomaly: true,
                    strictness,
                    ProviderSuppliedUnverifiedProvenance,
                    distinctReasons,
                    isExternal,
                    delegatedState)
                : new MailboxAuthenticityDecision(
                    MailboxIntakeOutcomeState.Review,
                    "authenticity_review_required",
                    IsInvalidPolicy: false,
                    HasAnomaly: true,
                    strictness,
                    ProviderSuppliedUnverifiedProvenance,
                    distinctReasons,
                    isExternal,
                    delegatedState);
        }

        return new MailboxAuthenticityDecision(
            MailboxIntakeOutcomeState.Captured,
            "authenticity_verified_passthrough",
            IsInvalidPolicy: false,
            HasAnomaly: false,
            strictness,
            ProviderSuppliedUnverifiedProvenance,
            [],
            isExternal,
            delegatedState);
    }

    private static void InspectVerdict(List<string> reasons, string label, MailboxAuthenticationVerdictKind verdict)
    {
        if (!Enum.IsDefined(verdict))
        {
            reasons.Add($"{label}-unknown");
            return;
        }

        if (verdict is MailboxAuthenticationVerdictKind.Pass
            or MailboxAuthenticationVerdictKind.BestGuessPass
            or MailboxAuthenticationVerdictKind.NotSupplied)
        {
            return;
        }

        reasons.Add($"{label}-{VerdictToken(verdict)}");
    }

    private static void InspectHeaderState(List<string> reasons, string label, MailboxHeaderValueState state)
    {
        if (!Enum.IsDefined(state))
        {
            reasons.Add($"header-{label}-invalid");
            return;
        }

        if (state is MailboxHeaderValueState.Malformed or MailboxHeaderValueState.Ambiguous)
        {
            reasons.Add($"header-{label}-{HeaderStateToken(state)}");
        }
    }

    private static string VerdictToken(MailboxAuthenticationVerdictKind verdict)
        => verdict switch
        {
            MailboxAuthenticationVerdictKind.Fail => "fail",
            MailboxAuthenticationVerdictKind.SoftFail => "softfail",
            MailboxAuthenticationVerdictKind.Neutral => "neutral",
            MailboxAuthenticationVerdictKind.None => "none",
            MailboxAuthenticationVerdictKind.TempError => "temperror",
            MailboxAuthenticationVerdictKind.PermError => "permerror",
            MailboxAuthenticationVerdictKind.Malformed => "malformed",
            MailboxAuthenticationVerdictKind.Ambiguous => "ambiguous",
            _ => "unknown",
        };

    private static string HeaderStateToken(MailboxHeaderValueState state)
        => state switch
        {
            MailboxHeaderValueState.Malformed => "malformed",
            MailboxHeaderValueState.Ambiguous => "ambiguous",
            _ => "invalid",
        };

    private static string DiscrepancyToken(MailboxHeaderDiscrepancyKind discrepancy)
        => discrepancy switch
        {
            MailboxHeaderDiscrepancyKind.MultipleAuthenticationResults => "multiple-authentication-results",
            MailboxHeaderDiscrepancyKind.FromSenderMismatch => "from-sender-mismatch",
            MailboxHeaderDiscrepancyKind.FromReplyToMismatch => "from-reply-to-mismatch",
            MailboxHeaderDiscrepancyKind.SenderReplyToMismatch => "sender-reply-to-mismatch",
            MailboxHeaderDiscrepancyKind.FromXOriginalSenderMismatch => "from-x-original-sender-mismatch",
            MailboxHeaderDiscrepancyKind.MalformedFrom => "malformed-from",
            MailboxHeaderDiscrepancyKind.MalformedSender => "malformed-sender",
            MailboxHeaderDiscrepancyKind.MalformedReplyTo => "malformed-reply-to",
            MailboxHeaderDiscrepancyKind.MalformedXOriginalSender => "malformed-x-original-sender",
            _ => "unknown-discrepancy",
        };
}
