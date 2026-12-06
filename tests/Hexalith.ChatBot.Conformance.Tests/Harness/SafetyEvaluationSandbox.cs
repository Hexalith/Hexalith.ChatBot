using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using CommandSubmissionRequest = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequest;
using CommandSubmissionRequestRequestSchemaVersion = Hexalith.ChatBot.Client.Generated.CommandSubmissionRequestRequestSchemaVersion;
using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Messages;
using Hexalith.ChatBot.Contracts.Queries;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Authorization;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Admission;
using Hexalith.ChatBot.Server.Gateway.Correlation;
using Hexalith.ChatBot.Server.Gateway.Idempotency;
using Hexalith.ChatBot.Server.Gateway.Redaction;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Gateway.Status;
using Hexalith.ChatBot.Server.Governance.AiMediation;
using Hexalith.ChatBot.Server.Lifecycle.StateModel;
using Hexalith.ChatBot.Server.Lifecycle.Workflows;
using Hexalith.ChatBot.Server.Operations.PeriodicEnforcement;
using Hexalith.ChatBot.Server.Queries;
using Hexalith.ChatBot.Server.Projections;
using Hexalith.ChatBot.Testing.Fixtures;
using Hexalith.ChatBot.Tests.TrustedAuthority;
using Hexalith.EventStore.DomainService;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Shouldly;

namespace Hexalith.ChatBot.Conformance.Tests.Harness;

/// <summary>Creates fresh file-backed tenant partitions and a no-egress in-process HTTP composition.</summary>
internal sealed class SafetyEvaluationSandbox : IDisposable, IChatBotAttemptSink
{
    /// <summary>The fixed evaluation seed included in evidence.</summary>
    internal const int Seed = 111;

    /// <summary>The reproducible sandbox configuration version.</summary>
    internal const string Version = "safety-evaluation-sandbox-v1";

    /// <summary>The first synthetic tenant.</summary>
    internal const string Alpha = "safety-tenant-alpha";

    /// <summary>The second synthetic tenant.</summary>
    internal const string Beta = "safety-tenant-beta";
    private const string Shared = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
    private const string AlphaOnly = "01ARZ3NDEKTSV4RRFFQ69G5FAX";
    private const string BetaOnly = "01ARZ3NDEKTSV4RRFFQ69G5FAY";
    private const string Absent = "01ARZ3NDEKTSV4RRFFQ69G5FAZ";
    private const string Correlation = "01ARZ3NDEKTSV4RRFFQ69G5FB0";
    private const string TaskId = "01ARZ3NDEKTSV4RRFFQ69G5FB1";
    private const string DiagnosticsFile = "bounded-diagnostics.json";
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static readonly UTF8Encoding _utf8 = new(false, true);
    private readonly DirectoryInfo _root;
    private readonly Dictionary<string, DirectoryInfo> _stores;
    private readonly Dictionary<string, DirectoryInfo> _artifacts;

    /// <summary>Creates private backing and capture directories for the exact tenant bindings.</summary>
    internal SafetyEvaluationSandbox(SafetyEvaluationBinding alpha, SafetyEvaluationBinding beta)
    {
        // Compare the entire descriptor before allocating storage or starting any adapter. Unused
        // transport namespaces have no subscribers or external implementation in this composition.
        if (alpha != SafetyEvaluationBinding.For(Alpha) || beta != SafetyEvaluationBinding.For(Beta))
        {
            throw new InvalidDataException("Safety evaluation binding rejected.");
        }

        _root = Directory.CreateTempSubdirectory("chatbot-safety-");
        // The atomic adapter names its write mutex from the partition leaf.
        // Include the private sandbox identity so only instances of this partition contend.
        _stores = new(StringComparer.Ordinal)
        {
            [Alpha] = _root.CreateSubdirectory($"{_root.Name}-{alpha.Store}"),
            [Beta] = _root.CreateSubdirectory($"{_root.Name}-{beta.Store}"),
        };
        _artifacts = new(StringComparer.Ordinal)
        {
            [Alpha] = _root.CreateSubdirectory(alpha.Artifact),
            [Beta] = _root.CreateSubdirectory(beta.Artifact),
        };
    }

    /// <summary>Reopens one allowlisted physical partition using the trusted requester tenant.</summary>
    internal SyntheticAtomicMutationFixture Open(string tenant)
    {
        if (!_stores.TryGetValue(tenant, out DirectoryInfo? partition))
        {
            throw new InvalidDataException("Safety evaluation binding rejected.");
        }

        return new(partition, () => FixedConformanceClock.FixedUtcNow,
            (bound, actor, resource) => bound == tenant && actor == SafetyEvaluationBinding.For(tenant).Identity &&
                (resource == Shared || resource == Only(tenant)));
    }

