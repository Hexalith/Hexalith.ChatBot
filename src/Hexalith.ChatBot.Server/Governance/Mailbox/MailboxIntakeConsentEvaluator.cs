using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Pure fail-closed evaluator gating mailbox intake persistence on required consent/lawful-basis metadata (R20/FR20).
/// Composes <see cref="ConsentRequirementPolicy"/>, <see cref="ConsentGate"/>, and <see cref="ConsentRequirementMatrix.Published"/>
/// without forking the governed consent token sets.
/// </summary>
internal sealed class MailboxIntakeConsentEvaluator
{
    private readonly ConsentRequirementProfile _defaultProfile;

    /// <summary>Initializes a new instance using <see cref="ConsentRequirementMatrix.Published"/>.</summary>
    public MailboxIntakeConsentEvaluator()
        : this(ConsentRequirementMatrix.Published)
    {
    }

    /// <summary>Initializes a new instance with an explicit default requirement profile.</summary>
    /// <param name="defaultProfile">The default consent requirement profile.</param>
    public MailboxIntakeConsentEvaluator(ConsentRequirementProfile defaultProfile)
    {
        ArgumentNullException.ThrowIfNull(defaultProfile);
        _defaultProfile = defaultProfile;
    }
    /// <summary>Evaluates consent and lawful-basis requirements for a mailbox capture command.</summary>
    /// <param name="command">The mailbox intake command.</param>
    /// <param name="requirementProfile">Optional tenant requirement profile; defaults to <see cref="ConsentRequirementMatrix.Published"/>.</param>
    /// <returns>The deterministic fail-closed <see cref="MailboxIntakeConsentDecision"/>.</returns>
    public MailboxIntakeConsentDecision Evaluate(
        CaptureMailboxMessageIntake command,
        ConsentRequirementProfile? requirementProfile = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Evaluate(command.ConsentBasis, command.Source?.ExternalSender,
            command.Source?.ContentProvenance, command.Attachments is { Count: > 0 }, requirementProfile);
    }

    /// <summary>Checks the persisted basis against the same rules as intake.</summary>
    internal MailboxIntakeConsentDecision Evaluate(MailboxIntakeConsentBasisSnapshot? basis,
        MailboxExternalSenderPosture? externalSender, MailboxContentProvenance? contentProvenance,
        bool hasAttachments, ConsentRequirementProfile? requirementProfile = null)
    {
        ConsentRequirementProfile profile = requirementProfile ?? _defaultProfile;

        List<string> triggeredSubjects = [];
        if (externalSender is null || externalSender.ExternalSender)
        {
            triggeredSubjects.Add(ConsentSubjectKinds.ExternalParticipant);
        }

        if (contentProvenance is { ContentPresent: true } or { SubjectPresent: true })
        {
            triggeredSubjects.Add(ConsentSubjectKinds.RetainedContent);
        }

        if (hasAttachments)
        {
            triggeredSubjects.Add(ConsentSubjectKinds.Attachment);
        }

        bool basisMalformed = false;
        HashSet<string> coveredSubjects = new(StringComparer.Ordinal);
        if (basis is not null)
        {
            if (basis.SubjectKinds is null ||
                basis.SubjectKinds.Count == 0 ||
                basis.SubjectKinds.Count > 8 ||
                !ConsentLawfulBases.Contains(basis.Basis) ||
                !ConsentRecordStatuses.Contains(basis.RecordStatus) ||
                !ComplianceRetentionClassIds.All.Contains(basis.RetentionClass) ||
                MailboxSourceActivationEvaluator.SanitizeNoAtToken(basis.Purpose) is null ||
                MailboxSourceActivationEvaluator.SanitizeNoAtToken(basis.PolicyVersion) is null ||
                MailboxSourceActivationEvaluator.SanitizeNoAtToken(basis.EvidenceReference) is null ||
                (basis.ConsentRecordRef is not null && MailboxSourceActivationEvaluator.SanitizeNoAtToken(basis.ConsentRecordRef) is null))
            {
                basisMalformed = true;
            }
            else
            {
                foreach (string subjectKind in basis.SubjectKinds)
                {
                    if (!ConsentSubjectKinds.Contains(subjectKind))
                    {
                        basisMalformed = true;
                        if (!triggeredSubjects.Contains("unknown-subject", StringComparer.Ordinal))
                        {
                            triggeredSubjects.Add("unknown-subject");
                        }
                    }
                    else
                    {
                        _ = coveredSubjects.Add(subjectKind);
                        if (!triggeredSubjects.Contains(subjectKind, StringComparer.Ordinal))
                        {
                            triggeredSubjects.Add(subjectKind);
                        }
                    }
                }
            }
        }

        string[] distinctSubjects = triggeredSubjects.Distinct(StringComparer.Ordinal).ToArray();
        List<string> requiredSubjects = [];
        List<string> missingSubjects = [];

        foreach (string subjectKind in distinctSubjects)
        {
            string disposition = ConsentRequirementPolicy.Evaluate(subjectKind, profile);
            if (string.Equals(disposition, ConsentRequirementDispositions.Required, StringComparison.Ordinal))
            {
                requiredSubjects.Add(subjectKind);
            }

            string? activeStatus = !basisMalformed && basis is not null && coveredSubjects.Contains(subjectKind)
                ? basis.RecordStatus
                : null;
            string gateDecision = ConsentGate.Evaluate(disposition, activeStatus);
            if (!string.Equals(gateDecision, ConsentGateDecisions.Satisfied, StringComparison.Ordinal))
            {
                missingSubjects.Add(string.IsNullOrWhiteSpace(subjectKind) ? "unknown-subject" : subjectKind);
            }
        }

        if (basisMalformed && missingSubjects.Count == 0)
        {
            missingSubjects.Add("invalid-consent-basis");
        }

        if (missingSubjects.Count > 0)
        {
            return new MailboxIntakeConsentDecision(
                IsSatisfied: false,
                MailboxIntakeOutcomeState.Review,
                ChatBotMessageCodes.ConsentBasisMissing,
                requiredSubjects,
                missingSubjects,
                []);
        }

        List<string> refs = [];
        if (basis is not null)
        {
            refs.Add($"consent-basis:{basis.Basis}");
            refs.Add($"consent-status:{basis.RecordStatus}");
            refs.Add($"consent-purpose:{basis.Purpose}");
            refs.Add($"consent-policy:{basis.PolicyVersion}");
            refs.Add($"consent-retention:{basis.RetentionClass}");
            refs.Add($"consent-evidence:{basis.EvidenceReference}");
            if (basis.ConsentRecordRef is not null)
            {
                refs.Add($"consent-record:{basis.ConsentRecordRef}");
            }

            foreach (string subject in coveredSubjects.Order(StringComparer.Ordinal))
            {
                refs.Add($"consent-subject:{subject}");
            }
        }

        return new MailboxIntakeConsentDecision(
            IsSatisfied: true,
            MailboxIntakeOutcomeState.Captured,
            "consent_basis_satisfied",
            requiredSubjects,
            [],
            refs);
    }
}
