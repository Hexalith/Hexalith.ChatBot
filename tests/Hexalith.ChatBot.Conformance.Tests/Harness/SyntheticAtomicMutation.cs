namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>A trusted admitted snapshot for the isolated fixture, not a public command or caller payload.</summary>
/// <param name="Tenant">The trusted tenant.</param>
/// <param name="Actor">The trusted actor.</param>
/// <param name="ActorType">The declared type of the trusted actor.</param>
/// <param name="Origin">The immutable surface origin.</param>
/// <param name="Command">The exact synthetic command name.</param>
/// <param name="Resource">The owner stream's resource.</param>
/// <param name="Decision">The admission decision.</param>
/// <param name="Reason">The safe admission reason.</param>
/// <param name="Correlation">The correlation identity.</param>
/// <param name="Policy">The applied policy reference.</param>
/// <param name="Approval">The applied approval or its explicit inapplicability.</param>
/// <param name="Source">The applied source evidence or its explicit inapplicability.</param>
/// <param name="Operation">The canonical operation identity.</param>
/// <param name="From">The expected prior state.</param>
/// <param name="To">The admitted successor state.</param>
/// <param name="Redaction">The evidence redaction disposition.</param>
/// <param name="ExpectedRevision">The expected owner revision or zero for a fresh stream.</param>
/// <param name="ExpectedPredecessor">The expected preceding envelope digest or the explicit genesis sentinel.</param>
/// <param name="IdempotencyKey">The tenant-scoped lifetime retry identity.</param>
/// <param name="DecisionSlot">Tenant-scoped human decision fence, when applicable.</param>
internal sealed record SyntheticAtomicMutation(
    string Tenant,
    string Actor,
    string ActorType,
    string Origin,
    string Command,
    string Resource,
    string Decision,
    string Reason,
    string Correlation,
    string Policy,
    SyntheticAtomicEvidence? Approval,
    SyntheticAtomicEvidence? Source,
    string Operation,
    string From,
    string To,
    string Redaction,
    long ExpectedRevision,
    string ExpectedPredecessor,
    string IdempotencyKey,
    string? DecisionSlot = null);
