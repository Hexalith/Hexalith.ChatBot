using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.RegularExpressions;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Queries;

using Shouldly;

namespace Hexalith.ChatBot.Contracts.Tests;

public static partial class SharedContractTypeTests
{
    private static readonly string RepositoryRoot = LocateRepositoryRoot();

    [Fact]
    public static void ChatBotCommandMarkerShouldBeBehaviorFree()
    {
        typeof(IChatBotCommand).IsInterface.ShouldBeTrue();
        typeof(IChatBotCommand).GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).ShouldBeEmpty();
    }

    [Fact]
    public static void ContractEnumsShouldExposeStableWireNames()
    {
        AssertEnumWireNames<LifecycleState>([
            "Received",
            "Proposed",
            "Associated",
            "Rejected",
            "Deferred",
            "NeedsReview",
            "Failed",
            "Skipped",
            "Corrected",
            "Correcting",
            "Correction-delayed",
        ]);
        AssertEnumWireNames<ChatBotHealthStatus>(["healthy", "degraded", "failed", "unknown"]);
        AssertEnumWireNames<RiskClass>(["none", "low", "medium", "high", "blocked"]);
        AssertEnumWireNames<ActorType>(["human", "ai", "service", "system"]);
        AssertEnumWireNames<ServiceClientClass>([
            "cli-automation",
            "mcp-tool",
            "background-worker",
            "mailbox-ingestion",
            "audit-projection",
            "ai-action-execution",
        ]);
        AssertEnumWireNames<ThresholdBand>(["below", "within", "above", "critical"]);
        AssertEnumWireNames<ParticipantResolutionStatus>(["resolved", "unresolved", "rejected", "quarantined", "blocked"]);
        AssertEnumWireNames<ParticipantReviewAction>(["link", "create-pending", "reject", "quarantine", "resume"]);
        AssertEnumWireNames<AssociationDecisionKind>(["associate", "reject", "defer", "needs-review", "resume", "skip"]);
        AssertEnumWireNames<AssociationCorrectionKind>(["project-reassignment"]);
        AssertEnumWireNames<ProjectConversationClassificationKind>(["informational", "actionable"]);
        AssertEnumWireNames<ProjectConversationDetectedActionKind>(["request-information", "request-action", "request-decision", "inform-only"]);
        AssertEnumWireNames<ParticipantResolutionBlockedReason>([
            "not-found",
            "ambiguous-match",
            "restricted-party",
            "erased-party",
            "tenant-mismatch",
            "directory-degraded",
            "directory-unavailable",
            "invalid-evidence",
            "unauthorized-actor",
            "unresolved-participant",
        ]);
    }

    /// <summary>
    /// Surface origin and the canonical execution and projection states always cross System.Text.Json as their stable
    /// wire tokens, never as generation-dependent ordinals. Surface origin still reads the defined ordinals EventStore's
    /// legacy writer persisted, and rejects undefined ordinals and unknown tokens; the other states reject ordinals.
    /// </summary>
    [Fact]
    public static void CanonicalEnumsShouldSerializeAsStableWireStrings()
    {
        AssertEnumWireNames<ChatBotSurfaceOrigin>(["api", "ui", "cli", "mcp", "worker", "mailbox", "ai"]);
        AssertEnumWireNames<CommandExecutionState>(["Received", "Admitted", "Committed", "Rejected", "Failed"]);
        AssertEnumWireNames<CommandProjectionState>(["ProjectionPending", "Projected", "ProjectionLagging"]);
        AssertJsonWireRoundTrip(ChatBotSurfaceOrigin.Mcp, "\"mcp\"");
        AssertJsonWireRoundTrip(ChatBotSurfaceOrigin.Api, "\"api\"");
        AssertJsonWireRoundTrip(CommandExecutionState.Committed, "\"Committed\"");
        AssertJsonWireRoundTrip(CommandProjectionState.ProjectionLagging, "\"ProjectionLagging\"");
        System.Text.Json.JsonSerializer.Serialize(new { origin = ChatBotSurfaceOrigin.Mailbox }).ShouldBe("{\"origin\":\"mailbox\"}");
        System.Text.Json.JsonSerializer.Deserialize<ChatBotSurfaceOrigin>("0").ShouldBe(ChatBotSurfaceOrigin.Api);
        System.Text.Json.JsonSerializer.Deserialize<ChatBotSurfaceOrigin>("6").ShouldBe(ChatBotSurfaceOrigin.Ai);
        System.Text.Json.JsonSerializer.Serialize(System.Text.Json.JsonSerializer.Deserialize<ChatBotSurfaceOrigin>("3")).ShouldBe("\"mcp\"");
        foreach (string invalid in new[] { "7", "-1", "2147483648", "1.5", "\"unknown\"", "null" })
        {
            Should.Throw<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<ChatBotSurfaceOrigin>(invalid));
        }
        Should.Throw<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<CommandExecutionState>("2"));
        Should.Throw<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<CommandProjectionState>("1"));
    }

    [Fact]
    public static void CanonicalEnumDictionaryKeysShouldUseOnlyStableWireStrings()
    {
        AssertJsonDictionaryKeyRoundTrip(ChatBotSurfaceOrigin.Mcp, "mcp", "Mcp");
        AssertJsonDictionaryKeyRoundTrip(CommandExecutionState.Committed, "Committed", "committed");
        AssertJsonDictionaryKeyRoundTrip(CommandProjectionState.ProjectionLagging, "ProjectionLagging", "projectionlagging");
    }

    /// <summary>
    /// Verifies that absent partial-output metadata stays distinct from a reported Boolean.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public static void OperationStatusShouldOmitOnlyAbsentPartialOutputMetadata(bool? hasPartialOutputs)
    {
        const string operationId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
        const string correlationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        DateTimeOffset acceptedAt = new(2026, 10, 15, 11, 59, 55, TimeSpan.Zero);
        OperationStatus status = new(
            operationId,
            operationId,
            correlationId,
            LifecycleState.Received,
            RetryCount: 0,
            OperationCompletionStatus.AcceptedProjectionPending,
            OperationAuditStatus.Reconciling,
            new OperationStatusPartialOutputs(acceptedAt, OperationCompletionStatus.AcceptedProjectionPending, OperationAuditStatus.Reconciling),
            ["none"],
            TerminalReason: null,
            acceptedAt,
            acceptedAt,
            HasPartialOutputs: hasPartialOutputs);

        JsonElement json = JsonSerializer.SerializeToElement(status, JsonSerializerOptions.Web);

        json.TryGetProperty("hasPartialOutputs", out JsonElement marker).ShouldBe(hasPartialOutputs.HasValue);
        if (hasPartialOutputs is bool reported)
        {
            marker.GetBoolean().ShouldBe(reported);
        }

        json.Deserialize<OperationStatus>(JsonSerializerOptions.Web).ShouldNotBeNull()
            .HasPartialOutputs.ShouldBe(hasPartialOutputs);
    }

    [Fact]
    public static void IdentityHelpersShouldValidateUlidsAndRejectInvalidValues()
    {
        const string validUlid = "01ARZ3NDEKTSV4RRFFQ69G5FAV";

        ChatBotIdentity.IsValidUlid(validUlid).ShouldBeTrue();
        ChatBotIdentity.IsValidUlid(Guid.NewGuid().ToString()).ShouldBeFalse();
        ChatBotIdentity.IsValidUlid("/tmp/sensitive-correlation").ShouldBeFalse();
        ChatBotCommandId.TryParse(validUlid, out ChatBotCommandId commandId).ShouldBeTrue();
        ChatBotCorrelationId.TryParse(validUlid, out ChatBotCorrelationId correlationId).ShouldBeTrue();
        ChatBotOperationId.TryParse(validUlid, out ChatBotOperationId operationId).ShouldBeTrue();
        ChatBotOperationId.TryParse(validUlid.ToLowerInvariant(), out ChatBotOperationId normalizedOperationId).ShouldBeTrue();
        ChatBotTaskId.TryParse(validUlid, out ChatBotTaskId taskId).ShouldBeTrue();
        ParticipantResolutionId.TryParse(validUlid, out ParticipantResolutionId resolutionId).ShouldBeTrue();

        commandId.Value.ShouldBe(validUlid);
        correlationId.Value.ShouldBe(validUlid);
        operationId.Value.ShouldBe(validUlid);
        operationId.ToString().ShouldBe(validUlid);
        normalizedOperationId.ShouldBe(operationId);
        taskId.Value.ShouldBe(validUlid);
        resolutionId.Value.ShouldBe(validUlid);

        foreach (string? invalid in new[] { null, "", " ", "not-an-operation", "01ARZ3NDEKTSV4RRFFQ69G5FAI", Guid.Empty.ToString() })
        {
            ChatBotOperationId.TryParse(invalid, out _).ShouldBeFalse();
        }
    }

    [Fact]
    public static void IdentityHelperSourceShouldUseUlidTryParseAndNeverGuidTryParse()
    {
        string[] identitySources = Directory.GetFiles(Path.Combine(RepositoryRoot, "src", "Hexalith.ChatBot.Contracts", "Identities"), "*.cs", SearchOption.AllDirectories);
        identitySources.ShouldNotBeEmpty();

        string combined = string.Join('\n', identitySources.Select(File.ReadAllText));
        combined.ShouldContain("Ulid.TryParse");
        combined.ShouldNotContain("Guid.TryParse");
    }

    [Fact]
    public static void HandWrittenCommandNamesShouldBeImperativeWithoutCommandSuffix()
    {
        string[] commandTypeNames = typeof(IChatBotCommand).Assembly
            .GetTypes()
            .Where(static type => typeof(IChatBotCommand).IsAssignableFrom(type) && type.IsClass)
            .Select(static type => type.Name)
            .ToArray();

        commandTypeNames.ShouldAllBe(static name => !name.EndsWith("Command", StringComparison.Ordinal));
        commandTypeNames.ShouldAllBe(static name => ImperativeNamePattern().IsMatch(name));
    }

    [Fact]
    public static void ContractSpineShouldRejectCommandTypeSuffix()
    {
        string contract = File.ReadAllText(Path.Combine(RepositoryRoot, "src", "Hexalith.ChatBot.Contracts", "openapi", "hexalith.chatbot.v1.yaml"));

        contract.ShouldContain("Command$");
    }

    [Fact]
    public static void HandWrittenEventAndRejectionNamesShouldFollowContractNamingRules()
    {
        string eventsPath = Path.Combine(RepositoryRoot, "src", "Hexalith.ChatBot.Contracts", "Events");
        string[] eventTypeNames = Directory.Exists(eventsPath) ? PublicTypeNames(eventsPath) : [];

        foreach (string eventTypeName in eventTypeNames.Where(static name => !name.StartsWith('I')))
        {
            eventTypeName.ShouldNotEndWith("Event");
            if (eventTypeName.EndsWith("Rejection", StringComparison.Ordinal))
            {
                TargetReasonRejectionPattern().IsMatch(eventTypeName).ShouldBeTrue(eventTypeName);
            }
            else
            {
                PastTenseEventPattern().IsMatch(eventTypeName).ShouldBeTrue(eventTypeName);
            }
        }
    }

    private static void AssertEnumWireNames<TEnum>(string[] expected)
        where TEnum : struct, Enum
    {
        string[] actual = typeof(TEnum)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(static field => field.GetCustomAttribute<EnumMemberAttribute>()?.Value)
            .Select(static value => value.ShouldNotBeNull())
            .ToArray();

        actual.ShouldBe(expected, ignoreOrder: false);
    }

    private static void AssertJsonWireRoundTrip<TEnum>(TEnum value, string json)
        where TEnum : struct, Enum
    {
        foreach (System.Text.Json.JsonSerializerOptions options in new[]
        {
            new System.Text.Json.JsonSerializerOptions(),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web),
        })
        {
            System.Text.Json.JsonSerializer.Serialize(value, options).ShouldBe(json);
            System.Text.Json.JsonSerializer.Deserialize<TEnum>(json, options).ShouldBe(value);
        }
    }

    private static void AssertJsonDictionaryKeyRoundTrip<TEnum>(TEnum key, string wireName, string invalidCase)
        where TEnum : struct, Enum
    {
        Dictionary<TEnum, int> value = new() { [key] = 17 };
        string json = $$"""{"{{wireName}}":17}""";
        foreach (JsonSerializerOptions options in new[] { JsonSerializerOptions.Default, JsonSerializerOptions.Web })
        {
            JsonSerializer.Serialize(value, options).ShouldBe(json);
            JsonSerializer.Deserialize<Dictionary<TEnum, int>>(json, options).ShouldNotBeNull()
                .ShouldHaveSingleItem().ShouldBe(new KeyValuePair<TEnum, int>(key, 17));

            foreach (string invalid in new[] { invalidCase, "0", "unknown" })
            {
                string invalidJson = $$"""{"{{invalid}}":17}""";
                Should.Throw<JsonException>(() => JsonSerializer.Deserialize<Dictionary<TEnum, int>>(invalidJson, options));
            }
        }
    }

    private static string[] PublicTypeNames(string path)
        => Directory
            .GetFiles(path, "*.cs", SearchOption.AllDirectories)
            .SelectMany(static file => PublicTypePattern().Matches(File.ReadAllText(file)).Select(static match => match.Groups["name"].Value))
            .ToArray();

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Hexalith.ChatBot.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Could not locate repository root.");
    }

    [GeneratedRegex(@"\bpublic\s+(?:sealed\s+|readonly\s+|partial\s+|static\s+)*(?:record\s+struct|record|class|struct|interface|enum)\s+(?<name>[A-Za-z][A-Za-z0-9_]*)")]
    private static partial Regex PublicTypePattern();

    [GeneratedRegex("^(Submit|Start|Stop|Cancel|Approve|Reject|Defer|Mark|Resume|Skip|Add|Associate|Correct|Record|Capture|Create|Propose|Decide|Execute|Update|Delete|Archive|Assign|Resolve|Request|Configure|Score|Set|Grant|Revoke|Reprocess|Retry)[A-Za-z0-9]*$")]
    private static partial Regex ImperativeNamePattern();

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*(ed|en|nt|lt)$")]
    private static partial Regex PastTenseEventPattern();

    [GeneratedRegex("^[A-Z][A-Za-z0-9]+[A-Z][A-Za-z0-9]+Rejection$")]
    private static partial Regex TargetReasonRejectionPattern();
}
