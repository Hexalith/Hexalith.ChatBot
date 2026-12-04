using System.Buffers.Binary;
using System.Diagnostics.Tracing;
using System.IO.Pipelines;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Receipts;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Observability;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Server.Tests.Audit;
using Hexalith.ChatBot.Server.Tests.Authentication;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using ProblemDetails = Hexalith.ChatBot.Client.Generated.ProblemDetails;
using ProblemDetailsClientAction = Hexalith.ChatBot.Client.Generated.ProblemDetailsClientAction;

namespace Hexalith.ChatBot.Server.Tests.Gateway.Qualification;

/// <summary>Verifies diagnostic readiness through the actual HTTP adapter and admission pipeline, using synthetic authority.</summary>
public sealed class PolicyPersistenceAdmissionTests
{
    private const string CommandType = nameof(SubmitTenantPolicyChange);
    private const string FirstCommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string SecondCommandId = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string CorrelationId = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
    private const string FirstTenant = "tenant-alpha";
    private const string FirstActor = "actor-alpha";
    private const string QualificationSetting = "ChatBot:PolicyRefusalQualification:Enabled";
    private const string PolicyCause = "policy-snapshot-unavailable";
    private const int CaptureBudget = 64 * 1024;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    /// <summary>An observer can bind exactly one safe refusal to each tenant and request.</summary>
    [Fact]
    public async Task TrustedHttpPolicyRequestsEmitDistinctExactPrivateFingerprints()
    {
        using PolicyRefusalQualificationListener listener = new();
        byte[] first = RequestBody(FirstCommandId);
        byte[] second = RequestBody(SecondCommandId.ToLowerInvariant(), canonical: true);
        const string secondTenant = "tenant-beta";
        const string secondActor = "actor-beta";
        const string secondCorrelation = "01ARZ3NDEKTSV4RRFFQ69G5FB0";
        const string secondTask = "01ARZ3NDEKTSV4RRFFQ69G5FB1";

        BoundaryAuditWriter audit = new();
        ClaimsPrincipal firstPrincipal = Principal(FirstTenant, FirstActor);
        ClaimsPrincipal secondPrincipal = Principal(secondTenant, secondActor);
        ClaimsPrincipal selectedPrincipal = firstPrincipal;
        await WithHostAsync("Development", "true", firstPrincipal, audit, async (factory, client) =>
        {
            factory.Services.GetRequiredService<PolicyRefusalQualificationObservation>().IsObservationEnabled().ShouldBeTrue();
            using HttpResponseMessage firstResponse = await PostAsync(client, first, CorrelationId, TaskId).ConfigureAwait(true);
            await AssertSafePolicyDenialAsync(firstResponse, CorrelationId, TaskId).ConfigureAwait(true);
            listener.Observations.Length.ShouldBe(1);

            // Fixture authority changes between requests without deriving tenant or actor from any request field.
            selectedPrincipal = secondPrincipal;
            using HttpResponseMessage secondResponse = await PostAsync(client, second, secondCorrelation.ToLowerInvariant(), secondTask.ToLowerInvariant()).ConfigureAwait(true);
            await AssertSafePolicyDenialAsync(secondResponse, secondCorrelation, secondTask).ConfigureAwait(true);
        }, selectPrincipal: () => selectedPrincipal);
        audit.Facts.ShouldBe([
            new(FirstTenant, FirstActor, CommandType, PolicyCause, CorrelationId, TaskId, "api"),
            new(secondTenant, secondActor, CommandType, PolicyCause, secondCorrelation, secondTask, "api"),
        ]);

        EventWrittenEventArgs[] events = listener.Observations;
        events.Length.ShouldBe(2);
        string firstFingerprint = ExpectedFingerprint(first, CommandType, FirstCommandId, FirstTenant, FirstActor, CorrelationId, TaskId);
        string secondFingerprint = ExpectedFingerprint(second, CommandType, SecondCommandId, secondTenant, secondActor, secondCorrelation, secondTask);
        firstFingerprint.ShouldNotBe(secondFingerprint);
        AssertObservation(events[0], firstFingerprint);
        AssertObservation(events[1], secondFingerprint);
    }

