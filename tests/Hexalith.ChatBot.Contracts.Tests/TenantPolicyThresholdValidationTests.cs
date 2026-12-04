using Hexalith.ChatBot.Contracts.Commands;

using Shouldly;

namespace Hexalith.ChatBot.Contracts.Tests;

public sealed class TenantPolicyThresholdValidationTests
{
    [Theory]
    [InlineData(0.50, 0.80, true)]
    [InlineData(0.85, 0.90, true)]
    [InlineData(0.99, 1.00, true)]
    [InlineData(1.00, 1.00, false)]
    [InlineData(0.90, 0.90, false)]
    [InlineData(0.95, 0.90, false)]
    public void ThresholdPairHasTheSameResultInBothOrders(double low, double high, bool valid)
    {
        TenantPolicyValue lowValue = new(TenantPolicyKnobIds.AssociationTLow, NumberValue: low);
        TenantPolicyValue highValue = new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: high);
        TenantPolicyValidationResult lowFirst = TenantPolicySchema.Validate(new([lowValue, highValue]));
        TenantPolicyValidationResult highFirst = TenantPolicySchema.Validate(new([highValue, lowValue]));

        lowFirst.IsValid.ShouldBe(valid);
        highFirst.IsValid.ShouldBe(valid);
        lowFirst.Errors.ShouldBe(highFirst.Errors);
        if (!valid)
        {
            lowFirst.Errors.ShouldBe(["range_invalid:association.t-low"]);
        }

        TenantPolicySchema.Validate(new([lowValue])).IsValid.ShouldBeTrue();
        TenantPolicySchema.Validate(new([highValue])).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(TenantPolicyKnobIds.AssociationTLow, 0.50, true)]
    [InlineData(TenantPolicyKnobIds.AssociationTHigh, 0.80, true)]
    [InlineData(TenantPolicyKnobIds.AssociationTLow, 1.00, false)]
    [InlineData(TenantPolicyKnobIds.AssociationTHigh, 1.00, false)]
    public void AdjacentFiniteValueOutsideTheRangeIsRejected(string knob, double limit, bool belowMinimum)
    {
        double value = belowMinimum ? Math.BitDecrement(limit) : Math.BitIncrement(limit);

        TenantPolicyValidationResult result = TenantPolicySchema.Validate(new([new(knob, NumberValue: value)]));

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldBe([$"range_invalid:{knob}"]);
    }

    [Theory]
    [InlineData(double.NaN, 0.90, TenantPolicyKnobIds.AssociationTLow)]
    [InlineData(double.NegativeInfinity, 0.90, TenantPolicyKnobIds.AssociationTLow)]
    [InlineData(double.PositiveInfinity, 0.90, TenantPolicyKnobIds.AssociationTLow)]
    [InlineData(0.85, double.NaN, TenantPolicyKnobIds.AssociationTHigh)]
    [InlineData(0.85, double.PositiveInfinity, TenantPolicyKnobIds.AssociationTHigh)]
    [InlineData(0.85, double.NegativeInfinity, TenantPolicyKnobIds.AssociationTHigh)]
    public void NonFiniteThresholdIsRejectedInBothOrders(double low, double high, string invalidKnob)
    {
        TenantPolicyValue lowValue = new(TenantPolicyKnobIds.AssociationTLow, NumberValue: low);
        TenantPolicyValue highValue = new(TenantPolicyKnobIds.AssociationTHigh, NumberValue: high);

        foreach (TenantPolicyChangeSet changeSet in new TenantPolicyChangeSet[] { new([lowValue, highValue]), new([highValue, lowValue]) })
        {
            TenantPolicyValidationResult result = TenantPolicySchema.Validate(changeSet);
            result.IsValid.ShouldBeFalse();
            result.Errors.ShouldBe([$"wrong_value_type:{invalidKnob}"]);
        }
    }
}
