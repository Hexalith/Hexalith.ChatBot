namespace Hexalith.ChatBot.Server.Governance.IntentDetection;

/// <summary>
/// Read-only, independently versioned contract for evaluating conversation message intent.
/// Must never mutate Project state, create proposals, invoke approvals, or consult association/risk classifiers.
/// </summary>
internal interface ITaskIntentDetector
{
    /// <summary>Gets the immutable runtime artifact and calibration descriptor for this detector.</summary>
    TaskIntentDetectorArtifactDescriptor Descriptor { get; }

    /// <summary>
    /// Evaluates a permitted source message and returns a closed categorical intent label or typed indeterminate/failure state.
    /// </summary>
    /// <param name="input">Immutable evaluation input bound to tenant, Project, and exact source version.</param>
    /// <returns>A side-effect-free evaluation result with validated offsets when available.</returns>
    TaskIntentEvaluationResult Evaluate(TaskIntentEvaluationInput input);
}
