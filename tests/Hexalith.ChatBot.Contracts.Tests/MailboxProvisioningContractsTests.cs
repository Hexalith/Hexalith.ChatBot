using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;

using Shouldly;

namespace Hexalith.ChatBot.Contracts.Tests;

public static class MailboxProvisioningContractsTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(MailboxParticipationMode.Strict, "\"strict\"")]
    [InlineData(MailboxParticipationMode.Paranoid, "\"paranoid\"")]
    public static void MailboxParticipationModeShouldRoundTripClosedWireTokens(MailboxParticipationMode mode, string expectedJson)
    {
        JsonSerializer.Serialize(mode, WebJson).ShouldBe(expectedJson);
        JsonSerializer.Deserialize<MailboxParticipationMode>(expectedJson, WebJson).ShouldBe(mode);
    }

    [Theory]
    [InlineData("\"permissive\"")]
    [InlineData("\"STRICT\"")]
    [InlineData("\"unknown\"")]
    [InlineData("0")]
    [InlineData("1")]
    public static void MailboxParticipationModeShouldRejectPermissiveAndNonWireValues(string invalidJson)
        => Should.Throw<JsonException>(() => JsonSerializer.Deserialize<MailboxParticipationMode>(invalidJson, WebJson));

    [Theory]
    [InlineData(MailboxSourceActivationState.Inactive, "\"inactive\"")]
    [InlineData(MailboxSourceActivationState.Active, "\"active\"")]
    [InlineData(MailboxSourceActivationState.Degraded, "\"degraded\"")]
    [InlineData(MailboxSourceActivationState.Blocked, "\"blocked\"")]
    public static void MailboxSourceActivationStateShouldRoundTripClosedWireTokens(MailboxSourceActivationState state, string expectedJson)
    {
        JsonSerializer.Serialize(state, WebJson).ShouldBe(expectedJson);
        JsonSerializer.Deserialize<MailboxSourceActivationState>(expectedJson, WebJson).ShouldBe(state);
    }

    [Fact]
    public static void MailboxIngestionClientPermissionsShouldRequireExactCaseSensitiveTriplet()
    {
        MailboxIngestionClientPermissions.IsExactRequiredSet(MailboxIngestionClientPermissions.Required).ShouldBeTrue();
        MailboxIngestionClientPermissions.IsExactRequiredSet([
            MailboxIngestionClientPermissions.AttachmentCapture,
            MailboxIngestionClientPermissions.MailboxEventReceive,
            MailboxIngestionClientPermissions.MessageCapture,
        ]).ShouldBeTrue();

        // Missing, extra, duplicate, wrong-case, wildcard, or non-ingestion permissions must fail closed.
        MailboxIngestionClientPermissions.IsExactRequiredSet(null).ShouldBeFalse();
        MailboxIngestionClientPermissions.IsExactRequiredSet([]).ShouldBeFalse();
        MailboxIngestionClientPermissions.IsExactRequiredSet([
            MailboxIngestionClientPermissions.MailboxEventReceive,
            MailboxIngestionClientPermissions.MessageCapture,
        ]).ShouldBeFalse();
        MailboxIngestionClientPermissions.IsExactRequiredSet([
            "mailboxevent.receive",
            MailboxIngestionClientPermissions.MessageCapture,
            MailboxIngestionClientPermissions.AttachmentCapture,
        ]).ShouldBeFalse();
        MailboxIngestionClientPermissions.IsExactRequiredSet([
            MailboxIngestionClientPermissions.MailboxEventReceive,
            MailboxIngestionClientPermissions.MailboxEventReceive,
            MailboxIngestionClientPermissions.MessageCapture,
        ]).ShouldBeFalse();
        MailboxIngestionClientPermissions.IsExactRequiredSet([
            MailboxIngestionClientPermissions.MailboxEventReceive,
            MailboxIngestionClientPermissions.MessageCapture,
            MailboxIngestionClientPermissions.AttachmentCapture,
            "Project.Read",
        ]).ShouldBeFalse();
        MailboxIngestionClientPermissions.IsExactRequiredSet(["*"]).ShouldBeFalse();
    }

    [Fact]
    public static void TenantPolicySchemaShouldRejectPermissiveAuthenticityStrictnessAndAcceptStrictAndParanoid()
    {
        TenantPolicySchema.Validate(new TenantPolicyChangeSet([
            new TenantPolicyValue(TenantPolicyKnobIds.InboundAuthenticityStrictness, StringValue: "strict"),
        ])).IsValid.ShouldBeTrue();

        TenantPolicySchema.Validate(new TenantPolicyChangeSet([
            new TenantPolicyValue(TenantPolicyKnobIds.InboundAuthenticityStrictness, StringValue: "paranoid"),
        ])).IsValid.ShouldBeTrue();

        TenantPolicyValidationResult permissiveResult = TenantPolicySchema.Validate(new TenantPolicyChangeSet([
            new TenantPolicyValue(TenantPolicyKnobIds.InboundAuthenticityStrictness, StringValue: "permissive"),
        ]));
        permissiveResult.IsValid.ShouldBeFalse();
        permissiveResult.Errors.ShouldContain($"enum_invalid:{TenantPolicyKnobIds.InboundAuthenticityStrictness}");
    }

    [Fact]
    public static void MailboxConfigurationSchemaShouldValidateParticipationFoldersEventsPolicyVersionAndProviderCrossRefs()
    {
        MailboxConfigurationChangeSet valid = ValidChangeSet();
        MailboxConfigurationSchema.Validate(valid).IsValid.ShouldBeTrue();

        // Broken provider cross-reference on pattern and permission status.
        MailboxConfigurationSchema.Validate(valid with
        {
            MonitoredPatterns = [ValidPattern() with { ProviderConnectionRef = "provider-connection-missing" }],
        }).Errors.ShouldContain("mailbox_provider_connection_ref_unresolved");

        MailboxConfigurationSchema.Validate(valid with
        {
            PermissionStatuses = [ValidPermissionStatus() with { ProviderConnectionRef = "provider-connection-missing" }],
        }).Errors.ShouldContain("mailbox_provider_connection_ref_unresolved");

        // Wildcard mailbox / pattern / folder rejected.
        MailboxConfigurationSchema.Validate(valid with
        {
            MonitoredPatterns = [ValidPattern() with { MailboxId = "*" }],
        }).Errors.ShouldContain("mailbox_id_invalid");

        MailboxConfigurationSchema.Validate(valid with
        {
            MonitoredPatterns = [ValidPattern() with { MonitoredFolders = ["*"] }],
        }).Errors.ShouldContain("mailbox_monitored_folders_invalid");

        MailboxConfigurationSchema.Validate(valid with
        {
            MonitoredPatterns = [ValidPattern() with { MonitoredFolders = [] }],
        }).Errors.ShouldContain("mailbox_monitored_folders_invalid");

        MailboxConfigurationSchema.Validate(valid with
        {
            MonitoredPatterns = [ValidPattern() with { MonitoredFolders = ["inbox", "inbox"] }],
        }).Errors.ShouldContain("mailbox_monitored_folders_invalid");

        // Unknown or duplicate monitored event kinds rejected.
        MailboxConfigurationSchema.Validate(valid with
        {
            MonitoredPatterns = [ValidPattern() with { MonitoredEventKinds = ["deleted"] }],
        }).Errors.ShouldContain("mailbox_monitored_event_kinds_invalid");

        MailboxConfigurationSchema.Validate(valid with
        {
            MonitoredPatterns = [ValidPattern() with { MonitoredEventKinds = ["created", "created"] }],
        }).Errors.ShouldContain("mailbox_monitored_event_kinds_invalid");

        // Invalid enum value for ParticipationMode rejected.
        MailboxConfigurationSchema.Validate(valid with
        {
            MonitoredPatterns = [ValidPattern() with { ParticipationMode = (MailboxParticipationMode)99 }],
        }).Errors.ShouldContain("mailbox_participation_mode_invalid");

        // Invalid policy snapshot version containing PII or spaces rejected.
        MailboxConfigurationSchema.Validate(valid with
        {
            MonitoredPatterns = [ValidPattern() with { PolicySnapshotVersion = "alice@contoso.test" }],
        }).Errors.ShouldContain("mailbox_policy_snapshot_version_invalid");
    }

    [Fact]
    public static void ServiceClientGrantWithMailboxIngestionLifecycleFieldsShouldSerializeMetadataOnly()
    {
        ServiceClientGrant grant = new(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV",
            "tenant-alpha",
            "mailbox-ingestion-client",
            ServiceClientClass.MailboxIngestion,
            [nameof(CaptureMailboxMessageIntake)],
            [],
            ChatBotSurfaceOrigin.Mailbox,
            new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero),
            false,
            ["mailbox.ingest"],
            "command-set-v1",
            MailboxPatternRef: "controlled-mailbox-001",
            GrantedPermissions: MailboxIngestionClientPermissions.Required,
            RotationGeneration: 2,
            PredecessorGrantId: "01ARZ3NDEKTSV4RRFFQ69G5FAU",
            KeyFingerprint: "sha256:keyfp001",
            InitiatorActorId: "owner-alpha",
            ApproverActorId: "owner-beta",
            PolicySnapshotId: "policy-snapshot-m0-v1");

        string json = JsonSerializer.Serialize(grant, WebJson);
        json.ShouldContain("controlled-mailbox-001");
        json.ShouldContain("MailboxEvent.Receive");
        json.ShouldContain("Message.Capture");
        json.ShouldContain("Attachment.Capture");
        json.ShouldContain("sha256:keyfp001");
        json.ShouldNotContain("secret", Case.Insensitive);
        json.ShouldNotContain("token", Case.Insensitive);
        json.ShouldNotContain("@");
    }

    private static readonly DateTimeOffset CheckedAt = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static MailboxConfigurationChangeSet ValidChangeSet()
        => new(
            [ValidPattern()],
            [new MailboxRoutingRule("rule-001", MailboxRoutingRuleKind.MailboxSource, "graph-message-v1", "project-alpha", 10, "exact-match")],
            [new MailboxProviderConnectionMetadata("provider-connection-001", MailboxProviderKind.MicrosoftGraph, "sha256:cred001", "perm-evidence-001", MailboxPermissionFreshnessState.Fresh, CheckedAt)],
            [ValidPermissionStatus()]);

    private static MonitoredMailboxPattern ValidPattern()
        => new(
            "controlled-mailbox-001",
            "graph-message-v1",
            "provider-connection-001",
            true,
            "mailbox-pattern-001",
            MailboxParticipationMode.Strict,
            ["inbox", "projects-intake"],
            ["created", "updated"],
            "policy-v1");

    private static MailboxPermissionStatus ValidPermissionStatus()
        => new(
            "perm-status-001",
            "provider-connection-001",
            MailboxConfigurationSchema.LeastPrivilegeInboundPermission,
            MailboxPermissionFreshnessState.Fresh,
            "perm-evidence-001",
            CheckedAt,
            "verified-least-privilege");
}
