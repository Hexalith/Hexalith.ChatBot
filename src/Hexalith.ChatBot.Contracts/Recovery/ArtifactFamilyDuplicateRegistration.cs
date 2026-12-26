namespace Hexalith.ChatBot.Contracts.Recovery;

/// <summary>
/// Mandatory registration contract for every artifact family that consumes a mailbox source
/// or an email-to-project association outcome (Story 2.13 AC7).
/// </summary>
/// <param name="FamilyId">Stable kebab-case identifier of the artifact family.</param>
/// <param name="ConsumesMailboxSource">True when the family consumes immutable mailbox source captures.</param>
/// <param name="ConsumesAssociationOutcome">True when the family consumes email-to-project association outcomes.</param>
/// <param name="StableIdentityFormula">Authoritative lifetime identity derivation formula.</param>
/// <param name="SemanticEquivalenceRule">Rule defining semantically equivalent retries versus conflicts.</param>
/// <param name="DuplicateSuppressionRule">How duplicate delivery or equivalent replay is suppressed without side effects.</param>
/// <param name="TransitionContract">Allowed lifecycle transitions and terminal immutability rule.</param>
/// <param name="RetryOrSuccessorBehavior">Family-specific retry or linked successor contract.</param>
/// <param name="EndStateAssertionTest">Fully qualified <c>TypeName.MethodName</c> end-state test proving no duplicate effects.</param>
/// <param name="ConsumerContractTypeNames">Contract command/query/event type names governed by this registration.</param>
/// <param name="IsActivated">True when the family is active on the command spine.</param>
public sealed record ArtifactFamilyDuplicateRegistration(
    string FamilyId,
    bool ConsumesMailboxSource,
    bool ConsumesAssociationOutcome,
    string StableIdentityFormula,
    string SemanticEquivalenceRule,
    string DuplicateSuppressionRule,
    string TransitionContract,
    string RetryOrSuccessorBehavior,
    string EndStateAssertionTest,
    IReadOnlyList<string> ConsumerContractTypeNames,
    bool IsActivated = true);
