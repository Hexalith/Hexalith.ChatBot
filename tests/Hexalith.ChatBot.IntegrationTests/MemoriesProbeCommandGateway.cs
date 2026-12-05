using System.Globalization;
using System.Net;
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Routing;
using Hexalith.EventStore.ServiceDefaults.Routing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

namespace Hexalith.ChatBot.IntegrationTests;

/// <summary>
/// Task-owned loopback transport fixture that adds a real, narrowly scoped Keycloak service bearer to Memories'
/// supported EventStore gateway boundary. It forwards every accepted response from the real EventStore API.
/// </summary>
internal sealed class MemoriesProbeCommandGateway : IAsyncDisposable
{
    private static readonly string ProbeRunId = Guid.NewGuid().ToString("N");

    // The fixed tenants support ChatBot's live read paths. Two fresh tenants force the owner workflow and its
    // EventStore registration/activation commands to execute even when a prior local run left the fixed ones active.
    internal static IReadOnlyList<string> ProvisionedTenants { get; } =
    [
        "tenant-alpha",
        "tenant-beta",
        $"story-probe-a-{ProbeRunId}",
        $"story-probe-b-{ProbeRunId}",
    ];

    private readonly string _clientId = $"story-memories-provisioner-{Guid.NewGuid():N}";
    private readonly string _clientSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly string _adminPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly WebApplication _host;
    private readonly ConcurrentDictionary<string, (string Tenant, string CommandType)> _acceptedCommandsById = new(StringComparer.Ordinal);
    private HttpClient? _eventStore;
    private HttpClient? _workloadEventStore;
    private int _acceptedCommands;
    private int _lastStatusCode;
    private string? _lastRequestDomain;
    private string? _lastRequestType;

    private MemoriesProbeCommandGateway(WebApplication host)
    {
        _host = host;
    }

    public string BaseAddress => _host.Urls.Single() + "/";

    public int AcceptedCommands => Volatile.Read(ref _acceptedCommands);

    public int LastStatusCode => Volatile.Read(ref _lastStatusCode);

    public string? LastRequestDomain => Volatile.Read(ref _lastRequestDomain);

    public string? LastRequestType => Volatile.Read(ref _lastRequestType);


    public string OwnerModuleSha256 { get; private set; } = string.Empty;

    public string OwnerModulePath { get; private set; } = string.Empty;

    public string OwnerModuleVersion { get; private set; } = string.Empty;

    public string OwnerLibraryVersion { get; private set; } = string.Empty;

    public string OwnerHostAssemblyPath { get; private set; } = string.Empty;

    /// <summary>Gets completed lifecycle update commands with a committed sequence, without interpreting event payloads.</summary>
    public int CompletedLifecycleUpdates { get; private set; }

    public int PersistedCommands { get; private set; }

