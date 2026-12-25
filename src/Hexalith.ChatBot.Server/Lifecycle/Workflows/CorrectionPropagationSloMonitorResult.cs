namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>Outcome produced by <see cref="CorrectionPropagationSloMonitor"/> for one correction workflow.</summary>
/// <param name="Outcome">Bounded outcome token (<c>not-overdue</c>, <c>already-completed</c>, <c>delayed</c>, <c>audit-unavailable</c>, or <c>unconfirmed</c>).</param>
/// <param name="IncidentId">Canonical P2 incident identifier when delayed.</param>
/// <param name="OwnerRole">Accountable operations owner role when delayed.</param>
/// <param name="NextSafeAction">Next safe action exposed to operators and users.</param>
/// <param name="ManualRecoveryCommand">Declared manual recovery command name.</param>
internal sealed record CorrectionPropagationSloMonitorResult(
    string Outcome,
    string? IncidentId = null,
    string? OwnerRole = null,
    string? NextSafeAction = null,
    string? ManualRecoveryCommand = null);
