using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Association.Scoring;
using Hexalith.EventStore.Client.Subscriptions;

namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Normalizes association knobs for comparison, rollback and exact calibration binding.</summary>
internal static class AssociationPolicyValues
{
    /// <summary>Interprets validated association values in their effective scoring form.</summary>
    internal static EffectiveAssociationPolicy Read(TenantPolicyChangeSet values, string version, string? evaluationRun)
    {
        TenantPolicyValue high = values.Values.Single(static value => value.KnobId == TenantPolicyKnobIds.AssociationTHigh);
        TenantPolicyValue low = values.Values.Single(static value => value.KnobId == TenantPolicyKnobIds.AssociationTLow);
        TenantPolicyValue rules = values.Values.Single(static value => value.KnobId == TenantPolicyKnobIds.MailboxRoutingRules);
        TenantPolicyValue? evidence = values.Values.SingleOrDefault(static value => value.KnobId == TenantPolicyKnobIds.AssociationRequiredEvidence);
        TenantPolicyValue? correctionEvidence = values.Values.SingleOrDefault(static value => value.KnobId == TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled);
        return new(new(high.NumberValue!.Value, low.NumberValue!.Value, version, evaluationRun),
            rules.AssociationRulesValue ?? [], evidence?.RequiredAssociationEvidenceValue ?? [])
        {
            CorrectionEvidenceEnabled = correctionEvidence?.BoolValue == true,
        };
    }

    /// <summary>Computes a stable fingerprint over the normalized effective association values.</summary>
    internal static string Fingerprint(TenantPolicyChangeSet values)
        => EffectiveFingerprint(Read(values, AssociationThresholdPolicySnapshot.DefaultM0.PolicyVersion, null));

    /// <summary>Recreates the approved calibration binding from the active scoring policy.</summary>
    internal static string EffectiveFingerprint(EffectiveAssociationPolicy policy)
    {
        if (!policy.CorrectionEvidenceEnabled)
        {
            return EventStorePayloadFingerprint.Compute(JsonSerializer.SerializeToUtf8Bytes(new
            {
                policy.Thresholds.THigh,
                policy.Thresholds.TLow,
                Rules = policy.Rules.OrderBy(static rule => rule.RoutingRuleId, StringComparer.Ordinal),
                RequiredEvidence = policy.RequiredEvidence.Order(),
            }));
        }

        return EventStorePayloadFingerprint.Compute(JsonSerializer.SerializeToUtf8Bytes(new
        {
            policy.Thresholds.THigh,
            policy.Thresholds.TLow,
            Rules = policy.Rules.OrderBy(static rule => rule.RoutingRuleId, StringComparer.Ordinal),
            RequiredEvidence = policy.RequiredEvidence.Order(),
            policy.CorrectionEvidenceEnabled,
        }));
    }

    /// <summary>Selects the scorer kernel version bound to calibration and activation audit for the effective policy.</summary>
    internal static string ExpectedScorerVersion(EffectiveAssociationPolicy policy)
        => policy.CorrectionEvidenceEnabled
            ? CorrectionLearnedSignalScorer.CurrentM1KernelVersion
            : DeterministicAssociationScorer.CurrentKernelVersion;

    /// <summary>Rejects restrictions that lower a threshold, enable M1 correction evidence, or change deterministic evidence without calibration.</summary>
    internal static bool RequiresCalibration(EffectiveAssociationPolicy current, EffectiveAssociationPolicy proposed)
        => proposed.Thresholds.THigh < current.Thresholds.THigh || proposed.Thresholds.TLow < current.Thresholds.TLow ||
            !current.Rules.SequenceEqual(proposed.Rules) || !current.RequiredEvidence.SequenceEqual(proposed.RequiredEvidence) ||
            (!current.CorrectionEvidenceEnabled && proposed.CorrectionEvidenceEnabled);
}
