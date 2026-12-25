using Hexalith.ChatBot.Server.Association;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

internal sealed record CorrectionPropagationActivityRequest(
    string TenantId,
    string AssociationId,
    string IntakeId,
    string CorrectionId,
    string WorkflowInstanceId,
    string StoreKey,
    long SourceVersion,
    string PriorProjectId,
    string CorrectedProjectId,
    string CorrectedCaseId,
    DateTimeOffset StartedAtUtc,
    string CorrelationId,
    string? RemoteOperationId = null,
    CorrectionImpactItem? ImpactItem = null,
    string? OperationId = null,
    long ExpectedRevision = 0,
    string? AttemptId = null,
    DateTimeOffset? CorrectionStartedAtUtc = null,
    string? CommittedIncidentId = null);
