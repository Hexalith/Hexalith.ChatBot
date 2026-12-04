using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;

using Shouldly;

namespace Hexalith.ChatBot.Contracts.Tests;

public sealed class TenantPolicyEnumKeysTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(AiActionRiskActionClass.ModifiesState, "modifies-state")]
    [InlineData(AiActionRiskActionClass.ExposesFiles, "exposes-files")]
    [InlineData(AiActionRiskActionClass.SendsExternal, "sends-external")]
    [InlineData(AiActionRiskActionClass.CreatesTasks, "creates-tasks")]
    [InlineData(AiActionRiskActionClass.InvokesTools, "invokes-tools")]
    [InlineData(AiActionRiskActionClass.ActsOnBehalf, "acts-on-behalf")]
    public void PolicyMapRoundTripsUsingDeclaredEnumKeys(AiActionRiskActionClass enabled, string wireName)
    {
        Dictionary<AiActionRiskActionClass, bool> expected = TenantPolicySchema.RequiredAiActionClasses
            .ToDictionary(static actionClass => actionClass, actionClass => actionClass == enabled);
        TenantPolicyValue value = new(TenantPolicyKnobIds.AiActionLowRiskAllowed, AiActionLowRiskAllowed: expected);
        string json = JsonSerializer.Serialize(value, Options);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement map = document.RootElement.GetProperty("aiActionLowRiskAllowed");
        map.EnumerateObject().Select(static item => item.Name).ShouldBe(
            ["modifies-state", "exposes-files", "sends-external", "creates-tasks", "invokes-tools", "acts-on-behalf"],
            ignoreOrder: true);
        map.EnumerateObject().Where(static item => item.Value.GetBoolean()).ShouldHaveSingleItem().Name.ShouldBe(wireName);

        TenantPolicyValue restored = JsonSerializer.Deserialize<TenantPolicyValue>(json, Options).ShouldNotBeNull();
        restored.KnobId.ShouldBe(value.KnobId);
        restored.AiActionLowRiskAllowed.ShouldNotBeNull().ShouldBe(expected, ignoreOrder: true);
        TenantPolicySchema.Validate(new([restored])).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("ModifiesState")]
    [InlineData("unknown-action")]
    [InlineData("MODIFIES-STATE")]
    [InlineData("Modifies-State")]
    [InlineData(" modifies-state ")]
    [InlineData(" modifies-state")]
    [InlineData("modifies-state ")]
    [InlineData("")]
    public void PolicyMapRejectsUndefinedEnumKeys(string key)
    {
        string json = $$$"""{"knobId":"{{{TenantPolicyKnobIds.AiActionLowRiskAllowed}}}","aiActionLowRiskAllowed":{"{{{key}}}":false}}""";
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<TenantPolicyValue>(json, Options));
    }

    [Fact]
    public void PolicyMapRejectsWritingAnUndefinedEnumKey()
    {
        TenantPolicyValue value = new(TenantPolicyKnobIds.AiActionLowRiskAllowed,
            AiActionLowRiskAllowed: new Dictionary<AiActionRiskActionClass, bool> { [(AiActionRiskActionClass)100] = false });

        Should.Throw<JsonException>(() => JsonSerializer.Serialize(value, Options));
    }
}
