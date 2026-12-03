using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

using CommunityToolkit.Aspire.Hosting.Dapr;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.IntegrationTests.Recovery;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Routing;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.ServiceDefaults.Routing;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

using Shouldly;

using StackExchange.Redis;

using Xunit;

namespace Hexalith.ChatBot.IntegrationTests;

/// <summary>
/// Tier-3 tests of the real DAPR topology (ChatBot, sidecars, EventStore, Tenants and Keycloak).
/// The fresh-state smoke proves production refusal without governed mutation or reservations. The separate
/// release-only M2 test requires committed two-tenant state and positive sweep coverage; it remains blocked
/// until accepted atomic participation exists. Live tests require explicit runtime opt-in.
/// </summary>
/// <remarks>
/// Opt in with <c>HEXALITH_CHATBOT_TIER3=1</c> on a host that has a Docker runtime and the DAPR
/// CLI/runtime (<c>dapr init</c>), with <c>~/.dapr/bin</c> on PATH. The test mints the tenant-bound token from the
/// provisioned Keycloak realm itself (the <c>hexalith-chatbot</c> direct-access-grant client + the
/// <c>actor-alpha</c> user whose <c>tenants:[tenant-alpha]</c> attribute maps to the <c>eventstore:tenant</c>
/// claim), so no out-of-band token is needed (an <c>HEXALITH_CHATBOT_TIER3_TOKEN</c> override is still honoured).
/// Two host-specific knobs cover a non-standard <c>dapr init</c>: <c>Dapr:PlacementHostAddress</c> /
/// <c>Dapr:SchedulerHostAddress</c> point daprd at the placement/scheduler control-plane when it was mapped to
/// non-default host ports (unset → daprd defaults). Each attempt owns a new Redis backend with private
/// catalog custody and uses the public SDK's real compiled-owner observations, closed traffic policies
/// and native self-hosted mTLS identities.
/// </remarks>
[Trait("Category", "E2E")]
[Collection(RealmTemplateMutationCollection.Name)]
public sealed class TrivialGovernedCommandAspireE2eTests
{
    private const string ChatBotResourceName = "chatbot";
    private const string EventStoreResourceName = "eventstore";
    private const string TenantsResourceName = "tenants";
    private const string PartiesResourceName = "parties";
    private const string ProjectsResourceName = "projects";
    private const string MemoriesResourceName = "memories";
    private const string MemoriesProbeIssuer = "chatbot-topology-probe";
    private const string MemoriesProbeAudience = "memories-topology-probe";

    // Fresh process-local signing material for the bounded two-tenant diagnostic service fixture. It is never
    // written to evidence, and no human command credential is forwarded to Memories.
    private static readonly string MemoriesProbeSigningKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    // Mirrors src/Hexalith.ChatBot.AppHost/Program.cs. The gate endpoint is not mapped at all without a token, so an
    // unmapped endpoint (404) is a topology misconfiguration rather than a "gate is clear" result.
    private const string M2ReleaseGateTokenHeader = "X-ChatBot-M2-Release-Gate-Token";
    private const string M2ReleaseGateToken = "local-topology-m2-release-gate-token";

    private static readonly string[] IsolatedDaprHttpResourceNames =
    [
        EventStoreResourceName,
        TenantsResourceName,
        ChatBotResourceName,
        "eventstore-admin",
    ];

    private static readonly string[] RequiredTopologyResources =
    [
        "security",
        EventStoreResourceName,
        TenantsResourceName,
        PartiesResourceName,
        ProjectsResourceName,
        ChatBotResourceName,
        "chatbot-ui",
        "eventstore-admin",
        "eventstore-admin-ui",
        MemoriesResourceName,
        "memories-vectors",
        "memories-graphs",
    ];

    private static readonly string[] RequiredDaprComponentResources =
    [
        "statestore",
        "chatbot-statestore",
        "chatbot-workflow-statestore",
        "chatbot-pubsub",
    ];

    private static readonly string[] RequiredDaprSidecarResources =
    [
        EventStoreResourceName,
        TenantsResourceName,
        PartiesResourceName,
        ProjectsResourceName,
        ChatBotResourceName,
        "eventstore-admin",
        "eventstore-admin-ui",
        MemoriesResourceName,
    ];

    // CreateAsync-only facts construct the AppHost without Development/Keycloak. Any owner key selects the
    // external-owner path as a whole, so those facts pass a complete static set (including Memories Endpoint)
    // rather than a partial override that Program.cs refuses. Live StartTestingApplicationAsync must not inherit
    // that set: dummy endpoints skip Memories JWT wiring and point ChatBot at closed ports.
    private static readonly string LiveRecoveryMailboxSecretArg =
        $"--ChatBot:LiveRecoveryValidation:MailboxClientSecret={new string('a', 32)}";

    private static readonly string[] AppHostConfigurationArgs =
    [
        LiveRecoveryMailboxSecretArg,
        "--ChatBot:Projects:Endpoint=http://localhost:65535",
        $"--ChatBot:Projects:ApiToken={new string('b', 32)}",
        "--ChatBot:Memories:Endpoint=http://localhost:65535",
        $"--ChatBot:Memories:ApiToken={new string('c', 32)}",
    ];

    private static readonly TimeSpan ProjectionTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ProjectionStabilityWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AuthorizedViewRecoveryWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Deadline for <c>ValidateTopologyAttemptAsync</c>'s per-attempt selected-port log validation. Distinct from
    /// <see cref="TopologyReadinessBudget"/>, which bounds the resource-health wait.
    /// </summary>
    private static readonly TimeSpan SelectedResourceValidationTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The TOTAL wall-clock budget for bringing every required topology resource to healthy, shared across the
    /// whole wait rather than granted per resource.
    /// </summary>
    /// <remarks>
    /// Each resource previously got its own <c>WaitAsync(TimeSpan.FromMinutes(5))</c>, so seven sequential waits
    /// could consume 35 minutes inside a required job with <c>timeout-minutes: 30</c> that also runs a browser E2E.
    /// A partial-startup hang was then killed by the runner, skipping the <c>if: always()</c> artifact upload and
    /// losing the evidence this lane exists to produce. One budget for the whole wait keeps the worst case inside
    /// the job with room for the command/projection/audit legs that follow.
    /// </remarks>
    private static readonly TimeSpan TopologyReadinessBudget = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private readonly ITestOutputHelper _output;

    public TrivialGovernedCommandAspireE2eTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static string RecordGovernedNoteBody(string noteId, string commandId)
        => RecordGovernedNoteBody(noteId, commandId, "ui");

    private static string RecordGovernedNoteBody(string noteId, string commandId, string origin)
        => $$"""
            {"commandId":"{{commandId}}","commandType":"RecordGovernedNote","command":{"noteId":"{{noteId}}"},"origin":"{{origin}}","requestSchemaVersion":"v1"}
            """;