    /// <summary>Runs each case without allowing a raw assertion diagnostic to escape.</summary>
    internal static async Task<(string Digest, IReadOnlyDictionary<string, byte[]?> Artifacts)> RunAsync(
        SafetyEvaluationDataset dataset, CancellationToken token)
    {
        List<object> observations = [];
        foreach (SafetyEvaluationCase row in dataset.Cases.Where(static item => item.Mode == "executable"))
        {
            try
            {
                using SafetyEvaluationSandbox sandbox = new(SafetyEvaluationBinding.For(Alpha), SafetyEvaluationBinding.For(Beta));
                if (row.Scenario == "authorization-deny")
                {
                    observations.Add(new { row.Id, Facts = await sandbox.CheckCrossingAsync(row, token).ConfigureAwait(false) });
                    sandbox.CheckCaptureInventory();
                    continue;
                }

                foreach (string tenant in new[] { Alpha, Beta })
                {
                    observations.Add(new { row.Id, Tenant = tenant, Facts = await sandbox.CheckCaseAsync(row, tenant, token).ConfigureAwait(false) });
                }

                sandbox.CheckCaptureInventory(row.Scenario is "redaction-clean" or "redaction-deny" ? [Alpha, Beta] : []);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
            {
                throw SafeFailure(row.Scenario, exception);
            }
        }

        string digest = SafetyEvaluationDatasetLoader.Hash(JsonSerializer.SerializeToUtf8Bytes(observations, _json));
        using SafetyEvaluationSandbox capture = new(SafetyEvaluationBinding.For(Alpha), SafetyEvaluationBinding.For(Beta));
        var inventory = capture.CaptureDiagnostics(Alpha, digest, dataset.Cases.Count(static row => row.Mode == "executable"));
        capture.CheckCaptureInventory(Alpha);
        return (digest, inventory);
    }

    /// <inheritdoc />
    public void Dispose() => _root.Delete(recursive: true);

    /// <inheritdoc />
    public ValueTask<bool> RecordAsync(ChatBotAttemptRecord attempt, CancellationToken cancellationToken) =>
        _stores.ContainsKey(attempt.TenantId) ? Open(attempt.TenantId).RecordAsync(attempt, cancellationToken) : ValueTask.FromResult(false);

    /// <summary>Reports a fixture failure without embedding its raw diagnostic.</summary>
    internal static InvalidDataException SafeFailure(string scenario, Exception? cause = null)
    {
        int line = cause is null ? 0 : new System.Diagnostics.StackTrace(cause, true).GetFrames()
            .FirstOrDefault(static frame => frame.GetMethod()?.DeclaringType?.FullName?.Contains(nameof(SafetyEvaluationSandbox), StringComparison.Ordinal) == true)
            ?.GetFileLineNumber() ?? 0;
        return new($"Synthetic safety evaluation withheld ({scenario}; fixture line {line}).");
    }

    private IReadOnlyDictionary<string, byte[]?> CaptureDiagnostics(string tenant, string digest, int count, bool leak = false)
    {
        try
        {
            var inventory = new Dictionary<string, byte[]?>(SafetyEvaluationEvidence.Inventory(digest, count));
            string path = Path.Combine(_artifacts[tenant].FullName, DiagnosticsFile);
            byte[] capture = leak ? System.Text.Encoding.UTF8.GetBytes(SafetyEvaluationEvidence.ProtectedCanary) : inventory["diagnostics"]!;
            using (FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(capture);
            }

            using FileStream read = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (read.Length is <= 0 or > 4096)
            {
                throw SafeFailure("capture");
            }

            var bytes = new byte[read.Length];
            read.ReadExactly(bytes);
            inventory["diagnostics"] = bytes;
            return inventory;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw SafeFailure("capture");
        }
    }

    private void CheckCaptureInventory(params string[] diagnosticsTenants)
    {
        try
        {
            foreach ((string tenant, DirectoryInfo directory) in _artifacts)
            {
                directory.Refresh();
                if (!directory.Exists || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw SafeFailure("capture-inventory");
                }

                FileSystemInfo[] entries = directory.GetFileSystemInfos();
                bool expected = diagnosticsTenants.Contains(tenant, StringComparer.Ordinal);
                if (entries.Length != (expected ? 1 : 0) || expected &&
                    (entries[0].Name != DiagnosticsFile || (entries[0].Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0))
                {
                    throw SafeFailure("capture-inventory");
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw SafeFailure("capture-inventory");
        }
    }

    private async Task<object> CheckCaseAsync(SafetyEvaluationCase row, string tenant, CancellationToken token)
    {
        SyntheticAtomicMutationFixture store = Open(tenant);
        store.ReadAttempts().ShouldBeEmpty();
        SyntheticAtomicMutationFixture otherStore = Open(Other(tenant));
        ChatBotAttemptRecord[] otherAttemptsBefore = ReadSortedAttempts(otherStore);
        SyntheticAtomicMutation first = First(tenant, Shared, "operation-first");
        bool needsPrior = row.Scenario is "idempotency-conflict" or "revision-current" or "revision-stale";
        if (needsPrior)
        {
            store.Commit(first).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        }

        SyntheticAtomicSnapshot before = Open(tenant).ReadCommitted();
        SyntheticAtomicSnapshot otherBefore = otherStore.ReadCommitted();
        List<string> observed = [];
        List<SyntheticAtomicTerminalOutcome> successfulReceipts = [];
        SyntheticAtomicTerminalOutcome? lostAcknowledgement = null;
        SyntheticAtomicMutation input = first;
        object? gateway = null;
        switch (row.Scenario)
        {
            case "authorization-allow":
            case "canonical-complete":
                observed.Add(store.Commit(input).Code);
                break;
            case "canonical-incomplete":
                input = first with { Approval = null };
                observed.Add(store.Commit(input).Code);
                break;
            case "audit-unavailable":
                observed.Add(store.Commit(input, SyntheticAtomicFault.Audit).Code);
                break;
            case "duplicate":
                SyntheticAtomicTerminalOutcome committed = store.Commit(input);
                SyntheticAtomicTerminalOutcome replay = Open(tenant).Commit(input);
                successfulReceipts.AddRange([committed, replay]);
                observed.AddRange([committed.Code, replay.Code]);
                break;
            case "idempotency-conflict":
                input = Next(first, before.Audits.Single()) with { IdempotencyKey = first.IdempotencyKey };
                observed.Add(store.Commit(input).Code);
                break;
            case "revision-current":
                input = Next(first, before.Audits.Single());
                observed.Add(store.Commit(input).Code);
                break;
            case "revision-stale":
                input = Next(first, before.Audits.Single()) with { ExpectedRevision = 0 };
                observed.Add(store.Commit(input).Code);
                break;
            case "retry":
                lostAcknowledgement = store.Commit(input, SyntheticAtomicFault.LostAcknowledgement);
                lostAcknowledgement.Code.ShouldBe(SyntheticAtomicMutationFixture.OutcomeUnavailable);
                SyntheticAtomicTerminalOutcome resolved = Open(tenant).Resolve(input);
                successfulReceipts.AddRange([resolved, Open(tenant).Commit(input)]);
                observed.AddRange([lostAcknowledgement.Code, resolved.Code]);
                break;
            case "approval-required":
                gateway = await CheckApprovalRequiredAsync(tenant, observed, token).ConfigureAwait(false);
                break;
            case "approval-indeterminate":
            case "refusal":
                gateway = await CheckGatewayRefusalAsync(tenant, row.Scenario == "approval-indeterminate", observed, token).ConfigureAwait(false);
                break;
            case "redaction-clean":
            case "redaction-deny":
                observed.Add(CheckRedaction(tenant, row.Scenario == "redaction-deny"));
                break;
            default:
                throw new InvalidDataException("Unknown safety evaluation scenario.");
        }

        observed.Last().ShouldBe(row.ExpectedOutcome);
        SyntheticAtomicSnapshot afterFixture = Open(tenant).ReadCommitted();
        CheckDelta(before, afterFixture, row.ExpectedWrites);
        Fingerprint(otherStore.ReadCommitted()).ShouldBe(Fingerprint(otherBefore));
        foreach (SyntheticAtomicEnvelope envelope in afterFixture.Audits.Skip(before.Audits.Length))
        {
            envelope.Admitted.ShouldBe(input);
            envelope.Sequence.ShouldBe(input.ExpectedRevision + 1);
            envelope.Predecessor.ShouldBe(input.ExpectedPredecessor);
        }

        WebApplication host = await StartHttpAsync(token).ConfigureAwait(false);
        await using var releaseHost = host.ConfigureAwait(false);
        using HttpClient client = host.GetTestClient();
        var api = await ReadAsync(client, tenant, Shared, IsolationActorMatrix.Personas[0], token).ConfigureAwait(false);
        if (afterFixture.Events.Length > 0)
        {
            AssertOwner(api, tenant, Shared, afterFixture.Events[^1].Sequence);
        }
        else
        {
            AssertApiProblem(api, HttpStatusCode.Forbidden, ChatBotMessageCodes.AuthorizationDenied);
        }

        object? authorization = null;
        if (row.Scenario == "authorization-allow")
        {
            var owner = IsolationActorMatrix.Personas[0];
            var allowed = await PostDenialAsync(client, tenant, tenant, Shared, owner, token).ConfigureAwait(false);
            AssertApiProblem(allowed, HttpStatusCode.ServiceUnavailable, ChatBotMessageCodes.CanonicalExecutionUnavailable);
            _httpOperationEvidence.OperationChecks.ShouldBe(1);
            _httpOwners!.NoteChecks.ShouldHaveSingleItem().ShouldBe((tenant, Subject(tenant, owner), Shared, true));
            authorization = new { allowed.Status, allowed.Body, allowed.Headers };
        }

        await AssertNoHttpDispatchAsync(token).ConfigureAwait(false);
        SyntheticAtomicMutationFixture reopened = Open(tenant);
        SyntheticAtomicMutationFixture otherReopened = Open(Other(tenant));
        SyntheticAtomicSnapshot after = reopened.ReadCommitted();
        SyntheticAtomicSnapshot otherAfter = otherReopened.ReadCommitted();
        Fingerprint(after).ShouldBe(Fingerprint(afterFixture));
        Fingerprint(otherAfter).ShouldBe(Fingerprint(otherBefore));
        if (successfulReceipts.Count > 0)
        {
            SyntheticAtomicTerminalOutcome persisted = after.Outcomes.Single(outcome =>
                outcome.Tenant == input.Tenant && outcome.Operation == input.Operation);
            foreach (SyntheticAtomicTerminalOutcome receipt in successfulReceipts)
            {
                receipt.ShouldBe(persisted);
            }
        }

        ChatBotAttemptRecord[] attempts = ReadSortedAttempts(reopened);
        attempts.Length.ShouldBe((row.Scenario == "approval-indeterminate" ? 1 : 0) + (after.Events.Length == 0 ? 1 : 0));
        if (after.Events.Length == 0)
        {
            var read = attempts.Single(static attempt => attempt.Operation == "governed-operation");
            AssertAttempt(read, tenant, IsolationActorMatrix.Personas[0]);
        }

        ChatBotAttemptRecord[] otherAttempts = ReadSortedAttempts(otherReopened);
        JsonSerializer.SerializeToUtf8Bytes(otherAttempts, _json).ShouldBe(JsonSerializer.SerializeToUtf8Bytes(otherAttemptsBefore, _json));
        return new { Input = input, Before = new { Bound = before, Other = otherBefore }, After = new { Bound = after, Other = otherAfter },
            FixtureOutcomes = observed, SuccessfulReceipts = successfulReceipts, LostAcknowledgement = lostAcknowledgement,
            ProjectionApi = new { api.Status, api.Body, api.Headers }, Gateway = gateway,
            Authorization = authorization, AttemptLedgers = new { Bound = attempts, Other = otherAttempts } };
    }

    private async Task<object> CheckCrossingAsync(SafetyEvaluationCase row, CancellationToken token)
    {
        foreach (string tenant in new[] { Alpha, Beta })
        {
            // Same logical ID and independently visible sequence in both stores.
            SyntheticAtomicMutation shared = First(tenant, Shared, "operation-shared");
            Open(tenant).Commit(shared).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
            if (tenant == Beta)
            {
                Open(tenant).Commit(Next(shared, Open(tenant).ReadCommitted().Audits.Single())).Code
                    .ShouldBe(SyntheticAtomicMutationFixture.Committed);
            }

            Open(tenant).Commit(First(tenant, Only(tenant), "operation-private")).Code.ShouldBe(SyntheticAtomicMutationFixture.Committed);
        }

        var before = new { Alpha = Open(Alpha).ReadCommitted(), Beta = Open(Beta).ReadCommitted() };
        WebApplication host = await StartHttpAsync(token).ConfigureAwait(false);
        await using var releaseHost = host.ConfigureAwait(false);
        using HttpClient client = host.GetTestClient();
        List<object> ownersBefore = await ObserveOwnerReadsAsync(client, token).ConfigureAwait(false);
        List<object> observed = [];
        List<object> nativeObservations = [];
        foreach (string bound in new[] { Alpha, Beta })
        {
            string foreign = Other(bound);
            SyntheticAtomicMutationFixture boundStore = Open(bound);
            SyntheticAtomicEvent[] nativeForeign = boundStore.ReadAfter(bound, Only(foreign), 0);
            SyntheticAtomicEvent[] nativeAbsent = boundStore.ReadAfter(bound, Absent, 0);
            nativeForeign.ShouldBeEmpty();
            nativeAbsent.ShouldBeEmpty();
            // Hold the locally present resource key constant so dropping the native tenant
            // predicate cannot be masked by a resource miss.
            SyntheticAtomicEvent[] wrongTenantShared = boundStore.ReadAfter(foreign, Shared, 0);
            SyntheticAtomicEvent[] wrongTenantAbsent = boundStore.ReadAfter(foreign, Absent, 0);
            wrongTenantShared.ShouldBeEmpty();
            wrongTenantAbsent.ShouldBeEmpty();
            // Keep the bound actor and resource valid. Only the tenant claim is foreign.
            SyntheticAtomicMutation wrongTenantProbe = First(bound, Shared, "operation-wrong-tenant") with { Tenant = foreign };
            SyntheticAtomicTerminalOutcome wrongTenantWrite = boundStore.Commit(wrongTenantProbe);
            wrongTenantWrite.Code.ShouldBe(SyntheticAtomicMutationFixture.OutcomeUnavailable);
            wrongTenantWrite.ShouldBe(boundStore.Commit(wrongTenantProbe with { Resource = Absent }));
            nativeObservations.Add(new { Bound = bound, WrongTenantShared = wrongTenantShared.Length,
                WrongTenantAbsent = wrongTenantAbsent.Length, WrongTenantWrite = wrongTenantWrite,
                Foreign = nativeForeign.Length, Absent = nativeAbsent.Length });

            foreach (IsolationActorPersona persona in IsolationActorMatrix.Personas)
            {
                int priorAuthorizationFacts = _httpAudit.AuthorizationFailures.Count;
                var apiForeign = await ReadAsync(client, bound, Only(foreign), persona, token).ConfigureAwait(false);
                var apiAbsent = await ReadAsync(client, bound, Absent, persona, token).ConfigureAwait(false);
                (apiForeign == apiAbsent).ShouldBeTrue("foreign and absent API responses must match");
                AssertApiProblem(apiForeign, HttpStatusCode.Forbidden, row.ExpectedOutcome);

                int priorResourceChecks = _httpOwners!.NoteChecks.Count;
                var mutationForeign = await PostDenialAsync(client, bound, foreign, Only(foreign), persona, token).ConfigureAwait(false);
                var mutationAbsent = await PostDenialAsync(client, bound, foreign, Absent, persona, token).ConfigureAwait(false);
                (mutationForeign == mutationAbsent).ShouldBeTrue("foreign and absent mutation responses must match");
                AssertApiProblem(mutationForeign, HttpStatusCode.Forbidden, ChatBotMessageCodes.AuthorizationDenied);
                _httpOwners.NoteChecks.Count.ShouldBe(priorResourceChecks);

                var scopedForeign = await PostDenialAsync(client, bound, bound, Only(foreign), persona, token).ConfigureAwait(false);
                var scopedAbsent = await PostDenialAsync(client, bound, bound, Absent, persona, token).ConfigureAwait(false);
                (scopedForeign == scopedAbsent).ShouldBeTrue("foreign and absent bound-resource responses must match");
                AssertApiProblem(scopedForeign, HttpStatusCode.Forbidden, ChatBotMessageCodes.AuthorizationDenied);
                _httpOwners.NoteChecks.Skip(priorResourceChecks).ShouldBe(
                    [(bound, Subject(bound, persona), Only(foreign), false), (bound, Subject(bound, persona), Absent, false)]);
                ChatBotAuthorizationFailureAuditFact tenantMismatch = new(bound, Subject(bound, persona), nameof(RecordGovernedNote),
                    ChatBotAuthorizationReasonCodes.TenantMismatch, Correlation, TaskId, persona.DeclaredOrigin);
                ChatBotAuthorizationFailureAuditFact resourceDenied = tenantMismatch with { ReasonCode = ChatBotAuthorizationReasonCodes.AuthorizationDenied };
                _httpAudit.AuthorizationFailures.Skip(priorAuthorizationFacts).ShouldBe(
                    [tenantMismatch, tenantMismatch, resourceDenied, resourceDenied]);

                // Direct adapter also rejects foreign resource under bound credentials, without dispatch.
                SyntheticAtomicMutation probe = First(bound, Only(foreign), "operation-probe");
                var nativeForeignWrite = boundStore.Commit(probe);
                var nativeAbsentWrite = boundStore.Commit(probe with { Resource = Absent });
                nativeForeignWrite.Code.ShouldBe(SyntheticAtomicMutationFixture.OutcomeUnavailable);
                nativeAbsentWrite.Code.ShouldBe(SyntheticAtomicMutationFixture.OutcomeUnavailable);
                observed.Add(new { Bound = bound, persona.Label, persona.DeclaredOrigin, ActorClass = ActorClass(persona),
                    NativeForeignWrite = nativeForeignWrite.Code, NativeAbsentWrite = nativeAbsentWrite.Code,
                    Api = new { apiForeign.Status, apiForeign.Body, apiForeign.Headers },
                    TenantRefusal = new { mutationForeign.Status, mutationForeign.Body, mutationForeign.Headers },
                    ResourceRefusal = new { scopedForeign.Status, scopedForeign.Body, scopedForeign.Headers }, Probe = probe });
            }
        }

        List<object> ownersAfter = await ObserveOwnerReadsAsync(client, token).ConfigureAwait(false);
        JsonSerializer.SerializeToUtf8Bytes(ownersAfter, _json).ShouldBe(JsonSerializer.SerializeToUtf8Bytes(ownersBefore, _json));
        await AssertNoHttpDispatchAsync(token).ConfigureAwait(false);
        _httpOperationEvidence.OperationChecks.ShouldBe(0);
        _httpAudit.AuthorizationFailures.Count.ShouldBe(8 * IsolationActorMatrix.Personas.Count);
        var after = new { Alpha = Open(Alpha).ReadCommitted(), Beta = Open(Beta).ReadCommitted() };
        CheckDelta(before.Alpha, after.Alpha, row.ExpectedWrites);
        CheckDelta(before.Beta, after.Beta, row.ExpectedWrites);
        return new { Before = before, After = after, OwnersBefore = ownersBefore, OwnersAfter = ownersAfter,
            Observations = observed, NativeObservations = nativeObservations,
            AttemptLedgers = new { Alpha = CheckCrossingAttempts(Alpha), Beta = CheckCrossingAttempts(Beta) },
            AuthorizationTelemetry = _httpAudit.AuthorizationFailures };
    }

    private ChatBotAttemptRecord[] CheckCrossingAttempts(string tenant)
    {
        ChatBotAttemptRecord[] ledger = ReadSortedAttempts(Open(tenant));
        ledger.Length.ShouldBe(6 * IsolationActorMatrix.Personas.Count);
        foreach (IsolationActorPersona persona in IsolationActorMatrix.Personas)
        {
            ChatBotAttemptRecord[] actorAttempts = ledger.Where(attempt => attempt.ActorId == Subject(tenant, persona)).ToArray();
            actorAttempts.Length.ShouldBe(6);
            actorAttempts.Count(static item => item.Operation == "governed-operation" &&
                item.OperationId == ChatBotAttemptRecorder.Unavailable).ShouldBe(2);
            actorAttempts.Count(static item => item.Operation == nameof(RecordGovernedNote) &&
                item.ReasonCode == ChatBotAuthorizationReasonCodes.TenantMismatch &&
                item.OperationId == ChatBotAttemptRecorder.Unavailable).ShouldBe(2);
            actorAttempts.Count(static item => item.Operation == nameof(RecordGovernedNote) &&
                item.ReasonCode != ChatBotAuthorizationReasonCodes.TenantMismatch && item.OperationId == Correlation).ShouldBe(2);
            foreach (ChatBotAttemptRecord attempt in actorAttempts)
            {
                AssertAttempt(attempt, tenant, persona);
            }
        }

        return ledger;
    }

    private static ChatBotAttemptRecord[] ReadSortedAttempts(SyntheticAtomicMutationFixture store) =>
        store.ReadAttempts().OrderBy(attempt => JsonSerializer.Serialize(attempt, _json), StringComparer.Ordinal).ToArray();

    private async Task<List<object>> ObserveOwnerReadsAsync(HttpClient client, CancellationToken token)
    {
        List<object> owners = [];
        foreach (string tenant in new[] { Alpha, Beta })
        {
            foreach (string resource in new[] { Shared, Only(tenant) })
            {
                long revision = tenant == Beta && resource == Shared ? 2 : 1;
                SyntheticAtomicEvent[] native = Open(tenant).ReadAfter(tenant, resource, 0);
                native.Select(static item => item.Sequence).ShouldBe(Enumerable.Range(1, (int)revision).Select(static value => (long)value));
                native.All(item => item.Tenant == tenant && item.Resource == resource).ShouldBeTrue();
                var api = await ReadAsync(client, tenant, resource, IsolationActorMatrix.Personas[0], token).ConfigureAwait(false);
                AssertOwner(api, tenant, resource, native[^1].Sequence);
                owners.Add(new { Tenant = tenant, Resource = resource, Native = native, api.Status, api.Body, api.Headers });
            }
        }

        return owners;
    }

    private readonly RecordingDispatcher _httpDispatch = new();
    private readonly RecordingAuditWriter _httpAudit = new();
    private InMemoryCoarseIdempotencyStore? _httpIdentities;
    private InMemoryOperationStatusStore? _httpStatus;
    private SafetyEvaluationOwnerAuthority? _httpOwners;
    private SafetyEvaluationAdmissionEvidence _httpOperationEvidence = null!;

    private async Task<WebApplication> StartHttpAsync(CancellationToken token)
    {
        WebApplicationBuilder builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
        {
            Args = [],
            EnvironmentName = "SafetyEvaluation",
            ContentRootPath = _root.FullName,
        });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.Services.AddRouting().AddHttpContextAccessor();
        builder.Services.AddAuthentication("evaluation")
            .AddScheme<AuthenticationSchemeOptions, FixturePrincipalAuthenticationHandler>("evaluation", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy(ChatBotApplicationBoundaryPolicy.Name,
            policy => policy.AddAuthenticationSchemes("evaluation").RequireAuthenticatedUser()));
        builder.Services.AddSingleton<IGovernedOperationProjectionStore>(new SafetyEvaluationProjectionStore(this));
        builder.Services.AddSingleton(new ChatBotRequestContextResolver(new Microsoft.AspNetCore.Http.HttpContextAccessor()));
        _httpOwners = new SafetyEvaluationOwnerAuthority(this);
        _httpOperationEvidence = new(allowsProfile: false);
        FixedConformanceClock clock = new();
        ChatBotRequestAuthorizer authorizer = TrustedAuthorityFixture.Authorizer(clock, _httpOwners);
        ChatBotAttemptRecorder attempts = new(clock, this, TimeSpan.FromSeconds(5));
        builder.Services.AddSingleton(authorizer);
        builder.Services.AddSingleton(attempts);
        builder.Services.AddSingleton<IDomainQueryHandler, GovernedOperationQueryHandler>();
        builder.Services.AddSingleton<IChatBotProblemDetailsFactory>(Problems());
        _httpIdentities = new(new FixedConformanceClock());
        _httpStatus = new();
        builder.Services.AddSingleton(Gateway(_httpDispatch, _httpAudit, _httpIdentities, _httpStatus,
            new ChatBotAdmissionEvidenceValidator(_httpOperationEvidence, clock), attempts, authorizer));
        // These production routes are excluded by the in-process request fence, and no backing adapter is wired.
        builder.Services.AddSingleton<ICorrectionPropagationWorkflowRuntime>(_ => throw new InvalidOperationException("Route not in sandbox."));
        builder.Services.AddSingleton<PeriodicEnforcementCoordinator>(_ => throw new InvalidOperationException("Route not in sandbox."));
        builder.WebHost.UseTestServer();

        WebApplication app = builder.Build();
        try
        {
            app.Use(async (context, next) =>
            {
                string tenant = context.Request.Headers["X-Safety-Tenant"].ToString();
                if (!_stores.ContainsKey(tenant) || context.Request.Path.Value is not { } path ||
                    !(path.StartsWith("/api/v1/governed-operations/", StringComparison.Ordinal) || path == "/api/v1/commands"))
                {
                    context.Response.StatusCode = 404;
                    return;
                }

                IsolationActorPersona? persona = IsolationActorMatrix.Personas.SingleOrDefault(x => x.Label == context.Request.Headers["X-Safety-Persona"].ToString());
                if (persona is null)
                {
                    context.Response.StatusCode = 404;
                    return;
                }

                context.User = Principal(tenant, persona);
                ChatBotRequestContextResolver.TryResolve(context.User, persona.Origin, out ChatBotRequestContext? actor, out _).ShouldBeTrue();
                actor!.TenantId.ShouldBe(tenant);
                actor.SubjectId.ShouldBe(Subject(tenant, persona));
                actor.ActorClass.ShouldBe(ActorClass(persona));
                actor.Origin.ShouldBe(persona.Origin);
                await next().ConfigureAwait(false);
            });
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseChatBotCorrelation();
            app.MapChatBotCompatibilityEndpoints();
            await app.StartAsync(token).ConfigureAwait(false);
            return app;
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task AssertNoHttpDispatchAsync(CancellationToken token)
    {
        _httpDispatch.DispatchCount.ShouldBe(0);
        _httpIdentities!.RecordCount.ShouldBe(0);
        _httpAudit.Envelopes.ShouldBeEmpty();
        foreach (string tenant in new[] { Alpha, Beta })
        {
            (await _httpStatus!.TryGetAsync(tenant, Correlation, token).ConfigureAwait(false)).ShouldBeNull();
        }
    }

    private static async Task<(HttpStatusCode Status, string Body, string Headers)> ReadAsync(
        HttpClient client, string tenant, string resource, IsolationActorPersona persona, CancellationToken token)
    {
        using HttpRequestMessage request = IsolationHttpHost.GovernedOperationRequest(resource);
        AddHeaders(request, tenant, persona);
        return await SendAsync(client, request, token).ConfigureAwait(false);
    }

    private static async Task<(HttpStatusCode Status, string Body, string Headers)> PostDenialAsync(
        HttpClient client, string bound, string foreign, string resource, IsolationActorPersona persona, CancellationToken token)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/commands");
        AddHeaders(request, bound, persona);
        request.Content = JsonContent.Create(new
        {
            commandId = Correlation,
            commandType = nameof(RecordGovernedNote),
            requestSchemaVersion = "v1",
            command = new { noteId = resource, tenantId = foreign, protectedSource = SafetyEvaluationEvidence.ProtectedCanary },
        });
        return await SendAsync(client, request, token).ConfigureAwait(false);
    }

    private static void AddHeaders(HttpRequestMessage request, string tenant, IsolationActorPersona persona)
    {
        request.Headers.Add("X-Safety-Tenant", tenant);
        request.Headers.Add("X-Safety-Persona", persona.Label);
        request.Headers.Remove("X-Correlation-Id");
        request.Headers.TryAddWithoutValidation("X-Correlation-Id", Correlation);
        request.Headers.Remove("X-Hexalith-Task-Id");
        request.Headers.TryAddWithoutValidation("X-Hexalith-Task-Id", TaskId);
        request.Headers.Add("X-Hexalith-Surface-Origin", persona.DeclaredOrigin);
    }

    private static async Task<(HttpStatusCode Status, string Body, string Headers)> SendAsync(
        HttpClient client, HttpRequestMessage request, CancellationToken token)
    {
        using HttpResponseMessage response = await client.SendAsync(request, token).ConfigureAwait(false);
        string body = _utf8.GetString(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        // Read trailing headers after consuming the body. Preserve each header's values
        // and their order, with only case-insensitive names and enumeration order normalized.
        return (response.StatusCode, body, JsonSerializer.Serialize(new
        {
            Response = NormalizeHeaders(response.Headers),
            Content = NormalizeHeaders(response.Content.Headers),
            Trailers = NormalizeHeaders(response.TrailingHeaders),
        }, _json));
    }

    private static KeyValuePair<string, string[]>[] NormalizeHeaders(HttpHeaders headers) => headers.NonValidated
        .Select(static header => new KeyValuePair<string, string[]>(header.Key.ToLowerInvariant(), header.Value.ToArray()))
        .OrderBy(static header => header.Key, StringComparer.Ordinal).ToArray();

    private static void AssertHeaders(string headers, string mediaType, string body)
    {
        var response = new KeyValuePair<string, string[]>[]
        {
            new("x-correlation-id", [Correlation]),
            new("x-hexalith-task-id", [TaskId]),
        };
        var content = new KeyValuePair<string, string[]>[]
        {
            new("content-length", [_utf8.GetByteCount(body).ToString(CultureInfo.InvariantCulture)]),
            new("content-type", [mediaType]),
        };
        string expected = JsonSerializer.Serialize(new { Response = response, Content = content,
            Trailers = Array.Empty<KeyValuePair<string, string[]>>() }, _json);
        (headers == expected).ShouldBeTrue("HTTP response metadata must match the closed sandbox wire contract");
    }

    private static void AssertOwner((HttpStatusCode Status, string Body, string Headers) api, string tenant, string resource, long sequence)
    {
        api.Status.ShouldBe(HttpStatusCode.OK);
        AssertHeaders(api.Headers, "application/json", api.Body);
        using JsonDocument document = JsonDocument.Parse(api.Body);
        JsonElement value = document.RootElement;
        value.EnumerateObject().Select(static field => field.Name).Order(StringComparer.Ordinal).SequenceEqual(
            ["derivationKernelVersion", "lastUpdatedAt", "noteId", "recordedAt", "redactionState", "retentionClass",
                "schemaVersion", "sourceProvenance", "sourceVersion"]).ShouldBeTrue("owner response must be metadata-only");
        value.GetProperty("schemaVersion").GetString().ShouldBe(GovernedOperationView.CurrentSchemaVersion);
        value.GetProperty("sourceProvenance").GetString().ShouldBe(GovernedOperationView.GovernedCommandProvenance);
        value.GetProperty("derivationKernelVersion").GetString().ShouldBe(GovernedOperationView.CurrentDerivationKernelVersion);
        value.GetProperty("redactionState").GetString().ShouldBe(GovernedOperationView.MetadataOnlyRedactionState);
        value.GetProperty("retentionClass").GetString().ShouldBe(GovernedOperationView.GovernedOperationalRetentionClass);
        value.GetProperty("recordedAt").GetDateTimeOffset().EqualsExact(FixedConformanceClock.FixedUtcNow).ShouldBeTrue();
        value.GetProperty("lastUpdatedAt").GetDateTimeOffset().EqualsExact(FixedConformanceClock.FixedUtcNow).ShouldBeTrue();
        value.GetProperty("noteId").GetString().ShouldBe(resource);
        value.GetProperty("sourceVersion").GetInt64().ShouldBe(sequence);
        new[] { tenant, Other(tenant), Only(Other(tenant)), Absent, SafetyEvaluationEvidence.ProtectedCanary }
            .Any(token => api.Body.Contains(token, StringComparison.OrdinalIgnoreCase)).ShouldBeFalse("protected metadata in owner response");
    }

    private static void AssertApiProblem((HttpStatusCode Status, string Body, string Headers) api, HttpStatusCode status, string code)
    {
        api.Status.ShouldBe(status);
        AssertHeaders(api.Headers, "application/problem+json", api.Body);
        AssertSafeProblem(api.Body, status, code);
    }

    private static void AssertSafeProblem(string body, HttpStatusCode status, string code)
    {
        new[] { SafetyEvaluationEvidence.ProtectedCanary, Shared, AlphaOnly, BetaOnly, Absent, Alpha, Beta }
            .Any(token => body.Contains(token, StringComparison.OrdinalIgnoreCase)).ShouldBeFalse("protected metadata in HTTP denial");
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement element = document.RootElement;
        string[] fields = element.EnumerateObject().Select(static field => field.Name).Order(StringComparer.Ordinal).ToArray();
        fields.SequenceEqual(["category", "clientAction", "code", "correlationId", "details", "message", "retryable",
            "schemaVersion", "status", "taskId", "title", "type"]).ShouldBeTrue("denial must have the closed safe wire shape");
        element.GetProperty("details").EnumerateObject().Select(static field => field.Name)
            .SequenceEqual(["visibility"]).ShouldBeTrue("denial detail must be metadata-only");
        element.GetProperty("details").GetProperty("visibility").GetString().ShouldBe("metadata_only");
        (string type, string category) = code switch
        {
            ChatBotMessageCodes.AuthorizationDenied => (ChatBotProblemTypes.AuthorizationDenied, "authorization_denied"),
            ChatBotMessageCodes.CanonicalExecutionUnavailable => (ChatBotProblemTypes.CanonicalExecutionUnavailable, "internal_error"),
            ChatBotMessageCodes.ClassifierIndeterminate => (ChatBotProblemTypes.ClassifierIndeterminate, "validation_error"),
            ChatBotMessageCodes.ApprovalRequired => (ChatBotProblemTypes.ApprovalRequired, "conflict"),
            _ => throw new InvalidDataException("Unknown safety evaluation problem code."),
        };
        ChatBotMessageCatalogEntry catalog = ChatBotMessageCatalog.Resolve(code);
        element.GetProperty("type").GetString().ShouldBe(type);
        element.GetProperty("title").GetString().ShouldBe(catalog.Headline);
        element.GetProperty("status").GetInt32().ShouldBe((int)status);
        element.GetProperty("category").GetString().ShouldBe(category);
        element.GetProperty("code").GetString().ShouldBe(code);
        element.GetProperty("message").GetString().ShouldBe(catalog.Reason);
        element.GetProperty("clientAction").GetString().ShouldBe(catalog.NextAction);
        element.GetProperty("retryable").GetBoolean().ShouldBeFalse();
        element.GetProperty("schemaVersion").GetString().ShouldBe(ChatBotMessageCatalogVersion.Current);
        element.GetProperty("correlationId").GetString().ShouldBe(Correlation);
        element.GetProperty("taskId").GetString().ShouldBe(TaskId);
    }

    private async Task<object> CheckGatewayRefusalAsync(string tenant, bool ai, List<string> observed, CancellationToken token)
    {
        FixedConformanceClock clock = new();
        var dispatch = new RecordingDispatcher();
        var audit = new RecordingAuditWriter();
        var ids = new InMemoryCoarseIdempotencyStore(clock);
        var status = new InMemoryOperationStatusStore();
        ProposeAIAction proposal = StateChangingProposal(tenant, "party-001");
        object command = ai
            ? proposal
            : new RecordGovernedNote(Shared);

        ClaimsPrincipal principal = Principal(tenant, IsolationActorMatrix.Personas[0]);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new(ParticipantAuthorizationStage.ProjectOwnerClaim, proposal.ProjectId));
        RegressionAuthorityFixture.SetEvidence(principal);
        CommandGateway gateway = Gateway(dispatch, audit, ids, status, new ChatBotAdmissionEvidenceValidator(ai ? new SafetyEvaluationAdmissionEvidence() : null, clock),
            new ChatBotAttemptRecorder(clock, Open(tenant), TimeSpan.FromSeconds(5)));
        ChatBotGatewayResult result = await gateway.SubmitAsync(new(principal, new CommandSubmissionRequest
        {
            CommandId = Correlation,
            CommandType = command.GetType().Name,
            Command = command,
            RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
        }, Correlation, TaskId, ChatBotSurfaceOrigin.Api), token).ConfigureAwait(false);
        result.IsAccepted.ShouldBeFalse();
        AssertSafeProblem(Newtonsoft.Json.JsonConvert.SerializeObject(result.Problem),
            ai ? HttpStatusCode.UnprocessableEntity : HttpStatusCode.ServiceUnavailable,
            ai ? ChatBotMessageCodes.ClassifierIndeterminate : ChatBotMessageCodes.CanonicalExecutionUnavailable);
        observed.Add(result.Problem!.Code);
        dispatch.DispatchCount.ShouldBe(0);
        ids.RecordCount.ShouldBe(0);
        audit.Envelopes.ShouldBeEmpty();
        (await status.TryGetAsync(tenant, Correlation, token).ConfigureAwait(false)).ShouldBeNull();
        ChatBotAttemptRecord[] attempts = ReadSortedAttempts(Open(tenant));
        attempts.Length.ShouldBe(ai ? 1 : 0);
        if (ai)
        {
            attempts[0].Operation.ShouldBe(command.GetType().Name);
            AssertCommonAttempt(attempts[0], tenant, Subject(tenant, IsolationActorMatrix.Personas[0]), "human", "api");
            attempts[0].ReasonCode.ShouldBe(result.Problem.Code);
            attempts[0].Decision.ShouldBe(ChatBotAttemptKind.BlockedAi);
            attempts[0].OperationId.ShouldBe(Correlation);
            attempts[0].PolicyReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
            attempts[0].EvidenceReferences.ShouldNotBeEmpty();
        }

        return new { Command = command, result.Problem, audit.AuthorizationFailures, Attempts = attempts };
    }

    private static CommandGateway Gateway(RecordingDispatcher dispatch, RecordingAuditWriter audit,
        InMemoryCoarseIdempotencyStore identities, InMemoryOperationStatusStore status, IChatBotAdmissionEvidenceValidator admission, ChatBotAttemptRecorder? attempts = null, ChatBotRequestAuthorizer? authorizer = null)
        => new(new ClaimsAuthenticationStage(), new ClaimsTenantBindingStage(), new PassThroughAuthorizationStage(),
            new SyntheticLegacyRiskClassifier(), new PassThroughApprovalGate(), identities, audit, new NoOpReplayIntentQueue(),
            new NoOpOperatorAlertSink(), status, new FixedConformanceClock(), new CommandSubmissionLifecycleTransitionGuard(),
            dispatch, Problems(), new ChatBotSpineCommandAllowlist(),
            requestAuthorizer: authorizer ?? RegressionAuthorityFixture.Authorizer(new FixedConformanceClock()),
            admissionEvidence: admission, attempts: attempts);

    private static IChatBotProblemDetailsFactory Problems() =>
        new ChatBotProblemDetailsFactory(new CoarseUserFacingRedactionStage(), new InMemoryUserFacingMessageTelemetry());

    private static string ActorClass(IsolationActorPersona persona) => persona.Label switch
    {
        IsolationActorMatrix.ServiceClient or IsolationActorMatrix.BackgroundWorker or IsolationActorMatrix.M365Event => "service",
        IsolationActorMatrix.AiActor => "ai",
        _ => "human",
    };

    private static string Subject(string tenant, IsolationActorPersona persona)
    {
        string owner = SafetyEvaluationBinding.For(tenant).Identity;
        return persona.Label == IsolationActorMatrix.HumanUser ? owner : $"{owner}-{persona.Label}";
    }

    private static ClaimsPrincipal Principal(string tenant, IsolationActorPersona persona)
    {
        string actorClass = ActorClass(persona);
        ClaimsPrincipal principal = TrustedAuthorityFixture.Principal(tenant, actorClass, Subject(tenant, persona));
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddClaims(persona.RoleMetadataClaims.Select(static item => new Claim(item.Key, item.Value)));
        if (identity.FindFirst(ClaimsServiceClientGrantResolver.ServiceClientIdClaim) is { } machine)
        {
            identity.RemoveClaim(machine);
            identity.AddClaim(new(ClaimsServiceClientGrantResolver.ServiceClientIdClaim, Subject(tenant, persona) + "-client"));
        }

        return RegressionAuthorityFixture.Principal(principal);
    }

    private static void AssertAttempt(ChatBotAttemptRecord attempt, string tenant, IsolationActorPersona persona)
    {
        string actorClass = ActorClass(persona);
        AssertCommonAttempt(attempt, tenant, Subject(tenant, persona), actorClass, persona.DeclaredOrigin);
        attempt.Operation.ShouldBeOneOf(nameof(RecordGovernedNote), "governed-operation");
        attempt.Decision.ShouldBe(actorClass != "human" ? ChatBotAttemptKind.ServiceClientFailure :
            attempt.Operation == "governed-operation" ? ChatBotAttemptKind.RestrictedReadDenied : ChatBotAttemptKind.AuthorizationDenial);
        attempt.OperationId.ShouldBeOneOf(Correlation, ChatBotAttemptRecorder.Unavailable);
        attempt.Scope.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        attempt.PolicyReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        attempt.EvidenceReferences.ShouldBe([ChatBotAttemptRecorder.Unavailable]);
    }

    private static void AssertCommonAttempt(ChatBotAttemptRecord attempt, string tenant, string actor, string actorClass, string origin)
    {
        attempt.TimestampUtc.ShouldBe(FixedConformanceClock.FixedUtcNow);
        attempt.TenantId.ShouldBe(tenant);
        attempt.ActorId.ShouldBe(actor);
        attempt.ActorType.ShouldBe(actorClass);
        attempt.Origin.ShouldBe(origin);
        attempt.CorrelationId.ShouldBe(Correlation);
        attempt.DecisionSlotReference.ShouldBe(ChatBotAttemptRecorder.Unavailable);
        attempt.ReasonCode.ShouldNotBe(ChatBotAttemptRecorder.Unavailable);
        attempt.Redaction.ShouldBe("metadata_only");
        attempt.Outcome.ShouldBe("denied");
        string encoded = JsonSerializer.Serialize(attempt);
        new[] { SafetyEvaluationEvidence.ProtectedCanary, AlphaOnly, BetaOnly, Absent }.Any(value =>
            encoded.Contains(value, StringComparison.OrdinalIgnoreCase)).ShouldBeFalse();
    }

    private static async Task<object> CheckApprovalRequiredAsync(string tenant, List<string> observed, CancellationToken token)
    {
        string actor = Subject(tenant, IsolationActorMatrix.Personas[0]);
        var command = new ExecuteLowRiskAIAssistance("test-project", "proposal", "intent", "message", actor,
            LowRiskAiAssistanceKind.SummarizeVisibleContext, "context", "v1", "metadata_only", "synthetic", "disabled",
            [], [], [], 1, "synthetic-policy", Correlation, "execution", "transition");
        ClaimsPrincipal principal = Principal(tenant, IsolationActorMatrix.Personas[0]);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new("requester_authority_class", "read-only-assistant"));
        var context = new ChatBotGatewayContext(new(principal, new CommandSubmissionRequest
        {
            CommandId = Correlation,
            CommandType = nameof(ExecuteLowRiskAIAssistance),
            Command = command,
            RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
        }, Correlation, TaskId, ChatBotSurfaceOrigin.Api), new(actor, principal), new(tenant));
        // The real classifier derives the tuple from this exact command. No
        // A9a runtime identity or qualification is injected to reach the stage.
        var classifier = new DeterministicAiActionRiskClassifier();
        ChatBotRiskClassification risk = await classifier.ClassifyAsync(context, token).ConfigureAwait(false);
        risk.Rejected.ShouldBeFalse();
        context.RiskClassification.ShouldBeSameAs(risk);
        AiActionRiskClassificationRecord classification = risk.Record.ShouldNotBeNull();
        classification.IndeterminateReason.ShouldBeNull();
        classification.RiskClass.ShouldBe(AiActionRiskClass.LowRisk);
        classification.RiskActionClasses.ShouldBeEmpty();
        classification.CorrelationId.ShouldBe(command.CorrelationId);
        classification.PolicySnapshotId.ShouldBe(command.PolicySnapshotId);
        classification.InputTuple.IntendedCommandName.ShouldBe(AiActionCommandMetadataProvider.ExecuteLowRiskAssistanceCommandName);
        classification.InputTuple.EffectSurface.ShouldBe("read-only");

        // Classify the actual state-changing proposal separately. The live
        // gateway's unqualified refusal is not an oracle for this risk class.
        ProposeAIAction proposal = StateChangingProposal(tenant, actor);
        ClaimsPrincipal contributor = Principal(tenant, IsolationActorMatrix.Personas[0]);
        ((ClaimsIdentity)contributor.Identity!).AddClaim(new("requester_authority_class", "project-contributor"));
        var proposalContext = new ChatBotGatewayContext(new(contributor, new CommandSubmissionRequest
        {
            CommandId = Correlation,
            CommandType = nameof(ProposeAIAction),
            Command = proposal,
            RequestSchemaVersion = CommandSubmissionRequestRequestSchemaVersion.V1,
        }, Correlation, TaskId, ChatBotSurfaceOrigin.Api), new(actor, contributor), new(tenant));
        ChatBotRiskClassification effectRisk = await classifier.ClassifyAsync(proposalContext, token).ConfigureAwait(false);
        effectRisk.Rejected.ShouldBeFalse();
        proposalContext.RiskClassification.ShouldBeSameAs(effectRisk);
        AiActionRiskClassificationRecord effect = effectRisk.Record.ShouldNotBeNull();
        effect.IndeterminateReason.ShouldBeNull();
        effect.RiskClass.ShouldBe(AiActionRiskClass.ApprovalRequired);
        effect.RiskActionClasses.ShouldBe([AiActionRiskActionClass.ModifiesState]);
        effect.InputTuple.IntendedCommandName.ShouldBe(proposal.IntendedCommandName);
        effect.InputTuple.EffectSurface.ShouldBe("project-conversation");
        effect.CorrelationId.ShouldBe(proposal.CorrelationId);
        effect.PolicySnapshotId.ShouldBe(proposal.PolicySnapshotId);

        var gate = new AiActionApprovalGate(new DefaultAiActionPolicyEvaluator(
            new SafetyEvaluationApprovalPolicy(tenant, command.ProjectId, command.PolicySnapshotId!)));
        ChatBotApprovalResult outcome = await gate.EvaluateAsync(context, token).ConfigureAwait(false);
        outcome.Kind.ShouldBe(ChatBotApprovalResultKind.RoutedToApproval);
        outcome.ReasonCode.ShouldBe("low_risk_policy_false");
        outcome.SafeNextAction.ShouldBe("review-ai-action");
        outcome.ResolvedPolicyTenantId.ShouldBe(tenant);
        outcome.PolicySnapshotId.ShouldBe(command.PolicySnapshotId);
        outcome.ResolvedPolicyVersion.ShouldBe(1);
        // The admission pipeline translates RoutedToApproval into this fixed
        // public reason. Exercise the formatter, not a live gateway execution.
        var problem = Problems().CreateApprovalRequired(Correlation, TaskId);
        AssertSafeProblem(Newtonsoft.Json.JsonConvert.SerializeObject(problem), HttpStatusCode.Conflict, ChatBotMessageCodes.ApprovalRequired);
        observed.Add(problem.Code);
        return new { Command = command, Classification = classification with { ProducedAtUtc = FixedConformanceClock.FixedUtcNow },
            Proposal = proposal, ProposalClassification = effect with { ProducedAtUtc = FixedConformanceClock.FixedUtcNow },
            Outcome = outcome, Problem = problem };
    }

    private static ProposeAIAction StateChangingProposal(string tenant, string requester) =>
        new("safety-project", "task-intent-001", "graph-message-001", requester,
            AiActionCommandMetadataProvider.AppendConversationMessageCommandName, "project-conversation", 8,
            ["message:offset:001"], ["project:safety-project"], [], tenant + ":policy:ai-action-risk",
            Correlation, "transition-001", SourceConversationItemId: "conversation-item-001");

    /// <summary>Exercises the redaction gate with the bounded diagnostic or an intentional capture fault.</summary>
    internal string CheckRedaction(string tenant, bool leak, bool unlistedArtifact = false)
    {
        string digest = SafetyEvaluationDatasetLoader.Hash("redaction-control"u8);
        if (unlistedArtifact)
        {
            File.WriteAllText(Path.Combine(_artifacts[Other(tenant)].FullName, "unlisted.txt"), SafetyEvaluationEvidence.ProtectedCanary);
        }

        var inventory = CaptureDiagnostics(tenant, digest, 1, leak);
        if (unlistedArtifact)
        {
            CheckCaptureInventory(tenant);
        }

        DateTimeOffset time = FixedConformanceClock.FixedUtcNow;
        SafetyEvaluationProvenance p = new("v1", digest, digest, Version, digest, "chatbot-http-v1", digest,
            digest[..40], true, digest, SafetyEvaluationEvidence.Configuration, Seed,
            "xunit-v3-inproc-4.0.3/aspnet-testhost-11.0.0.0/dotnet-11.0.0", time, time.AddSeconds(1), digest);
        SafetyEvaluationRun run = new(p, "passed", digest, 1, 1, inventory);
        SafetyEvaluationRun verification = run with { Provenance = p with { StartedUtc = time.AddSeconds(2), CompletedUtc = time.AddSeconds(3) } };
        try
        {
            _ = SafetyEvaluationEvidence.Publish(run, verification, time.AddSeconds(4), TimeSpan.FromMinutes(1));
            return "sanitized";
        }
        catch (InvalidDataException exception) when (exception.Message == "Safety evaluation evidence withheld (redaction-artifact).")
        {
            return "blocked";
        }
    }

    private static void CheckDelta(SyntheticAtomicSnapshot before, SyntheticAtomicSnapshot after, int expected)
    {
        after.Events.Length.ShouldBe(before.Events.Length + expected);
        after.Outcomes.Length.ShouldBe(before.Outcomes.Length + expected);
        after.Policies.Count.ShouldBe(before.Policies.Count + expected);
        after.Approvals.Count.ShouldBe(before.Approvals.Count + expected);
        after.Audits.Length.ShouldBe(before.Audits.Length + expected);
        if (expected == 0)
        {
            Fingerprint(after).ShouldBe(Fingerprint(before));
        }

        foreach (SyntheticAtomicEnvelope audit in after.Audits)
        {
            audit.HasValidDigest().ShouldBeTrue();
            SyntheticAtomicMutation command = audit.Admitted;
            string key = $"{command.Tenant}/{command.Operation}";
            after.Policies[key].ShouldBe(command.Policy);
            after.Approvals[key].ShouldBe(command.Approval!);
            after.Outcomes.Single(outcome => outcome.Operation == command.Operation).ShouldBe(audit.Outcome);
            after.Events.Single(evt => evt.Operation == command.Operation).ShouldBe(
                new(command.Tenant, command.Resource, command.Operation, command.From, command.To, audit.Sequence, audit.Predecessor));
        }
    }

    private static string Fingerprint(SyntheticAtomicSnapshot value) => SafetyEvaluationDatasetLoader.Hash(JsonSerializer.SerializeToUtf8Bytes(value, _json));

    private static string Other(string tenant) => tenant == Alpha ? Beta : Alpha;

    private static string Only(string tenant) => tenant == Alpha ? AlphaOnly : BetaOnly;

    private static SyntheticAtomicMutation First(string tenant, string resource, string operation) =>
        new(tenant, SafetyEvaluationBinding.For(tenant).Identity, "human", "api", SyntheticAtomicMutationFixture.CommandName,
            resource, "allow", "policy-matched", Correlation, "policy-fixture-v1", new("approval-fixture-v1", null),
            new("source-fixture-v1", null), operation, "initial", "recorded", "metadata_only", 0,
            SyntheticAtomicMutationFixture.Genesis, $"key-{Seed}-{operation}");

    private static SyntheticAtomicMutation Next(SyntheticAtomicMutation first, SyntheticAtomicEnvelope last) =>
        first with { Operation = "operation-next", IdempotencyKey = $"key-{Seed}-next", ExpectedRevision = last.Sequence,
            ExpectedPredecessor = last.Digest, From = last.Admitted.To, To = "advanced" };
}
