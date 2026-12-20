using System.Collections.ObjectModel;

using Hexalith.ChatBot.Contracts.Enums;

namespace Hexalith.ChatBot.Contracts.Commands;

public static class TenantPolicySchema
{
    /// <summary>Identifies the knobs controlled by the association approval workflow.</summary>
    public static bool IsAssociationKnob(string? knobId)
        => knobId is TenantPolicyKnobIds.AssociationTHigh or TenantPolicyKnobIds.AssociationTLow
            or TenantPolicyKnobIds.MailboxRoutingRules or TenantPolicyKnobIds.AssociationRequiredEvidence
            or TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled;

    /// <summary>Identifies the evidence classes eligible for deterministic association.</summary>
    public static bool IsAssociationEvidence(AssociationSignalClass signalClass)
        => signalClass is AssociationSignalClass.ExplicitProjectIdentifier or AssociationSignalClass.MailboxRoutingRule
            or AssociationSignalClass.ConversationThreadIdentifier;

    private static readonly IReadOnlyDictionary<string, TenantPolicyKnobDefinition> DefinitionMap = BuildDefinitions()
        .ToDictionary(static definition => definition.KnobId, StringComparer.Ordinal);

    public static IReadOnlyList<AiActionRiskActionClass> RequiredAiActionClasses { get; } =
    [
        AiActionRiskActionClass.ModifiesState,
        AiActionRiskActionClass.ExposesFiles,
        AiActionRiskActionClass.SendsExternal,
        AiActionRiskActionClass.CreatesTasks,
        AiActionRiskActionClass.InvokesTools,
        AiActionRiskActionClass.ActsOnBehalf,
    ];

    public static IReadOnlyList<TenantPolicyKnobDefinition> Definitions { get; } = DefinitionMap.Values
        .OrderBy(static definition => definition.KnobId, StringComparer.Ordinal)
        .ToArray();

