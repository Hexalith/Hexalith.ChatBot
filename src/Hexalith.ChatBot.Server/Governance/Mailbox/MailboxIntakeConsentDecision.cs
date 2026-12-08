using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Server.Governance.Mailbox;

/// <summary>
/// Pure fail-closed consent and lawful-basis gate decision for a mailbox message intake command (R20/FR20).
/// </summary>
/// <param name="IsSatisfied">Indicates whether all required consent/lawful-basis subjects are satisfied.</param>
/// <param name="OutcomeState"><c>Captured</c> when satisfied; <c>Review</c> when a required basis is missing or inactive.</param>
/// <param name="ReasonCode">Bounded safe reason code (<c>consent_basis_satisfied</c> or <c>consent_basis_missing</c>).</param>
/// <param name="RequiredSubjectKinds">Governed <see cref="Hexalith.ChatBot.Contracts.Commands.ConsentSubjectKinds"/> required by policy for this message.</param>
/// <param name="MissingSubjectKinds">Governed subject kinds missing an active lawful basis.</param>
/// <param name="SafeMetadataRefs">Metadata-only non-<c>@</c> consent basis references suitable for audit and persistence.</param>
internal sealed record MailboxIntakeConsentDecision(
    bool IsSatisfied,
    MailboxIntakeOutcomeState OutcomeState,
    string ReasonCode,
    IReadOnlyList<string> RequiredSubjectKinds,
    IReadOnlyList<string> MissingSubjectKinds,
    IReadOnlyList<string> SafeMetadataRefs);
