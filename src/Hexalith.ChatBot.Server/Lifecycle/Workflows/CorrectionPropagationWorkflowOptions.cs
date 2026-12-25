using Hexalith.ChatBot.Server.Projections;

namespace Hexalith.ChatBot.Server.Lifecycle.Workflows;

/// <summary>
/// Hosted Dapr Workflow configuration bound from <c>ChatBot:Workflow</c>.
/// Fails closed if the workflow store shares EventStore internals or ChatBot read-model state,
/// or if retry settings attempt to relax approved Retry Profile v1.
/// </summary>
internal sealed class CorrectionPropagationWorkflowOptions
{
    /// <summary>Configuration section path for hosted workflow settings.</summary>
    public const string SectionName = "ChatBot:Workflow";

    /// <summary>Dedicated Dapr actor-capable state store backing hosted workflow state.</summary>
    public string StateStoreName { get; set; } = ChatBotReadModelStoreNames.WorkflowStateStoreName;

    /// <summary>Declared retry profile version (approved Retry Profile v1 or stricter <c>retry-profile.v1.*</c>).</summary>
    public string RetryProfileVersion { get; set; } = CorrectionPropagationRetryProfile.VersionV1;

    /// <summary>Optional stricter automatic-retry ceiling (excluding the initial attempt).</summary>
    public int? MaxAutomaticRetries { get; set; }

    /// <summary>Optional initial exponential backoff duration.</summary>
    public TimeSpan? InitialBackoff { get; set; }

    /// <summary>Optional stricter maximum exponential backoff cap.</summary>
    public TimeSpan? MaxBackoff { get; set; }

    /// <summary>Bounded per-activity execution lease duration before lease expiry triggers retry/containment.</summary>
    public TimeSpan? ActivityLeaseDuration { get; set; }

    /// <summary>Optional extra reason codes made non-retryable by a stricter deployment/tenant profile.</summary>
    public string[] AdditionalTerminalReasons { get; set; } = [];

    /// <summary>Validates that the workflow state store is isolated and retry settings conform to Retry Profile v1.</summary>
    /// <returns>The validated <see cref="CorrectionPropagationRetryProfile"/>.</returns>
    public CorrectionPropagationRetryProfile ValidateAndResolveProfile()
    {
        if (string.IsNullOrWhiteSpace(StateStoreName))
        {
            throw new InvalidOperationException(
                $"{SectionName}:StateStoreName must be configured to a dedicated workflow state store.");
        }

        string normalizedStore = StateStoreName.Trim();
        if (string.Equals(normalizedStore, "statestore", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalizedStore, ChatBotReadModelStoreNames.StateStoreName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{SectionName}:StateStoreName ('{normalizedStore}') cannot reuse EventStore's 'statestore' or ChatBot's read-model store '{ChatBotReadModelStoreNames.StateStoreName}'.");
        }

        return CorrectionPropagationRetryProfile.CreateValidated(
            RetryProfileVersion,
            MaxAutomaticRetries,
            InitialBackoff,
            MaxBackoff,
            ActivityLeaseDuration,
            AdditionalTerminalReasons);
    }
}