    /// <summary>Trailing wire bytes affect the fingerprint even when parsed data and resolved identities are unchanged.</summary>
    [Fact]
    public async Task EquivalentParsedPolicyBodiesMatchOnlyTheirOwnWireBytes()
    {
        using PolicyRefusalQualificationListener listener = new();
        byte[] first = RequestBody(FirstCommandId);
        byte[] second = [.. first, .. " \r\n\t"u8];
        using JsonDocument firstDocument = JsonDocument.Parse(first);
        using JsonDocument secondDocument = JsonDocument.Parse(second);
        JsonElement.DeepEquals(firstDocument.RootElement, secondDocument.RootElement).ShouldBeTrue();

        BoundaryAuditWriter audit = new();
        await WithHostAsync("Testing", "true", Principal(FirstTenant, FirstActor), audit, async (_, client) =>
        {
            foreach (byte[] body in new[] { first, second })
            {
                using HttpResponseMessage response = await PostAsync(client, body, "invalid-correlation", "invalid-task").ConfigureAwait(true);
                await AssertSafePolicyDenialAsync(response, FirstCommandId, null).ConfigureAwait(true);
            }
        });

        EventWrittenEventArgs[] events = listener.Observations;
        events.Length.ShouldBe(2);
        string firstFingerprint = ExpectedFingerprint(first, CommandType, FirstCommandId, FirstTenant, FirstActor, FirstCommandId, null);
        string secondFingerprint = ExpectedFingerprint(second, CommandType, FirstCommandId, FirstTenant, FirstActor, FirstCommandId, null);
        firstFingerprint.ShouldNotBe(secondFingerprint);
        AssertObservation(events[0], firstFingerprint);
        AssertObservation(events[1], secondFingerprint);
        audit.Facts.Count.ShouldBe(2);
        audit.Facts.ShouldAllBe(fact => fact.ReasonCode == PolicyCause && fact.CorrelationId == FirstCommandId && fact.TaskId == null);
    }

    /// <summary>Earlier refusals and a failed gate denial cannot be presented as a completed policy-gate refusal.</summary>
    [Theory]
    [InlineData("authentication", HttpStatusCode.Unauthorized, ChatBotMessageCodes.AuthenticationDenied, ChatBotAuthorizationReasonCodes.AuthenticationDenied)]
    [InlineData("tenant", HttpStatusCode.Forbidden, ChatBotMessageCodes.AuthorizationDenied, ChatBotAuthorizationReasonCodes.TenantMismatch)]
    [InlineData("earlier-dependency", HttpStatusCode.ServiceUnavailable, ChatBotMessageCodes.DependencyDegraded, ChatBotAuthorizationReasonCodes.TenantMismatch)]
    [InlineData("gate-fallback", HttpStatusCode.ServiceUnavailable, ChatBotMessageCodes.DependencyDegraded, PolicyCause)]
    public async Task EarlierOrFallbackDenialsDoNotEmitPolicyGateObservations(string scenario, HttpStatusCode status, string code, string auditReason)
    {
        using PolicyRefusalQualificationListener listener = new();
        bool foreignTarget = scenario is "tenant" or "earlier-dependency";
        ClaimsPrincipal principal = scenario == "authentication" ? new() : Principal(FirstTenant, FirstActor);
        BoundaryAuditWriter audit = new(scenario is "earlier-dependency" or "gate-fallback" ? new IOException("Synthetic audit dependency unavailable") : null);
        await WithHostAsync("Testing", "true", principal, audit, async (_, client) =>
        {
            using HttpResponseMessage response = await PostAsync(client, RequestBody(FirstCommandId, foreignTarget: foreignTarget), CorrelationId, TaskId).ConfigureAwait(true);
            response.StatusCode.ShouldBe(status);
            ProblemDetails problem = await ReadProblemAsync(response).ConfigureAwait(true);
            problem.Code.ShouldBe(code);
        });

        audit.Facts.ShouldHaveSingleItem().ReasonCode.ShouldBe(auditReason);
        listener.Observations.ShouldBeEmpty();
    }

