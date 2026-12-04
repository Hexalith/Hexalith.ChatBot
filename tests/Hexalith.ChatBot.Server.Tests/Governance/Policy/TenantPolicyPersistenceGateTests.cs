using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Governance.Policy;

using Shouldly;

namespace Hexalith.ChatBot.Server.Tests.Governance.Policy;

public sealed class TenantPolicyPersistenceGateTests
{
    [Fact]
    public void GateMustDenyEveryAuditClassifiedOrStructuralPolicySnapshotCommand()
    {
        Type[] commandTypes = typeof(IChatBotCommand).Assembly.GetTypes()
            .Where(static type => !type.IsInterface && !type.IsAbstract && typeof(IChatBotCommand).IsAssignableFrom(type))
            .ToArray();
        string[] policyCommands = [.. ChatBotAuditPathMap.CommandsForPath("tenant-policy-mutation")];
        policyCommands.ShouldNotBeEmpty();

        // Discover snapshot changes and approvals independently of the audit map and the gate's command list.
        string[] snapshotChangeCommands =
        [
            .. commandTypes.Where(static type => type.GetProperties().Any(static property =>
                    (property.Name.StartsWith("Proposed", StringComparison.Ordinal) ||
                        property.Name.StartsWith("Pending", StringComparison.Ordinal) ||
                        property.Name.StartsWith("Activated", StringComparison.Ordinal)) &&
                    property.Name.EndsWith("SnapshotId", StringComparison.Ordinal)))
                .Select(static type => type.Name),
        ];
        snapshotChangeCommands.ShouldNotBeEmpty();

        string[] expected =
        [
            nameof(ApproveTenantPolicyChange),
            nameof(SetAssociationConfidenceThresholds),
            nameof(SubmitDataClassInventoryChange),
            nameof(SubmitEscalationPolicyChange),
            nameof(SubmitMailboxConfigurationChange),
            nameof(SubmitNotificationRoutingChange),
            nameof(SubmitRetentionConfigurationChange),
            nameof(SubmitTenantPolicyChange),
        ];
        policyCommands.Union(snapshotChangeCommands, StringComparer.Ordinal).ShouldBe(expected, ignoreOrder: true);
        commandTypes.Select(static type => type.Name).Where(TenantPolicyPersistenceGate.Denies)
            .ShouldBe(expected, ignoreOrder: true);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(nameof(RecordGovernedNote))]
    [InlineData(nameof(SubmitTenantExportRequest))]
    [InlineData("submitTenantPolicyChange")]
    [InlineData("APPROVETENANTPOLICYCHANGE")]
    [InlineData(" SubmitTenantPolicyChange ")]
    public void GateMustNotDenyUnrelatedOrInexactCommandNames(string? command)
        => TenantPolicyPersistenceGate.Denies(command).ShouldBeFalse();
}