    private async Task SeedCurrentGovernedNoteAuthorityAsync(
        DistributedApplication app, HttpClient eventStore, HttpClient chatBot, string chatBotToken,
        string tenantId, string principalId, string noteId, string taskId,
        string? projectId,
        CancellationToken cancellationToken)
    {
        string eventStoreActorToken = await EnsureCurrentRequesterOwnersAsync(app, eventStore,
            tenantId, principalId, cancellationToken).ConfigureAwait(false);

        (string Operation, string Resource)[] scopes = principalId == "actor-alpha"
            ? [(nameof(RecordGovernedNote), noteId), ("operation-status", taskId),
                ("governed-operation", noteId), ("operation-audit-history", taskId),
                ("project-conversation", projectId!)]
            : [(nameof(RecordGovernedNote), noteId)];
        foreach ((string operation, string resource) in scopes)
        {
            await IssueCurrentChatBotGrantAsync(eventStore, eventStoreActorToken, chatBot, chatBotToken,
                tenantId, principalId, operation, resource, ChatBotSurfaceOrigin.Ui, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task IssueCurrentChatBotGrantAsync(
        HttpClient eventStore, string eventStoreActorToken, HttpClient chatBot, string chatBotToken,
        string tenantId, string principalId, string operation, string resource, ChatBotSurfaceOrigin grantOrigin,
        CancellationToken cancellationToken)
    {
        string authorityKey = ChatBotAuthorityGrantKey.For(tenantId, principalId, resource,
            operation, "operation", "human", grantOrigin);
        var grant = new GrantChatBotAuthority(authorityKey, ChatBotCommandId.New().ToString(),
            principalId, resource, operation, "operation", "human", grantOrigin,
            DateTimeOffset.UtcNow.AddHours(1));
        string commandId = ChatBotCommandId.New().ToString();
        bool accepted = false;
        for (int attempt = 1; attempt <= 5 && !accepted; attempt++)
        {
            using HttpRequestMessage message = new(HttpMethod.Post, "/api/v1/commands")
            {
                Content = JsonContent.Create(new
                {
                    commandId,
                    commandType = nameof(GrantChatBotAuthority),
                    command = grant,
                    origin = "ui",
                    requestSchemaVersion = "v1",
                }),
            };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", chatBotToken);
            try
            {
                using HttpResponseMessage response = await chatBot.SendAsync(message, cancellationToken).ConfigureAwait(false);
                string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (Recovery.RecoveryMailboxOwnerProvisioner.IsCanonicalExecutionRefusal(response.StatusCode, body))
                {
                    throw new InvalidOperationException(
                        $"Exact {operation} authority issuance was refused by the production atomic admission gate.");
                }

                accepted = response.StatusCode == HttpStatusCode.Accepted;
                if (!accepted && attempt < 5 && response.StatusCode is (HttpStatusCode.Forbidden or
                    HttpStatusCode.ServiceUnavailable or HttpStatusCode.InternalServerError or HttpStatusCode.GatewayTimeout))
                {
                    if (response.StatusCode == HttpStatusCode.ServiceUnavailable &&
                        await WasOwnerCommandDefinitivelyRejectedAsync(eventStore, eventStoreActorToken,
                            tenantId, commandId, cancellationToken).ConfigureAwait(false))
                    {
                        // EventStore has definitively rejected this command before storing an event.
                        // A new message ID can retry the same exact grant; an uncertain or committed
                        // outcome must retain the original ID to avoid duplicate effects.
                        commandId = ChatBotCommandId.New().ToString();
                        _output.WriteLine("LIVE_OWNER_GRANT_INFRASTRUCTURE_RETRY {0}", operation);
                    }
                    await Task.Delay(TimeSpan.FromSeconds(5 * attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                response.StatusCode.ShouldBe(HttpStatusCode.Accepted,
                    $"Exact {operation} authority issuance for {principalId} failed: {body}");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < 5)
            {
                await Task.Delay(TimeSpan.FromSeconds(5 * attempt), cancellationToken).ConfigureAwait(false);
            }
        }
        accepted.ShouldBeTrue($"Exact {operation} authority issuance for {principalId} did not complete after five current-owner attempts.");
        await WaitForCommittedOwnerCommandAsync(
            eventStore, eventStoreActorToken, tenantId, commandId, "chatbot", nameof(GrantChatBotAuthority), cancellationToken)
            .ConfigureAwait(false);
        _output.WriteLine("LIVE_OWNER_GRANT_EVIDENCE {0}", JsonSerializer.Serialize(new
        {
            tenantId, principalId, operation, resource, accepted = true,
        }));
    }

    /// <summary>
    /// Issues the real tenant, party, project and ChatBot grants the Story 13.2 browser lane needs so GET
    /// conversation and Message/Ask-AI/Stop/low-risk execute admit on the production authorizer.
    /// </summary>
    internal async Task SeedStory132ConversationAuthorityAsync(
        DistributedApplication app,
        HttpClient eventStore,
        HttpClient chatBot,
        string chatBotToken,
        string projectId,
        CancellationToken cancellationToken)
    {
        const string tenantId = "tenant-alpha";
        const string principalId = "actor-alpha";
        string[] operations =
        [
            "project-conversation",
            nameof(RecordProjectConversationMessage),
            nameof(ProposeAIAction),
            nameof(ExecuteLowRiskAIAssistance),
            nameof(CancelAiResponseGeneration),
        ];
        await SeedCurrentGovernedNoteAuthorityAsync(
            app,
            eventStore,
            chatBot,
            chatBotToken,
            tenantId,
            principalId,
            ChatBotCommandId.New().ToString(),
            ChatBotCommandId.New().ToString(),
            projectId,
            cancellationToken).ConfigureAwait(false);
        string eventStoreToken = await AcquireTenantBoundAccessTokenAsync(
            app, principalId, "actor-alpha-pass", "hexalith-eventstore", cancellationToken).ConfigureAwait(false);
        await SubmitOwnerCommandAndWaitAsync(
            eventStore,
            eventStoreToken,
            tenantId,
            "projects",
            projectId,
            "Hexalith.Projects.Commands.CreateProject",
            new { name = "Story 13.2 project conversation" },
            cancellationToken).ConfigureAwait(false);
        foreach (string operation in operations)
        {
            if (operation == "project-conversation")
            {
                continue;
            }

            string authorityKey = ChatBotAuthorityGrantKey.For(
                tenantId, principalId, projectId, operation, "operation", "human", ChatBotSurfaceOrigin.Ui);
            var grant = new GrantChatBotAuthority(
                authorityKey,
                ChatBotCommandId.New().ToString(),
                principalId,
                projectId,
                operation,
                "operation",
                "human",
                ChatBotSurfaceOrigin.Ui,
                DateTimeOffset.UtcNow.AddHours(1));
            string commandId = ChatBotCommandId.New().ToString();
            bool accepted = false;
            for (int attempt = 1; attempt <= 5 && !accepted; attempt++)
            {
                using HttpRequestMessage message = new(HttpMethod.Post, "/api/v1/commands")
                {
                    Content = JsonContent.Create(new
                    {
                        commandId,
                        commandType = nameof(GrantChatBotAuthority),
                        command = grant,
                        origin = "ui",
                        requestSchemaVersion = "v1",
                    }),
                };
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", chatBotToken);
                using HttpResponseMessage response = await chatBot.SendAsync(message, cancellationToken).ConfigureAwait(false);
                accepted = response.StatusCode == HttpStatusCode.Accepted;
                if (!accepted && attempt < 5 && response.StatusCode is (HttpStatusCode.Forbidden
                    or HttpStatusCode.ServiceUnavailable or HttpStatusCode.InternalServerError
                    or HttpStatusCode.GatewayTimeout))
                {
                    commandId = ChatBotCommandId.New().ToString();
                    await Task.Delay(TimeSpan.FromSeconds(5 * attempt), cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.Accepted,
                        $"Exact {operation} authority issuance for {principalId} failed: {await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)}");
                }
            }

            accepted.ShouldBeTrue($"Exact {operation} authority issuance for {principalId} did not complete after five current-owner attempts.");
        }

        foreach (string operation in operations)
        {
            await SubmitOwnerCommandAndWaitAsync(
                eventStore,
                eventStoreToken,
                tenantId,
                "projects",
                projectId,
                "Hexalith.Projects.Contracts.Commands.GrantProjectChatBotAuthority",
                new
                {
                    principalId,
                    operation,
                    actorClass = "human",
                    origin = "Ui",
                    grantId = ChatBotCommandId.New().ToString(),
                    expiresAt = DateTimeOffset.UtcNow.AddHours(1),
                },
                cancellationToken).ConfigureAwait(false);
        }

        string correlationId = ChatBotCommandId.New().ToString();
        Stopwatch allowedWait = Stopwatch.StartNew();
        HttpStatusCode lastStatus = 0;
        string lastBody = string.Empty;
        while (allowedWait.Elapsed < ProjectionTimeout)
        {
            using HttpResponseMessage response = await GetAuthorizedAsync(
                chatBot, chatBotToken, $"/api/v1/projects/{projectId}/conversation", correlationId, cancellationToken)
                .ConfigureAwait(false);
            lastStatus = response.StatusCode;
            if (response.StatusCode == HttpStatusCode.OK)
            {
                _output.WriteLine("STORY132_CONVERSATION_READ_AUTHORIZED {0}", projectId);
                return;
            }

            lastBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException(
            $"GET project conversation stayed {(int)lastStatus} {lastStatus} after issuing current grants: {lastBody}");
    }

    /// <summary>Establishes real tenant ownership and Party identity without issuing any ChatBot authority.</summary>
    private async Task<string> EnsureCurrentRequesterOwnersAsync(
        DistributedApplication app, HttpClient eventStore, string tenantId, string principalId,
        CancellationToken cancellationToken)
    {
        string adminToken = await AcquireTenantBoundAccessTokenAsync(app, "admin-user", "admin-pass",
            "hexalith-eventstore", cancellationToken).ConfigureAwait(false);
        await app.Services.GetRequiredService<LiveCatalogFixture>()
            .WaitForTenantBootstrapAsync(eventStore, adminToken, cancellationToken).ConfigureAwait(false);
        await SubmitOwnerCommandAndWaitAsync(eventStore, adminToken, "platform:tenants", "tenants", tenantId,
            "CreateTenant", new { tenantId, name = $"Authority {tenantId}", description = "Live owner authority evidence" },
            cancellationToken, alreadySatisfiedReasonCode: "tenant-already-exists-rejection").ConfigureAwait(false);
        await SubmitOwnerCommandAndWaitAsync(eventStore, adminToken, "platform:tenants", "tenants", tenantId,
            "AddUserToTenant", new { tenantId, userId = principalId, role = "TenantOwner" },
            cancellationToken, alreadySatisfiedReasonCode: "user-already-in-tenant-rejection").ConfigureAwait(false);

        string eventStoreActorToken = await AcquireTenantBoundAccessTokenAsync(app, principalId,
            $"{principalId}-pass", "hexalith-eventstore", cancellationToken).ConfigureAwait(false);
        await SubmitOwnerCommandAndWaitAsync(eventStore, eventStoreActorToken, tenantId, "party", principalId,
            "Hexalith.Parties.Contracts.Commands.CreateParty",
            new { partyId = principalId, type = 1, personDetails = new { firstName = "Live", lastName = principalId } },
            cancellationToken).ConfigureAwait(false);

        return eventStoreActorToken;
    }

    private static async Task<bool> WasOwnerCommandDefinitivelyRejectedAsync(
        HttpClient eventStore, string accessToken, string tenantId, string commandId, CancellationToken cancellationToken)
    {
        try
        {
            using HttpRequestMessage request = new(HttpMethod.Get, $"/api/v1/commands/status/{commandId}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Add("X-Hexalith-Tenant", tenantId);
            using HttpResponseMessage response = await eventStore.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return false;
            }

            using JsonDocument status = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            JsonElement root = status.RootElement;
            return root.TryGetProperty("status", out JsonElement state) && state.GetString() == "Rejected" &&
                root.TryGetProperty("eventCount", out JsonElement eventCount) &&
                eventCount.ValueKind == JsonValueKind.Null &&
                root.TryGetProperty("rejectionEventType", out JsonElement rejectionType) &&
                rejectionType.ValueKind == JsonValueKind.Null &&
                root.TryGetProperty("failureReason", out JsonElement failureReason) &&
                failureReason.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(failureReason.GetString());
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task AssertConnectedProjectGrantLifecycleAsync(
        DistributedApplication app, HttpClient eventStore, HttpClient chatBot, string chatBotToken,
        string projectId, string correlationId, CancellationToken cancellationToken)
    {
        const string tenantId = "tenant-alpha";
        const string principalId = "actor-alpha";
        const string operation = "project-conversation";
        string eventStoreToken = await AcquireTenantBoundAccessTokenAsync(app, principalId,
            "actor-alpha-pass", "hexalith-eventstore", cancellationToken).ConfigureAwait(false);

        await SubmitOwnerCommandAndWaitAsync(eventStore, eventStoreToken, tenantId, "projects", projectId,
            "Hexalith.Projects.Commands.CreateProject", new { name = "Connected authority project" },
            cancellationToken).ConfigureAwait(false);

        string grantId = ChatBotCommandId.New().ToString();
        await SubmitOwnerCommandAndWaitAsync(eventStore, eventStoreToken, tenantId, "projects", projectId,
            "Hexalith.Projects.Contracts.Commands.GrantProjectChatBotAuthority",
            new { principalId, operation, actorClass = "human", origin = "Ui", grantId,
                expiresAt = DateTimeOffset.UtcNow.AddHours(1) }, cancellationToken).ConfigureAwait(false);

        Stopwatch allowedWait = Stopwatch.StartNew();
        bool allowed = false;
        while (allowedWait.Elapsed < ProjectionTimeout)
        {
            using HttpResponseMessage response = await GetAuthorizedAsync(chatBot, chatBotToken,
                $"/api/v1/projects/{projectId}/conversation", correlationId, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                allowed = true;
                break;
            }

            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden,
                "A connected project read may fail closed while its current owner evidence catches up.");
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        allowed.ShouldBeTrue("The exact current Projects and ChatBot grants must authorize the project read.");

        await SubmitOwnerCommandAndWaitAsync(eventStore, eventStoreToken, tenantId, "projects", projectId,
            "Hexalith.Projects.Contracts.Commands.RevokeProjectChatBotAuthority",
            new { principalId, operation, actorClass = "human", origin = "Ui", grantId },
            cancellationToken).ConfigureAwait(false);

        // A fresh request must deny after Projects revocation. The exact ChatBot grant issued above is
        // still within its one-hour lease and is never revoked in this test.
        using HttpResponseMessage denied = await GetAuthorizedAsync(chatBot, chatBotToken,
            $"/api/v1/projects/{projectId}/conversation", correlationId, cancellationToken).ConfigureAwait(false);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden,
            "Revoking the Projects grant must remove read admission while the ChatBot grant remains current.");
        string deniedBody = await denied.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        deniedBody.ShouldNotContain(tenantId, Case.Insensitive);
        deniedBody.ShouldNotContain(projectId, Case.Insensitive);
        _output.WriteLine("LIVE_PROJECT_GRANT_LIFECYCLE {0}", JsonSerializer.Serialize(new
        {
            projectId, grantedRead = true, revokedReadStatus = (int)denied.StatusCode,
        }));
    }

    private async Task SubmitOwnerCommandAndWaitAsync(
        HttpClient eventStore, string accessToken, string tenant, string domain, string aggregateId,
        string commandType, object payload, CancellationToken cancellationToken, string? alreadySatisfiedReasonCode = null)
    {
        string messageId = ChatBotCommandId.New().ToString();
        string submissionBody = string.Empty;
        HttpStatusCode submissionStatus = 0;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            using HttpRequestMessage submit = new(HttpMethod.Post, "/api/v1/commands")
            {
                Content = JsonContent.Create(new
                {
                    messageId, tenant, domain, aggregateId, commandType,
                    payload = JsonSerializer.SerializeToElement(payload),
                }),
            };
            submit.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if (tenant.StartsWith("platform:", StringComparison.Ordinal))
            {
                submit.Headers.Add("X-Hexalith-Scope", tenant);
            }

            try
            {
                using HttpResponseMessage response = await eventStore.SendAsync(submit, cancellationToken).ConfigureAwait(false);
                submissionStatus = response.StatusCode;
                submissionBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (submissionStatus == HttpStatusCode.Conflict && alreadySatisfiedReasonCode is not null)
                {
                    using JsonDocument conflict = JsonDocument.Parse(submissionBody);
                    if (conflict.RootElement.TryGetProperty("reasonCode", out JsonElement reason)
                        && string.Equals(reason.GetString(), alreadySatisfiedReasonCode, StringComparison.Ordinal))
                    {
                        return;
                    }
                }

                if (submissionStatus == HttpStatusCode.Accepted) { break; }
                if (attempt < 3 && submissionStatus is (HttpStatusCode.InternalServerError or
                    HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
                {
                    await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                break;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw;
            }
        }
        submissionStatus.ShouldBe(HttpStatusCode.Accepted,
            $"Owner command {domain}/{commandType} was not accepted: {submissionBody}");
        using JsonDocument submission = JsonDocument.Parse(submissionBody);
        string? correlationId = submission.RootElement.GetProperty("correlationId").GetString();
        correlationId.ShouldNotBeNullOrWhiteSpace();

        await WaitForCommittedOwnerCommandAsync(
            eventStore, accessToken, tenant, correlationId, domain, commandType, cancellationToken).ConfigureAwait(false);
    }

    private async Task WaitForCommittedOwnerCommandAsync(
        HttpClient eventStore, string accessToken, string tenant, string commandLocator, string domain,
        string commandType, CancellationToken cancellationToken)
    {
        Stopwatch timeout = Stopwatch.StartNew();
        while (timeout.Elapsed < ProjectionTimeout)
        {
            using HttpRequestMessage statusRequest = new(HttpMethod.Get, $"/api/v1/commands/status/{commandLocator}");
            statusRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            statusRequest.Headers.Add(tenant.StartsWith("platform:", StringComparison.Ordinal)
                ? "X-Hexalith-Scope" : "X-Hexalith-Tenant", tenant);
            using HttpResponseMessage statusResponse = await eventStore.SendAsync(statusRequest, cancellationToken).ConfigureAwait(false);
            if (statusResponse.StatusCode == HttpStatusCode.NotFound)
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
                continue;
            }

            string statusBody = await statusResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            statusResponse.StatusCode.ShouldBe(HttpStatusCode.OK,
                $"Owner command {domain}/{commandType} status was unavailable: {statusBody}");
            using JsonDocument status = JsonDocument.Parse(statusBody);
            string? state = status.RootElement.GetProperty("status").GetString();
            if (state == "Completed")
            {
                int? eventCount = status.RootElement.TryGetProperty("eventCount", out JsonElement count)
                    && count.ValueKind == JsonValueKind.Number ? count.GetInt32() : null;
                _output.WriteLine("OWNER_COMMAND_COMPLETED {0}", JsonSerializer.Serialize(new { domain, commandType, eventCount }));
                return;
            }
            bool retryable = status.RootElement.TryGetProperty("retryable", out JsonElement retry)
                && retry.ValueKind == JsonValueKind.True;
            if (state is "Rejected" or "Failed" or "TimedOut" || state == "PublishFailed" && !retryable)
            {
                throw new InvalidOperationException($"Owner command {domain}/{commandType} ended {state}: {statusBody}");
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Owner command {domain}/{commandType} did not complete in {ProjectionTimeout}.");
    }

    /// <summary>Proves fresh-state grant and note refusal through production admission without durable effects.</summary>
    internal async Task RunGovernedCommandRefusalAsync(CancellationToken cancellationToken)
    {
        RequireTier3Runtime("The production refusal smoke requires HEXALITH_CHATBOT_TIER3=1, Docker and DAPR.");
        const string tenantId = "tenant-alpha";
        const string principalId = "actor-alpha";
        string noteId = GovernedNoteId.New().ToString();
        string noteCommandId = ChatBotCommandId.New().ToString();
        string noteTaskId = ChatBotCommandId.New().ToString();
        string noteCorrelationId = ChatBotCommandId.New().ToString();
        string grantCommandId = ChatBotCommandId.New().ToString();
        string grantTaskId = ChatBotCommandId.New().ToString();
        string grantCorrelationId = ChatBotCommandId.New().ToString();
        noteTaskId.ShouldNotBe(noteCommandId);
        grantTaskId.ShouldNotBe(grantCommandId);
        string authorityKey = ChatBotAuthorityGrantKey.For(tenantId, principalId, noteId,
            nameof(RecordGovernedNote), "operation", "human", ChatBotSurfaceOrigin.Ui);

        DistributedApplication app = await StartTestingApplicationAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            await AssertDirectOwnerRefusalAsync(app, cancellationToken).ConfigureAwait(true);
            _output.WriteLine("LIVE_OWNER_COMMAND_REFUSAL_PROVED");
            await WaitForAndRecordRequiredTopologyAsync(app, cancellationToken).ConfigureAwait(true);
            using HttpClient client = app.CreateHttpClient(ChatBotResourceName);
            client.Timeout = TimeSpan.FromSeconds(120);
            using HttpClient eventStore = app.CreateHttpClient(EventStoreResourceName, "http");
            using HttpClient tenants = app.CreateHttpClient(TenantsResourceName, "http");
            using HttpClient parties = app.CreateHttpClient(PartiesResourceName, "http");
            await WaitForListenerAsync(eventStore, cancellationToken).ConfigureAwait(true);
            await WaitForListenerAsync(tenants, cancellationToken).ConfigureAwait(true);
            await WaitForListenerAsync(parties, cancellationToken).ConfigureAwait(true);
            await WaitForChatBotListeningAsync(client, cancellationToken).ConfigureAwait(true);
            string accessToken = await AcquireTenantBoundAccessTokenAsync(app, cancellationToken).ConfigureAwait(true);
            await WaitForChatBotDaprSidecarAsync(client, accessToken, noteCorrelationId, cancellationToken).ConfigureAwait(true);

            // Tenants and Parties establish current real identity/owner prerequisites. No synthetic admission,
            // ChatBot grant, raw state write or authorization override is installed in this smoke.
            _ = await EnsureCurrentRequesterOwnersAsync(app, eventStore, tenantId, principalId,
                cancellationToken).ConfigureAwait(true);
            using HttpClient ownerState = new() { BaseAddress = app.GetEndpoint("eventstore-dapr-cli", "http") };
            using HttpClient chatBotState = new() { BaseAddress = app.GetEndpoint("chatbot-dapr-cli", "http") };
            string[] ownerPaths = [GovernedActorMetadataPath(tenantId, authorityKey), GovernedActorMetadataPath(tenantId, noteId)];
            string[] projectionPaths = [GovernedProjectionPath(tenantId, authorityKey), GovernedProjectionPath(tenantId, noteId)];
            string[] ownerBefore = new string[ownerPaths.Length];
            string[] projectionBefore = new string[projectionPaths.Length];
            for (int index = 0; index < ownerPaths.Length; index++)
            {
                ownerBefore[index] = await ReadGovernedStateSnapshotAsync(ownerState, ownerPaths[index], cancellationToken).ConfigureAwait(true);
                projectionBefore[index] = await ReadGovernedStateSnapshotAsync(chatBotState, projectionPaths[index], cancellationToken).ConfigureAwait(true);
            }
            await AssertRefusedCommandHasNoReservationsAsync(chatBotState, tenantId, grantCommandId,
                cancellationToken).ConfigureAwait(true);
            await AssertRefusedCommandHasNoReservationsAsync(chatBotState, tenantId, noteCommandId,
                cancellationToken).ConfigureAwait(true);

            using HttpResponseMessage unauthenticated = await SubmitUnauthenticatedGovernedNoteAsync(client,
                noteId, noteCommandId, noteTaskId, noteCorrelationId, cancellationToken).ConfigureAwait(true);
            unauthenticated.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

            var grant = new GrantChatBotAuthority(authorityKey, ChatBotCommandId.New().ToString(), principalId,
                noteId, nameof(RecordGovernedNote), "operation", "human", ChatBotSurfaceOrigin.Ui,
                DateTimeOffset.UtcNow.AddHours(1));
            // Owner commands are awaited only until EventStore completes them; the Tenants/Parties read side the
            // authorizer consults can still lag. That lag surfaces as a 403 whose code depends on which read lags, so
            // retry any 403 by status, as the authority seed does, with the same command id because a refusal
            // reserves nothing; a persistent 403 still fails the assertion.
            HttpStatusCode grantStatus = 0;
            string grantBody = string.Empty;
            for (int attempt = 1; attempt <= 5; attempt++)
            {
                using HttpRequestMessage grantRequest = new(HttpMethod.Post, "/api/v1/commands")
                {
                    Content = JsonContent.Create(new
                    {
                        commandId = grantCommandId, commandType = nameof(GrantChatBotAuthority), command = grant,
                        origin = "ui", requestSchemaVersion = "v1",
                        concurrency = new { expectedRevision = 0 },
                    }),
                };
                grantRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                grantRequest.Headers.Add("X-Correlation-Id", grantCorrelationId);
                grantRequest.Headers.Add("X-Hexalith-Task-Id", grantTaskId);
                using HttpResponseMessage refusedGrant = await client.SendAsync(grantRequest, cancellationToken).ConfigureAwait(true);
                grantStatus = refusedGrant.StatusCode;
                grantBody = await refusedGrant.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(true);
                if (grantStatus != HttpStatusCode.Forbidden || attempt == 5)
                {
                    break;
                }

                _output.WriteLine("LIVE_REFUSAL_GRANT_OWNER_READ_RETRY {0} {1}", attempt, grantBody);
                await Task.Delay(TimeSpan.FromSeconds(5 * attempt), cancellationToken).ConfigureAwait(true);
            }

            AssertProductionRefusal(grantStatus, grantBody, HttpStatusCode.ServiceUnavailable,
                ChatBotMessageCodes.CanonicalExecutionUnavailable, "canonical-execution-unavailable");

            // A refused grant cannot authorize the note. Universal authorization therefore stops it at 403,
            // before operation/profile/atomic checks; expecting another 503 would invent owner authority.
            CommandSubmissionOutcome refusedNote = await SubmitGovernedNoteAsync(client, accessToken, noteId,
                noteCommandId, noteTaskId, noteCorrelationId, cancellationToken).ConfigureAwait(true);
            AssertProductionRefusal(refusedNote.StatusCode, refusedNote.Body, HttpStatusCode.Forbidden,
                ChatBotMessageCodes.AuthorizationDenied, "authorization-denied");

            Stopwatch stability = Stopwatch.StartNew();
            do
            {
                for (int index = 0; index < ownerPaths.Length; index++)
                {
                    (await ReadGovernedStateSnapshotAsync(ownerState, ownerPaths[index], cancellationToken).ConfigureAwait(true))
                        .ShouldBe(ownerBefore[index], "Refused commands must preserve authoritative grant/note stream metadata.");
                    (await ReadGovernedStateSnapshotAsync(chatBotState, projectionPaths[index], cancellationToken).ConfigureAwait(true))
                        .ShouldBe(projectionBefore[index], "Refused commands must preserve governed projections.");
                }
                await AssertRefusedCommandHasNoReservationsAsync(chatBotState, tenantId, grantCommandId,
                    cancellationToken).ConfigureAwait(true);
                await AssertRefusedCommandHasNoReservationsAsync(chatBotState, tenantId, noteCommandId,
                    cancellationToken).ConfigureAwait(true);
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(true);
            }
            while (stability.Elapsed < ProjectionStabilityWindow);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Checks the exact typed production refusal; an infrastructure fault cannot substitute for it.</summary>
    private static void AssertProductionRefusal(HttpStatusCode actualStatus, string body, HttpStatusCode expectedStatus,
        string expectedCode, string expectedProblemType)
    {
        actualStatus.ShouldBe(expectedStatus, body);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("code").GetString().ShouldBe(expectedCode);
        problem.RootElement.GetProperty("type").GetString().ShouldBe($"https://hexalith.dev/errors/chatbot/{expectedProblemType}");
        problem.RootElement.GetProperty("retryable").GetBoolean().ShouldBeFalse();
    }

    /// <summary>Proves direct EventStore refusal without ChatBot's local SDK transport guard.</summary>
    internal async Task RunDirectOwnerRefusalAsync(CancellationToken cancellationToken)
    {
        RequireTier3Runtime("The direct owner refusal requires HEXALITH_CHATBOT_TIER3=1, Docker and DAPR.");
        DistributedApplication app = await StartTestingApplicationAsync(cancellationToken).ConfigureAwait(true);
        await using var appLifetime = app.ConfigureAwait(true);
        await AssertDirectOwnerRefusalAsync(app, cancellationToken).ConfigureAwait(true);
    }

    private static async Task AssertDirectOwnerRefusalAsync(DistributedApplication app, CancellationToken cancellationToken)
    {
        const string tenant = "tenant-alpha";
        const string domain = "chatbot";
        const string actor = "actor-alpha";
        using HttpClient gateway = app.CreateHttpClient(EventStoreResourceName, "http");
        await WaitForListenerAsync(gateway, cancellationToken).ConfigureAwait(true);
        string adminToken = await AcquireTenantBoundAccessTokenAsync(app, "admin-user", "admin-pass",
            "hexalith-eventstore", cancellationToken).ConfigureAwait(true);
        LiveCatalogFixture catalog = app.Services.GetRequiredService<LiveCatalogFixture>();
        await catalog.WaitForTenantBootstrapAsync(gateway, adminToken, cancellationToken).ConfigureAwait(true);
        RouteCatalogGenerationReadback binding = await catalog.ReadCommittedChatBotBindingAsync(cancellationToken).ConfigureAwait(true);

        string noteId = GovernedNoteId.New().ToString();
        string messageId = ChatBotCommandId.New().ToString();
        string correlationId = ChatBotCommandId.New().ToString();
        var command = new SubmitCommandRequest(messageId, tenant, domain, noteId, nameof(RecordGovernedNote),
            JsonSerializer.SerializeToElement(new RecordGovernedNote(noteId)), correlationId,
            IdempotencyKey: $"story-1-8-{messageId}");
        var bound = new BoundWorkloadCommandRequest(command, actor);
        Dictionary<string, string?> credentials = await LoadOwnerRefusalCredentialSettingsAsync(app, cancellationToken).ConfigureAwait(true);
        var services = new ServiceCollection()
            .AddSingleton(app.Services.GetRequiredService<IHostEnvironment>())
            .AddLogging()
            .AddEventStoreWorkloadAssertionIssuer(
                new ConfigurationBuilder().AddInMemoryCollection(credentials).Build(),
                options => options.Workload = domain)
            .BuildServiceProvider();
        await using var servicesLifetime = services.ConfigureAwait(true);
        IWorkloadAssertionIssuer issuer = services.GetRequiredService<IWorkloadAssertionIssuer>();
        using HttpClient transport = app.CreateHttpClient("chatbot-dapr-cli", "http");
        // Keep EventStore's peer fence engaged while deliberately bypassing only the outer
        // ChatBot SDK transport guard. The enrolled caller has independently observed this binding.
        transport.DefaultRequestHeaders.Add(RouteCatalogInvocationHandler.RootHeader, binding.RootDigest);
        transport.DefaultRequestHeaders.Add(RouteCatalogInvocationHandler.EpochHeader, binding.Epoch.ToString(CultureInfo.InvariantCulture));
        transport.DefaultRequestHeaders.Add(RouteCatalogInvocationHandler.BindingHeader, binding.ActivationBindingDigest);
        if (credentials.TryGetValue("DAPR_API_TOKEN", out string? apiToken) && !string.IsNullOrWhiteSpace(apiToken))
        {
            transport.DefaultRequestHeaders.Add("dapr-api-token", apiToken);
        }

        using ConnectionMultiplexer redis = await ConnectionMultiplexer.ConnectAsync(catalog.RedisHost).ConfigureAwait(true);
        IServer store = redis.GetServer(redis.GetEndPoints().Single());
        IDatabase database = redis.GetDatabase();
        (await store.DatabaseSizeAsync().ConfigureAwait(true)).ShouldBeGreaterThan(0, "Read the actual owner datastore.");
        string[] before = await ReadOwnerStateAsync().ConfigureAwait(true);
        before.Any(ContainsCommandIdentity).ShouldBeFalse();
        foreach (bool signed in new[] { false, true, true })
        {
            string assertion = (await issuer.IssueAsync(new(EventStoreResourceName, EventStoreGatewayWorkloadOperations.CommandSubmit,
                new Dictionary<string, string>
                {
                    [EventStoreWorkloadAuthenticationDefaults.TenantBindingClaimType] = tenant,
                    [EventStoreWorkloadAuthenticationDefaults.DomainBindingClaimType] = domain,
                }), cancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
            using HttpRequestMessage request = new(HttpMethod.Post, "v1.0/invoke/eventstore/method/api/v1/commands/bound/workload")
            {
                Content = JsonContent.Create(bound),
            };
            request.Headers.Add("X-Correlation-Id", correlationId);
            request.Headers.Add(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName, assertion);
            if (signed)
            {
                string proof = BoundWorkloadCommandProof.Issue(bound, domain,
                    credentials["Authentication:BoundStreamRead:PrivateKey"].ShouldNotBeNull(), DateTimeOffset.UtcNow);
                request.Headers.Add(BoundWorkloadCommandProof.HeaderName, proof);
            }

            using HttpResponseMessage response = await transport.SendAsync(request, cancellationToken).ConfigureAwait(true);
            if (signed)
            {
                string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(true);
                response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, body);
                response.Headers.Location.ShouldBeNull();
                response.Headers.RetryAfter.ShouldBeNull();
                using JsonDocument document = JsonDocument.Parse(body);
                JsonElement problem = document.RootElement;
                problem.GetProperty("type").GetString().ShouldBe("https://hexalith.io/problems/owner-command-refused");
                problem.GetProperty("code").GetString().ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
                problem.GetProperty("reasonCode").GetString().ShouldBe(ChatBotMessageCodes.CanonicalExecutionUnavailable);
                problem.GetProperty("retryable").GetBoolean().ShouldBeFalse();
                problem.GetProperty("clientAction").GetString().ShouldBe("none");
            }
            else
            {
                string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(true);
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, body);
            }

            (await ReadOwnerStateAsync().ConfigureAwait(true)).ShouldBe(before);
        }

        async Task<string[]> ReadOwnerStateAsync()
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            // Detect actor stream and receipt writes, gateway status/archive/index writes, and protected
            // key admission (whose actor key deliberately does not contain the submitted command identity).
            foreach (string pattern in new[] { $"*{noteId}*", $"*{messageId}*", $"*{correlationId}*", "*IdempotencyAdmission*", "*IdempotencyTenantLifecycle*" })
            {
                await foreach (RedisKey key in store.KeysAsync(pattern: pattern).WithCancellation(cancellationToken).ConfigureAwait(true))
                {
                    keys.Add(key.ToString());
                }
            }

            return await Task.WhenAll(keys.Order(StringComparer.Ordinal).Select(async key =>
            {
                byte[] value = (await database.KeyDumpAsync(key).ConfigureAwait(true)).ShouldNotBeNull();
                return $"{key}\t{Convert.ToHexString(SHA256.HashData(value))}";
            })).ConfigureAwait(true);
        }

        bool ContainsCommandIdentity(string key)
            => key.Contains(noteId, StringComparison.Ordinal) || key.Contains(messageId, StringComparison.Ordinal) ||
                key.Contains(correlationId, StringComparison.Ordinal);
    }

    private static async Task<Dictionary<string, string?>> LoadOwnerRefusalCredentialSettingsAsync(
        DistributedApplication app, CancellationToken cancellationToken)
    {
        IResource chatBot = app.Services.GetRequiredService<DistributedApplicationModel>().Resources
            .Single(resource => resource.Name == ChatBotResourceName);
        Dictionary<string, object> values = new(StringComparer.Ordinal);
        EnvironmentCallbackContext context = new(new DistributedApplicationExecutionContext(DistributedApplicationOperation.Run),
            chatBot, values, cancellationToken);
        foreach (EnvironmentCallbackAnnotation callback in chatBot.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context).ConfigureAwait(true);
        }

        Dictionary<string, string?> settings = new(StringComparer.Ordinal);
        foreach ((string key, object value) in values)
        {
            if (key.StartsWith("Authentication__", StringComparison.Ordinal) || key == "DAPR_API_TOKEN")
            {
                settings.Add(key.Replace("__", ":", StringComparison.Ordinal), value is IValueProvider provider
                    ? await provider.GetValueAsync(cancellationToken).ConfigureAwait(true) : value.ToString());
            }
        }

        return settings;
    }

    /// <summary>Locates authoritative stream metadata through the existing actor read endpoint.</summary>
    private static string GovernedActorMetadataPath(string tenantId, string aggregateId)
    {
        string actorId = $"{tenantId}:chatbot:{aggregateId}";
        return $"v1.0/actors/AggregateActor/{Uri.EscapeDataString(actorId)}/state/{Uri.EscapeDataString(actorId + ":metadata")}";
    }

    /// <summary>Locates the tenant-partitioned governed projection with a strong-consistency read.</summary>
    private static string GovernedProjectionPath(string tenantId, string aggregateId)
        => $"v1.0/state/chatbot-statestore/{Uri.EscapeDataString(tenantId + ":governed-operation:" + aggregateId)}?consistency=strong";

    /// <summary>Reads actual persisted contents; transport failures never count as missing state.</summary>
    private static async Task<string> ReadGovernedStateSnapshotAsync(HttpClient state, string path, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await state.GetAsync(path, cancellationToken).ConfigureAwait(false);
        response.StatusCode.ShouldBeOneOf(HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.NotFound);
        return $"{(int)response.StatusCode}:" + await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Proves absent operation status and both identity/domain idempotency reservations for a refused command.</summary>
    private static async Task AssertRefusedCommandHasNoReservationsAsync(HttpClient state, string tenantId,
        string commandId, CancellationToken cancellationToken)
    {
        string identityKey = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\u001f', tenantId, "command-identity", commandId))));
        string domainKey = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\u001f', tenantId, "command-execution", commandId))));
        foreach (string key in new[] { $"{tenantId}:operation-status:{commandId}", identityKey, domainKey })
        {
            using HttpResponseMessage persisted = await state.GetAsync(
                $"v1.0/state/chatbot-statestore/{Uri.EscapeDataString(key)}?consistency=strong", cancellationToken).ConfigureAwait(false);
            persisted.StatusCode.ShouldBe(HttpStatusCode.NoContent, "A refused command must create no operation or reservation.");
        }
    }

    /// <summary>Proves persisted status at the canonical command key fails the probe even when the task key is absent.</summary>
    [Fact]
    public async Task RefusedCommandReservationProbeShouldRejectPersistedCanonicalOperationStatus()
    {
        const string tenantId = "tenant-alpha";
        const string commandId = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
        const string taskId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        const string canonicalKey = $"{tenantId}:operation-status:{commandId}";
        const string taskKey = $"{tenantId}:operation-status:{taskId}";
        Dictionary<string, string> persisted = [];
        List<string> requestedKeys = [];
        using SequenceHttpMessageHandler handler = new((_, request) =>
        {
            string key = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath.Split('/')[^1]);
            requestedKeys.Add(key);
            return persisted.TryGetValue(key, out string? body)
                ? SequenceHttpMessageHandler.Json(body)
                : new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        using HttpClient state = new(handler) { BaseAddress = new Uri("http://state.test/") };
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await AssertRefusedCommandHasNoReservationsAsync(state, tenantId, commandId, cancellationToken).ConfigureAwait(true);
        requestedKeys.ShouldContain(canonicalKey);
        requestedKeys.ShouldNotContain(taskKey);
        persisted[canonicalKey] = JsonSerializer.Serialize(new { operationId = commandId, taskId });
        persisted.ContainsKey(taskKey).ShouldBeFalse();

        Exception? failure = await Record.ExceptionAsync(() =>
            AssertRefusedCommandHasNoReservationsAsync(state, tenantId, commandId, cancellationToken)).ConfigureAwait(true);
        failure.ShouldBeOfType<ShouldAssertException>();
    }

    /// <summary>
    /// Requires committed two-tenant governed state before testing the M2 stop-ship sweeps. Release selects this
    /// independently of the refusal smoke; accepted production atomic participation remains required.
    /// </summary>
    internal async Task RunCommittedGovernedStateM2GateAsync(CancellationToken cancellationToken)
    {
        RequireTier3Runtime(
            "Tier-3 Aspire E2E requires a Docker runtime and the DAPR CLI/runtime (dapr init). Set "
            + "HEXALITH_CHATBOT_TIER3=1 (with ~/.dapr/bin on PATH) to run it; the test mints its own tenant-bound "
            + "Keycloak token from the provisioned realm.");

        // Fresh, valid ULIDs PER RUN so the durable state of an earlier (possibly failed) topology run in Redis
        // cannot dedup/poison this run: EventStore caches a command outcome keyed by command/causation id, so a
        // fixed id would make every run after the first replay a stale prior result. The SAME fresh ids are reused
        // for the idempotent replay (proving one durable effect for a repeated submission).
        string unauthenticatedNoteId = GovernedNoteId.New().ToString();
        string unauthenticatedCommandId = ChatBotCommandId.New().ToString();
        string unauthenticatedTaskId = ChatBotCommandId.New().ToString();
        string unauthenticatedCorrelationId = ChatBotCommandId.New().ToString();

        string noteId = GovernedNoteId.New().ToString();
        string commandId = ChatBotCommandId.New().ToString();
        string taskId = ChatBotCommandId.New().ToString();
        string correlationId = ChatBotCommandId.New().ToString();
        string projectId = ChatBotCommandId.New().ToString();

        string betaNoteId = GovernedNoteId.New().ToString();
        string betaCommandId = ChatBotCommandId.New().ToString();
        string betaTaskId = ChatBotCommandId.New().ToString();
        string betaCorrelationId = ChatBotCommandId.New().ToString();

        DistributedApplication app = await StartTestingApplicationAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            await WaitForAndRecordRequiredTopologyAsync(app, cancellationToken).ConfigureAwait(true);

            using HttpClient client = app.CreateHttpClient(ChatBotResourceName);
            // Exact grant issuance rechecks Tenants and Parties both at the gateway and in the domain relay.
            // The local 13-resource topology can serialize those owner reads behind projection traffic.
            client.Timeout = TimeSpan.FromSeconds(120);
            using HttpClient eventStoreClient = app.CreateHttpClient(EventStoreResourceName, "http");
            eventStoreClient.Timeout = TimeSpan.FromSeconds(15);
            using HttpClient tenantsClient = app.CreateHttpClient(TenantsResourceName, "http");
            tenantsClient.Timeout = TimeSpan.FromSeconds(15);
            using HttpClient partiesClient = app.CreateHttpClient(PartiesResourceName, "http");
            partiesClient.Timeout = TimeSpan.FromSeconds(15);
            using HttpClient projectsClient = app.CreateHttpClient(ProjectsResourceName, "http");
            projectsClient.Timeout = TimeSpan.FromSeconds(15);

            // `WaitForResourceHealthyAsync` resolves when a resource is *Running* (process launched), NOT when its
            // Kestrel listener is accepting — and with the dapr app-port endpoint proxy disabled there is no DCP
            // proxy to buffer the first connection. The chatbot dispatches the command to EventStore over DAPR
            // service invocation, so EventStore's Kestrel + actor host must be listening BEFORE the submit or the
            // dispatch hangs. Poll each spine app's /health until it answers (any response proves it is listening).
            await WaitForListenerAsync(eventStoreClient, cancellationToken).ConfigureAwait(true);
            await WaitForListenerAsync(tenantsClient, cancellationToken).ConfigureAwait(true);
            await WaitForListenerAsync(partiesClient, cancellationToken).ConfigureAwait(true);
            await WaitForListenerAsync(projectsClient, cancellationToken).ConfigureAwait(true);
            await WaitForChatBotListeningAsync(client, cancellationToken).ConfigureAwait(true);

            // Fail-closed proof through the real spine: an unauthenticated governed-command submission is
            // rejected (tenant bound only from Keycloak claims), writing no durable state.
            using HttpResponseMessage unauthenticated = await SubmitUnauthenticatedGovernedNoteAsync(
                client,
                unauthenticatedNoteId,
                unauthenticatedCommandId,
                unauthenticatedTaskId,
                unauthenticatedCorrelationId,
                cancellationToken).ConfigureAwait(true);
            unauthenticated.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

            string accessToken = await AcquireTenantBoundAccessTokenAsync(app, cancellationToken).ConfigureAwait(true);

            // The chatbot's command dispatch and projection read both go THROUGH its DAPR sidecar; if the sidecar
            // failed to start (e.g. a bad access-control spec) the chatbot app still serves /health but every
            // sidecar-backed call hangs. Verify the sidecar's state-store path is live BEFORE submitting so that
            // failure surfaces here with a clear message instead of as an opaque submit timeout.
            await WaitForChatBotDaprSidecarAsync(client, accessToken, correlationId, cancellationToken).ConfigureAwait(true);

            // Ordered AFTER the sidecar guard on purpose: this probe issues sidecar-backed reads, and it previously
            // ran above the very guard whose comment says the state-store path must be verified first — so a dead
            // sidecar made the "no durable state" proof pass for the wrong reason.
            await AssertNoDurableStateWasCreatedAsync(
                client,
                accessToken,
                unauthenticatedNoteId,
                unauthenticatedTaskId,
                unauthenticatedCorrelationId,
                cancellationToken).ConfigureAwait(true);

            string betaAccessToken = await AcquireTenantBoundAccessTokenAsync(
                app, "actor-beta", "actor-beta-pass", cancellationToken).ConfigureAwait(true);
            await SeedCurrentGovernedNoteAuthorityAsync(app, eventStoreClient, client,
                accessToken, "tenant-alpha", "actor-alpha", noteId, taskId, projectId, cancellationToken).ConfigureAwait(true);
            await SeedCurrentGovernedNoteAuthorityAsync(app, eventStoreClient, client,
                betaAccessToken, "tenant-beta", "actor-beta", betaNoteId, betaTaskId, null, cancellationToken).ConfigureAwait(true);

            await AssertConnectedProjectGrantLifecycleAsync(app, eventStoreClient, client, accessToken,
                projectId, correlationId, cancellationToken).ConfigureAwait(true);

            // 1) Authenticated submit of the allowlisted trivial command declaring origin=ui → 202 Accepted. The
            //    durable spine (EventStore actor host + chatbot domain processor) finishes starting after the
            //    chatbot adapter; while EventStore is not yet reachable the dispatch fails closed (503), so retry
            //    the first submit until the spine accepts it (idempotent: a failed dispatch aborts its admission).
            CommandSubmissionOutcome first = await SubmitGovernedNoteUntilAcceptedAsync(client, accessToken, noteId, commandId, taskId, correlationId, cancellationToken).ConfigureAwait(true);
            first.StatusCode.ShouldBe(HttpStatusCode.Accepted);

            // Establish an independently authenticated second production tenant before the next M2 partition. The
            // derived-store probe draws its population from the union of the derived store and WORM audit store, then
            // seeds its own metadata-only sentinels. This command therefore creates real two-tenant pair coverage
            // without test-only product data or an empty-population exemption.
            CommandSubmissionOutcome beta = await SubmitGovernedNoteUntilAcceptedAsync(
                client,
                betaAccessToken,
                betaNoteId,
                betaCommandId,
                betaTaskId,
                betaCorrelationId,
                cancellationToken).ConfigureAwait(true);
            beta.StatusCode.ShouldBe(HttpStatusCode.Accepted);

            // 2) Poll the operation status until it is no longer pending — but never a premature "completed":
            //    a freshly accepted command stays accepted-projection-pending; the durable effect is asserted
            //    against the state store below, not from a status flip.
            JsonElement status = await PollOperationStatusAsync(client, accessToken, taskId, correlationId, cancellationToken).ConfigureAwait(true);
            status.GetProperty("completionStatus").GetString().ShouldNotBe("completed");

            // 3) Read the projected GovernedOperationView from chatbot-statestore (tenant-partitioned) and assert
            //    the durable read model materialized with the derived-record shape — not just an HTTP 202.
            JsonElement view = await PollGovernedOperationViewAsync(client, accessToken, noteId, correlationId, cancellationToken).ConfigureAwait(true);
            view.GetProperty("noteId").GetString().ShouldBe(noteId);
            view.GetProperty("sourceVersion").GetInt64().ShouldBe(1);
            view.GetProperty("redactionState").GetString().ShouldBe("metadata_only");

            // 4) Read the post-commit audit envelope summary through the tenant-scoped audit-history surface,
            //    proving the live topology carries surface origin and metadata-only audit fields end-to-end.
            JsonElement auditHistory = await PollOperationAuditHistoryAsync(client, accessToken, taskId, correlationId, cancellationToken).ConfigureAwait(true);
            auditHistory.GetProperty("operationId").GetString().ShouldBe(taskId);
            auditHistory.GetProperty("auditStatus").GetString().ShouldBe("committed");
            JsonElement entries = auditHistory.GetProperty("entries");
            entries.GetArrayLength().ShouldBe(1);
            JsonElement auditEntry = entries[0];
            auditEntry.GetProperty("phase").GetString().ShouldBe("post-commit");
            auditEntry.GetProperty("decision").GetString().ShouldBe("allow");
            auditEntry.GetProperty("reasonCode").GetString().ShouldBe("eventstore_dispatch_accepted");
            auditEntry.GetProperty("outcome").GetString().ShouldBe("proposed");
            auditEntry.GetProperty("redactionDecision").GetString().ShouldBe("metadata_only");
            auditEntry.GetProperty("surfaceOrigin").GetString().ShouldBe("ui");
            auditEntry.GetProperty("resourceId").GetString().ShouldBe(noteId);
            auditEntry.GetProperty("correlationId").GetString().ShouldBe(correlationId);

            // 5) Idempotent replay: the same submission (same fresh ids) yields one durable effect (the source
            //    version does not advance) and preserves every canonical acceptance fact.
            CommandSubmissionOutcome replay = await SubmitGovernedNoteAsync(client, accessToken, noteId, commandId, taskId, correlationId, cancellationToken).ConfigureAwait(true);
            replay.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            using JsonDocument firstDocument = JsonDocument.Parse(first.Body);
            using JsonDocument replayDocument = JsonDocument.Parse(replay.Body);
            JsonElement canonical = firstDocument.RootElement;
            JsonElement replayed = replayDocument.RootElement;
            string[] acceptanceFields = ["commandId", "correlationId", "taskId", "operationId", "lifecycleState", "acceptedAt", "reasonCode", "retryEligible"];
            canonical.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal)
                .ShouldBe(acceptanceFields.Order(StringComparer.Ordinal));
            replayed.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal)
                .ShouldBe(acceptanceFields.Append("priorOutcome").Order(StringComparer.Ordinal));
            JsonElement prior = replayed.GetProperty("priorOutcome");
            prior.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal)
                .ShouldBe(acceptanceFields.Order(StringComparer.Ordinal));
            foreach (string field in acceptanceFields)
            {
                replayed.GetProperty(field).GetRawText().ShouldBe(canonical.GetProperty(field).GetRawText());
                prior.GetProperty(field).GetRawText().ShouldBe(canonical.GetProperty(field).GetRawText());
            }
            JsonElement viewAfterReplay = await PollGovernedOperationViewAsync(client, accessToken, noteId, correlationId, cancellationToken).ConfigureAwait(true);
            viewAfterReplay.GetProperty("sourceVersion").GetInt64().ShouldBe(1);
            await AssertGovernedOperationViewRemainsStableAsync(
                client,
                accessToken,
                noteId,
                correlationId,
                DerivedRecordShape(viewAfterReplay, "replay"),
                [.. viewAfterReplay.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal)],
                cancellationToken).ConfigureAwait(true);

            // No restricted evidence leaks across the durable surfaces.
            foreach (string body in new[]
            {
                first.Body,
                status.GetRawText(),
                view.GetRawText(),
                auditHistory.GetRawText(),
                viewAfterReplay.GetRawText(),
            })
            {
                body.ShouldNotContain("tenant-alpha", Case.Insensitive);
                body.ShouldNotContain("restricted-file.txt", Case.Insensitive);
                body.ShouldNotContain("Secret Project", Case.Insensitive);
                body.ShouldNotContain("raw exception", Case.Insensitive);
            }

            // AC3 (Story 12.14): the release-only gate requires real committed two-tenant state before sweeping.
            // The independent fresh-state smoke cannot satisfy this positive-coverage requirement. A failure here
            // blocks semantic-release, including the current absence of accepted atomic commit participation.
            await AssertM2ReleaseGateIsClearAsync(client, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Polls the token-gated M2 release-gate endpoint until every sweep has reported, then asserts the stop-ship
    /// verdict is clear.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Polling is required because the sweeps are cadence-gated, not on-demand. The first sweep fires at startup —
    /// before this test has submitted anything — so it necessarily sees empty stores; the gate is only meaningful
    /// once a sweep has run *after* the governed command landed. The acceptance topology therefore shortens
    /// <c>M2SweepCadence</c> (see <see cref="ConfigureAcceptanceM2SweepCadence"/>) so a second partition arrives
    /// within the test's lifetime instead of 24 hours later.
    /// </para>
    /// <para>
    /// The test submits independently authenticated commands for tenant-alpha and tenant-beta. The derived-store probe
    /// therefore owes real ordered-pair coverage; zero coverage is never accepted as a substitute for verification.
    /// </para>
    /// </remarks>
    private async Task AssertM2ReleaseGateIsClearAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(6));

        string? lastBody = null;
        HttpStatusCode? lastStatus = null;
        string? lastReasons = null;
        try
        {
            while (!deadline.IsCancellationRequested)
            {
                using HttpRequestMessage request = new(HttpMethod.Get, "/health/chatbot/periodic-enforcement/m2");
                request.Headers.TryAddWithoutValidation(M2ReleaseGateTokenHeader, M2ReleaseGateToken);
                using HttpResponseMessage response = await client
                    .SendAsync(request, deadline.Token)
                    .ConfigureAwait(true);
                lastStatus = response.StatusCode;
                lastBody = await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(true);
                // 404 would mean the endpoint was never mapped, i.e. the topology did not supply a gate token — that is a
                // configuration failure, not a transient state, so fail immediately rather than burning the deadline.
                response.StatusCode.ShouldNotBe(
                    HttpStatusCode.NotFound,
                    "The M2 release-gate endpoint is unmapped: the topology did not configure "
                    + "ChatBot__PeriodicEnforcement__M2ReleaseGateToken.");
                response.StatusCode.ShouldNotBe(
                    HttpStatusCode.Unauthorized,
                    "The M2 release-gate token presented by the acceptance test does not match the topology's.");

                response.StatusCode.ShouldBeOneOf(HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable);
                using JsonDocument diagnostic = JsonDocument.Parse(lastBody);
                string reasons = diagnostic.RootElement.GetProperty("stopShipReasons").GetRawText();
                if (!string.Equals(reasons, lastReasons, StringComparison.Ordinal))
                {
                    // This token-gated payload contains only sweep times, counts, booleans, and stable job reason codes.
                    // Retain it before any deadline cancellation so a transient/failing gate remains diagnosable.
                    _output.WriteLine("M2_RELEASE_GATE_EVIDENCE {0}", lastBody);
                    lastReasons = reasons;
                }

                if (response.StatusCode == HttpStatusCode.OK)
                {
                    using JsonDocument gate = JsonDocument.Parse(lastBody);
                    JsonElement root = gate.RootElement;
                    root.GetProperty("isStopShip").GetBoolean().ShouldBeFalse();
                    root.GetProperty("m2SweepsEnabled").GetBoolean().ShouldBeTrue();

                    // Positive coverage on every release-gated sweep. Without this the assertion could pass on a topology
                    // where an empty or misbound store verified nothing.
                    JsonElement sweeps = root.GetProperty("m2SweepStatuses");
                    sweeps.GetProperty("worm-audit-chain").GetProperty("hasCoverage").GetBoolean().ShouldBeTrue();
                    sweeps.GetProperty("replay-isolation-probe").GetProperty("hasCoverage").GetBoolean().ShouldBeTrue();
                    sweeps.GetProperty("derived-store-isolation-probe").GetProperty("hasCoverage").GetBoolean().ShouldBeTrue();
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(5), deadline.Token).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Preserve the bounded gate verdict below instead of losing it to TaskCanceledException.
        }

        throw new InvalidOperationException(
            $"The M2 release gate never cleared within its deadline. Last status: {lastStatus}. Last body: {lastBody}");
    }

    internal async Task RunGovernedNoteOriginParityAsync(CancellationToken cancellationToken)
    {
        // Stretch leg (AC7): the live cross-origin differential. The same semantic intent submitted with
        // origin=ui then origin=cli then origin=mcp against the REAL DAPR topology must materialise an identical
        // projected GovernedOperationView derived-record shape (the projection is origin-free). A fresh note id
        // per origin avoids fine-idempotency collapsing the three submissions into one durable effect.
        RequireTier3Runtime(
            "Tier-3 cross-origin Aspire E2E requires a Docker runtime and the DAPR CLI/runtime (dapr init). Set "
            + "HEXALITH_CHATBOT_TIER3=1 (with ~/.dapr/bin on PATH) to run it; the Tier-2 in-process arms cover "
            + "AC1-AC6 without it.");

        string correlationId = ChatBotCommandId.New().ToString();

        DistributedApplication app = await StartTestingApplicationAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            // One shared readiness budget across the three resources, not three independent 5-minute waits.
            await WaitForResourcesHealthyWithinBudgetAsync(
                app,
                [EventStoreResourceName, TenantsResourceName, ChatBotResourceName],
                cancellationToken).ConfigureAwait(true);

            using HttpClient client = app.CreateHttpClient(ChatBotResourceName);
            client.Timeout = TimeSpan.FromSeconds(120);
            using HttpClient eventStoreClient = app.CreateHttpClient(EventStoreResourceName, "http");
            eventStoreClient.Timeout = TimeSpan.FromSeconds(15);
            using HttpClient tenantsClient = app.CreateHttpClient(TenantsResourceName, "http");
            tenantsClient.Timeout = TimeSpan.FromSeconds(15);

            await WaitForListenerAsync(eventStoreClient, cancellationToken).ConfigureAwait(true);
            await WaitForListenerAsync(tenantsClient, cancellationToken).ConfigureAwait(true);
            await WaitForChatBotListeningAsync(client, cancellationToken).ConfigureAwait(true);

            string accessToken = await AcquireTenantBoundAccessTokenAsync(app, cancellationToken).ConfigureAwait(true);
            await WaitForChatBotDaprSidecarAsync(client, accessToken, correlationId, cancellationToken).ConfigureAwait(true);

            const string tenantId = "tenant-alpha";
            const string principalId = "actor-alpha";
            string actorToken = await EnsureCurrentRequesterOwnersAsync(
                app, eventStoreClient, tenantId, principalId, cancellationToken).ConfigureAwait(true);

            // Capture the origin-free derived-record shape of the projected view for each declared origin.
            List<(string Origin, string Shape)> shapes = [];
            foreach ((string origin, ChatBotSurfaceOrigin grantOrigin) in new[]
            {
                ("ui", ChatBotSurfaceOrigin.Ui),
                ("cli", ChatBotSurfaceOrigin.Cli),
                ("mcp", ChatBotSurfaceOrigin.Mcp),
            })
            {
                string noteId = GovernedNoteId.New().ToString();
                string commandId = ChatBotCommandId.New().ToString();
                string taskId = ChatBotCommandId.New().ToString();

                await IssueCurrentChatBotGrantAsync(eventStoreClient, actorToken, client, accessToken,
                    tenantId, principalId, nameof(RecordGovernedNote), noteId, grantOrigin, cancellationToken).ConfigureAwait(true);
                await IssueCurrentChatBotGrantAsync(eventStoreClient, actorToken, client, accessToken,
                    tenantId, principalId, "governed-operation", noteId, ChatBotSurfaceOrigin.Ui, cancellationToken).ConfigureAwait(true);

                CommandSubmissionOutcome accepted = await SubmitGovernedNoteUntilAcceptedAsync(
                    client, accessToken, noteId, commandId, taskId, correlationId, origin, cancellationToken).ConfigureAwait(true);
                accepted.StatusCode.ShouldBe(HttpStatusCode.Accepted);

                JsonElement view = await PollGovernedOperationViewAsync(client, accessToken, noteId, correlationId, cancellationToken).ConfigureAwait(true);
                view.GetProperty("noteId").GetString().ShouldBe(noteId);
                view.GetProperty("sourceVersion").GetInt64().ShouldBe(1);
                view.GetProperty("redactionState").GetString().ShouldBe("metadata_only");
                view.GetRawText().ShouldNotContain("tenant-alpha", Case.Insensitive);

                // The derived-record shape excluding the per-note id (and per-run timestamps), so the only thing
                // compared across origins is the surface-invariant projection shape.
                shapes.Add((origin, DerivedRecordShape(view, origin)));
            }

            // The projected end-state shape is identical regardless of the declared surface origin.
            shapes.Select(static entry => entry.Shape).Distinct(StringComparer.Ordinal).Count().ShouldBe(1);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    internal async Task RunCorrectionPropagationRuntimeHealthAsync(CancellationToken cancellationToken)
    {
        RequireTier3Runtime(
            "Tier-3 workflow smoke requires a Docker runtime and the DAPR CLI/runtime (dapr init). Set "
            + "HEXALITH_CHATBOT_TIER3=1 (with ~/.dapr/bin on PATH) to validate the hosted workflow runtime.");

        DistributedApplication app = await StartTestingApplicationAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            // One shared readiness budget across the three resources, not three independent 5-minute waits.
            await WaitForResourcesHealthyWithinBudgetAsync(
                app,
                [EventStoreResourceName, TenantsResourceName, ChatBotResourceName],
                cancellationToken).ConfigureAwait(true);

            using HttpClient client = app.CreateHttpClient(ChatBotResourceName);
            client.Timeout = TimeSpan.FromSeconds(30);
            await WaitForChatBotListeningAsync(client, cancellationToken).ConfigureAwait(true);

            string accessToken = await AcquireTenantBoundAccessTokenAsync(app, cancellationToken).ConfigureAwait(true);
            using HttpRequestMessage health = new(HttpMethod.Get, "/health/chatbot/workflows");
            health.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using HttpResponseMessage response = await client.SendAsync(health, cancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);

            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(true));
            body.RootElement.GetProperty("isAvailable").GetBoolean().ShouldBeTrue();
            body.RootElement.GetProperty("status").GetString().ShouldBe("available");

            // Primary-path schedule + inspect: start a deterministic correction-propagation instance through the
            // chatbot Dapr sidecar workflow HTTP API, then read its runtime status metadata.
            Uri daprHttp = ResolveChatBotDaprHttpEndpoint(app);
            // Dapr's HTTP workflow API accepts only alphanumeric characters, underscores, and dashes in IDs.
            string instanceId =
                $"tier3-correction-propagation-smoke-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
            using HttpClient daprClient = new() { BaseAddress = daprHttp, Timeout = TimeSpan.FromSeconds(30) };
            using StringContent scheduleBody = new(
                """
                {
                  "TenantId": "tenant-alpha",
                  "ActorId": "actor-alpha",
                  "AssociationId": "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                  "IntakeId": "01ARZ3NDEKTSV4RRFFQ69G5FAY",
                  "CorrectionId": "01ARZ3NDEKTSV4RRFFQ69G5FAV:correction:3",
                  "WorkflowInstanceId": "REPLACE_INSTANCE",
                  "PriorProjectId": "project-001",
                  "CorrectedProjectId": "project-002",
                  "SourceVersion": 3,
                  "CorrelationId": "01ARZ3NDEKTSV4RRFFQ69G5FAW",
                  "StartedAtUtc": "2026-05-31T09:00:00Z",
                  "EstimatedCompletionAtUtc": "2026-05-31T09:10:00Z",
                  "OperationId": "01ARZ3NDEKTSV4RRFFQ69G5FAX"
                }
                """.Replace("REPLACE_INSTANCE", instanceId, StringComparison.Ordinal),
                Encoding.UTF8,
                "application/json");

            using HttpResponseMessage scheduleResponse = await daprClient
                .PostAsync(
                    $"/v1.0-beta1/workflows/dapr/CorrectionPropagationWorkflow/start?instanceID={Uri.EscapeDataString(instanceId)}",
                    scheduleBody,
                    cancellationToken)
                .ConfigureAwait(true);
            string schedulePayload = await scheduleResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(true);
            scheduleResponse.StatusCode.ShouldBeOneOf([HttpStatusCode.Accepted, HttpStatusCode.OK],
                $"The task-owned workflow schedule failed: {schedulePayload}");

            using HttpResponseMessage statusResponse = await daprClient
                .GetAsync(
                    $"/v1.0-beta1/workflows/dapr/{Uri.EscapeDataString(instanceId)}",
                    cancellationToken)
                .ConfigureAwait(true);
            statusResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            string statusPayload = await statusResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(true);
            using JsonDocument statusDoc = JsonDocument.Parse(statusPayload);
            statusDoc.RootElement.GetProperty("instanceID").GetString().ShouldBe(instanceId);
            statusPayload.ShouldNotContain("sender@", Case.Insensitive);
            statusPayload.ShouldNotContain("rawBody", Case.Insensitive);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    private static Uri ResolveChatBotDaprHttpEndpoint(DistributedApplication app)
    {
        foreach (string candidate in new[] { "chatbot-dapr", "chatbot-dapr-cli", $"{ChatBotResourceName}-dapr" })
        {
            try
            {
                return app.GetEndpoint(candidate, "http");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // try next candidate
            }
        }

        throw new InvalidOperationException(
            "Could not resolve the ChatBot Dapr HTTP endpoint required to schedule a correction-propagation workflow.");
    }

    [Fact]
    public async Task TierThreeEndpointIsolationShouldOnlyAssignHeldDistinctReservationsToNamedDaprHttpEndpoints()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        IDistributedApplicationTestingBuilder builder = await DistributedApplicationTestingBuilder
            .CreateAsync<global::Projects.Hexalith_ChatBot_AppHost>(AppHostConfigurationArgs, cancellationToken)
            .ConfigureAwait(true);

        EndpointSnapshot[] before = CaptureEndpointSnapshots(builder);
        IReadOnlyList<ReservedEndpoint> selected = GetIsolatedDaprHttpEndpoints(builder);
        IReadOnlySet<int> unselectedConcretePorts = GetUnselectedConcreteEndpointPorts(builder, selected);
        using PortReservationSet reservations = PortReservationSet.Reserve(
            IsolatedDaprHttpResourceNames.Length,
            unselectedConcretePorts);
        selected.Select(static endpoint => endpoint.Resource.Name)
            .ShouldBe(IsolatedDaprHttpResourceNames, ignoreOrder: true);

        ConfigureReservedDaprHttpEndpoints(builder, reservations.Ports);

        reservations.Ports.Distinct().Count().ShouldBe(IsolatedDaprHttpResourceNames.Length);
        reservations.Ports.ShouldAllBe(port => !unselectedConcretePorts.Contains(port));
        foreach (ReservedEndpoint selectedEndpoint in selected)
        {
            EndpointAnnotation endpoint = selectedEndpoint.Endpoint;
            endpoint.Port.ShouldNotBeNull();
            endpoint.TargetPort.ShouldBe(endpoint.Port);
            reservations.Ports.ShouldContain(endpoint.Port.Value);

            EndpointSnapshot original = before.Single(snapshot =>
                string.Equals(snapshot.ResourceName, selectedEndpoint.Resource.Name, StringComparison.Ordinal)
                && string.Equals(snapshot.EndpointName, endpoint.Name, StringComparison.Ordinal));
            (SnapshotEndpoint(selectedEndpoint.Resource, endpoint, original.EndpointIndex) with
            {
                Port = original.Port,
                TargetPort = original.TargetPort,
            }).ShouldBe(original, $"{selectedEndpoint.Resource.Name}/http must preserve every non-port semantic.");
        }

        EndpointSnapshot[] unchangedBefore = before.Where(static snapshot => !IsReservedEndpoint(snapshot)).ToArray();
        EndpointSnapshot[] unchangedAfter = CaptureEndpointSnapshots(builder)
            .Where(static snapshot => !IsReservedEndpoint(snapshot))
            .ToArray();
        unchangedAfter.ShouldBe(unchangedBefore, "Unrelated, proxied, non-HTTP, container, and management endpoints must remain untouched.");

        DistributedApplication app = await builder.BuildAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            reservations.IsReleased.ShouldBeFalse("Reservations must remain held through application-model construction.");
            foreach (int port in reservations.Ports)
            {
                SocketException collision = Should.Throw<SocketException>(() =>
                {
                    using TcpListener competingListener = WildcardTcpListener.Start(port);
                });
                WildcardTcpListener.IsExclusiveBindCollision(collision.SocketErrorCode, OperatingSystem.IsWindows())
                    .ShouldBeTrue();
            }
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TierThreeSelectedReservationOverlapShouldBeRejectedBeforeBuild()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        IDistributedApplicationTestingBuilder builder = await DistributedApplicationTestingBuilder
            .CreateAsync<global::Projects.Hexalith_ChatBot_AppHost>(AppHostConfigurationArgs, cancellationToken)
            .ConfigureAwait(true);
        EndpointSnapshot[] before = CaptureEndpointSnapshots(builder);
        IReadOnlyList<ReservedEndpoint> selected = GetIsolatedDaprHttpEndpoints(builder);
        IReadOnlySet<int> unselectedConcretePorts = GetUnselectedConcreteEndpointPorts(builder, selected);
        unselectedConcretePorts.ShouldNotBeEmpty("The AppHost must declare at least one concrete unselected endpoint port.");

        int conflictingPort = unselectedConcretePorts.First();
        int[] candidatePorts = new[] { conflictingPort }
            .Concat(Enumerable.Range(1, ushort.MaxValue)
                .Where(port => port != conflictingPort && !unselectedConcretePorts.Contains(port)))
            .Take(IsolatedDaprHttpResourceNames.Length)
            .ToArray();

        InvalidOperationException exception = Should.Throw<InvalidOperationException>(
            () => ConfigureReservedDaprHttpEndpoints(builder, candidatePorts));
        exception.Message.ShouldContain(conflictingPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        CaptureEndpointSnapshots(builder).ShouldBe(before, "An overlap must be rejected before model mutation or build.");
    }

    [Fact]
    public void TierThreePortReservationShouldBoundRejectedCandidates()
    {
        TcpListener[] excludedListeners = Enumerable.Range(0, 3)
            .Select(static _ => WildcardTcpListener.Start(0))
            .ToArray();
        Queue<TcpListener> candidates = new(excludedListeners);
        HashSet<int> excludedPorts = excludedListeners
            .Select(static listener => ((IPEndPoint)listener.LocalEndpoint).Port)
            .ToHashSet();
        int candidateCalls = 0;
        List<int> inspectedPorts = [];
        try
        {
            InvalidOperationException exception = Should.Throw<InvalidOperationException>(() =>
                PortReservationSet.Reserve(
                    count: 1,
                    excludedPorts,
                    () =>
                    {
                        foreach (int inspectedPort in inspectedPorts)
                        {
                            AssertWildcardPortIsHeld(inspectedPort);
                        }

                        candidateCalls++;
                        TcpListener candidate = candidates.Dequeue();
                        inspectedPorts.Add(((IPEndPoint)candidate.LocalEndpoint).Port);
                        return candidate;
                    },
                    maximumCandidateCount: 3));

            candidateCalls.ShouldBe(3);
            exception.Message.ShouldContain("after inspecting 3 candidates", Case.Sensitive);
            foreach (int excludedPort in excludedPorts)
            {
                using TcpListener rebound = WildcardTcpListener.Start(excludedPort);
            }
        }
        finally
        {
            foreach (TcpListener listener in excludedListeners)
            {
                listener.Stop();
            }
        }
    }

    [Fact]
    public void TierThreePortReservationShouldHoldExcludedCandidatesUntilASelectionSucceeds()
    {
        TcpListener[] candidateListeners = Enumerable.Range(0, 3)
            .Select(static _ => WildcardTcpListener.Start(0))
            .ToArray();
        Queue<TcpListener> candidates = new(candidateListeners);
        int[] candidatePorts = candidateListeners
            .Select(static listener => ((IPEndPoint)listener.LocalEndpoint).Port)
            .ToArray();
        HashSet<int> excludedPorts = candidatePorts.Take(2).ToHashSet();
        List<int> inspectedPorts = [];
        try
        {
            using PortReservationSet reservations = PortReservationSet.Reserve(
                count: 1,
                excludedPorts,
                () =>
                {
                    foreach (int inspectedPort in inspectedPorts)
                    {
                        AssertWildcardPortIsHeld(inspectedPort);
                    }

                    TcpListener candidate = candidates.Dequeue();
                    inspectedPorts.Add(((IPEndPoint)candidate.LocalEndpoint).Port);
                    return candidate;
                },
                maximumCandidateCount: 3);

            reservations.Ports.ShouldBe([candidatePorts[2]], ignoreOrder: false);
            foreach (int excludedPort in excludedPorts)
            {
                using TcpListener rebound = WildcardTcpListener.Start(excludedPort);
            }

            AssertWildcardPortIsHeld(candidatePorts[2]);
        }
        finally
        {
            foreach (TcpListener listener in candidateListeners)
            {
                listener.Stop();
            }
        }
    }

    [Fact]
    public void TierThreePortReservationShouldRejectDuplicateAndInvalidCandidatePorts()
    {
        TcpListener duplicateListener = WildcardTcpListener.Start(0);
        try
        {
            InvalidOperationException duplicate = Should.Throw<InvalidOperationException>(() =>
                PortReservationSet.Reserve(
                    count: 2,
                    startListener: () => duplicateListener,
                    maximumCandidateCount: 2));
            duplicate.Message.ShouldContain("duplicates an already-held candidate", Case.Sensitive);
        }
        finally
        {
            duplicateListener.Stop();
        }

        TcpListener invalidListener = WildcardTcpListener.Start(0);
        try
        {
            InvalidOperationException invalid = Should.Throw<InvalidOperationException>(() =>
                PortReservationSet.Reserve(
                    count: 1,
                    startListener: () => invalidListener,
                    getCandidatePort: static _ => 0));
            invalid.Message.ShouldContain("outside the valid TCP range", Case.Sensitive);
        }
        finally
        {
            invalidListener.Stop();
        }
    }

    [Fact]
    public async Task TierThreeEndpointConfigurationShouldRejectDuplicateAndInvalidPorts()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        IDistributedApplicationTestingBuilder builder = await DistributedApplicationTestingBuilder
            .CreateAsync<global::Projects.Hexalith_ChatBot_AppHost>(AppHostConfigurationArgs, cancellationToken)
            .ConfigureAwait(true);

        foreach (int[] invalidPorts in new[]
        {
            new[] { 41001, 41001, 41002, 41003 },
            new[] { 0, 41001, 41002, 41003 },
            new[] { IPEndPoint.MaxPort + 1, 41001, 41002, 41003 },
        })
        {
            Should.Throw<ArgumentException>(() => ConfigureReservedDaprHttpEndpoints(builder, invalidPorts));
        }
    }

    [Theory]
    [InlineData(SocketError.AddressNotAvailable)]
    [InlineData(SocketError.OperationNotSupported)]
    public void TierThreeWildcardReservationShouldFallBackToIpv4ForUnavailableDualModeBinding(
        SocketError ipv6Error)
    {
        List<IPAddress> attemptedAddresses = [];
        using TcpListener listener = WildcardTcpListener.Start(
            0,
            (address, port) =>
            {
                attemptedAddresses.Add(address);
                if (address.Equals(IPAddress.IPv6Any))
                {
                    throw new SocketException((int)ipv6Error);
                }

                return new TcpListener(address, port);
            },
            supportsIpv6: true);

        attemptedAddresses.ShouldBe([IPAddress.IPv6Any, IPAddress.Any], ignoreOrder: false);
        ((IPEndPoint)listener.LocalEndpoint).AddressFamily.ShouldBe(AddressFamily.InterNetwork);
    }

    [Theory]
    [InlineData(SocketError.AddressAlreadyInUse, false, true)]
    [InlineData(SocketError.AddressAlreadyInUse, true, true)]
    [InlineData(SocketError.AccessDenied, false, false)]
    [InlineData(SocketError.AccessDenied, true, true)]
    public void TierThreeExclusiveBindCollisionShouldHonorWindowsAccessDeniedSemantics(
        SocketError socketError,
        bool isWindows,
        bool expected)
        => WildcardTcpListener.IsExclusiveBindCollision(socketError, isWindows).ShouldBe(expected);

    [Fact]
    public void TierThreePortReservationReleaseShouldBeIdempotentWithoutARebindRace()
    {
        using PortReservationSet reservations = PortReservationSet.Reserve(IsolatedDaprHttpResourceNames.Length);
        int[] ports = reservations.Ports.ToArray();
        ports.Distinct().Count().ShouldBe(ports.Length);

        foreach (int port in ports)
        {
            SocketException collision = Should.Throw<SocketException>(() =>
            {
                using TcpListener competingListener = WildcardTcpListener.Start(port);
            });
            WildcardTcpListener.IsExclusiveBindCollision(collision.SocketErrorCode, OperatingSystem.IsWindows())
                .ShouldBeTrue();
        }

        reservations.Release();
        reservations.IsReleased.ShouldBeTrue();
        reservations.Release();
        reservations.IsReleased.ShouldBeTrue("A repeated release must remain a no-op.");
    }

    [Fact]
    public async Task TierThreeStartupRetryShouldUseAFreshSecondAttemptForSelectedTerminalLogContention()
    {
        const int selectedPort = 43123;
        IReadOnlyDictionary<string, int> selectedPorts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [EventStoreResourceName] = selectedPort,
        };
        List<object> createdAttempts = [];
        List<object> startedAttempts = [];
        List<object> disposedAttempts = [];
        int validationCalls = 0;

        object result = await TopologyStartupOrchestrator.StartAsync(
            (attemptNumber, _) =>
            {
                object attempt = new();
                createdAttempts.Add(attempt);
                attemptNumber.ShouldBe(createdAttempts.Count);
                return Task.FromResult(attempt);
            },
            (attempt, _) =>
            {
                createdAttempts.ShouldContain(attempt);
                startedAttempts.Add(attempt);
                return Task.CompletedTask;
            },
            (attempt, _) =>
            {
                startedAttempts.ShouldContain(attempt, "Address contention is injected only after startup returns.");
                validationCalls++;
                if (validationCalls == 1)
                {
                    SelectedEndpointStartupException failure = new(
                        EventStoreResourceName,
                        selectedPort,
                        KnownResourceStates.FailedToStart,
                        healthStatus: null,
                        isTerminal: true);
                    failure.RecordCorrelatedBindEvidence(hasCorrelatedBindEvidence: true);
                    failure.InnerException.ShouldBeNull("Terminal correlation must not fabricate a socket failure.");
                    throw failure;
                }

                return Task.CompletedTask;
            },
            (_, exception) => TopologyFailureCorrelation.IsSelectedAddressInUse(exception, selectedPorts),
            attempt =>
            {
                disposedAttempts.Add(attempt);
                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        createdAttempts.Count.ShouldBe(2);
        ReferenceEquals(createdAttempts[0], createdAttempts[1]).ShouldBeFalse("The retry must rebuild an entirely fresh attempt.");
        result.ShouldBeSameAs(createdAttempts[1]);
        startedAttempts.ShouldBe(createdAttempts, ignoreOrder: false);
        disposedAttempts.ShouldBe([createdAttempts[0]], ignoreOrder: false);
        validationCalls.ShouldBe(2);
    }

    [Theory]
    [InlineData("chatbot-ui")]
    [InlineData("eventstore-admin-ui")]
    public void TierThreeStartupRetryShouldNotCorrelatePrefixResourceNames(string unrelatedResourceName)
    {
        IReadOnlyDictionary<string, int> selectedPorts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [ChatBotResourceName] = 43123,
            ["eventstore-admin"] = 43124,
        };
        InvalidOperationException exception = new(
            $"Resource '{unrelatedResourceName}' failed because its address is already in use.");

        TopologyFailureCorrelation.IsSelectedAddressInUse(exception, selectedPorts).ShouldBeFalse();
    }

    [Fact]
    public void TierThreeStartupRetryShouldNotCombineEvidenceAcrossAggregateBranches()
    {
        IReadOnlyDictionary<string, int> selectedPorts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [EventStoreResourceName] = 43123,
        };
        AggregateException exception = new(
            new SocketException((int)SocketError.AddressAlreadyInUse),
            new InvalidOperationException("Selected endpoint port 43123 failed."));

        TopologyFailureCorrelation.IsSelectedAddressInUse(exception, selectedPorts).ShouldBeFalse();
    }

    [Fact]
    public void TierThreeStartupRetryShouldCorrelateExactPortOnTheSameExceptionBranch()
    {
        IReadOnlyDictionary<string, int> selectedPorts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [EventStoreResourceName] = 43123,
        };
        InvalidOperationException exception = new(
            "Selected endpoint port 43123 failed.",
            new SocketException((int)SocketError.AddressAlreadyInUse));

        TopologyFailureCorrelation.IsSelectedAddressInUse(exception, selectedPorts).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Selected endpoint failed without a reported port.")]
    [InlineData("Selected endpoint port 43124 failed.")]
    public void TierThreeStartupRetryShouldRejectMissingOrWrongSelectedPortEvidence(string message)
    {
        IReadOnlyDictionary<string, int> selectedPorts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [EventStoreResourceName] = 43123,
        };
        InvalidOperationException exception = new(
            message,
            new SocketException((int)SocketError.AddressAlreadyInUse));

        TopologyFailureCorrelation.IsSelectedAddressInUse(exception, selectedPorts).ShouldBeFalse();
    }

    [Fact]
    public async Task TierThreeStartupRetryShouldNeverReclassifyUnrelatedAddressFailures()
    {
        IReadOnlyDictionary<string, int> selectedPorts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [EventStoreResourceName] = 43123,
        };
        InvalidOperationException original = new(
            "A different child failed.",
            new SocketException((int)SocketError.AddressAlreadyInUse));
        int attempts = 0;

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() =>
            TopologyStartupOrchestrator.StartAsync(
                (_, _) => Task.FromResult(++attempts),
                (_, _) => Task.CompletedTask,
                (_, _) => throw original,
                (_, exception) => TopologyFailureCorrelation.IsSelectedAddressInUse(exception, selectedPorts),
                _ => ValueTask.CompletedTask,
                TestContext.Current.CancellationToken)).ConfigureAwait(true);

        thrown.ShouldBeSameAs(original);
        attempts.ShouldBe(1);
    }

    [Fact]
    public async Task TierThreeStartupCleanupFailureShouldPreserveTheOriginalStartupError()
    {
        InvalidOperationException original = new("Application startup failed.");
        InvalidOperationException cleanup = new("Cleanup failed.");

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() =>
            TopologyStartupOrchestrator.StartAsync(
                (_, _) => Task.FromResult(new object()),
                (_, _) => throw original,
                (_, _) => Task.CompletedTask,
                (_, _) => false,
                _ => ValueTask.FromException(cleanup),
                TestContext.Current.CancellationToken)).ConfigureAwait(true);

        thrown.ShouldBeSameAs(original);
        thrown.Data["TopologyCleanupException"].ShouldBeSameAs(cleanup);
    }

    [Fact]
    public async Task TierThreeStartupRetryClassifierFailureShouldDisposeAndPreserveTheOriginalStartupError()
    {
        InvalidOperationException original = new("Application startup failed.");
        InvalidOperationException classification = new("Retry classification failed.");
        bool disposed = false;

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() =>
            TopologyStartupOrchestrator.StartAsync(
                (_, _) => Task.FromResult(new object()),
                (_, _) => throw original,
                (_, _) => Task.CompletedTask,
                (_, _) => throw classification,
                _ =>
                {
                    disposed = true;
                    return ValueTask.CompletedTask;
                },
                TestContext.Current.CancellationToken)).ConfigureAwait(true);

        disposed.ShouldBeTrue();
        thrown.ShouldBeSameAs(original);
        thrown.Data["TopologyRetryClassificationException"].ShouldBeSameAs(classification);
    }

    [Fact]
    public async Task TierThreeParallelValidationShouldDetectALaterTerminalResourcePromptly()
    {
        IReadOnlyDictionary<string, int> selectedPorts = FourSelectedPorts();
        int canceledSiblings = 0;
        Stopwatch stopwatch = Stopwatch.StartNew();

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() =>
            TopologyReadinessCoordinator.ValidateAsync(
                selectedPorts,
                async (resourceName, _, token) =>
                {
                    if (string.Equals(resourceName, "eventstore-admin", StringComparison.Ordinal))
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(50), token).ConfigureAwait(false);
                        throw new InvalidOperationException("The later selected resource became terminal.");
                    }

                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        Interlocked.Increment(ref canceledSiblings);
                        throw;
                    }
                },
                static (_, _, _) => Task.CompletedTask,
                TestContext.Current.CancellationToken)).ConfigureAwait(true);