    /// <summary>The opt-in and capture budget do not change HTTP command handling.</summary>
    [Theory]
    [InlineData("Development", null, "known")]
    [InlineData("Testing", "false", "known")]
    [InlineData("Production", "true", "known")]
    [InlineData("Staging", "true", "known")]
    [InlineData("Testing", "true", "oversized")]
    [InlineData("Testing", "true", "unknown")]
    [InlineData("Testing", "true", "misstated")]
    [InlineData("Testing", "true", "short")]
    public async Task IneligibleProfileOrBodyDoesNotChangeThePolicyRefusal(string environment, string? enabled, string framing)
    {
        using PolicyRefusalQualificationListener listener = new();
        byte[] body = RequestBody(FirstCommandId);
        if (framing == "oversized")
        {
            body = [.. body, .. Enumerable.Repeat((byte)' ', CaptureBudget + 1 - body.Length)];
        }

        BoundaryAuditWriter audit = new();
        await WithHostAsync(environment, enabled, Principal(FirstTenant, FirstActor), audit, async (factory, client) =>
        {
            bool providerExpected = environment == "Testing" && enabled == "true";
            (factory.Services.GetService<PolicyRefusalQualificationObservation>() is not null).ShouldBe(providerExpected);
            using HttpResponseMessage response = await PostAsync(client, body, CorrelationId, TaskId, framing).ConfigureAwait(true);
            await AssertSafePolicyDenialAsync(response, CorrelationId, TaskId).ConfigureAwait(true);
        });

        audit.Facts.ShouldHaveSingleItem().ReasonCode.ShouldBe(PolicyCause);
        listener.Observations.ShouldBeEmpty();
    }

    /// <summary>A body exactly at the capture budget still produces an exact, matched observation.</summary>
    [Fact]
    public async Task BodyAtCaptureBudgetEmitsMatchingFingerprint()
    {
        using PolicyRefusalQualificationListener listener = new();
        byte[] json = RequestBody(FirstCommandId);
        byte[] body = [.. json, .. Enumerable.Repeat((byte)' ', CaptureBudget - json.Length)];
        BoundaryAuditWriter audit = new();
        await WithHostAsync("Testing", "true", Principal(FirstTenant, FirstActor), audit, async (_, client) =>
        {
            using HttpResponseMessage response = await PostAsync(client, body, CorrelationId, TaskId).ConfigureAwait(true);
            await AssertSafePolicyDenialAsync(response, CorrelationId, TaskId).ConfigureAwait(true);
        });

        audit.Facts.ShouldHaveSingleItem().ReasonCode.ShouldBe(PolicyCause);
        AssertObservation(listener.Observations.ShouldHaveSingleItem(),
            ExpectedFingerprint(body, CommandType, FirstCommandId, FirstTenant, FirstActor, CorrelationId, TaskId));
    }

    /// <summary>Non-policy requests do not carry the capture, and a policy submission does not print it.</summary>
    [Fact]
    public async Task DiagnosticBodyDigestIsRetainedOnlyForPolicyAndNotInSubmissionText()
    {
        byte[] nonPolicy = """
            {"commandId":"01ARZ3NDEKTSV4RRFFQ69G5FAY","commandType":"RecordGovernedNote","command":{"noteId":"01ARZ3NDEKTSV4RRFFQ69G5FAW"},"requestSchemaVersion":"v1"}
            """u8.ToArray();
        var (nonPolicyRequest, _, nonPolicyDigest) = await ParseAsync(nonPolicy);
        nonPolicyRequest.ShouldNotBeNull().CommandType.ShouldBe("RecordGovernedNote");
        nonPolicyDigest.ShouldBeNull();

        var (request, _, digest) = await ParseAsync(RequestBody(FirstCommandId));
        string bodySha256 = digest.ShouldNotBeNull();
        ChatBotCommandSubmission submission = new(Principal(FirstTenant, FirstActor), request.ShouldNotBeNull(), CorrelationId, TaskId)
        {
            QualificationBodySha256 = bodySha256,
        };
        submission.ToString().ShouldNotContain(bodySha256);

        static async Task<(Hexalith.ChatBot.Client.Generated.CommandSubmissionRequest? Request, string? Origin, string? BodySha256)> ParseAsync(byte[] body)
        {
            DefaultHttpContext context = new();
            using MemoryStream stream = new(body);
            context.Request.Body = stream;
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = body.Length;
            return await CommandSubmissionContractAdapter.ReadForQualificationAsync(context, TestContext.Current.CancellationToken, true).ConfigureAwait(true);
        }
    }