    public static async Task<MemoriesProbeCommandGateway> StartAsync(CancellationToken cancellationToken)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        WebApplication host = builder.Build();
        MemoriesProbeCommandGateway gateway = new(host);
        host.MapPost("/api/v1/commands", gateway.ForwardAsync);
        host.MapPost("/api/v1/commands/bound/workload", gateway.ForwardBoundAsync);
        try
        {
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
            return gateway;
        }
        catch
        {
            await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public void Configure(IDistributedApplicationTestingBuilder builder)
    {
        IResource security = builder.Resources.Single(resource => resource.Name == "security");
        security.Annotations.Add(new EnvironmentCallbackAnnotation(context =>
        {
            context.EnvironmentVariables["KC_BOOTSTRAP_ADMIN_USERNAME"] = "story-probe-admin";
            context.EnvironmentVariables["KC_BOOTSTRAP_ADMIN_PASSWORD"] = _adminPassword;
        }));
        IResource memories = builder.Resources.Single(resource => resource.Name == "memories");
        memories.Annotations.Add(new EnvironmentCallbackAnnotation(context =>
        {
            // Platform sets the current key; Memories resolves it before the legacy fallback.
            context.EnvironmentVariables["EventStore__CommandGateway__BaseAddress"] = BaseAddress;
            context.EnvironmentVariables["EventStoreIntegration__CommandGateway__BaseAddress"] = BaseAddress;
        }));
    }

    public async Task ConnectAsync(DistributedApplication application, CancellationToken cancellationToken)
    {
        if (_eventStore is not null)
        {
            return;
        }

        application.ResourceNotifications.TryGetCurrentState(LiveCatalogFixture.MemoriesOwnerResourceName, out ResourceEvent? ownerResource).ShouldBeTrue();
        ownerResource.ShouldNotBeNull();
        string executable = ownerResource.Snapshot.Properties.Single(property => property.Name == "executable.path").Value as string
            ?? throw new InvalidOperationException("The live owner executable path is required for exact module binding.");
        Path.GetFileNameWithoutExtension(executable).ShouldBe("dotnet");
        object argumentsValue = ownerResource.Snapshot.Properties.Single(property => property.Name == "executable.args").Value
            ?? throw new InvalidOperationException("The live owner argument vector is missing.");
        string[] arguments = argumentsValue is IEnumerable<string> items ? items.ToArray()
            : throw new InvalidOperationException($"The live owner argument vector is required; found {argumentsValue.GetType().Name}.");
        arguments[0].ShouldBe("run");
        // The catalog observes the executable after Aspire starts this path-based project.
        int projectIndex = Array.IndexOf(arguments, "--project");
        int configurationIndex = Array.IndexOf(arguments, "--configuration");
        projectIndex.ShouldBeGreaterThanOrEqualTo(0);
        configurationIndex.ShouldBeGreaterThanOrEqualTo(0);
        string projectPath = arguments[projectIndex + 1];
        Path.GetFileName(projectPath).ShouldBe("Hexalith.Memories.DomainService.csproj");
        ownerResource.Snapshot.Properties.Single(property => property.Name == "project.path").Value.ShouldBe(projectPath);
        string configuration = arguments[configurationIndex + 1];
        string expectedConfiguration = typeof(MemoriesProbeCommandGateway).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The test build configuration is required for exact owner binding.");
        configuration.ShouldBe(expectedConfiguration, "The owner receiver must execute the current build's live owner module.");
        OwnerHostAssemblyPath = Path.Combine(Path.GetDirectoryName(projectPath)!, "bin", configuration, "net11.0", "Hexalith.Memories.DomainService.dll");
        File.Exists(OwnerHostAssemblyPath).ShouldBeTrue();
        OwnerModulePath = Path.Combine(Path.GetDirectoryName(OwnerHostAssemblyPath)!, "Hexalith.Memories.EventStore.dll");
        using (FileStream module = File.OpenRead(OwnerModulePath))
        {
            OwnerModuleSha256 = Convert.ToHexStringLower(SHA256.HashData(module));
        }

        OwnerModuleVersion = AssemblyName.GetAssemblyName(OwnerModulePath).Version!.ToString();
        using (JsonDocument dependencies = JsonDocument.Parse(File.ReadAllBytes(Path.ChangeExtension(OwnerHostAssemblyPath, ".deps.json"))))
        {
            string ownerLibrary = dependencies.RootElement.GetProperty("libraries").EnumerateObject().Single(static library =>
                library.Name.StartsWith("Hexalith.Memories.EventStore/", StringComparison.Ordinal)).Name;
            OwnerLibraryVersion = ownerLibrary.Split('/')[1];
            dependencies.RootElement.GetProperty("targets").EnumerateObject().Any(target =>
                target.Value.TryGetProperty(ownerLibrary, out JsonElement library)
                && library.GetProperty("runtime").TryGetProperty("Hexalith.Memories.EventStore.dll", out _)).ShouldBeTrue();
        }

        using HttpClient keycloak = new() { BaseAddress = application.GetEndpoint("security", "http"), Timeout = TimeSpan.FromSeconds(30) };
        using FormUrlEncodedContent adminForm = new(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "admin-cli",
            ["username"] = "story-probe-admin",
            ["password"] = _adminPassword,
        });
        using HttpResponseMessage adminResponse = await keycloak.PostAsync(
            "/realms/master/protocol/openid-connect/token", adminForm, cancellationToken).ConfigureAwait(false);
        adminResponse.StatusCode.ShouldBe(HttpStatusCode.OK, "The task-owned Keycloak bootstrap administrator must be ready.");
        using JsonDocument adminToken = JsonDocument.Parse(await adminResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        keycloak.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken.RootElement.GetProperty("access_token").GetString());
        object[] mappers =
        [
            new { name = "eventstore-audience", protocol = "openid-connect", protocolMapper = "oidc-audience-mapper", config = new Dictionary<string, string>
            {
                ["included.client.audience"] = "hexalith-eventstore", ["access.token.claim"] = "true", ["id.token.claim"] = "false",
            } },
            ClaimMapper("tenants", string.Join(' ', ProvisionedTenants), "String"),
            ClaimMapper("domains", "memories-tenants", "String"),
            ClaimMapper("permissions", "register-tenant update-tenant-lifecycle-status", "String"),
        ];
        using HttpResponseMessage created = await keycloak.PostAsJsonAsync("/admin/realms/hexalith/clients", new
        {
            clientId = _clientId,
            secret = _clientSecret,
            enabled = true,
            protocol = "openid-connect",
            publicClient = false,
            serviceAccountsEnabled = true,
            standardFlowEnabled = false,
            directAccessGrantsEnabled = false,
            protocolMappers = mappers,
        }, cancellationToken).ConfigureAwait(false);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        keycloak.DefaultRequestHeaders.Authorization = null;
        using FormUrlEncodedContent serviceForm = new(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = _clientId,
            ["client_secret"] = _clientSecret,
        });
        using HttpResponseMessage serviceResponse = await keycloak.PostAsync(
            "/realms/hexalith/protocol/openid-connect/token", serviceForm, cancellationToken).ConfigureAwait(false);
        serviceResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument serviceToken = JsonDocument.Parse(await serviceResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        string bearer = serviceToken.RootElement.GetProperty("access_token").GetString()!;
        string encodedClaims = bearer.Split('.')[1].Replace('-', '+').Replace('_', '/');
        encodedClaims = encodedClaims.PadRight(encodedClaims.Length + ((4 - (encodedClaims.Length % 4)) % 4), '=');
        using JsonDocument claims = JsonDocument.Parse(Convert.FromBase64String(encodedClaims));
        claims.RootElement.GetProperty("tenants").GetString().ShouldBe(string.Join(' ', ProvisionedTenants));
        claims.RootElement.GetProperty("domains").GetString().ShouldBe("memories-tenants");
        claims.RootElement.GetProperty("permissions").GetString().ShouldBe("register-tenant update-tenant-lifecycle-status");
        claims.RootElement.TryGetProperty("global_admin", out _).ShouldBeFalse();
        HttpClient eventStore = application.CreateHttpClient("eventstore", "http");
        eventStore.Timeout = TimeSpan.FromSeconds(30);
        eventStore.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        try
        {
            await AssertOwnerScopeDeniedAsync(eventStore, "tenant-outside-probe", "memories-tenants", cancellationToken).ConfigureAwait(false);
            await AssertOwnerScopeDeniedAsync(eventStore, "tenant-alpha", "chatbot", cancellationToken).ConfigureAwait(false);
            // Use the committed run binding and Memories' real Dapr sidecar. The
            // original workload assertion and command proof still authorize the request.
            LiveCatalogFixture fixture = application.Services.GetRequiredService<LiveCatalogFixture>();
            RouteCatalogGenerationReadback binding = await fixture.ReadCommittedMemoriesOwnerBindingAsync(cancellationToken).ConfigureAwait(false);
            _workloadEventStore = new HttpClient
            {
                BaseAddress = application.GetEndpoint("memories-dapr-cli", "http"),
                Timeout = TimeSpan.FromSeconds(30),
            };
            _workloadEventStore.DefaultRequestHeaders.Add(RouteCatalogInvocationHandler.RootHeader, binding.RootDigest);
            _workloadEventStore.DefaultRequestHeaders.Add(RouteCatalogInvocationHandler.EpochHeader, binding.Epoch.ToString(CultureInfo.InvariantCulture));
            _workloadEventStore.DefaultRequestHeaders.Add(RouteCatalogInvocationHandler.BindingHeader, binding.ActivationBindingDigest);
            _eventStore = eventStore;
        }
        catch
        {
            eventStore.Dispose();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _eventStore?.Dispose();
        _workloadEventStore?.Dispose();
        try
        {
            await _host.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            await _host.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async Task AssertPersistedOwnerCommandsAsync(CancellationToken cancellationToken)
    {
        HttpClient eventStore = _eventStore ?? throw new InvalidOperationException("The real gateway is not connected.");
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(1));
        HashSet<string> registeredTenants = new(StringComparer.Ordinal);
        HashSet<string> lifecycleUpdatedTenants = new(StringComparer.Ordinal);
        foreach ((string messageId, (string tenant, string commandType)) in _acceptedCommandsById.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            while (true)
            {
                using HttpRequestMessage request = new(HttpMethod.Get, $"/api/v1/commands/status/{messageId}");
                request.Headers.Add("X-Hexalith-Tenant", tenant);
                using HttpResponseMessage response = await eventStore.SendAsync(request, deadline.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    CommandStatusQueryResponse? status = await response.Content.ReadFromJsonAsync<CommandStatusQueryResponse>(deadline.Token).ConfigureAwait(false);
                    status.ShouldNotBeNull();
                    if (status.Status == nameof(CommandStatus.Completed))
                    {
                        status.TenantId.ShouldBe(tenant);
                        status.AggregateId.ShouldBe(tenant);
                        status.Domain.ShouldBe("memories-tenants");
                        status.EventCount.GetValueOrDefault().ShouldBeGreaterThanOrEqualTo(1);
                        if (commandType == "register-tenant")
                        {
                            status.CommittedEventSequence.ShouldBe(1L);
                            registeredTenants.Add(tenant);
                        }
                        else
                        {
                            // The lifecycle update must append after registration on the same owner stream.
                            // Command status does not identify the resulting lifecycle value.
                            status.CommittedEventSequence.GetValueOrDefault().ShouldBeGreaterThanOrEqualTo(2L);
                            lifecycleUpdatedTenants.Add(tenant);
                            CompletedLifecycleUpdates++;
                        }

                        PersistedCommands++;
                        break;
                    }

                    status.Status.ShouldNotBe(nameof(CommandStatus.Rejected));
                }
                else
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(250), deadline.Token).ConfigureAwait(false);
            }
        }

        registeredTenants.ShouldBe(ProvisionedTenants, ignoreOrder: true);
        lifecycleUpdatedTenants.ShouldBe(ProvisionedTenants, ignoreOrder: true);
    }

    private static object ClaimMapper(string name, string value, string type)
        => new { name, protocol = "openid-connect", protocolMapper = "oidc-hardcoded-claim-mapper", config = new Dictionary<string, string>
        {
            ["claim.name"] = name, ["claim.value"] = value, ["jsonType.label"] = type,
            ["access.token.claim"] = "true", ["id.token.claim"] = "false", ["userinfo.token.claim"] = "false",
        } };

    private static async Task AssertOwnerScopeDeniedAsync(HttpClient eventStore, string tenant, string domain, CancellationToken cancellationToken)
    {
        using HttpResponseMessage denied = await eventStore.PostAsJsonAsync("/api/v1/commands", new
        {
            messageId = Hexalith.ChatBot.Contracts.Identities.ChatBotCommandId.New().ToString(),
            tenant,
            domain,
            aggregateId = tenant,
            commandType = "register-tenant",
            payload = new { tenantId = tenant, displayName = tenant, registeredAt = DateTimeOffset.UtcNow },
        }, cancellationToken).ConfigureAwait(false);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden, "The real EventStore API must enforce the service fixture's tenant and domain scope.");
    }

