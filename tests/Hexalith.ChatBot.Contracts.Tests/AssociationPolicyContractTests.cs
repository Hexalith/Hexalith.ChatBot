using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

using Shouldly;

namespace Hexalith.ChatBot.Contracts.Tests;

public sealed class AssociationPolicyContractTests
{
    [Theory]
    [InlineData(0.80, 0.50, true)]
    [InlineData(1.00, 0.99, true)]
    [InlineData(0.79, 0.60, false)]
    [InlineData(0.90, 0.49, false)]
    [InlineData(0.90, 0.90, false)]
    [InlineData(0.90, double.NaN, false)]
    [InlineData(double.PositiveInfinity, 0.60, false)]
    public void EffectiveThresholdsHaveFiniteHardBounds(double high, double low, bool valid)
        => TenantPolicySchema.Validate(new([
            new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: high),
            new(TenantPolicyKnobIds.AssociationTLow, NumberValue: low),
        ])).IsValid.ShouldBe(valid);

    [Fact]
    public void PartialThresholdUpdatesMustBalanceAgainstTheActiveSnapshot()
    {
        TenantPolicyChangeSet active = new([
            new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.98),
            new(TenantPolicyKnobIds.AssociationTLow, NumberValue: 0.90),
        ]);
        TenantPolicyChangeSet change = new([new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: 0.88)]);

        TenantPolicySchema.Validate(change).IsValid.ShouldBeTrue();
        TenantPolicySchema.ValidateMerged(change, active).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void RulesAcceptClosedSelectorsAndRejectContradictoryOrUnknownInput()
    {
        MailboxRoutingRule rule = new("rule-a", MailboxRoutingRuleKind.SourceContext, "source-a", "tenant-a:project-a", 1, "configured");
        Rules([rule]).IsValid.ShouldBeTrue();
        Rules([rule, rule with { RoutingRuleId = "rule-b", TargetRef = "tenant-a:project-b" }]).IsValid.ShouldBeFalse();
        Rules([rule with { Kind = MailboxRoutingRuleKind.Unknown }]).IsValid.ShouldBeFalse();
        Rules([rule with { TargetRef = "*" }]).IsValid.ShouldBeFalse();
        TenantPolicySchema.Validate(new([new(TenantPolicyKnobIds.MailboxRoutingRules, StringListValue: ["opaque-unverified-rule"])]))
            .IsValid.ShouldBeFalse();

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<MailboxRoutingRule>(
            """{"routingRuleId":"rule-a","kind":"source-context","sourceContext":"source-a","targetRef":"project-a","priority":1,"reasonCode":"configured","authority":"granted"}""",
            JsonSerializerOptions.Web));
    }

    [Fact]
    public void RequiredEvidenceAcceptsOnlyDistinctM0ClassesAndOnePolicyValueShape()
    {
        var evidence = new TenantPolicyValue(TenantPolicyKnobIds.AssociationRequiredEvidence,
            RequiredAssociationEvidenceValue: [AssociationSignalClass.MailboxRoutingRule, AssociationSignalClass.ConversationThreadIdentifier]);

        TenantPolicySchema.Validate(new([evidence])).IsValid.ShouldBeTrue();
        TenantPolicySchema.Validate(new([evidence with { NumberValue = 1 }])).IsValid.ShouldBeFalse();
        TenantPolicySchema.Validate(new([evidence with { RequiredAssociationEvidenceValue = [AssociationSignalClass.Correction] }])).IsValid.ShouldBeFalse();
        TenantPolicySchema.Validate(new([evidence with { RequiredAssociationEvidenceValue = [AssociationSignalClass.MailboxRoutingRule, AssociationSignalClass.MailboxRoutingRule] }]))
            .IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"values":[{"knobId":"association.t-high","numberValue":0.95,"undeclared":true}]}""")]
    [InlineData("""{"values":[{"knobId":"mailbox.routing-rules","associationRulesValue":[{"routingRuleId":"rule","kind":"source-context","sourceContext":"source","targetRef":"project","priority":0,"reasonCode":"configured","tenant":"other-tenant"}]}]}""")]
    public void StrictAssociationPolicyParsingRejectsUnknownNestedFields(string payload)
        => Should.Throw<JsonException>(() => JsonSerializer.Deserialize<TenantPolicyChangeSet>(payload, JsonSerializerOptions.Web));

    private static TenantPolicyValidationResult Rules(IReadOnlyList<MailboxRoutingRule> rules)
        => TenantPolicySchema.Validate(new([new(TenantPolicyKnobIds.MailboxRoutingRules, AssociationRulesValue: rules)]));
}