    public static IReadOnlyList<TenantPolicyValue> DefaultM0Values { get; } = Array.AsReadOnly<TenantPolicyValue>(
    [
        new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: AssociationThresholdPolicySnapshot.DefaultM0High),
        new(TenantPolicyKnobIds.AssociationTLow, NumberValue: AssociationThresholdPolicySnapshot.DefaultM0Low),
        new(TenantPolicyKnobIds.AttachmentsUnsafeHandling, StringValue: TenantPolicyUnsafeAttachmentHandling.Quarantine),
        new(TenantPolicyKnobIds.AiActionLowRiskAllowed, AiActionLowRiskAllowed: new ReadOnlyDictionary<AiActionRiskActionClass, bool>(
            RequiredAiActionClasses.ToDictionary(static value => value, static _ => false))),
        new(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue: []),
        new(TenantPolicyKnobIds.AssociationRequiredEvidence, RequiredAssociationEvidenceValue: []),
    ]);

    public static bool TryGetDefinition(string? knobId, out TenantPolicyKnobDefinition definition)
        => DefinitionMap.TryGetValue(knobId ?? string.Empty, out definition!);

    public static bool IsSensitive(string knobId)
        => TryGetDefinition(knobId, out TenantPolicyKnobDefinition definition) &&
            definition.Sensitivity is TenantPolicyKnobSensitivity.SecuritySensitive;

    public static TenantPolicyValidationResult Validate(TenantPolicyChangeSet? changeSet)
        => Validate(changeSet, historical: false);

    /// <summary>Validates previously recorded policy values without making opaque routing references actionable.</summary>
    public static TenantPolicyValidationResult ValidateHistoricalSnapshot(TenantPolicyChangeSet? changeSet)
        => Validate(changeSet, historical: true);

    private static TenantPolicyValidationResult Validate(TenantPolicyChangeSet? changeSet, bool historical)
    {
        if (changeSet?.Values is null || changeSet.Values.Count == 0)
        {
            return TenantPolicyValidationResult.Invalid("policy_change_set_empty");
        }

        List<string> errors = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        double? lowThreshold = null;
        double? highThreshold = null;
        foreach (TenantPolicyValue value in changeSet.Values)
        {
            if (value is null || !IsSafePolicyToken(value.KnobId) || !seen.Add(value.KnobId))
            {
                errors.Add("policy_knob_id_invalid");
                continue;
            }

            if (!DefinitionMap.TryGetValue(value.KnobId, out TenantPolicyKnobDefinition? definition))
            {
                errors.Add($"unknown_knob:{value.KnobId}");
                continue;
            }

            int priorErrorCount = errors.Count;
            errors.AddRange(ValidateValue(definition, value, historical));
            if (errors.Count == priorErrorCount)
            {
                if (value.KnobId == TenantPolicyKnobIds.AssociationTLow)
                {
                    lowThreshold = value.NumberValue;
                }
                else if (value.KnobId == TenantPolicyKnobIds.AssociationTHigh)
                {
                    highThreshold = value.NumberValue;
                }
            }
        }

        if (lowThreshold >= highThreshold)
        {
            errors.Add($"range_invalid:{TenantPolicyKnobIds.AssociationTLow}");
        }

        return errors.Count == 0
            ? TenantPolicyValidationResult.Valid
            : new TenantPolicyValidationResult(false, errors);
    }

    /// <summary>Validates partial values against the complete effective policy.</summary>
    public static TenantPolicyValidationResult ValidateMerged(TenantPolicyChangeSet? changes, TenantPolicyChangeSet effective)
    {
        ArgumentNullException.ThrowIfNull(effective);
        TenantPolicyValidationResult result = Validate(changes);
        if (changes is null || !result.IsValid)
        {
            return result;
        }

        HashSet<string> changed = changes.Values.Select(static value => value.KnobId).ToHashSet(StringComparer.Ordinal);
        return Validate(new TenantPolicyChangeSet(
            [.. effective.Values.Where(value => !changed.Contains(value.KnobId)), .. changes.Values]));
    }

    public static bool IsSafePolicyToken(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
            value.Length <= 160 &&
            value.All(static character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or ':');

    private static IEnumerable<TenantPolicyKnobDefinition> BuildDefinitions()
    {
        yield return new(TenantPolicyKnobIds.ReviewQueueMinimum, TenantPolicyKnobType.Double, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M0, 2, int.MaxValue);
        yield return new(TenantPolicyKnobIds.AssociationTHigh, TenantPolicyKnobType.Double, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M0, AssociationThresholdPolicySnapshot.MinimumM0High, 1.00);
        yield return new(TenantPolicyKnobIds.AssociationTLow, TenantPolicyKnobType.Double, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M0, AssociationThresholdPolicySnapshot.MinimumM0Low, 1.00);
        yield return new(TenantPolicyKnobIds.AttachmentsUnsafeHandling, TenantPolicyKnobType.Enum, TenantPolicyKnobSensitivity.Standard, TenantPolicySchemaVersions.M0, EnumValues: TenantPolicyUnsafeAttachmentHandling.All);
        yield return new(TenantPolicyKnobIds.AiActionLowRiskAllowed, TenantPolicyKnobType.AiActionLowRiskMap, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M0);
        yield return new(TenantPolicyKnobIds.MailboxRoutingRules, TenantPolicyKnobType.AssociationRules, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M0);
        yield return new(TenantPolicyKnobIds.AssociationRequiredEvidence, TenantPolicyKnobType.AssociationEvidence, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M0);
        yield return new(TenantPolicyKnobIds.AssociationCorrectionEvidenceEnabled, TenantPolicyKnobType.Boolean, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M1Preview);
        yield return new(TenantPolicyKnobIds.ApprovalRouting, TenantPolicyKnobType.String, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M1Preview);
        yield return new(TenantPolicyKnobIds.AdminPermissionScopes, TenantPolicyKnobType.AdminScopeList, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M1Preview);
        yield return new(TenantPolicyKnobIds.AllowlistVersionPin, TenantPolicyKnobType.String, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M1Preview);
        yield return new(TenantPolicyKnobIds.ClassifierExplanationLayerEnabled, TenantPolicyKnobType.Boolean, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M1Preview);
        yield return new(TenantPolicyKnobIds.InboundAuthenticityStrictness, TenantPolicyKnobType.Enum, TenantPolicyKnobSensitivity.SecuritySensitive, TenantPolicySchemaVersions.M1Preview, EnumValues: ["strict", "paranoid"]);

        // Story 7.8: standard triage-tuning knob (not security-sensitive — no blanket two-person rule). Lives in the
        // M1 set alongside `approval.routing`. The closed weight-set shape (exactly three declared dimensions, each
        // bounded by ApprovalPriorityWeights.Minimum/Maximum) is enforced in ValidateApprovalPriorityWeights.
        yield return new(TenantPolicyKnobIds.ApprovalPriorityWeights, TenantPolicyKnobType.ApprovalPriorityWeights, TenantPolicyKnobSensitivity.Standard, TenantPolicySchemaVersions.M1Preview, Commands.ApprovalPriorityWeights.MinimumWeight, Commands.ApprovalPriorityWeights.MaximumWeight);

        // Story 7.9: standard triage-tuning knob (not security-sensitive — no blanket two-person rule). Lives in the
        // M1 set alongside `approval.routing`/`approval.priority-weights`. The closed ceiling-set shape (exactly two
        // declared window dimensions, each bounded by NotificationThrottleCeilings.Minimum/Hourly|DailyMaximum) is
        // enforced in ValidateNotificationThrottleCeilings. The NFR46 maximum is a hard cap a tenant may only lower.
        yield return new(TenantPolicyKnobIds.NotificationThrottleCeilings, TenantPolicyKnobType.NotificationThrottleCeilings, TenantPolicyKnobSensitivity.Standard, TenantPolicySchemaVersions.M1Preview, Commands.NotificationThrottleCeilings.Minimum, Commands.NotificationThrottleCeilings.HourlyMaximum);

        // Story 7.10: standard triage-tuning knob (not security-sensitive — no blanket two-person rule). Lives in the
        // M1 set alongside the other anti-fatigue knobs. The closed single-dimension shape (exactly the
        // ReviewerBacklogThreshold record, bounded by Minimum/Maximum) is enforced in ValidateReviewerBacklogThreshold.
        // The NFR46 maximum (25) is a hard cap a tenant may only lower — never raise above (which would hide a backlog).
        yield return new(TenantPolicyKnobIds.ReviewerBacklogThreshold, TenantPolicyKnobType.ReviewerBacklogThreshold, TenantPolicyKnobSensitivity.Standard, TenantPolicySchemaVersions.M1Preview, Commands.ReviewerBacklogThreshold.Minimum, Commands.ReviewerBacklogThreshold.Maximum);
    }

    private static IEnumerable<string> ValidateValue(
        TenantPolicyKnobDefinition definition,
        TenantPolicyValue value, bool historical)
    {
        int populatedFields = (value.NumberValue.HasValue ? 1 : 0) + (value.StringValue is null ? 0 : 1) +
            (value.BoolValue.HasValue ? 1 : 0) + (value.AiActionLowRiskAllowed is null ? 0 : 1) +
            (value.StringListValue is null ? 0 : 1) + (value.AdminScopesValue is null ? 0 : 1) +
            (value.ApprovalPriorityWeightsValue is null ? 0 : 1) + (value.NotificationThrottleCeilingsValue is null ? 0 : 1) +
            (value.ReviewerBacklogThresholdValue is null ? 0 : 1) + (value.AssociationRulesValue is null ? 0 : 1) +
            (value.RequiredAssociationEvidenceValue is null ? 0 : 1);
        if (populatedFields != 1)
        {
            return [$"wrong_value_type:{definition.KnobId}"];
        }

        return definition.Type switch
        {
            TenantPolicyKnobType.Double => ValidateDouble(definition, value),
            TenantPolicyKnobType.Enum => ValidateEnum(definition, value),
            TenantPolicyKnobType.Boolean => ValidateBoolean(value),
            TenantPolicyKnobType.String => ValidateString(value),
            TenantPolicyKnobType.StringList => ValidateStringList(value),
            TenantPolicyKnobType.AdminScopeList => ValidateAdminScopes(value),
            TenantPolicyKnobType.AiActionLowRiskMap => ValidateAiActionLowRiskMap(value),
            TenantPolicyKnobType.ApprovalPriorityWeights => ValidateApprovalPriorityWeights(definition, value),
            TenantPolicyKnobType.NotificationThrottleCeilings => ValidateNotificationThrottleCeilings(definition, value),
            TenantPolicyKnobType.ReviewerBacklogThreshold => ValidateReviewerBacklogThreshold(definition, value),
            TenantPolicyKnobType.AssociationRules => ValidateAssociationRules(value, historical),
            TenantPolicyKnobType.AssociationEvidence => ValidateAssociationEvidence(value),
            _ => ["policy_knob_type_invalid"],
        };
    }

    private static IEnumerable<string> ValidateAssociationRules(TenantPolicyValue value, bool historical)
    {
        if (value.AssociationRulesValue is not { } rules)
        {
            if (historical)
            {
                return ValidateStringList(value);
            }

            // The previous schema serialized the empty default as a string list.
            return value.StringListValue is { Count: 0 } ? [] : [$"wrong_value_type:{value.KnobId}"];
        }

        List<string> errors = [];
        MailboxConfigurationSchema.ValidateRoutingRules(rules, errors);
        if (errors.Count == 0 && rules.GroupBy(static rule => (rule.Kind, rule.SourceContext)).Any(static group => group.Skip(1).Any()))
        {
            errors.Add("association_rule_selector_duplicate");
        }

        return errors;
    }

    private static IEnumerable<string> ValidateAssociationEvidence(TenantPolicyValue value)
        => value.RequiredAssociationEvidenceValue is { Count: <= 3 } evidence &&
            evidence.All(IsAssociationEvidence) && evidence.Distinct().Count() == evidence.Count
                ? []
                : [$"wrong_value_type:{value.KnobId}"];

    private static IEnumerable<string> ValidateNotificationThrottleCeilings(
        TenantPolicyKnobDefinition definition,
        TenantPolicyValue value)
    {
        // Closed ceiling set: exactly the NotificationThrottleCeilings record — no other value field may be set, and no
        // extra window dimension can be introduced. Above-maximum/out-of-range ceilings are rejected with the existing
        // safe codes so a tenant can only lower the NFR46 cap, never raise it.
        if (value.NotificationThrottleCeilingsValue is not { } ceilings || value.NumberValue is not null ||
            value.StringValue is not null || value.BoolValue is not null || value.AiActionLowRiskAllowed is not null ||
            value.StringListValue is not null || value.AdminScopesValue is not null || value.ApprovalPriorityWeightsValue is not null ||
            value.ReviewerBacklogThresholdValue is not null)
        {
            yield return $"wrong_value_type:{definition.KnobId}";
            yield break;
        }

        if (!ceilings.IsWithinBounds)
        {
            yield return $"range_invalid:{definition.KnobId}";
        }
    }

    private static IEnumerable<string> ValidateReviewerBacklogThreshold(
        TenantPolicyKnobDefinition definition,
        TenantPolicyValue value)
    {
        // Closed single-dimension threshold: exactly the ReviewerBacklogThreshold record — no other value field may be
        // set, and no extra dimension can be introduced. Above-maximum/out-of-range thresholds are rejected with the
        // existing safe codes so a tenant can only lower the NFR46 cap (alert sooner), never raise it above 25.
        if (value.ReviewerBacklogThresholdValue is not { } threshold || value.NumberValue is not null ||
            value.StringValue is not null || value.BoolValue is not null || value.AiActionLowRiskAllowed is not null ||
            value.StringListValue is not null || value.AdminScopesValue is not null || value.ApprovalPriorityWeightsValue is not null ||
            value.NotificationThrottleCeilingsValue is not null)
        {
            yield return $"wrong_value_type:{definition.KnobId}";
            yield break;
        }

        if (!threshold.IsWithinBounds)
        {
            yield return $"range_invalid:{definition.KnobId}";
        }
    }

    private static IEnumerable<string> ValidateApprovalPriorityWeights(
        TenantPolicyKnobDefinition definition,
        TenantPolicyValue value)
    {
        // Closed weight set: exactly the ApprovalPriorityWeights record — no other value field may be set, and no extra
        // dimension can be introduced. NaN/Infinity/out-of-range weights are rejected with the existing safe codes.
        if (value.ApprovalPriorityWeightsValue is not { } weights || value.NumberValue is not null ||
            value.StringValue is not null || value.BoolValue is not null || value.AiActionLowRiskAllowed is not null ||
            value.StringListValue is not null || value.AdminScopesValue is not null || value.NotificationThrottleCeilingsValue is not null ||
            value.ReviewerBacklogThresholdValue is not null)
        {
            yield return $"wrong_value_type:{definition.KnobId}";
            yield break;
        }

        if (!weights.IsWithinBounds)
        {
            yield return $"range_invalid:{definition.KnobId}";
        }
    }

    private static IEnumerable<string> ValidateDouble(
        TenantPolicyKnobDefinition definition,
        TenantPolicyValue value)
    {
        if (value.NumberValue is not { } number || double.IsNaN(number) || double.IsInfinity(number) ||
            value.StringValue is not null || value.BoolValue is not null || value.AiActionLowRiskAllowed is not null ||
            value.StringListValue is not null || value.AdminScopesValue is not null || value.ApprovalPriorityWeightsValue is not null || value.NotificationThrottleCeilingsValue is not null ||
            value.ReviewerBacklogThresholdValue is not null)
        {
            yield return $"wrong_value_type:{definition.KnobId}";
            yield break;
        }

        if (definition.KnobId == TenantPolicyKnobIds.ReviewQueueMinimum && number != Math.Truncate(number) ||
            definition.Minimum is { } minimum && number < minimum ||
            definition.Maximum is { } maximum && number > maximum)
        {
            yield return $"range_invalid:{definition.KnobId}";
        }
    }

    private static IEnumerable<string> ValidateEnum(TenantPolicyKnobDefinition definition, TenantPolicyValue value)
    {
        if (value.StringValue is null || value.NumberValue is not null || value.BoolValue is not null ||
            value.AiActionLowRiskAllowed is not null || value.StringListValue is not null || value.AdminScopesValue is not null ||
            value.ApprovalPriorityWeightsValue is not null || value.NotificationThrottleCeilingsValue is not null ||
            value.ReviewerBacklogThresholdValue is not null)
        {
            yield return $"wrong_value_type:{definition.KnobId}";
            yield break;
        }

        if (definition.EnumValues is null || !definition.EnumValues.Contains(value.StringValue, StringComparer.Ordinal))
        {
            yield return $"enum_invalid:{definition.KnobId}";
        }
    }

    private static IEnumerable<string> ValidateBoolean(TenantPolicyValue value)
    {
        if (value.BoolValue is null || value.NumberValue is not null || value.StringValue is not null ||
            value.AiActionLowRiskAllowed is not null || value.StringListValue is not null || value.AdminScopesValue is not null ||
            value.ApprovalPriorityWeightsValue is not null || value.NotificationThrottleCeilingsValue is not null ||
            value.ReviewerBacklogThresholdValue is not null)
        {
            yield return $"wrong_value_type:{value.KnobId}";
        }
    }

    private static IEnumerable<string> ValidateString(TenantPolicyValue value)
    {
        if (value.StringValue is null || !IsSafePolicyToken(value.StringValue) || value.NumberValue is not null ||
            value.BoolValue is not null || value.AiActionLowRiskAllowed is not null || value.StringListValue is not null ||
            value.AdminScopesValue is not null || value.ApprovalPriorityWeightsValue is not null || value.NotificationThrottleCeilingsValue is not null ||
            value.ReviewerBacklogThresholdValue is not null)
        {
            yield return $"wrong_value_type:{value.KnobId}";
        }
    }

    private static IEnumerable<string> ValidateStringList(TenantPolicyValue value)
    {
        if (value.StringListValue is null || value.NumberValue is not null || value.StringValue is not null ||
            value.BoolValue is not null || value.AiActionLowRiskAllowed is not null || value.AdminScopesValue is not null ||
            value.ApprovalPriorityWeightsValue is not null || value.NotificationThrottleCeilingsValue is not null ||
            value.ReviewerBacklogThresholdValue is not null ||
            value.StringListValue.Count > 64 || !value.StringListValue.All(IsSafePolicyToken))
        {
            yield return $"wrong_value_type:{value.KnobId}";
        }
    }

    private static IEnumerable<string> ValidateAdminScopes(TenantPolicyValue value)
    {
        if (value.AdminScopesValue is null || value.NumberValue is not null || value.StringValue is not null ||
            value.BoolValue is not null || value.AiActionLowRiskAllowed is not null || value.StringListValue is not null ||
            value.ApprovalPriorityWeightsValue is not null || value.NotificationThrottleCeilingsValue is not null ||
            value.ReviewerBacklogThresholdValue is not null ||
            value.AdminScopesValue.Count == 0 || value.AdminScopesValue.Count > AdminScopes.All.Count ||
            value.AdminScopesValue.Distinct().Count() != value.AdminScopesValue.Count ||
            !value.AdminScopesValue.All(AdminScopes.All.Contains))
        {
            yield return $"wrong_value_type:{value.KnobId}";
        }
    }

    private static IEnumerable<string> ValidateAiActionLowRiskMap(TenantPolicyValue value)
    {
        if (value.AiActionLowRiskAllowed is null || value.NumberValue is not null || value.StringValue is not null ||
            value.BoolValue is not null || value.StringListValue is not null || value.AdminScopesValue is not null ||
            value.ApprovalPriorityWeightsValue is not null || value.NotificationThrottleCeilingsValue is not null ||
            value.ReviewerBacklogThresholdValue is not null)
        {
            yield return $"wrong_value_type:{value.KnobId}";
            yield break;
        }

        IReadOnlyList<AiActionRiskActionClass> keys = value.AiActionLowRiskAllowed.Keys.ToArray();
        if (keys.Count != RequiredAiActionClasses.Count ||
            keys.Distinct().Count() != RequiredAiActionClasses.Count ||
            !RequiredAiActionClasses.All(required => value.AiActionLowRiskAllowed.ContainsKey(required)))
        {
            yield return "ai_action_low_risk_map_invalid";
        }
    }
}