    private async Task<IResult> ForwardAsync(HttpRequest request, CancellationToken cancellationToken)
        => await ForwardCommandAsync(request, bound: false, cancellationToken).ConfigureAwait(false);

    private async Task<IResult> ForwardBoundAsync(HttpRequest request, CancellationToken cancellationToken)
        => await ForwardCommandAsync(request, bound: true, cancellationToken).ConfigureAwait(false);

    private async Task<IResult> ForwardCommandAsync(HttpRequest request, bool bound, CancellationToken cancellationToken)
    {
        JsonDocument parsed;
        try
        {
            parsed = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return RefuseCommand();
        }

        using JsonDocument body = parsed;
        JsonElement command = body.RootElement;
        if (bound && (string.IsNullOrWhiteSpace(ReadStringProperty(body.RootElement, "principalId"))
            || !body.RootElement.TryGetProperty("command", out command)
            || !request.Headers.TryGetValue(BoundWorkloadCommandProof.HeaderName, out var proof) || proof.Count != 1
            || !request.Headers.TryGetValue("X-Hexalith-Workload-Assertion", out var assertion) || assertion.Count != 1))
        {
            return RefuseCommand();
        }

        string? tenant = ReadStringProperty(command, "tenant");
        string? domain = ReadStringProperty(command, "domain");
        string? type = ReadStringProperty(command, "commandType");
        Volatile.Write(ref _lastRequestDomain, domain);
        Volatile.Write(ref _lastRequestType, type);
        if (tenant is null || !ProvisionedTenants.Contains(tenant, StringComparer.Ordinal) || domain != "memories-tenants"
            || type is not ("register-tenant" or "update-tenant-lifecycle-status"))
        {
            return RefuseCommand();
        }

        string? messageId = ReadStringProperty(command, "messageId");
        if (string.IsNullOrWhiteSpace(messageId) || !command.TryGetProperty("payload", out JsonElement payload)
            || !string.Equals(ReadStringProperty(payload, "tenantId"), tenant, StringComparison.Ordinal))
        {
            return RefuseCommand();
        }

        HttpClient? eventStore = bound ? _workloadEventStore : _eventStore;
        if (eventStore is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        using HttpRequestMessage upstream = new(HttpMethod.Post,
            bound ? "/v1.0/invoke/eventstore/method/api/v1/commands/bound/workload" : "/api/v1/commands")
        {
            Content = new StringContent((bound ? body.RootElement : command).GetRawText(), Encoding.UTF8, "application/json"),
        };
        if (bound)
        {
            upstream.Headers.TryAddWithoutValidation("X-Hexalith-Workload-Assertion", request.Headers["X-Hexalith-Workload-Assertion"].ToString());
            upstream.Headers.TryAddWithoutValidation(BoundWorkloadCommandProof.HeaderName, request.Headers[BoundWorkloadCommandProof.HeaderName].ToString());
        }
        using HttpResponseMessage response = await eventStore.SendAsync(upstream, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _lastStatusCode, (int)response.StatusCode);
        string content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Accepted)
        {
            Interlocked.Increment(ref _acceptedCommands);
            _acceptedCommandsById.TryAdd(messageId, (tenant, type));
        }

        return Results.Content(content, response.Content.Headers.ContentType?.ToString() ?? "application/json", statusCode: (int)response.StatusCode);
    }

    private IResult RefuseCommand()
    {
        Volatile.Write(ref _lastStatusCode, StatusCodes.Status403Forbidden);
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static string? ReadStringProperty(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out JsonElement value)
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            // System.Text.Json can defer validation of a JSON string's encoding until it is read.
            return null;
        }
    }
}