        stopwatch.Stop();
        thrown.Message.ShouldContain("later selected resource became terminal", Case.Sensitive);
        canceledSiblings.ShouldBe(3);
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task RequiredTopologyReadinessShouldStartEveryObservationBeforeCompletingAny()
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        TaskCompletionSource allEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int entered = 0;

        await TopologyReadinessCoordinator.RunConcurrentPhaseAsync(RequiredTopologyResources, async (resource, token) =>
        {
            resource.ShouldNotBeNullOrWhiteSpace();
            if (Interlocked.Increment(ref entered) == RequiredTopologyResources.Length)
            {
                allEntered.TrySetResult();
            }

            await allEntered.Task.WaitAsync(token).ConfigureAwait(false);
        }, deadline.Token).ConfigureAwait(true);

        entered.ShouldBe(RequiredTopologyResources.Length);
    }

    [Fact]
    public async Task TierThreeParallelValidationShouldRetainEveryNonCancellationSiblingFailure()
    {
        IReadOnlyDictionary<string, int> selectedPorts = FourSelectedPorts();
        // Repeat the full concurrent-failure regression to cover the former sibling-cancellation race.
        for (int repetition = 0; repetition < 64; repetition++)
        {
            TaskCompletionSource allEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int entered = 0;

            InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() =>
                TopologyReadinessCoordinator.ValidateAsync(
                    selectedPorts,
                    async (resourceName, _, token) =>
                    {
                        if (Interlocked.Increment(ref entered) == selectedPorts.Count)
                        {
                            allEntered.TrySetResult();
                        }

                        // All four intentional faults must commit independently of sibling cancellation; using the
                        // coordinator token here can turn a scheduled concurrent fault into a cancellation race.
                        await allEntered.Task.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
                        throw new InvalidOperationException($"{resourceName} failed concurrently.");
                    },
                    static (_, _, _) => Task.CompletedTask,
                    TestContext.Current.CancellationToken)).ConfigureAwait(true);

            AggregateException siblingFailures = thrown.Data["TopologySiblingValidationExceptions"]
                .ShouldBeOfType<AggregateException>();
            siblingFailures.InnerExceptions.Count.ShouldBe(selectedPorts.Count - 1);
            new[] { thrown.Message }
                .Concat(siblingFailures.InnerExceptions.Select(static failure => failure.Message))
                .ShouldBe(
                    selectedPorts.Keys.Select(static resourceName => $"{resourceName} failed concurrently."),
                    ignoreOrder: true);
        }
    }

    [Fact]
    public async Task TierThreeFinalRecheckShouldEnterAllFourResourcesBeforeAnyCompletes()
    {
        IReadOnlyDictionary<string, int> selectedPorts = FourSelectedPorts();
        TaskCompletionSource allEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int entered = 0;

        await TopologyReadinessCoordinator.ValidateAsync(
            selectedPorts,
            static (_, _, _) => Task.CompletedTask,
            async (_, _, token) =>
            {
                if (Interlocked.Increment(ref entered) == selectedPorts.Count)
                {
                    allEntered.TrySetResult();
                }

                await allEntered.Task.WaitAsync(token).ConfigureAwait(false);
            },
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        entered.ShouldBe(selectedPorts.Count);
    }

    [Fact]
    public async Task TierThreeRunningPublishedEndpointShouldNotBeReadyWithoutATcpListener()
    {
        using Socket boundButNotListening = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        boundButNotListening.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)boundButNotListening.LocalEndPoint!).Port;
        Uri endpoint = new($"http://127.0.0.1:{port}");
        ResourceEvent resourceEvent = CreateResourceEvent(
            EventStoreResourceName,
            KnownResourceStates.Running,
            endpoint);

        HasPublishedRunningHttpEndpoint(resourceEvent).ShouldBeTrue();
        GetExactAssignedHttpEndpoint(EventStoreResourceName, port, resourceEvent).ShouldBe(endpoint);
        (await CanConnectToAssignedEndpointAsync(
            endpoint,
            port,
            TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeFalse();
    }

    [Fact]
    public void TierThreeNamedHttpEndpointShouldRejectANonHttpRuntimeUri()
    {
        const int selectedPort = 43123;
        ResourceEvent resourceEvent = CreateResourceEvent(
            EventStoreResourceName,
            KnownResourceStates.Running,
            new Uri($"https://127.0.0.1:{selectedPort}"));

        InvalidOperationException exception = Should.Throw<InvalidOperationException>(() =>
            GetExactAssignedHttpEndpoint(EventStoreResourceName, selectedPort, resourceEvent));
        exception.Message.ShouldContain("https://", Case.Sensitive);
    }

    [Fact]
    public async Task TierThreeFinalTcpSuccessShouldBeFollowedByACurrentSnapshotRevalidation()
    {
        const int selectedPort = 43123;
        Uri endpoint = new($"http://127.0.0.1:{selectedPort}");
        Queue<ResourceEvent> currentStates = new(
        [
            CreateResourceEvent(EventStoreResourceName, KnownResourceStates.Running, endpoint),
            CreateResourceEvent(EventStoreResourceName, KnownResourceStates.FailedToStart, endpoint),
        ]);
        int probeCalls = 0;

        _ = await Should.ThrowAsync<SelectedEndpointStartupException>(() =>
            RecheckSelectedResourceAsync(
                EventStoreResourceName,
                selectedPort,
                currentStates.Dequeue,
                (_, _, _) =>
                {
                    probeCalls++;
                    return Task.FromResult(result: true);
                },
                TestContext.Current.CancellationToken)).ConfigureAwait(true);

        probeCalls.ShouldBe(1);
        currentStates.ShouldBeEmpty("The final state must be reacquired immediately after the successful TCP probe.");
    }

    [Fact]
    public async Task TierThreeTerminalLogWatcherShouldReturnOnEvidenceWhileTheStreamRemainsOpen()
    {
        const int selectedPort = 43123;
        TaskCompletionSource streamEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource publishFinalLine = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SelectedResourceLogWatcher watcher = await SelectedResourceLogWatcher.StartAsync(
            DelayedTerminalLogBatchesAsync(
                streamEntered,
                publishFinalLine,
                selectedPort,
                TestContext.Current.CancellationToken),
            selectedPort,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            streamEntered.Task.IsCompletedSuccessfully.ShouldBeTrue("The exact-resource watch must be active before readiness begins.");
            publishFinalLine.TrySetResult();
            Stopwatch stopwatch = Stopwatch.StartNew();
            bool hasEvidence = await watcher
                .WaitForEvidenceOrCompletionAsync(TestContext.Current.CancellationToken)
                .ConfigureAwait(true);
            stopwatch.Stop();

            hasEvidence.ShouldBeTrue();
            watcher.HasCorrelatedBindEvidence.ShouldBeTrue();
            stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));
        }
        finally
        {
            await watcher.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TierThreeTerminalLogWatcherShouldPreserveAStreamFaultCapturedAfterEvidence()
    {
        const int selectedPort = 43123;
        InvalidOperationException streamFailure = new("The exact-resource log stream failed after evidence.");
        TaskCompletionSource faultReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SelectedResourceLogWatcher watcher = await SelectedResourceLogWatcher.StartAsync(
            EvidenceThenFaultLogBatchesAsync(
                selectedPort,
                streamFailure,
                faultReached,
                TestContext.Current.CancellationToken),
            selectedPort,
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        (await watcher
            .WaitForEvidenceOrCompletionAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true)).ShouldBeTrue();
        await faultReached.Task.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => watcher.DisposeAsync().AsTask()).ConfigureAwait(true);

        thrown.ShouldBeSameAs(streamFailure);
        watcher.HasCorrelatedBindEvidence.ShouldBeTrue();
    }

    [Theory]
    [InlineData("listen tcp 0.0.0.0:43123: address already in use", true)]
    [InlineData("listen tcp 0.0.0.0:43124: address already in use", false)]
    [InlineData("listen tcp: address already in use", false)]
    [InlineData("Port 43123: An attempt was made to access a socket in a way forbidden by its access permissions", true)]
    public void TierThreeTerminalLogCorrelationShouldRequireBindAndExactPortOnOneLine(
        string line,
        bool expected)
        => TopologyFailureCorrelation.IsCorrelatedLogLine(line, 43123).ShouldBe(expected);

    [Fact]
    public async Task TierThreeStartupCancellationShouldNeverRetry()
    {
        OperationCanceledException cancellation = new("Port 43123 failed with EADDRINUSE during cancellation.");
        int attempts = 0;
        int classificationCalls = 0;
        int disposals = 0;

        _ = await Should.ThrowAsync<OperationCanceledException>(() =>
            TopologyStartupOrchestrator.StartAsync(
                (_, _) => Task.FromResult(++attempts),
                (_, _) => throw cancellation,
                (_, _) => Task.CompletedTask,
                (_, _) =>
                {
                    classificationCalls++;
                    return true;
                },
                _ =>
                {
                    disposals++;
                    return ValueTask.CompletedTask;
                },
                TestContext.Current.CancellationToken)).ConfigureAwait(true);

        attempts.ShouldBe(1);
        classificationCalls.ShouldBe(0);
        disposals.ShouldBe(1);
        TopologyFailureCorrelation.IsSelectedAddressInUse(
            cancellation,
            new Dictionary<string, int> { [EventStoreResourceName] = 43123 }).ShouldBeFalse();
    }

    [Theory]
    [InlineData("before-classification", 0)]
    [InlineData("during-classification", 1)]
    [InlineData("during-cleanup", 1)]
    public async Task TierThreeCallerCancellationAtAnyRetryBoundaryShouldPreventASecondAttempt(
        string cancellationStage,
        int expectedClassificationCalls)
    {
        using CancellationTokenSource cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        InvalidOperationException original = new("The first attempt failed with otherwise retryable evidence.");
        int attempts = 0;
        int classificationCalls = 0;
        int disposals = 0;

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() =>
            TopologyStartupOrchestrator.StartAsync(
                (_, _) => Task.FromResult(++attempts),
                (_, _) => Task.CompletedTask,
                (_, _) =>
                {
                    if (string.Equals(cancellationStage, "before-classification", StringComparison.Ordinal))
                    {
                        cancellationSource.Cancel();
                    }

                    throw original;
                },
                (_, _) =>
                {
                    classificationCalls++;
                    if (string.Equals(cancellationStage, "during-classification", StringComparison.Ordinal))
                    {
                        cancellationSource.Cancel();
                    }

                    return true;
                },
                _ =>
                {
                    disposals++;
                    if (string.Equals(cancellationStage, "during-cleanup", StringComparison.Ordinal))
                    {
                        cancellationSource.Cancel();
                    }

                    return ValueTask.CompletedTask;
                },
                cancellationSource.Token)).ConfigureAwait(true);

        thrown.ShouldBeSameAs(original);
        attempts.ShouldBe(1);
        classificationCalls.ShouldBe(expectedClassificationCalls);
        disposals.ShouldBe(1);
    }

    [Fact]
    public async Task TierThreeSecondAttemptCreationFailureShouldRetainTheFirstCorrelatedFailure()
    {
        InvalidOperationException first = new("First correlated startup failure.");
        InvalidOperationException second = new("Second attempt creation failed.");
        int disposals = 0;

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() =>
            TopologyStartupOrchestrator.StartAsync(
                (attemptNumber, _) => attemptNumber == 1
                    ? Task.FromResult(attemptNumber)
                    : Task.FromException<int>(second),
                static (_, _) => Task.CompletedTask,
                (_, _) => throw first,
                (_, exception) => ReferenceEquals(exception, first),
                _ =>
                {
                    disposals++;
                    return ValueTask.CompletedTask;
                },
                TestContext.Current.CancellationToken)).ConfigureAwait(true);

        thrown.ShouldBeSameAs(second);
        thrown.Data["TopologyFirstAttemptException"].ShouldBeSameAs(first);
        disposals.ShouldBe(1);
    }

    [Fact]
    public async Task TierThreeSecondAttemptStartFailureShouldRetainTheFirstCorrelatedFailureAndDisposeBothAttempts()
    {
        InvalidOperationException first = new("First correlated startup failure.");
        InvalidOperationException second = new("Second attempt start failed.");
        List<int> disposals = [];

        InvalidOperationException thrown = await Should.ThrowAsync<InvalidOperationException>(() =>
            TopologyStartupOrchestrator.StartAsync(
                static (attemptNumber, _) => Task.FromResult(attemptNumber),
                (attemptNumber, _) => attemptNumber == 2 ? throw second : Task.CompletedTask,
                (attemptNumber, _) => attemptNumber == 1 ? throw first : Task.CompletedTask,
                (_, exception) => ReferenceEquals(exception, first),
                attemptNumber =>
                {
                    disposals.Add(attemptNumber);
                    return ValueTask.CompletedTask;
                },
                TestContext.Current.CancellationToken)).ConfigureAwait(true);

        thrown.ShouldBeSameAs(second);
        thrown.Data["TopologyFirstAttemptException"].ShouldBeSameAs(first);
        disposals.ShouldBe([1, 2], ignoreOrder: false);
    }

    private static IReadOnlyDictionary<string, int> FourSelectedPorts()
        => new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [EventStoreResourceName] = 43121,
            [TenantsResourceName] = 43122,
            [ChatBotResourceName] = 43123,
            ["eventstore-admin"] = 43124,
        };

    private static void AssertWildcardPortIsHeld(int port)
    {
        SocketException collision = Should.Throw<SocketException>(() =>
        {
            using TcpListener competingListener = WildcardTcpListener.Start(port);
        });
        WildcardTcpListener.IsExclusiveBindCollision(collision.SocketErrorCode, OperatingSystem.IsWindows())
            .ShouldBeTrue();
    }

    private static ResourceEvent CreateResourceEvent(
        string resourceName,
        string state,
        Uri endpoint)
        => new(
            new ProjectResource(resourceName),
            resourceName,
            new CustomResourceSnapshot
            {
                ResourceType = "project",
                Properties = [],
                State = state,
                Urls = [new UrlSnapshot("http", endpoint.AbsoluteUri, IsInternal: false)],
            });

    private static async IAsyncEnumerable<IReadOnlyList<LogLine>> DelayedTerminalLogBatchesAsync(
        TaskCompletionSource streamEntered,
        TaskCompletionSource publishFinalLine,
        int selectedPort,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        streamEntered.TrySetResult();
        await publishFinalLine.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        yield return
        [
            new LogLine(
                1,
                $"listen tcp 0.0.0.0:{selectedPort}: address already in use",
                IsErrorMessage: true),
        ];

        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
    }

    private static async IAsyncEnumerable<IReadOnlyList<LogLine>> EvidenceThenFaultLogBatchesAsync(
        int selectedPort,
        InvalidOperationException streamFailure,
        TaskCompletionSource faultReached,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        yield return
        [
            new LogLine(
                1,
                $"listen tcp 0.0.0.0:{selectedPort}: address already in use",
                IsErrorMessage: true),
        ];

        faultReached.TrySetResult();
        throw streamFailure;
    }

    internal async Task<DistributedApplication> StartTestingApplicationAsync(
        CancellationToken cancellationToken,
        Action<IDistributedApplicationTestingBuilder>? configureBuilder = null)
    {
        TopologyStartupAttempt attempt = await TopologyStartupOrchestrator.StartAsync(
            (attemptNumber, token) => CreateTopologyStartupAttemptAsync(attemptNumber, configureBuilder, token),
            StartTopologyAttemptAsync,
            ValidateTopologyAttemptAsync,
            static (currentAttempt, exception) => TopologyFailureCorrelation.IsSelectedAddressInUse(
                exception,
                currentAttempt.SelectedPorts),
            static currentAttempt => currentAttempt.DisposeAsync(),
            cancellationToken).ConfigureAwait(true);

        return attempt.Application;
    }

    internal static Task<DistributedApplication> StartTestingApplicationAsync(
        ITestOutputHelper output,
        CancellationToken cancellationToken,
        Action<IDistributedApplicationTestingBuilder>? configureBuilder = null)
        => new TrivialGovernedCommandAspireE2eTests(output)
            .StartTestingApplicationAsync(cancellationToken, configureBuilder);

    private static async Task<TopologyStartupAttempt> CreateTopologyStartupAttemptAsync(
        int attemptNumber,
        Action<IDistributedApplicationTestingBuilder>? configureBuilder,
        CancellationToken cancellationToken)
    {
        LiveCatalogFixture catalogFixture = await LiveCatalogFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
        IDistributedApplicationTestingBuilder? builder = null;
        PortReservationSet? reservations = null;
        MemoriesProbeCommandGateway? memoriesGateway = null;
        DistributedApplication? application = null;
        try
        {
            string[] arguments =
            [
                LiveRecoveryMailboxSecretArg,
                "--environment=Development",
                "--Dapr:RedisHost=" + catalogFixture.RedisHost,
                "--EnableKeycloak=true",
                "--KeycloakPersistent=false",
                "--DevelopmentRouteCatalog:PrepareOwners=true",
            ];
            builder = await DistributedApplicationTestingBuilder
                .CreateAsync<global::Projects.Hexalith_ChatBot_AppHost>(arguments, cancellationToken)
                .ConfigureAwait(false);
            IReadOnlyList<ReservedEndpoint> selected = GetIsolatedDaprHttpEndpoints(builder);
            IReadOnlySet<int> unselectedConcretePorts = GetUnselectedConcreteEndpointPorts(builder, selected);
            reservations = PortReservationSet.Reserve(IsolatedDaprHttpResourceNames.Length, unselectedConcretePorts);
            memoriesGateway = await MemoriesProbeCommandGateway.StartAsync(cancellationToken).ConfigureAwait(false);
            memoriesGateway.Configure(builder);
            builder.Services.AddSingleton<MemoriesProbeCommandGateway>(_ => memoriesGateway);
            ConfigureReservedDaprHttpEndpoints(builder, reservations.Ports);
            ConfigureAcceptanceM2SweepCadence(builder);
            ConfigureAcceptanceMemoriesProbeIdentity(builder);
            await catalogFixture.ConfigureAsync(builder, cancellationToken).ConfigureAwait(false);
            ValidateCanonicalDaprResourceModel(builder);
            configureBuilder?.Invoke(builder);
            IReadOnlyDictionary<string, int> selectedPorts = selected
                .Select((endpoint, index) => new KeyValuePair<string, int>(endpoint.Resource.Name, reservations.Ports[index]))
                .ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal);
            application = await builder.BuildAsync(cancellationToken).ConfigureAwait(false);
            // Resolve owned fixtures before Start creates native controllers, so host disposal stops those
            // controllers before retaining catalog custody and removing the backend.
            _ = application.Services.GetRequiredService<LiveCatalogFixture>();
            _ = application.Services.GetRequiredService<MemoriesProbeCommandGateway>();
            return new TopologyStartupAttempt(application, reservations, selectedPorts);
        }
        catch (Exception startupFailure)
        {
            List<Exception> failures = [startupFailure];
            async Task CleanupAsync(Func<Task> cleanup)
            {
                try { await cleanup().ConfigureAwait(false); }
                catch (Exception cleanupFailure) { failures.Add(cleanupFailure); }
            }
            if (application is not null) await CleanupAsync(() => application.DisposeAsync().AsTask()).ConfigureAwait(false);
            else if (builder is not null) await CleanupAsync(() => builder.DisposeAsync().AsTask()).ConfigureAwait(false);
            reservations?.Dispose();
            if (memoriesGateway is not null) await CleanupAsync(() => memoriesGateway.DisposeAsync().AsTask()).ConfigureAwait(false);
            await CleanupAsync(() => catalogFixture.DisposeAsync().AsTask()).ConfigureAwait(false);
            if (failures.Count > 1) throw new AggregateException("Owned topology preparation and cleanup failed.", failures);
            throw;
        }
    }

    private static async Task StartTopologyAttemptAsync(
        TopologyStartupAttempt attempt,
        CancellationToken cancellationToken)
    {
        attempt.Reservations.Release();
        await attempt.Application.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ValidateTopologyAttemptAsync(
        TopologyStartupAttempt attempt,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadlineSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadlineSource.CancelAfter(SelectedResourceValidationTimeout);
        Dictionary<string, SelectedResourceLogWatcher> logWatchers = new(StringComparer.Ordinal);
        Exception? validationFailure = null;
        try
        {
            ResourceLoggerService resourceLogger = attempt.Application.Services.GetRequiredService<ResourceLoggerService>();
            foreach ((string resourceName, int expectedPort) in attempt.SelectedPorts)
            {
                SelectedResourceLogWatcher watcher = await SelectedResourceLogWatcher.StartAsync(
                    resourceLogger.WatchAsync(resourceName),
                    expectedPort,
                    deadlineSource.Token).ConfigureAwait(false);
                logWatchers.Add(resourceName, watcher);
            }

            await TopologyReadinessCoordinator.ValidateAsync(
                attempt.SelectedPorts,
                (resourceName, expectedPort, token) => WaitForSelectedResourceReadyAsync(
                    attempt.Application,
                    resourceName,
                    expectedPort,
                    token),
                (resourceName, expectedPort, token) => RecheckSelectedResourceAsync(
                    attempt.Application,
                    resourceName,
                    expectedPort,
                    token),
                deadlineSource.Token).ConfigureAwait(false);

            _output.WriteLine(
                "ASPIRE_RESERVED_HTTP_PORT_EVIDENCE {0}",
                JsonSerializer.Serialize(attempt.SelectedPorts));
        }
        catch (Exception exception)
        {
            if (exception is SelectedEndpointStartupException selectedFailure
                && selectedFailure.IsTerminal
                && logWatchers.TryGetValue(selectedFailure.ResourceName, out SelectedResourceLogWatcher? watcher))
            {
                try
                {
                    bool hasCorrelatedBindEvidence = await watcher
                        .WaitForEvidenceOrCompletionAsync(deadlineSource.Token)
                        .ConfigureAwait(false);
                    selectedFailure.RecordCorrelatedBindEvidence(hasCorrelatedBindEvidence);
                }
                catch (Exception watcherException)
                {
                    selectedFailure.Data["TopologyLogEvidenceException"] = watcherException;
                }

            }

            validationFailure = exception;
        }

        Exception? watcherFailure = await DisposeLogWatchersAsync(logWatchers.Values).ConfigureAwait(false);
        if (watcherFailure is not null)
        {
            if (validationFailure is null)
            {
                validationFailure = watcherFailure;
            }
            else
            {
                validationFailure.Data["TopologyLogWatcherException"] = watcherFailure;
            }
        }

        if (validationFailure is not null)
        {
            ExceptionDispatchInfo.Capture(validationFailure).Throw();
        }

        await attempt.Application.Services.GetRequiredService<LiveCatalogFixture>()
            .ActivateWriterProtocolAsync(attempt.Application, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WaitForSelectedResourceReadyAsync(
        DistributedApplication application,
        string resourceName,
        int expectedPort,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource failureSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<ResourceEvent> failureTask = application.ResourceNotifications.WaitForResourceAsync(
            resourceName,
            IsSelectedResourceFailure,
            failureSource.Token);
        try
        {
            while (true)
            {
                ResourceEvent resourceEvent = await application.ResourceNotifications
                    .WaitForResourceAsync(
                        resourceName,
                        static current => IsSelectedResourceFailure(current) || HasPublishedRunningHttpEndpoint(current),
                        cancellationToken)
                    .ConfigureAwait(false);
                if (IsSelectedResourceFailure(resourceEvent))
                {
                    throw CreateSelectedResourceStateFailure(resourceName, expectedPort, resourceEvent);
                }

                Uri realizedEndpoint = GetExactAssignedHttpEndpoint(resourceName, expectedPort, resourceEvent);
                Task<bool> probeTask = CanConnectToAssignedEndpointAsync(
                    realizedEndpoint,
                    expectedPort,
                    cancellationToken);
                Task completed = await Task.WhenAny(failureTask, probeTask).ConfigureAwait(false);
                if (ReferenceEquals(completed, failureTask))
                {
                    ResourceEvent failureEvent = await failureTask.ConfigureAwait(false);
                    throw CreateSelectedResourceStateFailure(resourceName, expectedPort, failureEvent);
                }

                if (await probeTask.ConfigureAwait(false))
                {
                    return;
                }

                Task retryDelay = Task.Delay(PollInterval, cancellationToken);
                completed = await Task.WhenAny(failureTask, retryDelay).ConfigureAwait(false);
                if (ReferenceEquals(completed, failureTask))
                {
                    ResourceEvent failureEvent = await failureTask.ConfigureAwait(false);
                    throw CreateSelectedResourceStateFailure(resourceName, expectedPort, failureEvent);
                }

                await retryDelay.ConfigureAwait(false);
            }
        }
        finally
        {
            await failureSource.CancelAsync().ConfigureAwait(false);
            try
            {
                await failureTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (failureSource.IsCancellationRequested)
            {
                // The resource became ready or sibling validation ended, so its failure observer is no longer needed.
            }
            catch (Exception)
            {
                // A completed observer failure has already won a readiness race and been surfaced above.
            }
        }
    }

    private static async Task RecheckSelectedResourceAsync(
        DistributedApplication application,
        string resourceName,
        int expectedPort,
        CancellationToken cancellationToken)
        => await RecheckSelectedResourceAsync(
            resourceName,
            expectedPort,
            () => GetCurrentSelectedResource(application, resourceName),
            CanConnectToAssignedEndpointAsync,
            cancellationToken).ConfigureAwait(false);

    private static async Task RecheckSelectedResourceAsync(
        string resourceName,
        int expectedPort,
        Func<ResourceEvent> getCurrentResource,
        Func<Uri, int, CancellationToken, Task<bool>> canConnectAsync,
        CancellationToken cancellationToken)
    {
        ResourceEvent resourceEvent = getCurrentResource();
        Uri realizedEndpoint = ValidateSelectedResourceSnapshot(resourceName, expectedPort, resourceEvent);
        if (!await canConnectAsync(
            realizedEndpoint,
            expectedPort,
            cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException(
                $"Selected resource '{resourceName}/http' stopped accepting TCP connections on assigned port {expectedPort} "
                + "during final readiness recheck.");
        }

        _ = ValidateSelectedResourceSnapshot(resourceName, expectedPort, getCurrentResource());
    }

    private static bool HasPublishedRunningHttpEndpoint(ResourceEvent resourceEvent)
        => string.Equals(resourceEvent.Snapshot.State?.Text, KnownResourceStates.Running, StringComparison.Ordinal)
            && resourceEvent.Snapshot.HealthStatus is null or HealthStatus.Healthy
            && resourceEvent.Snapshot.Urls.Any(
                static url => !url.IsInactive && string.Equals(url.Name, "http", StringComparison.Ordinal));

    private static Uri GetExactAssignedHttpEndpoint(
        string resourceName,
        int expectedPort,
        ResourceEvent resourceEvent)
    {
        if (!string.Equals(resourceEvent.Snapshot.State?.Text, KnownResourceStates.Running, StringComparison.Ordinal)
            || resourceEvent.Snapshot.HealthStatus is not (null or HealthStatus.Healthy))
        {
            throw new InvalidOperationException(
                $"Selected resource '{resourceName}' was not Running and healthy during readiness validation.");
        }

        UrlSnapshot[] activeHttpEndpoints = resourceEvent.Snapshot.Urls
            .Where(static url => !url.IsInactive && string.Equals(url.Name, "http", StringComparison.Ordinal))
            .ToArray();
        if (activeHttpEndpoints.Length != 1
            || !Uri.TryCreate(activeHttpEndpoints[0].Url, UriKind.Absolute, out Uri? realizedEndpoint)
            || !string.Equals(realizedEndpoint.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
            || realizedEndpoint.Port != expectedPort)
        {
            string realized = string.Join(", ", activeHttpEndpoints.Select(static endpoint => endpoint.Url));
            throw new InvalidOperationException(
                $"Selected resource '{resourceName}/http' was assigned port {expectedPort}, but realized '{realized}'.");
        }

        return realizedEndpoint;
    }

    private static ResourceEvent GetCurrentSelectedResource(
        DistributedApplication application,
        string resourceName)
    {
        if (!application.ResourceNotifications.TryGetCurrentState(resourceName, out ResourceEvent? resourceEvent)
            || resourceEvent is null)
        {
            throw new InvalidOperationException(
                $"Selected resource '{resourceName}' had no current Aspire state during final readiness recheck.");
        }

        return resourceEvent;
    }

    private static Uri ValidateSelectedResourceSnapshot(
        string resourceName,
        int expectedPort,
        ResourceEvent resourceEvent)
    {
        if (IsSelectedResourceFailure(resourceEvent))
        {
            throw CreateSelectedResourceStateFailure(resourceName, expectedPort, resourceEvent);
        }

        return GetExactAssignedHttpEndpoint(resourceName, expectedPort, resourceEvent);
    }

    private static async Task<bool> CanConnectToAssignedEndpointAsync(
        Uri endpoint,
        int expectedPort,
        CancellationToken cancellationToken)
    {
        if (endpoint.Port != expectedPort)
        {
            return false;
        }

        using CancellationTokenSource probeSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeSource.CancelAfter(PollInterval);
        using TcpClient client = new();
        try
        {
            await client.ConnectAsync(endpoint.DnsSafeHost, endpoint.Port, probeSource.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static bool IsTerminal(ResourceEvent resourceEvent)
        => resourceEvent.Snapshot.State?.Text is string state
            && KnownResourceStates.TerminalStates.Contains(state, StringComparer.Ordinal);

    private static bool IsSelectedResourceFailure(ResourceEvent resourceEvent)
        => IsTerminal(resourceEvent)
            || string.Equals(
                resourceEvent.Snapshot.State?.Text,
                KnownResourceStates.RuntimeUnhealthy,
                StringComparison.Ordinal)
            || resourceEvent.Snapshot.HealthStatus == HealthStatus.Unhealthy;

    private static SelectedEndpointStartupException CreateSelectedResourceStateFailure(
        string resourceName,
        int expectedPort,
        ResourceEvent resourceEvent)
        => new(
            resourceName,
            expectedPort,
            resourceEvent.Snapshot.State?.Text,
            resourceEvent.Snapshot.HealthStatus?.ToString(),
            IsTerminal(resourceEvent));

    private static async Task<Exception?> DisposeLogWatchersAsync(
        IEnumerable<SelectedResourceLogWatcher> watchers)
    {
        Task[] shutdownTasks = watchers.Select(static watcher => watcher.DisposeAsync().AsTask()).ToArray();
        List<Exception> failures = [];
        foreach (Task shutdownTask in shutdownTasks)
        {
            try
            {
                await shutdownTask.ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        return failures.Count switch
        {
            0 => null,
            1 => failures[0],
            _ => new AggregateException(failures),
        };
    }

    /// <summary>
    /// Shortens the M2 sweep cadence for the acceptance topology only.
    /// </summary>
    /// <remarks>
    /// The production cadence is nightly, which is correct for a long-lived deployment and useless for a topology that
    /// lives for minutes: the first sweep fires at startup against empty stores, commits its partition, and never runs
    /// again inside the test. Overriding here rather than in <c>AppHost/Program.cs</c> keeps the shipped default
    /// nightly — changing the AppHost would change real deployments, since Aspire generates deployment manifests from
    /// it. The values satisfy the runtime's own cross-field validation (retry &lt; cadence, timeout ≤ cadence), so a
    /// bad choice here fails fast at startup instead of silently disabling the gate.
    /// </remarks>
    private static void ConfigureAcceptanceM2SweepCadence(IDistributedApplicationTestingBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        IResource chatBot = builder.Resources.Single(resource =>
            string.Equals(resource.Name, ChatBotResourceName, StringComparison.Ordinal));

        // Appended last, so it wins over the AppHost's own environment callbacks.
        chatBot.Annotations.Add(new EnvironmentCallbackAnnotation(context =>
        {
            context.EnvironmentVariables["ChatBot__PeriodicEnforcement__M2SweepCadence"] = "00:02:00";
            context.EnvironmentVariables["ChatBot__PeriodicEnforcement__M2SweepRetryAfter"] = "00:00:15";
            context.EnvironmentVariables["ChatBot__PeriodicEnforcement__M2SweepTimeout"] = "00:01:00";
            context.EnvironmentVariables["ChatBot__PeriodicEnforcement__MissedCadenceAlertAfter"] = "00:01:00";
        }));
    }

    private static void ConfigureAcceptanceMemoriesProbeIdentity(IDistributedApplicationTestingBuilder builder)
    {
        IResource memories = builder.Resources.Single(resource => resource.Name == MemoriesResourceName);
        memories.Annotations.Add(new EnvironmentCallbackAnnotation(context =>
        {
            // The public probe JWT is symmetric. Leave Authentication:WorkloadJwtBearer on the AppHost
            // Development HMAC contract so Memories can Sign() bound EventStore assertions. Do not clear
            // APP_API_TOKEN: the generated app-channel token is the sidecar-to-app gate, not a JWT substitute.
            context.EnvironmentVariables["Authentication__JwtBearer__Authority"] = string.Empty;
            context.EnvironmentVariables["Authentication__JwtBearer__Issuer"] = MemoriesProbeIssuer;
            context.EnvironmentVariables["Authentication__JwtBearer__Audience"] = MemoriesProbeAudience;
            context.EnvironmentVariables["Authentication__JwtBearer__SigningKey"] = MemoriesProbeSigningKey;
            context.EnvironmentVariables["Authentication__JwtBearer__RequireHttpsMetadata"] = "false";
            context.EnvironmentVariables["Authentication__JwtBearer__ValidAlgorithms__0"] = "HS256";
        }));
        // Live topology uses Keycloak owner client credentials. Overlaying ChatBot__Memories__ApiToken
        // mixes a static token with OwnerAuthentication and ChatBot refuses to start.
    }

    private static string CreateMemoriesProbeServiceToken()
    {
        static string Encode(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        long issuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string header = Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
        string payload = Encode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = MemoriesProbeIssuer,
            aud = MemoriesProbeAudience,
            sub = "chatbot-local-isolation-probe",
            // Both owners normalize the first source claim. A space-delimited scalar preserves both tenants
            // through JWT validation; a JSON claim array is expanded into multiple claims before normalization.
            tenants = string.Join(' ', MemoriesProbeCommandGateway.ProvisionedTenants),
            iat = issuedAt,
            nbf = issuedAt,
            exp = issuedAt + 3600,
        }));
        string unsignedToken = $"{header}.{payload}";
        byte[] signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(MemoriesProbeSigningKey), Encoding.UTF8.GetBytes(unsignedToken));
        return $"{unsignedToken}.{Encode(signature)}";
    }

    private static async Task<string> ResolveMemoriesAppChannelTokenAsync(
        DistributedApplication app,
        CancellationToken cancellationToken)
    {
        DistributedApplicationModel model = app.Services.GetRequiredService<DistributedApplicationModel>();
        IResource memories = model.Resources.Single(resource => resource.Name == MemoriesResourceName);
        Dictionary<string, object> environment = new(StringComparer.Ordinal);
        EnvironmentCallbackContext context = new(
            new DistributedApplicationExecutionContext(DistributedApplicationOperation.Run),
            memories,
            environment,
            cancellationToken);
        foreach (EnvironmentCallbackAnnotation annotation in memories.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await annotation.Callback(context).ConfigureAwait(true);
        }

        environment.TryGetValue("APP_API_TOKEN", out object? value).ShouldBeTrue(
            "Memories must expose the generated app-channel token.");
        string? token = value switch
        {
            string text => text,
            IValueProvider provider => await provider.GetValueAsync(cancellationToken).ConfigureAwait(true),
            _ => value?.ToString(),
        };
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("Memories APP_API_TOKEN resolved empty.");
        }

        return token;
    }

    private async Task ProvisionMemoriesProbeTenantsAsync(DistributedApplication app, CancellationToken cancellationToken)
    {
        MemoriesProbeCommandGateway gateway = app.Services.GetRequiredService<MemoriesProbeCommandGateway>();
        await gateway.ConnectAsync(app, cancellationToken).ConfigureAwait(true);
        using HttpClient client = app.CreateHttpClient(MemoriesResourceName, "http");
        client.Timeout = TimeSpan.FromSeconds(30);
        // Direct HTTP to Memories does not pass through its sidecar. After the AppHost bound APP_API_TOKEN,
        // the app-channel middleware 401s before JWT tenant authorization. Present the generated token so
        // missing JWT stays Unauthorized and an authenticated outside-tenant call can fail closed Forbidden.
        string appChannelToken = await ResolveMemoriesAppChannelTokenAsync(app, cancellationToken).ConfigureAwait(true);
        client.DefaultRequestHeaders.Remove("dapr-api-token");
        client.DefaultRequestHeaders.TryAddWithoutValidation("dapr-api-token", appChannelToken).ShouldBeTrue(
            "The Memories isolation probe must present the app-channel token.");
        await WaitForListenerAsync(client, cancellationToken).ConfigureAwait(true);
        using (HttpResponseMessage unauthenticated = await client.GetAsync(
            "/api/v1/tenants/tenant-alpha", cancellationToken).ConfigureAwait(true))
        {
            unauthenticated.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateMemoriesProbeServiceToken());
        using (HttpResponseMessage forbidden = await client.GetAsync(
            "/api/v1/tenants/tenant-outside-probe", cancellationToken).ConfigureAwait(true))
        {
            forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        DistributedApplicationModel model = app.Services.GetRequiredService<DistributedApplicationModel>();
        string workflowResource = model.Resources.Any(resource => resource.Name == "memories-dapr-cli")
            ? "memories-dapr-cli" : "memories-dapr";
        using HttpClient workflowClient = new()
        {
            BaseAddress = app.GetEndpoint(workflowResource, "http"),
            Timeout = TimeSpan.FromSeconds(5),
        };

        foreach (string tenant in MemoriesProbeCommandGateway.ProvisionedTenants)
        {
            // Use the owner's supported provisioning workflow. A raw Redis registry seed would conceal the
            // same owner guard that correctly rejected the previous incomplete isolation probe.
            using HttpResponseMessage submitted = await client.PostAsJsonAsync(
                "/api/v1/tenants",
                new { tenantId = tenant, displayName = tenant, vectorDimensions = 3 },
                cancellationToken).ConfigureAwait(true);
            submitted.StatusCode.ShouldBe(HttpStatusCode.Accepted, "The Memories owner must accept the fixture provisioning workflow.");
            using JsonDocument submittedBody = JsonDocument.Parse(
                await submitted.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(true));
            string workflowInstanceId = submittedBody.RootElement.GetProperty("workflowInstanceId").GetString()!;
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(StartupTimeout);
            int lastGatewayStatus = -1;
            try
            {
                while (true)
                {
                    if (lastGatewayStatus != gateway.LastStatusCode)
                    {
                        lastGatewayStatus = gateway.LastStatusCode;
                        _output.WriteLine("MEMORIES_OWNER_GATEWAY_STATUS_EVIDENCE {0}", JsonSerializer.Serialize(new
                        {
                            statusCode = lastGatewayStatus,
                            acceptedCommands = gateway.AcceptedCommands,
                            domain = gateway.LastRequestDomain,
                            commandType = gateway.LastRequestType,
                        }));
                    }

                    using HttpResponseMessage response = await client.GetAsync($"/api/v1/tenants/{tenant}", deadline.Token).ConfigureAwait(true);
                    if (response.IsSuccessStatusCode)
                    {
                        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(true));
                        string? status = body.RootElement.GetProperty("status").GetString();
                        status.ShouldNotBe("failed", "The owner provisioning workflow failed.");
                        status.ShouldNotBe("compensationFailed", "The owner provisioning workflow could not compensate.");
                        if (status == "active")
                        {
                            _output.WriteLine("MEMORIES_PROBE_TENANT_EVIDENCE {0}", JsonSerializer.Serialize(new
                            {
                                tenant,
                                status,
                                ownerApiProvisioned = true,
                                unauthenticatedRejected = true,
                                outsideTenantRejected = true,
                            }));
                            break;
                        }
                    }
                    else
                    {
                        response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "Only owner registration in progress may be retried.");
                    }

                    await AssertMemoriesWorkflowCanCompleteAsync(workflowClient, workflowInstanceId, tenant, deadline.Token)
                        .ConfigureAwait(true);
                    await Task.Delay(PollInterval, deadline.Token).ConfigureAwait(true);
                }
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                await RecordEventStoreWorkloadDenialsAsync(app).ConfigureAwait(true);
                throw new TimeoutException($"Memories tenant provisioning for {tenant} did not reach active within {StartupTimeout}.");
            }
        }

        gateway.AcceptedCommands.ShouldBeGreaterThanOrEqualTo(4, "Both owner provisioning workflows must accept real EventStore registration and activation commands.");
        gateway.ReplayedCommands.ShouldBeGreaterThanOrEqualTo(2, "Both activation commands must reconstruct the owner's persisted registration state using SDK replay and owner Apply methods.");
        await gateway.AssertPersistedOwnerCommandsAsync(cancellationToken).ConfigureAwait(true);
        _output.WriteLine("MEMORIES_OWNER_GATEWAY_EVIDENCE {0}", JsonSerializer.Serialize(new
        {
            acceptedCommands = gateway.AcceptedCommands,
            realEventStoreForwarding = true,
            outsideTenantDenied = true,
            outsideDomainDenied = true,
            internalCallerTrustExpanded = false,
            sdkOwnerStateReplayCommands = gateway.ReplayedCommands,
            persistedOwnerCommands = gateway.PersistedCommands,
            ownerModuleSha256 = gateway.OwnerModuleSha256,
            ownerModulePath = gateway.OwnerModulePath,
            ownerModuleVersion = gateway.OwnerModuleVersion,
            ownerLibraryVersion = gateway.OwnerLibraryVersion,
            serverAssemblyPath = gateway.ServerAssemblyPath,
        }));
    }

    private static async Task AssertMemoriesWorkflowCanCompleteAsync(
        HttpClient workflowClient, string workflowInstanceId, string tenant, CancellationToken cancellationToken)
    {
        HttpResponseMessage result;
        try
        {
            result = await workflowClient.GetAsync(
                $"/v1.0-beta1/workflows/dapr/{Uri.EscapeDataString(workflowInstanceId)}", cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return;
        }

        using HttpResponseMessage response = result;
        if (!response.IsSuccessStatusCode)
        {
            return;
        }

        using JsonDocument workflow = JsonDocument.Parse(
            await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false));
        string? status = workflow.RootElement.GetProperty("runtimeStatus").GetString();
        if (status is "FAILED" or "TERMINATED")
        {
            bool missingCredentials = workflow.RootElement.TryGetProperty("properties", out JsonElement properties)
                && properties.ValueKind == JsonValueKind.Object
                && properties.TryGetProperty("dapr.workflow.failure.error_message", out JsonElement error)
                && error.ValueKind == JsonValueKind.String
                && error.GetString()?.Contains("EventStore workload credentials are unavailable.", StringComparison.Ordinal) == true;
            string cause = missingCredentials ? " EventStore workload credentials are unavailable." : string.Empty;
            throw new InvalidOperationException($"Memories tenant provisioning for {tenant} ended in workflow state {status}.{cause}");
        }
    }

    private async Task RecordEventStoreWorkloadDenialsAsync(DistributedApplication app)
    {
        List<string> reasons = [];
        try
        {
            using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(3));
            ResourceLoggerService logger = app.Services.GetRequiredService<ResourceLoggerService>();
            DistributedApplicationModel model = app.Services.GetRequiredService<DistributedApplicationModel>();
            IResource resource = model.Resources.Single(item => item.Name == EventStoreResourceName);
            await foreach (IReadOnlyList<LogLine> batch in logger.GetAllAsync(resource).WithCancellation(deadline.Token))
            {
                foreach (LogLine line in batch)
                {
                    if (!line.Content.Contains("SecurityEvent=InternalAuthenticationDenied", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Match reason = Regex.Match(line.Content, @"Reason=(?<value>[a-z0-9-]+)", RegexOptions.CultureInvariant);
                    if (reason.Success)
                    {
                        reasons.Add(reason.Groups["value"].Value);
                    }
                }

                if (reasons.Count >= 30)
                {
                    break;
                }
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            _output.WriteLine("MEMORIES_EVENTSTORE_AUTH_DIAGNOSTIC_ERROR {0}", exception.GetType().Name);
        }

        _output.WriteLine("MEMORIES_EVENTSTORE_AUTH_DENIAL_EVIDENCE {0}", JsonSerializer.Serialize(
            reasons.GroupBy(static reason => reason, StringComparer.Ordinal)
                .Select(static group => new { reason = group.Key, count = group.Count() })));
    }

    private static void ConfigureReservedDaprHttpEndpoints(
        IDistributedApplicationTestingBuilder builder,
        IReadOnlyList<int> ports)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(ports);
        if (ports.Count != IsolatedDaprHttpResourceNames.Length
            || ports.Any(static port => port is <= IPEndPoint.MinPort or > IPEndPoint.MaxPort)
            || ports.Distinct().Count() != ports.Count)
        {
            throw new ArgumentException(
                $"Exactly {IsolatedDaprHttpResourceNames.Length} distinct valid reserved ports are required.",
                nameof(ports));
        }

        IReadOnlyList<ReservedEndpoint> endpoints = GetIsolatedDaprHttpEndpoints(builder);
        IReadOnlySet<int> unselectedConcretePorts = GetUnselectedConcreteEndpointPorts(builder, endpoints);
        int[] overlaps = ports.Where(unselectedConcretePorts.Contains).Distinct().Order().ToArray();
        if (overlaps.Length > 0)
        {
            throw new InvalidOperationException(
                $"Selected reservations overlap concrete unselected endpoint ports: {string.Join(", ", overlaps)}.");
        }

        for (int index = 0; index < endpoints.Count; index++)
        {
            EndpointAnnotation endpoint = endpoints[index].Endpoint;
            endpoint.Port = ports[index];
            endpoint.TargetPort = ports[index];
        }
    }

    private static IReadOnlyList<ReservedEndpoint> GetIsolatedDaprHttpEndpoints(
        IDistributedApplicationTestingBuilder builder)
    {
        List<ReservedEndpoint> selected = [];
        foreach (string resourceName in IsolatedDaprHttpResourceNames)
        {
            ProjectResource[] resources = builder.Resources
                .OfType<ProjectResource>()
                .Where(resource => string.Equals(resource.Name, resourceName, StringComparison.Ordinal))
                .ToArray();
            if (resources.Length != 1)
            {
                throw new InvalidOperationException(
                    $"Expected exactly one project resource named '{resourceName}', but found {resources.Length}.");
            }

            ProjectResource resource = resources[0];
            int sidecarCount = resource.Annotations.OfType<DaprSidecarAnnotation>().Count();
            if (sidecarCount != 1)
            {
                throw new InvalidOperationException(
                    $"Expected project resource '{resourceName}' to have exactly one DAPR sidecar, but found {sidecarCount}.");
            }

            EndpointAnnotation[] endpoints = resource.Annotations
                .OfType<EndpointAnnotation>()
                .Where(static endpoint => string.Equals(endpoint.Name, "http", StringComparison.Ordinal))
                .ToArray();
            if (endpoints.Length != 1)
            {
                throw new InvalidOperationException(
                    $"Expected project resource '{resourceName}' to have exactly one 'http' endpoint, but found {endpoints.Length}.");
            }

            EndpointAnnotation endpoint = endpoints[0];
            if (endpoint.Protocol != ProtocolType.Tcp
                || !string.Equals(endpoint.UriScheme, "http", StringComparison.Ordinal)
                || endpoint.IsProxied)
            {
                throw new InvalidOperationException(
                    $"The isolated endpoint '{resourceName}/http' must remain a proxyless HTTP-over-TCP endpoint.");
            }

            selected.Add(new ReservedEndpoint(resource, endpoint));
        }

        return selected;
    }

    private static void ValidateCanonicalDaprResourceModel(IDistributedApplicationTestingBuilder builder)
    {
        foreach (string storeName in new[] { "memories-vectors", "memories-graphs" })
        {
            ContainerResource ownerStore = builder.Resources.OfType<ContainerResource>().Single(resource => resource.Name == storeName);
            ownerStore.Annotations.OfType<ContainerMountAnnotation>().ShouldBeEmpty(
                "The task-owned Memories backing stores must be fresh containers without persistent or shared storage mounts.");
        }

        string[] componentNames = builder.Resources
            .OfType<IDaprComponentResource>()
            .Select(static resource => resource.Name)
            .ToArray();
        foreach (string componentName in RequiredDaprComponentResources)
        {
            componentNames.Count(name => string.Equals(name, componentName, StringComparison.Ordinal)).ShouldBe(
                1,
                $"The runnable topology must contain exactly one canonical DAPR component '{componentName}'.");
        }

        foreach (string resourceName in RequiredDaprSidecarResources)
        {
            IResource resource = builder.Resources.Single(resource =>
                string.Equals(resource.Name, resourceName, StringComparison.Ordinal));
            resource.Annotations.OfType<DaprSidecarAnnotation>().Count().ShouldBe(
                1,
                $"The runnable topology must attach exactly one DAPR sidecar to '{resourceName}'.");
        }
    }

    private static IReadOnlySet<int> GetUnselectedConcreteEndpointPorts(
        IDistributedApplicationTestingBuilder builder,
        IReadOnlyList<ReservedEndpoint> selectedEndpoints)
    {
        HashSet<int> ports = [];
        foreach (IResource resource in builder.Resources)
        {
            foreach (EndpointAnnotation endpoint in resource.Annotations.OfType<EndpointAnnotation>())
            {
                if (selectedEndpoints.Any(selected => ReferenceEquals(selected.Endpoint, endpoint)))
                {
                    continue;
                }

                if (endpoint.Port is > 0)
                {
                    ports.Add(endpoint.Port.Value);
                }

                if (endpoint.TargetPort is > 0)
                {
                    ports.Add(endpoint.TargetPort.Value);
                }
            }
        }

        return ports;
    }

    private static EndpointSnapshot[] CaptureEndpointSnapshots(IDistributedApplicationTestingBuilder builder)
    {
        List<EndpointSnapshot> snapshots = [];
        foreach (IResource resource in builder.Resources.OrderBy(static resource => resource.Name, StringComparer.Ordinal))
        {
            EndpointAnnotation[] endpoints = resource.Annotations.OfType<EndpointAnnotation>().ToArray();
            for (int index = 0; index < endpoints.Length; index++)
            {
                snapshots.Add(SnapshotEndpoint(resource, endpoints[index], index));
            }
        }

        return snapshots.ToArray();
    }

    private static EndpointSnapshot SnapshotEndpoint(
        IResource resource,
        EndpointAnnotation endpoint,
        int endpointIndex = 0)
        => new(
            resource.Name,
            resource.GetType().FullName ?? resource.GetType().Name,
            endpointIndex,
            endpoint.Name,
            endpoint.Protocol.ToString(),
            endpoint.UriScheme,
            endpoint.Transport,
            endpoint.Port,
            endpoint.TargetPort,
            endpoint.IsExternal,
            endpoint.IsProxied,
            endpoint.IsExplicitlyProxied,
            endpoint.TargetHost,
            endpoint.TlsEnabled,
            endpoint.ExcludeReferenceEndpoint);

    private static bool IsReservedEndpoint(EndpointSnapshot snapshot)
        => IsolatedDaprHttpResourceNames.Contains(snapshot.ResourceName, StringComparer.Ordinal)
            && string.Equals(snapshot.EndpointName, "http", StringComparison.Ordinal);

    // The origin-free derived-record fields of a projected view (provenance/derivation/redaction/retention/
    // schema + source version), excluding the per-note id and per-run timestamps, rendered for cross-origin
    // equality.
    private static string DerivedRecordShape(JsonElement view, string origin)
    {
        return string.Join(
            "|",
            RequiredDerivedField(view, "schemaVersion", origin),
            RequiredDerivedField(view, "sourceProvenance", origin),
            RequiredDerivedField(view, "derivationKernelVersion", origin),
            RequiredDerivedField(view, "redactionState", origin),
            RequiredDerivedField(view, "retentionClass", origin),
            RequiredDerivedField(view, "sourceVersion", origin));
    }

    // A bare GetProperty on a missing field throws KeyNotFoundException naming neither the field nor where the view
    // came from — inside a required release gate. Name both. Only field NAMES are reported, never values, so the
    // diagnostic itself stays metadata-only.
    private static string RequiredDerivedField(JsonElement view, string propertyName, string origin)
        => view.TryGetProperty(propertyName, out JsonElement value)
            ? value.ToString()
            : throw new InvalidOperationException(
                $"The projected GovernedOperationView for origin '{origin}' is missing the required derived-record "
                + $"field '{propertyName}'. Present fields: "
                + string.Join(", ", view.EnumerateObject().Select(static property => property.Name)) + ".");

    internal async Task WaitForAndRecordRequiredTopologyAsync(DistributedApplication app, CancellationToken cancellationToken)
    {
        Dictionary<string, int> isolatedHttpPorts = new(StringComparer.Ordinal);
        Stopwatch readinessClock = Stopwatch.StartNew();
        int?[] observedHttpPorts = new int?[RequiredTopologyResources.Length];
        await TopologyReadinessCoordinator.RunConcurrentPhaseAsync(
            Enumerable.Range(0, RequiredTopologyResources.Length), ObserveResourceAsync, cancellationToken).ConfigureAwait(true);

        for (int index = 0; index < observedHttpPorts.Length; index++)
        {
            if (observedHttpPorts[index] is { } port)
            {
                isolatedHttpPorts.Add(RequiredTopologyResources[index], port);
            }
        }

        async Task ObserveResourceAsync(int index, CancellationToken token)
        {
            string resource = RequiredTopologyResources[index];
            ResourceEvent resourceEvent = await WaitForResourceHealthyWithinBudgetAsync(
                app,
                resource,
                readinessClock,
                token).ConfigureAwait(false);

            string[] endpoints = resourceEvent.Snapshot.Urls
                .Where(static url => !url.IsInactive)
                .Select(static url => $"{url.Name ?? "endpoint"}={url.Url}")
                .ToArray();
            _output.WriteLine(
                "ASPIRE_RESOURCE_EVIDENCE {0}",
                JsonSerializer.Serialize(new
                {
                    resource,
                    state = resourceEvent.Snapshot.State?.Text,
                    health = resourceEvent.Snapshot.HealthStatus?.ToString(),
                    endpoints,
                }));

            // The OBSERVED state text, for every required resource — not merely "the snapshot carried some state".
            // WaitForResourceHealthyAsync completes on HealthStatus == Healthy, and Aspire only computes a health
            // status for a resource whose state is Running, so Running is the contract this wait already implies;
            // asserting it turns the recorded evidence into a gate instead of a log line.
            resourceEvent.Snapshot.State.ShouldNotBeNull($"{resource} must expose its actual runtime state.");
            resourceEvent.Snapshot.State!.Text.ShouldBe(
                KnownResourceStates.Running,
                $"{resource} must be observed in the Running state, not merely report some state.");

            // Every required resource must have resolved at least one active endpoint. Previously gated to the
            // chatbot alone, leaving security, chatbot-ui and eventstore-admin-ui recorded but unasserted.
            endpoints.ShouldNotBeEmpty($"{resource} must expose at least one resolved, active runtime endpoint.");

            if (IsolatedDaprHttpResourceNames.Contains(resource, StringComparer.Ordinal))
            {
                var activeHttpEndpoints = resourceEvent.Snapshot.Urls
                    .Where(static url => !url.IsInactive && string.Equals(url.Name, "http", StringComparison.Ordinal))
                    .ToArray();
                activeHttpEndpoints.Length.ShouldBe(1, $"{resource} must expose exactly one active HTTP endpoint.");
                Uri.TryCreate(activeHttpEndpoints[0].Url, UriKind.Absolute, out Uri? endpointUri).ShouldBeTrue(
                    $"{resource}/http must expose an absolute runtime URI.");
                endpointUri.ShouldNotBeNull();
                endpointUri.Port.ShouldBeGreaterThan(0);
                observedHttpPorts[index] = endpointUri.Port;
            }
        }

        isolatedHttpPorts.Keys.ShouldBe(IsolatedDaprHttpResourceNames, ignoreOrder: true);
        isolatedHttpPorts.Values.Distinct().Count().ShouldBe(
            IsolatedDaprHttpResourceNames.Length,
            "Every selected sidecar-backed project must run on its own concrete HTTP port.");
        await ProvisionMemoriesProbeTenantsAsync(app, cancellationToken).ConfigureAwait(true);
        _output.WriteLine("ASPIRE_RESERVED_HTTP_PORT_EVIDENCE {0}", JsonSerializer.Serialize(isolatedHttpPorts));
        _output.WriteLine(
            "ASPIRE_DAPR_TOPOLOGY_EVIDENCE {0}",
            JsonSerializer.Serialize(new
            {
                components = RequiredDaprComponentResources,
                sidecars = RequiredDaprSidecarResources,
                liveProof = new[]
                {
                    "chatbot-state-read",
                    "eventstore-actor-command",
                    "redis-pubsub-projection",
                    "service-health",
                    "resolved-http-endpoints",
                },
            }));
    }

    internal static Task WaitForAndRecordRequiredTopologyAsync(
        ITestOutputHelper output,
        DistributedApplication app,
        CancellationToken cancellationToken)
        => new TrivialGovernedCommandAspireE2eTests(output)
            .WaitForAndRecordRequiredTopologyAsync(app, cancellationToken);

    /// <summary>
    /// Waits for one resource to report healthy, drawing from the SHARED <see cref="TopologyReadinessBudget"/>
    /// rather than being granted its own independent timeout.
    /// </summary>
    /// <remarks>
    /// Per-resource timeouts multiply: N slow resources cost N x timeout, which is how seven 5-minute waits came to
    /// exceed a 30-minute job budget. Passing the REMAINING budget makes the worst case the budget itself,
    /// regardless of how many resources are waited on, and fails with a message naming the resource that ran the
    /// clock out instead of letting the runner kill the job.
    /// </remarks>
    private static async Task<ResourceEvent> WaitForResourceHealthyWithinBudgetAsync(
        DistributedApplication app,
        string resource,
        Stopwatch budgetClock,
        CancellationToken cancellationToken)
    {
        TimeSpan remaining = TopologyReadinessBudget - budgetClock.Elapsed;
        if (remaining <= TimeSpan.Zero)
        {
            throw new TimeoutException(
                $"The shared {TopologyReadinessBudget} topology readiness budget expired before '{resource}' could be observed.");
        }

        try
        {
            return await app.ResourceNotifications
                .WaitForResourceHealthyAsync(resource, WaitBehavior.StopOnResourceUnavailable, cancellationToken)
                .WaitAsync(remaining, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException(
                $"'{resource}' did not report healthy within the remaining {remaining} of the shared "
                + $"{TopologyReadinessBudget} topology readiness budget.",
                exception);
        }
    }

    /// <summary>Waits for a resource set to report healthy under one shared budget, recording nothing.</summary>
    private static async Task WaitForResourcesHealthyWithinBudgetAsync(
        DistributedApplication app,
        IEnumerable<string> resources,
        CancellationToken cancellationToken)
    {
        Stopwatch readinessClock = Stopwatch.StartNew();
        await TopologyReadinessCoordinator.RunConcurrentPhaseAsync(resources, async (resource, token) =>
        {
            _ = await WaitForResourceHealthyWithinBudgetAsync(app, resource, readinessClock, token).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<HttpResponseMessage> SubmitUnauthenticatedGovernedNoteAsync(
        HttpClient client,
        string noteId,
        string commandId,
        string taskId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands")
        {
            Content = new StringContent(RecordGovernedNoteBody(noteId, commandId), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Correlation-Id", correlationId);
        request.Headers.Add("X-Hexalith-Task-Id", taskId);
        return await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static async Task AssertNoDurableStateWasCreatedAsync(
        HttpClient client,
        string accessToken,
        string noteId,
        string taskId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        // Forbidden, not "not OK". ShouldNotBe(OK) is satisfied by 500, 503 or a sidecar timeout, so the fail-closed
        // proof was greenest exactly when the read path was broken. The spine deliberately does not reveal resource
        // existence: ChatBotProblemDetailsFactory maps SafeNotFound to 403 (only AuthenticationDenied maps to 401),
        // so 403 is the read-path answer for a note that was never created — and it excludes the transport and
        // server-fault results that made the old assertion vacuous. WaitForChatBotDaprSidecarAsync already treats
        // Forbidden as proof of a live sidecar on the same surface.
        // Both reads must CONCLUDE at least once. A transient answer (503 while the spine is still starting, 429)
        // is retried inside the window rather than failing the gate: only the governed-operations route is warmed by
        // WaitForChatBotDaprSidecarAsync, so the operation-status route can still be cold here. OK is never
        // tolerated at any point — that is the durable state this probe exists to disprove — and the window cannot
        // end on transients alone, or the proof would pass without ever having been made.
        bool projectionProven = false;
        bool operationStatusProven = false;
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < ProjectionStabilityWindow)
        {
            using HttpResponseMessage view = await GetAuthorizedAsync(
                client,
                accessToken,
                $"/api/v1/governed-operations/{noteId}",
                correlationId,
                cancellationToken).ConfigureAwait(false);
            if (!IsTransientStatusCode(view.StatusCode))
            {
                view.StatusCode.ShouldBe(
                    HttpStatusCode.Forbidden,
                    "An unauthenticated command must not create a durable projection, and the read of the "
                    + "never-created note must answer with the safe-not-found 403 rather than a transport fault.");
                projectionProven = true;
            }

            using HttpResponseMessage status = await GetAuthorizedAsync(
                client,
                accessToken,
                $"/api/v1/operations/{taskId}",
                correlationId,
                cancellationToken).ConfigureAwait(false);
            if (!IsTransientStatusCode(status.StatusCode))
            {
                status.StatusCode.ShouldBe(
                    HttpStatusCode.Forbidden,
                    "An unauthenticated command must not create durable operation status, and the read of the "
                    + "never-created operation must answer with the safe-not-found 403.");
                operationStatusProven = true;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        projectionProven.ShouldBeTrue(
            $"The governed-operations read never produced a conclusive answer within {ProjectionStabilityWindow}; "
            + "the fail-closed proof was never actually made.");
        operationStatusProven.ShouldBeTrue(
            $"The operation-status read never produced a conclusive answer within {ProjectionStabilityWindow}; "
            + "the fail-closed proof was never actually made.");
    }

    /// <summary>
    /// Polls the projected view across the stability window and asserts a delayed duplicate delivery does not
    /// mutate it.
    /// </summary>
    /// <remarks>
    /// Compares the DERIVED-RECORD SHAPE, not the raw JSON. <c>GetRawText().ShouldBe(expectedBody)</c> made this
    /// required release gate flake on any volatile field (a re-stamped <c>lastUpdatedAt</c>) or a serializer
    /// property reorder — neither of which is the duplicate-delivery mutation the assertion exists to catch. The
    /// durable-effect fields (source version, provenance, derivation, redaction, retention, schema) plus the note
    /// identity are exactly what a duplicate delivery would move.
    /// </remarks>
    private static async Task AssertGovernedOperationViewRemainsStableAsync(
        HttpClient client,
        string accessToken,
        string noteId,
        string correlationId,
        string expectedShape,
        string[] expectedFields,
        CancellationToken cancellationToken)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        int successfulReads = 0;
        TimeSpan? firstAuthorizedReadAt = null;
        while (firstAuthorizedReadAt is { } first
            ? stopwatch.Elapsed - first < ProjectionStabilityWindow
            : stopwatch.Elapsed < AuthorizedViewRecoveryWindow)
        {
            using HttpResponseMessage response = await GetAuthorizedAsync(client, accessToken,
                $"/api/v1/governed-operations/{noteId}", correlationId, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                // An unavailable current-owner read remains fail closed; require a later authorized read.
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                continue;
            }

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            JsonElement current = document.RootElement;
            successfulReads++;
            firstAuthorizedReadAt ??= stopwatch.Elapsed;
            current.GetProperty("sourceVersion").GetInt64().ShouldBe(1);
            RequiredDerivedField(current, "noteId", "replay").ShouldBe(
                noteId,
                "A delayed duplicate delivery must not repoint the durable projection at another note.");
            DerivedRecordShape(current, "replay").ShouldBe(
                expectedShape,
                "A delayed duplicate delivery must not mutate the durable projection's derived-record shape.");

            // Field-set equality, so a projection field added later cannot escape this gate forever simply by not
            // being on the list above — a new or vanished property fails here, naming both sides.
            string[] currentFields = [.. current.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal)];
            currentFields.ShouldBe(
                expectedFields,
                $"The durable projection's field set changed across the stability window. Expected: "
                + $"{string.Join(", ", expectedFields)}. Observed: {string.Join(", ", currentFields)}.");
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        successfulReads.ShouldBeGreaterThan(1, "The stable replay view must have another authorized read after the first despite transient owner-read denials.");
    }

    internal static async Task WaitForChatBotListeningAsync(HttpClient client, CancellationToken cancellationToken)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < StartupTimeout)
        {
            try
            {
                using HttpResponseMessage health = await client.GetAsync("/health", cancellationToken).ConfigureAwait(false);
                if (health.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Kestrel is not accepting connections yet; keep polling.
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The per-request timeout fired before Kestrel answered; keep polling.
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"The chatbot app did not start listening within {StartupTimeout}.");
    }

    // Verifies the chatbot's DAPR sidecar (state-store path) is live by exercising the tenant-scoped
    // governed-operations read for a random, absent note: a 403 safe-not-found (or 200) proves the
    // chatbot -> sidecar -> chatbot-statestore round-trip works. A crashed sidecar makes this hang, so the
    // per-request timeout + retry surfaces it as a clear readiness failure rather than an opaque submit timeout.
    internal static async Task WaitForChatBotDaprSidecarAsync(HttpClient client, string accessToken, string correlationId, CancellationToken cancellationToken)
    {
        string probeNoteId = GovernedNoteId.New().ToString();
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < StartupTimeout)
        {
            try
            {
                using HttpResponseMessage response = await GetAuthorizedAsync(
                    client, accessToken, $"/api/v1/governed-operations/{probeNoteId}", correlationId, cancellationToken).ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Sidecar not reachable yet; keep polling.
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The per-request timeout fired (a dead/unready sidecar makes the state read hang); keep polling.
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException("The chatbot DAPR sidecar (state-store path) did not become ready within the timeout.");
    }

    // Polls until the app returns ANY HTTP response — proof its Kestrel listener is accepting connections (the
    // status code is irrelevant; even a 404/503 means it is up). EventStore/Tenants expose no app-readiness
    // signal through Aspire's Running/healthy state under IsProxied=false, and the chatbot's command dispatch
    // round-trips into EventStore's actor host, so EventStore must be listening before the first submit.
    internal static async Task WaitForListenerAsync(HttpClient client, CancellationToken cancellationToken)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < StartupTimeout)
        {
            try
            {
                using HttpResponseMessage response = await client.GetAsync("/health", cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (HttpRequestException)
            {
                // Not accepting connections yet; keep polling.
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The per-request timeout fired before the listener answered; keep polling.
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"A spine app did not start listening within {StartupTimeout}.");
    }

    internal static async Task WaitForReadyAsync(HttpClient client, string resourceName, CancellationToken cancellationToken)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        HttpStatusCode? lastStatusCode = null;
        string? lastResponseBody = null;
        while (stopwatch.Elapsed < StartupTimeout)
        {
            try
            {
                using HttpResponseMessage response = await client.GetAsync("/ready", cancellationToken).ConfigureAwait(false);
                lastStatusCode = response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    return;
                }

                lastResponseBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                // The listener or its DAPR readiness dependencies are not available yet; keep polling.
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The per-request timeout fired while readiness checks were running; keep polling.
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException(
            $"The {resourceName} readiness endpoint did not become successful within {StartupTimeout}; "
            + $"last status was {(lastStatusCode is null ? "unreachable" : $"{(int)lastStatusCode} {lastStatusCode}")}; "
            + $"last response was '{lastResponseBody ?? "unavailable"}'.");
    }

    private static Task<CommandSubmissionOutcome> SubmitGovernedNoteUntilAcceptedAsync(
        HttpClient client,
        string accessToken,
        string noteId,
        string commandId,
        string taskId,
        string correlationId,
        CancellationToken cancellationToken)
        => SubmitGovernedNoteUntilAcceptedAsync(client, accessToken, noteId, commandId, taskId, correlationId, "ui", cancellationToken);

    private static async Task<CommandSubmissionOutcome> SubmitGovernedNoteUntilAcceptedAsync(
        HttpClient client,
        string accessToken,
        string noteId,
        string commandId,
        string taskId,
        string correlationId,
        string origin,
        CancellationToken cancellationToken)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        CommandSubmissionOutcome outcome = new(HttpStatusCode.ServiceUnavailable, string.Empty);
        while (stopwatch.Elapsed < StartupTimeout)
        {
            try
            {
                outcome = await SubmitGovernedNoteAsync(client, accessToken, noteId, commandId, taskId, correlationId, origin, cancellationToken).ConfigureAwait(false);
                if (outcome.StatusCode == HttpStatusCode.Accepted)
                {
                    return outcome;
                }

                if (!IsTransientStatusCode(outcome.StatusCode))
                {
                    throw new InvalidOperationException(
                        $"The governed command failed permanently with {(int)outcome.StatusCode} {outcome.StatusCode}: {outcome.Body}");
                }
            }
            catch (HttpRequestException)
            {
                // The durable spine is still coming up; keep retrying (a failed dispatch aborts its admission).
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The per-submit timeout fired (the dispatch into EventStore is still warming up); keep retrying.
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException(
            $"The governed command was not accepted within {StartupTimeout}. Last response: "
            + $"{(int)outcome.StatusCode} {outcome.StatusCode}: {outcome.Body}");
    }

    private static Task<CommandSubmissionOutcome> SubmitGovernedNoteAsync(
        HttpClient client,
        string accessToken,
        string noteId,
        string commandId,
        string taskId,
        string correlationId,
        CancellationToken cancellationToken)
        => SubmitGovernedNoteAsync(client, accessToken, noteId, commandId, taskId, correlationId, "ui", cancellationToken);

    private static async Task<CommandSubmissionOutcome> SubmitGovernedNoteAsync(
        HttpClient client,
        string accessToken,
        string noteId,
        string commandId,
        string taskId,
        string correlationId,
        string origin,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands")
        {
            Content = new StringContent(RecordGovernedNoteBody(noteId, commandId, origin), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("X-Correlation-Id", correlationId);
        request.Headers.Add("X-Hexalith-Task-Id", taskId);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return new CommandSubmissionOutcome(response.StatusCode, body);
    }

    private static async Task<JsonElement> PollOperationStatusAsync(HttpClient client, string accessToken, string operationId, string correlationId, CancellationToken cancellationToken)
    {
        HttpStatusCode lastStatus = 0;
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < ProjectionTimeout)
        {
            using HttpResponseMessage response = await GetAuthorizedAsync(client, accessToken, $"/api/v1/operations/{operationId}", correlationId, cancellationToken).ConfigureAwait(false);
            lastStatus = response.StatusCode;
            if (response.StatusCode == HttpStatusCode.OK)
            {
                using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                JsonElement status = document.RootElement.Clone();
                if (!string.IsNullOrEmpty(status.GetProperty("completionStatus").GetString()))
                {
                    return status;
                }
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Operation status did not become readable within {ProjectionTimeout}; last status {(int)lastStatus}.");
    }

    private static async Task<JsonElement> PollGovernedOperationViewAsync(HttpClient client, string accessToken, string noteId, string correlationId, CancellationToken cancellationToken)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < ProjectionTimeout)
        {
            using HttpResponseMessage response = await GetAuthorizedAsync(client, accessToken, $"/api/v1/governed-operations/{noteId}", correlationId, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                return document.RootElement.Clone();
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"The governed-operation projection for note '{noteId}' did not materialize within {ProjectionTimeout}.");
    }

    private static async Task<JsonElement> PollOperationAuditHistoryAsync(HttpClient client, string accessToken, string operationId, string correlationId, CancellationToken cancellationToken)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < ProjectionTimeout)
        {
            using HttpResponseMessage response = await GetAuthorizedAsync(client, accessToken, $"/api/v1/operations/{operationId}/audit-history", correlationId, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                JsonElement root = document.RootElement.Clone();
                if (root.TryGetProperty("entries", out JsonElement entries) && entries.GetArrayLength() > 0)
                {
                    return root;
                }
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"The audit history for operation '{operationId}' did not materialize within {ProjectionTimeout}.");
    }

    private static async Task<HttpResponseMessage> GetAuthorizedAsync(HttpClient client, string accessToken, string path, string correlationId, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("X-Correlation-Id", correlationId);
        request.Headers.Add("X-Hexalith-Surface-Origin", "ui");
        return await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    // Mints a tenant-bound bearer from the provisioned Keycloak realm via the Direct Access Grant (password)
    // flow: client hexalith-chatbot, user actor-alpha whose `tenants: [tenant-alpha]` attribute maps to the
    // `eventstore:tenant` claim the gateway binds the tenant from, with audience hexalith-chatbot. An out-of-band
    // HEXALITH_CHATBOT_TIER3_TOKEN override is honored first for harnesses that seed the realm differently.
    internal static async Task<string> AcquireTenantBoundAccessTokenAsync(DistributedApplication app, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);

        string? overrideToken = Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_TIER3_TOKEN");
        if (!string.IsNullOrWhiteSpace(overrideToken))
        {
            return overrideToken;
        }

        return await AcquireTenantBoundAccessTokenAsync(
            app,
            "actor-alpha",
            "actor-alpha-pass",
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> AcquireTenantBoundAccessTokenAsync(
        DistributedApplication app,
        string username,
        string password,
        CancellationToken cancellationToken)
        => await AcquireTenantBoundAccessTokenAsync(app, username, password,
            "hexalith-chatbot", cancellationToken).ConfigureAwait(false);

    private static async Task<string> AcquireTenantBoundAccessTokenAsync(
        DistributedApplication app,
        string username,
        string password,
        string clientId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        // Keycloak finishes its realm import + becomes ready asynchronously after the container reports Running,
        // so the token endpoint can hang or 503 briefly. Retry with a SHORT per-attempt timeout (so a not-ready
        // Keycloak fails fast instead of stalling the default 100s HttpClient timeout) until it issues the token.
        Uri security = app.GetEndpoint("security", "http");
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = clientId,
            ["username"] = username,
            ["password"] = password,
            ["scope"] = "openid",
        });
        string formContent = await form.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < StartupTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using HttpClient http = new() { BaseAddress = security, Timeout = TimeSpan.FromSeconds(15) };
                using StringContent attempt = new(formContent, Encoding.UTF8, "application/x-www-form-urlencoded");
                using HttpResponseMessage response = await http
                    .PostAsync("/realms/hexalith/protocol/openid-connect/token", attempt, cancellationToken)
                    .ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    using JsonDocument token = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                    if (token.RootElement.TryGetProperty("access_token", out JsonElement accessToken)
                        && accessToken.GetString() is string value && !string.IsNullOrWhiteSpace(value))
                    {
                        return value;
                    }
                }

                else if (!IsTransientStatusCode(response.StatusCode))
                {
                    string error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    throw new InvalidOperationException(
                        $"Keycloak rejected the tenant-bound token request permanently with "
                        + $"{(int)response.StatusCode} {response.StatusCode}: {error}");
                }
            }
            catch (HttpRequestException)
            {
                // Keycloak not accepting connections yet; retry.
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The per-attempt 15s timeout fired (Keycloak still starting); retry.
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new InvalidOperationException(
            "Keycloak did not issue a tenant-bound token within the timeout. Ensure the hexalith realm provisioned "
            + "the hexalith-chatbot client (direct access grants) and the actor-alpha user.");
    }

    // The topology needs a Docker container runtime AND the DAPR CLI AND a deliberately-provisioned topology
    // (Keycloak tenant token + EventStore/Tenants sidecars). Requiring an explicit opt-in env var on top of the
    // CLIs prevents a sandbox that merely has Docker+DAPR from running the test against an unprovisioned topology.
    internal static void RequireTier3Runtime(string skipReason)
    {
        bool available = string.Equals(
            Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_TIER3"),
            "1",
            StringComparison.Ordinal)
            && CommandSucceeds("docker", "info")
            && CommandSucceeds("dapr", "--version");
        bool required = string.Equals(
            Environment.GetEnvironmentVariable("HEXALITH_CHATBOT_TIER3_REQUIRED"),
            "1",
            StringComparison.Ordinal);

        if (required && !available)
        {
            throw new InvalidOperationException(
                "The required Tier-3 acceptance lane is missing Docker, DAPR, or HEXALITH_CHATBOT_TIER3=1.");
        }

        Assert.SkipUnless(available, skipReason);
    }

    // Transient == worth retrying while the spine finishes starting. The enumerated 502/503/504 were dead branches
    // under the blanket `>= 500` sweep, which in turn kept retrying 501 Not Implemented and 505 HTTP Version Not
    // Supported for the full window — deterministic refusals, and the opposite of the fail-fast this guard exists
    // for. Those two are now permanent; every other 5xx stays retryable because the durable spine legitimately
    // answers 500/503 while EventStore's actor host is still coming up.
    private static bool IsTransientStatusCode(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
        || ((int)statusCode >= 500
            && statusCode is not (HttpStatusCode.NotImplemented or HttpStatusCode.HttpVersionNotSupported));

    private static bool CommandSucceeds(string fileName, string arguments)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(fileName, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });

            if (process is null)
            {
                return false;
            }

            if (!process.WaitForExit(10_000))
            {
                process.Kill(entireProcessTree: true);
                return false;
            }

            return process.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private readonly record struct CommandSubmissionOutcome(HttpStatusCode StatusCode, string Body);
}

/// <summary>
/// CiCd-owned topology-acceptance filters this type name (E2E, not E2e) on the IntegrationTests runner.
/// Keep it in this file: a second path that differs only by case is NETSDK1022.
/// </summary>
[Trait("Category", "E2E")]
[Collection(RealmTemplateMutationCollection.Name)]
public sealed class TrivialGovernedCommandAspireE2ETests(ITestOutputHelper output)
{
    /// <summary>Proves signed and unsigned direct owner ingress preserves real EventStore state.</summary>
    [Fact]
    public Task DirectOwnerIngressShouldRefuseWithoutWritingInRealDaprTopology()
        => new TopologyTestDeadline().RunAsync(
            new TrivialGovernedCommandAspireE2eTests(output).RunDirectOwnerRefusalAsync,
            TestContext.Current.CancellationToken);

    /// <summary>Required CI topology smoke: real canonical refusal without governed mutation or reservations.</summary>
    [Fact]
    public Task GovernedCommandsShouldFailClosedWithoutAtomicParticipationInRealDaprTopology()
        => new TopologyTestDeadline().RunAsync(
            new TrivialGovernedCommandAspireE2eTests(output).RunGovernedCommandRefusalAsync,
            TestContext.Current.CancellationToken);

    /// <summary>Required release M2 gate: committed two-tenant governed state and original stop-ship sweeps.</summary>
    [Fact]
    [Trait("ReleaseGate", "M2")]
    public Task CommittedGovernedStateShouldPassM2StopShipSweepsInRealDaprTopology()
        => new TopologyTestDeadline().RunAsync(
            new TrivialGovernedCommandAspireE2eTests(output).RunCommittedGovernedStateM2GateAsync,
            TestContext.Current.CancellationToken);
}