    /// <summary>Listening only for warnings does not enable the Informational observation.</summary>
    [Fact]
    public async Task ListenerLevelDoesNotEnableIneligibleObservation()
    {
        using PolicyRefusalQualificationListener listener = new();
        BoundaryAuditWriter audit = new();
        await WithHostAsync("Testing", "true", Principal(FirstTenant, FirstActor), audit, async (factory, client) =>
        {
            PolicyRefusalQualificationObservation provider = factory.Services.GetRequiredService<PolicyRefusalQualificationObservation>();
            listener.DisableEvents(provider);
            listener.EnableEvents(provider, EventLevel.Warning);
            provider.IsEnabled().ShouldBeTrue();
            provider.IsObservationEnabled().ShouldBeFalse();
            using HttpResponseMessage response = await PostAsync(client, RequestBody(FirstCommandId), CorrelationId, TaskId).ConfigureAwait(true);
            await AssertSafePolicyDenialAsync(response, CorrelationId, TaskId).ConfigureAwait(true);
        });

        audit.Facts.ShouldHaveSingleItem().ReasonCode.ShouldBe(PolicyCause);
        listener.Observations.ShouldBeEmpty();
    }

    /// <summary>Pins the encoding vector documented for independent observers in the policy ADR.</summary>
    [Fact]
    public void DocumentedSyntheticFingerprintVectorMatchesTheIndependentEncoding()
        => ExpectedFingerprint("{\"example\":true}\n"u8.ToArray(), CommandType, FirstCommandId, FirstTenant, FirstActor, CorrelationId, TaskId)
            .ShouldBe("v1:e925e1bdda5804e01ff6157c064740611ab95bcd9912e4f95d3aac94e6ed0529");

    private static ClaimsPrincipal Principal(string tenant, string actor)
        => new(new ClaimsIdentity([new("sub", actor), new("eventstore:tenant", tenant),
            new(ParticipantAuthorizationStage.ActorTypeClaim, ParticipantAuthorizationStage.HumanActorValue),
            new(ParticipantAuthorizationStage.TenantRoleClaim, "policy-admin")], "synthetic-policy-qualification"));

    private static async Task WithHostAsync(string environment, string? enabled, ClaimsPrincipal principal, IAuditWriter audit,
        Func<WebApplicationFactory<Program>, HttpClient, Task> exercise, Func<ClaimsPrincipal>? selectPrincipal = null)
    {
        WormAuditTestData.FixedClock clock = new(WormAuditTestData.FixedNow);
        SyntheticPolicyReservationRecorder reservations = new(clock);
        SyntheticAdmissionSequenceDispatcher dispatcher = new();
        SyntheticCommittedReceiptReader receipts = new(null);
        using WebApplicationFactory<Program> host = CommandGatewayTests.SyntheticPolicyHost(principal, clock, audit, reservations, dispatcher,
            selectPrincipal: selectPrincipal);
        using WebApplicationFactory<Program> factory = host.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            // An empty setting exercises default-off without inheriting an external opt-in.
            builder.UseSetting(QualificationSetting, enabled ?? string.Empty);

            if (environment == "Production")
            {
                // Satisfy unrelated host startup guards. All fixture storage collaborators are still test doubles.
                builder.UseSetting("ChatBot:DataProtection:SingleReplicaOnly", "true");
                builder.UseSetting("ChatBot:UseDaprStateStores", "true");
                builder.UseSetting("ChatBot:UseDaprWorkflowRuntime", "true");
                builder.UseSetting("ChatBot:Projects:Endpoint", "https://synthetic-projects.invalid");
                builder.UseSetting("ChatBot:Projects:ApiToken", "synthetic-projects-token");
                builder.UseSetting("ChatBot:Memories:Endpoint", "https://synthetic-memories.invalid");
                builder.UseSetting("ChatBot:Memories:ApiToken", "synthetic-memories-token");
                builder.ConfigureServices(services => services.AddSingleton<IGovernedControlStateProjectionStore, InMemoryGovernedControlStateProjectionStore>());
            }

            builder.ConfigureServices(services => services.AddSingleton<IChatBotCommittedReceiptReader>(receipts));
        });
        using HttpClient client = factory.CreateClient();

        await exercise(factory, client).ConfigureAwait(true);

        reservations.MutationCalls.ShouldBe(0);
        reservations.RecordCount.ShouldBe(0);
        dispatcher.Calls.ShouldBe(0);
        receipts.Reads.ShouldBeEmpty();
    }

    private static byte[] RequestBody(string commandId, bool canonical = false, bool foreignTarget = false)
    {
        SubmitTenantPolicyChange command = (SubmitTenantPolicyChange)CommandGatewayTests.SyntheticPolicyCommand("submit");
        if (foreignTarget)
        {
            command = command with { PolicyChangeId = "tenant-beta:policy:synthetic-change" };
        }

        Dictionary<string, object> request = CommandGatewayTests.SyntheticPolicyHttpRequest(command, canonical);
        request["commandId"] = commandId;
        return JsonSerializer.SerializeToUtf8Bytes(request, _json);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, byte[] body, string correlation, string task, string framing = "known")
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        request.Headers.Add("X-Correlation-Id", correlation);
        request.Headers.Add("X-Hexalith-Task-Id", task);
        if (framing == "unknown")
        {
            request.Headers.TransferEncodingChunked = true;
            request.Content = new StreamContent(PipeReader.Create(new MemoryStream(body)).AsStream());
        }
        else
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentLength = framing switch
            {
                "misstated" => body.Length - 1,
                "short" => body.Length + 1,
                _ => body.Length,
            };
        }

        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return await client.SendAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true);
    }

    private static async Task AssertSafePolicyDenialAsync(HttpResponseMessage response, string correlation, string? task)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        ProblemDetails problem = await ReadProblemAsync(response).ConfigureAwait(true);
        problem.Code.ShouldBe(ChatBotMessageCodes.DependencyDegraded);
        problem.Status.ShouldBe((int)HttpStatusCode.ServiceUnavailable);
        problem.CorrelationId.ShouldBe(correlation);
        problem.TaskId.ShouldBe(task);
        problem.Retryable.ShouldBeTrue();
        problem.ClientAction.ShouldBe(ProblemDetailsClientAction.RetryLater);
    }

    private static async Task<ProblemDetails> ReadProblemAsync(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        body.ShouldNotContain(PolicyCause);
        (body + response.Headers + response.Content.Headers).ShouldNotContain("v1:");
        return Newtonsoft.Json.JsonConvert.DeserializeObject<ProblemDetails>(body).ShouldNotBeNull();
    }

    private static void AssertObservation(EventWrittenEventArgs observation, string expectedFingerprint)
    {
        observation.EventId.ShouldBe(1);
        observation.EventName.ShouldBe("PolicyWriteRefused");
        observation.PayloadNames.ShouldBe(["fingerprint", "cause"]);
        observation.Payload.ShouldBe([expectedFingerprint, PolicyCause]);
    }

    private static string ExpectedFingerprint(byte[] body, params string?[] boundFields)
    {
        // Independent observer implementation over the original request fixture, not the gateway digest.
        using MemoryStream preimage = new();
        preimage.Write("hexalith.chatbot.policy-refusal.v1"u8);
        Span<byte> byteCount = stackalloc byte[4];
        foreach (string? field in boundFields)
        {
            byte[] utf8 = field is null ? [] : Encoding.UTF8.GetBytes(field);
            BinaryPrimitives.WriteInt32BigEndian(byteCount, field is null ? -1 : utf8.Length);
            preimage.Write(byteCount);
            preimage.Write(utf8);
        }

        preimage.Write(SHA256.HashData(body));
        return "v1:" + Convert.ToHexStringLower(SHA256.HashData(preimage.ToArray()));
    }
}
